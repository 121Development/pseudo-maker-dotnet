using System.Text;
using System.Text.Json;
using PseudoMaker.Core.Detection;
using PseudoMaker.Core.Mapping;
using PseudoMaker.Core.Orchestration;
using PseudoMaker.Models;

namespace PseudoMaker.Tests.Core;

/// <summary>Clean → restore gives back the exact original, whatever fakes the random generator picks.</summary>
public class RoundTripTests
{
    static readonly Lazy<DetectionPipeline> Pipeline = new(() => new DetectionPipeline(new Remembering(new KbSwedishNerRecognizer()), new Remembering(new RampartRecognizer())));

    /// <summary>Runs the model once per document: the seeds only change the fakes, never what the model sees.</summary>
    sealed class Remembering(INerRecognizer inner) : INerRecognizer
    {
        readonly Dictionary<string, (List<List<Span>> Found, List<List<Candidate>> Rejected)> _seen = [];

        public List<List<Span>> FindMany(IReadOnlyList<string> texts, IReadOnlyList<List<Candidate>?> rejected)
        {
            lock (_seen)
            {
                var key = string.Join('\n', texts);
                if (!_seen.TryGetValue(key, out var answer))
                {
                    var noted = texts.Select(_ => new List<Candidate>()).ToList();
                    _seen[key] = answer = (inner.FindMany(texts, noted), noted);
                }
                for (var i = 0; i < texts.Count; i++) rejected[i]?.AddRange(answer.Rejected[i]);
                return [.. answer.Found.Select(f => f.ToList())];
            }
        }
    }

    public static TheoryData<string> Documents() => ["fake_cv_swedish_english.md", "ner_gold.jsonl", "ner_heldout2.jsonl"];

    static string Text(string name)
    {
        var raw = File.ReadAllText(TestPaths.Data(name));
        return name.EndsWith(".jsonl")
            ? string.Join("\n", raw.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => JsonDocument.Parse(l).RootElement.GetProperty("text").GetString())) + "\n"
            : raw;
    }

    [Theory]
    [MemberData(nameof(Documents))]
    public void RestoresExactlyForManySeeds(string name)
    {
        if (!ModelLocator.Available(ModelLocator.KbNer) || !ModelLocator.Available(ModelLocator.Rampart)) Assert.Skip("models not installed");
        var original = Text(name).Replace("\r\n", "\n");
        var failures = new List<string>();
        for (var seed = 1; seed <= 25; seed++)
        {
            using var session = CleanSession.Preview(name.Replace(".jsonl", ".txt"), Encoding.UTF8.GetBytes(original), Pipeline.Value, seed);
            var (cleaned, mapping) = session.Finalize();
            var entries = MappingFile.Parse(mapping);
            var cleanedText = Encoding.UTF8.GetString(cleaned);
            var leaks = entries.Where(e => e.Type is not ("DATE" or "AGE") && System.Text.RegularExpressions.Regex.IsMatch(cleanedText, @"(?<![\p{L}\p{N}_])" + System.Text.RegularExpressions.Regex.Escape(e.Original) + @"(?![\p{L}\p{N}_])")).Select(e => e.Original).ToList();
            var (restored, _) = RestoreService.Restore("x.txt", cleaned, entries);
            var restoredText = Encoding.UTF8.GetString(restored);
            if (restoredText != original)
            {
                var a = original.Split('\n'); var b = restoredText.Split('\n');
                var i = Enumerable.Range(0, Math.Min(a.Length, b.Length)).FirstOrDefault(k => a[k] != b[k]);
                failures.Add($"seed {seed}: line {i}\n  original: {a.ElementAtOrDefault(i)}\n  restored: {b.ElementAtOrDefault(i)}\n  cleaned:  {cleanedText.Split('\n').ElementAtOrDefault(i)}");
            }
            if (leaks.Count > 0) failures.Add($"seed {seed}: real values in cleaned text: {string.Join(", ", leaks)}");
        }
        Assert.True(failures.Count == 0, string.Join("\n", failures.Take(10)) + $"\n({failures.Count} failures)");
    }
}
