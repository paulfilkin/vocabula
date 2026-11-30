# Vocabula build progress 26, 30 November 2026: Convert's field list (#83)

## Kickoff prompt for the next session

Read `CLAUDE.md`, TDD 4.6 and 9.19 and notes 25 and 26.  Check whether #81 (PR #82) and #83 are merged; #83's branch
was made from #81's.

## Agreed

- Step 2 of the Convert work.  First built as a "found, becomes" mapping (renaming, merging, retyping); after trying it,
  the person wanted round trips, the main use, done as Glossary Converter does them: one field list that describes the
  glossary by the names in its files and works both ways.  Renaming dropped; field types and content (with picklist
  values) set per name; a language picker with neutral and regional languages.
- Presets: one set saved going from .ttb to Excel was missing when the person came back.  It couldn't be reproduced: a
  preset saved, vocabula closed and opened again, and the preset was there, and the log has no failed save.  A
  possible cause found on the way: closing while maximised can store the window position as infinity, which makes
  every later save fail; to fix on its own branch, with log lines for presets saved and deleted.

## Done

- `Exchange/FieldList.cs`: the list, its definition for reading, applying it to entries and types, the column order,
  the survey and its type guesses.  `Converter`: `ConvertOptions.Fields` in reading (spreadsheets by the list, with the
  separator chosen), termbase inputs, merging and writing spreadsheets; `Converter.Survey` takes the options.
- `Ui/Views/ConvertFieldsWindow.cs` and `ConvertWorkspace.Fields.cs`; `--convert-fields`.  The mapping table and its
  25 strings removed; 38 strings in all eleven files.
- Help, TDD 4.6 and 9.19, changelog, CLAUDE.md.

## Checked

- Build clean.  `FieldListTests` (6) with the converter tests.  The Fields window pictured on dog breed names (16
  languages and the Image field as Media); its accessibility report finds no problems.

## Hand checks still to do

- The language picker, Content… with picklist values, Add…, and a preset with a list used for a .ttb to Excel and back.

## Follow-ups

- The window position stored as infinity when closing maximised; log lines for presets saved and deleted.
