using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using PseudoMaker.Core.Mapping;
using PseudoMaker.Core.Restore;
using PseudoMaker.Docx;

namespace PseudoMaker.Core.Orchestration;

/// <summary>Restore a text or Word file returned by an LLM, and write the audit log.</summary>
public static class RestoreService
{
    public const int AuditSchemaVersion = 2;

    static readonly HashSet<string> LinkTypes = ["EMAIL", "URL", "PHONE"];

    public static (byte[] Restored, RestoreReport Report) Restore(string fileName, byte[] content, IReadOnlyList<MappingRecord> entries, int fuzzyThreshold = 92)
    {
        if (!CleanSession.IsDocxName(fileName))
        {
            var (text, report) = Restorer.Restore(CleanSession.ReadText(content), entries, fuzzyThreshold);
            return (new UTF8Encoding(false).GetBytes(text), report);
        }

        using var doc = DocxDocument.Load(new MemoryStream(content, writable: false));
        var paragraphs = doc.Texts.Where(p => p.Text.Trim().Length > 0).ToList();
        var old = paragraphs.Select(p => p.Text).ToList();
        var (texts, full) = Restorer.RestoreAll(old, entries, fuzzyThreshold);
        // Replace only the changed pieces, so run formatting around each name survives.
        for (var i = 0; i < old.Count; i++)
            if (texts[i] != old[i]) paragraphs[i].ApplyReplacements(TextDiff.Replacements(old[i], texts[i]));
        // Links the cleaned file carried ("mailto:<fake>") point back to the real address.
        var pairs = entries.Where(e => LinkTypes.Contains(e.Type))
            .SelectMany(e => e.FakeAliases.Select(kv => (kv.Value, kv.Key)).Prepend((e.Fake, e.Original)))
            .Where(p => p.Item1.Length > 0).Distinct().ToList();
        if (pairs.Count > 0) doc.ReplaceInHyperlinkTargets(pairs);
        using var ms = new MemoryStream();
        doc.Save(ms);
        return (ms.ToArray(), full);
    }

    static readonly JsonSerializerOptions Json = new(MappingFile.Json);

    /// <summary>
    /// Audit log, schema v2: <c>not_found_in_input</c> lists entries whose fake never appears
    /// in the returned file — expected when the LLM shortened the text, not a failed restore.
    /// </summary>
    public static string AuditLog(RestoreReport report, string restoredDocument, string mappingFile)
    {
        var total = report.Exact.Sum(h => h.Count) + report.Fuzzy.Count;
        var payload = new JsonObject
        {
            ["version"] = AuditSchemaVersion,
            ["created_at"] = DateTimeOffset.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'+00:00'", System.Globalization.CultureInfo.InvariantCulture),
            ["restored_document"] = restoredDocument,
            ["mapping_used"] = mappingFile,
            ["summary"] = new JsonObject
            {
                ["exact_count"] = report.Exact.Count,
                ["fuzzy_count"] = report.Fuzzy.Count,
                ["not_found_in_input_count"] = report.Missing.Count,
                ["total_replacements"] = total,
            },
            ["exact"] = JsonSerializer.SerializeToNode(report.Exact, Json),
            ["fuzzy"] = JsonSerializer.SerializeToNode(report.Fuzzy, Json),
            ["not_found_in_input"] = JsonSerializer.SerializeToNode(report.Missing, Json),
        };
        return payload.ToJsonString(Json);
    }
}
