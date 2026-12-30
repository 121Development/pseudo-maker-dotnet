namespace PseudoMaker.Core.Text;

/// <summary>Plain whole-word search: the same matches as <c>(?&lt;!\w)needle(?!\w)</c>, without building a regex per needle.</summary>
public static class Words
{
    /// <summary>Python's <c>\w</c>, as in <see cref="Rx"/>.</summary>
    public static bool IsWordChar(char c) => char.IsLetter(c) || char.IsNumber(c) || c == '_';

    /// <summary>Start offsets of every non-overlapping whole-word occurrence of <paramref name="needle"/>.</summary>
    public static IEnumerable<int> Find(string text, string needle)
    {
        if (needle.Length == 0) yield break;
        for (var i = text.IndexOf(needle, StringComparison.Ordinal); i >= 0;)
        {
            var end = i + needle.Length;
            var whole = (i == 0 || !IsWordChar(text[i - 1])) && (end == text.Length || !IsWordChar(text[end]));
            if (whole) yield return i;
            var next = whole ? end : i + 1;
            i = next >= text.Length ? -1 : text.IndexOf(needle, next, StringComparison.Ordinal);
        }
    }
}
