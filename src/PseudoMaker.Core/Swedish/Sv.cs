using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using PseudoMaker.Core.Text;

namespace PseudoMaker.Core.Swedish;

/// <summary>Swedish language helpers shared by detection, substitution and restore.</summary>
public static class Sv
{
    // --- Genitive ---------------------------------------------------------

    /// <summary>Swedish genitive: 'Anna' → 'Annas', but 'Lars' / 'Max' / 'Ruiz' stay as-is.</summary>
    public static string Genitive(string word)
    {
        if (word.Length == 0) return word;
        if ("sxz".Contains(char.ToLowerInvariant(word[^1]))) return word;
        return word + (Py.IsUpper(word) ? "S" : "s");
    }

    /// <summary>The base form if <paramref name="word"/> could be a genitive ('Annas' → 'Anna'), else null.</summary>
    public static string? StripGenitive(string word) =>
        word.Length > 2 && word[^1] is 's' or 'S' && char.IsLetter(word[^2]) ? word[..^1] : null;

    // --- Names ------------------------------------------------------------

    public sealed record FakerData(
        string[] FirstNamesFemale, string[] FirstNamesMale, string[] LastNames,
        string[] Cities, string[] StreetPrefixes, string[] StreetSuffixes, string[] EnLastNames);

    static readonly Lazy<FakerData> _data = new(LoadData);

    /// <summary>Faker's sv_SE / en_US lists (exported once from Python Faker, MIT).</summary>
    public static FakerData Data => _data.Value;

    static FakerData LoadData()
    {
        using var s = typeof(Sv).Assembly.GetManifestResourceStream("PseudoMaker.Core.Data.faker_data.json")
            ?? throw new InvalidOperationException("faker_data.json resource missing");
        using var doc = JsonDocument.Parse(s);
        string[] Arr(string k) => [.. doc.RootElement.GetProperty(k).EnumerateArray().Select(e => e.GetString()!)];
        return new FakerData(Arr("first_names_female"), Arr("first_names_male"), Arr("last_names"),
            Arr("cities"), Arr("street_prefixes"), Arr("street_suffixes"), Arr("en_last_names"));
    }

    // Common Swedish names that Faker's sv_SE lists lack.
    static readonly string[] ExtraFemale =
    [
        "anna-karin", "ann-sofie", "ann-christin", "eva-lena", "britt-marie",
        "karin", "kerstin", "birgitta", "margareta", "ingrid", "marie", "lena",
        "malin", "ulla", "inger", "gunilla", "agneta", "ebba", "elsa", "majken",
    ];
    static readonly string[] ExtraMale =
    [
        "lars-erik", "per-olof", "jan-erik", "karl-johan", "carl", "per", "lars",
        "nils", "olof", "anders", "jan", "bengt", "göran", "sven", "åke", "leif",
        "mats", "magnus", "johan", "pelle", "kalle", "nisse", "janne",
    ];

    sealed record NameLists(HashSet<string> Female, HashSet<string> Male, HashSet<string> Last);

    static readonly Lazy<NameLists> _names = new(() => new NameLists(
        [.. Data.FirstNamesFemale.Select(Py.Lower), .. ExtraFemale],
        [.. Data.FirstNamesMale.Select(Py.Lower), .. ExtraMale],
        [.. Data.LastNames.Select(Py.Lower)]));

    public static readonly HashSet<string> NameParticles = ["von", "af", "de", "van", "der", "la", "le", "du", "di", "da"];

    public static bool IsKnownFirstName(string name)
    {
        var l = _names.Value;
        var n = Py.Lower(name);
        if (l.Female.Contains(n) || l.Male.Contains(n)) return true;
        // Python: all(...) over the non-empty hyphen parts; an empty list is True.
        return n.Split('-').Where(p => p.Length > 0).All(p => l.Female.Contains(p) || l.Male.Contains(p));
    }

    public static bool IsKnownName(string name) =>
        IsKnownFirstName(name) || _names.Value.Last.Contains(Py.Lower(name));

    // Common English first names, used ONLY to keep gender when faking a name.
    // Deliberately not part of IsKnownName(): many are ordinary words.
    static readonly HashSet<string> EnglishFemale = [.. Py.Split("""
abigail ada alice alison amanda amber amelia amy andrea angela ann anne annie april ashley
audrey barbara beatrice becky bella beth bethany betty beverly brenda bridget brittany
carol caroline catherine charlotte chelsea chloe christina christine claire clara courtney
cynthia daisy deborah debra denise diana diane donna dorothy edith eleanor elizabeth ella
ellen eloise emily emma erin esther eve evelyn faith fiona florence frances freya georgia
gillian gloria grace gwen hannah harriet hazel heather helen holly imogen irene isabel
isabella isla jacqueline jane janet janice jasmine jean jennifer jenny jessica jill joan
joanna joanne josephine joy joyce judith judy julia julie karen kate katherine kathleen
kathryn katie kayla kelly kimberly kirsty laura lauren leah lily linda lisa lola lorraine
louise lucy lydia madeline madison maggie margaret maria marie marilyn martha mary megan
melanie melissa mia michelle mildred millie molly monica nancy naomi natalie nicola nicole
olivia pamela patricia paula pauline penelope phoebe poppy priya rachel rebecca rose rosie
ruby ruth sally samantha sandra sara sarah scarlett sharon shirley sophia sophie stephanie
susan suzanne tamara teresa theresa tiffany tracy valerie vanessa victoria virginia wendy
yvonne zoe chloé lucia sofia isabelle nadia fatima aisha
""")];
    static readonly HashSet<string> EnglishMale = [.. Py.Split("""
aaron adam adrian aidan alan albert alexander alfie alfred andrew angus anthony archie
arthur austin barry ben benjamin bernard bill billy bob bobby brandon brian bruce bryan
callum calvin carl carlos charles charlie christopher clive colin connor craig curtis
damian daniel darren david dean dennis derek dominic donald douglas duncan dylan eddie
edward elliot eric ethan eugene evan finn francis frank frederick gareth gary gavin
geoffrey george gerald gordon graham gregory harold harrison harry harvey henry howard
hugh hugo ian isaac jack jacob jake james jason jeffrey jeremy jerry jim jimmy joe joel
john jonathan joseph joshua julian justin keith kenneth kevin kieran larry lawrence leo
leon leonard lewis liam logan louis luke malcolm marcus mark martin matthew max michael
mike mohammed muhammad nathan neil nicholas nigel noah norman oliver oscar owen patrick
paul peter philip ralph raymond reginald richard rob robert roger ronald rory ross roy
russell ryan samuel scott sean sebastian simon spencer stanley stephen steve steven stuart
terence terry theo theodore thomas timothy toby todd tom tony trevor tyler victor vincent
walter wayne william zachary ahmed ali hassan omar kenji wei raj arjun pedro diego marco
""")];

    /// <summary>'F', 'M' or null if unknown/ambiguous. Hyphenated names use the first part.</summary>
    public static char? NameGender(string first)
    {
        var l = _names.Value;
        ISet<string> f = l.Female, m = l.Male;
        var n = Py.Lower(first);
        if (!f.Contains(n) && !m.Contains(n)) n = n.Split('-')[0];
        if (!f.Contains(n) && !m.Contains(n)) { f = EnglishFemale; m = EnglishMale; }
        bool inF = f.Contains(n), inM = m.Contains(n);
        if (inF && !inM) return 'F';
        if (inM && !inF) return 'M';
        return null;
    }

    // --- Casing -------------------------------------------------------------

    /// <summary>'[REDACTED' → '[Redacted', 'KARLSSON' → 'Karlsson' (first letter kept upper).</summary>
    static string TitleWord(string word)
    {
        for (var i = 0; i < word.Length; i++)
            if (char.IsLetter(word[i])) return word[..(i + 1)] + word[(i + 1)..].ToLowerInvariant();
        return word;
    }

    static readonly Regex NonSpaceRun = Rx.Py(@"[^\s\-]+");

    /// <summary>Render <paramref name="value"/> in the casing style of <paramref name="template"/> (UPPER / lower / as-is).</summary>
    public static string MatchCase(string template, string value)
    {
        var letters = template.Where(char.IsLetter).ToArray();
        if (letters.Length > 1 && letters.All(char.IsUpper)) return value.ToUpperInvariant();
        if (letters.Length > 0 && letters.All(char.IsLower)) return value.ToLowerInvariant();
        var vLetters = value.Where(char.IsLetter).ToArray();
        if (vLetters.Length > 1 && vLetters.All(char.IsUpper))
            return NonSpaceRun.Replace(value, m => TitleWord(m.Value));
        return value;
    }

    // --- Digits -------------------------------------------------------------

    /// <summary>Pour <paramref name="digits"/> into the digit positions of <paramref name="template"/>, keeping separators.</summary>
    public static string ReshapeDigits(string template, string digits)
    {
        var sb = new StringBuilder(template.Length);
        var k = 0;
        foreach (var c in template)
            sb.Append(char.IsDigit(c) ? (k < digits.Length ? digits[k++] : '0') : c);
        return sb.ToString();
    }

    public static string AsciiFold(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var c in s)
            sb.Append(c switch
            {
                'å' or 'ä' => 'a', 'ö' => 'o', 'é' => 'e', 'ü' => 'u',
                'Å' or 'Ä' => 'A', 'Ö' => 'O', 'É' => 'E', 'Ü' => 'U',
                _ => c,
            });
        return sb.ToString();
    }

    public static readonly string[] Months =
        ["januari", "februari", "mars", "april", "maj", "juni", "juli", "augusti", "september", "oktober", "november", "december"];
    public static readonly string[] MonthsShort =
        ["jan", "feb", "mar", "apr", "maj", "jun", "jul", "aug", "sep", "okt", "nov", "dec"];

    public static int? ParseMonth(string token)
    {
        var t = token.ToLowerInvariant().TrimEnd('.');
        var i = Array.IndexOf(Months, t);
        if (i >= 0) return i + 1;
        i = Array.IndexOf(MonthsShort, t);
        return i >= 0 ? i + 1 : null;
    }

    // --- Language guess -----------------------------------------------------

    static readonly HashSet<string> EnStop = [.. Py.Split(
        "the and of to is are was were with for in on at by from this that be have has " +
        "will would please our your their his her it as an or not we you they")];
    static readonly HashSet<string> SvStop = [.. Py.Split(
        "och att det som är på med för en ett av till den har inte om var vid " +
        "jag vi ni de han hon sin sitt sina ska kan också eller samt där när")];
    static readonly Regex WordRx = Rx.Py("[A-Za-zÅÄÖåäöÉé']+");

    /// <summary>
    /// Cheap stop-word vote: true if the text reads as English rather than Swedish.
    /// Short texts with no stop words return true unless they contain å/ä/ö.
    /// </summary>
    public static bool LooksEnglish(string text)
    {
        int en = 0, sv = 0;
        foreach (Match m in WordRx.Matches(text))
        {
            var w = m.Value.ToLowerInvariant();
            if (EnStop.Contains(w)) en++;
            if (SvStop.Contains(w)) sv++;
        }
        if (en == 0 && sv == 0) return !text.Any(c => "åäöÅÄÖ".Contains(c));
        return en >= sv;
    }

    // --- Phone numbers ------------------------------------------------------

    static readonly Regex NonDigit = Rx.Py(@"\D");

    /// <summary>One key per phone number, whatever the format ('070-000 01 21' and '+46 70 000 01 21' → '0700000121').</summary>
    public static string PhoneKey(string value)
    {
        var v = Py.Strip(value);
        var digits = NonDigit.Replace(v.Replace("(0)", ""), "");
        if (v.StartsWith("+46", StringComparison.Ordinal) || v.StartsWith("0046", StringComparison.Ordinal))
        {
            var national = v.StartsWith("0046", StringComparison.Ordinal) ? Slice(digits, 4) : Slice(digits, 2);
            return "0" + national.TrimStart('0');
        }
        if (v.StartsWith('+') || v.StartsWith("00", StringComparison.Ordinal))
            return "+" + (v.StartsWith("00", StringComparison.Ordinal) ? Slice(digits, 2) : digits);
        return digits;
    }

    /// <summary>Write the number <paramref name="key"/> (see <see cref="PhoneKey"/>) in the format of <paramref name="template"/>.</summary>
    public static string? RenderPhone(string template, string key)
    {
        var t = Py.Strip(template);
        string digits;
        if (key.StartsWith('+'))
        {
            digits = key[1..];
            if (t.StartsWith("00", StringComparison.Ordinal)) digits = "00" + digits;
            if (t.Contains("(0)"))
            {
                var ccLen = NonDigit.Replace(t.Split("(0)")[0], "").Length;
                digits = Slice(digits, 0, ccLen) + "0" + Slice(digits, ccLen);
            }
        }
        else if (t.StartsWith("+46", StringComparison.Ordinal) || t.StartsWith("0046", StringComparison.Ordinal))
        {
            digits = (t.StartsWith("0046", StringComparison.Ordinal) ? "0046" : "46") + (t.Contains("(0)") ? "0" : "") + Slice(key, 1);
        }
        else digits = key;
        // A key with a few more digits than the template has room for: the rest goes last.
        var room = template.Count(char.IsDigit);
        if (digits.Length < room || digits.Length > room + 3) return null;
        return ReshapeDigits(template, digits[..room]) + digits[room..];
    }

    /// <summary>Python slicing s[a:b] that never throws.</summary>
    public static string Slice(string s, int start, int? end = null)
    {
        var e = Math.Min(end ?? s.Length, s.Length);
        var a = Math.Min(Math.Max(start, 0), s.Length);
        return e <= a ? "" : s[a..e];
    }
}
