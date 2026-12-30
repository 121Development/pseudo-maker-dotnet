using System.Text;
using PseudoMaker.Core.Detection;
using PseudoMaker.Core.Mapping;
using PseudoMaker.Core.Orchestration;

// pseudo-maker CLI: clean and restore files without the web UI.

const string Usage = """
    Usage:
      pseudo-maker clean INPUT [-o OUT] [-m MAPPING] [--ner auto|kb|off] [--english-ner auto|on|off] [--seed N] [--list]
      pseudo-maker restore INPUT -m MAPPING [-o OUT] [--audit FILE] [--fuzzy-threshold 92]

    INPUT is .docx, .txt or .md. Defaults: <name>_CLEANED.<ext> and <name>_MAPPING.json next to the
    input; restore writes <name>_RESTORED.<ext> and <name>_AUDIT.json. Keep the mapping private:
    it holds the original values.
    """;

try
{
    return Run(args);
}
catch (CliError e)
{
    Console.Error.WriteLine($"error: {e.Message}");
    return 2;
}
catch (InvalidDataException e)
{
    Console.Error.WriteLine($"error: could not read the file: {e.Message}");
    return 1;
}

static int Run(string[] args)
{
    if (args.Length == 0 || args[0] is "-h" or "--help") { Console.WriteLine(Usage); return args.Length == 0 ? 2 : 0; }
    var (command, input, opts) = Parse(args);
    if (!File.Exists(input)) throw new CliError($"no such file: {input}");
    var ext = Path.GetExtension(input).ToLowerInvariant();
    if (ext is not (".docx" or ".txt" or ".md")) throw new CliError($"unsupported file type: {ext}");
    var dir = Path.GetDirectoryName(Path.GetFullPath(input))!;
    var stem = Path.GetFileNameWithoutExtension(input);

    switch (command)
    {
        case "clean":
        {
            var pipeline = new DetectionPipeline(
                Enum.Parse<NerMode>(opts.GetValueOrDefault("--ner", "auto"), true),
                Enum.Parse<EnglishMode>(opts.GetValueOrDefault("--english-ner", "auto"), true));
            int? seed = opts.TryGetValue("--seed", out var sd) ? int.Parse(sd) : null;
            using var session = CleanSession.Preview(Path.GetFileName(input), File.ReadAllBytes(input), pipeline, seed);
            if (opts.ContainsKey("--list"))
                foreach (var e in session.Entities())
                    Console.WriteLine($"{e.Type,-14} {e.Original}  →  {e.Fake}  ({e.Occurrences}×{(e.Uncertain ? ", uncertain" : "")})");
            var (cleaned, mapping) = session.Finalize();
            var outPath = opts.GetValueOrDefault("-o", Path.Combine(dir, $"{stem}_CLEANED{ext}"));
            var mapPath = opts.GetValueOrDefault("-m", Path.Combine(dir, $"{stem}_MAPPING.json"));
            File.WriteAllBytes(outPath, cleaned);
            File.WriteAllText(mapPath, mapping, new UTF8Encoding(false));
            Console.WriteLine($"{session.Entities().Count} entities replaced → {outPath}\nmapping (keep private) → {mapPath}");
            foreach (var l in session.Leftovers)
                Console.Error.WriteLine($"warning: \"{l.Value}\" is still in the cleaned file ({l.Where})");
            return 0;
        }
        case "restore":
        {
            var mapPath = opts.GetValueOrDefault("-m") ?? throw new CliError("restore needs -m MAPPING");
            var json = File.ReadAllText(mapPath);
            var entries = MappingFile.Parse(json);
            var source = System.Text.Json.JsonSerializer.Deserialize<MappingDocument>(json, MappingFile.Json)?.SourceFile;
            var baseStem = Path.GetFileNameWithoutExtension(source ?? input);
            var threshold = int.Parse(opts.GetValueOrDefault("--fuzzy-threshold", "92"));
            var (restored, report) = RestoreService.Restore(input, File.ReadAllBytes(input), entries, threshold);
            var outPath = opts.GetValueOrDefault("-o", Path.Combine(dir, $"{baseStem}_RESTORED{ext}"));
            var auditPath = opts.GetValueOrDefault("--audit", Path.Combine(dir, $"{baseStem}_AUDIT.json"));
            File.WriteAllBytes(outPath, restored);
            File.WriteAllText(auditPath, RestoreService.AuditLog(report, Path.GetFileName(outPath), Path.GetFileName(mapPath)), new UTF8Encoding(false));
            Console.WriteLine($"restored: {report.Exact.Sum(h => h.Count)} exact, {report.Fuzzy.Count} fuzzy, " +
                              $"{report.Missing.Count} not in this file → {outPath}\naudit → {auditPath}");
            return 0;
        }
        default:
            throw new CliError($"unknown command '{command}'\n{Usage}");
    }
}

static (string Command, string Input, Dictionary<string, string> Opts) Parse(string[] args)
{
    var flags = new HashSet<string> { "--list" };
    var valued = new HashSet<string> { "-o", "-m", "--ner", "--english-ner", "--seed", "--audit", "--fuzzy-threshold" };
    var opts = new Dictionary<string, string>();
    string? input = null;
    for (var i = 1; i < args.Length; i++)
    {
        var a = args[i];
        if (flags.Contains(a)) opts[a] = "";
        else if (valued.Contains(a))
        {
            if (i + 1 >= args.Length) throw new CliError($"{a} needs a value");
            opts[a] = args[++i];
        }
        else if (a.StartsWith('-')) throw new CliError($"unknown option {a}");
        else if (input is null) input = a;
        else throw new CliError($"unexpected argument {a}");
    }
    return (args[0], input ?? throw new CliError("missing INPUT"), opts);
}

sealed class CliError(string message) : Exception(message);
