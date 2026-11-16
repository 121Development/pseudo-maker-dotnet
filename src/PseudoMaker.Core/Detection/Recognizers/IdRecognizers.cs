using System.Text.RegularExpressions;
using PseudoMaker.Core.Checksums;
using PseudoMaker.Core.Text;

namespace PseudoMaker.Core.Detection.Recognizers;

// Checksum- and format-based recognizers (source "regex": they win every overlap).

/// <summary>Swedish personnummer / samordningsnummer, 10 or 12 digits.</summary>
public sealed class PersonnummerRecognizer : IRecognizer
{
    static readonly Regex[] Patterns =
    [
        Rx.Py(@"(?<!\d)(\d{8})[-]?(\d{4})(?!\d)"),     // 12-digit form
        Rx.Py(@"(?<!\d)(\d{6})([-+]?)(\d{4})(?!\d)"),  // 10-digit form
    ];

    static readonly Regex Sep = Rx.Py("[-+]");

    static string? NormalizeTo10(string value)
    {
        var d = Sep.Replace(value, "");
        if (d.Length == 12) d = d[2..];
        return d.Length == 10 ? d : null;
    }

    public static bool HasValidDate(string value)
    {
        var d = NormalizeTo10(value);
        if (d is null) return false;
        int mm = Py.Int(d[2..4]), dd = Py.Int(d[4..6]);
        if (dd > 60) dd -= 60; // samordningsnummer: day + 60
        return mm is >= 1 and <= 12 && dd is >= 1 and <= 31;
    }

    public static bool IsValid(string value) => HasValidDate(value) && Luhn.IsValid(NormalizeTo10(value)!);

    // A personnummer-shaped value with a wrong checksum is still identifying. Flag it
    // when the shape is unambiguous (YYYYMMDD-NNNN, 19xx/20xx) or a cue word precedes it.
    static readonly Regex Cue = Rx.Py(
        @"(?i)(?:personnummer|personnr|pers\.?\s?nr|pnr|p-nr|samordningsnummer|" +
        @"personal identity number|identity number|personal number|civic number|swedish id)\W{0,12}$");
    static readonly Regex TwelveWithSep = Rx.Py(@"^(19|20)\d{6}-\d{4}$");

    public IEnumerable<Span> Find(string text)
    {
        var seen = new HashSet<(int, int)>();
        foreach (var pat in Patterns)
            foreach (Match m in pat.Matches(text))
            {
                var (start, end) = (m.Index, m.Index + m.Length);
                if (seen.Contains((start, end))) continue;
                var value = m.Value;
                if (IsValid(value))
                {
                    seen.Add((start, end));
                    yield return new Span(start, end, "PERSONNUMMER", value, 1.0, "regex");
                }
                else if (HasValidDate(value) &&
                         (TwelveWithSep.IsMatch(value) || Cue.IsMatch(text[Math.Max(0, start - 60)..start])))
                {
                    seen.Add((start, end));
                    yield return new Span(start, end, "PERSONNUMMER", value, 0.8, "regex");
                }
            }
    }
}

/// <summary>Swedish organisationsnummer (third digit ≥ 2, Luhn).</summary>
public sealed class OrgnrRecognizer : IRecognizer
{
    static readonly Regex Pattern = Rx.Py(@"(?<!\d)(?:16)?(\d{6})[-]?(\d{4})(?!\d)");
    static readonly Regex NonDigit = Rx.Py(@"[^\d]");

    public static bool IsValid(string value)
    {
        var d = NonDigit.Replace(value, "");
        if (d.Length == 12 && d.StartsWith("16", StringComparison.Ordinal)) d = d[2..];
        if (d.Length != 10) return false;
        if (Py.Int(d[2]) < 2) return false;
        return Luhn.IsValid(d);
    }

    public IEnumerable<Span> Find(string text)
    {
        foreach (Match m in Pattern.Matches(text))
            if (IsValid(m.Value))
                yield return new Span(m.Index, m.Index + m.Length, "ORGNR", m.Value, 1.0, "regex");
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

public sealed class IbanRecognizer : IRecognizer
{
    static readonly Regex Pattern = Rx.Py(@"\b([A-Z]{2}\d{2}(?:[\s]?[A-Z0-9]{1,4}){1,7})\b");

    public IEnumerable<Span> Find(string text)
    {
        foreach (Match m in Pattern.Matches(text))
            if (Iban.IsValid(m.Value))
                yield return new Span(m.Index, m.Index + m.Length, "IBAN", m.Value, 1.0, "regex");
    }
}

public sealed class CreditCardRecognizer : IRecognizer
{
    static readonly Regex Pattern = Rx.Py(@"(?<!\d)(?:\d[\s\-]?){12,18}\d(?!\d)");
    static readonly Regex Seps = Rx.Py(@"[\s\-]");

    public IEnumerable<Span> Find(string text)
    {
        foreach (Match m in Pattern.Matches(text))
        {
            var digits = Seps.Replace(m.Value, "");
            if (digits.Length is >= 13 and <= 19 && Luhn.IsValid(digits))
                yield return new Span(m.Index, m.Index + m.Length, "CREDIT_CARD", m.Value, 0.95, "regex");
        }
    }
}

public sealed class VatRecognizer : IRecognizer
{
    static readonly Regex Pattern = Rx.Py(@"\b([A-Z]{2}\s?[A-Z0-9]{2,12})\b");

    public IEnumerable<Span> Find(string text)
    {
        foreach (Match m in Pattern.Matches(text))
            if (EuVat.IsValid(m.Value))
                yield return new Span(m.Index, m.Index + m.Length, "VAT", m.Value, 1.0, "regex");
    }
}

/// <summary>Bankgiro: 7–8 digits, XXX-XXXX or XXXX-XXXX, Luhn.</summary>
public sealed class BankgiroRecognizer : IRecognizer
{
    static readonly Regex Pattern = Rx.Py(@"(?<!\d)(\d{3,4})-(\d{4})(?!\d)");

    public IEnumerable<Span> Find(string text)
    {
        foreach (Match m in Pattern.Matches(text))
        {
            var digits = m.Groups[1].Value + m.Groups[2].Value;
            if (digits.Length is >= 7 and <= 8 && Luhn.IsValid(digits))
                yield return new Span(m.Index, m.Index + m.Length, "BANKGIRO", m.Value, 1.0, "regex");
        }
    }
}

/// <summary>Plusgiro: 2–8 digits + check digit after a dash, e.g. 12 34 56-7.</summary>
public sealed class PlusgiroRecognizer : IRecognizer
{
    static readonly Regex Pattern = Rx.Py(@"(?<!\d)((?:\d[\s]?){1,8}\d)-(\d)(?!\d)");
    static readonly Regex Seps = Rx.Py(@"[\s-]");

    public IEnumerable<Span> Find(string text)
    {
        foreach (Match m in Pattern.Matches(text))
        {
            var digits = Seps.Replace(m.Value, "");
            if (digits.Length is >= 3 and <= 9 && Luhn.IsValid(digits))
                yield return new Span(m.Index, m.Index + m.Length, "PLUSGIRO", m.Value, 0.85, "regex");
        }
    }
}

public sealed class EmailRecognizer : IRecognizer
{
    static readonly Regex Pattern = Rx.Py(@"\b[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}\b");

    public IEnumerable<Span> Find(string text)
    {
        foreach (Match m in Pattern.Matches(text))
            yield return new Span(m.Index, m.Index + m.Length, "EMAIL", m.Value, 1.0, "regex");
    }
}

public sealed class IpRecognizer : IRecognizer
{
    static readonly Regex V4 = Rx.Py(@"\b(?:(?:25[0-5]|2[0-4]\d|1?\d?\d)\.){3}(?:25[0-5]|2[0-4]\d|1?\d?\d)\b");
    static readonly Regex V6 = Rx.Py(@"\b(?:[A-F0-9]{1,4}:){7}[A-F0-9]{1,4}\b", RegexOptions.IgnoreCase);

    public IEnumerable<Span> Find(string text)
    {
        foreach (var pat in new[] { V4, V6 })
            foreach (Match m in pat.Matches(text))
                yield return new Span(m.Index, m.Index + m.Length, "IP", m.Value, 1.0, "regex");
    }
}

public sealed class UrlRecognizer : IRecognizer
{
    static readonly Regex Pattern = Rx.Py(@"\bhttps?://[^\s<>""')]+", RegexOptions.IgnoreCase);

    public IEnumerable<Span> Find(string text)
    {
        foreach (Match m in Pattern.Matches(text))
            yield return new Span(m.Index, m.Index + m.Length, "URL", m.Value, 1.0, "regex");
    }
}

/// <summary>Swedish mobile/landline numbers: +46 70 123 45 67, 070-123 45 67, 08-123 456.</summary>
public sealed class PhoneSeRecognizer : IRecognizer
{
    static readonly Regex Pattern = Rx.Py(@"(?<![\w/])(?:\+46[\s\-]?(?:\(0\)[\s\-]?)?|0)(?:\d[\s\-]?){6,11}\d(?![\d/])");

    public IEnumerable<Span> Find(string text)
    {
        foreach (Match m in Pattern.Matches(text))
        {
            // Python strips the value but keeps the match offsets.
            var value = Py.Strip(m.Value);
            var digitCount = value.Count(char.IsDigit);
            if (digitCount is >= 7 and <= 13)
                yield return new Span(m.Index, m.Index + m.Length, "PHONE", value, 0.9, "regex");
        }
    }
}

/// <summary>Swedish plates: ABC 123 or ABC 12D (no I, Q, V).</summary>
public sealed class LicensePlateSeRecognizer : IRecognizer
{
    const string Letters = "ABCDEFGHJKLMNOPRSTUWXYZ";
    static readonly Regex Pattern = Rx.Py($@"(?<![A-Z\d])([{Letters}]{{3}})\s?(\d{{3}}|\d{{2}}[{Letters}])(?![A-Z\d])");

    // Three-letter tokens followed by numbers in normal text ("SEK 500", "ISO 900").
    static readonly HashSet<string> NotPlates =
    [
        "SEK", "EUR", "USD", "GBP", "NOK", "DKK", "CHF", "JPY", "ISO", "SFS", "SOU",
        "PRS", "AFS", "BFS", "KAP", "MOM", "TEL", "FAX", "NUM", "ART", "REF", "VER",
        "NRS", "LAS", "LOU", "PBL", "ABL", "AML", "FAR", "BFN", "RFR", "GDP", "BNP",
    ];

    public IEnumerable<Span> Find(string text)
    {
        foreach (Match m in Pattern.Matches(text))
            if (!NotPlates.Contains(m.Groups[1].Value))
                yield return new Span(m.Index, m.Index + m.Length, "LICENSE_PLATE", m.Value, 0.7, "regex");
    }
}

public sealed class PassportRecognizer : IRecognizer
{
    static readonly Regex Pattern = Rx.Py(@"(?i)(?:pass(?:port)?(?:nummer|nr|no|number)?[:\s\-]+)([A-Z0-9]{6,9})");

    public IEnumerable<Span> Find(string text)
    {
        foreach (Match m in Pattern.Matches(text))
        {
            var g = m.Groups[1];
            yield return new Span(g.Index, g.Index + g.Length, "PASSPORT", g.Value, 0.85, "regex");
        }
    }
}

/// <summary>Swedish postal codes "NNN NN" (space required), optionally SE-/S- prefixed.</summary>
public sealed class PostalCodeSeRecognizer : IRecognizer
{
    static readonly Regex Pattern = Rx.Py(@"(?<![\w-])(?:SE-|S-)?(\d{3})\s(\d{2})(?!\d)");
    static readonly Regex StandardsPrefix = Rx.Py(
        @"\b(?:ISO|IEC|EN|SS|ASTM|DIN|BS|RFC|ISBN|ANSI|IEEE|UL|CE|NIST|PCI)\b[\s/\-]*\Z", RegexOptions.IgnoreCase);

    public IEnumerable<Span> Find(string text)
    {
        foreach (Match m in Pattern.Matches(text))
        {
            var first = Py.Int(m.Groups[1].Value);
            if (first is < 100 or > 989) continue;
            if (StandardsPrefix.IsMatch(text[Math.Max(0, m.Index - 24)..m.Index])) continue;
            yield return new Span(m.Index, m.Index + m.Length, "POSTAL_CODE", m.Value, 0.7, "regex");
        }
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

public sealed class DateRecognizer : IRecognizer
{
    static readonly Regex Iso = Rx.Py(@"\b(19|20)\d{2}[-/](0[1-9]|1[0-2])[-/](0[1-9]|[12]\d|3[01])\b");
    static readonly Regex Dmy = Rx.Py(@"\b(0[1-9]|[12]\d|3[01])[/.](0[1-9]|1[0-2])[/.](19|20)\d{2}\b");
    const string SvMonths =
        "januari|februari|mars|april|maj|juni|juli|augusti|" +
        "september|oktober|november|december|jan|feb|mar|apr|maj|jun|jul|aug|sep|okt|nov|dec";
    static readonly Regex Long = Rx.Py(
        $@"\b(3[01]|[12]\d|0?[1-9])(?::[ae])?\s+({SvMonths})\b\.?(?:\s+(19|20)\d{{2}}\b)?", RegexOptions.IgnoreCase);

    public IEnumerable<Span> Find(string text)
    {
        foreach (var pat in new[] { Iso, Dmy, Long })
            foreach (Match m in pat.Matches(text))
                yield return new Span(m.Index, m.Index + m.Length, "DATE", m.Value, 0.7, "regex");
    }
}

/// <summary>Age with an explicit cue: "45 år gammal", "45-årig", "ålder: 45", "(45 år)".</summary>
public sealed class AgeRecognizer : IRecognizer
{
    static readonly Regex Pattern = Rx.Py(
        @"\b(\d{1,3})\s*(?:år\s+(?:gammal|gamla|gammalt|ung)|-?årig[at]?|-?åring(?:en)?|års\s+ålder)\b" +
        @"|\bålder(?:n)?\s*:?\s*(\d{1,3})(?:\s*år)?\b" +
        @"|\((\d{1,3})\s*år\)",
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
