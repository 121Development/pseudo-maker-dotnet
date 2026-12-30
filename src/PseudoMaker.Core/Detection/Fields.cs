using System.Text.RegularExpressions;
using PseudoMaker.Core.Detection.Recognizers;
using PseudoMaker.Core.Swedish;
using PseudoMaker.Core.Text;

namespace PseudoMaker.Core.Detection;

/// <summary>A form field's value inside a text, and the label that says what it is ("Colour" for "Denim Blue").</summary>
public sealed record Field(int Start, int End, string Label);

/// <summary>
/// What the label next to a value says about it. In a form the value stands alone, so neither the models
/// nor the cue-word rules see what "40718" or "Denim Blue" is; the row's label does. Fields are Markdown
/// table rows, "Label: value" lines and Word table cells (whose labels the caller passes in).
/// </summary>
public static class Fields
{
    const int LongestRow = 2000;

    /// <summary>"|---|:---:|", the line under a table's header.</summary>
    static bool IsSeparator(string s) =>
        s.Length <= LongestRow && s.Contains('|') && s.Contains("--", StringComparison.Ordinal) && s.All(c => c is ' ' or '\t' or '|' or ':' or '-');

    static readonly Regex LabelLine = Rx.PyAnchored(@"[ \t]*(?:[-*+•][ \t]+)?(?:\*\*|__)?(\p{L}[\p{L}\d .,/()'’&\-]{1,40}?)(?:\*\*|__)?[ \t]*:(?:\*\*|__)?[ \t]+(?=\S)");

    /// <summary>All cells of a row, also empty ones: they keep the others under their own header.</summary>
    static List<(int Start, int End)> Cells(string row)
    {
        int from = 0, end = row.Length;
        while (from < end && char.IsWhiteSpace(row[from])) from++;
        while (end > from && char.IsWhiteSpace(row[end - 1])) end--;
        if (from < end && row[from] == '|') from++;
        if (end > from && row[end - 1] == '|' && (end < 2 || row[end - 2] != '\\')) end--;
        var outp = new List<(int, int)>();
        for (int i = from, start = from; i <= end; i++)
            if (i == end || (row[i] == '|' && (i == 0 || row[i - 1] != '\\')))
            {
                outp.Add(Trim(row, start, i));
                start = i + 1;
            }
        return outp;
    }

    static (int, int) Trim(string s, int a, int b)
    {
        while (a < b && (char.IsWhiteSpace(s[a]) || s[a] is '*' or '_' or '`')) a++;
        while (b > a && (char.IsWhiteSpace(s[b - 1]) || s[b - 1] is '*' or '_' or '`')) b--;
        return (a, b);
    }

    /// <summary>
    /// The fields of every text. <paramref name="labels"/>: labels known from outside the text, for a Word table cell.
    /// A two-column table has its labels in the first column, a wider one in the header row.
    /// </summary>
    public static List<List<Field>> Of(IReadOnlyList<string> texts, IReadOnlyList<string?>? labels = null)
    {
        var outp = new List<List<Field>>(texts.Count);
        string[]? header = null;
        for (var i = 0; i < texts.Count; i++)
        {
            var text = texts[i];
            var fields = new List<Field>();
            outp.Add(fields);
            if (labels?[i] is { Length: > 0 } label)
            {
                var (a, b) = Trim(text, 0, text.Length);
                fields.Add(new Field(a, b, label));
                continue;
            }
            // Very long lines are never forms.
            if (text.Length > LongestRow) { header = null; continue; }
            if (text.Contains('|'))
            {
                if (IsSeparator(text)) continue;
                var cells = Cells(text);
                if (i + 1 < texts.Count && IsSeparator(texts[i + 1]))
                {
                    header = [.. cells.Select(c => text[c.Start..c.End])];
                    continue;
                }
                if (cells.Count == 2) fields.Add(new Field(cells[1].Start, cells[1].End, text[cells[0].Start..cells[0].End]));
                else if (header is not null)
                    for (var c = 0; c < Math.Min(cells.Count, header.Length); c++)
                        fields.Add(new Field(cells[c].Start, cells[c].End, header[c]));
                continue;
            }
            header = null;
            var m = LabelLine.Match(text);
            if (!m.Success) continue;
            var (s, e) = Trim(text, m.Index + m.Length, text.Length);
            fields.Add(new Field(s, e, m.Groups[1].Value));
        }
        return outp;
    }

    // --- What a label means -------------------------------------------------

    static readonly Regex NumberLabel = Rx.Py(
        @"(?i)(?:nummer|numret|\bnr|\bno|\bnum|number|#|\bids?|[\- ]id|\bref(?:erence|erens)?|referens|\bcode|kod|\bserial|serienr|identification|identity|beteckning|identifier|märkning|marking|ärende|beställning|order|\bcase|ticket|\bclaim|faktura|invoice|offert|quotation)\.?(?:\s*\(.*\)|\s(?:hos|för|på|i|of|for|at|with|from|från)\s.*)?$");
    static readonly Regex NotAnId = Rx.Py(
        @"(?i)\b(?:tele|mobil|phone|contact|kontakt|call|ring|jour|support|direct|direkt|växel|fax|version|model|sid|page|rum|room|floor|section|kapitel|chapter|postal|post|zip|quantity|colou?r|färg|dress|error|part|articles?|artikel|line|rad|vat rate|house|hus)");
    static readonly Regex UserLabel = Rx.Py(@"(?i)\b(?:user(?:[\s\-]?(?:name|id))?|login|användar(?:e|namn|-?id)|inloggning(?:snamn)?)$");
    static readonly Regex AccountName = Rx.PyFull(@"(?i)(?:account name|account|konto(?:namn)?|profile|profil|alias|handle)");
    static readonly Regex IdValue = Rx.PyFull(@"(?=.*\d)(?:[A-ZÅÄÖ0-9][A-ZÅÄÖ0-9\-\u2010-\u2015/_.:#]*)(?:[ \u00a0][A-ZÅÄÖ0-9][A-ZÅÄÖ0-9\-\u2010-\u2015/_.:]*){0,5}");
    static readonly Regex UserValue = Rx.PyFull(@"(?=.*\p{L})[\w.\-@\\]{3,40}");

    // "Colour: Denim Blue": never a person, company or place, even though "Matt White" could be one.
    static readonly Regex Colour = Rx.Py(@"(?i)(?:colou?r|färg|kulör|\bfinish|\bpaint|\black(?:ering)?)(?:\s*\(.*\))?$");
    // "Nationality: British". The label must end there: "Language teacher" is a person.
    static readonly Regex Descriptive = Rx.Py(
        @"(?i)\b(?:nationality|nationalitet|citizenship|medborgarskap|languages?|språk|fuel(?: type)?|bränsle|drivmedel|body type|karosseri|upholstery|klädsel|interior|gearbox|växellåda|relation(?:ship)?|släktskap)(?:\s*\(.*\))?$");
    // "Make and model: Crescent Elina": a brand perhaps, but no person or place.
    static readonly Regex Model = Rx.Py(@"(?i)(?:\bmodel\b|modell|fabrikat|\bbuilder and\b)");
    // May also hold a person: "Make" is Swedish for husband.
    static readonly Regex Product = Rx.Py(@"(?i)\b(?:make|märke|brand|builder|vehicle|fordon|product|produkt|item|artikel|trade-in|inbyte)\b");
    // "Vehicle location", "Item owner"
    static readonly Regex AboutPeopleOrPlaces = Rx.Py(@"(?i)(?:locat|address|adress|place|plats|\bort\b|\bcity|town|owner|ägare|contact|kontakt|\bname\b|\bnamn|driver|förare|user|användare|\bby\b|\bav\b|manager|ansvarig|teacher|lärare)");
    static readonly HashSet<string> Kin = ["bror", "syster", "mor", "far", "mamma", "pappa", "son", "dotter", "maka", "make", "sambo", "granne", "brother", "sister", "mother", "father", "daughter", "wife", "husband", "spouse", "parent", "neighbour"];
    static readonly HashSet<string> Rooms = ["hall", "kök", "badrum", "vardagsrum", "sovrum", "balkong", "kitchen", "bathroom", "bedroom", "hallway"];
    static readonly Regex AddressLabel = Rx.Py(@"(?i)(?:address?\b|adress(?:en)?\b|\bpremises\b|\bproperty\b|\bregistered office\b|\blocation\b|\bbostad\b|\blokal\b|\bbesöks)");
    static readonly Regex EmailLabel = Rx.Py(@"(?i)(?:e-?mail|e-?post|\bweb|\bip\b)");
    static readonly Regex StreetValue = Rx.PyAnchored(@"((?:\p{Lu}[\p{L}'’.\-]*[ \t]+){1,4}\d{1,4}(?:[ \t]?[A-Za-z])?)(?=[ \t]*(?:,|;|$|\|))");
    static readonly Regex AgeLabel = Rx.PyAnchored(@"(?i)(?:age|ålder)(?![\p{L}\-])");
    static readonly Regex AgeValue = Rx.PyFull(@"(\d{1,3})(?:\s*(?:år|years?(?:\s+old)?))?");

    static readonly Regex Passport = Rx.Py(@"(?i)\bpass(?:port|\b|nummer|nr)");
    static readonly Regex Case = Rx.Py(@"(?i)(?:\bcase\b|ärende|diarie|\bmål)");
    static readonly Regex Account = Rx.Py(@"(?i)(?:\baccount|konto|clearing|sort code|\bbic\b|swift)");

    static string NumberType(string label) =>
        Passport.IsMatch(label) ? "PASSPORT" : Case.IsMatch(label) ? "CASE_NUMBER" : Account.IsMatch(label) ? "BANK_ACCOUNT" : "ID_NUMBER";

    static string Clean(string label) => label.Trim().TrimEnd(':').Trim();

    /// <summary>Values that only their label identifies. They fill in where the other rules found nothing.</summary>
    public static IEnumerable<Span> Find(string text, IReadOnlyList<Field> fields, IReadOnlyList<Span> found)
    {
        foreach (var f in fields)
        {
            if (f.End - f.Start is < 1 or > 80) continue;
            var label = Clean(f.Label);
            var value = text[f.Start..f.End];
            // A plate or a VAT number says itself what it is. Phone and postal shapes fit any run of digits.
            var known = found.Any(s => s.Start < f.End && f.Start < s.End && s.Source == "regex" && s.Type is not ("PHONE" or "POSTAL_CODE" or "ID_NUMBER"));
            // "Callback number: 07700 900863" is a phone number; "Company number: 09846217" only looks like one.
            known |= found.Any(s => s.Type == "PHONE" && s.Start <= f.Start && f.End <= s.End && value.Any(c => !char.IsAsciiDigit(c)));
            if (!known && value.Length >= 3 && NumberLabel.IsMatch(label) && !NotAnId.IsMatch(label) && IdValue.IsMatch(value) && value.Count(char.IsLetterOrDigit) >= 3)
                yield return new Span(f.Start, f.End, NumberType(label), value, 0.95, "regex");
            else if (!known && UserLabel.IsMatch(label) && UserValue.IsMatch(value) && !value.Contains('@'))
                yield return new Span(f.Start, f.End, "ID_NUMBER", value, 0.85, "regex");
            else if (!known && AccountName.IsMatch(label) && UserValue.IsMatch(value) && value.Any(c => char.IsAsciiDigit(c) || c == '_') && value.Any(char.IsLower))
                yield return new Span(f.Start, f.End, "ID_NUMBER", value, 0.85, "regex");
            else if (AgeLabel.IsMatch(label) && AgeValue.Match(value) is { Success: true } age && Py.Int(age.Groups[1].Value) <= 120)
                yield return new Span(f.Start, f.Start + age.Groups[1].Length, "AGE", age.Groups[1].Value, 0.8, "regex");
            else if (AddressLabel.IsMatch(label) && !EmailLabel.IsMatch(label) && StreetValue.Match(value) is { Success: true } street)
                yield return new Span(f.Start, f.Start + street.Length, "STREET", street.Value, 0.85, "pattern");
        }
    }

    static readonly Regex Amount = Rx.PyFull(@"\d{1,3}(?:[ \u00a0.,]?\d{3})*(?:[.,]\d{2})?");
    static readonly Regex CurrencyAfter = Rx.PyAnchored(@"[ \u00a0]?(?:kr|kronor|SEK|EUR|GBP|USD|NOK|DKK|€|£)(?!\w)");
    static readonly Regex AmountLabel = Rx.Py(@"(?i)(?:pris\b|\bprice|amount|belopp|summa|\btotal|\bcost|kostnad|\bfee|\bavgift|\brate\b|\bvalue|värde|\bsek\b|\bkr\b|\bgbp\b|\beur\b|£|€|moms|\bvat\b|^à)");

    /// <summary>Why a model's finding is no name after all, or null. Such findings are suggested in the review instead.</summary>
    public static string? Contradiction(string text, Span s, IReadOnlyList<Field> fields)
    {
        if (s.Source != "ner") return null;
        // "845.00" and "6 600" under "Amount", "2 190 kr"
        if (s.Type is "ID_NUMBER" or "PASSPORT" && Amount.IsMatch(s.Value) &&
            (CurrencyAfter.IsMatch(text, s.End) || fields.Any(f => f.Start <= s.Start && s.End <= f.End && AmountLabel.IsMatch(f.Label)))) return "an amount";
        if (s.Type is not ("PERSON" or "COMPANY" or "CITY" or "STREET") || NerPostprocess.HasTitle(text, s.Start)) return null;
        var words = Py.Split(s.Value);
        foreach (var f in fields)
        {
            if (s.Start < f.Start || s.End > f.End) continue;
            // Only a short value is a description; prose after a colon can name anybody.
            if (Py.Split(text[f.Start..f.End]).Length > 6) continue;
            if (Colour.IsMatch(f.Label)) return "describes the item";
            if (AboutPeopleOrPlaces.IsMatch(f.Label)) continue;
            if (Descriptive.IsMatch(f.Label) && (words.All(w => Kin.Contains(Py.Lower(w))) || !words.Any(ExactName))) return "describes the item";
            if (s.Type == "COMPANY") continue;
            // "Item: Support, Anna Berg"
            if (Model.IsMatch(f.Label) && (words.Length == 1 || !ExactName(words[0]) || Colours.Contains(Py.Lower(words[^1])))) return "part of a product name";
            if (Product.IsMatch(f.Label) && !words.Any(ExactName) && !Clean(f.Label).Equals("make", StringComparison.OrdinalIgnoreCase)) return "part of a product name";
        }
        if (s.Type is "PERSON" or "CITY" && ProductNames.StartsWithBrand(s.Value) && LicensePlateSeRecognizer.Vehicle.IsMatch(text)) return "part of a product name";
        if (words.Length == 1 && Rooms.Contains(Py.Lower(words[0])) && IsLabelCell(text, s.Start)) return "a room";
        if (words.All(Blocklist.IsPartyRole)) return "a role in the document";
        if (s.Type == "STREET" && (Numbered.IsMatch(s.Value) || Blocklist.IsJobTitle(s.Value) || (words.All(Everyday) && !Preposition.IsMatch(text[Math.Max(0, s.Start - 12)..s.Start]) && Heading.IsMatch(text)))) return "no address";
        var goods = GoodsStart.IsMatch(CellBefore(text, s.Start)) && Price.IsMatch(text);
        if (s.Type is "PERSON" or "CITY" && words.Length > 1 && Colours.Contains(Py.Lower(words[^1])) && (goods || Everyday(words[0]) && !ExactName(words[0]) && InColour.IsMatch(text[Math.Max(0, s.Start - 5)..s.Start])))
            return "a colour";
        if (s.Type == "PERSON" && goods && !NerPostprocess.KnownAnyName(words[0])) return "part of a product name";
        if (words.All(Everyday) && !words.Any(ExactName) && !Preposition.IsMatch(text[Math.Max(0, s.Start - 12)..s.Start]))
        {
            // "Returns Team", "Loading Bay", "the River Study Day": no name follows "the".
            if (words.Length > 1 && Units.Contains(Py.Lower(words[^1]))) return "a department or place in a building";
            if (s.Type == "PERSON" && Article.IsMatch(text[Math.Max(0, s.Start - 10)..s.Start])) return "ordinary words";
            if (s.Type == "PERSON" && words.Length > 1 && IsTermPosition(text, s.Start)) return "ordinary words";
        }
        if (words.Any(NerPostprocess.KnownAnyName) || KnownCompanySeRecognizer.IsKnown(s.Value)) return null;
        // Everyday words in capitals are headings ("Response Targets"), labels and defined terms ("the Imaging Group").
        // Only there: the English word list is in lower case, so it holds surnames too ("Minh", "Chen").
        if (s.Type != "STREET" && words.All(Everyday) && (IsTermPosition(text, s.Start) || goods || AfterArticle(text, s.Start, words)))
            return "ordinary words";
        return null;
    }

    static readonly Regex Heading = Rx.PyAnchored(@"[ \t]*#{1,6}[ \t]");
    static readonly Regex Article = Rx.Py(@"(?i)(?<!\w)(?:the|an?|this|our|your|its)[ \t]+$");
    static readonly Regex Preposition = Rx.Py(@"(?i)(?<!\w)(?:at|in|by|to|from|with|near|i|på|vid|hos|av|till|från|med)[ \t]+$");
    static readonly Regex WordBefore = Rx.Py(@"(?<!\w)(\p{Lu}\p{Ll}+)[ \t]+$");

    /// <summary>A heading, the label cell of a table row, after "the", or right after another capitalised everyday word.</summary>
    static bool IsTermPosition(string text, int start)
    {
        var before = text[Math.Max(0, start - 30)..start];
        if (Preposition.IsMatch(before)) return false; // "## Signed at Hull"
        if (Heading.IsMatch(text)) return true;
        if (IsLabelCell(text, start)) return true;
        return (WordBefore.Match(before) is { Success: true } w && !Blocklist.IsPartyRole(w.Groups[1].Value)
            && !NerPostprocess.KnownAnyName(w.Groups[1].Value) && Everyday(w.Groups[1].Value) && w.Index > 0);
    }

    static bool IsLabelCell(string text, int start) =>
        text.Length <= LongestRow && text.TrimStart().StartsWith('|') && NerPostprocess.AtLineStart(text, start) && text[..start].Count(c => c == '|') == 1;

    /// <summary>"the Landlord", "the Imaging Group", but not "the University of Edinburgh".</summary>
    static bool AfterArticle(string text, int start, string[] words) =>
        Article.IsMatch(text[Math.Max(0, start - 10)..start]) && (words.Length == 1 || Units.Contains(Py.Lower(words[^1])));

    static readonly HashSet<string> Units = ["group", "team", "department", "committee", "board", "unit", "office", "division", "desk", "programme", "program", "project", "bay", "playground", "reception", "entrance", "lobby", "room", "storage", "workshop"];

    // "one lamp in Moss Green", but "Olive Brown" on a line of its own signs the letter.
    static readonly Regex InColour = Rx.Py(@"(?<!\w)(?:in|i|av)[ \t]$");

    static readonly HashSet<string> Colours =
    [
        "white", "black", "green", "blue", "red", "grey", "gray", "silver", "brown", "yellow", "orange", "beige", "navy", "gold", "bronze", "nickel", "brass", "chrome", "oak", "walnut",
        "vit", "svart", "grön", "blå", "röd", "grå", "brun", "gul", "guld", "krom", "ek", "metallic",
    ];

    // "24 Drawer Runners at £18", "4 × Ceiling Rose @ 175": a quantity and a price mean goods.
    static readonly Regex GoodsStart = Rx.PyAnchored(@"[\s*]*(?:[\-•][ \t]+)?\d{1,4}[ \t]*(?:×|x|st\.?|pcs\.?|pc)?[ \t]+");
    static readonly Regex Price = Rx.Py(@"(?:[£€$@]\s?\d|\d[.,]\d{2}(?!\d)|\d\s?(?:kr|SEK|EUR|GBP)\b|\b(?:SEK|EUR|GBP)\s?\d)");
    static readonly Regex Numbered = Rx.PyFull(@"(?i)(?:bay|dock|room|gate|level|rum|sal|table|section|figure|appendix|bilaga|schedule|clause|avsnitt|tabell|punkt|kapitel)\s+\d+");

    /// <summary>From the start of the cell or line up to <paramref name="start"/>.</summary>
    static string CellBefore(string text, int start) => text[(start == 0 ? 0 : text.LastIndexOf('|', start - 1) + 1)..start];

    /// <summary>A known name as written: "Class" is not the genitive of "Clas".</summary>
    static bool ExactName(string word) => Sv.IsKnownName(word) || Sv.NameGender(word) is not null;

    static bool Everyday(string word) => word.Length > 1 && ContextCompanyRecognizer.Common(word.Trim(',', '.', ':'));
}

/// <summary>Makes of cars and other goods that the models take for a town or a person.</summary>
static class ProductNames
{
    static readonly HashSet<string> Brands =
    [
        "toyota", "volvo", "volkswagen", "vw", "bmw", "audi", "mercedes", "mercedes-benz", "opel", "peugeot", "renault",
        "citroën", "citroen", "skoda", "škoda", "seat", "kia", "hyundai", "nissan", "mazda", "honda", "suzuki", "subaru", "mitsubishi",
        "tesla", "polestar", "saab", "fiat", "jeep", "dacia", "porsche", "lexus", "jaguar", "yamaha", "kawasaki", "ducati", "husqvarna",
        "iphone", "macbook", "thinkpad", "lenovo", "samsung", "canon", "nikon", "sony", "bosch", "makita",
    ];

    /// <summary>"Toyota Yaris", but not "Ford" alone, which may be a surname.</summary>
    public static bool StartsWithBrand(string value)
    {
        var words = Py.Split(value);
        return words.Length > 1 && Brands.Contains(Py.Lower(words[0])) && !Sv.IsKnownName(words[^1]);
    }
}
