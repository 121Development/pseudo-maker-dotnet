using PseudoMaker.Core.Text;

namespace PseudoMaker.Core.Detection;

/// <summary>
/// Terms that models sometimes tag as names, companies or places but that are
/// not identifying in a Swedish professional document.
/// </summary>
public static class Blocklist
{
    static HashSet<string> Words(string s) => [.. s.Split(',').Select(w => w.Trim()).Where(w => w.Length > 0)];

    // Common nouns, roles, tools, honorifics, weekdays/months, pronouns, languages.
    public static readonly HashSet<string> Person = Words("""
        site, sites, turnover, revenue, profit, budget, scope, scale, mission, vision, agenda, brief,
        owner, founder, partner, client, customer, supplier, vendor, team, staff, crew, board, executive,
        management, lead, project, program, product, portfolio, stakeholder,
        ceo, cto, cfo, coo, cio, cmo, vd, chef, grundare, ägare, direktör, styrelseordförande, konsult,
        projektledare, manager, director, president, chair, chairman, chairwoman, head, officer, analyst,
        specialist, engineer, developer,
        java, python, linux, windows, macos, excel, word, powerpoint, office, outlook, slack, teams, docker,
        kubernetes, aws, azure, gcp, react, angular, vue, django, cv, lebenslauf, resumé, resume,
        barbell, dumbbell, crossfit, yoga, pilates,
        mr, mrs, ms, miss, dr, prof, professor, sir, madam, fru, herr, fröken, doktor, docent,
        monday, tuesday, wednesday, thursday, friday, saturday, sunday,
        måndag, tisdag, onsdag, torsdag, fredag, lördag, söndag,
        january, february, march, april, may, june, july, august, september, october, november, december,
        januari, februari, mars, maj, juni, juli, augusti, oktober,
        she, he, they, we, i, you, it, her, his, hon, han, hen, de, vi, jag,
        swedish, english, german, french, spanish, finnish, norwegian, danish, arabic, italian, dutch, polish,
        russian, chinese, somali, persian, svenska, engelska, tyska, franska, spanska, finska, arabiska,
        curriculum vitae, personligt brev, cover letter,
        jira, tableau, power bi, sql, confluence, figma, notion, trello, salesforce, hubspot, sap, visma, fortnox,
        och, and, samt, eller, or,
        mainly, primarily, ongoing, recent, previous, current,
        bill to, ship to, sold to, goods in, goods out, bay, freight, shipping, carriage, delivery, subtotal, total, amount, discount, fee, deposit, balance, rent
        """);

    public static readonly HashSet<string> RoleWords = Words("""
        ceo, cto, cfo, coo, cio, cmo, cpo, owner, founder, co-founder, cofounder, vd, chef,
        grundare, ägare, direktör, president, vice president, manager, director, head, lead, chief, officer
        """);

    public static readonly HashSet<string> CountriesAndContinents = Words("""
        sverige, norge, danmark, finland, island, tyskland, frankrike, spanien, italien, storbritannien,
        england, irland, nederländerna, belgien, schweiz, österrike, portugal, grekland, polen, tjeckien,
        slovakien, ungern, rumänien, bulgarien, estland, lettland, litauen, ryssland, ukraina, vitryssland,
        usa, kanada, mexiko, brasilien, argentina, chile, kina, japan, indien, sydkorea, nordkorea, thailand,
        vietnam, indonesien, filippinerna, malaysia, singapore, somalia, etiopien, kenya, egypten, sydafrika,
        marocko, irak, iran, syrien, libanon, israel, saudiarabien, australien, nya zeeland,
        europa, asien, afrika, nordamerika, sydamerika, oceanien,
        norden, skandinavien, nordics, scandinavia, baltikum, eu, europeiska unionen, european union,
        united kingdom, kingdom, uk, great britain, united states, united states of america, us,
        the netherlands, the united kingdom,
        sweden, norway, denmark, germany, france, spain, italy, britain, netherlands, belgium, switzerland,
        swiss, austrian, belgian, british, scottish, irish, welsh, american, canadian, australian, icelandic, estonian, latvian, lithuanian,
        ukrainian, turkish, greek, portuguese, indian, japanese, korean, iranian, iraqi, syrian, finska, brittisk, amerikansk,
        svensk, svenskt, norsk, norskt, dansk, danskt, finsk, finskt, tysk, tyskt, polsk, polskt, austria, poland, russia, ukraine, canada, brazil, china, india, korea, indonesia, philippines, iraq,
        syria, lebanon, europe, asia, africa,
        java
        """);

    public static string Normalize(string value) => Py.Lower(Py.Strip(value));

    public static bool IsBlocklistedPerson(string value)
    {
        var v = Normalize(value);
        if (v.Length == 0) return true;
        if (Person.Contains(v) || RoleWords.Contains(v)) return true;
        var stripped = v.TrimEnd(" /-_.,:;".ToCharArray());
        return Person.Contains(stripped) || RoleWords.Contains(stripped);
    }

    public static bool IsCountryOrContinent(string value) => CountriesAndContinents.Contains(Normalize(value));

    // Products, platforms and public bodies rather than parties of a document.
    public static readonly HashSet<string> Company = Words("""
        teams, microsoft teams, zoom, skype, google meet, meet, webex, linkedin, facebook, instagram, youtube,
        twitter, tiktok, github, gitlab, jira, confluence, sharepoint, onedrive, dropbox, bankid, mobilt bankid,
        swish, gdpr, moms, eu, fn, nato, skatteverket, bolagsverket, försäkringskassan, arbetsförmedlingen,
        kronofogden, polisen, migrationsverket, transportstyrelsen, riksdagen, regeringen, imy,
        integritetsskyddsmyndigheten, ab, hb, kb,
        socialtjänsten, socialstyrelsen, trafikverket, skolverket, boverket, naturvårdsverket, arbetsmiljöverket,
        tullverket, försvarsmakten, socialnämnden, kommunen, regionen, länsstyrelsen, domstolsverket,
        pensionsmyndigheten, e-hälsomyndigheten, csn, 1177, vårdcentralen
        """);

    // A span made only of these is a role, not a company or person.
    public static readonly HashSet<string> JobWords = Words("""
        learning, training, service, services, improvement, relationship, client, delivery, unit, programme,
        coordinator, administrative, operations, chair, partner, sponsor, colleague, supervisor, trainer,
        teacher, data, scientist, engineer, developer, analyst, manager, consultant, senior, junior, lead,
        head, chief, officer, director, designer, architect, specialist, assistant, intern, trainee, product,
        project, program, software, backend, frontend, fullstack, sales, marketing, finance, hr, support,
        owner, of, utvecklare, konsult, chef, projektledare, säljare, ekonom, ingenjör,
        harbour, harbor, master, clerk, inspector, surveyor, editor, issue, quality, assurance, business, customer, care, desk, helpdesk, team, department, accounts, payable, receivable, accountant, technician, mechanic, secretary, treasurer, warden, nurse, representative
        """);

    public static bool IsJobTitle(string value)
    {
        var words = Py.Split(Py.Lower(value).Replace(",", " "));
        return words.Length > 0 && words.All(JobWords.Contains);
    }

    // Swedish public bodies by name shape: "Trafikverket", "Kronofogdemyndigheten".
    static readonly string[] AgencySuffix = ["verket", "myndigheten", "inspektionen", "styrelsen", "nämnden", "kassan", "rådet"];

    public static bool IsBlocklistedCompany(string value)
    {
        var v = Normalize(value);
        if (Company.Contains(v) || IsJobTitle(v)) return true;
        return !v.Contains(' ') && AgencySuffix.Any(s => v.EndsWith(s, StringComparison.Ordinal));
    }

    // Field labels in CVs, forms and email headers.
    public static readonly HashSet<string> LabelWords = Words("""
        arbetsadress, bostadsadress, postadress, adress, kontaktuppgifter, kontakt, personnummer, födelsedatum,
        telefon, mobil, e-post, mejl, arbetsmejl, befattning, relation, referensspråk, referens, referenser,
        profil, portfolio, körkort, medborgarskap, tilltalsnamn, namn, fullständigt, uppgift, fält, utbildning,
        arbetslivserfarenhet, språk, kompetenser, examensarbete, handledare, kursledare, från, till, kopia,
        datum, ämne, bilaga, meddelande, sammanfattning, övrigt, underskrifter, vänliga, hälsningar, hej,
        title, relationship, email, telephone, phone, mobile, office, address, language, languages, thesis,
        subject, date, from, to, cc, bcc, contact, profile, summary, experience, education, skills, references,
        reference, appendix, correspondence, name, field, value, nationality, citizenship, curriculum, vitae,
        saldo, street, postcode, postal, town, city, ort, postort, gatuadress,
        role, room, qty, quantity, unit, status, model, finish, roll, rum, antal, enhet, pris,
        iban, bic, swift, vat, bankgiro, plusgiro, sort, code, gateway, invoice, order, account, number, registration, organisation, organization,
        resume, professional, dear, regards, best, kind, sincerely, note, notes
        """);

    // Defined terms for the parties and the object of a contract ("the Landlord", "Köparen").
    static readonly HashSet<string> PartyRoles = Words("""
        seller, buyer, co-buyer, purchaser, vendor, landlord, tenant, lessor, lessee, employer, employee, lender, borrower, guarantor,
        licensor, licensee, contractor, subcontractor, provider, supplier, client, customer, consultant, agent, principal, insurer, insured,
        policyholder, applicant, claimant, witness, trustee, beneficiary, owner, holder, cardholder, company, party, parties, vehicle, property,
        premises, goods, equipment, agreement, contract, services, buyers, sellers, tenants, witnesses, patient, guardian, guest, passenger,
        säljare, säljaren, köpare, köparen, hyresvärd, hyresvärden, hyresgäst, hyresgästen, uthyrare, uthyraren, arbetsgivare, arbetsgivaren,
        arbetstagare, arbetstagaren, långivare, långivaren, låntagare, låntagaren, beställare, beställaren, leverantör, leverantören, utförare,
        utföraren, kund, kunden, konsulten, uppdragsgivare, uppdragsgivaren, uppdragstagare, uppdragstagaren, fullmaktsgivare, fullmaktsgivaren,
        fullmaktshavare, fullmaktshavaren, försäkringstagare, försäkringstagaren, försäkringsgivaren, borgensman, vittne, vittnen, firma, bolag,
        bolaget, företag, företaget, part, parten, parter, parterna, fordonet, bostaden, lokalen, avtalet, medlem, medlemmen, patienten, vårdnadshavare
        """);

    public static bool IsPartyRole(string value) => PartyRoles.Contains(Normalize(value).Trim(':', ',', '.', '*'));

    public static bool IsLabelWord(string value) => LabelWords.Contains(Normalize(value).TrimEnd(':'));

    // Currencies and amount units ("SEK 12 million", "45 tkr").
    public static readonly HashSet<string> CurrencyWords = Words("""
        sek, kr, kronor, kronur, tkr, mkr, msek, ksek, eur, euro, euros, usd, dollar, dollars, gbp, pund,
        pounds, nok, dkk, chf, jpy, cny, isk, pln
        """);

    public static bool IsCurrency(string value) => CurrencyWords.Contains(Normalize(value).Trim('.'));
}
