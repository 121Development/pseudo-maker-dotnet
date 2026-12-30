using System.Text.RegularExpressions;
using PseudoMaker.Core.Checksums;
using PseudoMaker.Core.Text;

namespace PseudoMaker.Core.Detection.Recognizers;

// Checksum- and format-based recognizers (source "regex": they win every overlap).
//
// People type these numbers with spaces, no-break spaces and every kind of dash. A right
// checksum is proof enough on its own; a wrong one (a typo) still identifies someone, so it is
// flagged when the shape or a word in front of it says what the number is. Those get a
// confidence below 0.7, which the UI marks as uncertain.

/// <summary>Pattern pieces shared by the recognizers below.</summary>
static class IdPattern
{
    public const string Dash = @"\-\u2010-\u2015\u2212";

    /// <summary>Between the two halves of a number: nothing, a space, or a dash with optional spaces.</summary>
    public const string Split = @"(?:\s?[" + Dash + @"]\s?|\s)?";

    static readonly Regex NonDigit = Rx.Py(@"[^0-9]");

    public static string Digits(string value) => NonDigit.Replace(value, "");

    /// <summary>The text just before a match, for cue words.</summary>
    public static string Before(string text, int start, int length = 40) => text[Math.Max(0, start - length)..start];

    /// <summary>A match for a cue-word pattern: group 1 is the value.</summary>
    public static IEnumerable<Span> Labelled(Regex pattern, string text, string type, double confidence)
    {
        foreach (Match m in pattern.Matches(text))
        {
            var g = m.Groups[1];
            yield return new Span(g.Index, g.Index + g.Length, type, g.Value, confidence, "regex");
        }
    }
}

/// <summary>Swedish personnummer / samordningsnummer, 10 or 12 digits.</summary>
public sealed class PersonnummerRecognizer : IRecognizer
{
    static readonly Regex Pattern = Rx.Py(
        $@"(?<!\d)(?:\d{{8}}|\d{{6}})(?:\s?[+{IdPattern.Dash}]\s?|\s)?(?:\d{{4}}(?!\d)|[Xx*]{{4}}(?!\w))");

    static string? NormalizeTo10(string value)
    {
        var d = IdPattern.Digits(value);
        if (d.Length == 12) d = d[2..];
        return d.Length == 10 ? d : null;
    }

    static bool ValidMonthDay(string mmdd)
    {
        int mm = Py.Int(mmdd[..2]), dd = Py.Int(mmdd[2..]);
        if (dd > 60) dd -= 60; // samordningsnummer: day + 60
        return mm is >= 1 and <= 12 && dd is >= 1 and <= 31;
    }

    public static bool HasValidDate(string value) => NormalizeTo10(value) is { } d && ValidMonthDay(d[2..6]);

    public static bool IsValid(string value) => HasValidDate(value) && Luhn.IsValid(NormalizeTo10(value)!);

    static readonly Regex Cue = Rx.Py(
        @"(?i)(?:personnummer|personnr|pers\.?\s?nr|pnr|p-nr|samordningsnummer|född|" +
        @"personal identity number|identity number|personal number|civic number|swedish id)\W{0,12}$");
    static readonly Regex Separator = Rx.Py(@"\D");
    static readonly Regex ClockTime = Rx.Py(@"(?:[01]\d|2[0-3])[0-5]\d$");

    public IEnumerable<Span> Find(string text)
    {
        foreach (Match m in Pattern.Matches(text))
        {
            var (start, end, value) = (m.Index, m.Index + m.Length, m.Value);
            var digits = IdPattern.Digits(value);
            var cued = Cue.IsMatch(IdPattern.Before(text, start, 60));
            if (value[^1] is 'X' or 'x' or '*')
            {
                // "850709-XXXX": the birth date is still there.
                if (ValidMonthDay(digits[^4..])) yield return new Span(start, end, "PERSONNUMMER", value, 0.9, "regex");
                continue;
            }
            if (!HasValidDate(value)) continue;
            var twelve = digits.Length == 12;
            var century = !twelve || digits[..2] is "19" or "20";
            var sep = Separator.Match(value).Success;
            var spaceOnly = sep && !value.Any(c => c == '+' || char.GetUnicodeCategory(c) is System.Globalization.UnicodeCategory.DashPunctuation or System.Globalization.UnicodeCategory.MathSymbol);
            // "20240115 1230" is a date and a time.
            var time = twelve && (spaceOnly || !sep) && ClockTime.IsMatch(value);
            double confidence;
            if (Luhn.IsValid(NormalizeTo10(value)!)) confidence = time && !cued ? 0.65 : 1.0;
            else if (cued || (twelve && century && sep && !spaceOnly)) confidence = 0.8;
            else if (century && !time && !spaceOnly && (sep || twelve)) confidence = 0.6;
            else continue;
            yield return new Span(start, end, "PERSONNUMMER", value, confidence, "regex");
        }
    }
}

/// <summary>Swedish organisationsnummer (third digit ≥ 2, Luhn).</summary>
public sealed class OrgnrRecognizer : IRecognizer
{
    static readonly Regex Pattern = Rx.Py($@"(?<!\d)(?:16)?\d{{6}}{IdPattern.Split}\d{{4}}(?!\d)");
    static readonly Regex Cue = Rx.Py(
        @"(?i)(?:org(?:anisations?)?\.?[\s-]?(?:nr|nummer|no)|company (?:reg\w*|number)(?: (?:no|number))?|reg(?:istration)?\.? (?:no|number))\W{0,6}$");

    static readonly Regex Hyphenated = Rx.PyFull($@"[25789]\d{{5}}[{IdPattern.Dash}]\d{{4}}");

    static string? Normalize(string value)
    {
        var d = IdPattern.Digits(value);
        if (d.Length == 12 && d.StartsWith("16", StringComparison.Ordinal)) d = d[2..];
        return d.Length == 10 && Py.Int(d[2]) >= 2 ? d : null;
    }

    public static bool IsValid(string value) => Normalize(value) is { } d && Luhn.IsValid(d);

    public IEnumerable<Span> Find(string text)
    {
        foreach (Match m in Pattern.Matches(text))
        {
            if (IsValid(m.Value)) yield return new Span(m.Index, m.Index + m.Length, "ORGNR", m.Value, 1.0, "regex");
            // Mistyped: "Org.nr" in front, or the usual 6-4 shape with a month no birth date can have.
            else if (Normalize(m.Value) is { } d && (Cue.IsMatch(IdPattern.Before(text, m.Index)) || (Hyphenated.IsMatch(m.Value) && Py.Int(d[2..4]) >= 20)))
                yield return new Span(m.Index, m.Index + m.Length, "ORGNR", m.Value, 0.65, "regex");
        }
    }
}

/// <summary>Case / diary numbers after a cue word: "Dnr KS 2024/123", "Mål nr T 1234-23".</summary>
public sealed class CaseNumberSeRecognizer : IRecognizer
{
    static readonly Regex Pattern = Rx.Py(
        @"\b(?:dnr|d\.nr|diarie(?:nummer|nr)|ärende(?:nummer|nr)?|mål(?:nummer|[ \t]+nr)|" +
        @"ref(?:erens)?(?:nummer|\.?[ \t]?nr)|beslut(?:snummer|[ \t]+nr)|akt(?:nummer|[ \t]+nr))" +
        @"\.?[ \t]*:?[ \t]*" +
        @"((?:[A-ZÅÄÖ]{1,4}[ \t]?)?\d{1,6}(?:[./:\-]\d{1,6}){1,4})",
        RegexOptions.IgnoreCase);

    public IEnumerable<Span> Find(string text)
    {
        foreach (Match m in Pattern.Matches(text))
        {
            var g = m.Groups[1];
            yield return new Span(g.Index, g.Index + g.Length, "CASE_NUMBER", g.Value, 0.9, "regex");
        }
    }
}

/// <summary>
/// IBAN in any grouping or casing. Every country has a fixed length, so the number ends there,
/// whatever follows it ("… 7466 BIC ESSESESS").
/// </summary>
public sealed class IbanRecognizer : IRecognizer
{
    static readonly Regex Start = Rx.Py(@"(?<![A-Za-z0-9])[A-Za-z]{2}\s?\d{2}(?=[\s\-]?[A-Za-z0-9])");
    static readonly Regex Cue = Rx.Py(@"(?i)\biban\W{0,4}$");

    public IEnumerable<Span> Find(string text)
    {
        foreach (Match m in Start.Matches(text))
        {
            if (Iban.Length(m.Value[..2].ToUpperInvariant()) is not { } length) continue;
            var end = End(text, m.Index, length);
            if (end < 0) continue;
            var value = text[m.Index..end];
            if (Iban.IsValid(value)) yield return new Span(m.Index, end, "IBAN", value, 1.0, "regex");
            else if (Cue.IsMatch(IdPattern.Before(text, m.Index))) yield return new Span(m.Index, end, "IBAN", value, 0.65, "regex");
        }
    }

    /// <summary>Offset after <paramref name="length"/> letters and digits with single separators between them, or -1.</summary>
    static int End(string text, int start, int length)
    {
        var count = 0;
        for (var i = start; i < text.Length; i++)
        {
            if (char.IsAsciiLetterOrDigit(text[i]))
            {
                if (++count < length) continue;
                return i + 1 == text.Length || !char.IsLetterOrDigit(text[i + 1]) ? i + 1 : -1;
            }
            if (!(char.IsWhiteSpace(text[i]) || text[i] == '-') || !char.IsAsciiLetterOrDigit(text[i - 1])) return -1;
        }
        return -1;
    }
}

/// <summary>
/// Payment cards: a known issuer prefix, the right length and Luhn. Groups of digits are tried
/// one by one, so an amount before the card or an expiry date after it does not hide it.
/// </summary>
public sealed class CreditCardRecognizer : IRecognizer
{
    static readonly Regex Run = Rx.Py($@"(?<!\d)\d(?:[\s.{IdPattern.Dash}]?\d){{11,}}(?!\d)");
    static readonly Regex Group = Rx.Py(@"\d+");
    static readonly Regex Cue = Rx.Py(
        @"(?i)(?:kort(?:et|nummer|nr)?|kreditkort|betalkort|bankkort|card(?: ?(?:number|no\.?|nr))?|visa|mastercard|master card|amex|american express)\W{0,4}$");

    /// <summary>Issuer prefix and length of the card networks in use.</summary>
    public static bool HasIssuer(string d)
    {
        int p2 = Py.Int(d[..2]), p3 = Py.Int(d[..3]), p4 = Py.Int(d[..4]);
        return d.Length switch
        {
            13 or 19 when d[0] == '4' => true,
            14 => p2 is 36 or 38 or 39 || p3 is >= 300 and <= 305,
            15 => p2 is 34 or 37,
            16 => d[0] == '4' || p2 is >= 51 and <= 55 || p4 is >= 2221 and <= 2720 || p2 is 35 or 60 or 62 or 64 or 65 or 67 or 50 or 56 or 57 or 58 or 63,
            >= 17 and <= 19 => p2 is 62 or 65 or 67 or 63 or 50 or 56 or 57 or 58,
            _ => false,
        };
    }

    public IEnumerable<Span> Find(string text)
    {
        foreach (Match run in Run.Matches(text))
        {
            var groups = Group.Matches(run.Value).Select(g => (Start: run.Index + g.Index, g.Length)).ToList();
            for (var i = 0; i < groups.Count; i++)
            {
                var digits = "";
                (int End, double Confidence)? best = null;
                for (var j = i; j < groups.Count && digits.Length < 19; j++)
                {
                    digits += text.Substring(groups[j].Start, groups[j].Length);
                    if (digits.Length is < 13 or > 19 || !HasIssuer(digits)) continue;
                    var end = groups[j].Start + groups[j].Length;
                    if (Luhn.IsValid(digits)) best = (end, 0.95);
                    // A mistyped card: the usual 4-4-4-4 grouping, or a cue word in front.
                    else if (best is null && digits.Length is 15 or 16
                             && (groups.Skip(i).Take(j - i + 1).All(g => g.Length == 4) || Cue.IsMatch(IdPattern.Before(text, groups[i].Start))))
                        best = (end, 0.65);
                }
                if (best is not { } b) continue;
                var start = groups[i].Start;
                yield return new Span(start, b.End, "CREDIT_CARD", text[start..b.End], b.Confidence, "regex");
                while (i + 1 < groups.Count && groups[i + 1].Start < b.End) i++;
            }
        }
    }
}

/// <summary>EU VAT numbers, also with spaces, dots or dashes ("SE 556036-0793 01"), and UK ones after a cue.</summary>
public sealed class VatRecognizer : IRecognizer
{
    static readonly Regex Pattern = Rx.Py(@"\b([A-Z]{2}\s?[A-Z0-9]{2,12})\b");
    static readonly Regex Grouped = Rx.Py($@"\b[A-Z]{{2}}[\s\-]?[A-Z0-9]+(?:[\s.{IdPattern.Dash}][A-Z0-9]+){{0,5}}\b");
    static readonly Regex Separators = Rx.Py($@"[\s.{IdPattern.Dash}]");
    static readonly Regex Uk = Rx.Py(@"(?i)\b(?:VAT|moms)\w*(?:\.|\s?(?:reg\w*|no|nr|number|nummer))*\W{0,4}(GB\s?\d{3}\s?\d{4}\s?\d{2}(?:\s?\d{3})?)(?!\d)");

    public IEnumerable<Span> Find(string text)
    {
        foreach (Match m in Pattern.Matches(text))
            if (EuVat.IsValid(m.Value))
                yield return new Span(m.Index, m.Index + m.Length, "VAT", m.Value, 1.0, "regex");
        foreach (Match m in Grouped.Matches(text))
        {
            // The match may run into the next word or number: drop groups from the end until it is valid.
            for (var value = m.Value; ;)
            {
                var compact = Separators.Replace(value, "");
                if (compact.Count(char.IsAsciiDigit) < 8) break;
                if (EuVat.IsValid(compact))
                {
                    yield return new Span(m.Index, m.Index + value.Length, "VAT", value, 1.0, "regex");
                    break;
                }
                if (Separators.Matches(value) is not { Count: > 0 } seps) break;
                value = value[..seps[^1].Index];
            }
        }
        foreach (var s in IdPattern.Labelled(Uk, text, "VAT", 0.9)) yield return s;
    }
}

/// <summary>Bankgiro: 7–8 digits, XXX-XXXX or XXXX-XXXX. Luhn, or the word bankgiro/bg in front.</summary>
public sealed class BankgiroRecognizer : IRecognizer
{
    static readonly Regex Pattern = Rx.Py(@"(?<!\d)(\d{3,4})-(\d{4})(?!\d)");
    static readonly Regex Labelled = Rx.Py($@"(?i)\b(?:bankgiro(?:t|nr|nummer)?|bg(?:-?nr)?)\.?\W{{0,4}}(\d{{3,4}}\s?[{IdPattern.Dash}\s]\s?\d{{4}})(?!\d)");

    /// <summary>"1998-2004" is a period.</summary>
    static bool Years(Match m) => m.Groups[1].Length == 4 && Py.Int(m.Groups[1].Value) is >= 1900 and <= 2099 && Py.Int(m.Groups[2].Value) is >= 1900 and <= 2099;

    public IEnumerable<Span> Find(string text)
    {
        foreach (Match m in Pattern.Matches(text))
            if (!Years(m) && Luhn.IsValid(m.Groups[1].Value + m.Groups[2].Value))
                yield return new Span(m.Index, m.Index + m.Length, "BANKGIRO", m.Value, 1.0, "regex");
        foreach (var s in IdPattern.Labelled(Labelled, text, "BANKGIRO", 0.9)) yield return s;
    }
}

/// <summary>
/// Plusgiro: 2–8 digits + check digit after a dash, e.g. 12 34 56-7. One number in ten passes
/// the checksum, so short ones ("sidorna 10-9") also need the word plusgiro/pg in front.
/// </summary>
public sealed class PlusgiroRecognizer : IRecognizer
{
    static readonly Regex Pattern = Rx.Py(@"(?<!\d)((?:\d[\s]?){1,8}\d)-(\d)(?!\d)");
    static readonly Regex Cue = Rx.Py(@"(?i)\b(?:(?:plus|post)giro(?:t|nr|nummer)?|pg(?:-?nr)?)\.?\W{0,4}$");

    public IEnumerable<Span> Find(string text)
    {
        foreach (Match m in Pattern.Matches(text))
        {
            var digits = IdPattern.Digits(m.Value);
            var cued = Cue.IsMatch(IdPattern.Before(text, m.Index));
            if (digits.Length is < 3 or > 9 || !(cued || (digits.Length >= 6 && Luhn.IsValid(digits)))) continue;
            yield return new Span(m.Index, m.Index + m.Length, "PLUSGIRO", m.Value, Luhn.IsValid(digits) ? 0.85 : 0.65, "regex");
        }
    }
}

/// <summary>Bank account, clearing and Swish numbers. They have no common format, so a cue word must come first.</summary>
public sealed class BankAccountRecognizer : IRecognizer
{
    const string Number = @"(\d(?:[\s.,\-\u2010-\u2015]{0,2}\d)";
    static readonly Regex Labelled = Rx.Py(
        @"(?i)\b(?:(?:bank|löne|spar|giro|person)?kontonummer|(?:bank|löne|spar)konto(?:t|nr)?|konto\s?(?:nr|no)\.?|clearing(?:[\s\-]?(?:nummer|numret|number|code|nr\.?|no\.?))?|" +
        @"account (?:number|no\.?)|acc(?:t|ount)\.? ?(?:no\.?|number|#)|sort code)" + Rest);
    static readonly Regex Swish = Rx.Py(@"(?i)\b(?:swish(?:nummer|nr)?|swisha(?:\s[\d\s]+kr)?\still)" + Rest);
    // "Saldo på lönekonto | 38 460,00"
    static readonly Regex Amount = Rx.PyFull(@"\d{1,3}(?:[\s.]?\d{3})*,\d{2}");
    const string Rest = @"(?:(?:\s\p{L}+){0,4}?\s(?:är|is))?\W{0,8}" + Number + @"{3,15})(?!\d)";
    // Plain "konto" is also an account in the books ("konto 1930"): only longer numbers.
    static readonly Regex Plain = Rx.Py(@"(?i)\b(?:konto|account)\W{1,4}" + Number + @"{6,15})(?!\d)");
    static readonly Regex Bic = Rx.Py(@"(?i)\b(?:BIC|SWIFT)(?:[\s/\-]*(?:BIC|SWIFT|kod|code))*\W{0,4}((?-i:[A-Z]{6}[A-Z0-9]{2}(?:[A-Z0-9]{3})?))(?!\w)");

    public IEnumerable<Span> Find(string text) =>
        IdPattern.Labelled(Labelled, text, "BANK_ACCOUNT", 0.95).Where(s => !Amount.IsMatch(s.Value))
            .Concat(IdPattern.Labelled(Swish, text, "BANK_ACCOUNT", 0.85))
            .Concat(IdPattern.Labelled(Plain, text, "BANK_ACCOUNT", 0.7))
            .Concat(IdPattern.Labelled(Bic, text, "BANK_ACCOUNT", 0.9));
}

public sealed class EmailRecognizer : IRecognizer
{
    static readonly Regex Pattern = Rx.Py(@"\b[\p{L}0-9._%+\-]+@[\p{L}0-9.\-]+\.\p{L}{2,}\b");
    // "anna.berg (at) foretaget (punkt) se"
    static readonly Regex Spelled = Rx.Py(
        @"(?i)(?<![\w.])[\w.+\-]+\s?[(\[{]\s?(?:at|snabel-?a)\s?[)\]}]\s?[\w\-]+(?:\s?(?:\.|[(\[{]\s?(?:dot|punkt)\s?[)\]}])\s?[\w\-]+)*\s?(?:\.|[(\[{]\s?(?:dot|punkt)\s?[)\]}])\s?\p{L}{2,}\b");

    public IEnumerable<Span> Find(string text)
    {
        foreach (var pat in new[] { Pattern, Spelled })
            foreach (Match m in pat.Matches(text))
                yield return new Span(m.Index, m.Index + m.Length, "EMAIL", m.Value, 1.0, "regex");
    }
}

/// <summary>IPv4, IPv6 (also shortened) and MAC addresses.</summary>
public sealed class IpRecognizer : IRecognizer
{
    static readonly Regex V4 = Rx.Py(@"\b(?:(?:25[0-5]|2[0-4]\d|1?\d?\d)\.){3}(?:25[0-5]|2[0-4]\d|1?\d?\d)\b");
    static readonly Regex Version = Rx.Py(@"(?i)\b(?:version(?:en)?|ver\.?|v\.?|release|build)\s?$");
    static readonly Regex V6 = Rx.Py(@"(?<![\w:.])[A-F0-9:]{3,39}(?![\w:])", RegexOptions.IgnoreCase);
    static readonly Regex Mac = Rx.Py(@"(?<![\w:\-])[A-F0-9]{2}(?:([:\-])[A-F0-9]{2})(?:\1[A-F0-9]{2}){4}(?![\w:\-])", RegexOptions.IgnoreCase);

    public IEnumerable<Span> Find(string text)
    {
        foreach (Match m in V4.Matches(text))
            if (!Version.IsMatch(IdPattern.Before(text, m.Index, 12)))
                yield return new Span(m.Index, m.Index + m.Length, "IP", m.Value, 1.0, "regex");
        foreach (Match m in V6.Matches(text))
            if (m.Value.Count(c => c == ':') >= 3 && System.Net.IPAddress.TryParse(m.Value, out _))
                yield return new Span(m.Index, m.Index + m.Length, "IP", m.Value, 1.0, "regex");
        foreach (Match m in Mac.Matches(text))
            yield return new Span(m.Index, m.Index + m.Length, "ID_NUMBER", m.Value, 0.95, "regex");
    }
}

/// <summary>Web addresses, also without "https://", and names of internal servers ("db01.nordstrom.local").</summary>
public sealed class UrlRecognizer : IRecognizer
{
    static readonly Regex Full = Rx.Py(@"\b(?:https?|ftp|file)://[^\s<>""')]+", RegexOptions.IgnoreCase);
    const string Path = @"(?:/[^\s<>""')]*)?";
    static readonly Regex Www = Rx.Py(@"(?<![\w@./\-])www\.[\w\-]+(?:\.[\w\-]+)+" + Path, RegexOptions.IgnoreCase);
    // Lowercase only: "Booking.com" in running text is a company name, found elsewhere.
    static readonly Regex Bare = Rx.Py(
        @"(?<![\w@./\-])(?:[a-zåäö0-9][a-zåäö0-9\-]*\.)*[a-zåäö0-9][a-zåäö0-9\-]{2,}\." +
        @"(?:se|com|nu|net|org|io|eu|no|dk|fi|de|uk|fr|nl|info|app|dev|ai|cloud|local|internal|intra|lan|corp)(?![\w@\-]|\.\w)" + Path);
    static readonly HashSet<string> NotSites = ["asp.net", "ado.net", "vb.net", "node.io", "socket.io", "example.com", "example.org", "example.net"];

    public IEnumerable<Span> Find(string text)
    {
        foreach (var pat in new[] { Full, Www, Bare })
            foreach (Match m in pat.Matches(text))
            {
                // "…/anna." ends a sentence, not the address.
                var value = m.Value.TrimEnd('.', ',', ';', ':', '!', '?');
                if (NotSites.Contains(value)) continue;
                yield return new Span(m.Index, m.Index + value.Length, "URL", value, 1.0, "regex");
            }
    }
}

/// <summary>Swedish numbers in any spelling (070-123 45 67, 070 – 123 45 67, (08) 123 456) and foreign ones with a country code.</summary>
public sealed class PhoneRecognizer : IRecognizer
{
    const string Sep = @"(?:\s?[" + IdPattern.Dash + @"]\s?|\s)?";
    static readonly Regex Swedish = Rx.Py($@"(?<![\w/])(?:\+46[\s\-]?(?:\(0\)[\s\-]?)?|0)(?:\d{Sep}){{6,11}}\d(?![\d/])");
    static readonly Regex AreaCode = Rx.Py($@"(?<![\w/])(?:\(0\d{{1,3}}\)[\s\-]?|0\d{{2,3}}/)(?:\d{Sep}){{4,7}}\d(?![\d/])");
    static readonly Regex Foreign = Rx.Py(
        @"(?<![\w+])(?:\+|00)(?!46)[1-9]\d{0,2}[\s.\-/]{0,2}(?:\(\d{1,4}\)[\s.\-/]{0,2})?\d(?:[\s.\-/]{0,2}\d){5,12}(?!\d)");
    static readonly Regex Amount = Rx.Py(@"^\s?(?:kr\b|kronor|sek\b|eur|usd|gbp|tkr|mkr|msek|%|procent|percent)", RegexOptions.IgnoreCase);

    public IEnumerable<Span> Find(string text)
    {
        foreach (var pat in new[] { Swedish, AreaCode })
            foreach (Match m in pat.Matches(text))
                if (m.Value.Count(char.IsDigit) is >= 7 and <= 13)
                    yield return new Span(m.Index, m.Index + m.Length, "PHONE", m.Value, 0.9, "regex");
        foreach (Match m in Foreign.Matches(text))
        {
            var digits = IdPattern.Digits(m.Value);
            if (m.Value[0] == '0') digits = digits[2..];
            // North America and Russia always have 11 digits; other countries at least 9.
            var length = digits[0] is '1' or '7' ? digits.Length == 11 : digits.Length is >= 9 and <= 15;
            if (length && !Amount.IsMatch(text[(m.Index + m.Length)..Math.Min(text.Length, m.Index + m.Length + 12)]))
                yield return new Span(m.Index, m.Index + m.Length, "PHONE", m.Value, 0.9, "regex");
        }
    }
}

/// <summary>
/// Swedish plates: ABC 123 or ABC 12D (no I, Q, V). "ABC 123" also fits product names ("BMW 320",
/// "SSD 256"), so it needs a word about a vehicle nearby; otherwise it is only suggested.
/// </summary>
public sealed class LicensePlateSeRecognizer : IRecognizer, ICandidateRecognizer
{
    const string Letters = "ABCDEFGHJKLMNOPRSTUWXYZ";
    static readonly Regex Pattern = Rx.Py($@"(?<![A-Z\d])([{Letters}]{{3}})\s?(\d{{3}}|\d{{2}}[{Letters}])(?![A-Z\d])");
    internal static readonly Regex Vehicle = Rx.Py(
        @"(?i)(?:reg(?:\.|istrerings)?[\s\-]?(?:nr|nummer|skylt)|\b(?:tjänste|person|last|hyr|firma|drag|skåp|paket)?bil(?:en|ar|arna)?\b|fordon|motorcykel|\bmc\b|släp|trailer|husvagn|parker|plåt|" +
        @"\b(?:car|vehicle|truck|van|plate|registration)\b)");

    // Three-letter tokens followed by numbers in normal text ("SEK 500", "ISO 900").
    static readonly HashSet<string> NotPlates =
    [
        "SEK", "EUR", "USD", "GBP", "NOK", "DKK", "CHF", "JPY", "ISO", "SFS", "SOU",
        "PRS", "AFS", "BFS", "KAP", "MOM", "TEL", "FAX", "NUM", "ART", "REF", "VER",
        "NRS", "LAS", "LOU", "PBL", "ABL", "AML", "FAR", "BFN", "RFR", "GDP", "BNP",
        "BMW", "SSD", "RAM", "CPU", "GPU", "USB", "MAX", "MIN",
    ];

    static IEnumerable<(Match Match, bool Sure)> Plates(string text)
    {
        foreach (Match m in Pattern.Matches(text))
            if (!NotPlates.Contains(m.Groups[1].Value))
                yield return (m, char.IsLetter(m.Value[^1]) || Vehicle.IsMatch(text[Math.Max(0, m.Index - 60)..Math.Min(text.Length, m.Index + m.Length + 30)]));
    }

    public IEnumerable<Span> Find(string text) =>
        Plates(text).Where(p => p.Sure).Select(p => new Span(p.Match.Index, p.Match.Index + p.Match.Length, "LICENSE_PLATE", p.Match.Value, 0.7, "regex"));

    public IEnumerable<Candidate> Candidates(string text) =>
        Plates(text).Where(p => !p.Sure).Select(p => new Candidate(p.Match.Index, p.Match.Index + p.Match.Length, "LICENSE_PLATE", p.Match.Value, 0.4, "could be a licence plate"));
}

public sealed class PassportRecognizer : IRecognizer
{
    // The value needs digits: "passport control" and "boarding pass before" are ordinary words.
    static readonly Regex Pattern = Rx.Py(
        @"(?i)\bpass(?:port)?(?:et|ets)?[\s\-]?(?:nummer|nr|number|no)?\.?(?:\s(?:är|is))?[:\s\-]+((?=[A-Z]*\d{4})[A-Z0-9]{6,9})(?!\w)");

    public IEnumerable<Span> Find(string text) => IdPattern.Labelled(Pattern, text, "PASSPORT", 0.85);
}

/// <summary>Swedish postal codes "NNN NN", optionally SE-/S- prefixed. "NNNNN" needs the prefix or a town after it.</summary>
public sealed class PostalCodeSeRecognizer : IRecognizer
{
    static readonly Regex Pattern = Rx.Py(@"(?<![\w-])(?:SE-|S-)?(\d{3})\s(\d{2})(?!\d)");
    static readonly Regex Joined = Rx.Py(@"(?<![\w-])(?:(?:SE-|S-)\d{5}(?!\w)|\d{5}(?=,?[ \t]+([A-ZÅÄÖ][A-Za-zÅÄÖåäö]+)))");
    // Nordic neighbours: "Purjepolku 12, 20100 Turku", "Storgata 5, 0155 Oslo".
    static readonly Regex AfterStreet = Rx.Py(@"(?<=\p{L}[ \t]\d{1,4}[ \t]?[A-Za-z]?,[ \t])(?!(?:19|20)\d{2}[ \t])\d{4,5}(?=[ \t]\p{Lu}\p{Ll}+)");
    static readonly HashSet<string> Towns = [.. KnownPlaceRecognizer.SwedishPlaces.Select(Py.Lower)];
    static readonly Regex StandardsPrefix = Rx.Py(
        @"\b(?:ISO|IEC|EN|SS|ASTM|DIN|BS|RFC|ISBN|ANSI|IEEE|UL|CE|NIST|PCI)\b[\s/\-]*\Z", RegexOptions.IgnoreCase);

    // "250 00 kr", "100 50 per enhet"
    static readonly Regex Amount = Rx.PyAnchored(@"\s?(?:kr|kronor|sek|eur|euro|usd|gbp|:-|%|st|per|procent)(?!\w)", RegexOptions.IgnoreCase);

    static bool InRange(string digits) => Py.Int(digits[..3]) is >= 100 and <= 989;

    public IEnumerable<Span> Find(string text)
    {
        foreach (Match m in Pattern.Matches(text))
        {
            if (!InRange(m.Groups[1].Value)) continue;
            if (StandardsPrefix.IsMatch(IdPattern.Before(text, m.Index, 24))) continue;
            if (Amount.IsMatch(text, m.Index + m.Length)) continue;
            yield return new Span(m.Index, m.Index + m.Length, "POSTAL_CODE", m.Value, 0.7, "regex");
        }
        foreach (Match m in AfterStreet.Matches(text))
            yield return new Span(m.Index, m.Index + m.Length, "POSTAL_CODE", m.Value, 0.75, "regex");
        foreach (Match m in Joined.Matches(text))
            if (InRange(IdPattern.Digits(m.Value)) && (!m.Groups[1].Success || Towns.Contains(Py.Lower(m.Groups[1].Value))))
                yield return new Span(m.Index, m.Index + m.Length, "POSTAL_CODE", m.Value, 0.7, "regex");
    }
}

/// <summary>UK postcodes: "SW1A 1AA", "M1 1AE".</summary>
public sealed class UkPostcodeRecognizer : IRecognizer
{
    static readonly Regex Pattern = Rx.Py(@"(?<![\w-])([A-Z]{1,2}\d[A-Z\d]?)[ \t]?(\d[A-Z]{2})(?![\w-])");

    public IEnumerable<Span> Find(string text)
    {
        foreach (Match m in Pattern.Matches(text))
            yield return new Span(m.Index, m.Index + m.Length, "POSTAL_CODE", m.Value, 0.85, "regex");
    }
}

/// <summary>Swedish, English and numeric dates. Dates without a century need a birth cue in front.</summary>
public sealed class DateRecognizer : IRecognizer
{
    static readonly Regex Iso = Rx.Py(@"\b(19|20)\d{2}[-/.](0[1-9]|1[0-2])[-/.](0[1-9]|[12]\d|3[01])\b");
    static readonly Regex Dmy = Rx.Py(@"\b(0?[1-9]|[12]\d|3[01])[/.](0?[1-9]|1[0-2])[/.\s]\s?(19|20)\d{2}\b");
    const string SvMonths =
        "januari|februari|mars|april|maj|juni|juli|augusti|" +
        "september|oktober|november|december|jan|feb|mar|apr|maj|jun|jul|aug|sep|okt|nov|dec";
    static readonly Regex Long = Rx.Py(
        $@"\b(3[01]|[12]\d|0?[1-9])(?::[ae])?\s+({SvMonths})\b\.?(?:\s+(?:19|20)\d{{2}}\b|\s?[\-\u2013'’]\d{{2}}\b)?", RegexOptions.IgnoreCase);
    const string EnMonths =
        "January|February|March|April|May|June|July|August|September|October|November|December|" +
        "Jan|Feb|Mar|Apr|Jun|Jul|Aug|Sept|Sep|Oct|Nov|Dec";
    static readonly Regex EnDayFirst = Rx.Py($@"\b(3[01]|[12]\d|0?[1-9])(?:st|nd|rd|th)?\s+(?:of\s+)?({EnMonths})\b\.?(?:,?\s+(19|20)\d{{2}}\b)?");
    static readonly Regex EnMonthFirst = Rx.Py($@"\b({EnMonths})\.?\s+(3[01]|[12]\d|0?[1-9])(?:st|nd|rd|th)?,?\s+(19|20)\d{{2}}\b");
    static readonly Regex Birth = Rx.Py(
        @"(?i)\b(?:född|födelsedatum|födelsedag|f\.|born|date of birth|d\.?o\.?b\.?|birth ?date)(?:\s(?:den|on))?\W{0,4}" +
        @"((?:19|20)?\d{2}[\-\u2013./]?(?:0[1-9]|1[0-2])[\-\u2013./]?(?:0[1-9]|[12]\d|3[01]))(?![\d\-])");

    public IEnumerable<Span> Find(string text)
    {
        foreach (var pat in new[] { Iso, Dmy, Long, EnDayFirst, EnMonthFirst })
            foreach (Match m in pat.Matches(text))
                yield return new Span(m.Index, m.Index + m.Length, "DATE", m.Value, 0.7, "regex");
        foreach (var s in IdPattern.Labelled(Birth, text, "DATE", 0.9)) yield return s;
    }
}

/// <summary>Age with an explicit cue: "45 år gammal", "45-årig", "ålder: 45", "(45 år)".</summary>
public sealed class AgeRecognizer : IRecognizer
{
    static readonly Regex Pattern = Rx.Py(
        @"\b(\d{1,3})\s*(?:[ \-]years?[ \-]old|år\s+(?:gammal|gamla|gammalt|ung)|-?årig[at]?|-?åring(?:en)?|års\s+ålder)\b" +
        @"|\bålder(?:n)?\s*:?\s*(\d{1,3})(?:\s*år)?\b" +
        @"|\((\d{1,3})\s*år\)|\baged?\s+(\d{1,3})(?=\s*(?:[,.;)]|$))",
        RegexOptions.IgnoreCase);

    public IEnumerable<Span> Find(string text)
    {
        foreach (Match m in Pattern.Matches(text))
        {
            var g = m.Groups.Values.Skip(1).First(x => x.Success);
            var n = Py.Int(g.Value);
            if (n is >= 0 and <= 120)
                yield return new Span(m.Index, m.Index + m.Length, "AGE", m.Value, 0.7, "regex");
        }
    }
}

/// <summary>National ID numbers of other countries, each with its own shape or checksum.</summary>
public sealed class ForeignIdRecognizer : IRecognizer
{
    static readonly Regex UsSsn = Rx.Py(@"(?<![\d\-])(?!000|666|9)\d{3}-(?!00)\d{2}-(?!0000)\d{4}(?![\d\-])");
    static readonly Regex UkNino = Rx.Py(@"(?<!\w)[A-CEGHJ-PR-TW-Z][A-CEGHJ-NPR-TW-Z]\s?\d{2}\s?\d{2}\s?\d{2}\s?[A-D](?!\w)");
    static readonly Regex Finnish = Rx.Py(@"(?<!\w)(\d{6})[\-+A-FU-Y](\d{3})([0-9A-FHJ-NPR-Y])(?!\w)");
    static readonly Regex Norwegian = Rx.Py(@"(?<!\d)\d{6}\s?\d{5}(?!\d)");
    static readonly Regex Danish = Rx.Py(@"(?i)\bcpr(?:[\s\-]?(?:nr|nummer|number|no))?\.?\W{0,4}(\d{6}[\s\-]?\d{4})(?!\d)");

    static bool FinnishValid(Match m) =>
        "0123456789ABCDEFHJKLMNPRSTUVWXY"[int.Parse(IdPattern.Digits(m.Groups[1].Value + m.Groups[2].Value), System.Globalization.CultureInfo.InvariantCulture) % 31] == m.Groups[3].Value[0];

    /// <summary>Fødselsnummer: a date and two mod-11 check digits.</summary>
    static bool NorwegianValid(string value)
    {
        var d = IdPattern.Digits(value).Select(c => c - '0').ToArray();
        int day = d[0] * 10 + d[1], month = d[2] * 10 + d[3];
        if (day > 40) day -= 40; // D-number
        if (day is < 1 or > 31 || month is < 1 or > 12) return false;
        int[] w1 = [3, 7, 6, 1, 8, 9, 4, 5, 2, 1], w2 = [5, 4, 3, 2, 7, 6, 5, 4, 3, 2, 1];
        return w1.Select((w, i) => w * d[i]).Sum() % 11 == 0 && w2.Select((w, i) => w * d[i]).Sum() % 11 == 0;
    }

    public IEnumerable<Span> Find(string text)
    {
        static Span Id(Match m, double confidence) => new(m.Index, m.Index + m.Length, "ID_NUMBER", m.Value, confidence, "regex");
        foreach (Match m in UsSsn.Matches(text)) yield return Id(m, 0.85);
        foreach (Match m in UkNino.Matches(text)) yield return Id(m, 0.9);
        foreach (Match m in Finnish.Matches(text)) if (FinnishValid(m)) yield return Id(m, 1.0);
        foreach (Match m in Norwegian.Matches(text)) if (NorwegianValid(m.Value)) yield return Id(m, 1.0);
        foreach (var s in IdPattern.Labelled(Danish, text, "ID_NUMBER", 0.9)) yield return s;
    }
}

/// <summary>
/// Numbers that mean something inside a company: "Kundnummer 1029384", "Avtalsnr: AV-2024-0091",
/// "employee ID 48213". Also LEI codes, which carry a checksum.
/// </summary>
public sealed class LabelledNumberRecognizer : IRecognizer
{
    // "Försäkringsbrev HF 643-118-92", "Äppelgården 9 B, lgh 1103"
    static readonly Regex Policy = Rx.Py(@"(?i)\b(?:försäkringsbrev|försäkring|policy)(?:\s(?:nr|no))?\.?[\s:]{1,3}((?-i:[A-Z]{1,4})[ \-]?\d[\d \-]{4,}\d)(?!\w)");
    static readonly Regex Apartment = Rx.Py(@"(?i)\b(?:lgh|lägenhet|apartment|apt)(?:\.|\s?nr)?\s?(\d{3,4})(?![\w:])");

    // The last four digits of a card: "card ending 4242", "kort som slutar på 4242", "•••• 4242".
    static readonly Regex CardEnd = Rx.Py(@"(?i)(?:\b(?:card|visa|mastercard|amex|\w*kort(?:et)?)\s(?:number\s)?(?:ending|ends|som slutar|slutar|med slutsiffrorna)(?:\s(?:in|with|på|med))?\s|(?:[•*xX]{4}[\s\-]?)+)(\d{4})(?!\d)");
    static readonly Regex Labelled = Rx.Py(
        @"(?i)\b(?:anställnings?|anst|kund|avtals?|kontrakts?|faktura|order|beställnings?|offert|försäkrings?|skade|medlems?|leverantörs?|" +
        @"projekt|personal|ärende|diarie|patient|journal|elev|student|låne?|serie|inköpsorder|" +
        @"employee|customer|client|contract|agreement|invoice|purchase order|policy|insurance|claim|member(?:ship)?|supplier|vendor|project|case|ticket|staff|patient|student|loan|serial|" +
        @"booking|reference|account|registry|company|payroll|warranty|bokning|referens|garanti|reservation|chassis|ram|chassi|tillverknings?)" +
        @"[\s\-]?(?:nummer|nr|number|no|id|#)\b\.?(?:\s(?:är|is))?\s*[:#=]?\s*" +
        @"((?=[A-Z\-/_.#:]*\d)[A-Z0-9][A-Z0-9\-/_.#:]{2,28}[A-Z0-9])(?!\w)");
    static readonly Regex Lei = Rx.Py(@"(?<!\w)[A-Z0-9]{18}\d{2}(?!\w)");

    /// <summary>ISO 7064 mod 97-10, with letters as 10–35.</summary>
    static bool LeiValid(string value)
    {
        var r = 0;
        foreach (var c in value) r = char.IsAsciiDigit(c) ? (r * 10 + c - '0') % 97 : (r * 100 + c - 'A' + 10) % 97;
        return r == 1;
    }

    public IEnumerable<Span> Find(string text)
    {
        foreach (var s in IdPattern.Labelled(Labelled, text, "ID_NUMBER", 0.92)) yield return s;
        foreach (var s in IdPattern.Labelled(Policy, text, "ID_NUMBER", 0.85)) yield return s;
        foreach (var s in IdPattern.Labelled(Apartment, text, "ID_NUMBER", 0.8)) yield return s;
        foreach (var s in IdPattern.Labelled(CardEnd, text, "ID_NUMBER", 0.85)) yield return s;
        foreach (Match m in Lei.Matches(text))
            if (m.Value.Any(char.IsAsciiLetter) && LeiValid(m.Value))
                yield return new Span(m.Index, m.Index + m.Length, "ID_NUMBER", m.Value, 1.0, "regex");
    }
}

/// <summary>Passwords, API keys, tokens and card security codes. Replaced by an opaque placeholder.</summary>
public sealed class SecretRecognizer : IRecognizer
{
    static readonly Regex Key = Rx.Py(
        @"(?<![\w\-])(?:(?:sk|pk|rk|whsec)_(?:live_|test_)?[A-Za-z0-9]{16,}|sk-[A-Za-z0-9_\-]{20,}|gh[pousr]_[A-Za-z0-9]{30,}|github_pat_\w{30,}|" +
        @"glpat-[\w\-]{20,}|xox[abprs]-[A-Za-z0-9\-]{10,}|(?:AKIA|ASIA)[0-9A-Z]{16}|AIza[\w\-]{35}|eyJ[\w\-]{8,}\.eyJ[\w\-]{8,}\.[\w\-]+)(?![\w\-])");
    // The value needs a digit or symbol, so "Lösenord: krävs" stays.
    static readonly Regex Password = Rx.Py(
        @"(?i)\b(?:password|passwd|pwd|passphrase|lösenord(?:et)?|pin-?kod(?:en)?|pin(?: code)?|api[\s_\-]?(?:key|nyckel)(?:n|eln)?|access[\s_\-]?key|" +
        @"client[\s_\-]?secret|secret|token|accountkey|sharedaccesskey)\s?(?:är|is|[:=])\s*[""'“”]?((?=[^\s""'“”;,]*[\d!#$%&*+=?@^_~])[^\s""'“”;,]{4,}[^\s""'“”;,.])");
    // Without a colon it must look like one: "lösenord Vinter#22".
    static readonly Regex PasswordAfterSpace = Rx.Py(@"(?i)\b(?:password|lösenord(?:et)?)\s((?=[^\s,;]*\d)(?=[^\s,;]*\p{L})[^\s,;]{5,}[^\s,;.])");
    static readonly Regex DoorCode = Rx.Py(
        @"(?i)\b(?:port-?kod(?:en)?|dörrkod(?:en)?|larmkod(?:en)?|engångskod(?:en)?|personlig kod|kod till (?:porten|larmet|dörren)|(?:door|gate|entry|alarm|access|activation|enrol?lment|verification|one-time|personal|lock|safe) (?:pass)?code)(?:\s\([^)\n]{1,40}\))?" +
        @"(?:\s(?:är|is))?[\s:=`""'“”|*]{1,6}((?=[^\s,;`]*\d)[^\s,;`""'“”|]{2,}[^\s,;.`""'“”|*])");
    static readonly Regex Cvc = Rx.Py(@"(?i)\b(?:cvc2?|cvv2?|säkerhetskod(?:en)?|security code)(?:\s(?:är|is))?\W{0,4}(\d{3,4})(?!\d)");

    public IEnumerable<Span> Find(string text)
    {
        foreach (Match m in Key.Matches(text))
            yield return new Span(m.Index, m.Index + m.Length, "SECRET", m.Value, 1.0, "regex");
        foreach (var s in IdPattern.Labelled(Password, text, "SECRET", 0.9)) yield return s;
        foreach (var s in IdPattern.Labelled(PasswordAfterSpace, text, "SECRET", 0.8)) yield return s;
        foreach (var s in IdPattern.Labelled(DoorCode, text, "SECRET", 0.85)) yield return s;
        foreach (var s in IdPattern.Labelled(Cvc, text, "SECRET", 0.95)) yield return s;
    }
}
