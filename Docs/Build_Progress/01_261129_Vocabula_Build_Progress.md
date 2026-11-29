# Vocabula build progress 01, 29 November 2026: the first public release, 0.1.0

## Kickoff prompt for the next session

Read `CLAUDE.md`, `Docs/Design/TDD_Vocabula_v0_1_0.md` and this note.  vocabula 0.1.0 is public at
`paulfilkin/vocabula`, starting from one commit.  The work before it, its issues and its notes are in the private
`paulfilkin/vocabula-archive` and, for the notes, in `Docs/Build_Progress_Archive/` on the development machine.  Next:
Designated Driver's set-up on the new repository (board, ruleset, push protection), then the open items moved over from
the archive as new issues, starting with updating a termbase from a changed file.

## What 0.1.0 holds

- `.ttb` termbases opened and edited in place, `.sdltb` through a working copy saved back on request.
- Browsing and searching (Best match, exact, wildcard, fuzzy, full text), the entry view and editor, cross-references,
  multimedia and history.
- New termbases from templates or an `.xdt`; definitions changed later; input models, filters, batch changes,
  duplicates and compacting.
- Import and export: MultiTerm XML with `.xdt`, Excel, CSV, tab-separated text and OpenDocument, compared with the
  termbase before anything is written, with Undo.
- Term extraction from documents, Trados Studio projects, Trados Cloud projects and translation memories.
- Trados Cloud termbases: list, search, download, upload, and edit through a working copy.
- The Assistant, and its tools served over MCP.
- Eleven interface languages, right to left for Arabic and Hebrew; light, dark and high-contrast themes; zoom,
  shortcuts, screen reader support; help pages; signed updates.

## Done for the public repository

- One commit holding the code, the help, the design and this note.  The format research, the original plan and the
  earlier build progress notes stay on the development machine (`.gitignore`).
- `README.md` with the banner (`vocabula_banner_colour.jpg` on GitHub's dark theme, `vocabula_banner_light.jpg` on the
  light one) and `LICENSE` (MIT, multifarious).
- The installer, `Releases\VocabulaSetup-0.1.0.exe`, built from this code for multifariousRelease.

## Still to do

- Designated Driver's set-up on `paulfilkin/vocabula`: the new project board, the ruleset on `main`, push protection
  and CodeQL; it updates `.github/designated-driver.json`, which still describes the private repository.
- The open items from the archive as new issues.
- The translations reviewed by native speakers.
