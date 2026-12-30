using System.Globalization;
using PseudoMaker.Core.Checksums;
using PseudoMaker.Core.Swedish;
using PseudoMaker.Core.Text;

namespace PseudoMaker.Core.Substitution;

/// <summary>Numbers set aside for films, books and tests, so that a fake never reaches a real person.</summary>
public static class SafeNumbers
{
    /// <summary>
    /// Swedish numbers nobody has (PTS, "Telefonnummer till böcker och filmer"): the part after the
    /// leading 0, up to the last digits, and the range of those.
    /// </summary>
    static readonly (string Area, string Middle, int From, int To)[] Swedish =
        [("70", "1740", 605, 699), ("31", "3900", 600, 699), ("40", "6280", 400, 499), ("8", "46500", 400, 499), ("980", "319", 200, 299)];

    /// <summary>
    /// A reserved number in the format of <paramref name="original"/>, or null where none exists. Swedish
    /// reserved numbers have nine digits after the 0; a shorter original gets the extra digits last.
    /// </summary>
    public static string? Phone(string original, Rng r)
    {
        var key = Sv.PhoneKey(original);
        if (key.StartsWith("+44", StringComparison.Ordinal) && key.Length == 13) // Ofcom, "Numbers for drama"
            return Sv.RenderPhone(original, (key[3] == '7' ? "+447700900" : "+442079460") + r.Digits(3));
        if (key.StartsWith("+1", StringComparison.Ordinal) && key.Length == 12) // 555-0100 to 555-0199
            return Sv.RenderPhone(original, key[..5] + "55501" + r.Digits(2));
        if (key.StartsWith('+') || !key.StartsWith('0') || key.Length is < 8 or > 10) return null;
        var area = key[1] switch
        {
            '7' => "70",
            '8' => "8",
            _ => AreaCodeLength(original) == 3 ? "980" : r.Choice(new[] { "31", "40" }),
        };
        var (_, middle, from, to) = Swedish.First(s => s.Area == area);
        return Sv.RenderPhone(original, $"0{area}{middle}{r.RandInt(from, to).ToString(CultureInfo.InvariantCulture)}");
    }

    /// <summary>Digits in the area code as written, without the 0: "0480-123 45" and "+46 480 123 45" give 3.</summary>
    static int AreaCodeLength(string phone)
    {
        var s = Py.Strip(phone).Replace("(0)", "");
        s = s.StartsWith("+46", StringComparison.Ordinal) ? s[3..] : s.StartsWith("0046", StringComparison.Ordinal) ? s[4..] : s;
        return s.SkipWhile(c => !char.IsDigit(c)).TakeWhile(char.IsDigit).SkipWhile(c => c == '0').Count();
    }

    /// <summary>Card numbers that payment providers publish for tests. No bank issues them.</summary>
    static readonly string[] Cards =
    [
        "4111111111111111", "4012888888881881", "5555555555554444", "5105105105105100",
        "6011111111111117", "6011000990139424", "3530111333300000", "3566002020360505",
        "378282246310005", "371449635398431", "378734493671000",
        "30569309025904", "38520000023237", "4222222222222",
    ];

    /// <summary>
    /// A test card with as many digits, of the same card brand when there is one. When they are
    /// used up (<paramref name="reserved"/> false): the 400000 series, which test cards also use.
    /// </summary>
    public static string Card(string digits, Rng r, bool reserved)
    {
        var length = digits.Length is >= 12 and <= 19 ? digits.Length : 16;
        var fit = Cards.Where(c => c.Length == length && c != digits).ToArray();
        if (reserved && fit.Length > 0)
            return r.Choice(fit.Where(c => c[0] == digits.FirstOrDefault()).ToArray() is { Length: > 0 } same && r.RandInt(0, 1) == 0 ? same : fit);
        var body = "400000" + r.Digits(length - 7);
        return body + Luhn.CheckDigit(body).ToString(CultureInfo.InvariantCulture);
    }
}
