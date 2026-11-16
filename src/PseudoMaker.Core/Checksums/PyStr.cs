using System.Numerics;
using System.Text;

namespace PseudoMaker.Core.Checksums;

/// <summary>
/// Emulation of the Python string primitives python-stdnum relies on, so the
/// ports in this folder give exactly the same verdicts as stdnum.
/// </summary>
/// <remarks>
/// <para>Python strings are sequences of code points, .NET strings of UTF-16 code
/// units. Entry points first <see cref="Fold"/> the input into a "Python string":
/// one <c>char</c> per code point. Supplementary-plane code points are replaced by
/// a BMP stand-in with the same behaviour under every operation stdnum applies
/// (clean's character map, upper, strip, int(), [0-9] regexes, ordinal comparison
/// with ASCII): mapped ASCII for stdnum's character map, an Arabic-Indic digit with
/// the same value for decimal digits, otherwise U+FFFF. Lone surrogates stay as
/// single code points, as in Python.</para>
/// <para>Unicode data (case mapping, whitespace, decimal digits) is a snapshot of
/// Python's, generated into <see cref="StdnumTables"/>; .NET's own Unicode tables
/// are never consulted.</para>
/// </remarks>
internal static class PyStr
{
    private const char Other = '￿';

    private static readonly Dictionary<int, string> UpperMap = BuildUpper();
    private static readonly Dictionary<int, char> CharMap = BuildCharMap();
    private static readonly HashSet<int> Space = [.. StdnumTables.Whitespace];

    private static Dictionary<int, string> BuildUpper()
    {
        var map = new Dictionary<int, string>(StdnumTables.UpperKeys.Length);
        for (int i = 0; i < StdnumTables.UpperKeys.Length; i++)
        {
            map[StdnumTables.UpperKeys[i]] = StdnumTables.UpperValues[i];
        }

        return map;
    }

    private static Dictionary<int, char> BuildCharMap()
    {
        var map = new Dictionary<int, char>(StdnumTables.CharMapKeys.Length);
        for (int i = 0; i < StdnumTables.CharMapKeys.Length; i++)
        {
            map[StdnumTables.CharMapKeys[i]] = StdnumTables.CharMapValues[i];
        }

        return map;
    }

    /// <summary>Code points of a .NET string; unpaired surrogates are their own code point.</summary>
    public static List<int> CodePoints(string s)
    {
        var cps = new List<int>(s.Length);
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (char.IsHighSurrogate(c) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]))
            {
                cps.Add(char.ConvertToUtf32(c, s[i + 1]));
                i++;
            }
            else
            {
                cps.Add(c);
            }
        }

        return cps;
    }

    /// <summary>Renders code points back to UTF-16.</summary>
    public static string Render(List<int> cps)
    {
        var sb = new StringBuilder(cps.Count);
        foreach (int cp in cps)
        {
            if (cp > 0xFFFF)
            {
                sb.Append(char.ConvertFromUtf32(cp));
            }
            else
            {
                sb.Append((char)cp);
            }
        }

        return sb.ToString();
    }

    /// <summary>Converts a .NET string to a one-char-per-code-point string (see remarks on the class).</summary>
    public static string Fold(string s)
    {
        bool simple = true;
        foreach (char c in s)
        {
            if (char.IsSurrogate(c))
            {
                simple = false;
                break;
            }
        }

        if (simple)
        {
            return s;
        }

        var sb = new StringBuilder(s.Length);
        foreach (int cp in CodePoints(s))
        {
            if (cp <= 0xFFFF)
            {
                sb.Append((char)cp);
            }
            else if (CharMap.TryGetValue(cp, out char mapped))
            {
                sb.Append(mapped);
            }
            else if (DecimalValue(cp) is int d and >= 0)
            {
                sb.Append((char)('٠' + d));
            }
            else
            {
                sb.Append(Other);
            }
        }

        return sb.ToString();
    }

    /// <summary>Unicode decimal digit value (Python's int() digit acceptance), or -1.</summary>
    public static int DecimalValue(int cp)
    {
        if (cp is >= '0' and <= '9')
        {
            return cp - '0';
        }

        if (cp < 128)
        {
            return -1;
        }

        int[] r = StdnumTables.DecimalRanges;
        int lo = 0, hi = (r.Length / 3) - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) / 2;
            if (cp < r[mid * 3])
            {
                hi = mid - 1;
            }
            else if (cp > r[(mid * 3) + 1])
            {
                lo = mid + 1;
            }
            else
            {
                return r[(mid * 3) + 2] + (cp - r[mid * 3]);
            }
        }

        return -1;
    }

    public static bool IsSpace(int cp) => Space.Contains(cp);

    /// <summary>stdnum.util's character map for one code point (identity when unmapped).</summary>
    public static int MapChar(int cp) => CharMap.TryGetValue(cp, out char mapped) ? mapped : cp;

    /// <summary>Python str.upper() of a single code point, as UTF-16.</summary>
    public static string UpperCodePoint(int cp) =>
        UpperMap.TryGetValue(cp, out string? up) ? up : cp <= 0xFFFF ? ((char)cp).ToString() : char.ConvertFromUtf32(cp);

    // ---- operations on folded strings (one char = one code point) ----

    /// <summary>stdnum.util.clean: map Unicode look-alikes to ASCII, then drop <paramref name="deleteChars"/>.</summary>
    public static string Clean(string s, string deleteChars)
    {
        var sb = new StringBuilder(s.Length);
        foreach (char c in s)
        {
            char m = CharMap.TryGetValue(c, out char mapped) ? mapped : c;
            if (deleteChars.Contains(m, StringComparison.Ordinal))
            {
                continue;
            }

            sb.Append(m);
        }

        return sb.ToString();
    }

    /// <summary>Python str.upper() (full case mapping).</summary>
    public static string Upper(string s)
    {
        StringBuilder? sb = null;
        for (int i = 0; i < s.Length; i++)
        {
            if (UpperMap.TryGetValue(s[i], out string? up))
            {
                sb ??= new StringBuilder(s.Length).Append(s, 0, i);
                sb.Append(up);
            }
            else
            {
                sb?.Append(s[i]);
            }
        }

        return sb?.ToString() ?? s;
    }

    /// <summary>Python str.strip() with no arguments.</summary>
    public static string Strip(string s)
    {
        int a = 0, b = s.Length;
        while (a < b && IsSpace(s[a]))
        {
            a++;
        }

        while (b > a && IsSpace(s[b - 1]))
        {
            b--;
        }

        return s[a..b];
    }

    /// <summary>clean(s, del).upper().strip(), the most common stdnum compact().</summary>
    public static string CleanUpperStrip(string s, string deleteChars) => Strip(Upper(Clean(s, deleteChars)));

    /// <summary>Removes a two-letter prefix when present (stdnum's "if number.startswith(cc)").</summary>
    public static string DropPrefix(string s, string prefix) =>
        s.StartsWith(prefix, StringComparison.Ordinal) ? s[prefix.Length..] : s;

    /// <summary>Python slice s[start:stop].</summary>
    public static string Sl(string s, int? start, int? stop = null)
    {
        int n = s.Length;
        int a = start ?? 0;
        a = a < 0 ? Math.Max(0, n + a) : Math.Min(a, n);
        int b = stop ?? n;
        b = b < 0 ? Math.Max(0, n + b) : Math.Min(b, n);
        return b > a ? s[a..b] : string.Empty;
    }

    /// <summary>Python s[i] (negative indexes count from the end). Callers guarantee range.</summary>
    public static char At(string s, int i) => i < 0 ? s[s.Length + i] : s[i];

    /// <summary>Python "x in s" for a one-char string x.</summary>
    public static bool In(char c, string s) => s.Contains(c, StringComparison.Ordinal);

    /// <summary>
    /// stdnum.util.isdigits: <c>re.match(r'^[0-9]+$', s)</c>. Note that Python's
    /// <c>$</c> also matches just before a single trailing newline.
    /// </summary>
    public static bool IsDigits(string s)
    {
        int n = s.Length;
        if (n > 0 && s[n - 1] == '\n')
        {
            n--;
        }

        if (n == 0)
        {
            return false;
        }

        for (int i = 0; i < n; i++)
        {
            if (s[i] is < '0' or > '9')
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Python int(s) (base 10). False where Python raises ValueError.</summary>
    public static bool TryInt(string s, out BigInteger value)
    {
        value = BigInteger.Zero;
        int a = 0, b = s.Length;
        while (a < b && IsSpace(s[a]))
        {
            a++;
        }

        while (b > a && IsSpace(s[b - 1]))
        {
            b--;
        }

        bool negative = false;
        if (a < b && (s[a] == '+' || s[a] == '-'))
        {
            negative = s[a] == '-';
            a++;
        }

        if (a >= b)
        {
            return false;
        }

        long acc = 0;
        int accDigits = 0;
        int digits = 0;
        bool lastUnderscore = true; // forbids a leading underscore
        BigInteger big = BigInteger.Zero;
        for (int i = a; i < b; i++)
        {
            char c = s[i];
            if (c == '_')
            {
                if (lastUnderscore)
                {
                    return false;
                }

                lastUnderscore = true;
                continue;
            }

            int d = DecimalValue(c);
            if (d < 0)
            {
                return false;
            }

            lastUnderscore = false;
            digits++;
            acc = (acc * 10) + d;
            accDigits++;
            if (accDigits == 18)
            {
                big = (big * BigInteger.Pow(10, 18)) + acc;
                acc = 0;
                accDigits = 0;
            }
        }

        // trailing underscore, or Python's int max str digits limit (4300)
        if (lastUnderscore || digits > 4300)
        {
            return false;
        }

        big = (big * BigInteger.Pow(10, accDigits)) + acc;
        value = negative ? -big : big;
        return true;
    }

    /// <summary>Python int(c) for a single character.</summary>
    public static bool TryDigit(char c, out int d)
    {
        d = DecimalValue(c);
        return d >= 0;
    }

    /// <summary>Python int(c, 36) for a single character.</summary>
    public static int Base36(char c)
    {
        if (c is >= 'a' and <= 'z')
        {
            return c - 'a' + 10;
        }

        if (c is >= 'A' and <= 'Z')
        {
            return c - 'A' + 10;
        }

        return DecimalValue(c);
    }

    /// <summary>Python's sign-of-divisor modulo.</summary>
    public static int Mod(int a, int m)
    {
        int r = a % m;
        return r < 0 ? r + m : r;
    }

    /// <summary>Python's sign-of-divisor modulo.</summary>
    public static int Mod(BigInteger a, int m)
    {
        int r = (int)(a % m);
        return r < 0 ? r + m : r;
    }

    /// <summary>Python floor division.</summary>
    public static int FloorDiv(int a, int b) => (int)Math.Floor((double)a / b);

    /// <summary>Python sum(w * int(n) for w, n in zip(weights, number)); false where int() raises.</summary>
    public static bool TryWeightedSum(ReadOnlySpan<int> weights, string number, out int sum)
    {
        sum = 0;
        int n = Math.Min(weights.Length, number.Length);
        for (int i = 0; i < n; i++)
        {
            if (!TryDigit(number[i], out int d))
            {
                return false;
            }

            sum += weights[i] * d;
        }

        return true;
    }

    /// <summary>Python str.zfill(width).</summary>
    public static string Zfill(string s, int width)
    {
        if (s.Length >= width)
        {
            return s;
        }

        string pad = new('0', width - s.Length);
        if (s.Length > 0 && (s[0] == '+' || s[0] == '-'))
        {
            return s[0] + pad + s[1..];
        }

        return pad + s;
    }

    /// <summary>Python's '%02d' % value for non-negative values.</summary>
    public static string Pad2(int value) => value.ToString("00", System.Globalization.CultureInfo.InvariantCulture);

    public static string Str(int value) => value.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Python datetime.date(year, month, day) succeeds.</summary>
    public static bool IsDate(int year, int month, int day) =>
        year is >= 1 and <= 9999 && month is >= 1 and <= 12 && day >= 1 && day <= DateTime.DaysInMonth(year, month);

    /// <summary>Python str.lower() restricted to what can map onto an ASCII country code.</summary>
    public static string LowerCountry(string cc)
    {
        var sb = new StringBuilder(cc.Length);
        foreach (char c in cc)
        {
            sb.Append(c switch
            {
                >= 'A' and <= 'Z' => (char)(c + 32),
                'K' => 'k', // KELVIN SIGN lowercases to ASCII k
                _ => c,
            });
        }

        return sb.ToString();
    }

    /// <summary>stdnum.iso7064.mod_97_10.is_valid.</summary>
    public static bool Mod97IsValid(string number)
    {
        if (number.Length == 0)
        {
            return false;
        }

        int r = 0;
        foreach (char c in number)
        {
            int v = Base36(c);
            if (v < 0)
            {
                return false;
            }

            r = v >= 10 ? ((r * 100) + v) % 97 : ((r * 10) + v) % 97;
        }

        return r == 1;
    }

    /// <summary>stdnum.iso7064.mod_11_10.validate (checksum == 1); false on bad characters.</summary>
    public static bool Mod11_10IsValid(string number)
    {
        int check = 5;
        foreach (char c in number)
        {
            if (!TryDigit(c, out int d))
            {
                return false;
            }

            check = (((check == 0 ? 10 : check) * 2 % 11) + d) % 10;
        }

        return check == 1;
    }
}
