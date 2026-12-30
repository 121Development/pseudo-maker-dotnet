using System.Text;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using PseudoMaker.Core.Detection;
using PseudoMaker.Core.Mapping;
using PseudoMaker.Core.Substitution;
using PseudoMaker.Core.Text;
using PseudoMaker.Docx;

namespace PseudoMaker.Core.Orchestration;

/// <summary>A detected span and the entry it maps to.</summary>
public sealed record MappedSpan(Span Span, string EntityId);

public sealed record PreviewEntity(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("original")] string Original,
    [property: JsonPropertyName("fake")] string Fake,
    [property: JsonPropertyName("occurrences")] int Occurrences,
    [property: JsonPropertyName("aliases")] List<string> Aliases,
    [property: JsonPropertyName("confidence")] double Confidence,
    [property: JsonPropertyName("sources")] List<string> Sources,
    [property: JsonPropertyName("uncertain")] bool Uncertain);

public sealed record CandidateGroup(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("value")] string Value,
    [property: JsonPropertyName("score")] double Score,
    [property: JsonPropertyName("reason")] string Reason,
    [property: JsonPropertyName("occurrences")] int Occurrences);

public sealed record ViewSpan(
    [property: JsonPropertyName("start")] int Start, [property: JsonPropertyName("end")] int End,
    [property: JsonPropertyName("entity_id")] string EntityId, [property: JsonPropertyName("fake")] string Fake);

public sealed record ViewCandidate(
    [property: JsonPropertyName("start")] int Start, [property: JsonPropertyName("end")] int End,
    [property: JsonPropertyName("type")] string Type, [property: JsonPropertyName("value")] string Value);

public sealed record ViewParagraph(
    [property: JsonPropertyName("text")] string Text,
    [property: JsonPropertyName("spans")] List<ViewSpan> Spans,
    [property: JsonPropertyName("candidates")] List<ViewCandidate> Candidates);

/// <summary>A real value still present in the cleaned file, and where ("word/document.xml", or "text" for text files).</summary>
public sealed record Leftover(
    [property: JsonPropertyName("value")] string Value,
    [property: JsonPropertyName("where")] string Where);

/// <summary>
/// The clean flow in two phases, so the UI can show a preview: <see cref="Preview"/> detects
/// and maps but writes nothing; the user edits; <see cref="Finalize"/> writes the cleaned
/// document and the mapping.
/// </summary>
public sealed class CleanSession : IDisposable
{
    /// <summary>Entities whose weakest span scores below this are flagged "uncertain" in the UI.</summary>
    public const double UncertainBelow = 0.7;

    public string FileName { get; }
    public bool IsDocx => _doc is not null;
    public Mapper Mapper { get; }

    readonly DocxDocument? _doc;
    readonly byte[] _source = [];
    readonly string _text = "";
    readonly List<List<MappedSpan>> _mapped;     // per paragraph (one list for text files)
    readonly List<List<Candidate>> _candidates;  // per paragraph, not replaced

    CleanSession(string fileName, Mapper mapper, DocxDocument? doc, byte[] source, string text, List<List<MappedSpan>> mapped, List<List<Candidate>> cands)
    {
        FileName = fileName;
        Mapper = mapper;
        _doc = doc;
        _source = source;
        _text = text;
        _mapped = mapped;
        _candidates = cands;
    }

    public static bool IsDocxName(string fileName) => Path.GetExtension(fileName).Equals(".docx", StringComparison.OrdinalIgnoreCase);

    /// <summary>Read text like Python's text mode: UTF-8, universal newlines.</summary>
    public static string ReadText(byte[] content)
    {
        var s = new UTF8Encoding(false, true).GetString(content);
        if (s.Length > 0 && s[0] == '﻿') s = s[1..];
        return s.Replace("\r\n", "\n").Replace('\r', '\n');
    }

    static readonly Regex Line = Rx.Py(@"[^\n]+");

    public static CleanSession Preview(string fileName, byte[] content, DetectionPipeline pipeline, int? seed = null)
    {
        var mapper = new Mapper(seed);
        if (IsDocxName(fileName))
        {
            var doc = DocxDocument.Load(new MemoryStream(content, writable: false));
            var texts = doc.Texts.Select(t => t.Text).ToList();
            var detected = pipeline.DetectMany(texts, [.. doc.Texts.Select(t => t.Label)]);
            var spans = DetectionPipeline.PropagateValues(texts, DetectionPipeline.PropagatePersonNames(texts, [.. detected.Select(d => d.Spans)]));
            var cands = spans.Select((sp, i) => DetectionPipeline.FilterCandidates(sp, detected[i].Candidates)).ToList();
            mapper.ReserveWords(texts);
            var flat = MapSpans(mapper, [.. spans.SelectMany(s => s)]);
            var perPara = new List<List<MappedSpan>>();
            var pos = 0;
            foreach (var sp in spans) { perPara.Add(flat.GetRange(pos, sp.Count)); pos += sp.Count; }
            return new CleanSession(fileName, mapper, doc, content, "", perPara, cands);
        }
        else
        {
            var text = ReadText(content);
            // Detect line by line, like paragraphs in a .docx: the language check and the
            // models see one paragraph / table row / list item at a time.
            var lines = Line.Matches(text).Select(m => (m.Index, m.Value)).ToList();
            var lineTexts = lines.Select(l => l.Value).ToList();
            var detected = pipeline.DetectMany(lineTexts);
            var perLine = DetectionPipeline.PropagateValues(lineTexts, DetectionPipeline.PropagatePersonNames(lineTexts, [.. detected.Select(d => d.Spans)]));
            var spans = new List<Span>();
            var cands = new List<Candidate>();
            for (var i = 0; i < lines.Count; i++)
            {
                var off = lines[i].Index;
                spans.AddRange(perLine[i].Select(s => s with { Start = s.Start + off, End = s.End + off }));
                cands.AddRange(DetectionPipeline.FilterCandidates(perLine[i], detected[i].Candidates)
                    .Select(c => c with { Start = c.Start + off, End = c.End + off }));
            }
            mapper.ReserveWords([text]);
            return new CleanSession(fileName, mapper, null, [], text, [MapSpans(mapper, spans)], [cands]);
        }
    }

    /// <summary>
    /// Map spans to entries, full names first so short forms coalesce ("Anna" before
    /// "Anna-Karin Lindqvist" in the text still joins her entry). Persons go before
    /// emails so addresses can be rebuilt from the person's fake name.
    /// </summary>
    static List<MappedSpan> MapSpans(Mapper mapper, List<Span> spans)
    {
        static int Rank(string t) => t switch { "PERSON" => 0, "COMPANY" => 1, _ => 2 };
        mapper.Reserve(spans.Select(s => s.Value));
        var entries = new MappingEntry[spans.Count];
        var order = Enumerable.Range(0, spans.Count)
            .OrderBy(i => Rank(spans[i].Type)).ThenBy(i => -Py.Split(spans[i].Value).Length).ThenBy(i => -spans[i].Value.Length).ThenBy(i => i);
        foreach (var i in order) entries[i] = mapper.Map(spans[i].Type, spans[i].Value);
        return [.. spans.Select((s, i) => new MappedSpan(s, entries[i].Id))];
    }

    IReadOnlyList<string> Texts() => _doc is not null ? [.. _doc.Texts.Select(t => t.Text)] : [_text];

    /// <summary>Entities with at least one span, with occurrence counts from the spans.</summary>
    public List<PreviewEntity> Entities()
    {
        var counts = new Dictionary<string, int>();
        var conf = new Dictionary<string, double>();
        var sources = new Dictionary<string, SortedSet<string>>();
        foreach (var m in _mapped.SelectMany(x => x))
        {
            counts[m.EntityId] = counts.GetValueOrDefault(m.EntityId) + 1;
            conf[m.EntityId] = Math.Min(conf.GetValueOrDefault(m.EntityId, 1.0), m.Span.Confidence);
            if (!sources.TryGetValue(m.EntityId, out var s)) sources[m.EntityId] = s = new SortedSet<string>(StringComparer.Ordinal);
            s.Add(m.Span.Source);
        }
        return [.. Mapper.AllEntries().Where(e => counts.GetValueOrDefault(e.Id) > 0).Select(e => new PreviewEntity(
            e.Id, e.Type, e.Original, e.Fake, counts[e.Id], [.. e.Aliases], Py.Round(conf[e.Id], 3),
            [.. sources[e.Id]], conf[e.Id] < UncertainBelow))];
    }

    /// <summary>Ambiguous findings not replaced by default, grouped by (type, value).</summary>
    public List<CandidateGroup> Candidates()
    {
        var groups = new OrderedDictionary<(string, string), (string Type, string Value, double Score, string Reason, int N)>();
        foreach (var c in _candidates.SelectMany(x => x))
        {
            var key = (c.Type, Py.Lower(c.Value));
            groups[key] = groups.TryGetValue(key, out var g)
                ? g with { N = g.N + 1, Score = Math.Max(g.Score, c.Score) }
                : (c.Type, c.Value, c.Score, c.Reason, 1);
        }
        return [.. groups.Values.OrderBy(g => -g.Score).ThenBy(g => Py.Lower(g.Value), StringComparer.Ordinal)
            .Select((g, i) => new CandidateGroup($"cand_{i + 1:D3}", g.Type, g.Value, g.Score, g.Reason, g.N))];
    }

    /// <summary>
    /// The document as paragraphs with substitution and candidate offsets. Hidden Word text
    /// (link targets, alt text …) comes last, and only where something was found in it.
    /// </summary>
    public List<ViewParagraph> DocumentView()
    {
        var texts = Texts();
        return [.. Enumerable.Range(0, texts.Count).Where(i => _doc is null || !_doc.Texts[i].Hidden || _mapped[i].Count + _candidates[i].Count > 0).Select(i => new ViewParagraph(
            texts[i],
            [.. _mapped[i].OrderBy(m => m.Span.Start).Select(m => new ViewSpan(m.Span.Start, m.Span.End, m.EntityId,
                Mapper.FakeForAlias(Mapper.GetEntry(m.EntityId), m.Span.Value)))],
            [.. _candidates[i].OrderBy(c => c.Start).Select(c => new ViewCandidate(c.Start, c.End, c.Type, c.Value))]))];
    }

    public void SetFake(string entityId, string newFake) => Mapper.OverrideFake(entityId, newFake);

    /// <summary>
    /// Replace every occurrence of a user-supplied term; returns how many were added. Whole
    /// words, case-insensitive, optional genitive -s for word-like types. An occurrence inside
    /// an existing substitution is skipped; one that covers substitutions replaces them.
    /// </summary>
    public int AddTerm(string term, string entityType)
    {
        term = string.Join(" ", Py.Split(term));
        if (term.Length == 0) throw new ArgumentException("term must not be empty");
        entityType = Py.Upper(entityType);
        var genitive = Mapper.GenitiveTypes.Contains(entityType) && char.IsLetter(term[^1]) ? "s?" : "";
        var pattern = Rx.Py(@"(?<![\w])" + string.Join(@"\s+", Py.Split(term).Select(Rx.Escape)) + genitive + @"(?![\w])", RegexOptions.IgnoreCase);
        var texts = Texts();
        var found = new List<(int Ti, int A, int B, string Value)>();
        for (var ti = 0; ti < texts.Count; ti++)
            foreach (Match mt in pattern.Matches(texts[ti]))
            {
                int a = mt.Index, b = mt.Index + mt.Length;
                var overlapping = _mapped[ti].Where(m => a < m.Span.End && m.Span.Start < b);
                if (overlapping.Any(m => !(a <= m.Span.Start && m.Span.End <= b) || (m.Span.Start == a && m.Span.End == b))) continue;
                found.Add((ti, a, b, mt.Value));
            }
        if (found.Count == 0) return 0;
        Mapper.Reserve(found.Select(f => f.Value));
        // Base forms before genitives so "Annas" links to "Anna".
        foreach (var (ti, a, b, value) in found
                     .OrderBy(f => Py.Lower(f.Value).EndsWith('s') && f.Value.Length > term.Length ? 1 : 0).ThenBy(f => f.Ti).ThenBy(f => f.A))
        {
            var mapped = _mapped[ti];
            mapped.RemoveAll(m => a <= m.Span.Start && m.Span.End <= b);
            var entry = Mapper.Map(entityType, value);
            mapped.Add(new MappedSpan(new Span(a, b, entityType, value, 1.0, "manual"), entry.Id));
            _candidates[ti].RemoveAll(c => c.Start < b && a < c.End);
        }
        if (entityType == "PERSON") Mapper.RefreshUrls();
        foreach (var m in _mapped) m.Sort((x, y) => x.Span.Start.CompareTo(y.Span.Start));
        return found.Count;
    }

    // Types whose values also appear in hyperlink targets ("mailto:…", "https://…/in/anna-andersson").
    static readonly HashSet<string> LinkTypes = ["EMAIL", "URL", "PHONE"];

    /// <summary>
    /// Apply the replacements, skipping excluded entities. Returns the cleaned file and the
    /// mapping JSON (only entries actually used). Word files also get hyperlink targets
    /// rewritten, tracked deletions dropped and author metadata removed. <see cref="Leftovers"/>
    /// then lists real values that are still somewhere in the file.
    /// </summary>
    public (byte[] Cleaned, string MappingJson) Finalize(IReadOnlySet<string>? excluded = null)
    {
        excluded ??= new HashSet<string>();
        string Resolve(MappedSpan m) => Mapper.FakeForAlias(Mapper.GetEntry(m.EntityId), m.Span.Value);
        byte[] cleaned;
        if (_doc is not null)
        {
            // Work on a fresh copy, so the session can be edited and finalized again.
            using var doc = DocxDocument.Load(new MemoryStream(_source, writable: false));
            var linkPairs = new List<(string, string)>();
            for (var i = 0; i < doc.Texts.Count; i++)
            {
                var repls = _mapped[i].Where(m => !excluded.Contains(m.EntityId)).ToList();
                foreach (var m in repls.Where(m => LinkTypes.Contains(m.Span.Type))) linkPairs.Add((m.Span.Value, Resolve(m)));
                if (repls.Count > 0) doc.Texts[i].ApplyReplacements(repls.Select(m => new TextReplacement(m.Span.Start, m.Span.End, Resolve(m))));
            }
            if (linkPairs.Count > 0) doc.ReplaceInHyperlinkTargets([.. linkPairs.Distinct()]);
            doc.RemoveDeletedText();
            doc.ScrubMetadata();
            using var ms = new MemoryStream();
            doc.Save(ms);
            cleaned = ms.ToArray();
        }
        else
        {
            var sb = new StringBuilder(_text);
            foreach (var m in _mapped[0].Where(m => !excluded.Contains(m.EntityId)).OrderByDescending(m => m.Span.Start))
                sb.Remove(m.Span.Start, m.Span.End - m.Span.Start).Insert(m.Span.Start, Resolve(m));
            cleaned = new UTF8Encoding(false).GetBytes(sb.ToString());
        }
        Leftovers = FindLeftovers(cleaned, excluded, Resolve);
        var used = _mapped.SelectMany(x => x).Select(m => m.EntityId).ToHashSet();
        var kept = Mapper.AllEntries().Where(e => used.Contains(e.Id) && !excluded.Contains(e.Id));
        return (cleaned, MappingFile.Serialize(kept, FileName));
    }

    /// <summary>Real values still in the file written by the last <see cref="Finalize"/>. Should be empty.</summary>
    public IReadOnlyList<Leftover> Leftovers { get; private set; } = [];

    /// <summary>Last check: search every part of the finished file for the values that were to be replaced.</summary>
    List<Leftover> FindLeftovers(byte[] cleaned, IReadOnlySet<string> excluded, Func<MappedSpan, string> resolve)
    {
        // Dates, ages and very short values also occur in ordinary text and in Word's own markup.
        bool Checked(MappedSpan m) => m.Span.Type is not ("DATE" or "AGE" or "POSTAL_CODE") && m.Span.Value.Length >= 4;
        var all = _mapped.SelectMany(x => x).ToList();
        var kept = all.Where(m => excluded.Contains(m.EntityId)).Select(m => m.Span.Value).Distinct().ToList();
        var replaced = all.Where(m => !excluded.Contains(m.EntityId) && Checked(m)).Select(m => (m.Span.Value, Fake: resolve(m))).Distinct().ToList();
        // A value inside a kept value or a fake says nothing about a leak.
        var values = replaced.Select(r => r.Value).Distinct()
            .Where(v => !kept.Any(k => k.Contains(v, StringComparison.Ordinal)) && !replaced.Any(r => r.Fake.Contains(v, StringComparison.Ordinal))).ToList();
        IReadOnlyList<(string Part, string Text)> parts = _doc is not null ? DocxDocument.AllText(cleaned) : [("text", Encoding.UTF8.GetString(cleaned))];
        return [.. from p in parts from v in values where Words.Find(p.Text, v).Any() select new Leftover(v, p.Part)];
    }

    public void Dispose() => _doc?.Dispose();
}
