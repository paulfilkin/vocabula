# Vocabula build progress 15, 30 November 2026: the Convert workspace (#19, part 1)

## Kickoff prompt for the next session

Read `CLAUDE.md`, `Docs/Design/TDD_Vocabula_v0_1_0.md` (4.6 and 9.19) and notes 12 to 15.  Check whether #19's pull
request is merged and the main checkout is level with `origin/main`.  Go through the hand checks below; #57 (merging
and the content filter) is part 2.

## Agreed

- #19 in two parts: this one the workspace and batch conversion; merging and the content filter as #57.
- Conversion through a termbase: each input read into a `.ttb` in a work folder, written by the existing writers.

## Done

- `Exchange/Converter.cs`: `ConvertFormat` (fourteen formats), `ExistingFiles`, `ConvertOptions`, `ConvertedFile`,
  `Converter.Convert`, `DefinitionOf`, `OutputPath`, `FilesIn`, `CanRead`.  `TermbaseError.ImportNoLanguageColumns`
  and `ConvertNoLanguage`.
- `Ui/Views/ConvertWorkspace.cs` and `ConvertSettings.cs`: Files, Output and Log panels; presets; drop and add; the
  log saved beside the outputs.  `ShortcutScope.Convert` with Convert (F5) and Add files (Ctrl+O).
- `--convert <file>` for check pictures.
- 50 strings in all eleven files; help `convert.md`; TDD 4.6 and 9.19; changelog; CLAUDE.md.
- The choice of what happens to existing files is an option of the output (number, replace, skip), kept in presets,
  rather than a question at each run.

## Checked

- Build clean.  Thirteen tests in `ConverterTests`.
- A picture of three files converted to Excel (a CSV, a broken TBX reported in the log, a .ttb), dark.
- Converting a `.ttb` read it in place at first and left `-wal` and `-shm` beside it; it now works on a copy, and a
  test checks the input is left alone.

## Hand checks still to do

- Dropping files and folders; Add folder with several folders; presets saved, chosen and deleted.
- `.sdltb` in and out (needs the Jet helper); a large TMX or Excel file's time.
- Bilingual output with an empty target on a many-language termbase.
- The log file opened; right to left and high contrast.

## Follow-ups

- #57: merging and the content filter.
- No column mapping for a spreadsheet whose columns aren't recognised; Import's Columns section could be offered.
