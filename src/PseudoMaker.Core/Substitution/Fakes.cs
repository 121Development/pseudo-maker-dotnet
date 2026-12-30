using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using PseudoMaker.Core.Checksums;
using PseudoMaker.Core.Swedish;
using PseudoMaker.Core.Text;

namespace PseudoMaker.Core.Substitution;

/// <summary>(original person name, fake person name), used to rewrite names inside emails and URLs.</summary>
public readonly record struct NameHint(string Original, string Fake);

/// <summary>Per-entity fake-value generators: same shape as the original, valid checksums where they exist.</summary>
public static class Fakes
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    static readonly Regex CompanySuffix = Rx.Py(
        @"\s+(AB(?:\s*\(publ\))?|HB|KB|Aktiebolag(?:\s*\(publ\))?|Handelsbolag|" +
        @"Kommanditbolag|ek\.\s?för\.?|ekonomisk förening|i likvidation|" +
        @"Ltd\.?|Limited|Inc\.?|LLC|LLP|plc|PLC|GmbH|AG|Oy|Oyj|ASA|A/S|B\.V\.|N\.V\.|S\.A\.|Corp\.?|Corporation)$",
        RegexOptions.IgnoreCase);

    /// <summary>Give the fake exactly the legal-form suffix of the original (or none).</summary>
    static string PreserveCompanySuffix(string original, string generated)
    {
        var bas = Py.Strip(CompanySuffix.Replace(generated, ""));
        var m = CompanySuffix.Match(Py.Strip(original));
        return m.Success ? $"{bas} {m.Groups[1].Value}" : bas;
    }

    // Real Swedish double first names, so hyphenated originals get natural fakes.
    static readonly string[] DoubleFemale =
    [
        "Anna-Karin", "Anna-Lena", "Ann-Sofie", "Ann-Christin", "Ann-Charlotte",
        "Eva-Lena", "Eva-Karin", "Britt-Marie", "Maj-Britt", "Anna-Maria",
        "Lena-Maria", "Ann-Marie", "Karin-Sofia", "Inga-Lill", "Gun-Britt",
        "Ann-Louise", "Ann-Kristin", "Anna-Clara", "Anna-Stina", "Britt-Inger",
        "Eva-Britt", "Gun-Marie", "Inga-Britt", "Kerstin-Maria", "Lill-Marie",
        "Maj-Lis", "Mari-Ann", "Marie-Louise", "Rose-Marie", "Sara-Lena",
        "Sonja-Lena", "Ulla-Britt", "Elsa-Maria", "Ebba-Sofia", "Ida-Maria",
    ];
    static readonly string[] DoubleMale =
    [
        "Lars-Erik", "Per-Olof", "Jan-Erik", "Karl-Johan", "Carl-Johan", "Sven-Erik",
        "Lars-Göran", "Per-Anders", "Nils-Erik", "Jan-Olof", "Karl-Erik", "Bengt-Göran",
        "Hans-Åke", "Per-Erik", "Lars-Olof", "Bo-Göran", "Carl-Axel", "Claes-Göran",
        "Gustav-Adolf", "Jan-Åke", "Karl-Gustav", "Lars-Gunnar", "Lars-Ivar", "Leif-Åke",
        "Mats-Olov", "Nils-Göran", "Olle-Bertil", "Per-Gunnar", "Sven-Olof", "Stig-Arne",
        "Tor-Björn", "Ulf-Peter", "Bengt-Åke", "Hans-Olof", "Sten-Åke", "Jan-Ove",
    ];

    static string FirstName(char? gender, bool hyphenated, Rng r)
    {
        if (hyphenated)
            return r.Choice(gender == 'F' ? DoubleFemale : gender == 'M' ? DoubleMale : [.. DoubleFemale, .. DoubleMale]);
        return gender == 'F' ? MiniFaker.FirstNameFemale(r) : gender == 'M' ? MiniFaker.FirstNameMale(r) : MiniFaker.FirstName(r);
    }

    static string LastName(bool hyphenated, Rng r)
    {
        var name = MiniFaker.LastName(r);
        return hyphenated ? $"{name}-{MiniFaker.LastName(r)}" : name;
    }

    static readonly string[] SxzSurnames =
        ["Lindfors", "Wikfors", "Bergfors", "Hedfors", "Rehnfors", "Fors", "Malmros", "Ros", "Lantz", "Frantz", "Schultz", "Fritz", "Wentz", "Kranz"];
    static readonly string[] SxzCities = ["Borås", "Västerås", "Vännäs", "Robertsfors", "Bollnäs", "Kramfors", "Hagfors"];

    static bool EndsSxz(string word) => word.Length > 0 && "sxz".Contains(char.ToLowerInvariant(word[^1]));

    static readonly Regex NameSep = Rx.Py(@"[\s\-]+");

    static HashSet<string> LowerParts(string value, char sep) =>
        [.. value.Split(sep).Select(Py.Lower)];

    /// <summary>
    /// Swedish fake name with the shape of the original: number of parts, hyphenation,
    /// particles ('von'), gender of the first name, ALL-CAPS styling. Never reuses a real part.
    /// </summary>
    public static string Person(string original, Rng r)
    {
        var tokens = Py.Split(original);
        if (tokens.Length == 0) return MiniFaker.Name(r);
        var gender = Sv.NameGender(tokens[0]);
        var singleIsSurname = tokens.Length == 1 && !Sv.IsKnownFirstName(tokens[0]) && Sv.IsKnownName(tokens[0]);
        var originalParts = NameSep.Split(original).Where(p => p.Length > 0).Select(Py.Lower).ToHashSet();
        var outp = new List<string>();
        for (var i = 0; i < tokens.Length; i++)
        {
            var tok = tokens[i];
            if (Sv.NameParticles.Contains(Py.Lower(tok))) { outp.Add(tok); continue; }
            var hyph = tok.Contains('-');
            var cand = "";
            for (var attempt = 0; attempt < 20; attempt++)
            {
                if (i == 0 && !singleIsSurname) cand = FirstName(gender, hyph, r);
                else if (i < tokens.Length - 1 && Sv.IsKnownFirstName(tok)) cand = FirstName(gender, hyph, r); // middle name
                else cand = LastName(hyph, r);
                if (LowerParts(cand, '-').Overlaps(originalParts)) continue;
                // The last part must take the genitive like the original ("Mohammed" → "Mats" would collide).
                if (i == tokens.Length - 1 && EndsSxz(cand) != EndsSxz(tok))
                {
                    if (EndsSxz(tok) && attempt >= 10 && (i > 0 || singleIsSurname))
                    {
                        cand = r.Choice(SxzSurnames);
                        if (hyph) cand = $"{LastName(false, r)}-{cand}";
                        if (!LowerParts(cand, '-').Overlaps(originalParts)) break;
                    }
                    continue;
                }
                break;
            }
            outp.Add(cand);
        }
        return Sv.MatchCase(original, string.Join(" ", outp));
    }

    public static string Company(string original, Rng r) =>
        Sv.MatchCase(original, PreserveCompanySuffix(original, MiniFaker.Company(r)));

    static readonly Regex HouseNumber = Rx.Py(@"\s+(\d{1,4})([A-Za-z]|\s[A-Z])?(?![\wåäö])(.*)$");
    static readonly Regex LeadNumber = Rx.PyAnchored(@"^(\d{1,4}[A-Za-z]?)\s+");

    /// <summary>'Storgatan' → 'Björkvägen'; 'Storgatan 12B' → 'Björkvägen 7A'; '15 Oak Avenue' → '37 Björkvägen'.</summary>
    public static string Address(string original, Rng r)
    {
        if (original.Contains('\n')) return MiniFaker.Address(r).Replace("\n", ", ");
        if (original.StartsWith("Box ", StringComparison.Ordinal)) return "Box " + r.RandInt(1, 9).ToString(Inv) + r.Digits(NonDigit.Replace(original, "").Length - 1);
        var street = MiniFaker.StreetName(r);
        var lead = LeadNumber.Match(original);
        if (lead.Success)
            return $"{r.RandInt(1, lead.Groups[1].Length <= 2 ? 99 : 199)} {Sv.MatchCase(original[(lead.Index + lead.Length)..], street)}";
        var m = HouseNumber.Match(original);
        if (!m.Success) return Sv.MatchCase(original, street);
        var num = r.RandInt(1, m.Groups[1].Length <= 2 ? 99 : 199).ToString(Inv);
        var letter = "";
        if (m.Groups[2].Success)
            letter = (m.Groups[2].Value.StartsWith(' ') ? " " : "") + r.Choice("ABCD");
        return Sv.MatchCase(original, $"{street} {num}{letter}{m.Groups[3].Value}");
    }

    public static string City(string original, Rng r)
    {
        var o = Py.Strip(original);
        var city = MiniFaker.City(r);
        var ok = false;
        for (var k = 0; k < 20; k++)
        {
            if (EndsSxz(city) == EndsSxz(o)) { ok = true; break; }
            city = MiniFaker.City(r);
        }
        if (!ok && EndsSxz(o)) city = r.Choice(SxzCities.Where(c => Py.Lower(c) != Py.Lower(o)).ToArray());
        return Sv.MatchCase(original, city);
    }

    // First two digits of 3-digit country codes (Finland 358, Ireland 353 …).
    static readonly HashSet<string> ThreeDigitCcPrefixes =
        ["35", "37", "38", "42", "50", "59", "67", "68", "69", "85", "88", "96", "97", "99", "21", "22", "23", "24", "25", "26", "29"];

    static readonly Regex NonDigit = Rx.Py(@"\D");

    /// <summary>
    /// A number reserved for fiction, in the same format. Where there is none (or all are used), a random
    /// number that keeps the country code and the area/mobile prefix.
    /// </summary>
    public static string Phone(string original, Rng r, bool reserved = true)
    {
        if (reserved && SafeNumbers.Phone(original, r) is { } safe) return safe;
        var digits = NonDigit.Replace(original, "");
        var stripped = Py.LStrip(original);
        int keep;
        if (stripped.StartsWith("+46", StringComparison.Ordinal))
            keep = 3 + (Sv.Slice(digits, 2, 3) == "7" ? 2 : 1);
        else if (stripped.StartsWith('+'))
        {
            var d0 = Sv.Slice(digits, 0, 1);
            var cc = d0.Length == 1 && "17".Contains(d0) ? 1 : ThreeDigitCcPrefixes.Contains(Sv.Slice(digits, 0, 2)) ? 3 : 2;
            keep = cc + 1 + (original.Contains("(0)") ? 1 : 0);
        }
        else keep = Sv.Slice(digits, 1, 2) == "7" ? 3 : 2;
        keep = Math.Min(keep, digits.Length);
        return Sv.ReshapeDigits(original, digits[..keep] + r.Digits(digits.Length - keep));
    }

    static readonly HashSet<string> PublicMailDomains =
    [
        "gmail.com", "hotmail.com", "hotmail.se", "outlook.com", "outlook.se",
        "live.se", "live.com", "yahoo.com", "yahoo.se", "icloud.com", "me.com",
        "telia.com", "bredband.net", "spray.se", "msn.com", "protonmail.com", "proton.me",
    ];

    static List<string> NameParts(string name) =>
        NameSep.Split(name).Where(p => p.Length > 0 && !Sv.NameParticles.Contains(Py.Lower(p)))
            .Select(p => Py.Lower(Sv.AsciiFold(p))).ToList();

    static readonly Regex LocalSep = Rx.Py(@"[._\-]");
    static readonly Regex ShortLocal = Rx.PyFull("[a-z]{1,3}");

    /// <summary>
    /// Fake email keeping the shape: public webmail domains are kept, others become
    /// '&lt;surname&gt;.&lt;tld&gt;'; a local part built from the person's name gets the fake name.
    /// </summary>
    public static string Email(string original, Rng r, NameHint? hint = null)
    {
        var at = original.IndexOf('@');
        var local = at >= 0 ? original[..at] : original;
        var domain = at >= 0 ? original[(at + 1)..] : "";
        string? newLocal = null;
        if (hint is { } h && ReplaceNameParts(local, h.Original, h.Fake) is { } cand)
            newLocal = Py.Lower(Sv.AsciiFold(cand));
        if (newLocal is null)
        {
            var parts = NameParts(MiniFaker.Name(r));
            var sep = LocalSep.Match(local);
            if (sep.Success && parts.Count >= 2) newLocal = $"{parts[0]}{sep.Value}{parts[^1]}";
            else if (ShortLocal.IsMatch(Py.Lower(local))) newLocal = Sv.Slice(string.Concat(parts.Select(p => p[0])), 0, local.Length);
            else newLocal = parts[0];
        }
        string newDomain;
        if (PublicMailDomains.Contains(Py.Lower(domain))) newDomain = domain;
        else
        {
            var tld = domain.Contains('.') ? domain[(domain.LastIndexOf('.') + 1)..] : "se";
            newDomain = $"{Py.Lower(Sv.AsciiFold(MiniFaker.LastName(r)))}.{tld}";
        }
        return $"{newLocal}@{newDomain}";
    }

    static readonly Regex UrlParts = Rx.Py(@"^((?:https?|ftp)://)?(www\.)?([^/]+)(.*)$", RegexOptions.IgnoreCase | RegexOptions.Singleline);

    static readonly Regex Profile = Rx.Py(@"^(/(?:in|pub|people|person|user|users|profile|profil|personal|medarbetare)/)[^/?#]+", RegexOptions.IgnoreCase);

    // An order or customer number in the address: "/orders/004817".
    static readonly Regex PathNumber = Rx.Py(@"\d{4,}");

    /// <summary>New domain, same path — except name parts in the path, which get the fake person's name.</summary>
    public static string Url(string original, Rng r, NameHint? hint = null)
    {
        var m = UrlParts.Match(original);
        if (!m.Success) return MiniFaker.Url(r);
        var path = m.Groups[4].Value;
        var renamed = hint is { } h ? ReplaceNameParts(path, h.Original, h.Fake) : null;
        // A profile page names its owner, also when the name was not found in the text.
        path = renamed ?? Profile.Replace(path, p => p.Groups[1].Value + string.Join("-", NameParts(MiniFaker.Name(r))));
        return $"{m.Groups[1].Value}{m.Groups[2].Value}{MiniFaker.DomainName(r)}{PathNumber.Replace(path, n => CaseNumber(n.Value, r))}";
    }

    /// <summary>
    /// Swap the parts of a real name in <paramref name="text"/> (lower-cased, ASCII-folded)
    /// for the fake name's parts. Null if no part was found or the names don't line up.
    /// </summary>
    public static string? ReplaceNameParts(string text, string originalName, string fakeName)
    {
        var orig = NameParts(originalName);
        var fake = NameParts(fakeName);
        if (orig.Count != fake.Count) return null;
        var table = new Dictionary<string, string>();
        for (var i = 0; i < orig.Count; i++) table[orig[i]] = fake[i]; // later duplicates win, like dict(zip())
        var pat = Rx.Py("(?<![a-z])(" + string.Join("|", table.Keys.OrderByDescending(k => k.Length).Select(Rx.Escape)) + ")(?![a-z])");
        var folded = Py.Lower(Sv.AsciiFold(text));
        if (folded.Length != text.Length || !pat.IsMatch(folded)) return null;
        var sb = new StringBuilder();
        var pos = 0;
        foreach (Match mt in pat.Matches(folded))
        {
            sb.Append(text, pos, mt.Index - pos).Append(table[mt.Value]);
            pos = mt.Index + mt.Length;
        }
        return sb.Append(text, pos, text.Length - pos).ToString();
    }

    public static string Ip(string original, Rng r) => original.Contains(':') ? MiniFaker.Ipv6(r) : MiniFaker.Ipv4Private(r);

    public static string Vat(string original, Rng r)
    {
        var cc = original.Length >= 2 && Py.IsAlpha(original[..2]) ? Py.Upper(original[..2]) : "SE";
        if (cc == "SE")
        {
            // Swedish VAT = SE + organisationsnummer + 01
            var body = Orgnr(Sv.Slice(NonDigit.Replace(original, ""), 0, 10), r);
            return "SE" + Sv.ReshapeDigits(Sv.Slice(original, 2), body + "01");
        }
        var digits = NonDigit.Replace(original, "");
        return cc + Sv.ReshapeDigits(Sv.Slice(original, 2), r.Digits(digits.Length));
    }

    static readonly Regex LongDate = Rx.Py(@"^(\d{1,2})(:[ae])?(\s+)([A-Za-zåäöÅÄÖ]+\.?)(?:(\s+)(\d{4}))?$");
    static readonly (string Rx, string Fmt)[] NumericDates =
    [
        (@"^(\d{4})-(\d{1,2})-(\d{1,2})$", "Y-m-d"), (@"^(\d{4})/(\d{1,2})/(\d{1,2})$", "Y/m/d"),
        (@"^(\d{1,2})/(\d{1,2})/(\d{4})$", "d/m/Y"), (@"^(\d{1,2})\.(\d{1,2})\.(\d{4})$", "d.m.Y"),
        (@"^(\d{4})(\d{2})(\d{2})$", "Ymd"), (@"^(\d{1,2})/(\d{1,2}) (\d{4})$", "d/m Y"),
        (@"^(\d{4})\.(\d{1,2})\.(\d{1,2})$", "Y.m.d"),
        (@"^(\d{2})-(\d{2})-(\d{2})$", "y-m-d"), (@"^(\d{2})(\d{2})(\d{2})$", "ymd"),
    ];

    /// <summary>Shift the date by ±90 days, keeping the exact format (ISO, numeric, Swedish long forms).</summary>
    public static string Date(string original, Rng r)
    {
        var delta = r.RandInt(-90, 89);
        if (delta >= 0) delta++; // any of -90..90 except 0
        foreach (var (pattern, fmt) in NumericDates)
        {
            var m = Regex.Match(original, pattern, RegexOptions.CultureInvariant, Rx.Timeout);
            if (!m.Success) continue;
            var g = m.Groups.Values.Skip(1).Select(x => Py.Int(x.Value)).ToArray();
            var (y, mo, d) = fmt[0] is 'Y' or 'y' ? (g[0], g[1], g[2]) : (g[2], g[1], g[0]);
            if (fmt[0] == 'y') y += y > DateTime.Today.Year % 100 ? 1900 : 2000;
            if (y < 1 || mo is < 1 or > 12 || d < 1 || d > DateTime.DaysInMonth(y, mo)) continue;
            var dt = new DateTime(y, mo, d).AddDays(delta);
            string yy = dt.Year.ToString("D4", Inv), mm = dt.Month.ToString("D2", Inv), dd = dt.Day.ToString("D2", Inv);
            return fmt switch
            {
                "Y-m-d" => $"{yy}-{mm}-{dd}", "Y/m/d" => $"{yy}/{mm}/{dd}", "d/m/Y" => $"{dd}/{mm}/{yy}",
                "d.m.Y" => $"{dd}.{mm}.{yy}", "d/m Y" => $"{dt.Day}/{dt.Month} {yy}",
                "Y.m.d" => $"{yy}.{mm}.{dd}",
                "y-m-d" => $"{yy[2..]}-{mm}-{dd}", "ymd" => $"{yy[2..]}{mm}{dd}", _ => $"{yy}{mm}{dd}",
            };
        }
        var lm = LongDate.Match(Py.Strip(original));
        // Swedish writes months in lower case: "14 November" is English.
        if (lm.Success && EnglishMonths.Any(n => lm.Groups[4].Value.TrimEnd('.') is var w && (w == n || w == n[..3])) && !lm.Groups[2].Success
            && EnglishDate(original, delta) is { } english) return english;
        if (lm.Success)
        {
            var monthTok = lm.Groups[4].Value;
            if (Sv.ParseMonth(monthTok) is { } month)
            {
                var hasYear = lm.Groups[6].Success;
                var year = hasYear ? Py.Int(lm.Groups[6].Value) : 2000;
                var day = Py.Int(lm.Groups[1].Value);
                if (year >= 1 && day >= 1 && day <= DateTime.DaysInMonth(year, month))
                {
                    var dt = new DateTime(year, month, day).AddDays(delta);
                    var t = Py.Lower(monthTok).TrimEnd('.');
                    var isShort = Sv.MonthsShort.Contains(t) && !Sv.Months.Contains(t);
                    var name = (isShort ? Sv.MonthsShort : Sv.Months)[dt.Month - 1];
                    if (monthTok.EndsWith('.')) name += ".";
                    if (Py.IsUpper(monthTok)) name = Py.Upper(name);
                    else if (char.IsUpper(monthTok[0])) name = Py.Capitalize(name);
                    var ordinal = lm.Groups[2].Success
                        ? (dt.Day % 10 is 1 or 2 && dt.Day is not (11 or 12) ? ":a" : ":e") : "";
                    var outp = $"{dt.Day}{ordinal}{lm.Groups[3].Value}{name}";
                    if (hasYear) outp += $"{lm.Groups[5].Value}{dt.Year}";
                    return outp;
                }
            }
        }
        return EnglishDate(original, delta) ?? MiniFaker.Date(r);
    }

    static readonly string[] EnglishMonths =
        ["January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December"];
    static readonly Regex EnglishMonth = Rx.Py(@"[A-Z][a-z]{2,}");
    static readonly Regex EnglishDay = Rx.Py(@"(?<!\d)(\d{1,2})(st|nd|rd|th)?(?!\d)");
    static readonly Regex EnglishYear = Rx.Py(@"(?<!\d)\d{4}(?!\d)");

    /// <summary>"9 July 1985", "Jul 9th, 1985": day, month and year are swapped in place. Null if it is no such date.</summary>
    static string? EnglishDate(string original, int delta)
    {
        Match mm = EnglishMonth.Match(original), dm = EnglishDay.Match(original), ym = EnglishYear.Match(original);
        var month = Array.FindIndex(EnglishMonths, n => mm.Success && n.StartsWith(mm.Value[..3], StringComparison.Ordinal)) + 1;
        if (month == 0 || !dm.Success) return null;
        int year = ym.Success ? Py.Int(ym.Value) : 2000, day = Py.Int(dm.Groups[1].Value);
        if (year < 1 || day < 1 || day > DateTime.DaysInMonth(year, month)) return null;
        var dt = new DateTime(year, month, day).AddDays(delta);
        var name = EnglishMonths[dt.Month - 1];
        if (mm.Length <= 4 && mm.Value != EnglishMonths[month - 1]) name = name[..3];
        var ordinal = !dm.Groups[2].Success ? "" : dt.Day is 11 or 12 or 13 ? "th" : (dt.Day % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" };
        var parts = new List<(int At, int Length, string Text)> { (mm.Index, mm.Length, name), (dm.Index, dm.Length, dt.Day.ToString(Inv) + ordinal) };
        if (ym.Success) parts.Add((ym.Index, ym.Length, dt.Year.ToString("D4", Inv)));
        foreach (var (at, length, text) in parts.OrderByDescending(p => p.At)) original = original[..at] + text + original[(at + length)..];
        return original;
    }

    static readonly Regex Number = Rx.Py(@"\d+");

    public static string Age(string original, Rng r)
    {
        var m = Number.Match(original);
        if (!m.Success) return original;
        var n = Math.Max(0, Py.Int(m.Value) + r.Choice(new[] { -2, -1, 1, 2 }));
        return original[..m.Index] + n.ToString(Inv) + original[(m.Index + m.Length)..];
    }

    /// <summary>Same shape; keeps letter prefixes ('KS', 'T') and 4-digit years, randomises the rest.</summary>
    public static string CaseNumber(string original, Rng r) => Number.Replace(original, m =>
    {
        var tok = m.Value;
        if (tok.Length == 4 && tok[..2] is "19" or "20") return tok;
        // Court numbers end in a 2-digit year: 'T 1234-23'
        if (tok.Length == 2 && m.Index + m.Length == original.Length && m.Index > 0 && original[m.Index - 1] == '-') return tok;
        return r.RandInt(1, 9).ToString(Inv) + r.Digits(tok.Length - 1);
    });

    /// <summary>Generic ID (tax id, account, licence …): same letters, digits and separators.</summary>
    public static string IdNumber(string original, Rng r) => new(original.Select(c =>
        char.IsLetter(c) && char.IsUpper(c) ? r.Choice("ABCDEFGHIJKLMNOPQRSTUVWXYZ")
        : char.IsLetter(c) ? r.Choice("abcdefghijklmnopqrstuvwxyz")
        : char.IsDigit(c) ? (char)('0' + r.RandInt(0, 9))
        : c).ToArray());

    // --- Valid-checksum generators (valid_format.py) -------------------------

    /// <summary>
    /// Fake personnummer with the same shape and a valid checksum. Keeps 10/12-digit form,
    /// separator, legal gender digit, samordningsnummer (day+60) and age within ±3 years.
    /// </summary>
    public static string Personnummer(string original, Rng r)
    {
        // "850709-XXXX": the hidden digits stay hidden.
        var masked = original.Length > 0 && original[^1] is 'X' or 'x' or '*';
        var d = NonDigit.Replace(original, "") + (masked ? "0000" : "");
        var twelve = d.Length == 12;
        var thisYear = DateTime.Today.Year;
        int? origYear = null;
        if (twelve) origYear = Py.Int(d[..4]);
        else if (d.Length == 10)
        {
            var yy = Py.Int(d[..2]);
            var bas = thisYear - (original.Contains('+') ? 100 : 0);
            origYear = bas - ((bas - yy) % 100 + 100) % 100;
        }
        var year = origYear is { } oy && oy != 0 ? oy + r.RandInt(-3, 3) : r.RandInt(1940, 2005);
        year = Math.Min(year, thisYear - 1);
        var month = r.RandInt(1, 12);
        var day = r.RandInt(1, 28);
        var coordination = d.Length >= 10 && Py.Int(d[^6..^4]) > 60;
        var dayField = coordination ? day + 60 : day;
        // Birth numbers 238 (woman) and 239 (man), as in the Swedish Tax Agency's test numbers. The agency
        // only guarantees the dates on its own list, so this makes a real person unlikely, not impossible.
        var man = d.Length >= 10 ? Py.Int(d[^2]) % 2 == 1 : r.RandInt(0, 1) == 1;
        var serial = man ? "239" : "238";
        var yymmdd = $"{(((year % 100) + 100) % 100).ToString("D2", Inv)}{month:D2}{dayField:D2}";
        var last4 = serial + Luhn.CheckDigit(yymmdd + serial).ToString(Inv);
        var head = twelve ? $"{year:D4}{month:D2}{dayField:D2}" : yymmdd;
        return masked ? Sv.ReshapeDigits(original, head) : Sv.ReshapeDigits(original, head + last4);
    }

    /// <summary>Random valid org number in the original's format; keeps the legal-form digit.</summary>
    public static string Orgnr(string original, Rng r)
    {
        var digits = NonDigit.Replace(original, "");
        var prefix16 = digits.Length == 12 && digits.StartsWith("16", StringComparison.Ordinal);
        if (prefix16) digits = digits[2..];
        var first = digits.Length > 0 && "256789".Contains(digits[0]) ? digits[0] : '5';
        var body = new StringBuilder().Append(first).Append(r.Digits(8));
        body[2] = (char)('0' + r.RandInt(2, 9));
        var full = body + Luhn.CheckDigit(body.ToString()).ToString(Inv);
        if (prefix16) full = "16" + full;
        return NonDigit.Replace(original, "").Length == full.Length ? Sv.ReshapeDigits(original, full) : full;
    }

    public static string Bankgiro(string original, Rng r)
    {
        var body = r.RandInt(1, 9).ToString(Inv) + r.Digits(NonDigit.Replace(original, "").Length - 2);
        return Sv.ReshapeDigits(original, body + Luhn.CheckDigit(body).ToString(Inv));
    }

    public static string Plusgiro(string original, Rng r)
    {
        var n = NonDigit.Replace(original, "").Length;
        var body = r.RandInt(1, 9).ToString(Inv) + r.Digits(Math.Max(0, n - 2));
        return Sv.ReshapeDigits(original, body + Luhn.CheckDigit(body).ToString(Inv));
    }

    public static string CreditCard(string original, Rng r, bool reserved = true)
    {
        var card = SafeNumbers.Card(NonDigit.Replace(original, ""), r, reserved);
        return original.Length > 0 ? Sv.ReshapeDigits(original, card) : card;
    }

    /// <summary>A valid Swedish IBAN, grouped in 4s with the original's separator if it had one.</summary>
    public static string IbanSe(string original, Rng r)
    {
        var bank = r.Choice(new[] { "500", "600", "800", "300", "120", "950" });
        var bban = bank + r.Digits(17);
        var rearranged = System.Numerics.BigInteger.Parse(bban + "281400", Inv); // S=28, E=14, check "00"
        var check = 98 - (int)(rearranged % 97);
        var value = $"SE{check:D2}{bban}";
        var sep = original.FirstOrDefault(c => !char.IsLetterOrDigit(c));
        if (sep != default)
            value = string.Join(sep, Enumerable.Range(0, (value.Length + 3) / 4).Select(i => Sv.Slice(value, i * 4, i * 4 + 4)));
        return value;
    }

    public static string PostalCode(string original, Rng r)
    {
        var digits = $"{r.RandInt(100, 989)}{r.RandInt(0, 99):D2}";
        return original.Length > 0 ? Sv.ReshapeDigits(original, digits) : $"{digits[..3]} {digits[3..]}";
    }

    static readonly Regex NewPlate = Rx.Py(@"[A-Z]\s?\d{2}[A-Z]$");
    const string PlateLetters = "ABCDEFGHJKLMNOPRSTUWXYZ";

    public static string LicensePlate(string original, Rng r)
    {
        var newFormat = NewPlate.IsMatch(Py.Upper(original));
        var head = new string([r.Choice(PlateLetters), r.Choice(PlateLetters), r.Choice(PlateLetters)]);
        var tail = newFormat ? $"{r.RandInt(0, 99):D2}{r.Choice(PlateLetters)}" : r.RandInt(0, 999).ToString("D3", Inv);
        return $"{head}{(original.Contains(' ') ? " " : "")}{tail}";
    }

    public static string Passport(string original, Rng r)
    {
        if (original.Length == 0) return r.Digits(8);
        return new string(original.Select(c =>
            char.IsLetter(c) ? r.Choice("ABCDEFGHIJKLMNOPQRSTUVWXYZ") : char.IsDigit(c) ? (char)('0' + r.RandInt(0, 9)) : c).ToArray());
    }

    /// <summary>
    /// A fake for any entity type. Unknown types get an opaque token. <paramref name="reserved"/>: prefer
    /// phone and card numbers that nobody has; there are few of them, so a long document can run out.
    /// </summary>
    public static string Generate(string type, string original, Rng r, NameHint? hint = null, bool reserved = true) => type switch
    {
        "PERSON" => Person(original, r),
        "COMPANY" => Company(original, r),
        "STREET" or "ADDRESS" => Address(original, r),
        "CITY" => City(original, r),
        "POSTAL_CODE" => PostalCode(original, r),
        "PHONE" => Phone(original, r, reserved),
        "EMAIL" => Email(original, r, hint),
        "URL" => Url(original, r, hint),
        "IP" => Ip(original, r),
        "PERSONNUMMER" => Personnummer(original, r),
        "ORGNR" => Orgnr(original, r),
        "BANKGIRO" => Bankgiro(original, r),
        "PLUSGIRO" => Plusgiro(original, r),
        "CREDIT_CARD" => CreditCard(original, r, reserved),
        "IBAN" => IbanSe(original, r),
        "VAT" => Vat(original, r),
        "LICENSE_PLATE" => LicensePlate(original, r),
        "PASSPORT" => Passport(original, r),
        "CASE_NUMBER" => CaseNumber(original, r),
        "ID_NUMBER" or "BANK_ACCOUNT" => IdNumber(original, r),
        "SECRET" => $"[Secret-{r.RandInt(1000, 9999)}]",
        // Mixed case on purpose: an ALL-CAPS occurrence then gets "[REDACTED-123]", which restore can tell apart.
        "CUSTOM" => Sv.MatchCase(original, $"[Redacted-{r.RandInt(100, 999)}]"),
        "DATE" => Date(original, r),
        "AGE" => Age(original, r),
        _ => $"[{type}_{r.RandInt(1000, 9999)}]",
    };
}
