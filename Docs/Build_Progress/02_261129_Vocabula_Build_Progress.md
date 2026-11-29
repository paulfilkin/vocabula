# Vocabula build progress 02, 29 November 2026: #9, Extract says when it has nothing to read

## Kickoff prompt for the next session

Read `CLAUDE.md`, `Docs/Design/TDD_Vocabula_v0_1_0.md` (4.5) and this note.  #9 is on branch
`fix/9-extract-nothing-to-read`.  Next: the pull request (`Closes #9`), its review, and the hand check below.  Then the
open items moved over from `paulfilkin/vocabula-archive`, starting with updating a termbase from a changed file.

## Found

- A Trados Studio 2026 Release project holding only its `.sdlproj` (its `en-GB`, `fr-FR` and `es-ES` folders gone) was
  added to Extract.  The run read no segments, found "0 candidates in 0 segments", and with an AI model set up the
  estimate still offered 28 requests.  Nothing said why.

## Agreed this session

- Say how many of a project's files are missing when it is added, and don't offer Run when nothing can be read.
- Since #8, the repository follows Designated Driver's convention with its ruleset: changes through an issue, a branch
  and a reviewed pull request.  Issues #3 and #4 (Guard's reports of the force-pushes before the 0.1.0 tag) were
  closed with the reason.

## What was built

- `ExtractionSource.FileCount` and `MissingFiles`, from `StudioProjectFile.Exists`.
- Chosen sources shows "3 of 3 files aren't on this computer and are left out." in the warning colour.
- The estimate step reads the sources with or without a model; with no segments it says "Nothing to read…" and Run
  stays unavailable.  `ExtractionSession.RunAsync` stops after reading when there is nothing, so no model request is
  made; the status line says the same.
- Strings: `Ex_FilesMissing`, `Ex_NothingToRead` in all eleven languages.
- Test: `ExtractionSessionTests.A_project_whose_files_are_missing_is_counted_and_its_run_asks_the_model_nothing`.
- Documents: TDD 4.5, help `extract.md`, the changelog (Unreleased).

## Checks

- Build clean; tests as CI: 512, 476 passed, 36 skipped.
- Check run with a copy of the Sample Project `.sdlproj`: the missing-files line, "Nothing to read", Run disabled;
  the accessibility report finds no problems.

## Hand checks

- [ ] Add the Studio 2026 Release Sample Project: the missing-files line shows, Run is unavailable with the reason.
- [ ] Add a project with its files, or a document with a termbase chosen: the estimate and Run as before.

## Still to find out

- Whether Studio 2026 keeps a project's files somewhere other than beside the `.sdlproj`.  If it does, reading such
  projects is a change of its own.
