# Vocabula build progress 22, 30 November 2026: change history (#20)

## Kickoff prompt for the next session

Read `CLAUDE.md`, `Docs/Design/TDD_Vocabula_v0_1_0.md` (9.23, the Change history window in 4) and notes 21 and 22.
Check whether #20's pull request is merged and the main checkout is level with `origin/main`.  Go through the hand
checks below; the Studio check decides whether the table can stay in the file as it is.

## Agreed

- Recording, viewing with field-level differences, restoring, exporting (Excel, CSV, HTML) and a keeping setting, as
  #20 describes.
- `.ttb` only: nothing is recorded for an `.sdltb` (its working copy) or a Trados Cloud termbase, since everything is
  converted to `.ttb`.
- The text before each change is kept, not the text after: the text after is the next change's before, or the entry as
  it is now, with a fingerprint to tell when another program changed it in between.  An add stores no text.  Keeping
  the text after too (so another program's change would show its own before and after) was considered and left for now.
- After trying it with Studio: changes followed by another program's are flagged in the list with who and when (from
  the entry's own modification), with a filter; the list groups by day, week, month or year; empty cells say (new) or
  (removed); Open entry became Show in Terms panel and brings the main window forward.

## Done

- `Storage/History.cs` (kinds, sources, keeping, records, queries, `TermbaseHistory.From`) and
  `Storage/TtbTermbase.History.cs` (the `vocabulaHistory` table, recording, keeping, reading, `RestoreEntry`).
- Recording in `WriteEntry` and `DeleteRows`, each write method starting a change; `DeleteEntry`, `DeleteEntries` and
  `UndoBatch` take the user.  The Assistant's tool runs, Extract's add and Duplicates' delete set their source.
- `EntryDiff.Between` (9.17) now lists a new or removed term's fields too; the Update from file window shows them.
- `Exchange/TableExport.cs`; the spreadsheet writer takes a plain table.
- `Ui/HistoryWindow.cs`; Changes in the entry toolbar, Change history… in Termbase details and a row's right-click
  (`.ttb` only); Settings › General › Change history; `--history termbase|entry`.
- 68 strings in all eleven files; help `change-history.md` with links from the index, Termbases workspace, Editing
  and Settings; TDD 4, 9.4, 9.17 and 9.23; changelog; CLAUDE.md.

## Checked

- Build clean.  Thirteen tests in `HistoryTests`; `TermbaseUpdateTests` still pass with the wider comparison.  Full suite:
  the known local failure only.
- Pictures of the termbase's window grouped by day (light) and entry 5's (dark, flagged after the Studio edit) on a copy
  of Vocabula sample with seven changes made through the library; the accessibility report finds no problems.  The
  first picture showed the Today heading chosen instead of the newest change (an empty "chosen before" matched the
  heading); fixed.

## Hand checks still to do

- Done by the person: Studio opened the sample with the table, an entry was edited there, and the table was left in
  place.  Studio's modification date looked an hour behind local time (19:33 against a file saved at 20:33): it may write
  UTC where Vocabula and MultiTerm write local time.  To check with a second edit before converting anything.
- The Settings section (not pictured: there is no option to show Settings for a picture).
- An IATE-sized termbase: the time of a large import or batch with recording on, and the file's growth.
- Restore, Export and folding from the window by hand.

## Follow-ups

- Whether Studio writes history dates in UTC (above); if so, a note in the research and perhaps converting on read.
