<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="Docs/Design/Artwork/Creative/vocabula_banner_colour.jpg">
    <img src="Docs/Design/Artwork/Creative/vocabula_banner_light.jpg" width="760" alt="The vocabula mark, a faceted teal hexagon around an orange triangle, beside the name vocabula and the words intelligent terminology extraction and management">
  </picture>
</p>

<p align="center">
  <strong>Terminology for translators: create, edit, search, convert and share termbases.</strong>
</p>

<p align="center">
  A Windows desktop application that works with Trados Studio's <code>.ttb</code> and MultiTerm's <code>.sdltb</code> termbases.
</p>

<p align="center">
  <a href="https://github.com/paulfilkin/vocabula/releases/latest">Download</a> ·
  <a href="vocabula/Help/en/index.md">Help</a> ·
  <a href="Docs/Design/TDD_Vocabula_v0_1_0.md">Design</a> ·
  <a href="CONTRIBUTING.md">Contributing</a>
</p>

## Why

Termbases are where a translator's or a company's terminology lives, and most of them are locked inside the tools that made them.  Opening one, fixing a few hundred entries, merging two of them, or getting a glossary out of a spreadsheet and into a termbase usually means the right program on the right machine.

vocabula reads and writes the files themselves.  A `.ttb` is opened and edited in place, an `.sdltb` through a working copy, and a termbase in a Trados Cloud account through the Public API with your own credentials.

## The screens

<p align="center">
  <img src="Docs/images/termbases-light.png" width="49%" alt="The Termbases workspace in the light theme: a dog breed termbase open, its English terms listed alphabetically, the Akita entry with its photograph and backstory, and the termbase's sixteen languages and thirteen fields">
  <img src="Docs/images/termbases-dark.png" width="49%" alt="The same Termbases workspace in the dark theme">
</p>

<p align="center"><em>The Termbases workspace, in the light and dark themes.</em></p>

<p align="center">
  <img src="Docs/images/extract.png" width="98%" alt="The Extract workspace: an article on working dogs run by statistics, its candidate terms listed with occurrences and scores, and for the chosen term, exercise needs, its forms in the text and the segments it occurs in">
</p>

<p align="center"><em>Term extraction: candidate terms from an article, with the segments each one occurs in.</em></p>

## What it does

- **Opens and edits termbases.**  `.ttb` natively, `.sdltb` through a working copy saved back on request, several at once, with each stage of a large file's opening shown and a way to stop it.  Browse the terms, read each entry with its fields, images, cross-references and history, and edit it in place.
- **Finds terms.**  Best match (word forms, typos, accents and case all at once), exact, wildcard, fuzzy and full-text search, in one language or all, in one termbase or every open one.
- **Shapes termbases.**  New termbases from templates or a definition file, and their languages, fields, picklists and entry structure changed later.  Input models for new entries, filters that Trados Studio and MultiTerm read too, batch changes with a preview and Undo, duplicates found and merged, files compacted.
- **Imports and exports.**  MultiTerm XML with its `.xdt` definition, Excel, CSV, tab-separated text, OpenDocument, TBX (every version read; v3, v2 and 2002 written), UTX and TMX.  An import is compared with the termbase first and says what it will do: entries added, or matched on entry number or term and then merged, overwritten or left.  Spreadsheets are mapped column by column, and exports carry entry numbers, so an edited spreadsheet goes back onto the entries it came from: Update from file lists each difference and writes only the ones you tick.
- **Converts glossaries.**  Many files at once between any of those formats and termbases, with presets, bilingual output, merging into one file or a master termbase, a content filter, and a log.
- **Checks termbases.**  Whether a termbase is ready for translation with an AI model (status values, definitions, term forms, language codes), and whether a translation service you connect applies its terms.
- **Keeps a change history.**  Every entry vocabula adds, changes or deletes in a `.ttb` is recorded in the file: who, when and what changed, side by side, grouped by date, with restoring, exporting, and a flag where another program changed the entry since.
- **Makes glossary documents.**  A Word glossary for a customer, with a cover page, the languages, fields and labels you choose, a dictionary or a table, and your formatting, saved as layouts.
- **Extracts terms.**  Candidate terms and their translations from documents, Trados Studio projects, Trados Cloud projects and translation memories, by statistics and, if you choose, a language model, with each step's progress and cost shown as it runs; reviewed, then added to a termbase.
- **Works with Trados Cloud.**  An account's termbases listed, searched, downloaded, uploaded and edited through a working copy, with changes made elsewhere in the meantime held back for you to decide.
- **Has an Assistant.**  Ask a language model about your termbases and have it change them, each change approved and revertible.  It can also use the tools of other MCP servers you connect, such as machine translation, dictionaries or Trados, set up by hand, imported from Claude Desktop and similar programs, or with the MCP Helper.  vocabula's own tools are served over MCP to Claude Desktop and other clients.
- **Speaks your language.**  The interface is in English, German, Spanish, French, Italian, Japanese, Korean, Russian, Chinese, Arabic and Hebrew, with Arabic and Hebrew right to left.  Light, dark and high-contrast themes, zoom, keyboard shortcuts you can change, and screen reader support throughout.

## Getting started

You need Windows 10 or 11, 64-bit.  The installer includes everything else.

1. Download `VocabulaSetup-<version>.exe` from the [latest release](https://github.com/paulfilkin/vocabula/releases/latest) and run it.
2. Open a termbase with the folder button in the Termbases panel, or make a new one with the plus button.
3. Press F1 anywhere for help on what you are looking at.

vocabula checks for updates itself and installs them when you say so.

## Building from source

You need the .NET 10 SDK.  The `.sdltb` helper also needs the .NET Framework 4.8 targeting pack, which Visual Studio's .NET desktop workload includes.

```powershell
git clone https://github.com/paulfilkin/vocabula.git
```

```powershell
cd vocabula
```

```powershell
dotnet build Vocabula.sln -c Debug
```

```powershell
dotnet test --project tests\Vocabula.Tests
```

The tests that read real termbases are skipped unless `VOCABULA_TESTDATA` names a folder of them.

The solution has four projects: `vocabula\` the application (WPF), `terminology\` the termbase model, storage, search and exchange formats with no interface, `jet\` the 32-bit helper that reads and writes `.sdltb` through Windows' own Jet engine, and `tests\` the xUnit tests.  [CLAUDE.md](CLAUDE.md) and the [design](Docs/Design/TDD_Vocabula_v0_1_0.md) describe the rest.

## Status

vocabula is in its first releases; the [changelog](Docs/CHANGELOG_Vocabula.md) says what each one brings.  It runs on Windows only.  The interface translations were made with an AI model and have not yet been reviewed by native speakers.  Bugs and ideas are welcome as [issues](https://github.com/paulfilkin/vocabula/issues/new/choose).

## Documentation

- [Help](vocabula/Help/en/index.md): the help pages the application shows with F1.
- [The design](Docs/Design/TDD_Vocabula_v0_1_0.md): the technical design, and what was built from it.
- [Changelog](Docs/CHANGELOG_Vocabula.md): what each version brings.
- [Contributing](CONTRIBUTING.md) and [Working with Git](Docs/Working%20with%20Git.md): how changes get in, and the commands for each step.

## Trademarks

Trados Studio, MultiTerm and Trados Cloud are trademarks of RWS.  vocabula is an independent program, not made, endorsed or supported by RWS.  It names their file formats because it reads and writes them.

## Licence

[MIT](LICENSE).  Copyright © 2026 multifarious.  The flags beside languages come from [flag-icons](https://github.com/lipis/flag-icons) (MIT); see [ThirdPartyNotices.txt](vocabula/ThirdPartyNotices.txt).
