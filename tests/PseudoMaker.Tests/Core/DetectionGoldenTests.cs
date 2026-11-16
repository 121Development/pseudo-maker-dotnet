using System.Text.Json;
using PseudoMaker.Core.Detection;
using PseudoMaker.Models;

namespace PseudoMaker.Tests.Core;

/// <summary>Detection must reproduce the Python reference (KB-BERT + Rampart + rules, no spaCy) exactly.</summary>
public class DetectionGoldenTests(ITestOutputHelper output)
{
    static string Row(JsonElement r) => $"{r[0].GetInt32()}-{r[1].GetInt32()} {r[2].GetString()} '{r[3].GetString()}' {r[5].GetString()}";
    static string Row(Span s) => $"{s.Start}-{s.End} {s.Type} '{s.Value}' {s.Source}";
    static string CRow(JsonElement r) => $"{r[0].GetInt32()}-{r[1].GetInt32()} {r[2].GetString()} '{r[3].GetString()}' {r[5].GetString()}";
    static string CRow(Candidate c) => $"{c.Start}-{c.End} {c.Type} '{c.Value}' {c.Reason}";

    [Theory]
    [InlineData("gold")]
    [InlineData("heldout")]
    [InlineData("heldout2")]
    [InlineData("cv")]
    [InlineData("edge")]
    public void MatchesPython(string docName)
    {
        if (!ModelLocator.Available(ModelLocator.KbNer) || !ModelLocator.Available(ModelLocator.Rampart))
            Assert.Skip("models not installed");
        using var doc = JsonDocument.Parse(File.ReadAllBytes(TestPaths.Golden("detect.json")));
        var lines = doc.RootElement.GetProperty(docName).EnumerateArray().ToList();
        var texts = lines.Select(l => l.GetProperty("text").GetString()!).ToList();

        var pipeline = new DetectionPipeline();
        var detected = pipeline.DetectMany(texts);
        var spans = DetectionPipeline.PropagatePersonNames(texts, [.. detected.Select(d => d.Spans)]);

        var diffs = new List<string>();
        double maxConf = 0;
        for (var i = 0; i < texts.Count; i++)
        {
            var want = lines[i].GetProperty("spans").EnumerateArray().ToList();
            var got = spans[i];
            var w = want.Select(Row).ToList();
            var g = got.Select(Row).ToList();
            if (!w.SequenceEqual(g))
                diffs.Add($"SPANS [{texts[i]}]\n  python: {string.Join(" | ", w)}\n  dotnet: {string.Join(" | ", g)}");
            else
                for (var k = 0; k < got.Count; k++) maxConf = Math.Max(maxConf, Math.Abs(got[k].Confidence - want[k][4].GetDouble()));
            var wc = lines[i].GetProperty("candidates").EnumerateArray().Select(CRow).ToList();
            var gc = DetectionPipeline.FilterCandidates(got, detected[i].Candidates).Select(CRow).ToList();
            if (!wc.SequenceEqual(gc))
                diffs.Add($"CANDS [{texts[i]}]\n  python: {string.Join(" | ", wc)}\n  dotnet: {string.Join(" | ", gc)}");
        }
        output.WriteLine($"{docName}: {texts.Count} lines, {diffs.Count} differences, max confidence diff {maxConf:G3}");
        foreach (var d in diffs.Take(40)) output.WriteLine(d);
        Assert.Empty(diffs);
        var total = spans.Sum(s => s.Count);
        Assert.True(total >= texts.Count / 2, $"only {total} spans compared");
        Assert.True(maxConf < 2e-3, $"confidence differs by {maxConf}");
    }
}
