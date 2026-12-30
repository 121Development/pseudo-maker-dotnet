using System.Text;
using PseudoMaker.Core.Detection;
using PseudoMaker.Core.Mapping;
using PseudoMaker.Core.Orchestration;

namespace PseudoMaker.Tests.Core;

/// <summary>
/// Numbers, contact details and secrets in the spellings people use. Rules only, so these run
/// without the models. Each line of <c>id_cases*.tsv</c> is: kind, text, the value that must go.
/// </summary>
public class IdCorpusTests
{
    static readonly DetectionPipeline Rules = new(NerMode.Off, EnglishMode.Off);

    static IEnumerable<string[]> Cases() => new[] { "id_cases.tsv", "id_cases_heldout.tsv" }
        .SelectMany(f => File.ReadAllLines(TestPaths.Data(f))).Where(l => l.Length > 0).Select(l => l.Split('\t'));

    static CleanSession Clean(string text) => CleanSession.Preview("a.txt", Encoding.UTF8.GetBytes(text), Rules, seed: 7);

    [Fact]
    public void EveryValueIsReplacedInFull()
    {
        var missed = new List<string>();
        foreach (var c in Cases())
        {
            var spans = Rules.Detect(c[1]);
            var a = c[1].IndexOf(c[2], StringComparison.Ordinal);
            Assert.True(a >= 0, $"value not in text: {c[1]}");
            if (Enumerable.Range(a, c[2].Length).Any(i => char.IsLetterOrDigit(c[1][i]) && !spans.Any(s => s.Start <= i && i < s.End)))
                missed.Add($"{c[0]}: {c[1]}  =>  {string.Join(" | ", spans.Select(s => $"{s.Type}:{s.Value}"))}");
        }
        Assert.True(missed.Count == 0, string.Join("\n", missed));
    }

    [Fact]
    public void EveryLineComesBackOnRestore()
    {
        foreach (var c in Cases())
        {
            using var session = Clean(c[1]);
            var (cleaned, mapping) = session.Finalize();
            Assert.DoesNotContain(c[2], Encoding.UTF8.GetString(cleaned));
            Assert.Equal(c[1], Encoding.UTF8.GetString(RestoreService.Restore("a.txt", cleaned, MappingFile.Parse(mapping)).Restored));
        }
    }

    [Fact]
    public void OrdinaryTextIsLeftAlone()
    {
        var flagged = new List<string>();
        foreach (var line in File.ReadAllLines(TestPaths.Data("id_negatives.txt")).Where(l => l.Length > 0))
            if (Rules.Detect(line) is { Count: > 0 } spans)
                flagged.Add($"{line}  =>  {string.Join(" | ", spans.Select(s => $"{s.Type}:{s.Value}"))}");
        Assert.True(flagged.Count == 0, string.Join("\n", flagged));
    }

    [Theory]
    [InlineData("Kortnummer 4111 1111 1111 1111 12/27", "CREDIT_CARD")]
    [InlineData("IBAN SE45 5000 0000 0583 9825 7466 BIC ESSESESS", "IBAN")]
    [InlineData("Kontonr 3300 850709-9805", "BANK_ACCOUNT")]
    [InlineData("Hon har pnr 850709 9805", "PERSONNUMMER")]
    [InlineData("API-nyckel: sk_live_4eC39HqLyjWDarjtT1zdp7dc", "SECRET")]
    public void TypeIsRight(string text, string type) => Assert.Contains(Rules.Detect(text), s => s.Type == type);

    [Fact]
    public void ANumberFoundOnceIsReplacedEverywhere()
    {
        using var session = Clean("Kundnummer 1029384 har fakturerats.\nSe även 1029384 i bilagan.");
        Assert.DoesNotContain("1029384", Encoding.UTF8.GetString(session.Finalize().Cleaned));
    }
}
