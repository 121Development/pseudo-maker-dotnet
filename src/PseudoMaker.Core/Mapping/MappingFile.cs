using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using PseudoMaker.Core.Substitution;

namespace PseudoMaker.Core.Mapping;

/// <summary>One entry of a mapping file (same JSON schema as the Python version, so files are interchangeable).</summary>
public sealed record MappingRecord
{
    [JsonPropertyName("id")] public required string Id { get; init; }
    [JsonPropertyName("type")] public required string Type { get; init; }
    [JsonPropertyName("original")] public required string Original { get; init; }
    [JsonPropertyName("fake")] public required string Fake { get; init; }
    [JsonPropertyName("aliases")] public List<string> Aliases { get; init; } = [];
    [JsonPropertyName("fake_aliases")] public Dictionary<string, string> FakeAliases { get; init; } = [];
    [JsonPropertyName("occurrences")] public int Occurrences { get; init; }

    public static MappingRecord From(MappingEntry e) => new()
    {
        Id = e.Id, Type = e.Type, Original = e.Original, Fake = e.Fake,
        Aliases = [.. e.Aliases], FakeAliases = new(e.FakeAliases), Occurrences = e.Occurrences,
    };
}

public sealed record MappingDocument
{
    [JsonPropertyName("version")] public int Version { get; init; } = MappingFile.SchemaVersion;
    [JsonPropertyName("created_at")] public string? CreatedAt { get; init; }
    [JsonPropertyName("source_file")] public string? SourceFile { get; init; }
    [JsonPropertyName("entries")] public List<MappingRecord> Entries { get; init; } = [];
}

/// <summary>mapping.json: the key that turns a cleaned document back into the original. Keep it private.</summary>
public static class MappingFile
{
    public const int SchemaVersion = 1;

    public static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        // Keep å/ä/ö readable, like Python's ensure_ascii=False. The file is never embedded in HTML.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static string Serialize(IEnumerable<MappingEntry> entries, string? sourceFile) =>
        JsonSerializer.Serialize(new MappingDocument
        {
            CreatedAt = DateTimeOffset.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'+00:00'", System.Globalization.CultureInfo.InvariantCulture),
            SourceFile = sourceFile,
            Entries = [.. entries.Select(MappingRecord.From)],
        }, Json);

    public static List<MappingRecord> Parse(string json)
    {
        var doc = JsonSerializer.Deserialize<MappingDocument>(json, Json) ?? throw new FormatException("empty mapping file");
        if (doc.Version != SchemaVersion)
            throw new FormatException($"Unsupported mapping version: {doc.Version} (expected {SchemaVersion})");
        return doc.Entries;
    }
}
