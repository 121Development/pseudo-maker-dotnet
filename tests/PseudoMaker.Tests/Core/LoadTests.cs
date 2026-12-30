using PseudoMaker.Core.Detection;
using PseudoMaker.Models;

namespace PseudoMaker.Tests.Core;

/// <summary>Long lines and many paragraphs at once.</summary>
public class LoadTests
{
    static readonly DetectionPipeline Rules = new(NerMode.Off, EnglishMode.Off);

    [Theory]
    [InlineData(4_000)]
    [InlineData(20_000)]
    public void ALongLineInTitleCaseIsCheckedInFull(int words)
    {
        var filler = string.Join(" ", Enumerable.Range(0, words).Select(i => "Rubrik" + (char)('a' + i % 26)));
        var text = $"Kort 4111 1111 1111 1111 {filler} personnummer 850709-9805 hos Nordisk Bygg AB {filler} IBAN SE45 5000 0000 0583 9825 7466";
        var spans = Rules.Detect(text);
        Assert.All(spans, s => Assert.Equal(s.Value, text[s.Start..s.End]));
        foreach (var value in new[] { "4111 1111 1111 1111", "850709-9805", "SE45 5000 0000 0583 9825 7466" })
            Assert.Contains(spans, s => s.Value == value);
        Assert.Contains(spans, s => s.Type == "COMPANY" && s.Value.EndsWith("Bygg AB", StringComparison.Ordinal));
    }

    [Fact]
    public void ParallelModelCallsGiveTheSameAnswerAsOneAtATime()
    {
        var dir = ModelLocator.ModelDir(ModelLocator.KbNer);
        Assert.SkipWhen(dir is null, "KB-BERT model not installed");
        var tagger = TaggerCache.Get(dir!);
        var texts = File.ReadAllLines(TestPaths.Data("fake_cv_swedish_english.md")).Where(l => l.Trim().Length > 0).Take(60).ToList();
        texts.Add(string.Join(" ", texts)); // longer than one model window
        var together = tagger.TagMany(texts);
        for (var i = 0; i < texts.Count; i++) Assert.Equal(tagger.Tag(texts[i]), together[i]);
    }
}
