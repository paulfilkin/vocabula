# Vocabula build progress 16, 30 November 2026: merging and the content filter (#57)

## Kickoff prompt for the next session

Read `CLAUDE.md`, `Docs/Design/TDD_Vocabula_v0_1_0.md` (4.6 and 9.19) and notes 12 to 16.  Check whether #57's pull
request is merged and the main checkout is level with `origin/main`.  Go through the hand checks below and in notes
12 to 15, then take the next open issue (#18, #20, #21, #23 to #25).

## Done

- `Exchange/ContentFilter.cs`: Glossary Converter's filter syntax (paths, `=` `==` `!=` `!==` `<` `>`, `*any*`,
  `*none*`, NOT before AND before OR, brackets), `IsLanguage`, `TermbaseError.ConvertFilterInvalid` with the place.
- `Converter`: `ConvertOptions.Filter` (entries left out before the termbase, or deleted from a termbase's copy);
  `Converter.Merge` with `MergeOptions` (keep every entry, by term, by field; regional varieties as one; a master
  .ttb or .sdltb through import); `ConvertedFile.Filtered` and `Combined`.
- The Convert workspace's Merge section and Content filter box (checked as typed); merged runs logged per file and
  for the output; the master asked about first.
- `--convert-merge <language>` and `--convert-filter <text>` for check pictures.
- 17 strings in all eleven files; help (`convert.md`: merging and the filter's syntax); TDD 4.6 and 9.19; changelog;
  CLAUDE.md.

## Checked

- Build clean.  Thirteen tests in `ConvertMergeFilterTests`.
- A picture of two CSVs (en-GB and en-US) merged by German terms with regional varieties as one and filtered by
  `German.Term = *any*`: one entry filtered out, one combined, three written to `gb_merged.xlsx`.

## Hand checks still to do

- A master .sdltb (written again through the Jet helper); a master .ttb open in the Termbases workspace at the time.
- A large merge by term (union-find over many entries); filters on dates in other formats.
- The Merge section in right to left and high contrast.

## Follow-ups

- Merging by field into a master termbase adds the entries without matching them (import matches by number or term).
- The filter is typed; a builder like the termbase filters' (#53) could come later.
