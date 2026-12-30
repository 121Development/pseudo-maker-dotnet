using System.Text;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using DocumentFormat.OpenXml.Wordprocessing;
using PseudoMaker.Core.Detection;
using PseudoMaker.Core.Mapping;
using PseudoMaker.Core.Orchestration;
using PseudoMaker.Docx;
using C = DocumentFormat.OpenXml.Drawing.Charts;
using Cp = DocumentFormat.OpenXml.CustomProperties;
using Dw = DocumentFormat.OpenXml.Drawing.Wordprocessing;

namespace PseudoMaker.Tests.Docx;

/// <summary>Personal data in places of a Word file the reader never sees must not survive cleaning.</summary>
public class HiddenTextTests
{
    // Rules only: the test must not depend on the models. People are added by hand, as in the UI.
    static readonly DetectionPipeline Rules = new(NerMode.Off, EnglishMode.Off);

    static readonly string[] Secrets =
        ["Lindqvist", "lindqvist", "Hemlighet", "Flyttad Person", "Nordström", "Raderad", "Mallkatalog", "Variabelvärde"];

    static byte[] Sample()
    {
        using var stream = new MemoryStream();
        using (var doc = WordprocessingDocument.Create(stream, WordprocessingDocumentType.Document))
        {
            var main = doc.AddMainDocumentPart();
            var body = new Body();
            main.Document = new Document(body);
            Paragraph P(params OpenXmlElement[] children) => body.AppendChild(new Paragraph(children));
            static Run R(string t) => new(new Text(t) { Space = SpaceProcessingModeValues.Preserve });

            P(R("Anna Lindqvist arbetar på Nordström Bygg AB."));
            P(R("Ansvarig: "), new DeletedRun(new Run(new DeletedText("Gunnar Hemlighet"))) { Author = "x", Id = "1" });
            P(new MoveFromRun(new Run(new DeletedText("Flyttad Person"))) { Author = "x", Id = "2" }, new MoveToRun(R("Kvar på nytt ställe")) { Author = "x", Id = "3" });
            body.AppendChild(new Table(
                new TableProperties(new TableWidth { Width = "0", Type = TableWidthUnitValues.Auto }), new TableGrid(new GridColumn()),
                new TableRow(new TableCell(new Paragraph(R("Rad ett")))),
                new TableRow(new TableRowProperties(new Deleted { Author = "x", Id = "4" }),
                    new TableCell(new Paragraph(new DeletedRun(new Run(new DeletedText("Raderad rad"))) { Author = "x", Id = "5" })))));
            main.AddHyperlinkRelationship(new Uri("https://www.linkedin.com/in/anna-lindqvist"), true, "rIdL");
            main.AddHyperlinkRelationship(new Uri("mailto:anna.lindqvist@nordstrom.se"), true, "rIdM");
            P(new Hyperlink(R("LinkedIn")) { Id = "rIdL", Tooltip = "Anna Lindqvist på LinkedIn" }, R(" och "), new Hyperlink(R("mejla mig")) { Id = "rIdM" });
            P(new Run(new Drawing(new Dw.Inline(
                new Dw.Extent { Cx = 1, Cy = 1 }, new Dw.DocProperties { Id = 1, Name = "anna_lindqvist.jpg", Description = "Foto av Anna Lindqvist", Title = "Porträtt" },
                new DocumentFormat.OpenXml.Drawing.Graphic(new DocumentFormat.OpenXml.Drawing.GraphicData { Uri = "x" })))));

            var chart = main.AddNewPart<ChartPart>();
            chart.ChartSpace = new C.ChartSpace(
                new C.Chart(new C.PlotArea(new C.Layout(), new C.PieChart(new C.PieChartSeries(new C.Index { Val = 0 }, new C.Order { Val = 0 },
                    new C.SeriesText(new C.StringReference(new C.Formula("A1"), new C.StringCache(new C.PointCount { Val = 1 }, new C.StringPoint(new C.NumericValue("Nordström Bygg AB")) { Index = 0 }))))))),
                new C.ExternalData { Id = "rIdX" });
            chart.AddEmbeddedPackagePart("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "rIdX").FeedData(new MemoryStream([1, 2, 3]));

            doc.AddCustomFilePropertiesPart().Properties = new Cp.Properties(new Cp.CustomDocumentProperty(
                new DocumentFormat.OpenXml.VariantTypes.VTLPWSTR("Nordström Bygg")) { FormatId = "{D5CDD505-2E9C-101B-9397-08002B2CF9AE}", PropertyId = 2, Name = "Kund" });
            main.AddCustomXmlPart(CustomXmlPartType.CustomXml).FeedData(new MemoryStream(Encoding.UTF8.GetBytes(
                "<cover><author>Anna Lindqvist</author><company>Nordström Bygg AB</company></cover>")));
            var settings = main.AddNewPart<DocumentSettingsPart>();
            settings.AddExternalRelationship("http://schemas.openxmlformats.org/officeDocument/2006/relationships/attachedTemplate", new Uri("file:///C:/Users/Mallkatalog/mall.dotx"), "rIdT");
            settings.Settings = new Settings(new AttachedTemplate { Id = "rIdT" }, new DocumentVariables(new DocumentVariable { Name = "v", Val = "Variabelvärde" }));
        }
        return stream.ToArray();
    }

    static string Everything(byte[] docx) => string.Join("\n", DocxDocument.AllText(docx).Select(p => p.Text));

    [Fact]
    public void NothingRealIsLeftAnywhereInTheCleanedFile()
    {
        Assert.All(Secrets, s => Assert.Contains(s, Everything(Sample())));
        using var session = CleanSession.Preview("a.docx", Sample(), Rules, seed: 1);
        Assert.True(session.AddTerm("Anna Lindqvist", "PERSON") >= 3); // body, tooltip, alt text, custom XML

        var (cleaned, _) = session.Finalize();

        var text = Everything(cleaned);
        Assert.All(Secrets, s => Assert.DoesNotContain(s, text));
        Assert.Contains("Kvar på nytt ställe", text);
        Assert.Contains("Rad ett", text);
        Assert.Empty(session.Leftovers);
        using var reopened = WordprocessingDocument.Open(new MemoryStream(cleaned), false);
        Assert.Empty(reopened.MainDocumentPart!.ChartParts.Single().Parts);
        // Same check as for the visible text: the clean-up adds no schema errors.
        static HashSet<string> Errors(byte[] b) { using var d = WordprocessingDocument.Open(new MemoryStream(b), false); return [.. new OpenXmlValidator().Validate(d).Select(e => e.Description)]; }
        Assert.Empty(Errors(cleaned).Except(Errors(Sample())));
    }

    [Fact]
    public void HiddenTextComesBackOnRestore()
    {
        using var session = CleanSession.Preview("a.docx", Sample(), Rules, seed: 2);
        session.AddTerm("Anna Lindqvist", "PERSON");
        var (cleaned, mapping) = session.Finalize();
        var (restored, _) = RestoreService.Restore("a.docx", cleaned, MappingFile.Parse(mapping));
        var text = Everything(restored);
        Assert.Contains("Foto av Anna Lindqvist", text);
        Assert.Contains("https://www.linkedin.com/in/anna-lindqvist", text);
        Assert.Contains("mailto:anna.lindqvist@nordstrom.se", text);
    }

    [Fact]
    public void FinalizeCanRunAgainAfterAnEdit()
    {
        using var session = CleanSession.Preview("a.docx", Sample(), Rules, seed: 3);
        session.Finalize();
        session.AddTerm("Anna Lindqvist", "PERSON");
        Assert.DoesNotContain("Anna Lindqvist", Everything(session.Finalize().Cleaned));
    }

    [Fact]
    public void PreviewShowsHiddenTextOnlyWhereSomethingWasFound()
    {
        using var session = CleanSession.Preview("a.docx", Sample(), Rules, seed: 4);
        var texts = session.DocumentView().Select(p => p.Text).ToList();
        Assert.Contains("https://www.linkedin.com/in/anna-lindqvist", texts);
        Assert.DoesNotContain("Porträtt", texts);
        session.AddTerm("Porträtt", "CUSTOM");
        Assert.Contains("Porträtt", session.DocumentView().Select(p => p.Text));
    }

    [Fact]
    public void LeftoversReportAValueInAPartThatIsNotRewritten()
    {
        // Building blocks (the glossary part) are not rewritten, so the last check must name them.
        using var stream = new MemoryStream();
        stream.Write(Sample());
        using (var doc = WordprocessingDocument.Open(stream, true))
            doc.MainDocumentPart!.AddNewPart<GlossaryDocumentPart>().GlossaryDocument = new GlossaryDocument(new DocParts(new DocPart(
                new DocPartBody(new Paragraph(new Run(new Text("Nordström Bygg ")), new Run(new Text("AB")))))));
        using var session = CleanSession.Preview("a.docx", stream.ToArray(), Rules, seed: 5);
        session.Finalize();
        var left = Assert.Single(session.Leftovers);
        Assert.Equal("Nordström Bygg AB", left.Value);
        Assert.Contains("glossary", left.Where);
    }
}
