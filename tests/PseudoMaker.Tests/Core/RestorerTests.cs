using PseudoMaker.Core.Mapping;
using PseudoMaker.Core.Restore;

namespace PseudoMaker.Tests.Core;

/// <summary>What restore does with names and numbers the LLM changed on the way.</summary>
public class RestorerTests
{
    static MappingRecord Entry(string id, string type, string original, string fake) => new() { Id = id, Type = type, Original = original, Fake = fake };

    static readonly MappingRecord[] Entries =
    [
        Entry("p1", "PERSON", "Johanna Ek", "Cornelia Svantesson"),
        Entry("c1", "CITY", "Stockholm", "Karlskoga"),
        Entry("n1", "CREDIT_CARD", "5555 5555 5555 4444", "4111 1111 1111 1111"),
    ];

    static string Restore(string text) => Restorer.Restore(text, Entries).Text;

    [Theory]
    [InlineData("Ask Cornlia Svantesson.", "Ask Johanna Ek.")]
    [InlineData("We met Cornlia Svantesson, who agreed.", "We met Johanna Ek, who agreed.")]
    [InlineData("We met (Cornlia Svantesson) today.", "We met (Johanna Ek) today.")]
    [InlineData("\"Cornlia Svantesson\": yes!", "\"Johanna Ek\": yes!")]
    [InlineData("Cornlia Svantessons lön", "Johanna Eks lön")]
    public void AMisspelledNameKeepsThePunctuationAroundIt(string text, string want) => Assert.Equal(want, Restore(text));

    [Fact]
    public void EveryMisspelledCopyIsRestoredEvenNextToACorrectOne() => Assert.Equal(
        "Johanna Ek. Johanna Ek, Johanna Ek.",
        Restore("Cornelia Svantesson. Cornlia Svantesson, Cornelia Svanteson."));

    [Fact]
    public void ANumberWithOtherDigitsIsNotGuessed()
    {
        const string text = "Kort 4111 1111 1111 1112 är ett annat.";
        Assert.Equal(text, Restore(text));
    }

    [Fact]
    public void ASpotThatFitsTwoPeopleIsLeftAlone()
    {
        MappingRecord[] two = [Entry("a", "PERSON", "Eva Ek", "Anna Bergman"), Entry("b", "PERSON", "Ida Lund", "Anne Bergman")];
        var (text, report) = Restorer.Restore("Annu Bergman ringde.", two, 90);
        Assert.Contains("Annu", text);
        Assert.Empty(report.Fuzzy);
    }

    [Fact]
    public void RestoredTextIsNotRewritten()
    {
        // "Berg" is a fake surname and also part of a real company name that was just restored.
        MappingRecord[] e = [Entry("a", "COMPANY", "Berg Bygg AB", "Nordia Konsult AB"), Entry("b", "PERSON", "Eva Ek", "Karin Berg")];
        Assert.Equal("Berg Bygg AB anlitade Ek.", Restorer.Restore("Nordia Konsult AB anlitade Berg.", e).Text);
    }

    [Fact]
    public void TheReportCoversTheWholeDocument()
    {
        var (texts, report) = Restorer.RestoreAll(["Cornelia Svantesson bor här.", "Karlskoga.", "Cornlia Svantesson."], Entries);
        Assert.Equal(["Johanna Ek bor här.", "Stockholm.", "Johanna Ek."], texts);
        Assert.Equal(["p1:1", "c1:1"], report.Exact.Select(h => $"{h.EntryId}:{h.Count}"));
        Assert.Equal("Cornlia Svantesson", Assert.Single(report.Fuzzy).MatchedText);
        Assert.Equal("n1", Assert.Single(report.Missing).EntryId);
    }
}
