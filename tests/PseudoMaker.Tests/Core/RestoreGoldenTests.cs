using System.Text.Json;
using PseudoMaker.Core.Mapping;
using PseudoMaker.Core.Restore;

namespace PseudoMaker.Tests.Core;

/// <summary>Restore of Python-made cleaned texts and mappings must equal Python's restore, report included.</summary>
public class RestoreGoldenTests
{
    public static TheoryData<string, string> Cases()
    {
        var data = new TheoryData<string, string>();
        foreach (var doc in new[] { "gold", "heldout2", "cv" })
            foreach (var variant in new[] { "unchanged", "llm" }) data.Add(doc, variant);
        return data;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void MatchesPython(string docName, string variant)
    {
        using var json = JsonDocument.Parse(File.ReadAllBytes(TestPaths.Golden("restore.json")));
        var d = json.RootElement.GetProperty(docName);
        var entries = MappingFile.Parse(d.GetProperty("mapping").GetRawText());
        var c = d.GetProperty("cases").EnumerateArray().Single(x => x.GetProperty("variant").GetString() == variant);

        var (restored, report) = Restorer.Restore(c.GetProperty("input").GetString()!, entries);

        Assert.Equal(c.GetProperty("restored").GetString(), restored);
        if (variant == "unchanged") Assert.Equal(d.GetProperty("original").GetString(), restored);
        var want = c.GetProperty("report");
        Assert.Equal(
            want.GetProperty("exact").EnumerateArray().Select(h => $"{h.GetProperty("entry_id")}:{h.GetProperty("count")}"),
            report.Exact.Select(h => $"{h.EntryId}:{h.Count}"));
        Assert.Equal(
            want.GetProperty("fuzzy").EnumerateArray().Select(h => $"{h.GetProperty("entry_id")}:{h.GetProperty("matched_text")}:{h.GetProperty("score").GetDouble():F6}"),
            report.Fuzzy.Select(h => $"{h.EntryId}:{h.MatchedText}:{h.Score:F6}"));
        Assert.Equal(
            want.GetProperty("missing").EnumerateArray().Select(h => h.GetProperty("entry_id").GetString()),
            report.Missing.Select(h => h.EntryId));
    }
}
