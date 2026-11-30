# Vocabula build progress 25, 30 November 2026: Convert format settings and pictures (#81)

## Kickoff prompt for the next session

Read `CLAUDE.md`, TDD 4.6 and 9.19 and notes 24 and 25.  Check whether #81's pull request is merged.  Next is Convert
step 2: a field mapping shown before converting (the input's languages and fields recognised; renamed, merged, given a
level and type, or left out), saved with the preset.

## Agreed

- Step 1 of the Convert work: settings for each format, pictures out and back in, and the log saying what a format
  leaves out.

## Done

- `Exchange/Pictures.cs`: naming (`Name`), writing (`Write`), carrying between termbases (`Carry`), finding and
  attaching from a `media_` folder (`FieldsWithFiles`, `Attach`) and a `Store` for merges.
  `TtbTermbase.RewriteAsIs` for a working copy.
- `ConvertOptions.Sheet` (`SheetOptions`) and `.Pictures`; `SheetWriteOptions.Tags`; `ConvertedFile.Pictures`,
  `PicturesLeftOut`, `FieldsLeftOut`.  `DefinitionOf` takes the picture fields.
- Pictures were lost converting a termbase to a termbase and when merging; both keep them now.
- After trying it: dog breed names' entries hold their fields in the opposite order to its definition, and a round
  trip through Excel came back in the definition's order.  Spreadsheet columns now follow the order the entries hold
  their fields (`Spreadsheet.FieldOrder`), in Export too; the round trip keeps the order.
- Convert workspace: Format settings under Convert to, kept with presets; three new log lines.
- 11 strings (the Export window's three reused); help, TDD 4.6 and 9.19, changelog.

## Checked

- Build clean.  `ConvertPicturesTests` (10); full suite: the known local failure only.  A picture of the Convert
  workspace with the format settings.
- dog breed names.ttb (16 pictures) to Excel and TBX v3 Basic and back: all 16 in an Image picture field; to .sdltb.

## Hand checks still to do

- The .sdltb made from dog breed names opened in MultiTerm or Studio, with its pictures.

## Follow-ups

- Pictures into a master termbase when merging aren't carried yet.
