using System.Text.Json;
using Microsoft.ML.OnnxRuntime;

namespace PseudoMaker.Models;

/// <summary>Prediction for one pre-tokenized word: original-text range, label and probability.</summary>
public sealed record WordPrediction(int Start, int End, string Label, float Score);

/// <summary>
/// Runs a BERT-style token-classification ONNX model on raw text (port of the Python
/// <c>onnx_tagger.OnnxTokenTagger</c>). Returns one prediction per word: label and score of the
/// word's first sub-token, range from the word's first sub-token start to its last sub-token end.
/// </summary>
/// <remarks>Thread-safe: <see cref="Tag"/> / <see cref="TagMany"/> may be called concurrently.</remarks>
public sealed class OnnxTokenTagger : IDisposable
{
    private readonly SessionOptions _options;
    private readonly InferenceSession _session;
    private readonly bool _hasAttentionMask, _hasTokenTypeIds;
    private readonly string _outputName;
    private readonly int _window, _stride, _clsId, _sepId, _padId;
    private readonly string[] _labels; // index = label id

    public OnnxTokenTagger(string modelDir, int window = 510, int stride = 128, int? batchSize = null)
    {
        if (window <= 0 || stride < 0 || stride >= window)
            throw new ArgumentException($"Need 0 <= stride < window (got window={window}, stride={stride})");
        _window = window;
        _stride = stride;

        Tokenizer = WordPieceTokenizer.FromFile(Path.Combine(modelDir, "tokenizer.json"));

        using (var cfg = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(modelDir, "config.json"))))
        {
            var root = cfg.RootElement;
            var id2label = new SortedDictionary<int, string>();
            foreach (var p in root.GetProperty("id2label").EnumerateObject())
                id2label[int.Parse(p.Name, System.Globalization.CultureInfo.InvariantCulture)] = p.Value.GetString()!;
            Id2Label = id2label;
            _labels = new string[id2label.Keys.Max() + 1];
            foreach (var (k, v) in id2label) _labels[k] = v;

            // Models with dynamic int8 quantization (our KB-BERT export) compute one activation
            // scale per call, so other rows in a batch shift results slightly. Run those one window
            // per call; weight-only quantized models (Rampart) batch exactly. As in Python, an
            // explicit config "batch_size" wins over this default.
            if (batchSize is null)
            {
                bool perCall = (root.TryGetProperty("quantization", out var q) && q.ValueKind == JsonValueKind.String && q.GetString() == "dynamic-int8")
                    || (root.TryGetProperty("source", out var src) && src.ValueKind == JsonValueKind.String
                        && src.GetString()!.StartsWith("KBLab", StringComparison.Ordinal));
                batchSize = root.TryGetProperty("batch_size", out var bs) && bs.ValueKind == JsonValueKind.Number ? bs.GetInt32() : perCall ? 1 : 16;
            }
            BatchSize = Math.Max(1, batchSize.Value);
        }

        _options = CreateSessionOptions();
        _session = new InferenceSession(Path.Combine(modelDir, "model.onnx"), _options);
        _hasAttentionMask = _session.InputMetadata.ContainsKey("attention_mask");
        _hasTokenTypeIds = _session.InputMetadata.ContainsKey("token_type_ids");
        _outputName = _session.OutputNames[0];

        _clsId = Tokenizer.TokenToId("[CLS]") ?? throw new InvalidDataException("tokenizer has no [CLS]");
        _sepId = Tokenizer.TokenToId("[SEP]") ?? throw new InvalidDataException("tokenizer has no [SEP]");
        _padId = Tokenizer.TokenToId("[PAD]") ?? 0;
    }

    public WordPieceTokenizer Tokenizer { get; }

    public IReadOnlyDictionary<int, string> Id2Label { get; }

    public int BatchSize { get; }

    /// <summary>CPU threads for the models: PSEUDO_MAKER_THREADS, else one per core up to eight.</summary>
    private static readonly int Threads =
        int.TryParse(Environment.GetEnvironmentVariable("PSEUDO_MAKER_THREADS"), out int t) && t > 0 ? t : Math.Min(8, Environment.ProcessorCount);

    /// <summary>
    /// Shared by all models and all documents, so that several users together never run more than
    /// <see cref="Threads"/> model calls at once.
    /// </summary>
    private static readonly TaskScheduler ModelCalls = new ConcurrentExclusiveSchedulerPair(TaskScheduler.Default, Threads).ConcurrentScheduler;

    /// <summary>
    /// One thread per call and several calls side by side: a paragraph is too short to split over
    /// threads, so this is several times faster than one call at a time with many threads.
    /// </summary>
    private static SessionOptions CreateSessionOptions()
    {
        var opts = new SessionOptions
        {
            LogSeverityLevel = OrtLoggingLevel.ORT_LOGGING_LEVEL_ERROR, // 3
            IntraOpNumThreads = 1,
        };
        return opts;
    }

    public IReadOnlyList<WordPrediction> Tag(string text) => TagMany([text])[0];

    /// <summary>
    /// Tag many texts with few model calls. Long texts are split into overlapping windows; all
    /// windows of all texts are sorted by length and run in padded batches, then mapped back.
    /// Each token keeps the prediction from the window where it sits furthest from an edge.
    /// </summary>
    public IReadOnlyList<IReadOnlyList<WordPrediction>> TagMany(IReadOnlyList<string> texts)
    {
        // Empty / whitespace-only texts produce no tokens and therefore no model call.
        var encs = new TokenEncoding?[texts.Count];
        for (int t = 0; t < texts.Count; t++)
            encs[t] = string.IsNullOrWhiteSpace(texts[t]) ? null : Tokenizer.Encode(texts[t]);

        var windows = new List<(int Text, int Start, int End)>();
        for (int t = 0; t < encs.Length; t++)
        {
            int n = encs[t]?.Ids.Length ?? 0, start = 0;
            while (n > 0)
            {
                int end = Math.Min(start + _window, n);
                windows.Add((t, start, end));
                if (end == n) break;
                start = end - _stride;
            }
        }

        int nLabels = _labels.Length;
        var probs = new float[encs.Length][];
        var margins = new int[encs.Length][];
        for (int t = 0; t < encs.Length; t++)
        {
            int n = encs[t]?.Ids.Length ?? 0;
            probs[t] = new float[n * nLabels];
            margins[t] = new int[n];
            Array.Fill(margins[t], -1);
        }

        // Stable sort by window length, like Python's sorted().
        var order = Enumerable.Range(0, windows.Count).OrderBy(k => windows[k].End - windows[k].Start).ToArray();
        var batches = order.Select(k => windows[k]).Chunk(BatchSize).ToArray();
        var results = new float[batches.Length][][];
        Parallel.For(0, batches.Length, new ParallelOptions { MaxDegreeOfParallelism = Threads, TaskScheduler = ModelCalls }, b =>
            results[b] = RunBatch(batches[b].Select(w => (ReadOnlyMemory<int>)encs[w.Text]!.Ids.AsMemory(w.Start, w.End - w.Start)).ToArray(), nLabels));

        // Merge in order: which window wins a tie must not depend on which call finished first.
        for (int b = 0; b < batches.Length; b++)
        {
            var chunk = batches[b];
            for (int r = 0; r < chunk.Length; r++)
            {
                var (t, s, e) = chunk[r];
                for (int i = s; i < e; i++)
                {
                    int margin = Math.Min(i - s, e - 1 - i);
                    if (margin > margins[t][i])
                    {
                        margins[t][i] = margin;
                        results[b][r].AsSpan((i - s) * nLabels, nLabels).CopyTo(probs[t].AsSpan(i * nLabels, nLabels));
                    }
                }
            }
        }

        var output = new IReadOnlyList<WordPrediction>[encs.Length];
        for (int t = 0; t < encs.Length; t++)
            output[t] = encs[t] is { Ids.Length: > 0 } enc ? ToWords(enc, probs[t], nLabels) : [];
        return output;
    }

    private List<WordPrediction> ToWords(TokenEncoding enc, float[] probs, int nLabels)
    {
        // A word ends where its last sub-token ends.
        var wordEnd = new Dictionary<int, int>();
        for (int i = 0; i < enc.WordIds.Length; i++)
            if (enc.WordIds[i] >= 0) wordEnd[enc.WordIds[i]] = enc.Offsets[i].End;

        var words = new List<WordPrediction>();
        var seen = new HashSet<int>();
        for (int i = 0; i < enc.WordIds.Length; i++)
        {
            int w = enc.WordIds[i];
            if (w < 0 || !seen.Add(w)) continue;
            var p = probs.AsSpan(i * nLabels, nLabels);
            int k = 0; // argmax, first maximum wins (numpy)
            for (int j = 1; j < p.Length; j++)
                if (p[j] > p[k]) k = j;
            words.Add(new WordPrediction(enc.Offsets[i].Start, wordEnd[w], _labels[k], p[k]));
        }
        return words;
    }

    /// <summary>Probabilities ([len * nLabels], row-major) for windows of sub-token ids without CLS/SEP, padded into one call.</summary>
    private float[][] RunBatch(ReadOnlyMemory<int>[] windows, int nLabels)
    {
        int rows = windows.Length;
        int width = windows.Max(w => w.Length) + 2;
        var ids = new long[rows * width];
        var mask = new long[rows * width];
        Array.Fill(ids, (long)_padId);
        for (int r = 0; r < rows; r++)
        {
            var w = windows[r].Span;
            int o = r * width;
            ids[o] = _clsId;
            for (int i = 0; i < w.Length; i++) ids[o + 1 + i] = w[i];
            ids[o + 1 + w.Length] = _sepId;
            Array.Fill(mask, 1L, o, w.Length + 2);
        }

        long[] shape = [rows, width];
        var names = new List<string> { "input_ids" };
        var values = new List<OrtValue> { OrtValue.CreateTensorValueFromMemory(ids, shape) };
        if (_hasAttentionMask) { names.Add("attention_mask"); values.Add(OrtValue.CreateTensorValueFromMemory(mask, shape)); }
        if (_hasTokenTypeIds) { names.Add("token_type_ids"); values.Add(OrtValue.CreateTensorValueFromMemory(new long[rows * width], shape)); }

        try
        {
            using var runOptions = new RunOptions();
            using var outputs = _session.Run(runOptions, names, values, [_outputName]);
            var logits = outputs[0].GetTensorDataAsSpan<float>();
            long[] outShape = outputs[0].GetTensorTypeAndShape().Shape;
            if (outShape.Length != 3 || outShape[0] != rows || outShape[1] != width || outShape[2] != nLabels)
                throw new InvalidDataException($"Unexpected logits shape [{string.Join(", ", outShape)}], expected [{rows}, {width}, {nLabels}]");

            var result = new float[rows][];
            for (int r = 0; r < rows; r++)
            {
                int len = windows[r].Length;
                var p = result[r] = new float[len * nLabels];
                for (int i = 0; i < len; i++)
                {
                    // Token i of the window is at position i + 1 (after CLS). Softmax in float32,
                    // exp(x - max) / sum, as numpy does.
                    var lg = logits.Slice(((r * width) + i + 1) * nLabels, nLabels);
                    var dst = p.AsSpan(i * nLabels, nLabels);
                    float max = lg[0];
                    for (int j = 1; j < nLabels; j++) max = Math.Max(max, lg[j]);
                    float sum = 0f;
                    for (int j = 0; j < nLabels; j++) sum += dst[j] = MathF.Exp(lg[j] - max);
                    for (int j = 0; j < nLabels; j++) dst[j] /= sum;
                }
            }
            return result;
        }
        finally
        {
            foreach (var v in values) v.Dispose();
        }
    }

    public void Dispose()
    {
        _session.Dispose();
        _options.Dispose();
    }
}
