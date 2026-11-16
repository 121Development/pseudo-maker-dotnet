namespace PseudoMaker.Core.Checksums;

/// <summary>
/// The Luhn (mod 10) checksum, a port of python-stdnum's <c>stdnum.luhn</c> with the
/// default alphabet <c>0123456789</c>.
/// </summary>
/// <remarks>
/// Like stdnum, no characters are stripped: anything other than the ASCII digits
/// 0-9 (spaces, dashes, non-ASCII digits) makes <see cref="IsValid"/> false.
/// </remarks>
public static class Luhn
{
    /// <summary>stdnum <c>luhn.is_valid(digits)</c>: non-empty, ASCII digits only, checksum 0.</summary>
    public static bool IsValid(string digits)
    {
        ArgumentNullException.ThrowIfNull(digits);
        return digits.Length > 0 && TryChecksum(digits, out int sum) && sum == 0;
    }

    /// <summary>
    /// stdnum <c>luhn.calc_check_digit(digits)</c>: the digit that, appended to
    /// <paramref name="digits"/>, makes it valid. An empty string gives 0.
    /// </summary>
    /// <exception cref="ArgumentException">A character is not an ASCII digit (stdnum raises ValueError).</exception>
    public static int CheckDigit(string digits)
    {
        ArgumentNullException.ThrowIfNull(digits);
        if (!TryCalcCheckDigit(digits, out char check))
        {
            throw new ArgumentException("Only the ASCII digits 0-9 are allowed.", nameof(digits));
        }

        return check - '0';
    }

    /// <summary>stdnum <c>luhn.checksum</c>; false where it raises (a character outside 0-9).</summary>
    internal static bool TryChecksum(string number, out int sum)
    {
        sum = 0;
        int pos = 0;
        for (int i = number.Length - 1; i >= 0; i--, pos++)
        {
            char c = number[i];
            if (c is < '0' or > '9')
            {
                return false;
            }

            int v = c - '0';
            if ((pos & 1) == 1)
            {
                v *= 2;
                v = (v / 10) + (v % 10);
            }

            sum += v;
        }

        sum %= 10;
        return true;
    }

    /// <summary>stdnum <c>luhn.validate</c> succeeds (used by the country modules).</summary>
    internal static bool Validate(string number) => number.Length > 0 && TryChecksum(number, out int sum) && sum == 0;

    /// <summary>stdnum <c>luhn.calc_check_digit</c>; false where it raises.</summary>
    internal static bool TryCalcCheckDigit(string number, out char check)
    {
        check = '0';
        if (!TryChecksum(number + "0", out int ck))
        {
            return false;
        }

        check = "0123456789"[ck == 0 ? 0 : 10 - ck];
        return true;
    }
}
