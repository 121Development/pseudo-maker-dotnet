using System.Text;
using PseudoMaker.Core.Checksums;
using PseudoMaker.Core.Detection;
using PseudoMaker.Core.Mapping;
using PseudoMaker.Core.Orchestration;
using PseudoMaker.Core.Substitution;
using PseudoMaker.Core.Swedish;
using PseudoMaker.Core.Text;

namespace PseudoMaker.Tests.Core;

/// <summary>Fake numbers come from ranges that no person has, and still come back on restore.</summary>
public class SafeNumberTests
{
    static bool IsReserved(string phone)
    {
        var k = Sv.PhoneKey(phone);
        return new (string, string)[]
        {
            ("0701740605", "0701740699"), ("0313900600", "0313900699"), ("0406280400", "0406280499"),
            ("0846500400", "0846500499"), ("0980319200", "0980319299"), ("+447700900000", "+447700900999"),
            ("+442079460000", "+442079460999"), ("+12125550100", "+12125550199"),
        }.Any(x => k.Length == x.Item1.Length && string.CompareOrdinal(k, x.Item1) >= 0 && string.CompareOrdinal(k, x.Item2) <= 0);
    }

    [Theory]
    [InlineData("070-123 45 67")]
    [InlineData("+46 70 123 45 67")]
    [InlineData("+46 (0)70 123 45 67")]
    [InlineData("0046701234567")]
    [InlineData("08-123 456 78")]
    [InlineData("08-12 34 56")]
    [InlineData("031-123 45 67")]
    [InlineData("044-12 34 56")]
    [InlineData("0480-123 45")]
    [InlineData("+44 7911 123456")]
    [InlineData("+44 20 8123 4567")]
    [InlineData("+1 212 736 5000")]
    public void PhonesAreReservedNumbers(string original)
    {
        for (var seed = 0; seed < 20; seed++)
        {
            var fake = Fakes.Phone(original, new Rng(seed));
            Assert.True(IsReserved(fake), $"{original} → {fake}");
        }
    }

    [Theory]
    [InlineData("4532 0151 1283 0366")]
    [InlineData("371449635398431")]
    [InlineData("5555-5555-5555-4444")]
    public void CardsAreTestCards(string original)
    {
        for (var seed = 0; seed < 20; seed++)
        {
            var fake = Fakes.CreditCard(original, new Rng(seed));
            Assert.NotEqual(original, fake);
            Assert.Equal(original.Length, fake.Length);
            Assert.True(Luhn.IsValid(string.Concat(fake.Where(char.IsDigit))), fake);
        }
    }

    [Theory]
    [InlineData("850709-9805", "238")]
    [InlineData("19850709-9815", "239")]
    public void PersonnummerUseTheTestBirthNumbers(string original, string birthNumber) =>
        Assert.Equal(birthNumber, Fakes.Personnummer(original, new Rng(3))[^4..^1]);

    [Fact]
    public void AListWithMorePhonesThanReservedNumbersStillComesBack()
    {
        // Every second line writes the number in another format, and each number is there twice.
        var text = string.Join("\n", Enumerable.Range(0, 150).SelectMany(i => new[]
        {
            $"Mobil 070-{200 + i} {10 + i % 80:D2} 67", $"Tel +46 70 {200 + i} {10 + i % 80:D2} 67", $"Växel 044-{10 + i % 80} {20 + i % 70} {i % 100:D2}",
        }));
        using var session = CleanSession.Preview("a.txt", Encoding.UTF8.GetBytes(text), new DetectionPipeline(NerMode.Off, EnglishMode.Off), seed: 1);
        var (cleaned, mapping) = session.Finalize();
        var entries = MappingFile.Parse(mapping);
        Assert.Equal(entries.Count, entries.Select(e => Sv.PhoneKey(e.Fake)).Distinct().Count());
        Assert.Equal(text, Encoding.UTF8.GetString(RestoreService.Restore("a.txt", cleaned, entries).Restored));
    }
}
