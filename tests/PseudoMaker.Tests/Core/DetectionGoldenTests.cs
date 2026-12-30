using System.Text.Json;
using PseudoMaker.Core.Detection;
using PseudoMaker.Models;

namespace PseudoMaker.Tests.Core;

/// <summary>
/// The Python reference is the floor. Names, companies and places must match it exactly;
/// every number it finds must be covered too. .NET may find more numbers: what it should find
/// is in <see cref="IdCorpusTests"/>.
/// </summary>
public class DetectionGoldenTests(ITestOutputHelper output)
{
    static readonly HashSet<string> NameTypes = ["PERSON", "COMPANY", "CITY", "STREET"];

    // The int8 model rounds differently on different processors, so scores drift while labels don't.
    const double ScoreTolerance = 0.15;

    static string Row(JsonElement r) => $"{r[0].GetInt32()}-{r[1].GetInt32()} {r[2].GetString()} '{r[3].GetString()}' {r[5].GetString()}";
    static string Row(Span s) => $"{s.Start}-{s.End} {s.Type} '{s.Value}' {s.Source}";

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
            var w = want.Where(r => NameTypes.Contains(r[2].GetString()!)).Select(Row).ToList();
            var g = got.Where(s => NameTypes.Contains(s.Type)).Select(Row).ToList();
            if (!w.SequenceEqual(g))
                diffs.Add($"NAMES [{texts[i]}]\n  python: {string.Join(" | ", w)}\n  dotnet: {string.Join(" | ", g)}");
            foreach (var r in want.Where(r => !NameTypes.Contains(r[2].GetString()!)))
                if (!got.Any(s => s.Start <= r[0].GetInt32() && r[1].GetInt32() <= s.End))
                    diffs.Add($"MISSED [{texts[i]}]\n  python: {Row(r)}\n  dotnet: {string.Join(" | ", got.Select(Row))}");
            foreach (var r in want)
                if (got.FirstOrDefault(s => Row(s) == Row(r)) is { Source: "ner" } same) maxConf = Math.Max(maxConf, Math.Abs(same.Confidence - r[4].GetDouble()));
        }
        output.WriteLine($"{docName}: {texts.Count} lines, {diffs.Count} differences, max confidence diff {maxConf:G3}");
        foreach (var d in diffs.Take(40)) output.WriteLine(d);
        Assert.Empty(diffs);
        var total = spans.Sum(s => s.Count);
        Assert.True(total >= texts.Count / 2, $"only {total} spans compared");
        Assert.True(maxConf < ScoreTolerance, $"confidence differs by {maxConf}");
    }
}
