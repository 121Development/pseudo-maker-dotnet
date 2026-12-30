using System.Text.RegularExpressions;
using PseudoMaker.Core.Swedish;
using PseudoMaker.Core.Text;

namespace PseudoMaker.Core.Detection;

/// <summary>
/// Post-processing shared by both models: blocklists and Swedish location rules
/// apply identically whichever model found the span.
/// </summary>
public static class NerPostprocess
{
    /// <summary>Model spans scoring between this and a recognizer's threshold are shown as ambiguous.</summary>
    public const double RejectFloor = 0.2;

    static readonly Regex CityShape = Rx.Py("^[A-ZÅÄÖ][a-zåäöéüè]+$");
    static readonly string[] StreetSuffixes =
    [
        "gatan", "vägen", "stigen", "torget", "gränd", "gränden", "allén",
        "esplanaden", "leden", "platsen", "plan", "kajen", "backen",
        "parken", "kullen", "åsen", "gången", "rondellen",
    ];
    static readonly Regex Region = Rx.Py(@"(?i)\b(län|kommun|region)\b|regionen$");

    static bool IsStreetToken(string t)
    {
        var lower = Py.Lower(t);
        return StreetSuffixes.Any(s => lower.EndsWith(s, StringComparison.Ordinal));
    }

    /// <summary>'CITY' for a single city-like token, 'STREET' otherwise.</summary>
    public static string ClassifyLocation(string text)
    {
        var t = Py.Strip(text);
        if (Region.IsMatch(t)) return "CITY";          // "Region Jönköpings län", "Örebro kommun"
        if (IsStreetToken(t)) return "STREET";
        if (!t.Contains(' ') && !t.Contains(',') && !t.Any(char.IsDigit) && CityShape.IsMatch(t)) return "CITY";
        return "STREET";
    }

    static readonly Regex LeadingNoise = Rx.PyAnchored(
        @"(?:(?:mainly|primarily|mostly|främst|huvudsakligen|ofta|endast|bara)\s+" +
        @"|(?:mr|mrs|ms|dr|prof|professor|fru|herr|doktor|docent)\.?\s+)+",
        RegexOptions.IgnoreCase);

    static readonly Regex Title = Rx.Py(@"(?<!\w)(?:Mr|Mrs|Ms|Miss|Dr|Prof|Professor|Fru|Herr|Fröken|Doktor)\.?[ \t]+$");

    /// <summary>True right after "Mr", "Dr", "Fru" and the like.</summary>
    public static bool HasTitle(string text, int start) => Title.IsMatch(text[Math.Max(0, start - 14)..start]);

    static readonly Regex Conjunction = Rx.Py(@"\s+(?:och|and|samt|eller|or|&)\s+");

    /// <summary>'Ebba och Hugo' → two spans. PERSON spans only (companies keep '&amp;').</summary>
    public static List<(int Start, int End)> SplitConjunctions(string text, int start, int end)
    {
        var outp = new List<(int, int)>();
        var cur = start;
        // Python finditer(text, start, end): the match must lie inside [start, end).
        for (var m = Conjunction.Match(text, start, end - start); m.Success; m = m.NextMatch())
        {
            outp.Add((cur, m.Index));
            cur = m.Index + m.Length;
        }
        outp.Add((cur, end));
        return outp.Where(p => p.Item2 > p.Item1).ToList();
    }

    static readonly HashSet<string> NameParticles = ["von", "af", "de", "van", "der", "la", "le", "du", "di", "da", "bin", "al", "el"];

    static bool ShouldRejectPerson(string text)
    {
        var t = Py.Strip(text);
        if (t.Length == 0) return true;
        if (Blocklist.IsBlocklistedPerson(t) || Blocklist.IsJobTitle(t)) return true;
        var tokens = Py.Split(t);
        if (tokens.Length > 1 && tokens.Any(tok => char.IsLower(tok[0]) && !NameParticles.Contains(Py.Lower(tok)))) return true;
        if (t.Contains('/')) return true;                                   // "OWNER/FOUNDER"
        if (!t.Contains(' ') && t == Py.Lower(t)) return true;              // single lowercase token
        if (!t.Contains(' ') && Py.IsUpper(t) && t.Length <= 10) return true; // all-caps title fragment
        return false;
    }

    static bool ShouldRejectCompany(string text)
    {
        var t = Py.Strip(text);
        if (t.Length == 0 || t.Contains('/')) return true;
        return Blocklist.IsBlocklistedPerson(t) || Blocklist.IsBlocklistedCompany(t);
    }

    static readonly Regex CapsWord = Rx.Py(@"\b[A-ZÅÄÖÉÜ]{3,}(?:-[A-ZÅÄÖÉÜ]{2,})*\b");

    /// <summary>"MOHAMMED AL-HASSAN" → "Mohammed Al-Hassan" (same length, so offsets hold).</summary>
    public static string TitlecaseCaps(string text)
    {
        var outp = CapsWord.Replace(text, m => string.Join("-", m.Value.Split('-').Select(p => p[0] + p[1..].ToLowerInvariant())));
        if (outp.Length != text.Length) throw new InvalidOperationException("title-casing changed the text length");
        return outp;
    }

    static readonly Regex LineStart = Rx.Py(@"(?:^|\n|\|)[ \t]*(?:[#>*\-+•]+[ \t]*|\d+[.)][ \t]*)*$");

    /// <summary>True if only whitespace, bullets or heading/table markup precede <paramref name="start"/> on its line.</summary>
    public static bool AtLineStart(string text, int start) => LineStart.IsMatch(text[Math.Max(0, start - 40)..start]);

    const string EdgeWords = "(?:the|a|an|and|or|of|at|in|on|for|to|och|eller|i|på|vid|hos|från|till|en|ett|den|det)";
    static readonly Regex EdgeWordsStart = Rx.Py($@"^(?:(?:{EdgeWords}|For|För|Between|Mellan|To|Till|From|Från|Signed|Dear|Hej|Attn\.?|Undertecknat|Signerat|Signerad)\s+)+");
    static readonly Regex EdgeWordsEnd = Rx.Py($@"(?:\s+{EdgeWords})+$");

    // Lowercase nouns inside Swedish organisation names ("Uppsala universitet", "Örebro kommun").
    static readonly HashSet<string> OrgLower =
    [
        "universitet", "universitetet", "högskola", "högskolan", "kommun", "kommuns", "region", "regionen",
        "län", "läns", "stad", "stads", "sjukhus", "sjukhuset", "skola", "skolan", "gymnasium", "förening",
        "föreningen", "kyrka", "kyrkan", "församling", "institutet", "akademi", "akademin", "bibliotek",
        "museum", "museet", "tingsrätt", "hovrätt", "förvaltningsrätt", "polismyndighet", "länsstyrelse",
        "bostäder", "fastigheter", "bygg", "konsult", "konsulter", "advokatbyrå", "revisionsbyrå",
    ];

    static readonly HashSet<string> CompanyConnectors =
    [
        "i", "och", "&", "på", "av", "för", "of", "and", "the", "for", "in", "de", "du", "la", "le",
        "von", "van", "der", "den", "det", "y", "e", "a", "an", "at", "zu", "und", "et", "&co", "co",
    ];

    static readonly Regex Markup = Rx.Py("[#|*_>`~]");

    /// <summary>Replace Markdown syntax with spaces (same length) before a model reads it.</summary>
    public static string MaskMarkup(string text) => Markup.Replace(text, " ");

    static readonly Regex GenitiveEnd = Rx.Py("(?:'s|’s|s)$");

    /// <summary>Known Swedish first name/surname, or an English first name (also genitive).</summary>
    internal static bool KnownAnyName(string word)
    {
        foreach (var w in new[] { word, GenitiveEnd.Replace(word, "", 1) })
            if (w.Length > 0 && (Sv.IsKnownName(w) || Sv.NameGender(w) is not null)) return true;
        return false;
    }

    static readonly string[] NameTypes = ["PERSON", "COMPANY", "LOCATION", "CITY", "STREET"];

    /// <summary>Clean one model span and map LOCATION → CITY/STREET. Null = rejected.</summary>
    public static Span? Postprocess(string entityType, string text, int start, int end, double confidence, string source = "ner")
    {
        // Names start and end with a letter or digit; anything else at the edges
        // (quotes, brackets, markup, emoji the model glued on) is trimmed.
        while (start < end && !Py.IsAlnum(text[start])) start++;
        while (end > start && !Py.IsAlnum(text[end - 1])) end--;
        // "Copper Kite Events AB · Facilities Department": the dot ends the name.
        if (text.AsSpan(start, end - start).IndexOfAny('·', '•', '|') is > 0 and var dot)
            for (end = start + dot; end > start && !Py.IsAlnum(text[end - 1]);) end--;
        var spanText = text[start..end];
        var lead = LeadingNoise.Match(spanText);
        if (lead.Success && lead.Length > 0)
        {
            spanText = spanText[lead.Length..];
            start += lead.Length;
        }
        // Function words a model glued on: "the University of Edinburgh and".
        var ms = EdgeWordsStart.Match(spanText);
        if (ms.Success && ms.Length < spanText.Length)
        {
            start += ms.Length;
            spanText = spanText[ms.Length..];
        }
        var me = EdgeWordsEnd.Match(spanText);
        if (me.Success && me.Index > 0)
        {
            end -= spanText.Length - me.Index;
            spanText = spanText[..me.Index];
        }
        if (!spanText.Any(Py.IsAlnum)) return null;

        var words = Py.Split(spanText);
        // Names, companies and places start with a capital (or a digit, for English addresses).
        var firstAlpha = spanText.FirstOrDefault(char.IsLetter);
        if (NameTypes.Contains(entityType) && firstAlpha != default && char.IsLower(firstAlpha) && !char.IsDigit(spanText[0]))
            return null;
        if (Blocklist.IsCountryOrContinent(spanText) || Blocklist.IsCurrency(spanText)) return null;
        // "Mr Baker", "Dr Hall": after a title even an ordinary word is a name.
        var titled = entityType == "PERSON" && words.Length == 1 && !Blocklist.RoleWords.Contains(Blocklist.Normalize(spanText)) && HasTitle(text, start);
        if (titled) return new Span(start, end, entityType, spanText, confidence, source);
        if (words.All(Blocklist.IsLabelWord)) return null;
        // A single unknown word at the start of a line or table cell is usually a heading or label.
        if (entityType == "PERSON" && words.Length == 1 && AtLineStart(text, start) && !KnownAnyName(spanText)) return null;

        if (entityType == "PERSON")
        {
            if (ShouldRejectPerson(spanText)) return null;
        }
        else if (entityType == "COMPANY")
        {
            if (ShouldRejectCompany(spanText)) return null;
            // Company names are capitalised word by word, apart from connectors.
            if (words.Skip(1).Any(w => char.IsLower(w[0]) && !CompanyConnectors.Contains(Py.Lower(w))
                                       && !OrgLower.Contains(Py.Lower(w).TrimEnd('.', ','))))
                return null;
        }
        else if (entityType == "LOCATION")
        {
            entityType = ClassifyLocation(spanText);
        }
        return new Span(start, end, entityType, spanText, confidence, source);
    }

    /// <summary>Record a model span that was not accepted, for the UI's ambiguous list.</summary>
    public static void NoteRejected(List<Candidate>? rejected, string entityType, string text, int start, int end, double score, string reason)
    {
        if (rejected is null) return;
        while (start < end && !Py.IsAlnum(text[start])) start++;
        while (end > start && !Py.IsAlnum(text[end - 1])) end--;
        var value = text[start..end];
        if (value.Length < 2 || !value.Any(char.IsUpper)) return;
        if (entityType == "LOCATION") entityType = ClassifyLocation(value);
        rejected.Add(new Candidate(start, end, entityType, value, Py.Round(score, 3), reason));
    }

    /// <summary>Human-readable reason why Postprocess() rejected a span.</summary>
    public static string FilterReason(string entityType, string value)
    {
        var v = Py.Strip(value);
        if (entityType is "LOCATION" or "CITY" or "STREET" && Blocklist.IsCountryOrContinent(v)) return "country (kept by default)";
        if (entityType == "COMPANY")
        {
            if (Blocklist.IsJobTitle(v)) return "looks like a job title";
            if (Blocklist.IsBlocklistedCompany(v) || Blocklist.IsBlocklistedPerson(v)) return "product, platform or public agency (kept by default)";
        }
        return "filtered by rules";
    }
}
