using System.Text.Json;
using System.Text.RegularExpressions;
using PseudoMaker.Core.Swedish;
using PseudoMaker.Core.Text;
using PseudoMaker.Models;

namespace PseudoMaker.Core.Detection.Recognizers;

// Pattern-based companies, streets and places (source "pattern": they compete with
// model spans by length, so "Sandvik Coromant" from a model beats "Sandvik" here).

/// <summary>Companies with a legal-form suffix: "Nordström Bygg AB (publ)", "Bluestone Systems Ltd".</summary>
public sealed class CompanySeRecognizer : IRecognizer
{
    const string Cap = @"[A-ZÅÄÖÉ][\wåäöÅÄÖéü&.\-]*";
    static readonly Regex Company = Rx.Py(
        // At most ten words: without a limit, a long line in Title Case takes quadratic time.
        $@"\b({Cap}(?:[ \t]+(?:{Cap}|&|och|i)){{0,9}}?)[ \t]+" +
        @"(AB|HB|KB|Aktiebolag|Handelsbolag|Kommanditbolag|Ltd\.?|Limited|Inc\.?|LLC|LLP|plc|PLC|" +
        @"GmbH|(?<=\p{Ll}[ \t])AS|ApS|AG|Oy|Oyj|ASA|A/S|B\.V\.|N\.V\.|S\.A\.|Corp\.?|Corporation|Solicitors)(?![\w])([ \t]*\(publ\))?");

    // Capitalised words that start clauses and are not part of the name: "Mellan Volvo AB och …".
    static readonly HashSet<string> LeadingStopwords =
    [
        "mellan", "med", "och", "hos", "från", "till", "för", "av", "den", "det",
        "detta", "denna", "dessa", "bolaget", "företaget", "avtalet", "enligt",
        "där", "som", "vid", "på", "i", "om", "att", "nedan", "ovan", "parterna",
        "kunden", "leverantören", "arbetsgivaren", "uppdragsgivaren", "säljaren",
        "köparen", "hyresvärden", "hyresgästen", "vi", "jag", "han", "hon",
        "dotterbolaget", "moderbolaget", "koncernen", "firma", "firman", "kund",
        "leverantör", "part", "fastighetsägaren", "entreprenören", "långivaren", "låntagaren", "beställaren", "konsulten", "anställd", "vd", "ordförande", "styrelsen", "the",
        "and", "with", "between", "at", "for", "to", "from", "dear", "by", "inom", "under", "efter", "innan",
        "samt", "eller", "även", "också", "när", "då", "så", "men", "både",
    ];

    public IEnumerable<Span> Find(string text)
    {
        foreach (Match m in Company.Matches(text))
        {
            var words = new List<string>(Py.Split(m.Groups[1].Value));
            while (words.Count > 0 && LeadingStopwords.Contains(Py.Lower(words[0]))) words.RemoveAt(0);
            if (words.Count == 0 || Py.Lower(words[^1]) is "och" or "i" or "på" or "&") continue;
            var start = text.IndexOf(words[0], m.Groups[1].Index, StringComparison.Ordinal);
            var end = m.Index + m.Length;
            yield return new Span(start, end, "COMPANY", text[start..end], 0.9, "pattern");
        }
    }
}

/// <summary>Swedish and English street addresses with a house number.</summary>
public sealed class StreetSeRecognizer : IRecognizer
{
    const string Suffix =
        "(?:gatan|gata|vägen|väg|stigen|torget|torg|gränd|gränden|allén|allé|" +
        "esplanaden|leden|platsen|plan|kajen|backen|backe|parken|liden|gången|" +
        "strand|stranden|kroken|slingan|ringen|bryggan)";
    const string Prefix = @"(?:(?:Sankt|S:t|Gamla|Norra|Södra|Östra|Västra|Lilla|Stora|Nya|Övre|Nedre)[ \t]+)?";
    static readonly Regex Street = Rx.Py(
        $@"\b{Prefix}[A-ZÅÄÖ][a-zåäöéü]*{Suffix}" +
        @"[ \t]+\d{1,4}(?:[A-Za-z]|[ \t][A-Z])?(?![\wåäö])(?:[ \t]*,[ \t]*\d{1,2}[ \t]*tr\.?)?");

    // "14 Example Orchard Lane", "221B Baker Street".
    static readonly Regex EnStreet = Rx.Py(
        @"\b\d{1,5}[A-Za-z]?[ \t]+(?:[A-Z][a-z'’]+[ \t]+){1,4}" +
        @"(?:Street|St\.|Road|Rd\.|Lane|Ln\.|Avenue|Ave\.|Court|Ct\.|Close|Drive|Way|Place|Square|" +
        @"Terrace|Gardens|Crescent|Quay|Row|Mews|Hill|Boulevard|Blvd\.|Parkway|Grove|Walk|Wharf|Yard)\b");

    // "14 Lärkgatan": the number first, as in English.
    static readonly Regex NumberFirst = Rx.Py($@"(?<![\w,.\-])\d{{1,4}}[ \t]+[A-ZÅÄÖ][a-zåäöéü]+(?:gatan|vägen|gränd|stigen|allén)(?![\wåäö]|[ \t]+\d)");

    static readonly Regex Box = Rx.Py(@"\bBox[ \t]+\d{1,5}(?!\w)(?=[ \t]*(?:,|$|\d{3}[ \t]?\d{2}))");

    // A property is as identifying as an address: "fastigheten Malmö Hyllie 4:12".
    static readonly Regex Property = Rx.Py(
        @"\b(?:[Ff]astighet(?:en|erna|er)?|[Ff]astighetsbeteckning(?:en)?)(?:[ \t]+(?:är))?[ \t]*:?[ \t]*" +
        @"([A-ZÅÄÖ][\wåäö\-]+(?:[ \t]+[A-ZÅÄÖ][\wåäö\-]+){0,3}[ \t]+(?:s:)?\d{1,4}:\d{1,4})(?![\d:])");

    public IEnumerable<Span> Find(string text)
    {
        foreach (Match m in Street.Matches(text))
            yield return new Span(m.Index, m.Index + m.Length, "STREET", m.Value, 0.9, "pattern");
        foreach (Match m in EnStreet.Matches(text))
            yield return new Span(m.Index, m.Index + m.Length, "STREET", m.Value, 0.85, "pattern");
        foreach (Match m in NumberFirst.Matches(text))
            yield return new Span(m.Index, m.Index + m.Length, "STREET", m.Value, 0.8, "pattern");
        foreach (Match m in Box.Matches(text))
            yield return new Span(m.Index, m.Index + m.Length, "STREET", m.Value, 0.8, "pattern");
        foreach (Match m in Property.Matches(text))
            yield return new Span(m.Groups[1].Index, m.Groups[1].Index + m.Groups[1].Length, "STREET", m.Groups[1].Value, 0.85, "pattern");
    }
}

/// <summary>Large employers and brands the models often miss or truncate, plus sports clubs.</summary>
public sealed class KnownCompanySeRecognizer : IRecognizer, ICandidateRecognizer
{
    // Names that are also ordinary words: "the Investor shall", "Apple juice", "Shell script".
    // The models decide on these from the context; the list alone only suggests them.
    static readonly HashSet<string> EverydayWords =
        ["Investor", "Shell", "Apple", "Meta", "King", "Collector", "Hexagon", "Oracle"];

    /// <summary>A lone "King" or "Oracle" that a model took for a person: it is a name, and this list knows whose.</summary>
    public static Span FixType(Span s) =>
        s is { Type: "PERSON", Source: "ner" } && EverydayWords.Contains(s.Value) ? s with { Type = "COMPANY", Source = "pattern" } : s;

    public static readonly string[] KnownCompanies =
    [
        "Volvo", "Volvo Cars", "Scania", "Ericsson", "IKEA", "Ikea", "H&M", "Spotify",
        "Klarna", "SEB", "Swedbank", "Handelsbanken", "Nordea", "Länsförsäkringar",
        "Telia", "Tele2", "Telenor", "Vattenfall", "ICA", "Ica", "Coop", "Axfood",
        "Skanska", "NCC", "Peab", "JM", "Saab", "SKF", "Atlas Copco", "Sandvik",
        "Electrolux", "Husqvarna", "Alfa Laval", "Essity", "SCA", "Boliden", "SSAB",
        "Investor", "Securitas", "Assa Abloy", "Hexagon", "Epiroc", "Getinge",
        "Elekta", "Northvolt", "PostNord", "Postnord", "Systembolaget", "Apoteket",
        "Folksam", "Trygg-Hansa", "Skandia", "Bonnier", "Arla", "Clas Ohlson",
        "Jula", "Biltema", "Stena", "Fortum", "Ellevio", "Sweco", "AFRY", "Afry",
        "Tietoevry", "Capio", "Samhall", "Riksbyggen", "HSB", "Akademiska Hus",
        "Vasakronan", "Castellum", "Fabege", "Atrium Ljungberg", "Kinnevik",
        "Lindex", "KappAhl", "Kappahl", "Åhléns", "Willys", "Hemköp", "Mathem",
        "Avanza", "Nordnet", "Collector", "Resurs Bank", "SBAB", "Söderberg & Partners",
        "Ramböll", "WSP", "Capgemini", "King", "Mojang", "Truecaller", "Einride", "Voi",
        "Sandvik Coromant", "Hemköp", "Sahlgrenska",
        "Google", "Microsoft", "Amazon", "Apple", "Meta", "Facebook", "Netflix", "IBM", "Oracle",
        "SAP", "Cisco", "Intel", "Nvidia", "Samsung", "Nokia", "Siemens", "Bosch", "Philips",
        "Accenture", "Deloitte", "PwC", "KPMG", "EY", "Ernst & Young", "McKinsey", "BCG",
        "Bain", "Capgemini", "Sogeti", "Tieto", "CGI", "Cognizant", "Infosys", "TCS",
        "Vodafone", "Barclays", "HSBC", "Danske Bank", "DNB", "Unilever", "Nestlé", "Shell",
        "Maersk", "Novo Nordisk", "Equinor", "Uber", "Airbnb", "Salesforce",
    ];

    static readonly Regex Known = Rx.Py(
        @"(?<![\w@.])(" + string.Join("|", KnownCompanies.Distinct().OrderByDescending(c => c.Length).Select(Rx.Escape)) + ")" +
        @"((?:[ \t]+(?:Personvagnar|Lastvagnar|Gruppen|Group|Sverige|Sweden|Nordic|Norden|" +
        @"Maxi|Kvantum|Supermarket|Nära|Cars|Trucks|Bank|Fastigheter|Bostad|Energi|" +
        @"Försäkring|Försäkringar|Liv|Pension|Construction|Holding|Konsult))*)" +
        @"(?![\wåäöÅÄÖ])");

    static readonly HashSet<string> Names = [.. KnownCompanies];

    internal static bool IsKnown(string value) => Names.Contains(value);

    static readonly Regex Club = Rx.Py(
        @"\b(?:(?:IFK|AIK|IK|IF|BK|GIF|HK|SK)[ \t]+[A-ZÅÄÖ][\wåäö]+|[A-ZÅÄÖ][\wåäö]+[ \t]+(?:FF|BK|IF|IK|HK|SK))\b");

    public IEnumerable<Span> Find(string text)
    {
        foreach (Match m in Known.Matches(text))
            if (!EverydayWords.Contains(m.Value)) yield return new Span(m.Index, m.Index + m.Length, "COMPANY", m.Value, 0.9, "pattern");
        foreach (Match m in Club.Matches(text))
            yield return new Span(m.Index, m.Index + m.Length, "COMPANY", m.Value, 0.8, "pattern");
    }

    public IEnumerable<Candidate> Candidates(string text) =>
        Known.Matches(text).Where(m => EverydayWords.Contains(m.Value))
            .Select(m => new Candidate(m.Index, m.Index + m.Length, "COMPANY", m.Value, 0.5, "company name that is also an ordinary word"));
}

/// <summary>Gazetteer of Swedish towns and major world cities, for places the models miss.</summary>
public sealed class KnownPlaceRecognizer : IRecognizer
{
    static readonly string[] SwedishRaw = Py.Split("""
Stockholm Göteborg Malmö Uppsala Västerås Örebro Linköping Helsingborg Jönköping Norrköping
Lund Umeå Gävle Borås Mölndal Södertälje Eskilstuna Karlstad Halmstad Växjö Sundsvall Luleå
Trollhättan Östersund Borlänge Falun Kalmar Skövde Kristianstad Karlskrona Skellefteå Uddevalla
Lidingö Motala Landskrona Örnsköldsvik Nyköping Karlskoga Varberg Trelleborg Lidköping Alingsås
Piteå Sandviken Ängelholm Solna Sollentuna Täby Nacka Huddinge Haninge Botkyrka Järfälla Upplands Väsby
Sigtuna Märsta Danderyd Vallentuna Österåker Åkersberga Värmdö Gustavsberg Tyresö Nynäshamn Norrtälje
Kista Bromma Vällingby Farsta Skärholmen Hägersten Solberga Sundbyberg Enköping Katrineholm Strängnäs
Kungsbacka Kungälv Partille Lerum Stenungsund Ulricehamn Falkenberg Laholm Båstad Höganäs Eslöv
Staffanstorp Lomma Vellinge Ystad Simrishamn Hässleholm Ronneby Karlshamn Sölvesborg Olofström
Västervik Oskarshamn Vimmerby Nässjö Värnamo Gislaved Vetlanda Tranås Ljungby Älmhult Lessebo
Mjölby Finspång Kumla Hallsberg Lindesberg Arboga Köping Fagersta Avesta Hedemora Ludvika Leksand
Rättvik Malung Sälen Hudiksvall Bollnäs Söderhamn Ljusdal Härnösand Sollefteå Kramfors Timrå
Kiruna Gällivare Kalix Haparanda Arvidsjaur Arjeplog Jokkmokk Lycksele Vilhelmina Storuman Hagfors
Arvika Kristinehamn Filipstad Säffle Åmål Mariestad Tidaholm Falköping Hofors Tierp Östhammar
Visby Gotland Öland Borgholm Kungshamn Lysekil Strömstad Tanum Orust Tjörn Öckerö Ale Härryda
Mölnlycke Kållered Hisingen Majorna Frölunda Angered Rosengård Limhamn Hyllie Sahlgrenska
""");

    public static readonly string[] SwedishPlaces = [.. SwedishRaw.Where(p => p != "Ale"), "Upplands Väsby"];

    public static readonly string[] WorldCities = [.. Py.Split("""
London Paris Berlin Hamburg Munich München Frankfurt Cologne Köln Zurich Zürich Geneva Genève Vienna Wien
Amsterdam Rotterdam Utrecht Brussels Bryssel Antwerp Luxembourg Copenhagen Köpenhamn Aarhus Odense Oslo Bergen
Trondheim Stavanger Helsinki Helsingfors Tampere Turku Åbo Reykjavik Tallinn Riga Vilnius Warsaw Warszawa
Krakow Kraków Gdansk Prague Prag Budapest Bucharest Sofia Athens Aten Rome Rom Milan Milano Turin Naples
Madrid Barcelona Valencia Seville Lisbon Lissabon Porto Dublin Manchester Liverpool Birmingham Bristol
Leeds Glasgow Edinburgh Cardiff Belfast Oxford Cambridge Newbury Lyon Marseille Toulouse Nice Bordeaux
Istanbul Ankara Moscow Moskva Kyiv Kiev Dubai Doha Riyadh Cairo Kairo Nairobi Lagos Johannesburg
Cape Town Mumbai Bangalore Delhi Beijing Peking Shanghai Shenzhen Tokyo Seoul Singapore Bangkok
Sydney Melbourne Auckland Toronto Montreal Vancouver Chicago Boston Seattle Austin Denver Houston
Atlanta Miami Dallas Washington Philadelphia San Francisco Los Angeles New York Mexico City
São Paulo Rio de Janeiro Buenos Aires Santiago Bogotá Lima Mogadishu Mogadishu Baghdad Bagdad
Damascus Damaskus Tehran Teheran Kabul Gothenburg
"""), "Cape Town", "San Francisco", "Los Angeles", "New York", "Mexico City", "São Paulo", "Rio de Janeiro", "Buenos Aires"];

    static readonly HashSet<string> Known = [.. SwedishPlaces, .. WorldCities];

    internal static bool IsKnown(string value) => Known.Contains(value);

    static readonly HashSet<string> SingleWordParts =
    [
        "Cape", "Town", "San", "Francisco", "Los", "Angeles", "New", "York", "Mexico",
        "City", "São", "Paulo", "Rio", "de", "Janeiro", "Buenos", "Aires", "Upplands", "Väsby",
    ];

    // Python sorts a set by length only (stable on set order), so equal-length names
    // may come in any order; with whole-word boundaries that order never changes a match.
    static readonly Regex Pattern = Rx.Py(
        @"(?<![\w@./-])(" +
        string.Join("|", SwedishPlaces.Concat(WorldCities).Where(p => !SingleWordParts.Contains(p))
            .Distinct().OrderByDescending(p => p.Length).ThenBy(p => p, StringComparer.Ordinal).Select(Rx.Escape)) +
        @")(?![\wåäöÅÄÖ@-])");

    // "Nice to meet you": the city needs a preposition in front, or a model that says so.
    static readonly Regex Preposition = Rx.Py(@"(?i)\b(?:i|in|till|to|från|from|via|near|utanför|outside)\s$");

    static readonly Regex BeforeUkPostcode = Rx.Py(@"(?:^|,[ \t]*|\|[ \t]*)(\p{Lu}\p{Ll}+)(?=,?[ \t]+[A-Z]{1,2}\d[A-Z\d]?[ \t]\d[A-Z]{2}(?![\w-]))");
    // The town in an address, also one that is an ordinary word: "733 31 Sala".
    static readonly Regex AfterPostalCode = Rx.Py(@"(?<![\w-])(?:SE-|S-)?[1-9]\d{2}[ \u00a0]\d{2}[ \u00a0]+(\p{Lu}\p{Ll}+)(?=[ \t]*(?:$|[,.|;)*]))");

    public IEnumerable<Span> Find(string text)
    {
        foreach (Match m in BeforeUkPostcode.Matches(text))
            yield return new Span(m.Groups[1].Index, m.Groups[1].Index + m.Groups[1].Length, "CITY", m.Groups[1].Value, 0.8, "pattern");
        foreach (Match m in AfterPostalCode.Matches(text))
            if (m.Groups[1] is var town && !Blocklist.IsCountryOrContinent(town.Value) && !Blocklist.IsCurrency(town.Value))
                yield return new Span(town.Index, town.Index + town.Length, "CITY", town.Value, 0.8, "pattern");
        foreach (Match m in Pattern.Matches(text))
            if (m.Value != "Nice" || Preposition.IsMatch(text[Math.Max(0, m.Index - 10)..m.Index]))
                yield return new Span(m.Index, m.Index + m.Length, "CITY", m.Value, 0.8, "pattern");
    }
}

/// <summary>
/// Company names found from their context rather than a list: an industry word at the
/// end ("Pinewood Analytics"), a brand domain ("Booking.com"), a work cue before it
/// ("interned at Rolls-Royce"), or parentheses after a person ("Kenji Watanabe (Toyota)").
/// </summary>
public sealed class ContextCompanyRecognizer : IRecognizer
{
    static readonly HashSet<string> Places =
        [.. KnownPlaceRecognizer.SwedishPlaces.Concat(KnownPlaceRecognizer.WorldCities).Select(Py.Lower)];

    const string NameWord = @"[A-ZÅÄÖÉ][\wåäöéü&]*(?:-[A-ZÅÄÖÉ\w][\wåäöéü]*)*(?:'s)?";

    const string Industry =
        "Analytics|Properties|Property|Consulting|Consultants|Logistics|Engineering|Systems|" +
        "Solutions|Technologies|Technology|Labs|Partners|Capital|Holdings|Ventures|Industries|" +
        "Software|Media|Studios|Networks|Pharmaceuticals|Pharma|Foods|Energy|Insurance|" +
        "Associates|Enterprises|Investments|Advisors|Advisory|Robotics|Motors|Airlines|" +
        "Construction|Developments|Estates|Healthcare|Therapeutics|Biosciences|Interactive|" +
        "Trust|Foundation|Brewery|Bakery|Builders|Recruitment|Security|Telecom|Finance";

    static readonly Regex Suffixed = Rx.Py($@"(?<![\w-])((?:{NameWord}[ \t]+){{1,3}}(?:{Industry}))(?![\w-])");

    // A department or job ("Customer Services", "Data Analytics") has a generic word first.
    static readonly HashSet<string> GenericFirst = [.. Py.Split("""
customer customers financial business data digital it human legal technical professional
social health group head senior junior global local national international public private
corporate regional general new our your their my his her this that these those all
information software network security energy property real investment marketing sales
research clinical medical risk asset wealth capital supply product strategic management
""")];

    static readonly Regex Domain = Rx.Py(@"(?<![\w@./:-])([A-Z][A-Za-z0-9-]+\.(?:com|se|io|ai|net|org|co\.uk|nu|app))(?![\w/.@-])");
    static readonly HashSet<string> ExampleDomains = ["example.com", "example.org", "example.net", "test.com"];

    static readonly Regex Cue = Rx.Py(
        @"(?:\b(?:work(?:s|ed|ing)?|intern(?:s|ed|ing)?|employed|hired|consultant|engineer|developer|" +
        @"manager|analyst|internship|position|role|job|career|years?|months?|volunteer(?:s|ed|ing)?)" +
        @"[ \t]+(?:at|for|by|with)" +
        @"|\b(?:join(?:s|ed|ing)?|left|leaving|founded|co-founded)" +
        @"|\b(?:arbetar|arbetade|jobbar|jobbade|anställd|anställdes|praktiserade|konsult)[ \t]+(?:på|hos|vid))" +
        $@"[ \t]+({NameWord}(?:[ \t]+{NameWord}){{0,2}})");

    static readonly Regex Paren = Rx.PyAnchored($@"[ \t]*\(({NameWord}(?:[ \t]+{NameWord}){{0,2}})\)");

    static readonly Lazy<HashSet<string>?> CommonWords = new(LoadCommonWords);

    /// <summary>
    /// Whole words in the models' vocabularies that are stored in lowercase. A word the
    /// tokenizers keep whole ("christmas", "home", "ledig") is an everyday word; brands
    /// like "Toyota" are split into pieces (or cased, in KB-BERT). Null if no model is
    /// installed: the cue and parenthesis rules then stay off.
    /// </summary>
    static HashSet<string>? LoadCommonWords()
    {
        var words = new HashSet<string>();
        foreach (var name in new[] { ModelLocator.KbNer, ModelLocator.Rampart })
        {
            var dir = ModelLocator.ModelDir(name);
            if (dir is null) continue;
            using var doc = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(dir, "tokenizer.json")));
            foreach (var p in doc.RootElement.GetProperty("model").GetProperty("vocab").EnumerateObject())
                if (p.Name.Length > 1 && Py.IsAlpha(p.Name) && Py.IsLower(p.Name)) words.Add(p.Name);
        }
        return words.Count > 0 ? words : null;
    }

    static string Plain(string word) => word.EndsWith("'s", StringComparison.Ordinal) ? word[..^2] : word;

    internal static bool Common(string word) => CommonWords.Value is { } c && c.Contains(Py.Lower(Plain(word)));

    /// <summary>Words that are not company names whatever their context.</summary>
    static bool Rejected(string value)
    {
        var words = Py.Split(value).Select(Plain).ToArray();
        var joined = string.Join(" ", words);
        if (Places.Contains(Py.Lower(joined)) || Blocklist.IsCountryOrContinent(joined) || Blocklist.IsCurrency(joined)) return true;
        if (Blocklist.IsBlocklistedCompany(joined) || Blocklist.IsJobTitle(joined)) return true;
        if (words.All(w => Blocklist.IsLabelWord(w) || Blocklist.IsBlocklistedPerson(w))) return true;
        if (words.All(Common)) return true;                 // "worked at Christmas", "Maria (Ledig)"
        return Sv.IsKnownFirstName(words[0]);               // "joined Ben Carter" is a person
    }

    public IEnumerable<Span> Find(string text)
    {
        foreach (Match m in Suffixed.Matches(text))
        {
            var g = m.Groups[1];
            var value = g.Value;
            var head = value[..value.TrimEnd().LastIndexOfAny([' ', '\t'])].TrimEnd();
            if (GenericFirst.Contains(Py.Lower(Py.Split(value)[0])) || Rejected(head)) continue;
            yield return new Span(g.Index, g.Index + g.Length, "COMPANY", value, 0.8, "pattern");
        }
        foreach (Match m in Domain.Matches(text))
        {
            var g = m.Groups[1];
            if (ExampleDomains.Contains(Py.Lower(g.Value))) continue;
            yield return new Span(g.Index, g.Index + g.Length, "COMPANY", g.Value, 0.8, "pattern");
        }
        if (CommonWords.Value is null) yield break;
        foreach (Match m in Cue.Matches(text))
        {
            var g = m.Groups[1];
            if (Rejected(g.Value)) continue;
            yield return new Span(g.Index, g.Index + g.Length, "COMPANY", g.Value, 0.7, "pattern");
        }
    }

    /// <summary>A company in parentheses starting at <paramref name="pos"/> (right after a person's name).</summary>
    public static Span? ParenCompany(string text, int pos)
    {
        var m = Paren.Match(text, pos);
        if (!m.Success || CommonWords.Value is null || Rejected(m.Groups[1].Value)) return null;
        var g = m.Groups[1];
        return new Span(g.Index, g.Index + g.Length, "COMPANY", g.Value, 0.75, "pattern");
    }
}
