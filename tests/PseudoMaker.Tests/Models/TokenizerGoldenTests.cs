using PseudoMaker.Models;

namespace PseudoMaker.Tests.Models;

public class TokenizerGoldenTests(ITestOutputHelper output)
{
    /// <summary>Core gate: ids, offsets and word ids identical to HF tokenizers for every golden text.</summary>
    [Theory]
    [InlineData(ModelLocator.KbNer)]
    [InlineData(ModelLocator.Rampart)]
    public void EncodeMatchesHuggingFaceExactly(string model)
    {
        var tokenizer = WordPieceTokenizer.FromFile(Path.Combine(ModelTestData.ModelDirOrSkip(model), "tokenizer.json"));
        var golden = ModelTestData.Tokens(model);

        var failures = new List<string>();
        foreach (var g in golden)
        {
            var enc = tokenizer.Encode(g.Text);
            if (!enc.Ids.SequenceEqual(g.Ids) || !enc.Offsets.SequenceEqual(g.Offsets) || !enc.WordIds.SequenceEqual(g.WordIds))
                failures.Add($"{Describe(g.Text)}\n  expected ids {string.Join(",", g.Ids)} offsets {string.Join(",", g.Offsets)} words {string.Join(",", g.WordIds)}" +
                             $"\n  actual   ids {string.Join(",", enc.Ids)} offsets {string.Join(",", enc.Offsets)} words {string.Join(",", enc.WordIds)}");
        }
        output.WriteLine($"{model}: {golden.Count - failures.Count}/{golden.Count} texts match exactly");
        Assert.True(failures.Count == 0, $"{failures.Count}/{golden.Count} texts differ:\n" + string.Join("\n", failures.Take(5)));
    }

    [Fact]
    public void SpecialTokensAndOffsets()
    {
        var tokenizer = WordPieceTokenizer.FromFile(Path.Combine(ModelTestData.ModelDirOrSkip(ModelLocator.Rampart), "tokenizer.json"));
        Assert.Equal(2, tokenizer.TokenToId("[CLS]"));
        Assert.Equal(3, tokenizer.TokenToId("[SEP]"));
        Assert.Equal(0, tokenizer.TokenToId("[PAD]"));
        Assert.Null(tokenizer.TokenToId("no-such-token-xyz"));

        // Added tokens are matched in the raw text (case-sensitive) and count as one word.
        var enc = tokenizer.Encode("hello [MASK] world");
        Assert.Equal([8463, 4, 6599], enc.Ids);
        Assert.Equal([(0, 5), (6, 12), (13, 18)], enc.Offsets);
        Assert.Equal([0, 1, 2], enc.WordIds);

        // Accent stripping and lowercasing change the length; offsets still point into the original.
        enc = tokenizer.Encode("Ünïcode İstanbul ΣΑΣ");
        Assert.Equal([(0, 2), (2, 5), (5, 7), (8, 16), (17, 18), (18, 19), (19, 20)], enc.Offsets);
        Assert.Equal([0, 0, 0, 1, 2, 2, 2], enc.WordIds);

        Assert.Empty(tokenizer.Encode("").Ids);
        Assert.Empty(tokenizer.Encode(" \t ‍\n").Ids);
    }

    private static string Describe(string text) =>
        text.Length > 80 ? $"\"{text[..80]}…\" ({text.Length} chars)" : $"\"{text}\"";
}
