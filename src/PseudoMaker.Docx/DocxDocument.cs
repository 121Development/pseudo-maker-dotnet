using System.Text;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;

namespace PseudoMaker.Docx;

/// <summary>
/// A Word document held in memory, exposing every paragraph of user text for rewriting.
/// </summary>
/// <remarks>
/// Paragraphs come from, in this order: the main document (body, tables at any depth, text
/// boxes, content controls), every header part, every footer part, footnotes, endnotes and
/// comments. Inside a part every <c>w:p</c> is one paragraph, in document order. A text box
/// stored twice (<c>mc:Choice</c> and its VML <c>mc:Fallback</c>) yields two paragraphs, so both
/// copies get rewritten.
/// </remarks>
public sealed partial class DocxDocument : IDisposable
{
    private const string W15 = "http://schemas.microsoft.com/office/word/2012/wordml";

    private readonly MemoryStream _buffer;
    private readonly WordprocessingDocument _doc;
    private IReadOnlyList<DocxParagraph>? _paragraphs;

    private DocxDocument(MemoryStream buffer, WordprocessingDocument doc)
    {
        _buffer = buffer;
        _doc = doc;
    }

    /// <summary>Load a copy of the file into memory. The file itself is never written.</summary>
    public static DocxDocument Load(string path)
    {
        using var file = File.OpenRead(path);
        return Load(file);
    }

    /// <summary>Load a copy of the stream's content (from its current position) into memory.</summary>
    public static DocxDocument Load(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        buffer.Position = 0;
        try
        {
            var doc = WordprocessingDocument.Open(buffer, true, new OpenSettings { AutoSave = false });
            if (doc.MainDocumentPart?.Document is null)
            {
                doc.Dispose();
                throw new InvalidDataException("The package has no main document part.");
            }
            return new DocxDocument(buffer, doc);
        }
        catch
        {
            buffer.Dispose();
            throw;
        }
    }

    /// <summary>Every paragraph of user text (see the class remarks for the order).</summary>
    public IReadOnlyList<DocxParagraph> Paragraphs => _paragraphs ??= BuildParagraphs();

    /// <summary>The targets of all hyperlink relationships in the text-holding parts.</summary>
    public IReadOnlyList<string> HyperlinkTargets =>
        TextParts().SelectMany(p => p.HyperlinkRelationships).Select(r => r.Uri.OriginalString).ToList();

    /// <summary>
    /// Rewrite hyperlink targets (and field instructions such as <c>HYPERLINK "mailto:..."</c>) by
    /// substring replacement: case-insensitive, longest <c>From</c> first, in one left-to-right pass
    /// so replaced text is never replaced again.
    /// </summary>
    /// <remarks>
    /// A percent-encoded target that does not match as stored is also tried decoded. Each changed
    /// relationship is deleted and re-added with the same id, so <c>r:id</c> references stay valid.
    /// </remarks>
    public void ReplaceInHyperlinkTargets(IReadOnlyList<(string From, string To)> pairs)
    {
        ArgumentNullException.ThrowIfNull(pairs);
        var ordered = pairs.Where(p => !string.IsNullOrEmpty(p.From))
            .OrderByDescending(p => p.From.Length)
            .ToList();
        if (ordered.Count == 0)
        {
            return;
        }

        foreach (var part in TextParts())
        {
            foreach (var rel in part.HyperlinkRelationships.ToList())
            {
                string original = rel.Uri.OriginalString;
                string updated = ReplaceAll(original, ordered);
                if (updated == original)
                {
                    string decoded = Uri.UnescapeDataString(original);
                    if (decoded != original)
                    {
                        string decodedUpdated = ReplaceAll(decoded, ordered);
                        if (decodedUpdated != decoded)
                        {
                            updated = decodedUpdated;
                        }
                    }
                }
                if (updated == original)
                {
                    continue;
                }
                string id = rel.Id;
                bool external = rel.IsExternal;
                part.DeleteReferenceRelationship(rel);
                part.AddHyperlinkRelationship(MakeUri(updated), external, id);
            }

            // Field-based hyperlinks carry the target in the instruction text.
            foreach (var el in part.RootElement!.Descendants())
            {
                if (el.NamespaceUri != DocxParagraph.W)
                {
                    continue;
                }
                if (el.LocalName == "instrText")
                {
                    string updated = ReplaceAll(el.InnerText, ordered);
                    if (updated != el.InnerText && el is DocumentFormat.OpenXml.Wordprocessing.FieldCode code)
                    {
                        code.Text = updated;
                        code.Space = SpaceProcessingModeValues.Preserve;
                    }
                }
                else if (el is DocumentFormat.OpenXml.Wordprocessing.SimpleField field && field.Instruction?.Value is { } instr)
                {
                    string updated = ReplaceAll(instr, ordered);
                    if (updated != instr)
                    {
                        field.Instruction = updated;
                    }
                }
            }
        }
    }

    /// <summary>
    /// Remove identifying metadata: core properties (creator, last modified by, title, subject,
    /// keywords, description, category), app properties (company, manager), and the author
    /// names/initials on comments and tracked changes (set to "Author"/"A") and in the people part.
    /// Meant for clean output only. Custom properties, document variables, the thumbnail and the
    /// workbooks behind charts are dropped too.
    /// </summary>
    public void ScrubMetadata()
    {
        var core = _doc.PackageProperties;
        core.Creator = null;
        core.LastModifiedBy = null;
        core.Title = null;
        core.Subject = null;
        core.Keywords = null;
        core.Description = null;
        core.Category = null;
        core.ContentStatus = null;
        core.Identifier = null;

        if (_doc.ExtendedFilePropertiesPart?.Properties is { } app)
        {
            app.Company = null;
            app.Manager = null;
        }
        ScrubHiddenParts();

        var roots = TextParts().Select(p => p.RootElement).ToList();
        if (_doc.MainDocumentPart?.WordprocessingPeoplePart?.People is { } people)
        {
            roots.Add(people);
        }
        foreach (var root in roots)
        {
            if (root is null)
            {
                continue;
            }
            var presence = new List<OpenXmlElement>();
            foreach (var el in root.Descendants().Prepend(root))
            {
                if (el.NamespaceUri == W15 && el.LocalName == "presenceInfo")
                {
                    presence.Add(el); // holds user ids / email addresses
                    continue;
                }
                foreach (var attr in el.GetAttributes())
                {
                    if (attr.NamespaceUri is not (DocxParagraph.W or W15))
                    {
                        continue;
                    }
                    string? value = attr.LocalName switch
                    {
                        "author" => "Author",
                        "initials" => "A",
                        _ => null,
                    };
                    if (value is not null && attr.Value != value)
                    {
                        el.SetAttribute(new OpenXmlAttribute(attr.Prefix, attr.LocalName, attr.NamespaceUri, value));
                    }
                }
            }
            foreach (var el in presence)
            {
                el.Remove();
            }
        }
    }

    /// <summary>Write the current state to a file (created or overwritten).</summary>
    public void Save(string path)
    {
        using var file = File.Create(path);
        Save(file);
    }

    /// <summary>Write the current state to a stream. The document stays usable afterwards.</summary>
    public void Save(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        FlushCustomXml();
        using var copy = new MemoryStream();
        using (_doc.Clone(copy))
        {
        }
        copy.Position = 0;
        copy.CopyTo(stream);
    }

    public void Dispose()
    {
        _doc.Dispose();
        _buffer.Dispose();
    }

    private IEnumerable<OpenXmlPart> TextParts()
    {
        var main = _doc.MainDocumentPart!;
        yield return main;
        foreach (var header in main.HeaderParts)
        {
            yield return header;
        }
        foreach (var footer in main.FooterParts)
        {
            yield return footer;
        }
        if (main.FootnotesPart is { } footnotes)
        {
            yield return footnotes;
        }
        if (main.EndnotesPart is { } endnotes)
        {
            yield return endnotes;
        }
        if (main.WordprocessingCommentsPart is { } comments)
        {
            yield return comments;
        }
    }

    private List<DocxParagraph> BuildParagraphs()
    {
        var result = new List<DocxParagraph>();
        var labels = new Dictionary<OpenXmlElement, string?[]>();
        foreach (var part in TextParts())
        {
            if (part.RootElement is not { } root)
            {
                continue;
            }
            foreach (var el in root.Descendants())
            {
                if (el.LocalName == "p" && el.NamespaceUri == DocxParagraph.W)
                {
                    result.Add(new DocxParagraph(el, labels));
                }
            }
        }
        return result;
    }

    private static string ReplaceAll(string s, List<(string From, string To)> ordered)
    {
        var sb = new StringBuilder(s.Length);
        int i = 0;
        while (i < s.Length)
        {
            bool matched = false;
            foreach (var (from, to) in ordered)
            {
                if (string.Compare(s, i, from, 0, from.Length, StringComparison.OrdinalIgnoreCase) == 0
                    && i + from.Length <= s.Length)
                {
                    sb.Append(to);
                    i += from.Length;
                    matched = true;
                    break;
                }
            }
            if (!matched)
            {
                sb.Append(s[i]);
                i++;
            }
        }
        return sb.ToString();
    }

    private static Uri MakeUri(string target)
    {
        if (Uri.TryCreate(target, UriKind.Absolute, out var absolute))
        {
            return absolute;
        }
        if (Uri.TryCreate(target, UriKind.Relative, out var relative))
        {
            return relative;
        }
        return new Uri(Uri.EscapeDataString(target), UriKind.Relative);
    }
}
