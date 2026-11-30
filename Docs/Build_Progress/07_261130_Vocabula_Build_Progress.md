# Vocabula build progress 07, 30 November 2026: progress and Cancel while a termbase opens (#30)

## Kickoff prompt for the next session

Read `CLAUDE.md`, `Docs/Design/TDD_Vocabula_v0_1_0.md` and this note.  #30 is on `feature/30-sdltb-open-progress`
waiting for review.  Left from the issue: progress for Save as `.sdltb` (worth its own issue).  Other open issues:
#26 (redrawing after a move to another monitor), the import, export and conversion parts (#15 to #19).

## Done

- #27 merged (#35).
- #30, the library: `OpenProgress` and `OpenStage` (Downloading, Reading, Copying, Indexing, Terms, Opening), no
  interface text.  `FileFingerprint.Of` and `Matches` read 1 MB at a time with progress and Cancel;
  `FileFingerprint.IsOnlineOnly` reads Windows' cloud-files attributes.  `TtbTermbase.ImportSdltb` reports stages
  instead of a fraction, with index building as a stage of its own, and stops between index statements.
- #30, the application: `OpenTermbases.Opening` holds an `OpeningTermbase` (file, progress, Cancel) while a termbase
  opens; a second Open of the same file waits for the first.  The Termbases panel shows a row for one that takes
  more than 300 ms: name, stage, a bar, and a stop button.  `LibraryText.Describe(OpenProgress)` words the stage for
  the row and the status bar; Cancel says "Opening … was stopped".  Opening a file with the same name as one open
  or opening asks first (not at start-up), and two open termbases with the same name show their folders.
- Strings: 12 new, `Tb_Converting` removed, in all eleven languages.  TDD 3 and 4, the `opening-and-saving` help
  page, the changelog.
- Tests (`SdltbTests`): the conversion's stages in order, Cancel during the conversion leaving no `.ttb`, the
  fingerprint counting its bytes, matching SHA-256 and stopping.

## Check pictures

The opening row only shows while a termbase opens, which a screenshot doesn't wait for.  A picture with two files
named "Dog breed names.ttb" on the command line stopped at the new question (a file named on the command line opens
as if chosen), so the folder captions are a hand check too.

## Hand checks

- [ ] Open the IATE `.sdltb` copy: a row with Reading the file (MB), Copying the tables (rows), Building the index,
  Building the terms, Opening, then the termbase.
- [ ] The same from OneDrive with the file set to "Free up space": the first stage says Downloading.
- [ ] Stop during each stage: the row goes, the status bar says opening was stopped, and nothing stays in
  `%LocalAppData%\Vocabula\Working`.
- [ ] Open a copy of an open termbase from another folder: the question names the other folder; Yes opens both,
  each row showing its folder; No opens nothing.
- [ ] A small `.ttb` opens with no row flickering.
- [ ] From earlier notes: the hand checks in notes 04 to 06, the update from 0.1.0.
