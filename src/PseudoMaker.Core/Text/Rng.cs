namespace PseudoMaker.Core.Text;

/// <summary>Random choices for fake values (Python random.Random-style helpers).</summary>
/// <remarks>
/// Fakes need to be unpredictable, not cryptographic: they never encode the
/// original. A fixed seed gives reproducible output for tests.
/// </remarks>
public sealed class Rng
{
    readonly Random _r;

    public Rng(int? seed = null) => _r = seed is { } s ? new Random(s) : new Random(System.Security.Cryptography.RandomNumberGenerator.GetInt32(int.MaxValue));

    /// <summary>Integer in [a, b], both inclusive (Python randint).</summary>
    public int RandInt(int a, int b) => _r.Next(a, b + 1);

    public T Choice<T>(IReadOnlyList<T> items) => items[_r.Next(items.Count)];

    public char Choice(string chars) => chars[_r.Next(chars.Length)];

    public string Digits(int n)
    {
        var c = new char[n];
        for (var i = 0; i < n; i++) c[i] = (char)('0' + _r.Next(10));
        return new string(c);
    }
}
