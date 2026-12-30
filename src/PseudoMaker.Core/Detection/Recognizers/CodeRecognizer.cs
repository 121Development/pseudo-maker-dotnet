using System.Text.RegularExpressions;
using PseudoMaker.Core.Text;

namespace PseudoMaker.Core.Detection.Recognizers;

/// <summary>
/// Reference codes in running text: "VPA-2026-004817", "TN-64/812". Letters and digits in several parts
/// are a code on their own; a shorter one ("CO-7718") needs a word such as "order" in front.
/// </summary>
public sealed class CodeRecognizer : IRecognizer
{
    const string Part = @"[A-ZÅÄÖ0-9]{1,12}";
    static readonly Regex Code = Rx.Py($@"(?<![\w\-/.@#:+]){Part}(?:[\-/#]{Part}){{1,5}}(?![\w@]|[\-/.:]\w)");
    static readonly Regex Cue = Rx.Py(
        @"(?i)(?:\b(?:ref(?:erence|erens)?|order|invoice|faktura|agreement|contract|avtal(?:et)?|kontrakt(?:et)?|case|ärende(?:t)?|\w*ärende|ticket|claim|policy|asset|" +
        @"instrument|serial|quote|ange|uppge|marked|labell?ed|tagged|märkt[a]?|lease|lot|booking|bokning(?:en)?|receipt|kvitto|protocol|protokoll|quotation|offert|" +
        @"project|projekt|permit|certificate|certifikat|tender|referral|remiss|utlåtande|locker|key|nyckel|tag|unit|objekt|file|dossier)|(?:number|nummer|\bnr|\bno|\bid|\bcode|kod)\.?)[\s:#]{1,3}$");
    static readonly Regex ModelBefore = Rx.Py(@"(?i)\b(?:model|modell|type|typ|size|storlek|dimension)(?:\s(?:no|nr)\.?)?[\s:|*]{1,5}$");
    static readonly Regex User = Rx.Py(
        @"(?i)\b(?:user(?:[\s\-]?name)?|user[\s\-]?id|login(?:[\s\-]?name)?|account|konto(?:t)?|användar(?:namn(?:et)?|-?id)|användaren?|inloggning(?:snamn)?)(?:\s(?:is|är))?[\s:`""'“”]{1,4}((?-i:[a-zåäö])[\w.\-]*[\d_][\w.\-]*\w|(?-i:[a-zåäö])[\w.\-]*[\d_])(?![\w@])");

    static readonly Regex SignIn = Rx.Py(@"(?i)\b(?:sign(?:ed)?[\s\-]?in|log(?:ged)?[\s\-]?(?:in|on)|logga(?:r|de)? in)\s(?:as|som|with|med)\s[`""'“”]?((?-i:[a-z])[\w\-]*(?:[._]\w+|\d)[\w\-]*)(?![\w@])");

    // Laws, standards and product classes are written like codes.
    static readonly HashSet<string> Public =
    [
        "ISO", "IEC", "EN", "SS", "ASTM", "DIN", "BS", "RFC", "ISBN", "ANSI", "IEEE", "UL", "NIST", "PCI", "SFS", "SOU", "AFS", "BFS", "EU", "EG", "EEG", "UN", "FN",
        "GDPR", "IFRS", "IAS", "COVID", "CVE", "IP", "USB", "UTC", "GMT", "CET", "AB", "ABS", "NJA", "PROP", "HP", "RAL", "NCS", "AMA", "HSLF", "KIFS", "ECE", "VVFS", "TSFS",
        "COM", "COP", "MIL", "UTF", "CO", "WD", "SAE", "ATEX", "MDR", "BBR", "ALM", "ABT", "AVTAL", "IMO", "EURO", "Q1", "Q2", "Q3", "Q4",
    ];

    static bool Digits(string s) => s.All(char.IsAsciiDigit);
    static bool Year(string s) => s.Length == 4 && Digits(s) && s[..2] is "19" or "20";

    public IEnumerable<Span> Find(string text)
    {
        foreach (Match m in Code.Matches(text))
        {
            var parts = m.Value.Split('-', '/', '#');
            if (!m.Value.Any(char.IsLetter) || !m.Value.Any(char.IsAsciiDigit)) continue;
            if (ModelBefore.IsMatch(IdPattern.Before(text, m.Index, 20))) continue;
            var cued = Cue.IsMatch(IdPattern.Before(text, m.Index, 30));
            if (Public.Contains(parts[0]) && !(cued && parts[0] is "CO" or "HP" or "AB" or "COM")) continue;
            var number = parts.Where(p => Digits(p) && !Year(p)).Select(p => p.Length).DefaultIfEmpty().Max();
            var sure = parts.Length >= 3 ? number >= 4 || (number == 3 && m.Value.Contains('/') && parts[0].Length >= 2 && parts[0].All(char.IsLetter)) : char.IsLetter(parts[0][0]) && number >= 5;
            if (sure || (cued && number >= 2 && m.Value.Count(char.IsAsciiDigit) >= 3))
                yield return new Span(m.Index, m.Index + m.Length, "ID_NUMBER", m.Value, cued ? 0.9 : 0.75, "regex");
        }
        foreach (var s in IdPattern.Labelled(SignIn, text, "ID_NUMBER", 0.8)) yield return s;
        foreach (var s in IdPattern.Labelled(User, text, "ID_NUMBER", 0.85)) yield return s;
    }
}
