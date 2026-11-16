namespace PseudoMaker.Tests;

/// <summary>Locations of test data copied next to the test binary.</summary>
public static class TestPaths
{
    public static string Golden(string name) => Path.Combine(AppContext.BaseDirectory, "Golden", name);
    public static string Data(string name) => Path.Combine(AppContext.BaseDirectory, "Data", name);
}
