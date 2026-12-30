using System.Text.Json;
using PseudoMaker.Core.Mapping;
using PseudoMaker.Core.Restore;

namespace PseudoMaker.Tests.Core;

/// <summary>
/// Restore of Python-made cleaned texts and mappings gives at least what Python's restore gives. Python leaves
/// a misspelled name when the correct one is also in the text; <see cref="LeftByPython"/> lists those.
/// </summary>
public class RestoreGoldenTests
{
    static readonly (string Left, string Original)[] LeftByPython =
        [("Anders Gunnarssno", "Anders Wikström"), ("Karl-Johan Söderstrmö", "Karl-Johan Nyström")];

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

        var expected = LeftByPython.Aggregate(c.GetProperty("restored").GetString()!, (t, x) => t.Replace(x.Left, x.Original));
        Assert.Equal(expected, restored);
        if (variant == "unchanged") Assert.Equal(d.GetProperty("original").GetString(), restored);
        var want = c.GetProperty("report");
        // A name Python restored in part counts as exact there and as fuzzy here, so compare the sums.
        Assert.Equal(
            Totals(want.GetProperty("exact").EnumerateArray().Select(h => (h.GetProperty("entry_id").GetString()!, h.GetProperty("count").GetInt32())),
                want.GetProperty("fuzzy").EnumerateArray().Select(h => h.GetProperty("entry_id").GetString()!)),
            Totals(report.Exact.Select(h => (h.EntryId, h.Count)), report.Fuzzy.Select(h => h.EntryId)));
        Assert.Empty(want.GetProperty("fuzzy").EnumerateArray().Select(h => h.GetProperty("entry_id").GetString()).Except(report.Fuzzy.Select(h => h.EntryId)));
        Assert.Empty(report.Missing.Select(h => h.EntryId).Except(want.GetProperty("missing").EnumerateArray().Select(h => h.GetProperty("entry_id").GetString()!)));
    }

    static List<string> Totals(IEnumerable<(string Id, int Count)> exact, IEnumerable<string> fuzzy) =>
        [.. exact.Concat(fuzzy.Select(id => (id, 1))).GroupBy(x => x.Item1).Select(g => $"{g.Key}:{g.Sum(x => x.Item2)}").Order(StringComparer.Ordinal)];
}
