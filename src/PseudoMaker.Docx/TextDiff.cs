namespace PseudoMaker.Docx;

/// <summary>
/// Minimal edits turning one text into another. A faithful port of Python's
/// <c>difflib.SequenceMatcher(None, a, b, autojunk=False).get_opcodes()</c>.
/// </summary>
public static class TextDiff
{
    /// <summary>
    /// The non-equal opcodes as replacements on <paramref name="oldText"/>. Applying them to
    /// <paramref name="oldText"/> yields <paramref name="newText"/> exactly.
    /// </summary>
    /// <remarks>
    /// Like Python, the diff runs over Unicode code points, so an edit never splits a surrogate
    /// pair. Offsets in the result are UTF-16 offsets into <paramref name="oldText"/>.
    /// </remarks>
    public static IReadOnlyList<TextReplacement> Replacements(string oldText, string newText)
    {
        ArgumentNullException.ThrowIfNull(oldText);
        ArgumentNullException.ThrowIfNull(newText);
        if (string.Equals(oldText, newText, StringComparison.Ordinal))
        {
            return [];
        }

        var (a, aOffsets) = CodePoints(oldText);
        var (b, bOffsets) = CodePoints(newText);
        var result = new List<TextReplacement>();
        foreach (var op in new SequenceMatcher(a, b).GetOpcodes())
        {
            if (op.Tag == OpTag.Equal)
            {
                continue;
            }
            int j1 = bOffsets[op.J1], j2 = bOffsets[op.J2];
            result.Add(new TextReplacement(aOffsets[op.I1], aOffsets[op.I2], newText[j1..j2]));
        }
        return result;
    }

    /// <summary>Code points of <paramref name="s"/> and the UTF-16 offset of each (plus the end).</summary>
    private static (int[] Points, int[] Offsets) CodePoints(string s)
    {
        var points = new List<int>(s.Length);
        var offsets = new List<int>(s.Length + 1);
        for (int i = 0; i < s.Length; i++)
        {
            offsets.Add(i);
            if (char.IsHighSurrogate(s[i]) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]))
            {
                points.Add(char.ConvertToUtf32(s[i], s[i + 1]));
                i++;
            }
            else
            {
                points.Add(s[i]); // lone surrogates stay their own unit
            }
        }
        offsets.Add(s.Length);
        return (points.ToArray(), offsets.ToArray());
    }
}

internal enum OpTag { Equal, Replace, Delete, Insert }

internal readonly record struct Opcode(OpTag Tag, int I1, int I2, int J1, int J2);

/// <summary>difflib.SequenceMatcher with isjunk=None and autojunk=False.</summary>
internal sealed class SequenceMatcher
{
    private readonly int[] _a;
    private readonly int[] _b;
    private readonly Dictionary<int, List<int>> _b2j = [];

    public SequenceMatcher(int[] a, int[] b)
    {
        _a = a;
        _b = b;
        // __chain_b: no junk, no popular-element pruning (autojunk=False).
        for (int j = 0; j < b.Length; j++)
        {
            if (!_b2j.TryGetValue(b[j], out var list))
            {
                _b2j[b[j]] = list = [];
            }
            list.Add(j);
        }
    }

    /// <summary>Longest matching block in a[alo:ahi] and b[blo:bhi] (earliest in a, then b, on ties).</summary>
    public (int I, int J, int K) FindLongestMatch(int alo, int ahi, int blo, int bhi)
    {
        int besti = alo, bestj = blo, bestsize = 0;
        var j2len = new Dictionary<int, int>();
        var newj2len = new Dictionary<int, int>();
        for (int i = alo; i < ahi; i++)
        {
            newj2len.Clear();
            if (_b2j.TryGetValue(_a[i], out var js))
            {
                foreach (int j in js)
                {
                    if (j < blo)
                    {
                        continue;
                    }
                    if (j >= bhi)
                    {
                        break;
                    }
                    int k = (j2len.TryGetValue(j - 1, out int prev) ? prev : 0) + 1;
                    newj2len[j] = k;
                    if (k > bestsize)
                    {
                        besti = i - k + 1;
                        bestj = j - k + 1;
                        bestsize = k;
                    }
                }
            }
            (j2len, newj2len) = (newj2len, j2len);
        }

        // Extension loops from difflib. With no junk they never fire, but keep them for fidelity.
        while (besti > alo && bestj > blo && _a[besti - 1] == _b[bestj - 1])
        {
            besti--;
            bestj--;
            bestsize++;
        }
        while (besti + bestsize < ahi && bestj + bestsize < bhi && _a[besti + bestsize] == _b[bestj + bestsize])
        {
            bestsize++;
        }
        return (besti, bestj, bestsize);
    }

    public List<(int I, int J, int K)> GetMatchingBlocks()
    {
        int la = _a.Length, lb = _b.Length;
        var queue = new Stack<(int, int, int, int)>();
        queue.Push((0, la, 0, lb));
        var blocks = new List<(int I, int J, int K)>();
        while (queue.Count > 0)
        {
            var (alo, ahi, blo, bhi) = queue.Pop();
            var x = FindLongestMatch(alo, ahi, blo, bhi);
            var (i, j, k) = x;
            if (k > 0)
            {
                blocks.Add(x);
                if (alo < i && blo < j)
                {
                    queue.Push((alo, i, blo, j));
                }
                if (i + k < ahi && j + k < bhi)
                {
                    queue.Push((i + k, ahi, j + k, bhi));
                }
            }
        }
        blocks.Sort();

        var nonAdjacent = new List<(int I, int J, int K)>();
        int i1 = 0, j1 = 0, k1 = 0;
        foreach (var (i2, j2, k2) in blocks)
        {
            if (i1 + k1 == i2 && j1 + k1 == j2)
            {
                k1 += k2;
            }
            else
            {
                if (k1 > 0)
                {
                    nonAdjacent.Add((i1, j1, k1));
                }
                (i1, j1, k1) = (i2, j2, k2);
            }
        }
        if (k1 > 0)
        {
            nonAdjacent.Add((i1, j1, k1));
        }
        nonAdjacent.Add((la, lb, 0));
        return nonAdjacent;
    }

    public List<Opcode> GetOpcodes()
    {
        int i = 0, j = 0;
        var answer = new List<Opcode>();
        foreach (var (ai, bj, size) in GetMatchingBlocks())
        {
            OpTag? tag = null;
            if (i < ai && j < bj)
            {
                tag = OpTag.Replace;
            }
            else if (i < ai)
            {
                tag = OpTag.Delete;
            }
            else if (j < bj)
            {
                tag = OpTag.Insert;
            }
            if (tag is { } t)
            {
                answer.Add(new Opcode(t, i, ai, j, bj));
            }
            i = ai + size;
            j = bj + size;
            if (size > 0)
            {
                answer.Add(new Opcode(OpTag.Equal, ai, i, bj, j));
            }
        }
        return answer;
    }
}
