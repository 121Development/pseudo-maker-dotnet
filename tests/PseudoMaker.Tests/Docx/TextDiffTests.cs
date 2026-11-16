using System.Text;
using PseudoMaker.Docx;

namespace PseudoMaker.Tests.Docx;

public class TextDiffTests
{
    public static string Apply(string text, IReadOnlyList<TextReplacement> replacements)
    {
        var sb = new StringBuilder(text);
        foreach (var r in replacements.OrderByDescending(r => r.Start))
        {
            sb.Remove(r.Start, r.End - r.Start).Insert(r.Start, r.Text);
        }
        return sb.ToString();
    }

    private static readonly string[] Pieces = ["a", "b", " ", "Anna", "Erik", "\t", "\n", "å", "😀", "-", "Andersson"];

    /// <summary>A random edit of <paramref name="s"/>: some deletions, insertions and substitutions.</summary>
    public static string Mutate(string s, Random rng)
    {
        var sb = new StringBuilder();
        int i = 0;
        while (i < s.Length)
        {
            int roll = rng.Next(10);
            int take = Math.Min(s.Length - i, 1 + rng.Next(6));
            if (char.IsHighSurrogate(s[i + take - 1]) && i + take < s.Length)
            {
                take++;
            }
            switch (roll)
            {
                case 0: // delete
                    break;
                case 1: // substitute
                    sb.Append(Pieces[rng.Next(Pieces.Length)]);
                    break;
                case 2: // insert before
                    sb.Append(Pieces[rng.Next(Pieces.Length)]).Append(s, i, take);
                    break;
                default:
                    sb.Append(s, i, take);
                    break;
            }
            i += take;
        }
        if (rng.Next(3) == 0)
        {
            sb.Append(Pieces[rng.Next(Pieces.Length)]);
        }
        return sb.ToString();
    }

    private static string RandomString(Random rng, int maxPieces)
    {
        var sb = new StringBuilder();
        int n = rng.Next(maxPieces + 1);
        for (int i = 0; i < n; i++)
        {
            sb.Append(Pieces[rng.Next(Pieces.Length)]);
        }
        return sb.ToString();
    }

    [Fact]
    public void ApplyingReplacementsAlwaysYieldsTheNewText()
    {
        var rng = new Random(42);
        for (int n = 0; n < 3000; n++)
        {
            string a = RandomString(rng, 15);
            string b = n % 2 == 0 ? RandomString(rng, 15) : Mutate(a, rng);
            var reps = TextDiff.Replacements(a, b);
            Assert.Equal(b, Apply(a, reps));
            // Edits are sorted, disjoint and never split a surrogate pair.
            for (int k = 0; k < reps.Count; k++)
            {
                Assert.True(reps[k].Start <= reps[k].End);
                if (k > 0)
                {
                    Assert.True(reps[k - 1].End <= reps[k].Start);
                }
                Assert.False(reps[k].Start > 0 && reps[k].Start < a.Length && char.IsLowSurrogate(a[reps[k].Start]));
            }
        }
    }

    [Fact]
    public void EqualTextsGiveNoReplacements() => Assert.Empty(TextDiff.Replacements("Anna Andersson", "Anna Andersson"));

    public static TheoryData<string, string, (int, int, string)[]> PythonCases => new()
    {
        // Expected values from Python difflib.SequenceMatcher(autojunk=False) (orchestrate._diff_replacements).
        { "Klienten Eva Ek har personnummer 19850612-1238.", "Klienten Anna Andersson har personnummer 850612-1238.", [(9, 11, "Ann"), (13, 15, "Andersson"), (33, 35, "")] },
        { "abcabba", "cbabac", [(0, 0, "cb"), (2, 2, "a"), (3, 7, "")] },
        { "Erik Svensson och Erik Svensson", "Anna Andersson och Erik", [(0, 1, "Anna Ande"), (2, 9, ""), (22, 31, "")] },
        { "", "abc", [(0, 0, "abc")] },
        { "abc", "", [(0, 3, "")] },
        { "aaaa bbbb aaaa", "bbbb aaaa bbbb", [(0, 0, "bbbb "), (9, 14, "")] },
        { "Hej Lisa, mvh Lisa Granskare", "Hej Anna, med vänlig hälsning Anna Andersson", [(4, 7, "Ann"), (11, 11, "ed "), (12, 12, "änlig "), (13, 13, "älsning"), (14, 17, "Ann"), (19, 20, "Ande"), (21, 22, "sso"), (23, 28, "")] },
        { "tab\there\nnew", "tab here\n\nnew!", [(3, 4, " "), (9, 9, "\n"), (12, 12, "!")] },
        { "bcaaa abaa", "cabacaabacaba", [(0, 0, "ca"), (1, 1, "a"), (4, 4, "b"), (5, 6, "c"), (9, 10, "")] },
        { "b cba bab aaabcc ", "c  bbba c c aa", [(0, 0, "c  "), (1, 3, "b"), (6, 9, "c c"), (12, 17, "")] },
        { "cb bccaa   ccaa ", "aa c c ac bacab", [(0, 6, ""), (9, 10, "c"), (12, 12, " ac ba"), (14, 16, "b")] },
        { "b  abc  baccccc", "cca", [(0, 10, ""), (12, 15, "a")] },
        { "abcba ", "aaaba aabcb   caacc", [(0, 0, "aaaba a"), (4, 4, "   c"), (5, 6, "acc")] },
    };

    [Theory]
    [MemberData(nameof(PythonCases))]
    public void MatchesPythonDifflib(string oldText, string newText, (int, int, string)[] expected)
    {
        var actual = TextDiff.Replacements(oldText, newText).Select(r => (r.Start, r.End, r.Text)).ToArray();
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void SurrogatePairsAreDiffedAsOneCharacter()
    {
        // 😀 and 😁 share the high surrogate; a UTF-16 diff would keep it and split the pair.
        var reps = TextDiff.Replacements("x😀y", "x😁y");
        Assert.Equal([new TextReplacement(1, 3, "😁")], reps);
    }
}
