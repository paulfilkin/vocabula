# Vocabula build progress 02, 29 November 2026: #9, Extract says when it has nothing to read

## Kickoff prompt for the next session

Read `CLAUDE.md`, `Docs/Design/TDD_Vocabula_v0_1_0.md` (4.5) and this note.  #9 is on branch
`fix/9-extract-nothing-to-read`.  Next: the pull request (`Closes #9`), its review, and the hand check below.  Then the
open items moved over from `paulfilkin/vocabula-archive`, starting with updating a termbase from a changed file.

## Found

- A project from the Studio 2026 Release list holding only its `.sdlproj` was added to Extract.  The run read no
  segments, found "0 candidates in 0 segments", and with an AI model set up the estimate still offered 28 requests.
  Nothing said why.
- It is a Trados Cloud project: Studio lists the account's projects while signed in, with only their metadata here.
  `projects.xml` marks them with `LanguageCloudLocation` (27 of the 92 entries in that list).

## Agreed this session

- Leave cloud projects with no files here out of the Studio projects list rather than warn about them (a first version
  counted missing files under each chosen project; dropped, since those files are never there).  Don't offer Run when
  nothing can be read.
- Since #8, the repository follows Designated Driver's convention with its ruleset: changes through an issue, a branch
  and a reviewed pull request.  Issues #3 and #4 (Guard's reports of the force-pushes before the 0.1.0 tag) were
  closed with the reason.

## What was built

- `StudioProjects.ReadList` leaves out entries with a `LanguageCloudLocation` whose folder has no language folders; a
  cloud project whose files Studio has fetched stays.
- The estimate step reads the sources with or without a model; with no segments it says "Nothing to read…" and Run
  stays unavailable.  `ExtractionSession.RunAsync` stops after reading when there is nothing, so no model request is
  made; the status line says the same.
- String: `Ex_NothingToRead` in all eleven languages.
- Tests: `ExtractionSessionTests.A_project_whose_files_are_missing_reads_nothing_and_its_run_asks_the_model_nothing`;
  `ExtractionSourceTests.Studio_projects_are_found_from_each_versions_settings` with a cloud-only and a fetched cloud
  project.
- Documents: TDD 4.5, help `extract.md`, the changelog (Unreleased).

## Checks

- Build clean; tests as CI: 512, 476 passed, 36 skipped.
- On this computer the Studio 2026 Release list no longer shows Sample Project (it starts at Project 29).  A check run
  with a copy of its `.sdlproj` added as a file: "Nothing to read", Run disabled; the accessibility report finds no
  problems.

## 0.1.1

- The version is 0.1.1 (#11): `vocabula/Vocabula.csproj`, the four version lines of `vocabula/Vocabula.iss`, the
  changelog's heading, the readme and CLAUDE.md.  Merged by pull request, then built, tagged `v0.1.1` and published with
  multifariousRelease, which no longer commits to `main` (the ruleset refuses it).  The first test of updating from
  0.1.0.

## Hand checks

- [ ] The Studio 2026 Release list in Extract has no Sample Project or other cloud-only projects; a cloud project opened
  in Studio (its files fetched) is listed.
- [ ] Add a project with its files, or a document with a termbase chosen: the estimate and Run as before.
- [ ] With 0.1.0 installed, Check for updates finds 0.1.1, its signature checks out, and it installs.

