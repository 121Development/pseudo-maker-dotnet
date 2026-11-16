using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using Ap = DocumentFormat.OpenXml.ExtendedProperties;
using V = DocumentFormat.OpenXml.Vml;

namespace PseudoMaker.Tests.Docx;

/// <summary>Word documents built in code (no binary fixtures).</summary>
public static class DocxFixtures
{
    public const string MailtoTarget = "mailto:anna.andersson@example.se";
    public const string LinkedInTarget = "https://linkedin.com/in/anna-andersson";

    /// <summary>Expected <c>DocxParagraph.Text</c> values of <see cref="Sample"/>, in order.</summary>
    public static readonly string[] SampleTexts =
    [
        // main document
        "Klientärende",
        "Klienten Anna Andersson har personnummer 850612-1238 och bor på Storgatan 5, 411 23 Göteborg. Anna arbetar hos Volvo AB (organisationsnummer 556036-0793).",
        "Telefon: 070-123 45 67",
        "E-post: anna.andersson@example.se",
        "Plusgiro: 12 34 56-7   Bankgiro: 5402-9706",
        "Mottagare",
        "Belopp",
        "Erik Svensson",
        "5 000 kr",
        "Ansvarig: Erik Svensson ok",
        "Mejla anna.andersson@example.se eller se LinkedIn-profil.",
        "Se fotnot hos Anna",
        "Granskad text av Anna",
        "Före  efter",
        "Textruta: Anna Andersson",
        "Namn:\tAnna\nAndersson slut",
        "Ändrad av Erik idag",
        "Handläggare: Erik Svensson",
        // header, footer
        "Konfidentiellt - Anna Andersson",
        "Sida - Erik Svensson",
        // footnotes: separator, continuation separator, footnote 1
        "",
        "",
        " Källa: Erik Svensson",
        // comments
        "Kontrollera Anna Andersson",
    ];

    /// <summary>
    /// Port of the Python <c>sample_docx</c> fixture (heading, mixed bold runs, table, header)
    /// plus hyperlinks, a footnote, a comment, a text box, tab/break, tracked changes, a content
    /// control and identifying core/app properties.
    /// </summary>
    public static byte[] Sample()
    {
        using var stream = new MemoryStream();
        using (var doc = WordprocessingDocument.Create(stream, WordprocessingDocumentType.Document))
        {
            doc.PackageProperties.Creator = "Anna Andersson";
            doc.PackageProperties.LastModifiedBy = "Erik Svensson";
            doc.PackageProperties.Title = "Ärende Anna Andersson";
            var app = doc.AddExtendedFilePropertiesPart();
            app.Properties = new Ap.Properties(new Ap.Company("Volvo AB"), new Ap.Manager("Erik Svensson"));

            var main = doc.AddMainDocumentPart();
            var mailto = main.AddHyperlinkRelationship(new Uri(MailtoTarget), true);
            var linkedIn = main.AddHyperlinkRelationship(new Uri(LinkedInTarget), true);

            var header = main.AddNewPart<HeaderPart>();
            header.Header = new Header(new Paragraph(R("Konfidentiellt - Anna Andersson")));
            var footer = main.AddNewPart<FooterPart>();
            footer.Footer = new Footer(new Paragraph(R("Sida - Erik Svensson")));

            var footnotes = main.AddNewPart<FootnotesPart>();
            footnotes.Footnotes = new Footnotes(
                new Footnote(new Paragraph(new Run(new SeparatorMark()))) { Type = FootnoteEndnoteValues.Separator, Id = -1 },
                new Footnote(new Paragraph(new Run(new ContinuationSeparatorMark()))) { Type = FootnoteEndnoteValues.ContinuationSeparator, Id = 0 },
                new Footnote(new Paragraph(
                    new Run(new RunProperties(new VerticalTextAlignment { Val = VerticalPositionValues.Superscript }), new FootnoteReferenceMark()),
                    R(" Källa: Erik Svensson"))) { Id = 1 });

            var comments = main.AddNewPart<WordprocessingCommentsPart>();
            comments.Comments = new Comments(
                new Comment(new Paragraph(R("Kontrollera Anna Andersson")))
                {
                    Id = "0",
                    Author = "Lisa Granskare",
                    Initials = "LG",
                    Date = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc),
                });

            var table = new Table(
                new TableProperties(new TableWidth { Type = TableWidthUnitValues.Auto, Width = "0" }),
                new TableGrid(new GridColumn { Width = "4000" }, new GridColumn { Width = "4000" }),
                new TableRow(Cell("Mottagare"), Cell("Belopp")),
                new TableRow(Cell("Erik Svensson"), Cell("5 000 kr")));

            var body = new Body(
                new Paragraph(new ParagraphProperties(new ParagraphStyleId { Val = "Heading1" }), R("Klientärende")),
                new Paragraph(
                    R("Klienten ", bold: false),
                    R("Anna Andersson", bold: true),
                    R(" har personnummer 850612-1238 och bor på Storgatan 5, 411 23 Göteborg. "),
                    R("Anna", bold: true),
                    R(" arbetar hos Volvo AB (organisationsnummer 556036-0793).")),
                new Paragraph(R("Telefon: 070-123 45 67")),
                new Paragraph(R("E-post: anna.andersson@example.se")),
                new Paragraph(R("Plusgiro: 12 34 56-7   Bankgiro: 5402-9706")),
                table,
                new Paragraph(R("Ansvarig: "), R("Erik Svensson", italic: true), R(" ok")),
                new Paragraph(
                    R("Mejla "),
                    new Hyperlink(new Run(new RunProperties(new RunStyle { Val = "Hyperlink" }), T("anna.andersson@example.se"))) { Id = mailto.Id },
                    R(" eller se "),
                    new Hyperlink(R("LinkedIn-profil")) { Id = linkedIn.Id },
                    R(".")),
                new Paragraph(new Run(T("Se fotnot hos Anna"), new FootnoteReference { Id = 1 })),
                new Paragraph(
                    new CommentRangeStart { Id = "0" },
                    R("Granskad text av "),
                    R("Anna", bold: true),
                    new CommentRangeEnd { Id = "0" },
                    new Run(new CommentReference { Id = "0" })),
                new Paragraph(
                    R("Före "),
                    new Run(new Picture(new V.Shape(new V.TextBox(new TextBoxContent(new Paragraph(R("Textruta: Anna Andersson")))))
                    {
                        Id = "tb1",
                        Style = "width:100pt;height:50pt",
                    })),
                    R(" efter")),
                new Paragraph(new Run(
                    T("Namn:"), new TabChar(), T("Anna"), new Break(), T("Andersson"),
                    new Break { Type = BreakValues.Page }, T(" slut"))),
                new Paragraph(
                    R("Ändrad av "),
                    new InsertedRun(R("Erik")) { Id = "1", Author = "Lisa Granskare", Date = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc) },
                    new DeletedRun(new Run(new DeletedText("Anna"))) { Id = "2", Author = "Lisa Granskare", Date = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc) },
                    R(" idag")),
                new Paragraph(
                    R("Handläggare: "),
                    new SdtRun(new SdtProperties(new SdtAlias { Val = "Namn" }), new SdtContentRun(R("Erik Svensson")))),
                new SectionProperties(
                    new HeaderReference { Type = HeaderFooterValues.Default, Id = main.GetIdOfPart(header) },
                    new FooterReference { Type = HeaderFooterValues.Default, Id = main.GetIdOfPart(footer) }));
            main.Document = new Document(body);
        }
        return stream.ToArray();
    }

    private static TableCell Cell(string text) => new(new Paragraph(R(text)));

    private static Text T(string text) => new(text) { Space = SpaceProcessingModeValues.Preserve };

    private static Run R(string text, bool? bold = null, bool italic = false)
    {
        var run = new Run();
        if (bold is not null || italic)
        {
            var props = new RunProperties();
            if (bold is { } b)
            {
                props.Append(new Bold { Val = b });
            }
            if (italic)
            {
                props.Append(new Italic());
            }
            run.Append(props);
        }
        run.Append(T(text));
        return run;
    }
}
