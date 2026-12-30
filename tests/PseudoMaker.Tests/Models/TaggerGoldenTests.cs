using System.Diagnostics;
using PseudoMaker.Models;

namespace PseudoMaker.Tests.Models;

public class TaggerGoldenTests(ITestOutputHelper output)
{
    /// <summary>
    /// TagMany over all golden texts: same words and labels as Python. Scores of the int8
    /// KB-BERT model depend on the processor (it rounds differently with and without VNNI), so
    /// they only have to be close; on the machine that made the golden file they agree to 1e-5.
    /// </summary>
    [Theory]
    [InlineData(ModelLocator.KbNer)]
    [InlineData(ModelLocator.Rampart)]
    public void TagManyMatchesPython(string model)
    {
        var tagger = TaggerCache.Get(ModelTestData.ModelDirOrSkip(model));
        var golden = ModelTestData.Words(model);
        var texts = golden.Select(g => g.Text).ToList();

        tagger.TagMany(texts.Take(4).ToList()); // warm-up
        var sw = Stopwatch.StartNew();
        var actual = tagger.TagMany(texts);
        sw.Stop();

        double maxDiff = 0;
        int words = 0;
        var failures = new List<string>();
        for (int t = 0; t < golden.Count; t++)
        {
            var exp = golden[t].Words;
            var act = actual[t];
            if (exp.Length != act.Count)
            {
                failures.Add($"text {t}: {act.Count} words, expected {exp.Length}");
                continue;
            }
            for (int i = 0; i < exp.Length; i++)
            {
                words++;
                var (s, e, label, score) = exp[i];
                if (act[i].Start != s || act[i].End != e || act[i].Label != label)
                    failures.Add($"text {t} word {i}: got ({act[i].Start},{act[i].End},{act[i].Label},{act[i].Score}) expected ({s},{e},{label},{score})");
                maxDiff = Math.Max(maxDiff, Math.Abs(act[i].Score - score));
            }
        }
        output.WriteLine($"{model}: {golden.Count} texts, {words} words, {failures.Count} mismatches, max score diff {maxDiff:E2}, " +
                         $"TagMany {sw.ElapsedMilliseconds} ms (batch size {tagger.BatchSize})");
        Assert.True(failures.Count == 0, string.Join("\n", failures.Take(10)));
        Assert.True(maxDiff <= (model == ModelLocator.KbNer ? 0.15 : 1e-3), $"max score diff {maxDiff}");
    }

    /// <summary>Batching must not change results: TagMany == Tag on each text alone.</summary>
    [Theory]
    [InlineData(ModelLocator.KbNer)]
    [InlineData(ModelLocator.Rampart)]
    public void TagManyEqualsTagOneByOne(string model)
    {
        var tagger = TaggerCache.Get(ModelTestData.ModelDirOrSkip(model));
        var golden = ModelTestData.Words(model).Select(g => g.Text).ToList();
        string longText = golden.OrderByDescending(t => tagger.Tokenizer.Encode(t).Ids.Length).First();
        Assert.True(tagger.Tokenizer.Encode(longText).Ids.Length > 510, "golden data should contain a text longer than one window");

        var texts = new List<string> { "", "   ", longText };
        texts.AddRange(golden.Where(t => t.Length > 0).Take(60));
        texts.Add("Anna Svensson bor på Storgatan 12 i Malmö.");

        var many = tagger.TagMany(texts);
        Assert.Equal(texts.Count, many.Count);
        Assert.Empty(many[0]);
        Assert.Empty(many[1]);
        for (int t = 0; t < texts.Count; t++)
            Assert.Equal(tagger.Tag(texts[t]), many[t]); // records: exact float equality
    }
}
