using System.Text.Json;
using PseudoMaker.Models;

namespace PseudoMaker.Tests.Models;

/// <summary>Golden data produced by the Python reference (tokenizers 0.23.3 / onnxruntime 1.31.1).</summary>
internal static class ModelTestData
{
    public sealed record GoldenTokens(string Text, int[] Ids, (int, int)[] Offsets, int[] WordIds);

    public sealed record GoldenWords(string Text, (int Start, int End, string Label, double Score)[] Words);

    public static IReadOnlyList<GoldenTokens> Tokens(string model)
    {
        using var doc = JsonDocument.Parse(File.ReadAllBytes(TestPaths.Golden("tokens.json")));
        return doc.RootElement.GetProperty(model).EnumerateArray().Select(e => new GoldenTokens(
            e.GetProperty("text").GetString()!,
            e.GetProperty("ids").EnumerateArray().Select(x => x.GetInt32()).ToArray(),
            e.GetProperty("offsets").EnumerateArray().Select(x => (x[0].GetInt32(), x[1].GetInt32())).ToArray(),
            e.GetProperty("word_ids").EnumerateArray().Select(x => x.GetInt32()).ToArray())).ToList();
    }

    public static IReadOnlyList<GoldenWords> Words(string model)
    {
        using var doc = JsonDocument.Parse(File.ReadAllBytes(TestPaths.Golden("words.json")));
        return doc.RootElement.GetProperty(model).EnumerateArray().Select(e => new GoldenWords(
            e.GetProperty("text").GetString()!,
            e.GetProperty("words").EnumerateArray()
                .Select(w => (w[0].GetInt32(), w[1].GetInt32(), w[2].GetString()!, w[3].GetDouble())).ToArray())).ToList();
    }

    /// <summary>Installed model directory, or skips the test.</summary>
    public static string ModelDirOrSkip(string model)
    {
        string? dir = ModelLocator.ModelDir(model);
        if (dir is null) Assert.Skip($"Model '{model}' is not installed (run pseudo-maker fetch-models)");
        return dir;
    }
}
