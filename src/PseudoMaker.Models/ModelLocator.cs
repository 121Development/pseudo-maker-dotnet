namespace PseudoMaker.Models;

/// <summary>
/// Finds installed ONNX NER models. Models never download at runtime. Each model directory
/// holds model.onnx, tokenizer.json and config.json (with id2label). Lookup order:
/// <list type="number">
/// <item>$PSEUDO_MAKER_MODELS_DIR/&lt;name&gt;</item>
/// <item>&lt;app base directory&gt;/models/&lt;name&gt; (bundled with the app)</item>
/// <item><see cref="CacheRoot"/>/&lt;name&gt;</item>
/// </list>
/// </summary>
public static class ModelLocator
{
    /// <summary>KBLab/bert-base-swedish-cased-ner, exported to int8 ONNX.</summary>
    public const string KbNer = "kb-ner";

    /// <summary>nationaldesignstudio/rampart (q4 ONNX).</summary>
    public const string Rampart = "rampart";

    private static readonly string[] Required = ["model.onnx", "tokenizer.json", "config.json"];

    /// <summary>$XDG_CACHE_HOME (or ~/.cache) + /pseudo-maker/models.</summary>
    public static string CacheRoot
    {
        get
        {
            string? xdg = Environment.GetEnvironmentVariable("XDG_CACHE_HOME");
            string cache = string.IsNullOrEmpty(xdg)
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cache")
                : xdg;
            return Path.Combine(cache, "pseudo-maker", "models");
        }
    }

    /// <summary>Directory of an installed model, or null if it isn't installed.</summary>
    public static string? ModelDir(string name)
    {
        foreach (string dir in Candidates(name))
            if (Required.All(f => File.Exists(Path.Combine(dir, f))))
                return dir;
        return null;
    }

    public static bool Available(string name) => ModelDir(name) is not null;

    private static IEnumerable<string> Candidates(string name)
    {
        string? env = Environment.GetEnvironmentVariable("PSEUDO_MAKER_MODELS_DIR");
        if (!string.IsNullOrEmpty(env)) yield return Path.Combine(env, name);
        yield return Path.Combine(AppContext.BaseDirectory, "models", name);
        yield return Path.Combine(CacheRoot, name);
    }
}
