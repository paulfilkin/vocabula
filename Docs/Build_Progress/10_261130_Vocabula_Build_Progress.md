# Vocabula build progress 10, 30 November 2026: hand-over after the 0.1.2 work

## Kickoff prompt for the next session

Read `CLAUDE.md`, `Docs/Design/TDD_Vocabula_v0_1_0.md` and this note.  Everything for 0.1.2 is merged; the person
releases it with multifariousRelease.  Before starting, check the 0.1.2 release is out (tag `v0.1.2`, GitHub's latest
release) and that the main checkout is level with `origin/main`.  Then go through the hand checks below with the
person, and take the next issue from the open ones, starting with #15 (updating a termbase from a changed file).

## Done on 29 and 30 November

- The archive's open issues moved to this repository as #15 to #25; the archive has none open.
- 0.1.1's tag and GitHub release made by hand, at the person's request (note 04).
- 0.1.2, all merged:
  - #29 (#31): the Extract workspace's Sources panel in three numbered steps, with an Add sources window.
  - #28 (#34): the progress card in Extract, costs with Set prices, and the Assistant's elapsed time and Extract step.
  - #27 (#35): termbase counts gathered again after entries are written, by any route.
  - #30 (#36): progress and Cancel while a termbase opens, a OneDrive download stage, and the same-name question.
  - #26 (#37): the window fits the monitor it is moved to.
  - #22 (#38): the Assistant uses other MCP servers' tools: the client, browser sign-in, find_tools, Settings › MCP
    servers and the MCP Helper.  The changelog for 0.1.2 and the readme were brought up to date in the same pull request.
  - #32 (#33): note 04's account of the failing Sdltb test (two reference migrations had been edited; migrated again
    and made read-only).
- Notes 04 to 09 have the detail of each.

## The release

- The changelog's heading is `## 0.1.2 - unreleased`, for multifariousRelease to date.  Nothing in the version path
  was done by hand.
- multifariousRelease reads the main checkout (`C:\Users\paul\Documents\GIT\.NET\Vocabula`), not GitHub.  Work done in
  a worktree and merged leaves that checkout behind: on 30 November it was six commits behind and the release panel
  found no 0.1.2 notes.  It was brought level with `git merge --ff-only origin/main`, which kept multifariousRelease's
  uncommitted version edits (`Vocabula.csproj`, `Vocabula.iss`).  Check this before saying a release is ready.

## Hand checks still to do

Each note has its own list; these are the ones not yet done.

- **#22 (note 09)**: Weava with browser sign-in (its sign-in was still being settled); a stdio server (Language Weaver
  MCP or Trados PowerShell MCP); OpenAI with the Trados PowerShell server's 150 tools and find_tools; Import…; the MCP
  Helper; vocabula's own relay refused; how Settings › MCP servers and the MCP Helper look (no picture option exists).
- **#30 (note 07)**: the opening row on the IATE `.sdltb`, an online-only OneDrive file, Cancel at each stage, the
  same-name question and folder captions.
- **#28 (note 05)**: a run with a hosted model, with and without prices; Stop during a model step; Ask the AI model and
  Draft definitions on the card.
- **#27 (note 06)**: counts after an editor save, Extract's Add and Undo, a large batch delete.
- **#29 (note 04)**: a Trados Cloud download with Stop in the Add sources window; the Assistant adding a cloud project.
- **#26**: tried by the person on three monitors; the start-up fit and maximised moves not yet.
- **Earlier**: the update from 0.1.0 to 0.1.1 installed through the update window.

## Follow-ups found along the way

- Save as `.sdltb` shows progress only in the status bar; worth the same row and stages as opening (left out of #30).
- The MCP Helper's requests to the AI model aren't added to the Assistant's cost line, and it doesn't start Ollama.
- Server instructions from MCP servers (initialize's `instructions`) aren't passed to the model.
- In high contrast, the Sources panel's drop-downs show no text (seen in #28's pictures; their own drawing).
- No command-line picture for the Settings window or the MCP Helper, so their look is checked only by hand.
- The translations want a native speaker's review, the MCP Helper's name especially (guide or wizard in French,
  Italian, Chinese, Arabic and Hebrew, as their word for helper is the Assistant's).

## Open issues

#15 (update a termbase from a changed file), #16 (import, export and conversion, the parent of #15, #17, #18, #19),
#17 (TBX, UTX and TMX), #18 (HTML, RTF and print), #19 (the Convert workspace), #20 (change history), #21 (custom
themes), #23 (translate the installer), #24 (Portuguese and Ukrainian), #25 (the installer on a clean machine).

## Test data

- `C:\Users\paul\Documents\Vocabula-TestData` (set `VOCABULA_TESTDATA`).  Its `migrated\` folder holds Studio's own
  migrations, which `SdltbTests` compares with; they are read-only and must not be opened in vocabula.
- For check pictures: `C:\Users\Public\Documents\vocabula\` (`Dog breed names.ttb`, `Caring for working dogs.txt`).
