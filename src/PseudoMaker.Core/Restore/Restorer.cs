using System.Text;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using PseudoMaker.Core.Mapping;
using PseudoMaker.Core.Swedish;
using PseudoMaker.Core.Text;

namespace PseudoMaker.Core.Restore;

public sealed record ExactHit(
    [property: JsonPropertyName("entry_id")] string EntryId, [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("fake")] string Fake, [property: JsonPropertyName("original")] string Original,
    [property: JsonPropertyName("count")] int Count);

public sealed record FuzzyHit(
    [property: JsonPropertyName("entry_id")] string EntryId, [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("fake")] string Fake, [property: JsonPropertyName("matched_text")] string MatchedText,
    [property: JsonPropertyName("original")] string Original, [property: JsonPropertyName("score")] double Score);

public sealed record MissingHit(
    [property: JsonPropertyName("entry_id")] string EntryId, [property: JsonPropertyName("fake")] string Fake,
    [property: JsonPropertyName("original")] string Original, [property: JsonPropertyName("type")] string Type);

public sealed class RestoreReport
{
    [JsonPropertyName("exact")] public List<ExactHit> Exact { get; } = [];
    [JsonPropertyName("fuzzy")] public List<FuzzyHit> Fuzzy { get; } = [];
    [JsonPropertyName("missing")] public List<MissingHit> Missing { get; } = [];
}

/// <summary>
/// Replace fakes in an LLM's output with the originals:
/// <list type="number">
/// <item>Exact matches of every fake, alias and genitive form (a full fake beats an alias on a tie; longer, then earlier, wins).</item>
/// <item>Fuzzy matches (Indel ratio ≥ threshold) for entries with no exact hit, e.g. a typo the LLM made.</item>
/// <item>Bare first names or surnames the LLM used on its own, when they point to exactly one person.</item>
/// </list>
/// </summary>
public static class Restorer
{
    static readonly HashSet<string> GenitiveTypes = ["PERSON", "COMPANY", "CITY", "STREET"];
    static readonly Regex PartSep = Rx.Py(@"[\s\-]+");
    static readonly Regex NonSpaceRun = Rx.Py(@"\S+");

    /// <summary>(fake part, original part) for each name part of a PERSON entry.</summary>
    static List<(string Fake, string Orig)> PersonPartPairs(MappingRecord e)
    {
        if (e.Type != "PERSON") return [];
        var o = Py.Split(e.Original);
        var f = Py.Split(e.Fake);
        if (o.Length != f.Length || o.Length < 2) return [];
        var outp = new List<(string, string)>();
        for (var i = 0; i < o.Length; i++)
        {
            if (Sv.NameParticles.Contains(Py.Lower(o[i])) || o[i] == f[i]) continue;
            outp.Add((f[i], o[i]));
            var os = o[i].Split('-');
            var fs = f[i].Split('-');
            if (os.Length == fs.Length && os.Length > 1)
                for (var k = 0; k < os.Length; k++)
                    if (fs[k] != os[k]) outp.Add((fs[k], os[k]));
        }
        return outp;
    }

    /// <summary>Per entry: name-part candidates whose fake part points to exactly one original part.</summary>
    static List<(string EntryId, List<(string Fake, string Orig)> Pairs)> UnambiguousPartCandidates(IReadOnlyList<MappingRecord> entries)
    {
        var owners = new OrderedDictionary<string, HashSet<(string Id, string Orig)>>(StringComparer.Ordinal);
        foreach (var e in entries)
            foreach (var (fp, op) in PersonPartPairs(e))
            {
                if (!owners.TryGetValue(fp, out var set)) owners[fp] = set = [];
                set.Add((e.Id, op));
            }
        var fullFakes = entries.Select(e => e.Fake).ToHashSet();
        var outp = new OrderedDictionary<string, List<(string, string)>>(StringComparer.Ordinal);
        foreach (var (fp, set) in owners)
        {
            // Family members share a surname: still unambiguous if all map it to the same original part.
            if (set.Select(s => s.Orig).Distinct().Count() != 1 || fullFakes.Contains(fp)) continue;
            var (id, op) = set.OrderBy(s => s.Id, StringComparer.Ordinal).ThenBy(s => s.Orig, StringComparer.Ordinal).First();
            if (!outp.TryGetValue(id, out var list)) outp[id] = list = [];
            list.Add((fp, op));
        }
        return [.. outp.Select(kv => (kv.Key, kv.Value))];
    }

    /// <summary>[(text to find in the LLM output, original to restore)] for one entry.</summary>
    static List<(string Search, string Replacement)> CandidatesFor(MappingRecord e)
    {
        var outp = new List<(string, string)> { (e.Fake, e.Original) };
        foreach (var (origAlias, fakeAlias) in e.FakeAliases)
            if (!string.IsNullOrEmpty(fakeAlias) && fakeAlias != e.Fake) outp.Add((fakeAlias, origAlias));
        if (GenitiveTypes.Contains(e.Type))
        {
            // The LLM may write "Karin Bergs" even if the source never had a genitive.
            var seen = outp.Select(p => p.Item1).ToHashSet();
            foreach (var (fake, orig) in outp.ToList())
            {
                var g = Sv.Genitive(fake);
                if (g != fake && seen.Add(g)) outp.Add((g, Sv.Genitive(orig)));
            }
        }
        return outp;
    }

    static Regex WordBounded(string needle) => Rx.Py(@"(?<!\w)" + Rx.Escape(needle) + @"(?!\w)");

    static List<(int Start, int End)> FindMatches(string text, string needle)
    {
        if (needle.Length == 0) return [];
        return [.. WordBounded(needle).Matches(text).Select(m => (m.Index, m.Index + m.Length))];
    }

    public static (string Text, RestoreReport Report) Restore(string text, IReadOnlyList<MappingRecord> entries, int fuzzyThreshold = 92)
    {
        var report = new RestoreReport();
        var matched = new HashSet<string>();
        var byId = entries.GroupBy(e => e.Id).ToDictionary(g => g.Key, g => g.Last());

        // Rank 0 = an entity's full fake, 1 = a short form/alias: on an exact tie the full fake wins.
        var ranked = new List<(int Rank, Repl R)>();
        foreach (var e in entries)
            foreach (var (search, repl) in CandidatesFor(e))
            {
                var rank = search == e.Fake ? 0 : 1;
                foreach (var (s, en) in FindMatches(text, search)) ranked.Add((rank, new Repl(s, en, repl, e.Id)));
            }
        var (outText, applied) = ApplySpans(text, [.. ranked.OrderBy(r => r.Rank).Select(r => r.R)]);
        // Count only replacements actually made: "Eva" inside "Eva Berg" is one, not two.
        foreach (var (id, count) in CountByEntry(applied))
        {
            var e = byId[id];
            matched.Add(id);
            report.Exact.Add(new ExactHit(id, e.Type, e.Fake, e.Original, count));
        }

        var unmatched = entries.Where(e => !matched.Contains(e.Id)).ToList();
        if (unmatched.Count > 0)
        {
            var words = NonSpaceRun.Matches(outText).Select(m => m.Value).ToArray();
            // Never fuzzy-match a word that is itself a real value: it may have just been restored.
            var real = entries.Select(e => Py.Lower(e.Original)).ToHashSet();
            foreach (var e in entries)
                real.UnionWith(PartSep.Split(Py.Lower(e.Original)).Where(p => p.Length > 0));
            foreach (var e in unmatched)
            {
                var fake = e.Fake;
                (double Score, string Candidate)? best = null;
                var nFake = Math.Max(1, Py.Split(fake).Length);
                foreach (var n in nFake == 1 ? [1] : new[] { 1, nFake })
                    for (var i = 0; i + n <= words.Length; i++)
                    {
                        var candidate = string.Join(" ", words, i, n);
                        if (real.Contains(Py.Lower(candidate))) continue;
                        var score = Fuzz.Ratio(fake, candidate);
                        if (score >= fuzzyThreshold && (best is null || score > best.Value.Score)) best = (score, candidate);
                    }
                if (best is not { } b) continue;
                var m = WordBounded(b.Candidate).Match(outText);
                if (!m.Success) continue;
                outText = outText[..m.Index] + e.Original + outText[(m.Index + m.Length)..];
                report.Fuzzy.Add(new FuzzyHit(e.Id, e.Type, e.Fake, b.Candidate, e.Original, b.Score));
                matched.Add(e.Id);
            }
        }

        // Last: bare first names / surnames ("Bergs lön", "Eva svarade"). Parts equal to any
        // original name part are skipped, so text that was just restored is never rewritten.
        var originalParts = entries.Where(e => e.Type == "PERSON")
            .SelectMany(e => PartSep.Split(e.Original).Where(p => p.Length > 0)).ToHashSet();
        var partSpans = new List<Repl>();
        foreach (var (id, pairs) in UnambiguousPartCandidates(entries))
            foreach (var (fp, op) in pairs)
            {
                var variants = new List<(string, string)> { (fp, op) };
                var g = Sv.Genitive(fp);
                if (g != fp) variants.Add((g, Sv.Genitive(op)));
                foreach (var (search, repl) in variants)
                {
                    if (originalParts.Contains(search)) continue;
                    foreach (var (s, en) in FindMatches(outText, search)) partSpans.Add(new Repl(s, en, repl, id));
                }
            }
        (outText, applied) = ApplySpans(outText, partSpans);
        foreach (var (id, count) in CountByEntry(applied))
        {
            var e = byId[id];
            var i = report.Exact.FindIndex(h => h.EntryId == id);
            if (i >= 0) report.Exact[i] = report.Exact[i] with { Count = report.Exact[i].Count + count };
            else report.Exact.Add(new ExactHit(id, e.Type, e.Fake, e.Original, count));
            matched.Add(id);
        }

        foreach (var e in entries)
            if (!matched.Contains(e.Id)) report.Missing.Add(new MissingHit(e.Id, e.Fake, e.Original, e.Type));
        return (outText, report);
    }

    sealed record Repl(int Start, int End, string Text, string EntryId);

    static List<(string Id, int Count)> CountByEntry(List<Repl> applied)
    {
        var counts = new OrderedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var r in applied) counts[r.EntryId] = counts.GetValueOrDefault(r.EntryId) + 1;
        return [.. counts.Select(kv => (kv.Key, kv.Value))];
    }

    /// <summary>Apply non-overlapping replacements, preferring longer then earlier ones. Returns the text and what was applied (right to left).</summary>
    static (string, List<Repl>) ApplySpans(string text, List<Repl> spans)
    {
        var accepted = new List<Repl>();
        foreach (var s in spans.OrderBy(s => -(s.End - s.Start)).ThenBy(s => s.Start))
            if (!accepted.Any(a => s.Start < a.End && a.Start < s.End)) accepted.Add(s);
        accepted = [.. accepted.OrderByDescending(s => s.Start)];
        var sb = new StringBuilder(text);
        foreach (var a in accepted) sb.Remove(a.Start, a.End - a.Start).Insert(a.Start, a.Text);
        return (sb.ToString(), accepted);
    }
}

/// <summary>rapidfuzz fuzz.ratio: normalized Indel similarity in 0–100.</summary>
public static class Fuzz
{
    public static double Ratio(string a, string b)
    {
        var lensum = a.Length + b.Length;
        if (lensum == 0) return 100.0;
        var lcs = Lcs(a, b);
        var dist = lensum - 2 * lcs;
        return 100.0 * (1.0 - (double)dist / lensum);
    }

    static int Lcs(string a, string b)
    {
        var prev = new int[b.Length + 1];
        var cur = new int[b.Length + 1];
        for (var i = 1; i <= a.Length; i++)
        {
            for (var j = 1; j <= b.Length; j++)
                cur[j] = a[i - 1] == b[j - 1] ? prev[j - 1] + 1 : Math.Max(prev[j], cur[j - 1]);
            (prev, cur) = (cur, prev);
        }
        return prev[b.Length];
    }
}
