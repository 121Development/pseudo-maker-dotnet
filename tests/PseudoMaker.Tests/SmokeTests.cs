namespace PseudoMaker.Tests;

public class SmokeTests
{
    [Fact]
    public void GoldenFilesAreCopied() => Assert.True(File.Exists(TestPaths.Golden("tokens.json")));
}
