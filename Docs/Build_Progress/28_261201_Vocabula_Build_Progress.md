# Vocabula build progress 28, 1 December 2026: write-protected termbases and the check panels (#89, #91, #93)

## Kickoff prompt for the next session

Read `CLAUDE.md` and note 28.  Check #97 is merged, and do the hand checks.

## Agreed

- Saving a definition change on `migrated\Year 1 - Foundations Termbase.ttb` failed with "attempt to write a readonly
  database".  The file has the read-only attribute (set on 30 November to protect the reference migrations); SQLite
  opened it read-only without saying so, and vocabula still offered every change.  Fix: a `.ttb` that can't be written
  opens read-only (#89).
- The Ready for AI translation window stayed in front of the main window and hid the entries its Entry links showed.
  It becomes a folding panel beside the Terms panel, with Next and Previous, and findings ticked off as entries are
  saved or by hand (#91).
- Duplicates and Translation check get the same treatment, one of the three check panels on show at a time (#93).
  Duplicate groups that a change resolves are ticked; translation results are ticked by hand only, as checking a
  change means calling the service again.
- History has the same problem; left as a window for now.

## Done

- #89 (PR #90): `TtbTermbase.Open` asks SQLite (`sqlite3_db_readonly`) whether it opened the file read-only, and if so
  opens the termbase read-only with `WriteProtected` set; `OpenTermbases` logs it.  Help (opening and saving),
  changelog, a test in `DefinitionChangeTests`.
- #91 (PR #92): `Views/ReadinessPanel` replaces `ReadinessWindow`.  `FoldPanel.Transient`: starts removed, its on-show
  state not kept.  `ReadinessFinding.StillIn` decides whether a finding is fixed when the findings' entries are checked
  again after `TtbTermbase.Written`; a test in `ReadinessTests`.  `--readiness` pictures the main window with the panel.
  Nine strings in all languages, help, CLAUDE.md, changelog.
- #93 (PR #94): `Views/DuplicatesPanel` and `Views/TranslationCheckPanel` replace their windows;
  `TermbasesWorkspace.BringCheck` keeps one check panel on show.  `DuplicateGroup.FoundIn` finds a group again after a
  change; a test in `DuplicateTests`.  `--duplicates groups|merge` and `--translation-check` picture the main window.
  Nine strings in all languages, help (duplicates, translation check, filters), CLAUDE.md, changelog.

## Checked

- Build clean and tests passing after each change (612 passing, 37 skipped without test data).
- Check pictures: the readiness panel (dog breed names, Sample), Duplicates groups and merge (Brits vs Yanks, 108
  groups), the Translation check settings (Sample).  Accessibility reports for all of them: no problems.

## TDD

The TDD is in the repository; it was taken for local-only and left out of #89, #91 and #93, then brought up to date
in #97:

- 4: the check panels in the Termbases workspace; 4.1, transient panels and one check panel at a time (`BringCheck`).
- The Duplicates, Ready for AI translation and Translation check entries rewritten as panels, with the re-checks on
  `Written` (`DuplicateGroup.FoundIn`, `ReadinessFinding.StillIn`) and translation results ticked by hand.
- 9 (`TtbTermbase.Open`): a file SQLite can only open read-only is opened read-only, with `WriteProtected` set.
- The command-line table and the tests (`DefinitionChangeTests`, `DuplicateTests`, `ReadinessTests`).

## Hand checks still to do

- Open a read-only `.ttb` (a copy with the attribute set): editing, batch, definition and the other changes are
  unavailable, and the log says why.
- Readiness: save an entry that fixes a finding; the finding is ticked and the count goes up.
- Duplicates: merge or delete in a group; the group is ticked, and Undo brings it back unticked.
- Translation check with a connected MCP translation server: Prepare, Send, the results, Next and Previous, and
  Change settings.

## Follow-ups

- History as a panel, when wanted (the same hidden-entry problem).
