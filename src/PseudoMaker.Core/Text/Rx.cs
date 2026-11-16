using System.Text;
using System.Text.RegularExpressions;

namespace PseudoMaker.Core.Text;

/// <summary>
/// Regexes written in Python syntax, translated to .NET with Python's meaning.
/// </summary>
/// <remarks>
/// Python's <c>\w</c> is "alphanumeric or underscore" (letters and all numbers, no
/// combining marks); .NET's also matches combining marks and connector punctuation
/// and misses some number categories. <c>\b</c> follows <c>\w</c>. Both are rewritten
/// to explicit classes. <c>(?P&lt;name&gt;</c> and <c>\Z</c> are rewritten too.
/// Every regex gets a match timeout so a pathological input can't hang the service.
/// </remarks>
public static class Rx
{
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(2);

    const string Word = @"\p{L}\p{N}_";
    const string WordClass = "[" + Word + "]";
    const string NonWordClass = "[^" + Word + "]";
    const string Boundary = "(?:(?<=" + WordClass + ")(?!" + WordClass + ")|(?<!" + WordClass + ")(?=" + WordClass + "))";
    const string NonBoundary = "(?:(?<=" + WordClass + ")(?=" + WordClass + ")|(?<!" + WordClass + ")(?!" + WordClass + "))";

    /// <summary>Compile a Python-syntax pattern.</summary>
    public static Regex Py(string pattern, RegexOptions options = RegexOptions.None) =>
        new(Translate(pattern), options | RegexOptions.CultureInvariant, Timeout);

    /// <summary>Python re.match: the pattern must match at the start position.</summary>
    public static Regex PyAnchored(string pattern, RegexOptions options = RegexOptions.None) =>
        new(@"\G(?:" + Translate(pattern) + ")", options | RegexOptions.CultureInvariant, Timeout);

    /// <summary>Python re.fullmatch.</summary>
    public static Regex PyFull(string pattern, RegexOptions options = RegexOptions.None) =>
        new(@"\A(?:" + Translate(pattern) + @")\z", options | RegexOptions.CultureInvariant, Timeout);

    public static string Translate(string p)
    {
        var sb = new StringBuilder(p.Length + 32);
        var inClass = false;
        for (var i = 0; i < p.Length; i++)
        {
            var c = p[i];
            if (c == '\\' && i + 1 < p.Length)
            {
                var n = p[i + 1];
                i++;
                switch (n)
                {
                    case 'w': sb.Append(inClass ? Word : WordClass); break;
                    case 'W':
                        if (inClass) throw new NotSupportedException(@"\W inside a character class: " + p);
                        sb.Append(NonWordClass);
                        break;
                    case 'b' when !inClass: sb.Append(Boundary); break;
                    case 'B' when !inClass: sb.Append(NonBoundary); break;
                    case 'Z' when !inClass: sb.Append(@"\z"); break;
                    default: sb.Append('\\').Append(n); break;
                }
                continue;
            }
            if (inClass)
            {
                if (c == ']') inClass = false;
                sb.Append(c);
                continue;
            }
            if (c == '[')
            {
                inClass = true;
                sb.Append(c);
                // A ']' or '^]' right after '[' is a literal.
                if (i + 1 < p.Length && p[i + 1] == '^') { sb.Append('^'); i++; }
                if (i + 1 < p.Length && p[i + 1] == ']') { sb.Append(@"\]"); i++; }
                continue;
            }
            if (c == '(' && i + 2 < p.Length && p[i + 1] == '?' && p[i + 2] == 'P' && i + 3 < p.Length && p[i + 3] == '<')
            {
                sb.Append("(?<");
                i += 3;
                continue;
            }
            sb.Append(c);
        }
        return sb.ToString();
    }

    /// <summary>re.escape for building alternations.</summary>
    public static string Escape(string s) => Regex.Escape(s);
}
