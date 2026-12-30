using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Wordprocessing;

namespace PseudoMaker.Docx;

/// <summary>
/// One <c>w:p</c> with its visible text, editable while keeping run formatting.
/// </summary>
/// <remarks>
/// The paragraph's runs are all <c>w:r</c> elements reached from the paragraph without crossing
/// a nested paragraph or table (text boxes), deleted content (<c>w:del</c>, <c>w:moveFrom</c>) or a
/// run. So runs inside <c>w:hyperlink</c>, <c>w:ins</c>, <c>w:moveTo</c>, <c>w:smartTag</c>,
/// <c>w:customXml</c>, <c>w:fldSimple</c>, <c>w:sdt</c> and similar containers count, in document order.
/// A run's text follows python-docx: <c>w:t</c>, <c>w:tab</c>/<c>w:ptab</c> → "\t",
/// <c>w:br</c> (text wrapping only) / <c>w:cr</c> → "\n", <c>w:noBreakHyphen</c> → "-".
/// </remarks>
public sealed class DocxParagraph : IDocxText
{
    internal const string W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    private readonly OpenXmlElement _p;

    // Shared by the paragraphs of one document: the label of every cell by row, and by header row per table.
    private readonly Dictionary<OpenXmlElement, string?[]> _labels;

    internal DocxParagraph(OpenXmlElement p, Dictionary<OpenXmlElement, string?[]>? labels = null) => (_p, _labels) = (p, labels ?? []);

    /// <summary>The current full text of the paragraph.</summary>
    public string Text => string.Concat(CollectRuns(_p).Select(RunText));

    public bool Hidden => false;

    /// <summary>
    /// The first cell of a two-column row, or the cell in the table's first row for a wider table.
    /// Null for the label cells themselves.
    /// </summary>
    public string? Label
    {
        get
        {
            var cell = Parent(_p, "tc");
            var row = cell is null ? null : Parent(cell, "tr");
            var table = row is null ? null : Parent(row, "tbl");
            if (table is null) return null;
            var cells = Children(row!, "tc", "tbl");
            var at = cells.IndexOf(cell!);
            if (cells.Count == 2)
            {
                if (at != 1) return null;
                if (!_labels.TryGetValue(row!, out var own)) _labels[row!] = own = [CellText(cells[0])];
                return own[0];
            }
            if (cells.Count < 2) return null;
            if (!_labels.TryGetValue(table, out var header))
            {
                var first = Children(table, "tr", "tbl")[0];
                _labels[table] = header = [.. Children(first, "tc", "tbl").Select(CellText)];
                _labels[first] = [];
            }
            return header.Length == cells.Count && !_labels.ContainsKey(row!) ? header[at] : null;
        }
    }

    private static string? CellText(OpenXmlElement cell)
    {
        var text = string.Join(" ", Children(cell, "p", "tbl").Select(p => string.Concat(CollectRuns(p).Select(RunText)))).Trim();
        return text.Length is > 0 and <= 60 ? text : null;
    }

    private static bool Is(OpenXmlElement e, string name) => e.LocalName == name && e.NamespaceUri == W;

    private static OpenXmlElement? Parent(OpenXmlElement e, string name) => e.Ancestors().FirstOrDefault(a => Is(a, name));

    /// <summary>Descendants with this name, also inside content controls, but not those of a nested table.</summary>
    private static List<OpenXmlElement> Children(OpenXmlElement e, string name, string stop)
    {
        var found = new List<OpenXmlElement>();
        void Walk(OpenXmlElement x)
        {
            foreach (var c in x.ChildElements)
                if (Is(c, name)) found.Add(c);
                else if (!Is(c, stop)) Walk(c);
        }
        Walk(e);
        return found;
    }

    /// <summary>
    /// Apply replacements given as offsets into <see cref="Text"/> (as it is before the call).
    /// </summary>
    /// <remarks>
    /// Applied right to left. A replacement inside one run is spliced in place, so the run keeps
    /// its formatting and its other content. A replacement spanning runs goes into the first
    /// affected run; middle runs lose their text; the last run keeps its tail (with its own
    /// formatting). An insertion at the very end goes to the last run that has text.
    /// Non-text run content (drawings, fields, footnote references, ...) is never removed.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">A range is outside the text.</exception>
    /// <exception cref="ArgumentException">Two replacements overlap.</exception>
    public void ApplyReplacements(IEnumerable<TextReplacement> replacements)
    {
        ArgumentNullException.ThrowIfNull(replacements);
        var list = replacements.ToList();
        if (list.Count == 0)
        {
            return;
        }
        int length = Text.Length;
        foreach (var r in list)
        {
            if (r.Start < 0 || r.End < r.Start || r.End > length)
            {
                throw new ArgumentOutOfRangeException(nameof(replacements), $"Replacement [{r.Start}, {r.End}) is outside the paragraph text (length {length}).");
            }
            ArgumentNullException.ThrowIfNull(r.Text, nameof(replacements));
        }
        // Right to left; for equal starts the wider one first, so an insertion at x lands before
        // the text replacing [x, y).
        var sorted = list.OrderByDescending(r => r.Start).ThenByDescending(r => r.End).ToList();
        for (int n = 1; n < sorted.Count; n++)
        {
            var right = sorted[n - 1];
            var left = sorted[n];
            bool sameInsertionPoint = left.Start == left.End && right.Start == right.End && left.Start == right.Start;
            if (left.End > right.Start || sameInsertionPoint)
            {
                throw new ArgumentException($"Replacements [{left.Start}, {left.End}) and [{right.Start}, {right.End}) overlap.", nameof(replacements));
            }
        }
        foreach (var r in sorted)
        {
            ApplyOne(r.Start, r.End, r.Text);
        }
    }

    private void ApplyOne(int start, int end, string text)
    {
        var runs = CollectRuns(_p);
        if (runs.Count == 0)
        {
            if (text.Length == 0)
            {
                return;
            }
            var run = new Run();
            _p.AppendChild(run);
            runs.Add(run);
        }

        var offsets = new int[runs.Count + 1];
        for (int i = 0; i < runs.Count; i++)
        {
            offsets[i + 1] = offsets[i] + RunText(runs[i]).Length;
        }

        int first = -1;
        for (int i = 0; i < runs.Count; i++)
        {
            if (offsets[i + 1] > start)
            {
                first = i;
                break;
            }
        }
        if (first < 0)
        {
            // start == total length: append to the last run that has text (python-docx: last run).
            if (text.Length == 0)
            {
                return;
            }
            int target = runs.Count - 1;
            for (int i = runs.Count - 1; i >= 0; i--)
            {
                if (offsets[i + 1] > offsets[i])
                {
                    target = i;
                    break;
                }
            }
            int len = offsets[target + 1] - offsets[target];
            Splice(runs[target], len, len, text);
            return;
        }

        int last = first;
        for (int i = first; i < runs.Count; i++)
        {
            if (offsets[i] < end)
            {
                last = i;
            }
            else
            {
                break;
            }
        }

        if (first == last)
        {
            Splice(runs[first], start - offsets[first], end - offsets[first], text);
            return;
        }
        Splice(runs[last], 0, end - offsets[last], "");
        for (int i = first + 1; i < last; i++)
        {
            foreach (var atom in Atoms(runs[i]))
            {
                atom.Element.Remove();
            }
        }
        Splice(runs[first], start - offsets[first], offsets[first + 1] - offsets[first], text);
    }

    /// <summary>Replace [a, b) of one run's text, touching only the text elements involved.</summary>
    private static void Splice(OpenXmlElement run, int a, int b, string text)
    {
        var atoms = Atoms(run);
        var starts = new int[atoms.Count];
        for (int i = 1; i < atoms.Count; i++)
        {
            starts[i] = starts[i - 1] + atoms[i - 1].Text.Length;
        }

        int f = -1, l = -1;
        for (int i = 0; i < atoms.Count; i++)
        {
            int s = starts[i], e = s + atoms[i].Text.Length;
            bool hit = a < b ? s < b && e > a : s < a && e > a;
            if (hit)
            {
                if (f < 0)
                {
                    f = i;
                }
                l = i;
            }
        }

        string prefix = "", suffix = "";
        if (f >= 0)
        {
            prefix = atoms[f].Text[..(a - starts[f])];
            suffix = atoms[l].Text[(b - starts[l])..];
        }
        var created = MakeElements(prefix + text + suffix);

        if (f >= 0)
        {
            InsertBefore(atoms[f].Element, created);
            for (int i = f; i <= l; i++)
            {
                atoms[i].Element.Remove();
            }
            return;
        }
        if (created.Count == 0)
        {
            return;
        }
        int next = -1;
        for (int i = 0; i < atoms.Count; i++)
        {
            if (starts[i] >= a)
            {
                next = i;
                break;
            }
        }
        if (next >= 0)
        {
            InsertBefore(atoms[next].Element, created);
        }
        else if (atoms.Count > 0)
        {
            var anchor = atoms[^1].Element;
            for (int i = created.Count - 1; i >= 0; i--)
            {
                anchor.InsertAfterSelf(created[i]);
            }
        }
        else
        {
            foreach (var el in created)
            {
                run.AppendChild(el);
            }
        }
    }

    private static void InsertBefore(OpenXmlElement anchor, List<OpenXmlElement> created)
    {
        foreach (var el in created)
        {
            anchor.InsertBeforeSelf(el);
        }
    }

    /// <summary>Run content for a string, as python-docx writes it: \t → w:tab, \n/\r → w:br.</summary>
    private static List<OpenXmlElement> MakeElements(string s)
    {
        var result = new List<OpenXmlElement>();
        int segStart = 0;
        for (int i = 0; i <= s.Length; i++)
        {
            bool end = i == s.Length;
            char c = end ? '\0' : s[i];
            if (end || c is '\t' or '\n' or '\r')
            {
                if (i > segStart)
                {
                    result.Add(new Text(s[segStart..i]) { Space = SpaceProcessingModeValues.Preserve });
                }
                if (!end)
                {
                    result.Add(c == '\t' ? new TabChar() : new Break());
                }
                segStart = i + 1;
            }
        }
        return result;
    }

    private readonly record struct Atom(OpenXmlElement Element, string Text);

    /// <summary>The text-bearing children of a run, in order.</summary>
    private static List<Atom> Atoms(OpenXmlElement run)
    {
        var result = new List<Atom>();
        foreach (var child in run.ChildElements)
        {
            if (child.NamespaceUri != W)
            {
                continue;
            }
            string? text = child.LocalName switch
            {
                "t" => child.InnerText,
                "tab" or "ptab" => "\t",
                "br" => IsTextWrappingBreak(child) ? "\n" : null,
                "cr" => "\n",
                "noBreakHyphen" => "-",
                _ => null,
            };
            if (text is not null)
            {
                result.Add(new Atom(child, text));
            }
        }
        return result;
    }

    private static bool IsTextWrappingBreak(OpenXmlElement br)
    {
        foreach (var attr in br.GetAttributes())
        {
            if (attr.LocalName == "type" && attr.NamespaceUri == W)
            {
                return attr.Value == "textWrapping";
            }
        }
        return true; // default type is textWrapping
    }

    private static string RunText(OpenXmlElement run) => string.Concat(Atoms(run).Select(a => a.Text));

    internal static List<OpenXmlElement> CollectRuns(OpenXmlElement paragraph)
    {
        var runs = new List<OpenXmlElement>();
        Walk(paragraph, runs);
        return runs;

        static void Walk(OpenXmlElement parent, List<OpenXmlElement> runs)
        {
            foreach (var child in parent.ChildElements)
            {
                if (child.NamespaceUri == W)
                {
                    switch (child.LocalName)
                    {
                        case "r":
                            runs.Add(child);
                            continue;
                        // Nested paragraphs/tables own their runs; deleted text is not text;
                        // properties hold no runs.
                        case "p" or "tbl" or "txbxContent" or "del" or "moveFrom" or "pPr" or "sdtPr" or "sdtEndPr":
                            continue;
                    }
                }
                Walk(child, runs);
            }
        }
    }
}
