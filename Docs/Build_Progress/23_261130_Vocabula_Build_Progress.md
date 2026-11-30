# Vocabula build progress 23, 30 November 2026: documentation for the release (#73)

## Kickoff prompt for the next session

Read `CLAUDE.md` and notes 21 to 23.  Check whether #73's pull request is merged and the main checkout is level with
`origin/main`.  0.1.3 was released before this branch went in; the remaining issues wait for testing.

## Agreed

- Bring the documentation up to date before the person releases a build, then test before the remaining issues.

## Done

- README: What it does now covers TBX, UTX and TMX, Update from file, Convert, the readiness and translation checks,
  the change history and glossary documents.
- Help: Getting started no longer says Convert comes later; the index's import and export line names the glossary
  formats and updating from a changed file.
- TDD: section 4 no longer calls Convert a placeholder; section 14 (Not built yet) drops conversion, Trados Cloud and
  the other formats, and lists what is left of the change history (the text after a change, Studio's dates).
- The changelog is left as 0.1.3 was released with it (#75).

## Checked

- `HelpTests` pass.  Help pages, CLAUDE.md and CONTRIBUTING were read for other out-of-date statements; none found.

## Hand checks still to do

- From notes 21 and 22: the glossary document in Word, and the change history's folding, Restore, Export, the Settings
  section and an IATE-sized termbase.

## Follow-ups

- Open issues for later: #21, #23, #24, #25.
