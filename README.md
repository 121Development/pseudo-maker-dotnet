# Pseudo Maker

Use public LLMs on sensitive Swedish and English documents without sending them the personal data. Pseudo Maker replaces names, numbers and addresses with realistic fakes, and puts the real values back into the LLM's answer.

![Pseudo Maker: a Swedish employment contract with names, numbers and addresses replaced by realistic fakes](docs/pseudo-maker.webp)

Everything runs on your own machine or server, on CPU. The service needs no Python, no network access and no disk: uploads, cleaned files and mappings stay in memory and are dropped after a few idle minutes. It has a web UI and a command line, and handles `.docx`, `.txt` and `.md` files.

This is the .NET 10 successor to [pseudo-maker-ml](https://github.com/121Development/pseudo-maker-ml) (Python). It began as an exact port, for organisations that only deploy .NET for sensitive services, and now finds more and restores more (see [Compared with the Python version](#compared-with-the-python-version)).

**No detection is perfect.** Always review the result before you share a file: see [Known limits](#known-limits).

**How it works:**
1. **Clean:** upload a `.docx`, `.txt` or `.md` file. Names, companies, places, addresses, personnummer, organisationsnummer, bank cards and accounts, phone numbers, emails, passwords and other identifiers are found and replaced with realistic fakes ("Anna Lindqvist" → "Eva Berg", with a valid fake personnummer). You review the result in a table or the document itself, change or skip any replacement, and add terms the detection missed.
2. **Share** the cleaned file with the LLM. Keep the mapping file private.
3. **Restore:** upload the LLM's answer with the mapping. Fakes are turned back into the real values, including genitives ("Evas" → "Annas"), short forms ("Berg" → "Lindqvist") and small typos the LLM made. Numbers are only restored when every digit is right.

## Quick start (Docker)

```bash
# 1. Get the models (94 MB). The build checks them against models/SHA256SUMS.
curl -L https://github.com/121Development/pseudo-maker-dotnet/releases/download/models-v1/models-v1.tar.gz | tar -xz -C models
# 2. Build and start:
docker compose up -d --build
# 3. Open http://127.0.0.1:8766
```

To try it, clean [`samples/used_vehicle_contract.md`](samples/used_vehicle_contract.md), a made-up contract full of personal data.

The runtime image is Microsoft's minimal "chiseled" ASP.NET image: no shell or package manager, runs as non-root, read-only filesystem, all capabilities dropped. It listens on localhost only. To serve a team, put an authenticating reverse proxy in front: the app has no login of its own.

## Command line

Needs the .NET 10 SDK and the models from step 1.

```bash
export PSEUDO_MAKER_MODELS_DIR="$PWD/models"
dotnet run --project src/PseudoMaker.Cli -- clean report.docx --list     # → report_CLEANED.docx, report_MAPPING.json
dotnet run --project src/PseudoMaker.Cli -- restore answer.docx -m report_MAPPING.json   # → report_RESTORED.docx, report_AUDIT.json
```

## Detection

Models first, hard-coded rules as the fallback:

| Layer | What it finds |
|---|---|
| [KB-BERT Swedish NER](https://huggingface.co/KBLab/bert-base-swedish-cased-ner) (int8 ONNX, 125 MB) | Swedish persons, organisations and places, on every paragraph |
| [Rampart](https://github.com/nationaldesignstudio/rampart) (q4 ONNX, 15 MB) | English names, streets, cities and IDs, on English-looking paragraphs |
| Checksum and format rules | personnummer, orgnr, IBAN, EU VAT, bankgiro/plusgiro, cards, phones, emails, URLs, IP addresses, postal codes, plates, case numbers, dates, ages, in the spellings people use (spaces, dashes, dots, line-end hyphens) |
| Label rules | numbers without a checksum, found by the word next to them: bank accounts, customer, employee and policy numbers, passports, foreign ID numbers, API keys and passwords |
| Field rules | a value read together with its label, in Markdown tables, "Label: value" lines and Word tables: "Employee number \| 40718" is replaced, "Colour \| Denim Blue" is not. Headings, contract roles ("the Landlord") and product names that a model took for names are suggested in the review instead |
| Code rules | reference codes in running text: "VPA-2026-004817", "order CO-7718" |
| Pattern rules | companies with a legal form, streets with a house number, known employers and places, companies from context ("worked at Netlight", "Kenji Watanabe (Toyota)", "Booking.com") |

Both models run on CPU with ONNX Runtime. Paragraphs are checked side by side, so a two-page CV takes about a second on four cores.

A finding that is too weak to replace ("ABC 123" with no car in sight, "Shell" in a text about shells) is suggested in the review instead.

**Scores for names** (share of names, companies and places with every character replaced): 100% on the tuning set (182), 100% on held-out set 1 (88) and **98.1% on held-out set 2** (101 of 103). 4 of the 376 replaced names were not in the answer key.

**Scores for numbers:** `Data/id_cases.tsv` and `id_cases_heldout.tsv` hold 134 lines with cards, accounts, ID numbers, phones and secrets in many spellings, and `id_negatives.txt` holds 35 lines that must stay untouched. All pass, but the rules were adjusted on these lines, so that is a regression check and no estimate for new documents. The fairest number is the first run on the held-out file, before any adjustment: 38 of 46.

**Scores for whole documents:** `Data/forms/` holds 60 contracts, forms, invoices and letters in six sets, written by another AI model that did not see the rules. The rules were then adjusted on all six, so today's scores (`FormCorpusTests`) are a regression check. The fairest number is set F on its first run, before any adjustment to it: **97.7%** of 220 values found (90.0% before the field and code rules below) and 90.4% of replacements right (83.2% before). Set D is deliberately hard, with people named "Will Price" and "Björn Ek" beside colours, woods and job titles; expect some misses there.

### Known limits

- **Names that are ordinary words** can be missed when they stand alone, such as "June" or "Maj" first in a sentence. In the hard set D, 6 of 227 values are missed and about 15% of the replacements are unnecessary.
- **Dates** are shifted one by one, so a fake contract date can land after the delivery date.
- **Meaning is not hidden.** A text can identify someone through what it describes, without any name or number.
- **Only Swedish and English** are supported. Identifiers from some other countries are found, but names in other languages are not tested.

## Compared with the Python version

The .NET version started as an exact copy and now leads on detection and restore. `tests/PseudoMaker.Tests/Golden/` holds the Python version's outputs, exported by `scripts/export_golden.py` in pseudo-maker-ml. The .NET code must find at least as much:

| Check | Result |
|---|---|
| Tokenizer: ids, offsets, word ids (both models, 415 texts incl. emoji, combining accents, no-break spaces) | identical |
| Model labels per word (5,715 words per model) | identical; scores within 0.15 for KB-BERT (its int8 rounding depends on the CPU) and 0.001 for Rampart |
| Detected spans (423 lines: gold, held-out, CV, edge cases) | names, companies and places identical; every number Python finds is found, and more |
| Restore: text and report, unedited and "LLM-edited" (casing, typos, rewording) | identical, except two misspelled names that only .NET restores |
| Luhn / IBAN / EU VAT validation vs python-stdnum (46,755 cases) | identical |

Fakes differ, since they are random. The tests check their properties instead: clean → restore gives back the exact original over 25 random seeds for three documents, and no real value is left in any cleaned file. Mapping files use the same format in both versions. Text and Markdown files cleaned by one version restore exactly in the other. Word files cleaned by .NET should be restored by .NET: the Python version can't read text inside hyperlinks, so it leaves those fakes in place.

### Where .NET deliberately differs

These fix leaks and restore errors found in both versions:

- **Word files:** text in hyperlinks, tracked insertions, content controls, footnotes, endnotes, comments and text boxes is anonymized too (Python skipped it). Hyperlink targets (`mailto:…`) are rewritten, and author names are removed from the file's metadata, comments and tracked changes. So is personal data in places the reader doesn't see: deleted text, alt texts, link tips, field codes, charts, SmartArt and embedded data. If a replaced value is still somewhere in the file, the result says where.
- **Repeat mentions:** a company, place or street found once is replaced wherever it appears again. Python only does this for person names.
- **Numbers:** more formats (see above). A number found once next to its label is replaced everywhere.
- **Labels and codes:** a value is read together with its label, and reference codes are found in running text (see [Detection](#detection)).
- **Fakes that fit:** English dates keep English month names, and order numbers inside links are replaced.
- **Safe fakes:** phone numbers come from the ranges that [PTS](https://pts.se/internet-och-telefoni/telefonnummer-och-adressering/telefonnummer-till-bocker-och-filmer/) (Sweden), [Ofcom](https://www.ofcom.org.uk/phones-and-broadband/phone-numbers/numbers-for-drama) (UK) and NANPA (555-01xx, North America) keep for books and films, and cards are published test cards. Numbers from other countries are random, and so are numbers in a document that uses up a range (about 95 Swedish mobiles). Fake personnummer use the birth numbers 238 and 239, as Skatteverket's test numbers do. That makes a match with a real person unlikely but not impossible: Skatteverket only guarantees the dates on its own list. Organisationsnummer, bank accounts and plates are random.
- **Restore:** a misspelled name keeps the punctuation around it, and every misspelled copy is restored. A misspelling that fits two people equally well is left alone.
- **Long lines:** very long lines are checked in overlapping pieces. If a rule still takes too long the file is refused, never passed through half-checked.
- **Fakes never collide with real words:** a fake is never a word that already occurs in the document. A fake first name "Inga" or "Mina" would otherwise turn the Swedish words "Inga" ("none") and "Mina" ("my") into names on restore.
- **Short forms:** genitive-only names ("Saga Lindqvists") reserve their base form. A short form never gets the same fake as the full name.
- **Fresh randomness:** fakes are random per session; Python used a fixed seed. Set `PSEUDO_MAKER_SEED` for reproducible output.

## Configuration

| Variable | Default | |
|---|---|---|
| `PSEUDO_MAKER_NER` | `auto` | Swedish model: `auto`, `kb`, `off` |
| `PSEUDO_MAKER_ENGLISH_NER` | `auto` | Rampart: `auto` (English paragraphs), `on` (all), `off` |
| `PSEUDO_MAKER_MODELS_DIR` | `<app>/models`, then `~/.cache/pseudo-maker/models` | where `kb-ner/` and `rampart/` are |
| `PSEUDO_MAKER_THREADS` | min(8, CPUs) | model calls at the same time, shared by all users |
| `PSEUDO_MAKER_SESSION_TTL` | `300` | seconds before an idle session is deleted |
| `PSEUDO_MAKER_SEED` | random | fixed seed for the fakes (tests only) |

## Project layout

```
src/PseudoMaker.Models   WordPiece tokenizer + ONNX token tagger (no Core dependency)
src/PseudoMaker.Docx     Word reading/writing with formatting preserved (Open XML SDK)
src/PseudoMaker.Core     detection, checksums, fakes, mapping, restore, clean/restore sessions
src/PseudoMaker.Web      ASP.NET Core API + the web UI (same API as the Python server)
src/PseudoMaker.Cli      clean / restore from the command line
tests/                   xUnit v3: golden results, annotated documents, number formats, round trips, Word, checksums
samples/                 a made-up contract to try the tool on
tools/models             build-time model export (Python, never deployed)
```

`dotnet test` runs everything. Tests that need the models use `PSEUDO_MAKER_MODELS_DIR` and skip when they aren't installed. The int8 Swedish model rounds differently on different processors, so up to four golden tests (`DetectionGoldenTests`, `TaggerGoldenTests`) can fail on a machine unlike the one that made the golden files.

## Interface design

The web UI follows the shadcn preset [`bbaQjxo`](https://ui.shadcn.com/create?preset=bbaQjxo) (Maia, Neutral, teal theme, large radius, Inter, Lucide) in plain HTML and CSS, so the service still needs no Node build and loads nothing from other hosts. `wwwroot/tokens.css` holds every colour, radius and text size; `style.css` mirrors the shadcn components. When you change the UI:

- Use the tokens, never a colour code. The `:root` and `.dark` blocks are design tokens v2 as delivered; replace them as a whole.
- Check every change in both themes. The dark theme is the class `dark` on `<html>`. The switcher (`theme.js`) follows the device until someone picks a theme.
- Status and risk text keeps the normal text colour; the colour shows only in the border and a faint tint. Risk uses the scale `--risk-1` (very low) to `--risk-5` (very high), never the brand reds, and the level is always written out. Errors and actions that discard something use `--destructive`.
- Text people need to read is `--text-sm` or larger, with at least 4.5:1 contrast and never faded with opacity. Running text is at most 65 characters wide. No monospace font.
- Tabs have one look (`.tabs`). Label/value lists sit on a grey background (`.field-list`).
- The main task fills the view. Helpers such as "Add a term" sit behind a button and start closed.
- Write in plain business language, without type codes or technical terms. New entity types get a name in `TYPE_LABELS` in `app.js`.
- Judge the layout with a long document with hundreds of findings.

## Licensing note

The project is MIT-licensed (see `LICENSE`); third-party material is listed in `NOTICE`. `src/PseudoMaker.Core/Checksums/` is a close port of [python-stdnum](https://github.com/arthurdejong/python-stdnum), which is LGPL-2.1-or-later, and includes data generated from its IBAN and Belgian bank-code tables. Have that reviewed before distributing; the alternative is to re-implement the checks from the public specifications (SWIFT IBAN registry, national VAT formats).
