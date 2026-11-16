namespace PseudoMaker.Docx;

/// <summary>Replace <c>[Start, End)</c> of a text (UTF-16 offsets) with <see cref="Text"/>.
/// <c>Start == End</c> is an insertion.</summary>
public readonly record struct TextReplacement(int Start, int End, string Text);
