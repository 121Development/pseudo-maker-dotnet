using System.Collections.Concurrent;

namespace PseudoMaker.Models;

/// <summary>One shared <see cref="OnnxTokenTagger"/> per model directory (loading a model is slow).</summary>
public static class TaggerCache
{
    private static readonly ConcurrentDictionary<string, Lazy<OnnxTokenTagger>> Taggers = new(StringComparer.Ordinal);

    /// <summary>The tagger for <paramref name="modelDir"/>, created on first use. Thread-safe; never disposed.</summary>
    public static OnnxTokenTagger Get(string modelDir) =>
        Taggers.GetOrAdd(Path.GetFullPath(modelDir),
            dir => new Lazy<OnnxTokenTagger>(() => new OnnxTokenTagger(dir), LazyThreadSafetyMode.ExecutionAndPublication)).Value;
}
