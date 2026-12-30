using static PseudoMaker.Core.Checksums.PyStr;

namespace PseudoMaker.Core.Checksums;

/// <summary>
/// IBAN validation, a port of python-stdnum's <c>stdnum.iban</c> (registry from
/// <c>iban.dat</c>, ISO 7064 mod 97-10, and the country checks stdnum performs for
/// BE, ES, ME and NO).
/// </summary>
public static class Iban
{
    private static readonly Dictionary<string, (char Kind, int Count)[]> Registry = BuildRegistry();

    private static Dictionary<string, (char Kind, int Count)[]> BuildRegistry()
    {
        var registry = new Dictionary<string, (char, int)[]>(StringComparer.Ordinal);
        foreach ((string country, string bban) in StdnumTables.IbanRegistry)
        {
            // structure such as "4!a6!n8!n"
            var parts = new List<(char, int)>();
            foreach (string piece in bban.Split('!'))
            {
                // pieces look like "4", "a6", "n8", "n" (kind of the previous count, then the next count)
                if (piece.Length > 0 && char.IsAsciiLetter(piece[0]))
                {
                    int last = parts.Count - 1;
                    parts[last] = (piece[0], parts[last].Item2);
                    if (piece.Length > 1)
                    {
                        parts.Add(('?', int.Parse(piece[1..], System.Globalization.CultureInfo.InvariantCulture)));
                    }
                }
                else if (piece.Length > 0)
                {
                    parts.Add(('?', int.Parse(piece, System.Globalization.CultureInfo.InvariantCulture)));
                }
            }

            registry[country] = [.. parts];
        }

        return registry;
    }

    /// <summary>Total length of an IBAN for a country code (upper case), or null for an unknown country.</summary>
    public static int? Length(string country) => Registry.TryGetValue(country, out var parts) ? 4 + parts.Sum(p => p.Count) : null;

    /// <summary>
    /// stdnum <c>iban.compact</c>: <c>clean(number, ' -.').strip().upper()</c>, i.e. maps
    /// Unicode dashes/spaces/digits to ASCII, removes spaces, dashes and dots,
    /// trims whitespace and upper-cases (Python full case mapping).
    /// </summary>
    public static string Compact(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        List<int> cps = CodePoints(value);

        // clean(): character map, then delete
        var cleaned = new List<int>(cps.Count);
        foreach (int cp in cps)
        {
            int m = MapChar(cp);
            if (m is not (' ' or '-' or '.'))
            {
                cleaned.Add(m);
            }
        }

        // strip()
        int a = 0, b = cleaned.Count;
        while (a < b && IsSpace(cleaned[a]))
        {
            a++;
        }

        while (b > a && IsSpace(cleaned[b - 1]))
        {
            b--;
        }

        // upper()
        var result = new List<int>(b - a);
        for (int i = a; i < b; i++)
        {
            int cp = cleaned[i];
            result.AddRange(CodePoints(UpperCodePoint(cp)));
        }

        return Render(result);
    }

    /// <summary>stdnum <c>iban.is_valid(value)</c> (with the default <c>check_country=True</c>).</summary>
    public static bool IsValid(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        string number = Upper(Strip(Clean(Fold(value), " -.")));

        if (!Mod97IsValid(Sl(number, 4) + Sl(number, 0, 4)))
        {
            return false;
        }

        if (number.Length < 2 || !Registry.TryGetValue(number[..2], out var structure))
        {
            return false;
        }

        if (!MatchesStructure(Sl(number, 4), structure))
        {
            return false;
        }

        return number[..2] switch
        {
            "BE" => ValidateBelgium(number),
            "ES" => ValidateSpain(Sl(number, 4)),
            "ME" => ValidateMontenegro(number),
            "NO" => ValidateNorway(Sl(number, 4)),
            _ => true,
        };
    }

    // re.match('^' + converted structure + '$', bban); '$' also matches before a final '\n'.
    private static bool MatchesStructure(string bban, (char Kind, int Count)[] structure)
    {
        int pos = 0;
        foreach ((char kind, int count) in structure)
        {
            if (pos + count > bban.Length)
            {
                return false;
            }

            for (int i = 0; i < count; i++)
            {
                char c = bban[pos + i];
                bool ok = kind switch
                {
                    'n' => c is >= '0' and <= '9',
                    'a' => c is >= 'A' and <= 'Z',
                    _ => char.IsAsciiLetterOrDigit(c),
                };
                if (!ok)
                {
                    return false;
                }
            }

            pos += count;
        }

        return pos == bban.Length || (pos == bban.Length - 1 && bban[pos] == '\n');
    }

    // stdnum.be.iban
    private static bool ValidateBelgium(string number)
    {
        if (!TryInt(Sl(number, 4, -2), out var body))
        {
            return false;
        }

        int check = Mod(body, 97);
        if (Sl(number, -2) != Pad2(check == 0 ? 97 : check))
        {
            return false;
        }

        // numdb be/banks info(number[4:7]) must have properties
        string code = Sl(number, 4, 7);
        return code.Length == 3 && IsDigits(code) && code[2] != '\n'
            && StdnumTables.BelgianBankCodes[int.Parse(code, System.Globalization.CultureInfo.InvariantCulture)] == '1';
    }

    // stdnum.me.iban
    private static bool ValidateMontenegro(string number) =>
        TryInt(Sl(number, 4), out var v) && Mod(v, 97) == 1;

    // stdnum.es.ccc.validate
    private static bool ValidateSpain(string ccc)
    {
        string number = Upper(Strip(Clean(ccc, " -")));
        if (number.Length != 20 || !IsDigits(number))
        {
            return false;
        }

        return TryCccCheck("00" + Sl(number, 0, 8), out string c1)
            && TryCccCheck(Sl(number, 10), out string c2)
            && Sl(number, 8, 10) == c1 + c2;
    }

    private static bool TryCccCheck(string number, out string check)
    {
        check = string.Empty;
        long sum = 0;
        for (int i = 0; i < number.Length; i++)
        {
            if (!TryDigit(number[i], out int d))
            {
                return false;
            }

            sum = (sum + (d * (1L << i))) % 11;
        }

        check = Str(sum < 2 ? (int)sum : 11 - (int)sum);
        return true;
    }

    // stdnum.no.kontonr.validate
    private static bool ValidateNorway(string kontonr)
    {
        string number = Strip(Clean(kontonr, " .-"));
        if (number.StartsWith("0000", StringComparison.Ordinal))
        {
            number = number[4..];
        }

        if (!IsDigits(number))
        {
            return false;
        }

        if (number.Length == 7)
        {
            return Luhn.Validate(number);
        }

        if (number.Length == 11)
        {
            return TryWeightedSum([6, 7, 8, 9, 4, 5, 6, 7, 8, 9], number, out int sum)
                && Str(sum % 11) == Sl(number, -1);
        }

        return false;
    }
}
