# Vocabula build progress 06, 30 November 2026: termbase counts after writes (#27)

## Kickoff prompt for the next session

Read `CLAUDE.md`, `Docs/Design/TDD_Vocabula_v0_1_0.md` and this note.  #27 is on `fix/27-termbase-counts` waiting
for review.  Next candidates: #30 (progress and Cancel while a large `.sdltb` opens) and #26 (redrawing after a move to
another monitor).

## Done

- #28 merged (#34).
- #27: the cause was wider than the issue said.  An open termbase's summary (entry count, term count per language)
  was read when it opened and when its definition changed, and never after entries were written, by any route; the
  Assistant's writes read it again but nothing redrew the panels.  `OpenTermbases` now follows every open
  termbase's `Written`, gathers the summary again on a background thread 400 ms after the last write, and raises
  `SummaryChanged`; the Termbases panel and Termbase details redraw on it.  TDD 4 (Termbases workspace), changelog.
- Tests: 517, 504 passed, 13 skipped, none failed (with test data).  The change is in the WPF layer, which the tests
  don't compile; no unit test.

## Hand checks

- [ ] New entry in the editor: the Termbases panel's entry count and Termbase details' counts change within a second.
- [ ] Extract, Add accepted to termbase (the case in #27), then Undo: the counts go up, then back.
- [ ] A batch delete of many entries on a large termbase: the counts change once, after the batch, and typing in the
  editor stays smooth on a large termbase.
- [ ] Closing a termbase straight after saving an entry: no message, nothing in the log but perhaps one warning.
- [ ] From earlier notes: the #28 hand checks in note 05, the #29 ones in note 04, the update from 0.1.0.
