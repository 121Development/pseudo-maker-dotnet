using PseudoMaker.Core.Checksums;

namespace PseudoMaker.Tests.Checksums;

/// <summary>Readable examples taken from the stdnum docstrings, plus the Python quirks the ports keep.</summary>
public class ChecksumExampleTests
{
    [Theory]
    [InlineData("78949", true)]
    [InlineData("7894", false)]
    [InlineData("4111111111111111", true)]
    [InlineData("4111 1111 1111 1111", false)] // stdnum's luhn strips nothing
    [InlineData("", false)]
    [InlineData("٤١١١١١١١١١١١١١١١", false)] // non-ASCII digits are not in the alphabet
    public void LuhnIsValid(string digits, bool expected) => Assert.Equal(expected, Luhn.IsValid(digits));

    [Theory]
    [InlineData("7894", 9)]
    [InlineData("", 0)]
    [InlineData("411111111111111", 1)]
    public void LuhnCheckDigit(string digits, int expected) => Assert.Equal(expected, Luhn.CheckDigit(digits));

    [Fact]
    public void LuhnCheckDigitRejectsNonDigits() => Assert.Throws<ArgumentException>(() => Luhn.CheckDigit("12a"));

    [Theory]
    [InlineData("GR16 0110 1050 0000 1054 7023 795", true)]
    [InlineData("BE31435411161155", true)]
    [InlineData("gb82 west 1234 5698 7654 32", true)]
    [InlineData("GB82WEST12345698765433", false)]
    [InlineData("BE31435411161156", false)]
    [InlineData("GB٨٢WEST12345698765432", true)] // int() accepts Unicode digits in the check digits
    [InlineData("ﬁ2112345600000785", true)] // 'ﬁ'.upper() == 'FI'
    public void IbanIsValid(string value, bool expected) => Assert.Equal(expected, Iban.IsValid(value));

    [Theory]
    [InlineData("GR16 0110 1050 0000 1054 7023 795", "GR1601101050000010547023795")]
    [InlineData(" gb82-west.1234 ", "GB82WEST1234")]
    [InlineData("ß", "SS")]
    public void IbanCompact(string value, string expected) => Assert.Equal(expected, Iban.Compact(value));

    [Theory]
    [InlineData("ATU 57194903", true)]
    [InlineData("BE697449992", true)]
    [InlineData("FR 61 954 506 077", true)]
    [InlineData("DE 136 695 976", true)]
    [InlineData("EL 094259216", true)]
    [InlineData("GR094259216", true)]
    [InlineData("GB980780684", false)] // GB is no longer a member state; XI is
    [InlineData("XI980780684", true)]
    [InlineData("EU372000041", true)]
    [InlineData("ES1234567\nL", true)] // '$' matches before a trailing newline and int() strips it
    [InlineData("", false)]
    public void EuVatIsValid(string value, bool expected) => Assert.Equal(expected, EuVat.IsValid(value));
}
