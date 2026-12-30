using System.Text.RegularExpressions;
using PseudoMaker.Core.Swedish;
using PseudoMaker.Core.Text;

namespace PseudoMaker.Core.Substitution;

/// <summary>One real value and its fake, plus the other spellings of it seen in the document.</summary>
public sealed class MappingEntry
{
    public required string Id { get; init; }
    public required string Type { get; init; }
    public required string Original { get; init; }
    public required string Fake { get; set; }
    public SortedSet<string> Aliases { get; } = new(StringComparer.Ordinal);
    /// <summary>Original-side alias → fake-side rendering ("Karin" → "Eva"), so restore can map it back.</summary>
    public Dictionary<string, string> FakeAliases { get; set; } = [];
    public int Occurrences { get; set; }
    /// <summary>Genitive alias → base alias ("Annas" → "Anna"). Not persisted.</summary>
    public Dictionary<string, string> GenitiveOf { get; } = [];
}

/// <summary>Owns the (type, normalized original) → entry table for one document.</summary>
public sealed class Mapper
{
    /// <summary>Types whose values are words and take Swedish genitive -s.</summary>
    public static readonly HashSet<string> GenitiveTypes = ["PERSON", "COMPANY", "CITY", "STREET"];
    static readonly HashSet<string> AliasTypes = ["PERSON", "COMPANY"];

    static readonly HashSet<string> NotReserved =
        ["ab", "hb", "kb", "(publ)", "aktiebolag", "ltd", "inc", "llc", "plc", "gmbh", "ag", "och", "and", "&", "i", "på", "of"];

    readonly Rng _rng;
    // Insertion-ordered, like a Python dict: alias lookups pick "the first" match.
    readonly OrderedDictionary<(string, string), MappingEntry> _byKey = new();
    readonly HashSet<string> _usedFakes = [];
    // Word parts of every fake in use, so a new fake never reuses one.
    readonly HashSet<string> _usedFakeParts = [];
    // Real values (and name parts) in the document; a fake must never equal one.
    readonly HashSet<string> _reserved = [];
    // Numbers in the document: a fake number must not equal one that stays in the text.
    readonly HashSet<string> _documentNumbers = [];
    // Fake phones and cards in use, whatever the format: two people must not get the same number.
    readonly HashSet<string> _usedNumbers = [];
    int _nextId = 1;

    public Mapper(int? seed = null) => _rng = new Rng(seed);

    static readonly Regex Ws = Rx.Py(@"\s+");
    static readonly Regex PartSep = Rx.Py(@"[\s\-]+");
    static readonly Regex Publ = Rx.Py(@"\s*\(publ\)\s*$", RegexOptions.IgnoreCase);

    public static string Normalize(string value) => Py.Lower(string.Join(" ", Py.Split(value)));

    /// <summary>'Volvo AB (publ)' and 'Volvo AB' are the same company.</summary>
    static string CompanyCore(string value) => Normalize(Publ.Replace(value, ""));

    /// <summary>True if <paramref name="shortName"/> keeps the first and last part of <paramref name="full"/> and drops some in between.</summary>
    static bool IsSubName(string[] shortName, string[] full)
    {
        if (!(shortName.Length >= 2 && shortName.Length < full.Length) || shortName[0] != full[0] || shortName[^1] != full[^1]) return false;
        var k = 0;
        foreach (var tok in shortName)
        {
            while (k < full.Length && full[k] != tok) k++;
            if (k == full.Length) return false;
            k++;
        }
        return true;
    }

    /// <summary>Lookup key. Phones are keyed by number, so every format of one number shares an entry.</summary>
    static (string, string) Key(string type, string value) => type == "PHONE" ? (type, Sv.PhoneKey(value)) : (type, Normalize(value));

    /// <summary>Name parts split on whitespace and hyphens: 'Anna-Karin Lindqvist' → [anna, karin, lindqvist].</summary>
    static string[] Parts(string value) => PartSep.Split(Py.Lower(value)).Where(p => p.Length > 0).ToArray();

    string NewId() => $"ent_{_nextId++:D4}";

    /// <summary>Meaningful word parts of a value (no legal suffixes, particles or short bits).</summary>
    static IEnumerable<string> NameParts(string value) =>
        PartSep.Split(Py.Lower(value)).Where(p => p.Length >= 3 && Py.IsAlpha(p) && !NotReserved.Contains(p) && !Sv.NameParticles.Contains(p));

    void RegisterFake(string fake)
    {
        _usedFakes.Add(fake);
        _usedFakeParts.UnionWith(NameParts(fake));
    }

    /// <summary>Register every real value of the document (and its name parts) before mapping starts.</summary>
    public void Reserve(IEnumerable<string> originals)
    {
        foreach (var o in originals)
        {
            _reserved.Add(Py.Lower(o));
            foreach (var p in NameParts(o))
            {
                _reserved.Add(p);
                // "Saga Lindqvists" is the only mention: "lindqvist" is real too.
                if (Sv.StripGenitive(p) is { Length: >= 3 } b) _reserved.Add(b);
            }
        }
    }

    static readonly Regex WordRx = Rx.Py(@"\w+");
    static readonly Regex NumberRx = Rx.Py(@"\d(?:[\s\-./]?\d)*");

    static string NumberKey(string type, string fake) =>
        type switch { "PHONE" => Sv.PhoneKey(fake), "CREDIT_CARD" or "PERSONNUMMER" => DigitsOf(fake), _ => fake };

    static string DigitsOf(string s) => string.Concat(s.Where(char.IsDigit));

    /// <summary>True if a fake number (or a mostly numeric code) reads like one that is in the document.</summary>
    bool IsDocumentNumber(string fake)
    {
        var digits = DigitsOf(fake);
        return digits.Length >= 3 && _documentNumbers.Contains(digits) || _documentNumbers.Contains(fake);
    }

    /// <summary>
    /// Every word of the document is off limits as a fake or fake part: a fake first name
    /// "Inga" or "Mina" would make restore turn the ordinary words "Inga"/"Mina" into a name.
    /// </summary>
    public void ReserveWords(IEnumerable<string> texts)
    {
        foreach (var t in texts)
        {
            foreach (Match m in NumberRx.Matches(t))
            {
                _documentNumbers.Add(DigitsOf(m.Value));
                foreach (var part in WordRx.Matches(m.Value).Select(p => p.Value)) _documentNumbers.Add(part);
            }
            foreach (Match m in WordRx.Matches(t))
            {
                var w = Py.Lower(m.Value);
                if (w.Length >= 2 && Py.IsAlpha(w) && !NotReserved.Contains(w) && !Sv.NameParticles.Contains(w)) _reserved.Add(w);
            }
        }
    }

    static string LastToken(string s) => Py.Split(s) is { Length: > 0 } t ? Py.Lower(t[^1]) : "";

    bool Collides(string candidate, string original, string type)
    {
        if (candidate == original || _usedFakes.Contains(candidate)) return true;
        if (NameParts(candidate).Any(_usedFakeParts.Contains)) return true;
        var c = Py.Lower(candidate);
        if (_reserved.Contains(c)) return true;
        if (PartSep.Split(c).Where(p => p.Length > 0).Any(_reserved.Contains)) return true;
        if (type == "PERSON" && Py.Split(candidate).Length >= 2)
        {
            // Unrelated people must not share a fake surname: the LLM would read them as family.
            var fakeLast = LastToken(candidate);
            var origLast = LastToken(original);
            foreach (var ((t, _), e) in _byKey)
                if (t == "PERSON" && Py.Split(e.Fake).Length >= 2 && LastToken(e.Fake) == fakeLast && LastToken(e.Original) != origLast)
                    return true;
        }
        return false;
    }

    string UniqueFake(string type, string original, NameHint? hint)
    {
        var candidate = "";
        for (var i = 0; i < 50; i++)
        {
            candidate = Fakes.Generate(type, original, _rng, hint, reserved: i < 35);
            var bad = GenitiveTypes.Contains(type)
                ? Collides(candidate, original, type)
                : _usedFakes.Contains(candidate) || _usedNumbers.Contains(NumberKey(type, candidate)) || candidate == original || (i < 40 && type is not ("DATE" or "AGE") && IsDocumentNumber(candidate));
            if (!bad) { RegisterFake(candidate); _usedNumbers.Add(NumberKey(type, candidate)); return candidate; }
        }
        if (GenitiveTypes.Contains(type))
        {
            // Relax: may share a word with another fake, never a real value or an identical fake.
            for (var i = 0; i < 50; i++)
            {
                candidate = Fakes.Generate(type, original, _rng, hint);
                if (candidate != original && !_usedFakes.Contains(candidate) && !_reserved.Contains(Py.Lower(candidate))
                    && !NameParts(candidate).Any(_reserved.Contains))
                {
                    RegisterFake(candidate);
                    return candidate;
                }
            }
        }
        candidate = $"{candidate}_{_rng.RandInt(1000, 9999)}";   // last resort
        RegisterFake(candidate);
        return candidate;
    }

    /// <summary>The entry for <paramref name="text"/>, or the unique entry it is a short form of.</summary>
    MappingEntry? FindExisting(string type, string text)
    {
        if (_byKey.TryGetValue((type, Normalize(text)), out var entry)) return entry;
        if (type == "COMPANY")
        {
            var core = CompanyCore(text);
            foreach (var ((t, _), e) in _byKey)
                if (t == "COMPANY" && CompanyCore(e.Original) == core) return e;
        }
        var words = Py.Split(text);
        if (type == "PERSON" && words.Length >= 2)
        {
            // "Emilia Lind" is "Emilia Åström Lind" without the middle name.
            var toks = words.Select(Py.Lower).ToArray();
            var matches = _byKey.Where(kv => kv.Key.Item1 == "PERSON" && IsSubName(toks, Py.Split(kv.Value.Original).Select(Py.Lower).ToArray()))
                .Select(kv => kv.Value).Distinct().ToList();
            if (matches.Count == 1) return matches[0];
        }
        if (AliasTypes.Contains(type) && words.Length == 1)
        {
            var want = Py.Lower(text);
            var cands = _byKey.Where(kv => kv.Key.Item1 == type && (Parts(kv.Value.Original).Contains(want) || Py.Split(Normalize(kv.Value.Original)).Contains(want)))
                .Select(kv => kv.Value).Distinct().ToList();
            if (cands.Count == 1) return cands[0];
        }
        return null;
    }

    MappingEntry AttachAlias(MappingEntry entry, string alias, (string, string) key)
    {
        entry.Aliases.Add(alias);
        entry.FakeAliases[alias] = FakeForAlias(entry, alias);
        entry.Occurrences++;
        _byKey[key] = entry;
        return entry;
    }

    static readonly Regex NonAlnum = Rx.Py("[^a-z0-9]+");

    /// <summary>(original, fake) of the PERSON whose name the email local part / URL path is built from.</summary>
    NameHint? EmailNameHint(string email)
    {
        var at = email.IndexOf('@');
        var local = Py.Lower(Sv.AsciiFold(at >= 0 ? email[..at] : email));
        var localParts = NonAlnum.Split(local).Where(p => p.Length > 0).ToHashSet();
        (int Hits, MappingEntry E)? best = null;
        foreach (var ((t, _), e) in _byKey)
        {
            if (t != "PERSON") continue;
            var hits = Parts(e.Original).Where(p => !Sv.NameParticles.Contains(p)).Select(Sv.AsciiFold).Count(localParts.Contains);
            if (hits >= 2 || (hits == 1 && localParts.Count == 1))
                if (best is null || hits > best.Value.Hits) best = (hits, e);
        }
        return best is { } b ? new NameHint(b.E.Original, b.E.Fake) : null;
    }

    /// <summary>
    /// The entry for this (type, original), created on first sight. A single name part or a
    /// shorter form reuses the unique entry it belongs to; a genitive ("Annas") reuses its
    /// base form's entry and gets a genitive fake; a new person with a known surname
    /// shares that family's fake surname.
    /// </summary>
    public MappingEntry Map(string type, string original)
    {
        var key = Key(type, original);
        if (_byKey.TryGetValue(key, out var found))
        {
            found.Occurrences++;
            if (original != found.Original && !found.Aliases.Contains(original))
            {
                // Same value in another casing ("BLÅVAL" vs "Blåval"): matching-case fake.
                var rendered = FakeForAlias(found, original);
                if (rendered != found.Fake)
                {
                    found.Aliases.Add(original);
                    found.FakeAliases[original] = rendered;
                }
            }
            return found;
        }

        // A short form joins the full name's entry, unless its fake would be the full fake
        // itself ("Exempelgrannar" of "Föreningen Exempelgrannar" → "Franzén"): restore could then
        // not tell the two apart. It gets an entry of its own instead.
        if (AliasTypes.Contains(type) && FindExisting(type, original) is { } existing
            && (FakeForAlias(existing, original) != existing.Fake || Normalize(original) == Normalize(existing.Original)))
            return AttachAlias(existing, original, key);

        if (GenitiveTypes.Contains(type) && Sv.StripGenitive(original) is { } bas)
        {
            var baseEntry = FindExisting(type, bas);
            if (baseEntry is null && type == "PERSON" && !Sv.IsKnownName(Py.Split(original)[^1]) && Sv.IsKnownName(Py.Split(bas)[^1]))
            {
                // "Annas" seen before any "Anna": create the base entry.
                baseEntry = Map(type, bas);
                baseEntry.Occurrences--;
            }
            if (baseEntry is not null)
            {
                baseEntry.GenitiveOf[original] = bas;
                return AttachAlias(baseEntry, original, key);
            }
        }

        if (type == "PERSON" && Py.Split(original).Length >= 2 && SameSurname(original) is { } relative)
            return NewRelative(original, key, relative);

        NameHint? hint = null;
        if (type is "EMAIL" or "URL")
        {
            var target = type == "EMAIL" ? original : AfterScheme(original);
            hint = EmailNameHint(target);
        }
        var entry = new MappingEntry
        {
            Id = NewId(), Type = type, Original = original, Fake = UniqueFake(type, original, hint), Occurrences = 1,
        };
        _byKey[key] = entry;
        return entry;
    }

    /// <summary>
    /// After a person was added by hand: their name may be part of links that were mapped
    /// before the name was known ("…/personal/anna-lindqvist").
    /// </summary>
    public void RefreshUrls()
    {
        foreach (var e in AllEntries().Where(e => e.Type == "URL"))
            if (EmailNameHint(AfterScheme(e.Original)) is { } h && Fakes.ReplaceNameParts(e.Fake, h.Original, h.Fake) is { } fake)
            {
                _usedFakes.Remove(e.Fake);
                e.Fake = fake;
                RegisterFake(fake);
            }
    }

    /// <summary>Python: original.split("://", 1)[-1].split("/", 1)[-1] (the path, or the host if none).</summary>
    static string AfterScheme(string url)
    {
        var i = url.IndexOf("://", StringComparison.Ordinal);
        var rest = i >= 0 ? url[(i + 3)..] : url;
        var j = rest.IndexOf('/');
        return j >= 0 ? rest[(j + 1)..] : rest;
    }

    /// <summary>An existing multi-part PERSON with the same surname (family member).</summary>
    MappingEntry? SameSurname(string original)
    {
        var last = LastToken(original);
        foreach (var ((t, _), e) in _byKey)
            if (t == "PERSON" && Py.Split(e.Original).Length >= 2 && LastToken(e.Original) == last) return e;
        return null;
    }

    /// <summary>New person sharing <paramref name="relative"/>'s fake surname ('Fatima Al-Hassan' next to 'Mohammed Al-Hassan').</summary>
    MappingEntry NewRelative(string original, (string, string) key, MappingEntry relative)
    {
        var toks = Py.Split(original);
        var fakeLast = Sv.MatchCase(toks[^1], Py.Split(relative.Fake)[^1]);
        var candidate = "";
        for (var i = 0; i < 50; i++)
        {
            var gen = Py.Split(Fakes.Person(string.Join(" ", toks[..^1]) + " X", _rng));
            var head = gen[..^1];
            candidate = Sv.MatchCase(original, string.Join(" ", [.. head, fakeLast]));
            if (!_usedFakes.Contains(candidate) && !PartSep.Split(Py.Lower(string.Join(" ", head))).Where(p => p.Length > 0).Any(_reserved.Contains))
                break;
        }
        RegisterFake(candidate);
        var entry = new MappingEntry { Id = NewId(), Type = "PERSON", Original = original, Fake = candidate, Occurrences = 1 };
        _byKey[key] = entry;
        return entry;
    }

    /// <summary>
    /// The fake-side rendering of an alias: 'Anna' (of 'Anna-Karin Lindqvist' → 'Eva-Lena Berg')
    /// → 'Eva'; 'Lindqvist' → 'Berg'; 'Annas' → 'Evas'.
    /// </summary>
    public string FakeForAlias(MappingEntry entry, string alias)
    {
        if (Normalize(alias) == Normalize(entry.Original))
            return alias == entry.Original ? entry.Fake : Sv.MatchCase(alias, entry.Fake);
        if (entry.GenitiveOf.TryGetValue(alias, out var bas)) return Sv.Genitive(FakeForAlias(entry, bas));
        if (entry.Type == "PHONE") return Sv.RenderPhone(alias, Sv.PhoneKey(entry.Fake)) ?? entry.Fake;
        var aliasToks = Py.Split(alias);
        if (entry.Type == "PERSON" && aliasToks.Length >= 2)
        {
            var o = Py.Split(entry.Original);
            var f = Py.Split(entry.Fake);
            if (o.Length == f.Length)
            {
                var byTok = new Dictionary<string, string>();
                for (var i = 0; i < o.Length; i++) byTok[Py.Lower(o[i])] = f[i];
                var rendered = aliasToks.Select(t => byTok.GetValueOrDefault(Py.Lower(t))).ToArray();
                if (rendered.All(x => !string.IsNullOrEmpty(x))) return Sv.MatchCase(alias, string.Join(" ", rendered));
            }
        }
        if (entry.Type == "COMPANY" && CompanyCore(alias) == CompanyCore(entry.Original))
        {
            var fakeCore = Publ.Replace(entry.Fake, "");
            return Publ.IsMatch(alias) ? fakeCore + alias[Publ.Replace(alias, "").Length..] : fakeCore;
        }
        if (AliasTypes.Contains(entry.Type) && aliasToks.Length == 1)
        {
            var origTokens = Py.Split(entry.Original);
            var fakeTokens = Py.Split(entry.Fake);
            var want = Py.Lower(alias);
            for (var i = 0; i < origTokens.Length && i < fakeTokens.Length; i++)
            {
                var tok = origTokens[i];
                if (Py.Lower(tok) == want) return Sv.MatchCase(alias, fakeTokens[i]);
                var sub = Py.Lower(tok).Split('-');
                var j = Array.IndexOf(sub, want);
                if (j >= 0)
                {
                    var fakeSub = fakeTokens[i].Split('-');
                    return Sv.MatchCase(alias, fakeSub.Length == sub.Length ? fakeSub[j] : fakeTokens[i]);
                }
            }
            if (entry.Type == "PERSON" && fakeTokens.Length > 0) return fakeTokens[0];
        }
        return entry.Fake;
    }

    public MappingEntry GetEntry(string id) =>
        _byKey.Values.FirstOrDefault(e => e.Id == id) ?? throw new KeyNotFoundException($"unknown entity_id: {id}");

    /// <summary>Replace an entry's fake with a user-supplied value and re-derive its alias renderings.</summary>
    public void OverrideFake(string id, string newFake)
    {
        newFake = Py.Strip(newFake ?? "");
        if (newFake.Length == 0) throw new ArgumentException("new fake must be a non-empty string");
        var entry = GetEntry(id);
        _usedFakes.Remove(entry.Fake);
        entry.Fake = newFake;
        RegisterFake(newFake);
        if (entry.Aliases.Count > 0)
            entry.FakeAliases = entry.Aliases.ToDictionary(a => a, a => FakeForAlias(entry, a));
    }

    public List<MappingEntry> AllEntries() => [.. _byKey.Values.Distinct()];
}
