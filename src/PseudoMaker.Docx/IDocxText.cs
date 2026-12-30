namespace PseudoMaker.Docx;

/// <summary>A piece of user text in a Word file that can be read and rewritten.</summary>
public interface IDocxText
{
    string Text { get; }

    /// <summary>
    /// True for text the reader does not see on the page (a link target, alt text, embedded
    /// data). The preview shows such text only when something in it was found.
    /// </summary>
    bool Hidden { get; }

    /// <summary>In a table: what the row or column says this cell is ("Employee number"). Null elsewhere.</summary>
    string? Label => null;

    /// <summary>Apply replacements given as offsets into <see cref="Text"/>.</summary>
    void ApplyReplacements(IEnumerable<TextReplacement> replacements);
}

/// <summary>Hidden text behind a getter and a setter: an attribute, a link target, an XML value.</summary>
internal sealed class DocxHiddenText(Func<string> get, Action<string> set) : IDocxText
{
    public string Text => get();

    public bool Hidden => true;

    public void ApplyReplacements(IEnumerable<TextReplacement> replacements)
    {
        ArgumentNullException.ThrowIfNull(replacements);
        string text = get();
        string updated = text;
        int limit = text.Length;
        foreach (var r in replacements.OrderByDescending(r => r.Start))
        {
            if (r.Start < 0 || r.End < r.Start || r.End > text.Length)
            {
                throw new ArgumentOutOfRangeException(nameof(replacements), $"Replacement [{r.Start}, {r.End}) is outside the text (length {text.Length}).");
            }
            if (r.End > limit)
            {
                throw new ArgumentException("Two replacements overlap.", nameof(replacements));
            }
            updated = string.Concat(updated.AsSpan(0, r.Start), r.Text, updated.AsSpan(r.End));
            limit = r.Start;
        }
        if (updated != text)
        {
            set(updated);
        }
    }
}
