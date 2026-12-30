using System.Text;
using System.Text.RegularExpressions;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using PseudoMaker.Core.Detection;
using PseudoMaker.Core.Mapping;
using PseudoMaker.Core.Orchestration;
using PseudoMaker.Core.Substitution;
using PseudoMaker.Core.Text;
using PseudoMaker.Models;

namespace PseudoMaker.Tests.Core;

/// <summary>
/// Whole contracts, forms, invoices and letters with every identifying value marked as ⟦TYPE:value⟧. ⟦OPT:…⟧ may be
/// replaced or not; all other text must stay. Written without knowledge of the rules. Set D is
/// adversarial: people named "Will Price" and "Björn Ek" beside colours, woods and job titles.
/// </summary>
public class FormCorpusTests(ITestOutputHelper output)
{
    static readonly Regex Mark = new("⟦([A-Z_]+):([^⟧\n]*)⟧");
    static readonly Lazy<DetectionPipeline> Pipeline = new(() => new DetectionPipeline());

    // The floors leave room for processors that round the int8 model differently.
    [Theory]
    [InlineData("A", 98.5, 97)]
    [InlineData("B", 98.5, 97)]
    [InlineData("C", 98.5, 97)]
    [InlineData("D", 95.5, 82)]
    [InlineData("E", 98.5, 96)]
    [InlineData("F", 97.5, 91)]
    public void FindsTheMarkedValuesAndLeavesTheRest(string set, double recall, double precision)
    {
        if (!ModelLocator.Available(ModelLocator.KbNer) || !ModelLocator.Available(ModelLocator.Rampart)) Assert.Skip("models not installed");
        int values = 0, found = 0, replaced = 0, wrong = 0;
        var log = new List<string>();
        foreach (var file in Directory.GetFiles(TestPaths.Data(Path.Combine("forms", set)), "*.md").Order())
        {
            var texts = new List<string>();
            var marks = new List<List<(int Start, int End, bool Optional)>>();
            foreach (var line in File.ReadAllText(file).ReplaceLineEndings("\n").Split('\n').Where(l => l.Length > 0))
            {
                var (text, at, own) = (new StringBuilder(), 0, new List<(int, int, bool)>());
                foreach (Match m in Mark.Matches(line))
                {
                    text.Append(line, at, m.Index - at);
                    own.Add((text.Length, text.Length + m.Groups[2].Length, m.Groups[1].Value == "OPT"));
                    text.Append(m.Groups[2].Value);
                    at = m.Index + m.Length;
                }
                texts.Add(text.Append(line, at, line.Length - at).ToString());
                marks.Add(own);
            }
            var detected = Pipeline.Value.DetectMany(texts);
            var spans = DetectionPipeline.PropagateValues(texts, DetectionPipeline.PropagatePersonNames(texts, [.. detected.Select(d => d.Spans)]));
            for (var i = 0; i < texts.Count; i++)
            {
                bool Uncovered(int start, int end, Func<int, bool> covered) =>
                    Enumerable.Range(start, end - start).Any(k => char.IsLetterOrDigit(texts[i][k]) && !covered(k));
                foreach (var m in marks[i].Where(m => !m.Optional))
                {
                    values++;
                    // "Ms El-Amin": the title may stay.
                    var title = Regex.Match(texts[i][m.Start..m.End], @"^(?:Ms|Mr|Mrs|Dr|Miss|Fru|Herr)\.? ").Length;
                    if (!Uncovered(m.Start + title, m.End, k => spans[i].Any(s => s.Start <= k && k < s.End))) found++;
                    else log.Add($"missed '{texts[i][m.Start..m.End]}' in {set}/{Path.GetFileName(file)}: {texts[i]}");
                }
                foreach (var s in spans[i])
                {
                    replaced++;
                    if (!Uncovered(s.Start, s.End, k => marks[i].Any(m => m.Start <= k && k < m.End))) continue;
                    wrong++;
                    log.Add($"replaced {s.Type} '{s.Value}' in {set}/{Path.GetFileName(file)}: {texts[i]}");
                }
            }
        }
        double gotRecall = 100.0 * found / values, gotPrecision = 100.0 * (replaced - wrong) / replaced;
        output.WriteLine($"{set}: found {found} of {values} ({gotRecall:F1}%), {wrong} of {replaced} replacements wrong ({gotPrecision:F1}% right)");
        log.ForEach(output.WriteLine);
        Assert.True(gotRecall >= recall && gotPrecision >= precision, $"found {gotRecall:F1}% (floor {recall}), right {gotPrecision:F1}% (floor {precision})\n" + string.Join("\n", log));
    }

    static readonly DetectionPipeline Rules = new(NerMode.Off, EnglishMode.Off);

    [Theory]
    [InlineData("| **Employee number** | 40718 |", "40718", "ID_NUMBER")]
    [InlineData("**Contract no:** VPA-2026-004817", "VPA-2026-004817", "ID_NUMBER")]
    [InlineData("refunds go to clearing number 8327-9, account number 904 118 273-6", "8327-9", "BANK_ACCOUNT")]
    [InlineData("| Ärendenummer | DB 1842-26 |", "DB 1842-26", "CASE_NUMBER")]
    [InlineData("Use reference TN-64/812 on each order.", "TN-64/812", "ID_NUMBER")]
    [InlineData("I live at Storgatan 5, apartment 1302.", "1302", "ID_NUMBER")]
    [InlineData("Granskat enligt VÄR/26/944 i går.", "VÄR/26/944", "ID_NUMBER")]
    [InlineData("Portkod 8174# lämnas till tekniker.", "8174#", "SECRET")]
    [InlineData("| Adress | Purjepolku 12, 20100 Turku |", "20100", "POSTAL_CODE")]
    [InlineData("Claim no. EXP:2025:0614", "EXP:2025:0614", "ID_NUMBER")]
    [InlineData("- Card ending 4242", "4242", "ID_NUMBER")]
    public void LabelsAndCodesAreRead(string text, string value, string type) => Assert.Contains(Rules.Detect(text), s => s.Value == value && s.Type == type);

    [Theory]
    [InlineData("Certified to ISO-27001-2022, EN-1090-2 and SFS-2018-218.")]
    [InlineData("| Version number | 2.4.1 |")]
    [InlineData("Model: 737-800-MAX")]
    [InlineData("We stock A4-80-100 bolts.")]
    [InlineData("Section 12, 2025 Edition")]
    [InlineData("| Model no. | XC60-B5 |")]
    [InlineData("| Saldo på lönekonto | 38 460,00 |")]
    [InlineData("The Q3-2026 report covers A4 and B2B sales.")]
    public void PublicCodesAndAmountsStay(string text) => Assert.Empty(Rules.Detect(text));

    /// <summary>The filters for headings, colours and products must not hide a name that a model found.</summary>
    [Theory]
    [InlineData("I called Mr Baker yesterday.", "Baker")]
    [InlineData("I called Mr Hall yesterday.", "Hall")]
    [InlineData("Språklärare: Anna Svensson", "Anna Svensson")]
    [InlineData("Language teacher: Sarah Johnson", "Sarah Johnson")]
    [InlineData("She lives at Ford Road.", "Ford Road")]
    [InlineData("I spoke to Ford Prescott yesterday.", "Ford Prescott")]
    [InlineData("Make: Erik", "Erik")]
    [InlineData("Vehicle location: Huddersfield", "Huddersfield")]
    [InlineData("Jag talade med Bror igår.", "Bror")]
    [InlineData("| Item | Colour | Owner | Qty |\n|---|---|---|---|\n|Car||Sarah Johnson|1|", "Sarah Johnson")]
    [InlineData("She studied at the University of Edinburgh.", "Edinburgh")]
    public void FiltersKeepRealNames(string text, string value)
    {
        if (!ModelLocator.Available(ModelLocator.KbNer) || !ModelLocator.Available(ModelLocator.Rampart)) Assert.Skip("models not installed");
        var found = Pipeline.Value.DetectMany(text.Split('\n')).SelectMany(d => d.Spans);
        Assert.Contains(found, s => s.Value.Contains(value, StringComparison.Ordinal));
    }

    [Fact]
    public void AnEndlessTableLineIsNoProblem()
    {
        var spaces = new string(' ', 50_000);
        Assert.Equal(2, Fields.Of(["|x|", spaces + "--|x"]).Count);
        Assert.NotNull(Rules.Detect("|" + spaces + "| Employee number " + spaces + "|"));
    }

    [Theory]
    [InlineData("14 November 2026", @"^\d{1,2} (January|February|March|April|May|June|July|August|September|October|November|December) \d{4}$")]
    [InlineData("14 november 2026", @"^\d{1,2} (januari|februari|mars|april|maj|juni|juli|augusti|september|oktober|november|december) \d{4}$")]
    public void AFakeDateKeepsItsLanguage(string date, string pattern)
    {
        for (var seed = 0; seed < 50; seed++) Assert.Matches(pattern, Fakes.Date(date, new Rng(seed)));
    }

    [Fact]
    public void AnOrderNumberInALinkIsReplaced() =>
        Assert.DoesNotContain("004817", Fakes.Url("https://portal.bilhandel.example/orders/004817", new Rng(3)));

    /// <summary>In Word every cell is a paragraph of its own, so the label has to come from the table.</summary>
    [Fact]
    public void AWordTableCellIsReadWithItsLabel()
    {
        static TableRow Row(params string[] cells) => new(cells.Select(c => new TableCell(new Paragraph(new Run(new Text(c))))));
        using var ms = new MemoryStream();
        using (var doc = WordprocessingDocument.Create(ms, DocumentFormat.OpenXml.WordprocessingDocumentType.Document))
            doc.AddMainDocumentPart().Document = new Document(new Body(
                new Table(Row("Employee number", "40718"), Row("Floor area", "40719")),
                new Table(Row("Item", "Serial number", "Price"), Row("Piano", "E6048132", "95000"))));
        using var session = CleanSession.Preview("form.docx", ms.ToArray(), Rules, seed: 5);
        var (cleaned, mapping) = session.Finalize();
        using var result = WordprocessingDocument.Open(new MemoryStream(cleaned), false);
        var text = result.MainDocumentPart!.Document!.InnerText;
        Assert.DoesNotContain("40718", text);
        Assert.DoesNotContain("E6048132", text);
        Assert.Contains("40719", text);
        Assert.Contains("95000", text);
        var (restored, _) = RestoreService.Restore("form.docx", cleaned, MappingFile.Parse(mapping));
        using var back = WordprocessingDocument.Open(new MemoryStream(restored), false);
        Assert.Contains("E6048132", back.MainDocumentPart!.Document!.InnerText);
    }
}
