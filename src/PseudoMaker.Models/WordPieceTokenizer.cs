using System.Text;
using System.Text.Json;

namespace PseudoMaker.Models;

/// <summary>Tokens of one text, without special tokens.</summary>
public sealed class TokenEncoding
{
    public required int[] Ids { get; init; }

    /// <summary>[Start, End) of each token in the ORIGINAL text, in UTF-16 code units.</summary>
    public required (int Start, int End)[] Offsets { get; init; }

    /// <summary>Index of the pre-tokenized word each token came from; -1 = none.</summary>
    public required int[] WordIds { get; init; }
}

/// <summary>
/// Hugging Face BERT tokenizer (BertNormalizer + BertPreTokenizer + WordPiece) read from a
/// tokenizer.json, reproducing <c>tokenizers</c> 0.23 exactly: same ids, same offsets into the
/// original string, same word ids.
/// </summary>
/// <remarks>
/// Pipeline, as in HF:
/// <list type="number">
/// <item>Split the raw text on added tokens ([CLS], [MASK], …; case-sensitive, leftmost-longest).
///   Each match becomes one token and one word.</item>
/// <item>Normalize each remaining segment: clean_text → handle_chinese_chars → strip_accents
///   (NFD with canonical reordering, then drop Mn) → lowercase. Unicode data comes from
///   UnicodeTables.g.cs, probed from HF itself (see Unicode/generate_tables.py). Every normalized char remembers the original char it came from (HF's
///   "alignments"), so offsets survive deletions (control chars), insertions (CJK padding)
///   and expansions (NFD, İ → i̇).</item>
/// <item>Pre-tokenize: split on whitespace; every punctuation char is its own word.</item>
/// <item>WordPiece each word: greedy longest-match-first, "##" for continuations; a word over
///   max_input_chars_per_word code points, or with any unmatchable remainder, becomes one [UNK].</item>
/// </list>
/// </remarks>
public sealed class WordPieceTokenizer
{
    private readonly Dictionary<string, int> _vocab;
    private readonly Dictionary<string, int>.AlternateLookup<ReadOnlySpan<char>> _lookup;
    private readonly (string Content, int Id)[] _addedTokens; // longest first
    private readonly int _unkId;
    private readonly string _prefix;
    private readonly int _maxInputCharsPerWord;
    private readonly bool _cleanText, _handleChineseChars, _stripAccents, _lowercase;

    private WordPieceTokenizer(Dictionary<string, int> vocab, (string, int)[] addedTokens, string unkToken,
        string prefix, int maxInputCharsPerWord, bool cleanText, bool handleChineseChars, bool stripAccents, bool lowercase)
    {
        _vocab = vocab;
        _lookup = vocab.GetAlternateLookup<ReadOnlySpan<char>>();
        _addedTokens = addedTokens;
        _prefix = prefix;
        _maxInputCharsPerWord = maxInputCharsPerWord;
        _cleanText = cleanText;
        _handleChineseChars = handleChineseChars;
        _stripAccents = stripAccents;
        _lowercase = lowercase;
        _unkId = TokenToId(unkToken) ?? throw new InvalidDataException($"unk_token '{unkToken}' is not in the vocabulary");
    }

    public IReadOnlyDictionary<string, int> Vocab => _vocab;

    public int? TokenToId(string token)
    {
        if (_vocab.TryGetValue(token, out int id)) return id;
        foreach (var (content, addedId) in _addedTokens)
            if (content == token) return addedId;
        return null;
    }

    public static WordPieceTokenizer FromFile(string tokenizerJsonPath)
    {
        using var stream = File.OpenRead(tokenizerJsonPath);
        using var doc = JsonDocument.Parse(stream);
        var root = doc.RootElement;

        var model = root.GetProperty("model");
        if (model.TryGetProperty("type", out var mt) && mt.GetString() != "WordPiece")
            throw new NotSupportedException($"Only WordPiece models are supported, not {mt.GetString()}");
        var vocab = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var p in model.GetProperty("vocab").EnumerateObject()) vocab[p.Name] = p.Value.GetInt32();
        string unk = model.TryGetProperty("unk_token", out var u) ? u.GetString()! : "[UNK]";
        string prefix = model.TryGetProperty("continuing_subword_prefix", out var cp) ? cp.GetString()! : "##";
        int maxChars = model.TryGetProperty("max_input_chars_per_word", out var mc) ? mc.GetInt32() : 100;

        bool clean = false, chinese = false, strip = false, lower = false;
        if (root.TryGetProperty("normalizer", out var norm) && norm.ValueKind != JsonValueKind.Null)
        {
            if (norm.GetProperty("type").GetString() != "BertNormalizer")
                throw new NotSupportedException($"Only BertNormalizer is supported, not {norm.GetProperty("type").GetString()}");
            clean = Bool(norm, "clean_text", true);
            chinese = Bool(norm, "handle_chinese_chars", true);
            lower = Bool(norm, "lowercase", true);
            // HF: strip_accents = null means "same as lowercase".
            strip = norm.TryGetProperty("strip_accents", out var sa) && sa.ValueKind != JsonValueKind.Null ? sa.GetBoolean() : lower;
        }
        if (!root.TryGetProperty("pre_tokenizer", out var pre) || pre.ValueKind == JsonValueKind.Null
            || pre.GetProperty("type").GetString() != "BertPreTokenizer")
            throw new NotSupportedException("Only the BertPreTokenizer pre-tokenizer is supported");

        // Added tokens are matched in the raw text. All BERT tokens we use have normalized=false;
        // normalized=true tokens (matched after normalization in HF) are not supported.
        var added = new List<(string, int)>();
        if (root.TryGetProperty("added_tokens", out var at) && at.ValueKind == JsonValueKind.Array)
            foreach (var t in at.EnumerateArray())
            {
                if (Bool(t, "normalized", false) || Bool(t, "single_word", false) || Bool(t, "lstrip", false) || Bool(t, "rstrip", false))
                    throw new NotSupportedException("Added tokens with normalized/single_word/lstrip/rstrip are not supported");
                added.Add((t.GetProperty("content").GetString()!, t.GetProperty("id").GetInt32()));
            }
        var addedArr = added.Where(a => a.Item1.Length > 0).OrderByDescending(a => a.Item1.Length).ToArray();

        return new WordPieceTokenizer(vocab, addedArr, unk, prefix, maxChars, clean, chinese, strip, lower);

        static bool Bool(JsonElement e, string name, bool dflt) =>
            e.TryGetProperty(name, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : dflt;
    }

    public TokenEncoding Encode(string text)
    {
        var ids = new List<int>();
        var offsets = new List<(int, int)>();
        var wordIds = new List<int>();
        int word = 0;
        var buf = new NormalizedBuffer(text.Length);

        int segStart = 0, pos = 0;
        while (pos < text.Length)
        {
            var (len, id) = MatchAddedToken(text, pos);
            if (len == 0) { pos++; continue; }
            EncodeSegment(text, segStart, pos, buf, ids, offsets, wordIds, ref word);
            ids.Add(id); offsets.Add((pos, pos + len)); wordIds.Add(word++);
            pos += len;
            segStart = pos;
        }
        EncodeSegment(text, segStart, text.Length, buf, ids, offsets, wordIds, ref word);

        return new TokenEncoding { Ids = [.. ids], Offsets = [.. offsets], WordIds = [.. wordIds] };
    }

    private (int Length, int Id) MatchAddedToken(string text, int pos)
    {
        foreach (var (content, id) in _addedTokens) // longest first
            if (text[pos] == content[0] && text.AsSpan(pos).StartsWith(content, StringComparison.Ordinal))
                return (content.Length, id);
        return (0, 0);
    }

    private void EncodeSegment(string text, int start, int end, NormalizedBuffer buf,
        List<int> ids, List<(int, int)> offsets, List<int> wordIds, ref int word)
    {
        if (start >= end) return;
        Normalize(text, start, end, buf);

        // BertPreTokenizer: whitespace separates words, each punctuation char is a word on its own.
        int wordStart = -1, i = 0;
        while (i < buf.Length)
        {
            int cp = CodePointAt(buf.Chars, i, buf.Length, out int n);
            if (BertUnicode.IsWhitespace(cp) || BertUnicode.IsPunctuation(cp))
            {
                if (wordStart >= 0) WordPiece(buf, wordStart, i, ids, offsets, wordIds, word++);
                wordStart = -1;
                if (!BertUnicode.IsWhitespace(cp)) WordPiece(buf, i, i + n, ids, offsets, wordIds, word++);
            }
            else if (wordStart < 0) wordStart = i;
            i += n;
        }
        if (wordStart >= 0) WordPiece(buf, wordStart, buf.Length, ids, offsets, wordIds, word++);
    }

    /// <summary>BertNormalizer over text[start..end), keeping the original range of every output char.</summary>
    private void Normalize(string text, int start, int end, NormalizedBuffer buf)
    {
        buf.Clear();
        var items = buf.Items;
        items.Clear();

        // 1. clean_text and handle_chinese_chars, one original code point at a time.
        bool ascii = true;
        int i = start;
        while (i < end)
        {
            int origStart = i, cp;
            if (char.IsHighSurrogate(text[i]) && i + 1 < end && char.IsLowSurrogate(text[i + 1]))
            {
                cp = char.ConvertToUtf32(text[i], text[i + 1]);
                i += 2;
            }
            else
            {
                cp = text[i++];
                // A lone surrogate can't exist in a Rust string (Python refuses to encode it). Drop it.
                if (char.IsSurrogate((char)cp)) continue;
            }
            if (_cleanText)
            {
                if (cp == 0 || cp == 0xFFFD || BertUnicode.IsCleanRemoved(cp)) continue;
                if (BertUnicode.IsCleanToSpace(cp)) cp = ' ';
            }
            if (cp >= 0x80) ascii = false;
            if (_handleChineseChars && BertUnicode.IsChinese(cp))
            {
                // Padding spaces share the char's alignment; they only ever act as separators.
                items.Add(new(' ', origStart, i));
                items.Add(new(cp, origStart, i));
                items.Add(new(' ', origStart, i));
            }
            else items.Add(new(cp, origStart, i));
        }

        // 2. strip_accents: NFD, then drop non-spacing marks. ASCII never changes.
        if (_stripAccents && !ascii) StripAccents(items, buf.Scratch);

        // 3. lowercase (full mapping: one char may become several, all aligned to the source).
        foreach (var it in items)
        {
            string? lowered = _lowercase ? BertUnicode.Lower(it.Cp) : null;
            if (lowered is null) buf.AppendCodePoint(it.Cp, it.Start, it.End);
            else foreach (char c in lowered) buf.Append(c, it.Start, it.End);
        }
    }

    /// <summary>
    /// HF's strip_accents: <c>nfd()</c> then <c>filter(not Mn)</c>, with HF's alignment rules.
    /// </summary>
    /// <remarks>
    /// NFD decomposes each char and then canonically reorders runs of combining marks by
    /// combining class. HF tracks alignment with a per-char "change" that travels WITH the char
    /// when it is reordered: a char that replaces a source char (change 0) takes the next unused
    /// source char's range, an inserted one (extra chars of a decomposition, change +1) takes the
    /// range of the last source char used. So after reordering, a mark can end up aligned to a
    /// neighbouring original char (e.g. "\u276D\u035D\u1BAA": U+1BAA (class 9) moves before
    /// U+035D (class 234) and is aligned to U+035D's position). Removed marks simply vanish.
    /// </remarks>
    private static void StripAccents(List<NormItem> items, List<NormItem> scratch)
    {
        // Decompose. NormItem.Start = -1 marks an inserted char (change +1).
        scratch.Clear();
        foreach (var it in items)
        {
            string? d = BertUnicode.Decompose(it.Cp);
            if (d is null) { scratch.Add(new(it.Cp, 0, 0)); continue; }
            for (int k = 0, n; k < d.Length; k += n)
                scratch.Add(new(CodePointAt(d, k, d.Length, out n), k == 0 ? 0 : -1, 0));
        }

        // Canonical ordering: stable sort of every run of non-starters by combining class.
        for (int k = 1; k < scratch.Count; k++)
        {
            int cls = BertUnicode.CombiningClass(scratch[k].Cp);
            if (cls == 0) continue;
            var x = scratch[k];
            int j = k - 1;
            while (j >= 0 && BertUnicode.CombiningClass(scratch[j].Cp) > cls) { scratch[j + 1] = scratch[j]; j--; }
            scratch[j + 1] = x;
        }

        // Assign alignments by consuming source chars in order, then drop Mn.
        int src = 0, outCount = 0;
        for (int k = 0; k < scratch.Count; k++)
        {
            var x = scratch[k];
            var origin = x.Start == -1 ? items[src - 1] : items[src++];
            if (BertUnicode.IsNonSpacingMark(x.Cp)) continue;
            scratch[outCount++] = new(x.Cp, origin.Start, origin.End); // compacting in place: outCount <= k
        }
        items.Clear();
        for (int k = 0; k < outCount; k++) items.Add(scratch[k]);
    }

    /// <summary>WordPiece on normalized chars [start, end) of one pre-tokenized word.</summary>
    private void WordPiece(NormalizedBuffer buf, int start, int end,
        List<int> ids, List<(int, int)> offsets, List<int> wordIds, int word)
    {
        var chars = buf.Chars.AsSpan(0, buf.Length);
        int firstToken = ids.Count;

        // HF counts chars (code points), not UTF-16 units.
        bool tooLong = CountCodePoints(chars[start..end]) > _maxInputCharsPerWord;
        if (!tooLong)
        {
            // Continuation lookups need "##" + piece; build it in one scratch buffer.
            int maxLen = _prefix.Length + (end - start);
            Span<char> scratch = maxLen <= 256 ? stackalloc char[maxLen] : new char[maxLen];
            _prefix.AsSpan().CopyTo(scratch);

            int s = start;
            while (s < end)
            {
                int e = end, id = -1;
                while (s < e) // longest match first, shrinking one code point at a time
                {
                    var piece = chars[s..e];
                    scoped ReadOnlySpan<char> key = piece;
                    if (s > start)
                    {
                        piece.CopyTo(scratch[_prefix.Length..]);
                        key = scratch[..(_prefix.Length + piece.Length)];
                    }
                    if (_lookup.TryGetValue(key, out id)) break;
                    id = -1;
                    e -= e - 2 >= s && char.IsLowSurrogate(chars[e - 1]) && char.IsHighSurrogate(chars[e - 2]) ? 2 : 1;
                }
                if (id < 0)
                {
                    // Any unmatched remainder: the whole word becomes [UNK].
                    ids.RemoveRange(firstToken, ids.Count - firstToken);
                    offsets.RemoveRange(firstToken, offsets.Count - firstToken);
                    wordIds.RemoveRange(firstToken, wordIds.Count - firstToken);
                    tooLong = true;
                    break;
                }
                ids.Add(id);
                offsets.Add(buf.OriginalRange(s, e));
                wordIds.Add(word);
                s = e;
            }
        }
        if (tooLong)
        {
            ids.Add(_unkId);
            offsets.Add(buf.OriginalRange(start, end));
            wordIds.Add(word);
        }
    }

    private static int CodePointAt(ReadOnlySpan<char> s, int i, int length, out int n)
    {
        if (char.IsHighSurrogate(s[i]) && i + 1 < length && char.IsLowSurrogate(s[i + 1]))
        {
            n = 2;
            return char.ConvertToUtf32(s[i], s[i + 1]);
        }
        n = 1;
        return s[i];
    }

    private static int CountCodePoints(ReadOnlySpan<char> s)
    {
        int count = s.Length;
        for (int i = 0; i + 1 < s.Length; i++)
            if (char.IsHighSurrogate(s[i]) && char.IsLowSurrogate(s[i + 1])) { count--; i++; }
        return count;
    }

    /// <summary>A normalized code point and the original [Start, End) it is aligned to.</summary>
    private readonly record struct NormItem(int Cp, int Start, int End);

    /// <summary>Normalized text plus, per UTF-16 unit, the original [start, end) it came from.</summary>
    private sealed class NormalizedBuffer(int capacity)
    {
        /// <summary>Work lists for the normalizer stages (reused across segments).</summary>
        public readonly List<NormItem> Items = new(capacity), Scratch = [];

        public char[] Chars = new char[Math.Max(16, capacity)];
        private int[] _origStart = new int[Math.Max(16, capacity)];
        private int[] _origEnd = new int[Math.Max(16, capacity)];
        public int Length;

        public void Clear() => Length = 0;

        public void Append(char c, int origStart, int origEnd)
        {
            if (Length == Chars.Length)
            {
                Array.Resize(ref Chars, Length * 2);
                Array.Resize(ref _origStart, Length * 2);
                Array.Resize(ref _origEnd, Length * 2);
            }
            Chars[Length] = c;
            _origStart[Length] = origStart;
            _origEnd[Length] = origEnd;
            Length++;
        }

        public void AppendCodePoint(int cp, int origStart, int origEnd)
        {
            if (cp < 0x10000) Append((char)cp, origStart, origEnd);
            else
            {
                var r = new Rune(cp);
                Span<char> two = stackalloc char[2];
                r.EncodeToUtf16(two);
                Append(two[0], origStart, origEnd);
                Append(two[1], origStart, origEnd);
            }
        }

        /// <summary>HF's convert_offsets: start of the first char's source to end of the last char's source.</summary>
        public (int, int) OriginalRange(int start, int end) => (_origStart[start], _origEnd[end - 1]);
    }
}
