using System.Globalization;
using System.Text;

namespace PseudoMaker.Core.Text;

/// <summary>
/// Python <c>str</c> semantics the detection rules rely on (isupper, split, strip …),
/// so the port behaves exactly like the Python reference.
/// </summary>
public static class Py
{
    static bool IsCasedUpper(char c) => char.IsUpper(c);
    static bool IsCasedLower(char c) =>
        char.IsLower(c) || CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.TitlecaseLetter;

    /// <summary>str.isupper(): at least one cased character and no lowercase ones.</summary>
    public static bool IsUpper(string s)
    {
        var cased = false;
        foreach (var c in s)
        {
            if (IsCasedLower(c)) return false;
            if (IsCasedUpper(c)) cased = true;
        }
        return cased;
    }

    /// <summary>str.islower(): at least one cased character and no uppercase ones.</summary>
    public static bool IsLower(string s)
    {
        var cased = false;
        foreach (var c in s)
        {
            if (IsCasedUpper(c) || CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.TitlecaseLetter) return false;
            if (char.IsLower(c)) cased = true;
        }
        return cased;
    }

    public static bool IsUpper(char c) => char.IsUpper(c);
    public static bool IsLower(char c) => char.IsLower(c);
    public static bool IsAlpha(char c) => char.IsLetter(c);
    public static bool IsDigit(char c) => char.IsDigit(c);
    public static bool IsAlnum(char c) => char.IsLetter(c) || char.IsNumber(c);
    public static bool IsSpace(char c) => char.IsWhiteSpace(c) || c is >= '\x1c' and <= '\x1f';

    public static bool IsAlpha(string s) => s.Length > 0 && s.All(char.IsLetter);
    public static bool IsDigit(string s) => s.Length > 0 && s.All(char.IsDigit);

    /// <summary>int(s) for a string of (possibly non-ASCII) decimal digits.</summary>
    public static int Int(string s)
    {
        var n = 0;
        foreach (var c in s) n = checked(n * 10 + (int)char.GetNumericValue(c));
        return n;
    }

    public static int Int(char c) => (int)char.GetNumericValue(c);

    public static string Lower(string s) => s.ToLowerInvariant();
    public static string Upper(string s) => s.ToUpperInvariant();

    /// <summary>str.split() with no arguments: split on whitespace runs, no empty parts.</summary>
    public static string[] Split(string s)
    {
        var parts = new List<string>();
        var start = -1;
        for (var i = 0; i < s.Length; i++)
        {
            if (IsSpace(s[i]))
            {
                if (start >= 0) { parts.Add(s[start..i]); start = -1; }
            }
            else if (start < 0) start = i;
        }
        if (start >= 0) parts.Add(s[start..]);
        return [.. parts];
    }

    /// <summary>str.strip() with no arguments.</summary>
    public static string Strip(string s)
    {
        int a = 0, b = s.Length;
        while (a < b && IsSpace(s[a])) a++;
        while (b > a && IsSpace(s[b - 1])) b--;
        return s[a..b];
    }

    public static string LStrip(string s)
    {
        var a = 0;
        while (a < s.Length && IsSpace(s[a])) a++;
        return s[a..];
    }

    public static string Strip(string s, string chars) => s.Trim(chars.ToCharArray());
    public static string RStrip(string s, string chars) => s.TrimEnd(chars.ToCharArray());

    /// <summary>str.capitalize(): first character upper, the rest lower.</summary>
    public static string Capitalize(string s) =>
        s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..].ToLowerInvariant();

    public static bool Contains(string chars, char c) => chars.IndexOf(c) >= 0;

    /// <summary>Python round(x, n) for display values (half-to-even, like Python).</summary>
    public static double Round(double x, int digits) => Math.Round(x, digits, MidpointRounding.ToEven);

    public static string Repeat(string s, int n)
    {
        var sb = new StringBuilder(s.Length * n);
        for (var i = 0; i < n; i++) sb.Append(s);
        return sb.ToString();
    }
}
