using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using PseudoMaker.Core.Detection.Recognizers;
using PseudoMaker.Core.Swedish;
using PseudoMaker.Core.Text;
using PseudoMaker.Models;

namespace PseudoMaker.Core.Detection;

public enum NerMode { Auto, Kb, Off }
public enum EnglishMode { Auto, On, Off }

/// <summary>
/// Detection: NER models first, hard-coded rules as the fallback layer.
/// <list type="number">
/// <item>Models: KB-BERT (Swedish) on every paragraph, Rampart (English) on English-looking ones.</item>
/// <item>Rules: checksum/regex IDs, company/street/case-number patterns, known companies and
/// places, company-from-context rules. Always on.</item>
/// <item>Post-passes: house numbers, companies in parentheses, overlaps.</item>
/// </list>
/// </summary>
public sealed class DetectionPipeline
{
    readonly IReadOnlyList<IRecognizer> _rules = DefaultRecognizers();
    readonly INerRecognizer? _swedish;
    readonly INerRecognizer? _english;
    readonly EnglishMode _englishMode;

    public DetectionPipeline(NerMode ner = NerMode.Auto, EnglishMode english = EnglishMode.Auto, ILogger? log = null)
    {
        log ??= NullLogger.Instance;
        _englishMode = english;
        if (ner != NerMode.Off)
        {
            if (ModelLocator.Available(ModelLocator.KbNer)) _swedish = new KbSwedishNerRecognizer();
            else if (ner == NerMode.Kb) throw new FileNotFoundException("KB-BERT model not installed");
            else log.LogWarning("KB-BERT model not installed; using rules only for Swedish text.");
        }
        if (english != EnglishMode.Off)
        {
            if (ModelLocator.Available(ModelLocator.Rampart)) _english = new RampartRecognizer();
            else if (english == EnglishMode.On) throw new FileNotFoundException("Rampart model not installed");
            else log.LogWarning("Rampart model not installed; English text uses the Swedish model only.");
        }
    }

    public bool HasSwedishModel => _swedish is not null;
    public bool HasEnglishModel => _english is not null;

    /// <summary>Load the models now instead of on the first document.</summary>
    public void Load()
    {
        _swedish?.FindMany(["Anna"], [null]);
        _english?.FindMany(["Anna"], [null]);
    }

    static IReadOnlyList<IRecognizer> DefaultRecognizers() =>
    [
        // High-precision first so overlaps prefer them.
        new PersonnummerRecognizer(), new OrgnrRecognizer(), new CaseNumberSeRecognizer(),
        new IbanRecognizer(), new CreditCardRecognizer(), new VatRecognizer(),
        new BankgiroRecognizer(), new PlusgiroRecognizer(), new EmailRecognizer(),
        new UrlRecognizer(), new IpRecognizer(), new PhoneRecognizer(),
        new LicensePlateSeRecognizer(), new PassportRecognizer(), new PostalCodeSeRecognizer(),
        new UkPostcodeRecognizer(), new DateRecognizer(), new AgeRecognizer(),
        new BankAccountRecognizer(), new ForeignIdRecognizer(), new LabelledNumberRecognizer(), new SecretRecognizer(),
        new StreetSeRecognizer(), new CompanySeRecognizer(), new KnownCompanySeRecognizer(),
        new ContextCompanyRecognizer(), new KnownPlaceRecognizer(),
    ];

    public List<Span> Detect(string text) => DetectMany([text])[0].Spans;

    /// <summary>
    /// Accepted spans and ambiguous candidates (not yet filtered against the spans; see
    /// <see cref="FilterCandidates"/>) for each paragraph, with batched model calls.
    /// </summary>
    public List<(List<Span> Spans, List<Candidate> Candidates)> DetectMany(IReadOnlyList<string> texts)
    {
        var n = texts.Count;
        var spans = Enumerable.Range(0, n).Select(_ => new List<Span>()).ToArray();
        var rejected = Enumerable.Range(0, n).Select(_ => new List<Candidate>()).ToArray();
        var active = Enumerable.Range(0, n).Where(i => Py.Strip(texts[i]).Length > 0).ToList();
        foreach (var i in active)
            foreach (var r in _rules)
                RunRule(r, texts[i], spans[i], rejected[i]);

        void Run(INerRecognizer? rec, List<int> idx)
        {
            if (rec is null || idx.Count == 0) return;
            var found = rec.FindMany(idx.Select(i => texts[i]).ToList(), idx.Select(i => (List<Candidate>?)rejected[i]).ToList());
            for (var k = 0; k < idx.Count; k++) spans[idx[k]].AddRange(found[k]);
        }

        Run(_swedish, active);
        Run(_english, active.Where(i => _englishMode == EnglishMode.On || Sv.LooksEnglish(texts[i])).ToList());

        var activeSet = active.ToHashSet();
        var outp = new List<(List<Span>, List<Candidate>)>(n);
        for (var i = 0; i < n; i++)
        {
            if (!activeSet.Contains(i)) { outp.Add(([], [])); continue; }
            var found = ResolveOverlaps(spans[i].Select(s => KnownCompanySeRecognizer.FixType(ExtendStreetNumber(texts[i], s))));
            found = AddParenCompanies(texts[i], found);
            outp.Add((found, [.. rejected[i], .. KnownNameCandidates(texts[i])]));
        }
        return outp;
    }

    const int LongLine = 20_000, PieceLength = 2000, PieceOverlap = 300;

    /// <summary>
    /// Run one rule on a paragraph. A very long line, or one that is too slow for the rule, is checked in
    /// overlapping pieces; the overlap is longer than anything the rules find. If a piece is too slow as
    /// well the file is refused: skipping the rule would let personal data through unseen.
    /// </summary>
    static void RunRule(IRecognizer rule, string text, List<Span> spans, List<Candidate> candidates)
    {
        if (text.Length <= LongLine)
            try
            {
                Find(0, text);
                return;
            }
            catch (RegexMatchTimeoutException) { }
        try
        {
            for (var start = 0; ;)
            {
                var end = Math.Min(start + PieceLength, text.Length);
                // Cut at a space where there is one, so that no word or number is split.
                if (end < text.Length && text.LastIndexOf(' ', end - 1, PieceOverlap) is > 0 and var space) end = space;
                Find(start, text[start..end]);
                if (end == text.Length) return;
                var next = end - PieceOverlap;
                start = text.IndexOf(' ', next, PieceOverlap) is > 0 and var gap ? gap + 1 : next;
            }
        }
        catch (RegexMatchTimeoutException e)
        {
            throw new InvalidDataException($"a line of {text.Length:N0} characters takes too long to check. Split it into shorter lines and try again.", e);
        }

        void Find(int offset, string piece)
        {
            var found = rule.Find(piece).ToList();
            var weak = rule is ICandidateRecognizer c ? c.Candidates(piece).ToList() : [];
            spans.AddRange(offset == 0 ? found : found.Select(s => s with { Start = s.Start + offset, End = s.End + offset }));
            candidates.AddRange(offset == 0 ? weak : weak.Select(x => x with { Start = x.Start + offset, End = x.End + offset }));
        }
    }

    static readonly Regex CapWord = Rx.Py(@"(?<![\w-])[A-ZÅÄÖ][a-zåäöéü]{2,}(?:-[A-ZÅÄÖ][a-zåäöéü]+)?(?![\w-])");
    static readonly Regex SentenceStart = Rx.Py(@"(?:^|[.!?:;•\-–—\n\t(""]|\d)\s*$");

    /// <summary>Capitalised mid-sentence words that are known Swedish first names/surnames.</summary>
    static List<Candidate> KnownNameCandidates(string text)
    {
        var outp = new List<Candidate>();
        foreach (Match m in CapWord.Matches(text))
        {
            var word = m.Value;
            if (m.Index == 0 || SentenceStart.IsMatch(text[Math.Max(0, m.Index - 3)..m.Index])) continue;
            if (!Sv.IsKnownName(word) || Blocklist.IsBlocklistedPerson(word) || Blocklist.IsCountryOrContinent(word)) continue;
            outp.Add(new Candidate(m.Index, m.Index + m.Length, "PERSON", word, 0.5, "known first name or surname"));
        }
        return outp;
    }

    /// <summary>Drop candidates that overlap an accepted span; among overlapping candidates keep the best.</summary>
    public static List<Candidate> FilterCandidates(IReadOnlyList<Span> spans, IEnumerable<Candidate> candidates)
    {
        var kept = new List<Candidate>();
        foreach (var c in candidates.OrderBy(c => -c.Score).ThenBy(c => c.Start))
        {
            if (spans.Any(s => c.Start < s.End && s.Start < c.End)) continue;
            if (kept.Any(k => c.Start < k.End && k.Start < c.End)) continue;
            kept.Add(c);
        }
        return [.. kept.OrderBy(c => c.Start)];
    }

    static readonly Regex FirstBefore = Rx.Py(@"([A-ZÅÄÖÉ][a-zåäöéü]+(?:-[A-ZÅÄÖÉ][a-zåäöéü]+)?)[ \t]+$");

    /// <summary>
    /// Find further mentions of names a model caught somewhere in the document: every name
    /// part of a detected PERSON is searched for across all paragraphs (Title Case or ALL
    /// CAPS, optional genitive -s). A known first name right before a found surname joins it.
    /// </summary>
    public static List<List<Span>> PropagatePersonNames(IReadOnlyList<string> texts, IReadOnlyList<List<Span>> spansPerText)
    {
        var parts = new HashSet<string>();
        var firstNames = new HashSet<string>();
        foreach (var spans in spansPerText)
            foreach (var s in spans)
            {
                if (s.Type != "PERSON") continue;
                var toks = Py.Split(s.Value);
                if (toks.Length >= 2) firstNames.Add(toks[0]);
                foreach (var t in toks)
                {
                    var tok = t;
                    if (Sv.NameParticles.Contains(Py.Lower(tok)) || tok.Length < 2 || Blocklist.IsBlocklistedPerson(tok) || !char.IsUpper(tok[0]))
                        continue;
                    if (Py.IsUpper(tok)) tok = string.Join("-", tok.Split('-').Select(p => Sv.Slice(p, 0, 1) + Sv.Slice(p, 1).ToLowerInvariant()));
                    parts.Add(tok);
                }
            }
        if (parts.Count == 0 && firstNames.Count == 0) return [.. spansPerText.Select(s => s.ToList())];

        // Python iterates a set here; order only matters between equal-length parts, which
        // can't both match at one position, so sorting by length is enough.
        var ordered = parts.OrderByDescending(p => p.Length).ThenBy(p => p, StringComparer.Ordinal).ToList();
        var alts = string.Join("|", ordered.Select(Rx.Escape));
        var altsUpper = string.Join("|", ordered.Select(p => Rx.Escape(p.ToUpperInvariant())));
        var pat = Rx.Py($@"(?<![\w\-])(?:{alts}|{altsUpper})(?:s|S)?(?![\w\-])");

        var outp = new List<List<Span>>(texts.Count);
        for (var t = 0; t < texts.Count; t++)
        {
            var text = texts[t];
            // "Hej Sofia," tagged as the city Sofia while "Sofia Bergström" is a person: it's her first name.
            var cur = spansPerText[t]
                .Select(s => s.Type == "CITY" && firstNames.Contains(s.Value) ? s with { Type = "PERSON", Source = "ner" } : s)
                .ToList();
            if (parts.Count > 0)
                foreach (Match m in pat.Matches(text))
                {
                    int start = m.Index, end = m.Index + m.Length;
                    if (cur.Any(s => start < s.End && s.Start < end)) continue;
                    var fm = FirstBefore.Match(text[..start]);
                    if (fm.Success)
                    {
                        var fg = fm.Groups[1];
                        if (Sv.IsKnownFirstName(fg.Value) && !cur.Any(s => fg.Index < s.End && s.Start < start)) start = fg.Index;
                    }
                    cur.Add(new Span(start, end, "PERSON", text[start..end], 0.75, "ner"));
                }
            outp.Add([.. cur.OrderBy(s => s.Start)]);
        }
        return outp;
    }

    static readonly HashSet<string> PropagatedTypes =
        ["COMPANY", "CITY", "STREET", "CUSTOM", "ID_NUMBER", "CASE_NUMBER", "BANK_ACCOUNT", "SECRET", "PASSPORT", "PERSONNUMMER", "ORGNR"];

    /// <summary>
    /// A company, place or street found once is replaced everywhere it appears (same spelling,
    /// whole word), also where the models missed it ("projektet Klarblick" three sections on).
    /// The same goes for a number that a cue word gave away once ("Kundnummer 1029384").
    /// Not in the Python reference, which only propagates person names.
    /// </summary>
    public static List<List<Span>> PropagateValues(IReadOnlyList<string> texts, IReadOnlyList<List<Span>> spansPerText)
    {
        var values = new Dictionary<string, (string Type, double Conf)>(StringComparer.Ordinal);
        foreach (var s in spansPerText.SelectMany(x => x))
            if (PropagatedTypes.Contains(s.Type) && s.Value.Length >= 4 && (s.Value.Any(char.IsUpper) || s.Value.Count(char.IsDigit) >= 5)
                && (!values.TryGetValue(s.Value, out var v) || v.Conf < s.Confidence))
                values[s.Value] = (s.Type, s.Confidence);
        if (values.Count == 0) return [.. spansPerText.Select(s => s.ToList())];
        var pat = Rx.Py(@"(?<![\w\-@./])(?:" + string.Join("|", values.Keys.OrderByDescending(k => k.Length).ThenBy(k => k, StringComparer.Ordinal).Select(Rx.Escape)) + @")(?![\w\-@])");
        var outp = new List<List<Span>>(texts.Count);
        for (var t = 0; t < texts.Count; t++)
        {
            var cur = spansPerText[t].ToList();
            foreach (Match m in pat.Matches(texts[t]))
            {
                int a = m.Index, b = m.Index + m.Length;
                if (cur.Any(s => a < s.End && s.Start < b)) continue;
                var (type, conf) = values[m.Value];
                cur.Add(new Span(a, b, type, m.Value, conf, "pattern"));
            }
            outp.Add([.. cur.OrderBy(s => s.Start)]);
        }
        return outp;
    }

    static readonly Regex HouseNumber = Rx.PyAnchored(@"[ \t]+\d{1,4}(?:[A-Za-z]|[ \t][A-Z])?(?![\wåäö])");

    /// <summary>A model often tags just 'Storgatan' in 'Storgatan 12B'; pull in the number.</summary>
    static Span ExtendStreetNumber(string text, Span span)
    {
        if (span.Type != "STREET" || span.Source != "ner" || span.Value.Any(char.IsDigit)) return span;
        var m = HouseNumber.Match(text, span.End);
        if (!m.Success) return span;
        var end = m.Index + m.Length;
        return span with { End = end, Value = text[span.Start..end] };
    }

    /// <summary>"Kenji Watanabe (Toyota)": a name in parentheses after a person is their employer.</summary>
    static List<Span> AddParenCompanies(string text, List<Span> spans)
    {
        var extra = new List<Span>();
        foreach (var s in spans)
        {
            if (s.Type != "PERSON") continue;
            var c = ContextCompanyRecognizer.ParenCompany(text, s.End);
            if (c is not null && !spans.Any(o => c.Overlaps(o))) extra.Add(c);
        }
        return extra.Count == 0 ? spans : [.. spans.Concat(extra).OrderBy(s => s.Start)];
    }

    /// <summary>
    /// When spans overlap, keep the higher-priority one: regex IDs first; then (models and
    /// name patterns alike) longer, a pattern over a model on the same length, higher score, earlier.
    /// </summary>
    public static List<Span> ResolveOverlaps(IEnumerable<Span> spans)
    {
        var sorted = spans
            .OrderBy(s => s.Source == "regex" ? 0 : 1)
            .ThenBy(s => -(s.End - s.Start))
            .ThenBy(s => s.Source == "pattern" ? 0 : 1)
            .ThenBy(s => -s.Confidence)
            .ThenBy(s => s.Start);
        var accepted = new List<Span>();
        foreach (var s in sorted)
            if (!accepted.Any(a => a.Overlaps(s))) accepted.Add(s);
        return [.. accepted.OrderBy(s => s.Start)];
    }
}
