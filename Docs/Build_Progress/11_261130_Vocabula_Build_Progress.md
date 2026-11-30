# Vocabula build progress 11, 30 November 2026: updating a termbase from a changed file (#15)

## Kickoff prompt for the next session

Read `CLAUDE.md`, `Docs/Design/TDD_Vocabula_v0_1_0.md` and this note.  Check whether #15's pull request is merged and
the main checkout is level with `origin/main`.  Then go through the hand checks below with the person and take the next
open issue.

## Agreed

- An Update from file window of its own, on the termbase's right-click menu and in Termbase details, rather than a mode
  of the Import window.
- A file that holds part of each entry (a spreadsheet with some columns) replaces only what it holds; everything else
  in the entry stays.

## Done

- `Exchange/TermbaseUpdate.cs`: `FileCoverage` (what a file holds: everything for MultiTerm XML, a spreadsheet's
  columns otherwise) and `Cover`, which builds the termbase's entry with the covered parts taken from the file and
  leaves unchanged fields where they are, so an unedited export compares as the same; `EntryDiff` and
  `EntryDifference` for the review.
- `TermbaseImport.Compare` takes a coverage, and `ImportMatch.NumberThenTerm` matches on the entry number, then on a
  term for rows without one.
- `TtbTermbase.ApplyUpdate`: accepted new and changed entries and chosen deletions in one transaction, each checked
  against what the review showed; Undo brings deleted entries back.
- `Ui/ExchangeFile.cs`: the file box, Columns section and separator taken out of the Import window and shared.
- `Ui/UpdateWindow.cs`: the summary, the grouped review with tick boxes and All/None, the differences of the chosen
  entry, Update with a question before deleting, progress and Stop, Undo in the status bar.  The matching language
  starts at the spreadsheet's first terms column.  `--update <file>` for check pictures.
- 34 `Upf_` strings in English and the ten translations (unreviewed).  `Upd_` was already the update window's.
- Six tests in `TermbaseUpdateTests`.  TDD 4 (the menu, Termbase details, the window) and a new 9.17; the help page's
  "Updating from a changed file"; the changelog under `## 0.1.3 - unreleased`; CLAUDE.md's command line.

## Checked

- Build clean.  The full test suite with test data: 533 tests, 520 passed, 13 skipped, none failed.
- A picture with `--update` on a copy of the dog breeds termbase and an edited CSV (EN and DE columns, three entries
  changed, two rows added, one entry removed): 17 entries in the file, 3 changed, 2 new, 1 only in the termbase, 12 the
  same.  The first picture showed the matching language as Afrikans, the termbase's first; it now follows the file.

## Hand checks still to do

- Update from file on a real edited Excel export with field columns, accepting some changes and not others, then Undo.
- Ticking an entry under Only in the termbase: the question, the deletion and Undo bringing it back.
- Editing an entry in the Terms panel between comparing and updating: the refusal and the new comparison.
- A MultiTerm XML file.
- Right to left (Arabic or Hebrew) and high contrast, which weren't pictured.

## Follow-ups

- The review lists every changed entry; for a file with thousands of changes the list isn't virtualised.
- The Import window's "Match entries with the same entry number" overlaps with this window for exported spreadsheets;
  the help now points to Update from file for that case.
