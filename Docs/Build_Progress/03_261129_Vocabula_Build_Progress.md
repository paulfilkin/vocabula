# Vocabula build progress 03, 29 November 2026: where things stand after 0.1.1

## Kickoff prompt for the next session

Read `CLAUDE.md`, `Docs/Design/TDD_Vocabula_v0_1_0.md` and this note.  vocabula is public at `paulfilkin/vocabula`,
version 0.1.1.  First finish the 0.1.1 release in multifariousRelease if it isn't done (below), then move the open
items from `paulfilkin/vocabula-archive` over as new issues, starting with #86 (updating a termbase from a changed
file).

## The repository

- `paulfilkin/vocabula` is public and started from one commit, "Release vocabula 0.1.0" (tagged `v0.1.0`).  The work
  before it, its issues, pull requests and full history are in the private `paulfilkin/vocabula-archive`.
- Designated Driver set it up to convention v1 (#6): labels, the project board (user project 11, shared with the
  archive), issue forms, CI ("Build and test", required), Guard, CodeQL, Dependabot, and a "Protect main" ruleset.
  Every change goes through an issue, a `feature/`, `fix/`, `docs/` or `chore/` branch, and a pull request with
  `Closes #<n>` that the owner reviews and merges.  Don't hand-edit the files Designated Driver writes
  (`CONTRIBUTING.md`, `Docs/Working with Git.md`, `.github/`, `.githooks/`); its manifest's project file is
  `vocabula\Vocabula.csproj` (#8).
- Kept on the development machine and git-ignored: `Docs/Research/`, `Docs/Vocabula_Investigation_and_Plan.md` and
  `Docs/Build_Progress_Archive/` (the 45 notes before the public release).  A copy of all three is in
  `C:\Users\paul\Documents\Vocabula-Private\Docs\`.  Nothing that describes how other programs were researched goes
  into the public repository.
- The main checkout has a local branch `archive/private-main` with the old history.

## Releases

- Releases are made with multifariousRelease, start to finish: it writes the version lines and the changelog heading,
  commits on its own release branch, opens and merges the pull request, builds, signs, uploads to WordPress (which the
  in-app update check reads) and GitHub, and tags.  Nothing in that path is done by hand or by Claude Code: no version
  changes, changelog headings, release branches, release pull requests, tags or GitHub releases.
- New entries go in the changelog under a heading multifariousRelease reads, such as `## 0.1.2 - unreleased`; it
  dates the heading when it releases.
- 0.1.1 was the first update.  Its version change was made by a pull request (#11, #12) outside multifariousRelease,
  which shouldn't happen again; multifariousRelease then built from that commit.  It is on WordPress, and 0.1.0 found
  it ("Update available").  Still to check: installing the update from 0.1.0 (the hand check below), and the `v0.1.1`
  tag and GitHub release, which multifariousRelease makes in its last steps (GitHub's latest release still showed
  0.1.0 when this note was written).

## Done since the public release

- #8: the Designated Driver manifest's project file back to `vocabula\Vocabula.csproj`.
- #9 (#10): the Extract workspace's Trados Studio projects list leaves out Trados Cloud projects whose files aren't on
  this computer (Studio lists an account's projects while signed in, marked `LanguageCloudLocation` in `projects.xml`),
  and Run isn't offered when nothing can be read in the source language, so no model requests are sent.  Build
  progress note 02.
- Before the public commit, folded into it: Extract starts with the Termbases workspace's termbase and, with none,
  offers Open termbase and New termbase; `--extract` check pictures wait for the run; the readme with three screenshots.
- #3 and #4 (Guard's reports of the force-pushes before the `v0.1.0` tag) closed with the reason.

## Open items to move over from the archive

| Archive issue | What |
|---|---|
| #86 | Update a termbase from a changed file: compare, review and accept (builds on #81's compare and apply) |
| #83 | Import and export TBX, UTX and TMX glossaries |
| #84 | Export termbases as HTML and RTF, and print them |
| #85 | The Convert workspace: batch conversion |
| #15 | Import, export and conversion: the parent of #81 to #86 |
| #36 | Change history: a full record of entry changes, with a viewer and export |
| #42 | Custom themes: colours, fonts and sizes, saved, exported and shared |
| #69 | Use other MCP servers' tools in the Assistant |
| #10 | Translate the installer |
| #11 | Add Portuguese and Ukrainian interfaces |
| #19 | Prepare the first release (much of it done by 0.1.0; what is left) |

Also: the hand checks listed in the archived notes 33 to 45 and in notes 01 and 02 here, and a review of the
translations by native speakers.

## Hand checks

- [ ] With 0.1.0 installed, choose Update available: 0.1.1 downloads, its signature is checked, it installs, and
  vocabula restarts as 0.1.1 with its settings.
- [ ] The Studio 2026 Release list in Extract has no cloud-only projects; a project with its files runs as before.

## Test data

- `C:\Users\paul\Documents\Vocabula-TestData` (set `VOCABULA_TESTDATA` to run the tests that read real termbases).
- For check pictures: `C:\Users\Public\Documents\vocabula\` holds a copy of `Dog breed names.ttb` and an invented
  article, `Caring for working dogs.txt`, used for the readme's screenshots.
