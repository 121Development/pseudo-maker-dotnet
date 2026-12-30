using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;

namespace PseudoMaker.Docx;

// Text outside the visible paragraphs: link targets, alt text, field codes, charts, SmartArt and
// embedded XML. Also the clean-up of content that is removed instead of rewritten.
public sealed partial class DocxDocument
{
    private const string A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private const string C = "http://schemas.openxmlformats.org/drawingml/2006/chart";
    private const string Wp = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";
    private const string Pic = "http://schemas.openxmlformats.org/drawingml/2006/picture";
    private const string Wps = "http://schemas.microsoft.com/office/word/2010/wordprocessingShape";
    private const string Vml = "urn:schemas-microsoft-com:vml";

    private readonly Dictionary<OpenXmlPart, XDocument> _customXml = [];
    private readonly HashSet<OpenXmlPart> _changedCustomXml = [];
    private IReadOnlyList<IDocxText>? _texts;

    /// <summary>
    /// Everything to anonymize or restore: <see cref="Paragraphs"/> first, then the hidden texts.
    /// The list is fixed on first use, so indexes stay valid while the document is edited.
    /// </summary>
    public IReadOnlyList<IDocxText> Texts => _texts ??= [.. Paragraphs, .. HiddenTexts().Where(t => t.Text.Any(char.IsLetterOrDigit))];

    private IEnumerable<IDocxText> HiddenTexts()
    {
        foreach (var part in TextParts())
        {
            foreach (var rel in part.HyperlinkRelationships.ToList())
            {
                yield return LinkTarget(part, rel.Id);
            }
            if (part.RootElement is not { } root)
            {
                continue;
            }
            foreach (var el in root.Descendants())
            {
                switch (el.NamespaceUri, el.LocalName)
                {
                    case (Wp, "docPr") or (Pic, "cNvPr") or (Wps, "cNvPr"):
                        foreach (var t in Attributes(el, "", "descr", "title"))
                        {
                            yield return t;
                        }
                        break;
                    case (Vml, _):
                        foreach (var t in Attributes(el, "", "alt", "title"))
                        {
                            yield return t;
                        }
                        break;
                    case (DocxParagraph.W, "hyperlink"):
                        foreach (var t in Attributes(el, DocxParagraph.W, "tooltip"))
                        {
                            yield return t;
                        }
                        break;
                    case (DocxParagraph.W, "tblCaption" or "tblDescription" or "alias" or "tag"):
                        foreach (var t in Attributes(el, DocxParagraph.W, "val"))
                        {
                            yield return t;
                        }
                        break;
                    case (DocxParagraph.W, "fldSimple") when HoldsAddress(el.GetAttributes().FirstOrDefault(a => a.LocalName == "instr").Value):
                        foreach (var t in Attributes(el, DocxParagraph.W, "instr"))
                        {
                            yield return t;
                        }
                        break;
                    case (DocxParagraph.W, "instrText") when el is OpenXmlLeafTextElement code && HoldsAddress(code.Text):
                        yield return new DocxHiddenText(() => code.Text, v => code.Text = v);
                        break;
                }
            }
        }
        foreach (var part in DrawingParts())
        {
            foreach (var leaf in part.RootElement!.Descendants().OfType<OpenXmlLeafTextElement>())
            {
                // Labels and titles. Chart values that are plain numbers are data, not text.
                if (leaf is { NamespaceUri: A, LocalName: "t" } || (leaf is { NamespaceUri: C, LocalName: "v" } && leaf.Text.Any(char.IsLetter)))
                {
                    yield return new DocxHiddenText(() => leaf.Text, v => leaf.Text = v);
                }
            }
        }
        foreach (var part in _doc.MainDocumentPart!.CustomXmlParts)
        {
            if (LoadCustomXml(part) is not { } xml)
            {
                continue;
            }
            foreach (var el in xml.Descendants().Where(e => !e.HasElements && e.Value.Length > 0))
            {
                yield return new DocxHiddenText(() => el.Value, v => { el.Value = v; _changedCustomXml.Add(part); });
            }
            foreach (var attr in xml.Descendants().Attributes().Where(a => !a.IsNamespaceDeclaration && a.Value.Contains(' ')))
            {
                yield return new DocxHiddenText(() => attr.Value, v => { attr.Value = v; _changedCustomXml.Add(part); });
            }
        }
    }

    /// <summary>Field codes with a link, address or file path. Others ("PAGE", "TOC") hold no user text.</summary>
    private static bool HoldsAddress(string? field) => field is not null && (field.Contains('@') || field.Contains("//") || field.Contains('\\'));

    private static IEnumerable<IDocxText> Attributes(OpenXmlElement el, string ns, params string[] names)
    {
        foreach (var attr in el.GetAttributes().Where(a => a.NamespaceUri == ns && names.Contains(a.LocalName) && !string.IsNullOrEmpty(a.Value)).ToList())
        {
            yield return new DocxHiddenText(
                () => el.GetAttribute(attr.LocalName, attr.NamespaceUri).Value ?? "",
                v => el.SetAttribute(new OpenXmlAttribute(attr.Prefix, attr.LocalName, attr.NamespaceUri, v)));
        }
    }

    /// <summary>A link target, percent-decoded for reading. The relationship keeps its id.</summary>
    private static DocxHiddenText LinkTarget(OpenXmlPart part, string id) => new(
        () => Uri.UnescapeDataString(part.HyperlinkRelationships.First(r => r.Id == id).Uri.OriginalString),
        v =>
        {
            var rel = part.HyperlinkRelationships.First(r => r.Id == id);
            bool external = rel.IsExternal;
            part.DeleteReferenceRelationship(rel);
            part.AddHyperlinkRelationship(MakeUri(v), external, id);
        });

    /// <summary>Chart and SmartArt parts anywhere under the text parts.</summary>
    private IEnumerable<OpenXmlPart> DrawingParts() =>
        TextParts().SelectMany(p => p.Parts).Select(p => p.OpenXmlPart)
            .Where(p => p is ChartPart or ExtendedChartPart or DiagramDataPart or DiagramPersistLayoutPart)
            .Distinct().Where(p => p.RootElement is not null);

    private XDocument? LoadCustomXml(OpenXmlPart part)
    {
        if (_customXml.TryGetValue(part, out var known))
        {
            return known;
        }
        try
        {
            using var stream = part.GetStream(FileMode.Open, FileAccess.Read);
            var xml = XDocument.Load(stream, LoadOptions.PreserveWhitespace);
            // Schemas and form templates hold definitions, no document data.
            if (xml.Root?.Name.NamespaceName is "http://www.w3.org/2001/XMLSchema"
                or "http://schemas.microsoft.com/office/2006/metadata/contentType"
                or "http://schemas.microsoft.com/sharepoint/v3/contenttype/forms")
            {
                return null;
            }
            return _customXml[part] = xml;
        }
        catch (XmlException)
        {
            return null;
        }
    }

    private void FlushCustomXml()
    {
        foreach (var part in _changedCustomXml)
        {
            using var stream = part.GetStream(FileMode.Create, FileAccess.Write);
            _customXml[part].Save(stream, SaveOptions.DisableFormatting);
        }
        _changedCustomXml.Clear();
    }

    /// <summary>
    /// Remove text that tracked changes mark as deleted or moved away. The reader does not see
    /// it, but it stays in the file. Insertions are kept as they are.
    /// </summary>
    public void RemoveDeletedText()
    {
        foreach (var root in TextParts().Select(p => p.RootElement).OfType<OpenXmlElement>())
        {
            foreach (var row in Named(root, "tr").Where(r => r.ChildElements.Any(c => Is(c, "trPr") && c.ChildElements.Any(x => Is(x, "del")))))
            {
                if (row.Parent?.ChildElements.Count(c => Is(c, "tr")) > 1)
                {
                    row.Remove();
                }
            }
            foreach (var el in Named(root, "del", "moveFrom").Where(e => e.Parent is { } p && !Is(p, "rPr") && !Is(p, "trPr")))
            {
                el.Remove();
            }
            // The text at its new place becomes ordinary text, since its origin is gone.
            foreach (var moved in Named(root, "moveTo").Where(e => e.Parent is { } p && !Is(p, "rPr")))
            {
                foreach (var child in moved.ChildElements.ToList())
                {
                    child.Remove();
                    moved.InsertBeforeSelf(child);
                }
                moved.Remove();
            }
            foreach (var mark in Named(root, "moveFromRangeStart", "moveFromRangeEnd", "moveToRangeStart", "moveToRangeEnd"))
            {
                mark.Remove();
            }
            // A paragraph whose text and mark were both deleted.
            foreach (var p in Named(root, "p"))
            {
                bool markDeleted = p.ChildElements.Where(c => Is(c, "pPr")).SelectMany(c => c.ChildElements).Where(c => Is(c, "rPr"))
                    .SelectMany(c => c.ChildElements).Any(c => Is(c, "del") || Is(c, "moveFrom"));
                if (markDeleted && p.ChildElements.All(c => Is(c, "pPr")) && p.ElementsAfter().Any(e => Is(e, "p")))
                {
                    p.Remove();
                }
            }
        }

        static bool Is(OpenXmlElement e, string name) => e.LocalName == name && e.NamespaceUri == DocxParagraph.W;
        static List<OpenXmlElement> Named(OpenXmlElement root, params string[] names) =>
            [.. root.Descendants().Where(e => e.NamespaceUri == DocxParagraph.W && names.Contains(e.LocalName))];
    }

    private static readonly Regex Numbered = new(@"\A[\p{L} ]{1,30} ?\d*\z", RegexOptions.CultureInvariant);

    /// <summary>
    /// Remove parts and settings that can identify people and that the document works without:
    /// custom properties, document variables, the template path, the mail merge source, the
    /// page thumbnail, the workbooks behind charts, and picture names (often a file name).
    /// </summary>
    private void ScrubHiddenParts()
    {
        if (_doc.CustomFilePropertiesPart is { } custom)
        {
            _doc.DeletePart(custom);
        }
        if (_doc.ThumbnailPart is { } thumbnail)
        {
            _doc.DeletePart(thumbnail);
        }
        if (_doc.ExtendedFilePropertiesPart?.Properties is { } app)
        {
            app.TitlesOfParts = null;
            app.HeadingPairs = null;
            app.HyperlinkBase = null;
            app.HyperlinkList = null;
            app.Template = null;
        }
        if (_doc.MainDocumentPart!.DocumentSettingsPart is { Settings: { } settings } settingsPart)
        {
            foreach (var el in settings.ChildElements.Where(e => e.LocalName is "docVars" or "attachedTemplate" or "mailMerge").ToList())
            {
                el.Remove();
            }
            foreach (var rel in settingsPart.ExternalRelationships.ToList())
            {
                settingsPart.DeleteExternalRelationship(rel);
            }
        }
        foreach (var part in DrawingParts().ToList())
        {
            foreach (var data in part.RootElement!.Descendants().Where(e => e.LocalName == "externalData").ToList())
            {
                data.Remove();
            }
            foreach (var embedded in part.Parts.Select(p => p.OpenXmlPart).OfType<EmbeddedPackagePart>().ToList())
            {
                part.DeletePart(embedded);
            }
        }
        foreach (var root in TextParts().Select(p => p.RootElement).OfType<OpenXmlElement>())
        {
            foreach (var el in root.Descendants().Where(e => (e.NamespaceUri, e.LocalName) is (Wp, "docPr") or (Pic, "cNvPr") or (Wps, "cNvPr")).ToList())
            {
                string name = el.GetAttributes().FirstOrDefault(a => a.LocalName == "name").Value ?? "";
                if (name.Length > 0 && !(Numbered.IsMatch(name) && name.Any(char.IsDigit)))
                {
                    el.SetAttribute(new OpenXmlAttribute("", "name", "", "Object"));
                }
            }
        }
    }

    /// <summary>
    /// Text of every XML part of a saved .docx, for a last check that nothing real is left.
    /// Text split over runs is joined per paragraph.
    /// </summary>
    public static IReadOnlyList<(string Part, string Text)> AllText(byte[] docx)
    {
        var result = new List<(string, string)>();
        using var zip = new ZipArchive(new MemoryStream(docx, writable: false), ZipArchiveMode.Read);
        foreach (var entry in zip.Entries.Where(e => e.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) || e.FullName.EndsWith(".rels", StringComparison.OrdinalIgnoreCase)))
        {
            XDocument xml;
            try
            {
                using var stream = entry.Open();
                xml = XDocument.Load(stream);
            }
            catch (XmlException)
            {
                continue;
            }
            XNamespace w = DocxParagraph.W;
            var lines = xml.Descendants().Where(e => !e.HasElements && e.Value.Length > 0)
                .GroupBy(e => e.Ancestors(w + "p").FirstOrDefault() ?? e)
                .Select(g => string.Concat(g.Select(e => e.Value)));
            var attributes = xml.Descendants().Attributes().Where(a => !a.IsNamespaceDeclaration).Select(a => a.Value)
                .Select(v => entry.FullName.EndsWith(".rels", StringComparison.OrdinalIgnoreCase) ? Uri.UnescapeDataString(v) : v);
            result.Add((entry.FullName, string.Join("\n", lines.Concat(attributes))));
        }
        return result;
    }
}
