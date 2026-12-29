# Vocabula - project instructions

Vocabula is a 64-bit, high-DPI Windows desktop application for terminology: creating, editing, searching,
converting and sharing termbases.  It reads and writes Trados Studio's SQLite `.ttb` termbases natively and
MultiTerm's `.sdltb` on open and explicit save, converts glossary formats, extracts candidate terms, works with
termbases in a Trados Cloud account and has an AI Assistant for terminology tasks.

Read `Docs/Design/TDD_Vocabula_v0_1_0.md` before changing anything structural.  The overall plan and the decisions
behind it are in `Docs/Vocabula_Investigation_and_Plan.md`; the format research is in `Docs/Research/`; the build
progress notes before the public release are in `Docs/Build_Progress_Archive/`.  These three are kept on the development
machine and are not in the repository (`.gitignore`).  A
`CLAUDE.local.md` beside this file, where there is one, adds instructions for that computer.

## Constraint: no dependency on Trados Studio or MultiTerm

Vocabula must install and run on a machine with neither product installed.

- Never reference, load or start any Trados, SDL or MultiTerm assembly, COM server or executable.
- File formats, sort keys, scoring and locale mapping are Vocabula's own code, written from `Docs/Research/`.
- `.sdltb` goes through Windows' own Jet 4.0 engine in a 32-bit helper, not through MultiTerm.
- Default layouts, filters, definitions and templates are Vocabula's own content, never copies of RWS resources.
- Trados Cloud goes through the Public API with the user's own credentials.
- Studio and MultiTerm are used only during development, to make test files and to check Vocabula's output.

## Repository layout

```
/
├─ Vocabula.sln
├─ vocabula/                 the application (.NET 10, WPF, x64)
│  ├─ Core/                  Log, SecretStore, SingleInstance (one vocabula per user; the termbase model and storage
│  │                         are in terminology/), SelfCheck (--check, TDD 8.1)
│  ├─ Ui/                    ThemeManager, Theme.xaml, Themes/Light.xaml, Dark.xaml and HighContrast.xaml, UiKit,
│  │                         AppSettings, LanguageManager, LibraryText, SettingsWindow, ChatText, AboutWindow, ScreenshotRunner;
│  │                         Views/ (TermbasesWorkspace and its panels), FoldPanel (folding panels, TDD 4.1),
│  │                         EntryRenderer, EntryView and EntryLayout (the entry's layout and folding, TDD 4),
│  │                         EntryEditor, OpenTermbases, TermbaseSelection, WorkingCopies, Zoom,
│  │                         ShortcutTable and Shortcuts (every keyboard shortcut, TDD 4.4),
│  │                         HelpWindow, HelpMarkdown, HelpContent and HelpExport (help, TDD 11),
│  │                         FileTypes (what opens .ttb and .sdltb, TDD 4),
│  │                         MessageDialog (the message box), AccessibilityReport (TDD 6.4),
│  │                         TermbaseDefinitionWindow and TermbaseTemplates (new termbases and definitions, #50),
│  │                         LanguageFlag and Flags/ (the flags beside languages, drawn from flag-icons, #54),
│  │                         BatchWindow (batch changes, #51), Views/DuplicatesPanel (duplicates, #52, #93), Views/ReadinessPanel (ready for AI translation, #62, #91),
│  │                         Views/TranslationCheckPanel (translation check, #63, #93), GlossaryWindow (glossary documents, #18), HistoryWindow (change history, #20),
│  │                         FilterWindow (filters, #53), InputModelWindow (input models, #65),
│  │                         ImportWindow and ExportWindow (MultiTerm XML and spreadsheets, #81, #82),
│  │                         AssistantPane and SettingsWindow.Assistant (the Assistant, #18), Views/Extract* (the
│  │                         Extract workspace, #16), SettingsWindow.Cloud and CloudText (Trados Cloud, #17),
│  │                         Views/Cloud* (the Cloud workspace, its windows and screenshot samples, #17), Views/Convert* (the
│  │                         Convert workspace, #19, and its field list, #83),
│  │                         SettingsWindow.Mcp and McpHelperWindow (other MCP servers, #22),
│  │                         TextDirection (which way a text reads, no WPF, TDD 6.2, #141),
│  │                         ThemeFile and ThemeContrast (themes of the person's own and the contrast pairs, no WPF),
│  │                         ThemeEditorWindow and SettingsWindow.Themes (the Themes page, TDD 5.3, #21)
│  ├─ Ai/                    the Assistant (TDD 12, #18), no WPF: AssistantSession (the request loop), ChatProviders,
│  │                         Ollama, ContextFit, ToolGroups, ChatItems, ConversationStore, AssistantSettings,
│  │                         TokenCost (prices and costs, TDD 12.7); Tools/ (TermTools: the terminology tools, EntryJson,
│  │                         TermIds), Server/ (McpServer, McpRelay), Extraction/ (term extraction's model steps, #16),
│  │                         Mcp/ and ToolBudget (other MCP servers' tools for the Assistant, TDD 12.9, #22)
│  ├─ Cloud/                 the Trados Cloud client and accounts, cloud termbases, their mapping to .ttb, the
│  │                         transfers and working copies (TDD 13, #17), no WPF and no interface text
│  ├─ Updates/               update check, download, signature check and the update window (TDD 10)
│  ├─ Help/en/               the help pages, Markdown (TDD 11)
│  ├─ Resources/             Strings.resx (every user-visible string) and Strings.<culture>.resx for ten
│  │                         languages (TDD 6.1), Vocabula.ico
│  ├─ App.xaml / MainWindow.xaml   start-up and command line, top bar, workspaces, Assistant panel, status bar
│  ├─ app.manifest           per-monitor V2 DPI, long paths, Windows 10/11
│  ├─ Vocabula.iss           Inno Setup installer script
│  ├─ Installer/             Languages.iss (the installer's languages and vocabula's own texts in them, TDD 6.1, #23)
│  │                         and ChineseSimplified.isl (Inno Setup's official translation, unmodified)
│  └─ Vocabula.csproj
├─ terminology/              Vocabula.Terminology: entry and definition model, termbase storage, search and the
│                            Snowball stemmers in Search/Stemming, Extraction/ (term extraction's readers,
│                            candidates, pairing and the checks of the model's answers, TDD 9.14, #16), and
│                            Exchange/ (MultiTerm XML, .xdt, spreadsheets, and import's compare step, TDD 9.15
│                            and 9.16, #81, #82) (no UI)
├─ jet/                      Vocabula.Jet.exe, the .sdltb helper (.NET Framework 4.8, x86; TDD 3)
├─ tests/Vocabula.Tests/     xUnit v3 tests: the terminology library, the interface strings, the palettes' contrast,
│                            the update client, the shortcut table, the help pages, the single-instance hand-over,
│                            the flags, filters, search (Best match) and the stemmers, input models, the Assistant
│                            and its tools and MCP server (compiled in from vocabula/Ai with Strings.resx), term
│                            extraction, the Trados Cloud client (compiled in from vocabula/Cloud), theme files
│                            (compiled in from vocabula/Ui/ThemeFile.cs and ThemeContrast.cs), the direction of text
│                            (compiled in from vocabula/Ui/TextDirection.cs), the installer's languages,
│                            the check of the published program (compiled in from vocabula/Core/SelfCheck.cs)
├─ global.json               selects the Microsoft Testing Platform for dotnet test
├─ Docs/                     plan, research, design record (artwork and the flag set in Design/), changelog,
│                            build progress
├─ tools/make-icon.ps1       makes the icon from the drawing in Ui/Theme.xaml (Windows PowerShell 5.1)
├─ tools/FlagConvert/        turns the flag SVGs in Docs/Design/Flags into Ui/Flags drawings (not in the solution)
└─ Releases/                 installers (untracked)
```

## Build

```
dotnet build Vocabula.sln -c Debug -v minimal --nologo
```

The build is clean: 0 warnings, 0 errors.  Keep it that way.

Tests: `dotnet test --project tests\Vocabula.Tests`.  Set `VOCABULA_TESTDATA` to the test data folder (outside the
repository, kept on the development machine) to run the tests that read real
termbases; without it they are skipped.  New behaviour in the terminology library comes with tests.  CI (the
"Build and test" check on every pull request) runs them without test data:
`dotnet test --project "tests/Vocabula.Tests/Vocabula.Tests.csproj" -c Release -p:TreatWarningsAsErrors=true`.
It then publishes vocabula and runs `--check` on the published program (TDD 8.1).

Command line: `--workspace <Termbases|Convert|Extract|Cloud>`, `--theme <light|dark|system|name>` (a name chooses one of
the person's own themes), `--theme-editor` (the theme editor, for check pictures), `--assistant` (with an invented
exchange in check pictures and reports),
`--language <code>` (de, ja, ar…, not saved), `--noautoupdate`, and termbase file paths to open.
`--edit`, `--search text`, `--source name` and `--all` set up the Terms panel for check pictures (TDD 8), and
`--entry-view terms|termfields|full` and `--entry-fields above|below|beside|off` its entry's layout.
`--export-help <folder>` writes the help pages as HTML and exits.  `--definition new|multilingual|edit` opens the New termbase window or the chosen termbase's definition, `--batch change|pattern|delete` the Batch window with an example sentence, `--duplicates groups|merge` the Duplicates panel, `--readiness` the Ready for AI translation panel, `--translation-check` the Translation check panel, `--glossary` the Glossary document window, `--history termbase|entry` the History window, `--filter edit|list` the Filter window or a filter chosen in the Terms panel, `--input-model edit|new` the Input model window or a new entry started from an example model, `--import <file>` the Import window with that file compared, `--update <file>` the Update from file window with that file compared and `--export [xml|excel|csv|txt|tbx3basic|tbx3min|tbx3core|tbx2basic|tbx2|tbx2002|utx|tmx]` the Export window, and `--extract <file>` (with `--source <code>` and
`--extract-select <term>`) the Extract workspace with that source run by statistics, `--extract-add studio|cloud|files`
its Add sources window on that tab, `--extract-stop-words` (with `--extract`) its Stop words window, `--extract-memory` (with `--extract`) its translation
memory lookup window, and
`--extract-open <file>` the Extract workspace with that extraction opened, and `--convert <file>` (again for more) the
Convert workspace with those files converted (`--convert-merge <language>` merged by a term in it, `--convert-filter
<text>` filtered, `--convert-fields` the Fields window on their list instead), for check pictures and reports.  `--zoom 200` zooms for one run (not saved).  `--high-contrast` uses the high-contrast palette for one run.
`--mcp-relay` relays MCP between standard input and output and the running vocabula's server, with no window (for Claude Desktop; TDD 12).  `--check` checks the published program with a termbase of its own, with no window, and ends with exit code 0 or 1; pipe its output so that PowerShell waits for it (`| Out-Host`; TDD 8.1).  `--a11y-report <file>` runs like `--screenshot` and writes the accessibility report instead (TDD 6.4).  `--screenshot <png>` opens the window behind the others, draws, saves its picture and exits without reading or
writing settings or the log; `--size 1280x800` and `--scale 2` go with it.  Pictures go in `vocabula/shots/`
(untracked).

The version is `<Version>` in `vocabula/Vocabula.csproj` and four lines of `vocabula/Vocabula.iss`.
Installer: `dotnet publish vocabula/Vocabula.csproj -c Release -r win-x64 --self-contained true`, then
`& "C:\Program Files (x86)\Inno Setup 6\ISCC.exe" vocabula\Vocabula.iss`, for trying out only.  Releases are made with
multifariousRelease, start to finish: it writes the version and the changelog heading, makes and merges the release
pull request, builds, signs, publishes to WordPress and GitHub, and tags.  Keep new changelog entries under a heading such
as `## <next version> - unreleased`.

## Working rules for this project

- Documentation is updated with the code: a change to a format, model or user-visible behaviour updates the TDD in
  the same slice, and so is its help page in `vocabula/Help/en/` (TDD 11; `HelpTests` check the links).  Each session
  ends with a build progress note in `Docs/Build_Progress/`.
- Every user-visible string goes in `Resources/Strings.resx` (keys `Component_Purpose`).  Never hard-code UI text.
  A new string goes into all ten `Strings.<culture>.resx` too, following `Docs/Research/Interface_Glossary.md`;
  the tests fail on a missing translation or a changed placeholder.  Translations are unreviewed (TDD 6.1).
- The terminology library and the update client hold no interface text: they report codes with values, which the
  application words from the resources (TDD 6.3).  A new code needs its string; a test checks every code has one.
- Each issue has a branch `feature/`, `fix/`, `docs/` or `chore/` plus its number, and a pull request with
  `Closes #<n>` (the Guard check fails without both).  Move the issue's card on the project board to In Progress when
  work starts; GitHub moves it to Done on merge.
- NuGet packages allowed: `Microsoft.Data.Sqlite` and `DocumentFormat.OpenXml`, and for the tests only `xunit.v3`,
  `xunit.runner.visualstudio` and `Microsoft.NET.Test.Sdk`.  Ask before adding any other.
- Colours come from `Ui/Themes/Light.xaml` and `Dark.xaml` through `DynamicResource` (or `UiKit.Themed` in code).
  Every key must be in both files and in `HighContrast.xaml` (as a system colour), and a new pair drawn together goes
  into `ThemeContrast.Pairs` (TDD 6.4).  A new key a theme may set goes into `ThemeKeys` with its name and
  description strings (TDD 5.3).  Fonts and their sizes come from `ThemeManager` through `DynamicResource` (`UiFont`,
  `UiFontSize`, `CaptionSize`…; TDD 5.3): a new window calls `UiKit.Typeface(this)`, never sets `FontFamily` itself.
- A keyboard shortcut is a command in `Ui/ShortcutTable.cs` (id, name string, scope, default), handled through
  `Shortcuts.Matches` or `Shortcuts.Run` and shown with `Shortcuts.Show`; never test a key in a handler (TDD 4.4).
- Messages and questions use `MessageDialog.Show`, never `MessageBox.Show` (TDD 6.4).  A control without visible text
  gets `AutomationProperties.Name`; `--a11y-report` finds any that don't.
- Own graphics only: icons are the line geometries in `Ui/Theme.xaml`.  No logos, artwork or brand names from
  other programs.  The Vocabula mark, icon and palette are the person's own artwork in `Docs/Design/Artwork/`
  (TDD 5.1); drawings in the theme are made from those SVGs, and `tools/make-icon.ps1` is run again after a change.
  One agreed exception (#54, TDD 5.2): the flags beside languages are the open flag-icons set (MIT), its SVGs and
  licence in `Docs/Design/Flags/`, turned into drawings in `vocabula/Ui/Flags/` by `tools/FlagConvert` (run by hand
  when the set is updated), credited in About and `vocabula/ThirdPartyNotices.txt`.
- The name as people see it is "vocabula", lowercase, even at the start of a sentence: every interface string, the
  file properties, the installer and shortcuts (TDD 1, #43; a test checks the strings).  File, folder, assembly and
  namespace names keep `Vocabula`.
- Vocabula is never described as a copy or rebuild of another program.  File formats are named (`.sdltb`, `.ttb`,
  TBX, MultiTerm XML) because Vocabula reads and writes them.
- Test data is invented or made by the developer for testing.  No customer termbases in the repository.

## Things that will catch you out

- **The Assistant's code has no WPF.**  `vocabula/Ai/` is compiled into the tests with `Core/Log.cs`,
  `Core/SecretStore.cs` and `Strings.resx` (the test project generates its own `Strings` class).  Anything that needs
  WPF (LanguageManager, LibraryText) reaches it through the hooks in `AssistantText`, which the main window sets.
  Tool descriptions and the system prompt are for the model and stay English in code; titles, approval sentences and
  change lines are interface strings.  Every new tool gets a group (`ToolGroups`), or a small model is sent it always.

- **`Strings` and the XAML build.**  WPF compiles a temporary assembly for the XAML before the main compile, and
  that pass skips resource generation.  The `GenerateStringsBeforeCompile` target in the csproj generates the
  `Strings` class first; don't remove it.
- **`MainWindow` inside `App`.**  `Application.MainWindow` hides the class name; use `Vocabula.MainWindow` there.
- **XML comments** in XAML cannot contain two hyphens, so never write a command-line option in one.
- **`dotnet test` and the Microsoft Testing Platform.**  Name the project with `--project`, and make warnings errors
  with `-p:TreatWarningsAsErrors=true`: `-warnaserror` is passed on to the test application, which refuses it and
  runs no tests.
- **Right to left.**  Arabic and Hebrew mirror whole windows (`LanguageManager.Prepare` in every window's
  constructor).  Left-to-right values inserted into a translated sentence go through `LanguageManager.Data`; paths
  and addresses use `.LeftToRight()`; icons don't mirror except those made `.Directional()` (TDD 6.2).
- **Update key.**  The public key in `Updates/UpdateService.cs` is under id `ms-2026-1`, the same id as
  multifariousStudio's key (the plugin keeps ids per product).  The private key never enters the repository.
- **The .sdltb helper.**  `jet/` is .NET Framework 4.8 x86, referenced by the library with
  `ReferenceOutputAssembly="false"` and copied as content beside the app and tests.  Publishing with `-r win-x64`
  restores it for win-x64 too, hence `RuntimeIdentifiers` in its csproj; it always builds for win-x86.  Its stream
  format (`jet/JetProtocol.cs`) is compiled into both sides.  Test `.sdltb` files are always copied first: Jet writes
  a lock file beside the file it opens.  The solution doesn't build `jet/` itself (no Build.0 lines for it in
  `Vocabula.sln`); the library's reference builds it, with `OnlyReferenceAndBuildProjectsEnabledInSolutionConfiguration`
  false.  Built both ways, the two builds ran side by side and fought over `jet\obj\…\Vocabula.Jet.exe`.
