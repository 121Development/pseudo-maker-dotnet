namespace PseudoMaker.Models;

/// <summary>
/// Per-code-point behaviour of HF's BertNormalizer and BertPreTokenizer.
/// </summary>
/// <remarks>
/// Backed by <see cref="UnicodeTables"/>, which is probed from HF tokenizers rather than taken
/// from .NET: HF's Rust crates pin older Unicode versions, and .NET cannot normalize (NFD) at
/// all under InvariantGlobalization.
/// </remarks>
internal static class BertUnicode
{
    private static readonly Dictionary<int, string> NfdMap = Zip(UnicodeTables.NfdKeys, UnicodeTables.NfdValues);
    private static readonly Dictionary<int, string> LowerMap = Zip(UnicodeTables.LowerKeys, UnicodeTables.LowerValues);
    private static readonly Dictionary<int, int> CombiningClasses = Pairs(UnicodeTables.CombiningClass);

    /// <summary>clean_text deletes it (NUL, U+FFFD, Cc/Cf/Co except \t \n \r — so \v, \f, U+0085, ZWJ, soft hyphen go).</summary>
    public static bool IsCleanRemoved(int cp) => InRanges(UnicodeTables.CleanRemoved, cp);

    /// <summary>clean_text turns it into ' ' (tab, LF, CR, NBSP and the other Unicode spaces).</summary>
    public static bool IsCleanToSpace(int cp) => cp < 0x80 ? cp is '\t' or '\n' or '\r' : InRanges(UnicodeTables.CleanToSpace, cp);

    public static bool IsChinese(int cp) => cp >= 0x3400 && InRanges(UnicodeTables.Chinese, cp);

    public static bool IsPunctuation(int cp) => InRanges(UnicodeTables.Punctuation, cp);

    public static bool IsWhitespace(int cp) => cp == ' ' || InRanges(UnicodeTables.Whitespace, cp);

    /// <summary>Full canonical decomposition (NFD, before reordering); null if the code point doesn't decompose.</summary>
    public static string? Decompose(int cp)
    {
        if (cp < 0xC0) return null;
        if (cp is >= 0xAC00 and <= 0xD7A3) return HangulNfd(cp);
        return NfdMap.GetValueOrDefault(cp);
    }

    /// <summary>Canonical combining class (0 for starters).</summary>
    public static int CombiningClass(int cp) => cp < 0x300 ? 0 : CombiningClasses.GetValueOrDefault(cp);

    /// <summary>Non-spacing mark (Mn): dropped by strip_accents after NFD.</summary>
    public static bool IsNonSpacingMark(int cp) => cp >= 0x300 && InRanges(UnicodeTables.NonSpacingMarks, cp);

    /// <summary>Full lowercase mapping (Rust char::to_lowercase, e.g. İ → i + U+0307); null if unchanged.</summary>
    public static string? Lower(int cp) => LowerMap.GetValueOrDefault(cp);

    private static string HangulNfd(int cp)
    {
        int s = cp - 0xAC00;
        char lead = (char)(0x1100 + s / 588), vowel = (char)(0x1161 + s % 588 / 28);
        int trail = 0x11A7 + s % 28;
        return trail == 0x11A7 ? string.Concat(lead, vowel) : string.Concat(lead, vowel, (char)trail);
    }

    /// <summary>Binary search in sorted inclusive (first, last) pairs.</summary>
    private static bool InRanges(int[] ranges, int cp)
    {
        int lo = 0, hi = ranges.Length / 2 - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >>> 1;
            if (cp < ranges[2 * mid]) hi = mid - 1;
            else if (cp > ranges[2 * mid + 1]) lo = mid + 1;
            else return true;
        }
        return false;
    }

    private static Dictionary<int, int> Pairs(int[] flat)
    {
        var d = new Dictionary<int, int>(flat.Length / 2);
        for (int i = 0; i < flat.Length; i += 2) d[flat[i]] = flat[i + 1];
        return d;
    }

    private static Dictionary<int, string> Zip(int[] keys, string[] values)
    {
        var d = new Dictionary<int, string>(keys.Length);
        for (int i = 0; i < keys.Length; i++) d[keys[i]] = values[i];
        return d;
    }
}
