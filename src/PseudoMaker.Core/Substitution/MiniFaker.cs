using System.Net;
using PseudoMaker.Core.Swedish;
using PseudoMaker.Core.Text;

namespace PseudoMaker.Core.Substitution;

/// <summary>
/// The handful of Faker (sv_SE / en_US) generators the fakes use, over the same lists
/// exported from Python Faker. Output shapes match Faker's; values differ (other RNG).
/// </summary>
public static class MiniFaker
{
    static Sv.FakerData D => Sv.Data;

    public static string FirstNameFemale(Rng r) => r.Choice(D.FirstNamesFemale);
    public static string FirstNameMale(Rng r) => r.Choice(D.FirstNamesMale);

    /// <summary>Faker first_name(): male and female lists together.</summary>
    public static string FirstName(Rng r) =>
        r.RandInt(0, D.FirstNamesFemale.Length + D.FirstNamesMale.Length - 1) is var i && i < D.FirstNamesMale.Length
            ? D.FirstNamesMale[i] : D.FirstNamesFemale[i - D.FirstNamesMale.Length];

    public static string LastName(Rng r) => r.Choice(D.LastNames);

    /// <summary>sv_SE name(): 8 in 10 "First Last", 1 "First Last Last", 1 "First Last-Last".</summary>
    public static string Name(Rng r)
    {
        var first = r.RandInt(0, 1) == 0 ? FirstNameFemale(r) : FirstNameMale(r);
        return r.RandInt(0, 9) switch
        {
            8 => $"{first} {LastName(r)} {LastName(r)}",
            9 => $"{first} {LastName(r)}-{LastName(r)}",
            _ => $"{first} {LastName(r)}",
        };
    }

    public static string City(Rng r) => r.Choice(D.Cities);

    public static string StreetName(Rng r) => r.Choice(D.StreetPrefixes) + r.Choice(D.StreetSuffixes);

    /// <summary>sv_SE address(): "Street 12\n123 45 City" (postcode '%####').</summary>
    public static string Address(Rng r)
    {
        var number = r.RandInt(0, 2) switch { 0 => r.Digits(3), 1 => r.Digits(2), _ => r.Digits(1) };
        var postcode = r.RandInt(1, 9) + r.Digits(4);
        return $"{StreetName(r)} {number}\n{postcode} {City(r)}";
    }

    /// <summary>sv_SE company(): "{last} AB", "{last} {last} HB", "{last} &amp; {last} AB".</summary>
    public static string Company(Rng r)
    {
        var suffix = r.RandInt(0, 1) == 0 ? "AB" : "HB";
        return r.RandInt(0, 2) switch
        {
            0 => $"{LastName(r)} {suffix}",
            1 => $"{LastName(r)} {LastName(r)} {suffix}",
            _ => $"{LastName(r)} & {LastName(r)} {suffix}",
        };
    }

    /// <summary>sv_SE date(): a random date (1970 – today) as yyyy-MM-dd.</summary>
    public static string Date(Rng r)
    {
        var start = new DateTime(1970, 1, 1);
        var days = (int)(DateTime.Today - start).TotalDays;
        return start.AddDays(r.RandInt(0, days)).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
    }

    static readonly string[] Tlds = ["com", "com", "com", "com", "com", "com", "biz", "info", "net", "org"];

    /// <summary>en_US domain_name(): "nichols-phillips.com".</summary>
    public static string DomainName(Rng r)
    {
        // Faker: first word of an en_US company name, slugified: "smith", "smith-jones".
        var word = r.RandInt(0, 2) == 1
            ? $"{r.Choice(D.EnLastNames)}-{r.Choice(D.EnLastNames)}"
            : r.Choice(D.EnLastNames);
        var slug = new string(Sv.AsciiFold(word).ToLowerInvariant().Where(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-').ToArray());
        return $"{slug}.{r.Choice(Tlds)}";
    }

    /// <summary>en_US url(): "https://www.smith.com/".</summary>
    public static string Url(Rng r) =>
        $"{(r.RandInt(0, 1) == 0 ? "http" : "https")}://{(r.RandInt(0, 1) == 0 ? "www." : "")}{DomainName(r)}/";

    /// <summary>A private IPv4 address (10/8, 172.16/12 or 192.168/16).</summary>
    public static string Ipv4Private(Rng r) => r.RandInt(0, 2) switch
    {
        0 => $"10.{r.RandInt(0, 255)}.{r.RandInt(0, 255)}.{r.RandInt(1, 254)}",
        1 => $"172.{r.RandInt(16, 31)}.{r.RandInt(0, 255)}.{r.RandInt(1, 254)}",
        _ => $"192.168.{r.RandInt(0, 255)}.{r.RandInt(1, 254)}",
    };

    /// <summary>A random IPv6 address in compressed notation.</summary>
    public static string Ipv6(Rng r)
    {
        var bytes = new byte[16];
        for (var i = 0; i < 16; i++) bytes[i] = (byte)r.RandInt(0, 255);
        return new IPAddress(bytes).ToString();
    }
}
