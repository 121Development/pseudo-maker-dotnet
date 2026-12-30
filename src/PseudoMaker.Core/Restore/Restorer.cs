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
/// <item>Fuzzy matches (Indel ratio ≥ threshold), e.g. a typo the LLM made. A one-word fake is only searched for
/// when it was not found exactly anywhere in the document; numbers must have the same digits.</item>
/// <item>Bare first names or surnames the LLM used on its own, when they point to exactly one person.</item>
/// </list>
/// Text that one step restored is locked: later steps never rewrite it.
/// </summary>
public static class Restorer
{
    static readonly HashSet<string> GenitiveTypes = ["PERSON", "COMPANY", "CITY", "STREET"];
    static readonly Regex PartSep = Rx.Py(@"[\s\-]+");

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

    public static (string Text, RestoreReport Report) Restore(string text, IReadOnlyList<MappingRecord> entries, int fuzzyThreshold = 92)
    {
        var (texts, report) = RestoreAll([text], entries, fuzzyThreshold);
        return (texts[0], report);
    }

    /// <summary>Restore the pieces (paragraphs) of one document. The report covers all of them together.</summary>
    public static (string[] Texts, RestoreReport Report) RestoreAll(IReadOnlyList<string> texts, IReadOnlyList<MappingRecord> entries, int fuzzyThreshold = 92)
    {
        var report = new RestoreReport();
        var byId = entries.GroupBy(e => e.Id).ToDictionary(g => g.Key, g => g.Last());
        var exact = new OrderedDictionary<string, int>(StringComparer.Ordinal);
        var pieces = texts.Select(t => new Piece(t)).ToArray();

        void ReplaceAll(List<(string Search, string Replacement, string Id)> needles)
        {
            foreach (var piece in pieces)
            {
                var found = new List<Repl>();
                foreach (var (search, repl, id) in needles)
                    foreach (var s in Words.Find(piece.Text, search)) found.Add(new Repl(s, s + search.Length, repl, id));
                // Count only replacements actually made: "Eva" inside "Eva Berg" is one, not two.
                foreach (var r in piece.Apply(found)) exact[r.EntryId] = exact.GetValueOrDefault(r.EntryId) + 1;
            }
        }

        // An entity's full fake goes before short forms and aliases: on an exact tie the full fake wins.
        ReplaceAll([.. entries.SelectMany(e => CandidatesFor(e).Select(c => (Rank: c.Search == e.Fake ? 0 : 1, c.Search, c.Replacement, e.Id)))
            .OrderBy(c => c.Rank).Select(c => (c.Search, c.Replacement, c.Id))]);

        var fuzzyIds = new HashSet<string>();
        foreach (var hit in FuzzyMatches(pieces, entries, exact.ContainsKey, fuzzyThreshold))
        {
            report.Fuzzy.Add(hit);
            fuzzyIds.Add(hit.EntryId);
        }

        // Last: bare first names / surnames ("Bergs lön", "Eva svarade"). Parts equal to any
        // original name part are skipped: the LLM's text may hold the real name.
        var originalParts = entries.Where(e => e.Type == "PERSON")
            .SelectMany(e => PartSep.Split(e.Original).Where(p => p.Length > 0)).ToHashSet();
        var parts = new List<(string, string, string)>();
        foreach (var (id, pairs) in UnambiguousPartCandidates(entries))
            foreach (var (fp, op) in pairs)
            {
                if (!originalParts.Contains(fp)) parts.Add((fp, op, id));
                var g = Sv.Genitive(fp);
                if (g != fp && !originalParts.Contains(g)) parts.Add((g, Sv.Genitive(op), id));
            }
        ReplaceAll(parts);

        foreach (var (id, count) in exact)
            report.Exact.Add(new ExactHit(id, byId[id].Type, byId[id].Fake, byId[id].Original, count));
        foreach (var e in entries)
            if (!exact.ContainsKey(e.Id) && !fuzzyIds.Contains(e.Id)) report.Missing.Add(new MissingHit(e.Id, e.Fake, e.Original, e.Type));
        return ([.. pieces.Select(p => p.Text)], report);
    }

    /// <summary>Find and replace misspelled fakes. Best score first; a spot that fits two entries equally well is left alone.</summary>
    static List<FuzzyHit> FuzzyMatches(Piece[] pieces, IReadOnlyList<MappingRecord> entries, Func<string, bool> foundExactly, int threshold)
    {
        var needles = new List<Needle>();
        foreach (var e in entries)
        {
            var words = Py.Split(e.Fake).Length;
            // A one-word fake that is in the text needs no guessing, and is close to too many ordinary words.
            if (words == 0 || (words == 1 && foundExactly(e.Id))) continue;
            needles.Add(new Needle(e, e.Fake, e.Original, words));
            if (GenitiveTypes.Contains(e.Type) && Sv.Genitive(e.Fake) is var g && g != e.Fake)
                needles.Add(new Needle(e, g, Sv.Genitive(e.Original), words));
        }
        if (needles.Count == 0) return [];

        // Never fuzzy-match a word that is itself a real value.
        var real = entries.Select(e => Py.Lower(e.Original)).ToHashSet();
        foreach (var e in entries) real.UnionWith(PartSep.Split(Py.Lower(e.Original)).Where(p => p.Length > 0));

        var hits = new List<FuzzyHit>();
        foreach (var piece in pieces)
        {
            var found = new List<(double Score, Window W, Needle N)>();
            var windows = new Dictionary<(int, bool, bool), List<Window>>();
            foreach (var n in needles)
                foreach (var size in n.WordCount == 1 ? [1] : new[] { 1, n.WordCount })
                {
                    var key = (size, n.KeepStart, n.KeepEnd);
                    if (!windows.TryGetValue(key, out var list))
                        windows[key] = list = [.. piece.Windows(size, n.KeepStart, n.KeepEnd).Where(w => !real.Contains(Py.Lower(w.Text)))];
                    foreach (var w in list)
                    {
                        // Cheap upper bounds first: letters only one side has are all edits.
                        var total = w.Text.Length + n.Text.Length;
                        var edits = Math.Max(Math.Abs(w.Text.Length - n.Text.Length), System.Numerics.BitOperations.PopCount(w.Letters ^ n.Letters));
                        if (100.0 * (total - edits) < threshold * (double)total || w.Digits != n.Digits) continue;
                        var score = Fuzz.Ratio(n.Text, w.Text);
                        if (score >= threshold) found.Add((score, w, n));
                    }
                }
            if (found.Count == 0) continue;
            var chosen = new List<Repl>();
            var taken = new List<Window>();
            foreach (var same in found.GroupBy(f => (f.W.Start, f.W.End, f.Score))
                         .OrderByDescending(g => g.Key.Score).ThenBy(g => g.Key.Start).ThenByDescending(g => g.Key.End))
            {
                var (score, w, n) = same.First();
                if (taken.Any(t => w.Start < t.End && t.Start < w.End)) continue;
                taken.Add(w);
                if (same.Select(f => f.N.Replacement).Distinct().Count() > 1) continue;
                chosen.Add(new Repl(w.Start, w.End, n.Replacement, n.Entry.Id));
                hits.Add(new FuzzyHit(n.Entry.Id, n.Entry.Type, n.Entry.Fake, w.Text, n.Entry.Original, score));
            }
            piece.Apply(chosen);
        }
        return hits;
    }

    static uint LetterSet(string s) => s.Aggregate(0u, (m, c) => m | 1u << (c & 31));

    static string DigitsOf(string s) => string.Concat(s.Where(char.IsAsciiDigit));

    sealed record Needle(MappingRecord Entry, string Text, string Replacement, int WordCount)
    {
        public uint Letters { get; } = LetterSet(Text);
        public string Digits { get; } = DigitsOf(Text);
        /// <summary>The fake itself starts or ends with a sign, such as "+46" or "[Secret-12]".</summary>
        public bool KeepStart { get; } = !Words.IsWordChar(Text[0]);
        public bool KeepEnd { get; } = !Words.IsWordChar(Text[^1]);
    }

    sealed record Window(int Start, int End, string Text)
    {
        public uint Letters { get; } = LetterSet(Text);
        public string Digits { get; } = DigitsOf(Text);
    }

    sealed record Repl(int Start, int End, string Text, string EntryId);

    /// <summary>One paragraph while it is restored, with the ranges that already hold original values.</summary>
    sealed class Piece(string text)
    {
        bool[] _locked = new bool[text.Length];

        public string Text { get; private set; } = text;

        bool IsLocked(int start, int end) => _locked.AsSpan(start..end).Contains(true);

        /// <summary>Every run of <paramref name="size"/> words outside locked text, without the punctuation around it.</summary>
        public IEnumerable<Window> Windows(int size, bool keepStart, bool keepEnd)
        {
            var words = new List<(int Start, int End)>();
            for (var i = 0; i < Text.Length;)
            {
                if (char.IsWhiteSpace(Text[i])) { i++; continue; }
                var start = i;
                while (i < Text.Length && !char.IsWhiteSpace(Text[i])) i++;
                words.Add((start, i));
            }
            for (var i = 0; i + size <= words.Count; i++)
            {
                var (start, end) = (words[i].Start, words[i + size - 1].End);
                if (!keepStart) while (start < end && !Words.IsWordChar(Text[start])) start++;
                if (!keepEnd) while (end > start && !Words.IsWordChar(Text[end - 1])) end--;
                if (start < end && !IsLocked(start, end)) yield return new Window(start, end, Text[start..end]);
            }
        }

        /// <summary>Apply non-overlapping replacements, preferring longer, then earlier ones. Returns what was applied, right to left.</summary>
        public List<Repl> Apply(List<Repl> replacements)
        {
            if (replacements.Count == 0) return replacements;
            var accepted = new List<Repl>();
            foreach (var r in replacements.OrderByDescending(r => r.End - r.Start).ThenBy(r => r.Start))
            {
                if (IsLocked(r.Start, r.End)) continue;
                _locked.AsSpan(r.Start..r.End).Fill(true);
                accepted.Add(r);
            }
            accepted.Sort((a, b) => a.Start.CompareTo(b.Start));
            var sb = new StringBuilder(Text.Length);
            var locked = new List<bool>(Text.Length);
            var pos = 0;
            foreach (var a in accepted)
            {
                sb.Append(Text, pos, a.Start - pos).Append(a.Text);
                locked.AddRange(_locked.AsSpan(pos..a.Start));
                locked.AddRange(Enumerable.Repeat(true, a.Text.Length));
                pos = a.End;
            }
            Text = sb.Append(Text, pos, Text.Length - pos).ToString();
            locked.AddRange(_locked.AsSpan(pos));
            _locked = [.. locked];
            accepted.Reverse();
            return accepted;
        }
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
