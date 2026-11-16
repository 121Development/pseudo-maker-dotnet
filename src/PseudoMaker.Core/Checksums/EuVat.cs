using static PseudoMaker.Core.Checksums.PyStr;

namespace PseudoMaker.Core.Checksums;

/// <summary>
/// EU VAT number validation, a port of python-stdnum's <c>stdnum.eu.vat.is_valid</c>
/// and every country module it dispatches to (EL/GR is Greece, XI is Northern
/// Ireland via <c>stdnum.gb.vat</c>, EU/IM are OSS numbers via <c>stdnum.eu.oss</c>).
/// </summary>
/// <remarks>
/// Each method mirrors the corresponding stdnum <c>validate()</c> line by line,
/// including its <c>compact()</c>. Where stdnum raises something other than a
/// ValidationError (a few malformed inputs reach <c>int()</c>), this returns false.
/// </remarks>
public static class EuVat
{
    private static readonly HashSet<string> MemberStates = new(StringComparer.Ordinal)
    {
        "at", "be", "bg", "cy", "cz", "de", "dk", "ee", "es", "fi", "fr", "gr",
        "hr", "hu", "ie", "it", "lt", "lu", "lv", "mt", "nl", "pl", "pt", "ro",
        "se", "si", "sk", "xi",
    };

    /// <summary>stdnum <c>eu.vat.is_valid(value)</c>.</summary>
    public static bool IsValid(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        string number = Strip(Upper(Clean(Fold(value), string.Empty)));
        string cc = LowerCountry(Sl(number, 0, 2));
        if (cc is "eu" or "im")
        {
            return Oss(number);
        }

        if (cc == "el")
        {
            cc = "gr";
        }

        if (!MemberStates.Contains(cc))
        {
            return false;
        }

        return cc switch
        {
            "at" => At(number),
            "be" => Be(number),
            "bg" => Bg(number),
            "cy" => Cy(number),
            "cz" => Cz(number),
            "de" => De(number),
            "dk" => Dk(number),
            "ee" => Ee(number),
            "es" => Es(number),
            "fi" => Fi(number),
            "fr" => Fr(number),
            "gr" => Gr(number),
            "hr" => Hr(number),
            "hu" => Hu(number),
            "ie" => Ie(number),
            "it" => It(number),
            "lt" => Lt(number),
            "lu" => Lu(number),
            "lv" => Lv(number),
            "mt" => Mt(number),
            "nl" => Nl(number),
            "pl" => Pl(number),
            "pt" => Pt(number),
            "ro" => Ro(number),
            "se" => Se(number),
            "si" => Si(number),
            "sk" => Sk(number),
            "xi" => Gb(number),
            _ => false,
        };
    }

    /// <summary>The usual compact(): clean(dels).upper().strip() and drop the country prefix.</summary>
    private static string C(string number, string dels, string prefix) =>
        DropPrefix(CleanUpperStrip(number, dels), prefix);

    private static bool WeightedMod(string number, ReadOnlySpan<int> weights, int mod, out int result)
    {
        result = 0;
        if (!TryWeightedSum(weights, number, out int sum))
        {
            return false;
        }

        result = Mod(sum, mod);
        return true;
    }

    private static bool Int(string s, out int value)
    {
        value = 0;
        if (!TryInt(s, out var big) || big > int.MaxValue || big < int.MinValue)
        {
            // only reached with values that are rejected anyway; keep the caller false
            return false;
        }

        value = (int)big;
        return true;
    }

    // stdnum.at.uid
    private static bool At(string number)
    {
        number = C(number, " -./", "AT");
        if (Sl(number, 0, 1) != "U" || !IsDigits(Sl(number, 1)))
        {
            return false;
        }

        if (number.Length != 9)
        {
            return false;
        }

        // calc_check_digit(number[:-1]) = str((6 - luhn.checksum(number[1:])) % 10)
        if (!Luhn.TryChecksum(Sl(Sl(number, 0, -1), 1), out int ck))
        {
            return false;
        }

        return Str(Mod(6 - ck, 10)) == Sl(number, -1);
    }

    // stdnum.be.vat
    private static bool Be(string number)
    {
        number = CleanUpperStrip(number, " -./");
        number = DropPrefix(number, "BE");
        if (number.StartsWith("(0)", StringComparison.Ordinal))
        {
            number = "0" + number[3..];
        }

        if (number.Length == 9)
        {
            number = "0" + number;
        }

        if (!IsDigits(number) || !TryInt(number, out var all) || all <= 0)
        {
            return false;
        }

        if (number.Length != 10 || !In(number[0], "01"))
        {
            return false;
        }

        return TryInt(Sl(number, 0, -2), out var a) && TryInt(Sl(number, -2), out var b) && Mod(a + b, 97) == 0;
    }

    // stdnum.bg.vat
    private static bool Bg(string number)
    {
        number = C(number, " -.", "BG");
        if (!IsDigits(number))
        {
            return false;
        }

        if (number.Length == 9)
        {
            return BgLegal(Sl(number, 0, -1), out string check) && Sl(number, -1) == check;
        }

        if (number.Length == 10)
        {
            if (BgEgn(number) || BgPnf(number))
            {
                return true;
            }

            return TryWeightedSum([4, 3, 2, 7, 6, 5, 4, 3, 2], Sl(number, 0, -1), out int sum)
                && Sl(number, -1) == Str(Mod(11 - sum, 11));
        }

        return false;
    }

    private static bool BgLegal(string number, out string check)
    {
        check = string.Empty;
        int s1 = 0, s2 = 0;
        for (int i = 0; i < number.Length; i++)
        {
            if (!TryDigit(number[i], out int d))
            {
                return false;
            }

            s1 += (i + 1) * d;
            s2 += (i + 3) * d;
        }

        int c = s1 % 11;
        if (c == 10)
        {
            c = s2 % 11;
        }

        check = Str(c % 10);
        return true;
    }

    // stdnum.bg.egn
    private static bool BgEgn(string number)
    {
        number = CleanUpperStrip(number, " -.");
        if (!IsDigits(number) || number.Length != 10)
        {
            return false;
        }

        if (!Int(Sl(number, 0, 2), out int year) || !Int(Sl(number, 2, 4), out int month) || !Int(Sl(number, 4, 6), out int day))
        {
            return false;
        }

        year += 1900;
        if (month > 40)
        {
            year += 100;
            month -= 40;
        }
        else if (month > 20)
        {
            year -= 100;
            month -= 20;
        }

        if (!IsDate(year, month, day))
        {
            return false;
        }

        return TryWeightedSum([2, 4, 8, 5, 10, 9, 7, 3, 6], Sl(number, 0, -1), out int sum)
            && Str(sum % 11 % 10) == Sl(number, -1);
    }

    // stdnum.bg.pnf
    private static bool BgPnf(string number)
    {
        number = CleanUpperStrip(number, " -.");
        if (!IsDigits(number) || number.Length != 10)
        {
            return false;
        }

        return TryWeightedSum([21, 19, 17, 13, 11, 9, 7, 3, 1], Sl(number, 0, -1), out int sum)
            && Str(sum % 10) == Sl(number, -1);
    }

    // stdnum.cy.vat
    private static bool Cy(string number)
    {
        number = C(number, " -", "CY");
        if (!IsDigits(Sl(number, 0, -1)))
        {
            return false;
        }

        if (number.Length != 9 || Sl(number, 0, 2) == "12")
        {
            return false;
        }

        string body = Sl(number, 0, -1);
        int[] translation = [1, 0, 5, 7, 9, 13, 15, 17, 19, 21];
        int sum = 0;
        for (int i = 0; i < body.Length; i++)
        {
            char c = body[i];
            if (i % 2 == 0)
            {
                // dict lookup: only the ASCII digits are keys
                if (c is < '0' or > '9')
                {
                    return false;
                }

                sum += translation[c - '0'];
            }
            else
            {
                if (!TryDigit(c, out int d))
                {
                    return false;
                }

                sum += d;
            }
        }

        return Sl(number, -1) == "ABCDEFGHIJKLMNOPQRSTUVWXYZ"[sum % 26].ToString();
    }

    // stdnum.cz.dic
    private static bool Cz(string number)
    {
        number = C(number, " /", "CZ");
        if (!IsDigits(number))
        {
            return false;
        }

        if (number.Length == 8)
        {
            if (number.StartsWith('9'))
            {
                return false;
            }

            if (!TrySum8MinusI(Sl(number, 0, -1), out int sum))
            {
                return false;
            }

            int check = Mod(11 - sum, 11);
            return Str((check == 0 ? 1 : check) % 10) == Sl(number, -1);
        }

        if (number.Length == 9 && number.StartsWith('6'))
        {
            if (!TrySum8MinusI(Sl(number, 1, -1), out int sum))
            {
                return false;
            }

            int check = sum % 11;
            return Str(Mod(8 - Mod(10 - check, 11), 10)) == Sl(number, -1);
        }

        if (number.Length is 9 or 10)
        {
            return CzRc(number);
        }

        return false;
    }

    // sum((8 - i) * int(n) for i, n in enumerate(number))
    private static bool TrySum8MinusI(string number, out int sum)
    {
        sum = 0;
        for (int i = 0; i < number.Length; i++)
        {
            if (!TryDigit(number[i], out int d))
            {
                return false;
            }

            sum += (8 - i) * d;
        }

        return true;
    }

    // stdnum.cz.rc (also stdnum.sk.rc)
    private static bool CzRc(string number)
    {
        number = CleanUpperStrip(number, " /");
        if (!IsDigits(number) || number.Length is not (9 or 10))
        {
            return false;
        }

        if (!Int(Sl(number, 0, 2), out int yy) || !Int(Sl(number, 2, 4), out int mm) || !Int(Sl(number, 4, 6), out int day))
        {
            return false;
        }

        int year = 1900 + yy;
        int month = mm % 50 % 20;
        if (number.Length == 9)
        {
            if (year >= 1980)
            {
                year -= 100;
            }

            if (year > 1953)
            {
                return false;
            }
        }
        else if (year < 1954)
        {
            year += 100;
        }

        if (!IsDate(year, month, day))
        {
            return false;
        }

        if (number.Length == 10)
        {
            if (!TryInt(Sl(number, 0, -1), out var body))
            {
                return false;
            }

            return Sl(number, -1) == Str(Mod(body, 11) % 10);
        }

        return true;
    }

    // stdnum.de.vat
    private static bool De(string number)
    {
        number = C(number, " -./,", "DE");
        if (!IsDigits(number) || number[0] == '0')
        {
            return false;
        }

        return number.Length == 9 && Mod11_10IsValid(number);
    }

    // stdnum.dk.cvr
    private static bool Dk(string number)
    {
        number = C(number, " -.,/:", "DK");
        if (!IsDigits(number) || number[0] == '0')
        {
            return false;
        }

        return number.Length == 8 && WeightedMod(number, [2, 7, 6, 5, 4, 3, 2, 1], 11, out int r) && r == 0;
    }

    // stdnum.ee.kmkr
    private static bool Ee(string number)
    {
        number = C(number, " ", "EE");
        return IsDigits(number) && number.Length == 9
            && WeightedMod(number, [3, 7, 1, 3, 7, 1, 3, 7, 1], 10, out int r) && r == 0;
    }

    // stdnum.es.nif
    private static bool Es(string number)
    {
        number = C(number, " -", "ES");
        if (!IsDigits(Sl(number, 1, -1)) || number.Length != 9)
        {
            return false;
        }

        char first = number[0];
        if (In(first, "KLM"))
        {
            return DniCheck(Sl(number, 1, -1), out char check) && Sl(number, -1) == check.ToString();
        }

        if (IsDigits(first.ToString()))
        {
            return EsDni(number);
        }

        if (In(first, "XYZ"))
        {
            return EsNie(number);
        }

        return EsCif(number);
    }

    // stdnum.es.dni.calc_check_digit
    private static bool DniCheck(string number, out char check)
    {
        check = '\0';
        if (!TryInt(number, out var v))
        {
            return false;
        }

        check = "TRWAGMYFPDXBNJZSQVHLCKE"[Mod(v, 23)];
        return true;
    }

    // stdnum.es.dni
    private static bool EsDni(string number)
    {
        number = CleanUpperStrip(number, " -");
        if (!IsDigits(Sl(number, 0, -1)) || number.Length != 9)
        {
            return false;
        }

        return DniCheck(Sl(number, 0, -1), out char check) && Sl(number, -1) == check.ToString();
    }

    // stdnum.es.nie
    private static bool EsNie(string number)
    {
        number = CleanUpperStrip(number, " -");
        string head = Sl(number, 0, 1);
        if (!IsDigits(Sl(number, 1, -1)) || !"XYZ".Contains(head, StringComparison.Ordinal))
        {
            return false;
        }

        if (number.Length != 9)
        {
            return false;
        }

        string body = Sl(number, 0, -1);
        string converted = Str("XYZ".IndexOf(body[0], StringComparison.Ordinal)) + body[1..];
        return DniCheck(converted, out char check) && Sl(number, -1) == check.ToString();
    }

    // stdnum.es.cif
    private static bool EsCif(string number)
    {
        number = CleanUpperStrip(number, " -");
        if (!IsDigits(Sl(number, 1, -1)) || number.Length != 9)
        {
            return false;
        }

        if (!In(number[0], "ABCDEFGHJNPQRSUVW"))
        {
            return false;
        }

        // calc_check_digits(number[:-1]): luhn digit plus its letter
        if (!Luhn.TryCalcCheckDigit(Sl(Sl(number, 0, -1), 1), out char digit))
        {
            return false;
        }

        string checks = digit.ToString() + "JABCDEFGHI"[digit - '0'];
        return checks.Contains(number[^1], StringComparison.Ordinal);
    }

    // stdnum.fi.alv
    private static bool Fi(string number)
    {
        number = C(number, " -", "FI");
        return IsDigits(number) && number.Length == 8
            && WeightedMod(number, [7, 9, 10, 5, 8, 4, 2, 1], 11, out int r) && r == 0;
    }

    // stdnum.fr.tva
    private static bool Fr(string number)
    {
        const string alphabet = "0123456789ABCDEFGHJKLMNPQRSTUVWXYZ";
        number = C(number, " -.", "FR");
        foreach (char c in Sl(number, 0, 2))
        {
            if (!In(c, alphabet))
            {
                return false;
            }
        }

        if (!IsDigits(Sl(number, 2)) || number.Length != 11)
        {
            return false;
        }

        if (Sl(number, 2, 5) != "000" && !FrSiren(Sl(number, 2)))
        {
            return false;
        }

        if (IsDigits(number))
        {
            return TryInt(Sl(number, 0, 2), out var check) && TryInt(Sl(number, 2) + "12", out var body)
                && check == Mod(body, 97);
        }

        int i0 = alphabet.IndexOf(number[0], StringComparison.Ordinal);
        int i1 = alphabet.IndexOf(number[1], StringComparison.Ordinal);
        int chk = IsDigits(number[0].ToString()) ? (i0 * 24) + i1 - 10 : (i0 * 34) + i1 - 100;
        return TryInt(Sl(number, 2), out var rest) && Mod(rest + 1 + FloorDiv(chk, 11), 11) == Mod(chk, 11);
    }

    // stdnum.fr.siren
    private static bool FrSiren(string number)
    {
        number = Strip(Clean(number, " ."));
        return IsDigits(number) && number.Length == 9 && Luhn.Validate(number);
    }

    // stdnum.gb.vat (used for XI)
    private static bool Gb(string number)
    {
        number = CleanUpperStrip(number, " -.");
        if (number.StartsWith("GB", StringComparison.Ordinal) || number.StartsWith("XI", StringComparison.Ordinal))
        {
            number = number[2..];
        }

        if (number.Length == 5)
        {
            if (!IsDigits(Sl(number, 2)) || !Int(Sl(number, 2), out int n))
            {
                return false;
            }

            return (number.StartsWith("GD", StringComparison.Ordinal) && n < 500)
                || (number.StartsWith("HA", StringComparison.Ordinal) && n >= 500);
        }

        if (number.Length == 11 && Sl(number, 0, 6) is "GD8888" or "HA8888")
        {
            if (!IsDigits(Sl(number, 6)) || !Int(Sl(number, 6, 9), out int n) || !Int(Sl(number, 9, 11), out int c))
            {
                return false;
            }

            bool ok = (number.StartsWith("GD", StringComparison.Ordinal) && n < 500)
                || (number.StartsWith("HA", StringComparison.Ordinal) && n >= 500);
            return ok && n % 97 == c;
        }

        if (number.Length is 9 or 12)
        {
            if (!IsDigits(number) || !Int(Sl(number, 0, 3), out int head))
            {
                return false;
            }

            if (!WeightedMod(Sl(number, 0, 9), [8, 7, 6, 5, 4, 3, 2, 10, 1], 97, out int sum))
            {
                return false;
            }

            return head >= 100 ? sum is 0 or 42 or 55 : sum == 0;
        }

        return false;
    }

    // stdnum.gr.vat (EL and GR)
    private static bool Gr(string number)
    {
        number = CleanUpperStrip(number, " -./:");
        if (number.StartsWith("EL", StringComparison.Ordinal) || number.StartsWith("GR", StringComparison.Ordinal))
        {
            number = number[2..];
        }

        if (number.Length == 8)
        {
            number = "0" + number;
        }

        if (!IsDigits(number) || number.Length != 9)
        {
            return false;
        }

        long checksum = 0;
        foreach (char c in Sl(number, 0, -1))
        {
            if (!TryDigit(c, out int d))
            {
                return false;
            }

            checksum = (checksum * 2) + d;
        }

        return Str((int)(checksum * 2 % 11 % 10)) == Sl(number, -1);
    }

    // stdnum.hr.oib
    private static bool Hr(string number)
    {
        number = C(number, " -", "HR");
        return IsDigits(number) && number.Length == 11 && Mod11_10IsValid(number);
    }

    // stdnum.hu.anum
    private static bool Hu(string number)
    {
        number = C(number, " -", "HU");
        return IsDigits(number) && number.Length == 8
            && WeightedMod(number, [9, 7, 3, 1, 9, 7, 3, 1], 10, out int r) && r == 0;
    }

    // stdnum.ie.vat
    private static bool Ie(string number)
    {
        number = C(number, " -", "IE");
        if (!IsDigits(Sl(number, 0, 1)) || !IsDigits(Sl(number, 2, 7)))
        {
            return false;
        }

        foreach (char c in Sl(number, 7))
        {
            if (!In(c, IeAlphabet))
            {
                return false;
            }
        }

        if (number.Length is not (8 or 9))
        {
            return false;
        }

        string check;
        if (IsDigits(Sl(number, 0, 7)))
        {
            if (!IeCheck(Sl(number, 0, 7) + Sl(number, 8), out check))
            {
                return false;
            }
        }
        else if (In(number[1], "ABCDEFGHIJKLMNOPQRSTUVWXYZ+*"))
        {
            if (!IeCheck(Sl(number, 2, 7) + number[0], out check))
            {
                return false;
            }
        }
        else
        {
            return false;
        }

        return number[7].ToString() == check;
    }

    private const string IeAlphabet = "WABCDEFGHIJKLMNOPQRSTUV";

    // stdnum.ie.vat.calc_check_digit
    private static bool IeCheck(string number, out string check)
    {
        check = string.Empty;
        number = Zfill(C(number, " -", "IE"), 7);
        int sum = 0;
        string head = Sl(number, 0, 7);
        for (int i = 0; i < head.Length; i++)
        {
            if (!TryDigit(head[i], out int d))
            {
                return false;
            }

            sum += (8 - i) * d;
        }

        int idx = IeAlphabet.IndexOf(Sl(number, 7), StringComparison.Ordinal);
        if (idx < 0)
        {
            return false;
        }

        check = IeAlphabet[(sum + (9 * idx)) % 23].ToString();
        return true;
    }

    // stdnum.it.iva
    private static bool It(string number)
    {
        number = C(number, " -:", "IT");
        if (!IsDigits(number) || !TryInt(Sl(number, 0, 7), out var head) || head == 0)
        {
            return false;
        }

        if (number.Length != 11)
        {
            return false;
        }

        string office = Sl(number, 7, 10);
        bool okOffice = (string.CompareOrdinal("001", office) <= 0 && string.CompareOrdinal(office, "100") <= 0)
            || office is "120" or "121" or "888" or "999";
        return okOffice && Luhn.Validate(number);
    }

    // stdnum.lt.pvm
    private static bool Lt(string number)
    {
        number = C(number, " -", "LT");
        if (!IsDigits(number))
        {
            return false;
        }

        if (number.Length == 9)
        {
            if (number[7] != '1')
            {
                return false;
            }
        }
        else if (number.Length == 12)
        {
            if (number[10] != '1')
            {
                return false;
            }
        }
        else
        {
            return false;
        }

        string body = Sl(number, 0, -1);
        int s1 = 0, s2 = 0;
        for (int i = 0; i < body.Length; i++)
        {
            if (!TryDigit(body[i], out int d))
            {
                return false;
            }

            s1 += (1 + (i % 9)) * d;
            s2 += (1 + ((i + 2) % 9)) * d;
        }

        int check = s1 % 11;
        if (check == 10)
        {
            check = s2;
        }

        return Str(check % 11 % 10) == Sl(number, -1);
    }

    // stdnum.lu.tva
    private static bool Lu(string number)
    {
        number = C(number, " :.-", "LU");
        return IsDigits(number) && number.Length == 8
            && TryInt(Sl(number, 0, 6), out var v) && Pad2(Mod(v, 89)) == Sl(number, -2);
    }

    // stdnum.lv.pvn
    private static bool Lv(string number)
    {
        number = C(number, " -", "LV");
        if (!IsDigits(number) || number.Length != 11)
        {
            return false;
        }

        if (number[0] > '3')
        {
            return WeightedMod(number, [9, 1, 4, 8, 3, 10, 2, 5, 7, 6, 1], 11, out int r) && r == 3;
        }

        if (!number.StartsWith("32", StringComparison.Ordinal))
        {
            if (!Int(Sl(number, 0, 2), out int day) || !Int(Sl(number, 2, 4), out int month)
                || !Int(Sl(number, 4, 6), out int year) || !TryDigit(number[6], out int century))
            {
                return false;
            }

            year += 1800 + (century * 100);
            if (!IsDate(year, month, day))
            {
                return false;
            }
        }

        return TryWeightedSum([10, 5, 8, 4, 2, 1, 6, 3, 7, 9], Sl(number, 0, -1), out int sum)
            && Str((1 + sum) % 11 % 10) == Sl(number, -1);
    }

    // stdnum.mt.vat
    private static bool Mt(string number)
    {
        number = C(number, " -", "MT");
        if (!IsDigits(number) || number[0] == '0')
        {
            return false;
        }

        return number.Length == 8 && WeightedMod(number, [3, 4, 6, 7, 8, 9, 10, 1], 37, out int r) && r == 0;
    }

    // stdnum.nl.btw
    private static bool Nl(string number)
    {
        number = C(number, " -.", "NL");
        number = BsnCompact(Sl(number, 0, -3)) + Sl(number, -3);
        if (!IsDigits(Sl(number, 0, 9)) || !TryInt(Sl(number, 0, 9), out var a) || a <= 0)
        {
            return false;
        }

        if (!IsDigits(Sl(number, 10)) || !TryInt(Sl(number, 10), out var b) || b <= 0)
        {
            return false;
        }

        if (number.Length != 12 || number[9] != 'B')
        {
            return false;
        }

        return Bsn(Sl(number, 0, 9)) || Mod97IsValid("NL" + number);
    }

    // stdnum.nl.bsn.compact
    private static string BsnCompact(string number) => Zfill(Strip(Clean(number, " -.")), 9);

    // stdnum.nl.bsn.is_valid
    private static bool Bsn(string number)
    {
        number = BsnCompact(number);
        if (!IsDigits(number) || !TryInt(number, out var v) || v <= 0 || number.Length != 9)
        {
            return false;
        }

        if (!TryDigit(number[^1], out int last))
        {
            return false;
        }

        string head = Sl(number, 0, -1);
        int sum = 0;
        for (int i = 0; i < head.Length; i++)
        {
            if (!TryDigit(head[i], out int d))
            {
                return false;
            }

            sum += (9 - i) * d;
        }

        return Mod(sum - last, 11) == 0;
    }

    // stdnum.pl.nip
    private static bool Pl(string number)
    {
        number = C(number, " -", "PL");
        return IsDigits(number) && number.Length == 10
            && WeightedMod(number, [6, 5, 7, 2, 3, 4, 5, 6, 7, -1], 11, out int r) && r == 0;
    }

    // stdnum.pt.nif
    private static bool Pt(string number)
    {
        number = C(number, " -.", "PT");
        if (!IsDigits(number) || number[0] == '0' || number.Length != 9)
        {
            return false;
        }

        return TryWeightedSum([9, 8, 7, 6, 5, 4, 3, 2], Sl(number, 0, -1), out int s)
            && Str(Mod(11 - s, 11) % 10) == Sl(number, -1);
    }

    // stdnum.ro.cf
    private static bool Ro(string number)
    {
        number = CleanUpperStrip(number, " -");
        string cnumber = DropPrefix(number, "RO");
        if (cnumber.Length == 13)
        {
            return RoCnp(cnumber);
        }

        if (cnumber.Length is >= 2 and <= 10)
        {
            return RoCui(number);
        }

        return false;
    }

    private static readonly HashSet<string> RoCounties = new(StringComparer.Ordinal)
    {
        "01", "02", "03", "04", "05", "06", "07", "08", "09", "10", "11", "12", "13", "14", "15", "16", "17",
        "18", "19", "20", "21", "22", "23", "24", "25", "26", "27", "28", "29", "30", "31", "32", "33", "34",
        "35", "36", "37", "38", "39", "40", "41", "42", "43", "44", "45", "46", "47", "48", "51", "52", "70",
        "80", "81", "82", "83",
    };

    // stdnum.ro.cnp
    private static bool RoCnp(string number)
    {
        number = Strip(Clean(number, " -"));
        if (!IsDigits(number) || !In(number[0], "123456789") || number.Length != 13)
        {
            return false;
        }

        int century = number[0] switch
        {
            '1' or '2' => 1900,
            '3' or '4' => 1800,
            '5' or '6' => 2000,
            _ => 1900,
        };
        if (!Int(Sl(number, 1, 3), out int yy) || !Int(Sl(number, 3, 5), out int month) || !Int(Sl(number, 5, 7), out int day))
        {
            return false;
        }

        if (!IsDate(yy + century, month, day) || !RoCounties.Contains(Sl(number, 7, 9)))
        {
            return false;
        }

        if (!TryWeightedSum([2, 7, 9, 1, 4, 6, 3, 5, 8, 2, 7, 9], Sl(number, 0, -1), out int sum))
        {
            return false;
        }

        int check = sum % 11;
        return (check == 10 ? "1" : Str(check)) == Sl(number, -1);
    }

    // stdnum.ro.cui
    private static bool RoCui(string number)
    {
        number = C(number, " -", "RO");
        if (!IsDigits(number) || number[0] == '0' || number.Length is < 2 or > 10)
        {
            return false;
        }

        string body = Zfill(Sl(number, 0, -1), 9);
        return TryWeightedSum([7, 5, 3, 2, 1, 7, 5, 3, 2], body, out int sum)
            && Str(10 * sum % 11 % 10) == Sl(number, -1);
    }

    // stdnum.se.vat
    private static bool Se(string number)
    {
        number = C(number, " -.", "SE");
        if (!IsDigits(number) || Sl(number, -2) != "01")
        {
            return false;
        }

        // stdnum.se.orgnr.validate(number[:-2])
        string orgnr = Strip(Clean(Sl(number, 0, -2), " -."));
        return IsDigits(orgnr) && orgnr.Length == 10 && Luhn.Validate(orgnr);
    }

    // stdnum.si.ddv
    private static bool Si(string number)
    {
        number = C(number, " -", "SI");
        if (!IsDigits(number) || number.StartsWith('0') || number.Length != 8)
        {
            return false;
        }

        if (!TrySum8MinusI(Sl(number, 0, -1), out int sum))
        {
            return false;
        }

        int check = 11 - (sum % 11);
        return (check == 10 ? "0" : Str(check)) == Sl(number, -1);
    }

    // stdnum.sk.dph
    private static bool Sk(string number)
    {
        number = C(number, " -", "SK");
        if (!IsDigits(number) || number.Length != 10)
        {
            return false;
        }

        if (CzRc(number))
        {
            return true;
        }

        if (number[0] == '0' || !TryDigit(number[2], out int third) || third is not (2 or 3 or 4 or 7 or 8 or 9))
        {
            return false;
        }

        return TryInt(number, out var v) && Mod(v, 11) == 0;
    }

    // stdnum.eu.oss (EU and IM prefixes)
    private static bool Oss(string number)
    {
        number = CleanUpperStrip(number, " -");
        if (number.StartsWith("EU", StringComparison.Ordinal))
        {
            if (number.Length != 11)
            {
                return false;
            }
        }
        else if (number.StartsWith("IM", StringComparison.Ordinal))
        {
            if (number.Length != 12)
            {
                return false;
            }
        }
        else
        {
            return false;
        }

        return IsDigits(Sl(number, 2)) && OssStates.Contains(Sl(number, 2, 5));
    }

    private static readonly HashSet<string> OssStates = new(StringComparer.Ordinal)
    {
        "040", "056", "100", "191", "196", "203", "208", "233", "246", "250", "276", "300", "348", "372",
        "380", "428", "440", "442", "470", "528", "616", "620", "642", "703", "705", "724", "752", "900",
    };
}
