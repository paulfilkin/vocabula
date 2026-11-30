# Vocabula build progress 24, 30 November 2026: fixes from testing 0.1.3 (#76, #78)

## Kickoff prompt for the next session

Read `CLAUDE.md` and notes 22 to 24.  Check whether the pull requests for #76 and #78 are merged.  Next is the Convert
work agreed below, in two steps.

## Agreed

- #76: Convert's copy of a read-only termbase was read-only too; the copy is made writable and clean-up never stops a
  run.
- #78: Ready for AI translation's Change these entries… opened a batch change of Status where it had any value, which
  matched nothing for terms without a status.  Each finding now starts the batch it needs, or none.
- Next, Convert in two steps: (1) settings for each format (spreadsheet header tags, history columns, grouped columns;
  TBX version and dialect), pictures written to a folder beside every output and read back from it, and the log naming
  what a format can't hold; (2) a field mapping shown before converting (recognised fields, renamed, merged, levels and
  types, left out), saved with the preset.

## Done

- #76 (`fix/76-convert-read-only`, PR #77): `CopyTermbase` and `RemoveTemp` in `Converter.cs`; a test with a read-only
  termbase, which fails on the old code with the reported message.
- #78 (`fix/78-readiness-batch`): `ReadinessWindow.BatchesFor`; `TermsPanel.OpenBatchFor` takes a `BatchStart`; a
  button per wrong status value (`Rdy_ChangeValue`, eleven files); help and TDD; a test that the two batches fix the
  findings and keep the other statuses.

## Checked

- Build clean.  Converter and readiness tests pass.

## Hand checks still to do

- Ready for AI translation on a termbase with terms without a status: the Batch window opens on add Status.

## Follow-ups

- None beyond the Convert work above.
