# Vocabula build progress 04, 30 November 2026: the issues moved over, 0.1.1 on GitHub, and the Sources panel in steps (#29)

## Kickoff prompt for the next session

Read `CLAUDE.md`, `Docs/Design/TDD_Vocabula_v0_1_0.md` and this note.  #29 is on `feature/29-extract-sources-panel`
waiting for review; after it, the natural next issue is #28 (progress and costs), whose progress card goes in the
footer #29 made.

## Issues

- The open issues of `paulfilkin/vocabula-archive` are now public issues #15 to #25, worded without archive numbers,
  private documents or other programs' names; the archive copies are closed with a "Moved to" link.  #16 is the
  parent of import, export and conversion (#15, #17, #18, #19).  Archive #19 (the first release) became #25, the one
  check left: the installer on a clean machine.
- New: #26 (the window not redrawn after moving to another monitor), #27 (the termbase's counts not updated after
  Extract adds entries; `OpenTermbase.Refresh()` is probably not called), #28 (progress and costs for extraction and
  the Assistant: a step list with time, tokens and cost, and a note leading to Settings when a model has no price),
  #29 (this slice), #30 (progress and Cancel while a large `.sdltb` opens: the fingerprint reads the whole file first,
  which for an online-only OneDrive file is also the download, with no progress).
- Costs show only once a model's prices are set in Settings › Assistant; nothing says so yet (#28).

## Release 0.1.1

The `v0.1.1` tag and GitHub release were made by hand at the person's request (multifariousRelease had published to
WordPress but not tagged): the tag on `78e26f8`, the installer from `Releases\` (the same SHA-256 as the WordPress
copy), the changelog entry as the notes.  multifariousRelease may not know this step is done; check before the next
release.

## #29: the Sources panel in steps

- `ExtractSourcesPanel`: three numbered steps (`Expander`s with a badge), each remembered open or folded
  (`ExtractOptions.SourcesOpen`, `LanguagesOpen`, `OptionsOpen`, replacing `StudioOpen`, `CloudOpen`, `FilesOpen`)
  and folded to a summary.  A step that needs something opens itself.  Options in two groups.  A footer outside the
  scrolling: estimate, Run, progress, cost, and the download line when the Assistant adds Trados Cloud projects; empty
  lines are collapsed (`HideWhenEmpty`), which also removed the blank band under Run.
- `ExtractSourcesWindow` (new): Add sources…, with Trados Studio projects, Trados Cloud projects and Files and folders
  as `ToggleChip` radio buttons (the last kept in `ExtractOptions.AddTab`), ticks and chosen files kept across tabs,
  one Add counting all of them, Stop during downloads.  The listing and fetching stay on the panel, which the
  Assistant's tools use: `CloudProjectsAsync` now caches by account and takes `refresh`, `AddCloudProjectsAsync`
  reports through an `IProgress<string>`, `AddPaths` takes the window as owner for its messages.
- `--extract-add studio|cloud|files` for check pictures.
- Strings: ten new, three removed (`Ex_ChosenSources`, `Ex_NoSources`, `Ex_AddProjects`), in all eleven languages.
- TDD 4.5, 8 and 13.5, the `extract` help page, the changelog under `## 0.1.2 - unreleased`, `CLAUDE.md`'s command
  line.
- Check pictures in `vocabula/shots/29-*`: light, dark, Arabic, 200 %, the window's three tabs, Hebrew and high
  contrast; the accessibility reports for the panel and the window found no problems.  Two things the pictures caught
  and fixed: the window drew on white (its frame had no Surface background), and names in the window's lists vanished
  in high contrast (now `Ink`).

## Tests

Build clean.  With test data: 512 tests, 499 passed, 13 skipped, none failed.

`SdltbTests.Converting_gives_the_same_entries_and_terms_as_Studios_migration` failed at first.  It compares
vocabula's conversion of each `.sdltb` with Studio's own migration in `Vocabula-TestData\migrated\`, and two of
those references had been opened and edited in vocabula: `dog breed names.ttb` (entry 1 changed by "multifarious" on
28 November) and `Sample.ttb` (24 entries changed by "paul" on 29 November).  The library was not at fault.  There was
no clean copy, so both were migrated again in Studio on 30 November, and every `.ttb` in `migrated\` is now read-only
(the file attribute).  Use copies, such as those in `C:\Users\Public\Documents\vocabula\`, for trying things out.

## Hand checks

- [ ] Extract: Add sources… with Studio projects ticked, a Trados Cloud project ticked and a file chosen; Add adds all
  three, downloading the cloud project with progress; Stop during the download leaves the window open with that
  project still ticked.
- [ ] Steps: with no sources, Sources opens; after adding a document with no termbase chosen, Languages and termbase
  opens; folded steps show their summaries; the open or folded state comes back after a restart.
- [ ] The Assistant's `add_extraction_sources` with a Trados Cloud project shows the download at the foot of the panel.
- [ ] From the earlier notes: the update from 0.1.0 to 0.1.1, and the Studio 2026 projects list without cloud-only
  projects.
