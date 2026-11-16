using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using DocumentFormat.OpenXml.Wordprocessing;
using PseudoMaker.Docx;

namespace PseudoMaker.Tests.Docx;

public class DocxDocumentTests
{
    private static DocxDocument LoadSample() => DocxDocument.Load(new MemoryStream(DocxFixtures.Sample()));

    private static byte[] SaveToBytes(DocxDocument doc)
    {
        using var ms = new MemoryStream();
        doc.Save(ms);
        return ms.ToArray();
    }

    private static DocxParagraph Para(DocxDocument doc, string startsWith) =>
        doc.Paragraphs.Single(p => p.Text.StartsWith(startsWith, StringComparison.Ordinal));

    private static void Replace(DocxParagraph p, string find, string with)
    {
        int at = p.Text.IndexOf(find, StringComparison.Ordinal);
        Assert.True(at >= 0, $"'{find}' not in '{p.Text}'");
        p.ApplyReplacements([new TextReplacement(at, at + find.Length, with)]);
    }

    /// <summary>Open saved bytes with the raw SDK and return the w:r elements of the body.</summary>
    private static List<Run> BodyRuns(byte[] bytes)
    {
        using var doc = WordprocessingDocument.Open(new MemoryStream(bytes), false);
        return doc.MainDocumentPart!.Document!.Body!.Descendants<Run>().Select(r => (Run)r.CloneNode(true)).ToList();
    }

    private static Run RunContaining(byte[] bytes, string text) =>
        BodyRuns(bytes).Single(r => string.Concat(r.Elements<Text>().Select(t => t.Text)).Contains(text, StringComparison.Ordinal));

    [Fact]
    public void ParagraphTextsCoverAllPartsAndContainers()
    {
        using var doc = LoadSample();
        Assert.Equal(DocxFixtures.SampleTexts, doc.Paragraphs.Select(p => p.Text));
    }

    [Fact]
    public void DeletedTextIsExcludedAndInsertedTextIncluded()
    {
        using var doc = LoadSample();
        Assert.Equal("Ändrad av Erik idag", Para(doc, "Ändrad").Text);
        Assert.DoesNotContain(doc.Paragraphs, p => p.Text.Contains("Erik idag", StringComparison.Ordinal) && p.Text.Contains("Anna", StringComparison.Ordinal));
    }

    [Fact]
    public void ReplacementInsideOneRunKeepsItsFormatting()
    {
        using var doc = LoadSample();
        var p = Para(doc, "Klienten");
        Replace(p, "Anna Andersson", "Eva Ek");
        Replace(Para(doc, "Ansvarig"), "Erik Svensson", "Olle Berg");
        Assert.StartsWith("Klienten Eva Ek har personnummer", p.Text, StringComparison.Ordinal);

        var bytes = SaveToBytes(doc);
        var bold = RunContaining(bytes, "Eva Ek");
        Assert.Equal("Eva Ek", bold.InnerText);
        Assert.True(bold.RunProperties?.Bold?.Val is null || bold.RunProperties.Bold.Val.Value);
        Assert.NotNull(bold.RunProperties?.Bold);
        var italic = RunContaining(bytes, "Olle Berg");
        Assert.NotNull(italic.RunProperties?.Italic);
        Assert.Equal("Olle Berg", italic.InnerText);
    }

    [Fact]
    public void ReplacementSpanningRunsUsesFirstRunFormattingAndKeepsTheRest()
    {
        using var doc = LoadSample();
        var p = Para(doc, "Klienten");
        string before = p.Text;
        // "Andersson har" crosses from the bold run into the plain run after it.
        Replace(p, "Andersson har", "Ek-Berg hade");
        Assert.Equal(before.Replace("Andersson har", "Ek-Berg hade", StringComparison.Ordinal), p.Text);

        var bytes = SaveToBytes(doc);
        var first = RunContaining(bytes, "Ek-Berg hade");
        Assert.Equal("Anna Ek-Berg hade", first.InnerText);
        Assert.NotNull(first.RunProperties?.Bold);
        var tail = RunContaining(bytes, " personnummer");
        Assert.StartsWith(" personnummer 850612-1238", tail.InnerText, StringComparison.Ordinal);
        Assert.Null(tail.RunProperties?.Bold);
    }

    [Fact]
    public void ReplacementOverManyRunsBlanksMiddleRuns()
    {
        using var doc = LoadSample();
        var p = Para(doc, "Klienten");
        string text = p.Text;
        int start = text.IndexOf("ten ", StringComparison.Ordinal);
        int end = text.IndexOf(" arbetar", StringComparison.Ordinal) + 4;
        p.ApplyReplacements([new TextReplacement(start, end, "X")]);
        Assert.Equal(text[..start] + "X" + text[end..], p.Text);
        using var reloaded = DocxDocument.Load(new MemoryStream(SaveToBytes(doc)));
        Assert.Equal(p.Text, Para(reloaded, "KlienX").Text);
    }

    [Fact]
    public void TabsAndBreaksSurvive()
    {
        using var doc = LoadSample();
        var p = Para(doc, "Namn:");
        Replace(p, "Anna", "Eva");
        Assert.Equal("Namn:\tEva\nAndersson slut", p.Text);

        var run = RunContaining(SaveToBytes(doc), "Eva");
        Assert.Single(run.Elements<TabChar>());
        Assert.Equal(2, run.Elements<Break>().Count()); // line break + page break

        Replace(p, "Eva\nAndersson", "Eva\tEk\nBerg");
        Assert.Equal("Namn:\tEva\tEk\nBerg slut", p.Text);
        run = RunContaining(SaveToBytes(doc), "Berg");
        Assert.Equal(2, run.Elements<TabChar>().Count());
        Assert.Contains(run.Elements<Break>(), b => b.Type?.Value == BreakValues.Page);
    }

    [Fact]
    public void NonTextRunContentSurvives()
    {
        using var doc = LoadSample();
        Replace(Para(doc, "Se fotnot"), "Anna", "Eva");
        Replace(Para(doc, "Före"), "Före  efter", "Innan och efter");
        Replace(Para(doc, "Textruta"), "Anna Andersson", "Eva Ek");
        var bytes = SaveToBytes(doc);

        var footnoteRun = RunContaining(bytes, "Se fotnot hos Eva");
        Assert.Single(footnoteRun.Elements<FootnoteReference>());
        Assert.Contains(BodyRuns(bytes), r => r.Elements<Picture>().Any());

        using var reloaded = DocxDocument.Load(new MemoryStream(bytes));
        Assert.Contains(reloaded.Paragraphs, p => p.Text == "Textruta: Eva Ek");
        Assert.Contains(reloaded.Paragraphs, p => p.Text == "Innan och efter");
    }

    [Fact]
    public void TextInHyperlinksFootnotesCommentsHeadersIsEditable()
    {
        using var doc = LoadSample();
        Replace(Para(doc, "Mejla"), "anna.andersson@example.se", "eva.ek@exempel.se");
        Replace(Para(doc, " Källa"), "Erik Svensson", "Olle Berg");
        Replace(Para(doc, "Kontrollera"), "Anna Andersson", "Eva Ek");
        Replace(Para(doc, "Konfidentiellt"), "Anna Andersson", "Eva Ek");
        Replace(Para(doc, "Handläggare"), "Erik Svensson", "Olle Berg");
        Replace(Para(doc, "Ändrad"), "Erik", "Olle");

        using var reloaded = DocxDocument.Load(new MemoryStream(SaveToBytes(doc)));
        var texts = reloaded.Paragraphs.Select(p => p.Text).ToList();
        Assert.Contains("Mejla eva.ek@exempel.se eller se LinkedIn-profil.", texts);
        Assert.Contains(" Källa: Olle Berg", texts);
        Assert.Contains("Kontrollera Eva Ek", texts);
        Assert.Contains("Konfidentiellt - Eva Ek", texts);
        Assert.Contains("Handläggare: Olle Berg", texts);
        Assert.Contains("Ändrad av Olle idag", texts);
    }

    [Fact]
    public void InsertionAtEndAppendsToLastTextRun()
    {
        using var doc = LoadSample();
        var p = Para(doc, "Granskad");
        int len = p.Text.Length;
        p.ApplyReplacements([new TextReplacement(len, len, " Anderzon")]);
        Assert.Equal("Granskad text av Anna Anderzon", p.Text);
        var run = RunContaining(SaveToBytes(doc), "Anna Anderzon");
        Assert.NotNull(run.RunProperties?.Bold); // went into the bold "Anna" run, not the comment-reference run
    }

    [Fact]
    public void InsertionIntoEmptyParagraphCreatesRun()
    {
        using var doc = LoadSample();
        var empty = doc.Paragraphs.First(p => p.Text.Length == 0);
        empty.ApplyReplacements([new TextReplacement(0, 0, "Ny")]);
        Assert.Equal("Ny", empty.Text);
    }

    [Fact]
    public void MultipleReplacementsUseOriginalOffsets()
    {
        using var doc = LoadSample();
        var p = Para(doc, "Klienten");
        string text = p.Text;
        int a = text.IndexOf("Anna Andersson", StringComparison.Ordinal);
        int b = text.IndexOf("Anna arbetar", StringComparison.Ordinal);
        int c = text.IndexOf("Volvo AB", StringComparison.Ordinal);
        p.ApplyReplacements([
            new TextReplacement(a, a + 14, "Eva Ek"),
            new TextReplacement(c, c + 8, "Saab AB"),
            new TextReplacement(b, b + 4, "Eva"),
        ]);
        Assert.Equal(
            text.Replace("Anna Andersson", "Eva Ek", StringComparison.Ordinal).Replace("Anna arbetar", "Eva arbetar", StringComparison.Ordinal).Replace("Volvo AB", "Saab AB", StringComparison.Ordinal),
            p.Text);
    }

    [Fact]
    public void InvalidReplacementsThrow()
    {
        using var doc = LoadSample();
        var p = Para(doc, "Telefon");
        Assert.Throws<ArgumentOutOfRangeException>(() => p.ApplyReplacements([new TextReplacement(0, 999, "x")]));
        Assert.Throws<ArgumentException>(() => p.ApplyReplacements([new TextReplacement(0, 5, "x"), new TextReplacement(3, 7, "y")]));
        Assert.Equal("Telefon: 070-123 45 67", p.Text);
    }

    [Fact]
    public void DiffBasedRestoreReproducesNewTextInEveryParagraph()
    {
        var rng = new Random(1234);
        using var doc = LoadSample();
        var expected = new List<string>();
        foreach (var p in doc.Paragraphs)
        {
            string old = p.Text;
            string updated = TextDiffTests.Mutate(old, rng);
            p.ApplyReplacements(TextDiff.Replacements(old, updated));
            Assert.Equal(updated, p.Text);
            expected.Add(updated);
        }
        using var reloaded = DocxDocument.Load(new MemoryStream(SaveToBytes(doc)));
        Assert.Equal(expected, reloaded.Paragraphs.Select(p => p.Text));
    }

    [Fact]
    public void HyperlinkTargetsAreRewrittenAndFileReopens()
    {
        using var doc = LoadSample();
        Assert.Equal([DocxFixtures.MailtoTarget, DocxFixtures.LinkedInTarget], doc.HyperlinkTargets);

        doc.ReplaceInHyperlinkTargets([
            ("Anna", "Fel"), // shorter: must lose to the longer matches below
            ("Anna.Andersson@Example.se", "åsa.öberg@exempel.se"),
            ("anna-andersson", "asa-oberg"),
        ]);
        Assert.Equal(["mailto:åsa.öberg@exempel.se", "https://linkedin.com/in/asa-oberg"], doc.HyperlinkTargets);

        var bytes = SaveToBytes(doc);
        using (var raw = WordprocessingDocument.Open(new MemoryStream(bytes), false))
        {
            var main = raw.MainDocumentPart!;
            foreach (var link in main.Document!.Body!.Descendants<Hyperlink>())
            {
                Assert.Contains(main.HyperlinkRelationships, r => r.Id == link.Id?.Value);
            }
        }

        using var reloaded = DocxDocument.Load(new MemoryStream(bytes));
        Assert.Equal(["mailto:åsa.öberg@exempel.se", "https://linkedin.com/in/asa-oberg"], reloaded.HyperlinkTargets);

        // and back (restore direction)
        reloaded.ReplaceInHyperlinkTargets([("åsa.öberg@exempel.se", "anna.andersson@example.se"), ("asa-oberg", "anna-andersson")]);
        Assert.Equal([DocxFixtures.MailtoTarget, DocxFixtures.LinkedInTarget], reloaded.HyperlinkTargets);
    }

    [Fact]
    public void ScrubMetadataClearsAuthorAndCompany()
    {
        using var doc = LoadSample();
        doc.ScrubMetadata();
        var bytes = SaveToBytes(doc);

        using var raw = WordprocessingDocument.Open(new MemoryStream(bytes), false);
        Assert.True(string.IsNullOrEmpty(raw.PackageProperties.Creator));
        Assert.True(string.IsNullOrEmpty(raw.PackageProperties.LastModifiedBy));
        Assert.True(string.IsNullOrEmpty(raw.PackageProperties.Title));
        var app = raw.ExtendedFilePropertiesPart!.Properties!;
        Assert.Null(app.Company);
        Assert.Null(app.Manager);
        var comment = raw.MainDocumentPart!.WordprocessingCommentsPart!.Comments!.Elements<Comment>().Single();
        Assert.Equal("Author", comment.Author?.Value);
        Assert.Equal("A", comment.Initials?.Value);
        Assert.All(raw.MainDocumentPart.Document!.Body!.Descendants<InsertedRun>(), r => Assert.Equal("Author", r.Author?.Value));

        foreach (var part in raw.GetAllParts())
        {
            using var reader = new StreamReader(part.GetStream());
            string xml = reader.ReadToEnd();
            Assert.DoesNotContain("Lisa Granskare", xml, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void SaveLoadRoundTripKeepsTexts()
    {
        using var doc = LoadSample();
        using var reloaded = DocxDocument.Load(new MemoryStream(SaveToBytes(doc)));
        Assert.Equal(DocxFixtures.SampleTexts, reloaded.Paragraphs.Select(p => p.Text));
    }

    [Fact]
    public void LoadFromPathNeverModifiesTheSourceFile()
    {
        string dir = Directory.CreateTempSubdirectory("pseudo-docx-").FullName;
        try
        {
            string src = Path.Combine(dir, "in.docx");
            string dst = Path.Combine(dir, "out.docx");
            File.WriteAllBytes(src, DocxFixtures.Sample());
            byte[] before = File.ReadAllBytes(src);
            using (var doc = DocxDocument.Load(src))
            {
                Replace(Para(doc, "Klienten"), "Anna", "Eva");
                doc.ScrubMetadata();
                doc.Save(dst);
            }
            Assert.Equal(before, File.ReadAllBytes(src));
            using var output = DocxDocument.Load(dst);
            Assert.StartsWith("Klienten Eva Andersson", Para(output, "Klienten").Text, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void EditedOutputIntroducesNoValidationErrors()
    {
        byte[] input = DocxFixtures.Sample();
        var rng = new Random(99);
        using var doc = DocxDocument.Load(new MemoryStream(input));
        foreach (var p in doc.Paragraphs)
        {
            string old = p.Text;
            p.ApplyReplacements(TextDiff.Replacements(old, TextDiffTests.Mutate(old, rng)));
        }
        doc.ReplaceInHyperlinkTargets([("anna.andersson@example.se", "åsa.öberg@exempel.se"), ("anna-andersson", "asa-oberg")]);
        doc.ScrubMetadata();
        byte[] output = SaveToBytes(doc);

        var inputErrors = ValidationErrors(input);
        var outputErrors = ValidationErrors(output);
        Assert.Empty(outputErrors.Except(inputErrors));
    }

    [Fact]
    public void AlternateContentTextBoxYieldsBothCopiesAndSurvivesEdits()
    {
        const string xml =
            "<w:p xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\" xmlns:mc=\"http://schemas.openxmlformats.org/markup-compatibility/2006\" " +
            "xmlns:wps=\"http://schemas.microsoft.com/office/word/2010/wordprocessingShape\" xmlns:wp=\"http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing\" " +
            "xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" xmlns:v=\"urn:schemas-microsoft-com:vml\" mc:Ignorable=\"wps\">" +
            "<w:r><w:t xml:space=\"preserve\">Ruta: </w:t></w:r>" +
            "<w:r><mc:AlternateContent><mc:Choice Requires=\"wps\"><w:drawing><wp:anchor distT=\"0\" distB=\"0\" distL=\"0\" distR=\"0\" simplePos=\"0\" relativeHeight=\"1\" behindDoc=\"0\" locked=\"0\" layoutInCell=\"1\" allowOverlap=\"1\">" +
            "<wp:simplePos x=\"0\" y=\"0\"/><wp:positionH relativeFrom=\"column\"><wp:posOffset>0</wp:posOffset></wp:positionH><wp:positionV relativeFrom=\"paragraph\"><wp:posOffset>0</wp:posOffset></wp:positionV>" +
            "<wp:extent cx=\"914400\" cy=\"457200\"/><wp:wrapNone/><wp:docPr id=\"1\" name=\"Textruta 1\"/>" +
            "<a:graphic><a:graphicData uri=\"http://schemas.microsoft.com/office/word/2010/wordprocessingShape\"><wps:wsp><wps:spPr/>" +
            "<wps:txbx><w:txbxContent><w:p><w:r><w:t>Erik Svensson</w:t></w:r></w:p></w:txbxContent></wps:txbx><wps:bodyPr/></wps:wsp></a:graphicData></a:graphic></wp:anchor></w:drawing></mc:Choice>" +
            "<mc:Fallback><w:pict><v:shape id=\"tb2\" style=\"width:72pt;height:36pt\"><v:textbox><w:txbxContent><w:p><w:r><w:t>Erik Svensson</w:t></w:r></w:p></w:txbxContent></v:textbox></v:shape></w:pict></mc:Fallback></mc:AlternateContent></w:r>" +
            "<w:r><w:t xml:space=\"preserve\"> slut</w:t></w:r></w:p>";

        byte[] input;
        using (var ms = new MemoryStream())
        {
            ms.Write(DocxFixtures.Sample());
            using (var raw = WordprocessingDocument.Open(ms, true))
            {
                var body = raw.MainDocumentPart!.Document!.Body!;
                body.InsertBefore(new Paragraph(xml), body.GetFirstChild<SectionProperties>());
            }
            input = ms.ToArray();
        }

        using var doc = DocxDocument.Load(new MemoryStream(input));
        Assert.Contains(doc.Paragraphs, p => p.Text == "Ruta:  slut");
        var copies = doc.Paragraphs.Where(p => p.Text == "Erik Svensson" && p != doc.Paragraphs[7]).ToList();
        Assert.Equal(2, copies.Count); // mc:Choice and mc:Fallback
        foreach (var copy in copies)
        {
            Replace(copy, "Erik Svensson", "Olle Berg");
        }
        Replace(Para(doc, "Ruta:"), "slut", "end");
        var output = SaveToBytes(doc);

        using var reloaded = DocxDocument.Load(new MemoryStream(output));
        Assert.Equal(2, reloaded.Paragraphs.Count(p => p.Text == "Olle Berg"));
        Assert.Contains(reloaded.Paragraphs, p => p.Text == "Ruta:  end");
        Assert.Empty(ValidationErrors(output).Except(ValidationErrors(input)));
    }

    private static List<string> ValidationErrors(byte[] bytes)
    {
        using var doc = WordprocessingDocument.Open(new MemoryStream(bytes), false);
        return new OpenXmlValidator(FileFormatVersions.Microsoft365).Validate(doc)
            .Select(e => $"{e.Part?.Uri} {e.Id}: {e.Description}")
            .Distinct()
            .ToList();
    }
}
