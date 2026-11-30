# Vocabula build progress 13, 30 November 2026: reasoning effort and saved extractions

## Kickoff prompt for the next session

Read `CLAUDE.md`, `Docs/Design/TDD_Vocabula_v0_1_0.md`, note 12 and this note.  Check whether #49's pull request is
merged and the main checkout is level with `origin/main`.  Then go through the hand checks below and in note 12 with the
person.  No issues filed on 30 November are open after #49.

## Done after note 12

- #48 (#54): term extraction asks OpenAI and compatible services for `reasoning_effort` low, left out once a service
  refuses it; the progress card projects the cost at the rate so far (`RunProgress.ProjectedCost`) and warns when it
  passes the spending limit or is more than a quarter over the estimate.
- #49: extractions kept in files.
  - Library: `ExtractionFile` writes and rebuilds the segments, candidates and pairings exactly; `TermCandidate.Key`
    is public, so a review follows a candidate from run to run.
  - App: `ExtractionProject` (`.vextract`) keeps the sources with their stamps, languages, termbase path, review,
    merges, edits and the cost in all; `ExtractionSession.Clear`, `Restore`, `Recompare`, `SpentInAll`.
  - The Sources panel's extraction line: New (Ctrl+N), Open with the recent ones (Ctrl+O), Save as (Ctrl+S); saved
    two seconds after changes to its file or `%LocalAppData%\Vocabula\Extract\autosave.vextract`, and opened again the
    first time Extract is shown.  Missing and changed sources are said; Run reads changed ones again.
  - Every run carries accepts, rejects and edits over to the candidates found again.
  - `--extract-open <file>` for check pictures.

## Checked

- Build clean.  Tests with test data: all pass but `Existing_termbases_open_with_their_names_and_languages`, on the
  empty `Extraction Test\TMX Extract test.ttb` the person made in the test data on 30 November (not in the repository).
- A picture of a sample extraction (written by `Writes_a_sample_extraction_for_check_pictures` with
  `VOCABULA_TESTOUT`) opened with `--extract-open`: the name, the buttons, the changed-source note, the review kept.

## Hand checks still to do

- #49: leave vocabula with an unsaved extraction and start it again; Save as, then changes reaching the file; Open
  from the recent list; New asking first; a large TMX extraction's save time; the Assistant's extraction tools with a
  saved extraction.
- #48: a gpt-5 run with low reasoning effort, its cost and time against the estimate; the warning line.
- Note 12's list.

## Follow-ups

- Continuing an AI model step from where it stopped (Run the AI model sends its steps again).
- Changing the languages or a source while candidates are listed reads the segments again under them; the rows'
  occurrences point into the old list until the next run.  Older than #49; worth guarding.
- The empty `TMX Extract test.ttb` in the test data makes one test fail locally.
