using System.Text.RegularExpressions;
using PseudoMaker.Core.Swedish;
using PseudoMaker.Core.Text;
using PseudoMaker.Models;

namespace PseudoMaker.Core.Detection;

/// <summary>A model-backed recognizer that tags many paragraphs in few model calls.</summary>
public interface INerRecognizer
{
    /// <summary>Accepted spans per text; near-misses are appended to <paramref name="rejected"/>.</summary>
    List<List<Span>> FindMany(IReadOnlyList<string> texts, IReadOnlyList<List<Candidate>?> rejected);
}

/// <summary>
/// Swedish NER with KB-BERT (KBLab/bert-base-swedish-cased-ner). IO labels: neighbouring
/// words with the same label form one entity. PER/PRS, ORG, LOC and mixed labels are used;
/// TME, MSR, EVN, WRK, OBJ are ignored (dates and amounts are handled by regex).
/// </summary>
public sealed class KbSwedishNerRecognizer(string? modelDir = null, double minScore = 0.5) : INerRecognizer
{
    readonly string _modelDir = modelDir ?? ModelLocator.ModelDir(ModelLocator.KbNer)
        ?? throw new FileNotFoundException("KB-BERT NER model not installed");

    static readonly Regex LegalOrPublic = Rx.Py(
        @"\b(AB|HB|KB|Aktiebolag|kommun|region|landsting|län|stad|universitet|högskola|" +
        @"myndighet|verket|förening|stiftelse)\b", RegexOptions.IgnoreCase);

    // What may sit between two words of one entity: "Anna-Karin", "H&M", "S:t", one space
    // (also a no-break space). Wider gaps separate entities.
    static readonly Regex Bridge = Rx.PyFull("(?:[   ]?[\\-&:'][   ]?|[   ])?");
    static readonly Regex PartSplit = Rx.Py(@"[\s\-]+");

    static string? MapLabel(string label, string text)
    {
        switch (label)
        {
            case "PER" or "PRS": return "PERSON";
            case "ORG" or "OBJ/ORG": return "COMPANY";
            case "LOC": return "LOCATION";
            case "ORG/PRS" or "PRS/WRK" or "LOC/PRS":
                var parts = PartSplit.Split(text).Where(p => p.Length > 0).ToArray();
                if (parts.Length > 0 && parts.All(p => Sv.IsKnownName(p) || Sv.NameParticles.Contains(Py.Lower(p)))) return "PERSON";
                return label == "ORG/PRS" ? "COMPANY" : label == "LOC/PRS" ? "LOCATION" : null;
            case "LOC/ORG": return LegalOrPublic.IsMatch(text) ? "COMPANY" : "LOCATION";
            default: return null;
        }
    }

    /// <summary>Merge neighbouring same-label words into (start, end, label, mean score).</summary>
    public static List<(int Start, int End, string Label, double Score)> GroupIo(string text, IReadOnlyList<WordPrediction> words)
    {
        var groups = new List<List<WordPrediction>>();
        foreach (var w in words)
        {
            if (w.Label == "O") continue;
            if (groups.Count > 0)
            {
                var prev = groups[^1][^1];
                if (prev.Label == w.Label && Bridge.IsMatch(text[prev.End..w.Start]))
                {
                    groups[^1].Add(w);
                    continue;
                }
            }
            groups.Add([w]);
        }
        return groups.Select(g => (g[0].Start, g[^1].End, g[0].Label, g.Sum(x => (double)x.Score) / g.Count)).ToList();
    }

    public List<List<Span>> FindMany(IReadOnlyList<string> texts, IReadOnlyList<List<Candidate>?> rejected)
    {
        var tagger = TaggerCache.Get(_modelDir);
        // KB-BERT is cased: ALL-CAPS names look like acronyms to it. Title-case them first.
        var tagged = tagger.TagMany(texts.Select(t => NerPostprocess.TitlecaseCaps(NerPostprocess.MaskMarkup(t))).ToList());
        return texts.Select((t, i) => Spans(t, tagged[i], rejected[i]).ToList()).ToList();
    }

    IEnumerable<Span> Spans(string text, IReadOnlyList<WordPrediction> words, List<Candidate>? rejected)
    {
        foreach (var (start, end, label, score) in GroupIo(text, words))
        {
            var mapped = MapLabel(label, text[start..end]);
            if (mapped is null) continue;
            if (score < minScore)
            {
                if (score >= NerPostprocess.RejectFloor)
                    NerPostprocess.NoteRejected(rejected, mapped, text, start, end, score, "low model confidence");
                continue;
            }
            var pieces = mapped == "PERSON" ? NerPostprocess.SplitConjunctions(text, start, end) : [(start, end)];
            foreach (var (a, b) in pieces)
            {
                var span = NerPostprocess.Postprocess(mapped, text, a, b, Py.Round(score, 3));
                if (span is not null) yield return span;
                else if (mapped != "PERSON")
                    NerPostprocess.NoteRejected(rejected, mapped, text, a, b, score, NerPostprocess.FilterReason(mapped, text[a..b]));
            }
        }
    }
}

/// <summary>
/// English (and other Latin-script) PII NER with Rampart: BIO labels, uncased and
/// accent-stripping, so names only count if the original text is capitalised. Not used
/// for companies (it has no ORG label).
/// </summary>
public sealed class RampartRecognizer(string? modelDir = null, double minScore = 0.4) : INerRecognizer
{
    readonly string _modelDir = modelDir ?? ModelLocator.ModelDir(ModelLocator.Rampart)
        ?? throw new FileNotFoundException("Rampart model not installed");

    // Rampart type → (group, pseudo-maker type). Neighbours in one group merge (GIVEN_NAME + SURNAME).
    static readonly Dictionary<string, (string Group, string Type)> TypeMap = new()
    {
        ["GIVEN_NAME"] = ("PERSON", "PERSON"),
        ["SURNAME"] = ("PERSON", "PERSON"),
        ["STREET_NAME"] = ("STREET", "STREET"),
        ["BUILDING_NUMBER"] = ("STREET", "STREET"),
        ["SECONDARY_ADDRESS"] = ("STREET", "STREET"),
        ["CITY"] = ("CITY", "CITY"),
        ["PHONE"] = ("PHONE", "PHONE"),
        ["EMAIL"] = ("EMAIL", "EMAIL"),
        ["URL"] = ("URL", "URL"),
        ["PASSPORT"] = ("PASSPORT", "PASSPORT"),
        ["TAX_ID"] = ("ID", "ID_NUMBER"),
        ["BANK_ACCOUNT"] = ("ID", "ID_NUMBER"),
        ["ROUTING_NUMBER"] = ("ID", "ID_NUMBER"),
        ["GOVERNMENT_ID"] = ("ID", "ID_NUMBER"),
        ["DRIVERS_LICENSE"] = ("ID", "ID_NUMBER"),
        // STATE / ZIP_CODE: dropped (postal codes are handled by regex).
    };

    const string JoinGap = " \t  -'.,";

    /// <summary>BIO words → (start, end, pseudo-maker type, mean score) entities.</summary>
    public static List<(int Start, int End, string Type, double Score)> DecodeBio(string text, IReadOnlyList<WordPrediction> words)
    {
        var outp = new List<(int, int, string, string, List<double>)>();
        (int Start, int End, string Group, string Type, List<double> Scores)? cur = null;
        foreach (var w in words)
        {
            if (w.Label == "O")
            {
                if (cur is { } c0) { outp.Add(c0); cur = null; }
                continue;
            }
            var dash = w.Label.IndexOf('-');
            var tag = dash >= 0 ? w.Label[..dash] : w.Label;
            var rtype = dash >= 0 ? w.Label[(dash + 1)..] : "";
            if (!TypeMap.TryGetValue(rtype, out var mapped))
            {
                if (cur is { } c1) { outp.Add(c1); cur = null; }
                continue;
            }
            var gap = cur is { } cg ? text[cg.End..w.Start] : "";
            var joinable = cur is { } cj && cj.Group == mapped.Group && gap.All(ch => JoinGap.Contains(ch)) && gap.Length <= 3;
            if (joinable && (tag == "I" || mapped.Group is "PERSON" or "STREET"))
            {
                var c = cur!.Value;
                c.Scores.Add(w.Score);
                cur = c with { End = w.End };
            }
            else
            {
                if (cur is { } c2) outp.Add(c2);
                cur = (w.Start, w.End, mapped.Group, mapped.Type, [w.Score]);
            }
        }
        if (cur is { } c3) outp.Add(c3);
        return outp.Select(e => (e.Item1, e.Item2, e.Item4, e.Item5.Sum() / e.Item5.Count)).ToList();
    }

    public List<List<Span>> FindMany(IReadOnlyList<string> texts, IReadOnlyList<List<Candidate>?> rejected)
    {
        var tagged = TaggerCache.Get(_modelDir).TagMany(texts.Select(NerPostprocess.MaskMarkup).ToList());
        return texts.Select((t, i) => Spans(t, tagged[i], rejected[i]).ToList()).ToList();
    }

    IEnumerable<Span> Spans(string text, IReadOnlyList<WordPrediction> words, List<Candidate>? rejected)
    {
        foreach (var (start, end, ptype, score) in DecodeBio(text, words))
        {
            var value = text[start..end];
            if (score < minScore)
            {
                if (score >= NerPostprocess.RejectFloor && ptype is "PERSON" or "CITY" or "STREET" or "ID_NUMBER")
                    NerPostprocess.NoteRejected(rejected, ptype, text, start, end, score, "low model confidence");
                continue;
            }
            // An address needs an @, and a stray digit group is no phone number.
            if (ptype == "EMAIL" && !value.Contains('@') || ptype == "PHONE" && value.Count(char.IsDigit) < 6) continue;
            // Uncased model: require a capital letter for names and places.
            if (ptype is "PERSON" or "CITY" or "STREET" && !value.Any(char.IsUpper)) continue;
            var single = !Py.Strip(value).Contains(' ');
            // A lone capitalised word (heading, table header) needs a confident prediction or a known name.
            if (ptype == "PERSON" && single && score < 0.8 && !Sv.IsKnownName(value))
            {
                NerPostprocess.NoteRejected(rejected, ptype, text, start, end, score, "single word, low confidence");
                continue;
            }
            // Rampart strips accents, so "Lön" looks like the name "Lon" to it.
            if (ptype == "PERSON" && single && value.Any(ch => "åäöÅÄÖ".Contains(ch)) && !Sv.IsKnownName(value)) continue;
            var pieces = ptype == "PERSON" ? NerPostprocess.SplitConjunctions(text, start, end) : [(start, end)];
            foreach (var (a, b) in pieces)
            {
                var span = NerPostprocess.Postprocess(ptype, text, a, b, Py.Round(score, 3));
                if (span is not null) yield return span;
                else if (ptype != "PERSON")
                    NerPostprocess.NoteRejected(rejected, ptype, text, a, b, score, NerPostprocess.FilterReason(ptype, text[a..b]));
            }
        }
    }
}
