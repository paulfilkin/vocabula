# Vocabula build progress 12, 30 November 2026: windows over vocabula, highlights, masked keys, stop words

## Kickoff prompt for the next session

Read `CLAUDE.md`, `Docs/Design/TDD_Vocabula_v0_1_0.md` and this note.  Check whether #47's pull request is merged and
the main checkout is level with `origin/main`.  Then go through the hand checks below with the person and take the next
open issue: #48 (the cost estimate and reasoning tokens) or #49 (extraction projects).

## Done on 30 November, after note 11

- #44 (#45): windows opened from a workspace not on screen (New termbase from Extract) had no owner and opened on
  another monitor.  `UiKit.OwnerOf` falls back to the main window; Help opened from a dialog opens over it.
- #46 (#50): matches marked in text (Extract's Context, search hits, Duplicates) use a new `Highlight` /
  `OnHighlight` pair, the logo's orange, with contrast tests; in high contrast the system's highlight colours.
- #51 (#52): a saved API key and Trados Cloud secret show masked in their field (`sk-…X9aQ`).
- #47: stop words.
  - A Welsh list of vocabula's own; for a language with no list, the short words found in at least 5% of 40 or more
    segments (`StopWords.Frequent`).
  - The person's words added and taken out, per language, in `ExtractOptions.StopWords`; the Stop words window to
    review them (Options and the Candidates panel), Reject as stop words (Alt+Shift+R), and the list cleaned at once.
  - Run the AI model: the AI model steps on the list as it stands, keeping the review (`RunModelAsync`).
  - The notes column's tooltip.  `--extract-stop-words` for check pictures.
- Issues filed: #47, #48 (estimate leaves out reasoning tokens), #49 (extraction projects: New, Save, Open).

## Checked

- Build clean; tests with test data 542, 529 passed, 13 skipped.  Six tests in `StopWordTests`.
- Pictures of an invented Welsh memory (42 segments, cy-GB to en-GB): the candidates are terms (argraffydd, cetrisen
  inc, hambwrdd papur) where the person's Welsh run on 0.1.2 gave yn, ar and ar gyfer; and the Stop words window in
  dark.  The window's content is padded inside a border so its check picture isn't shifted.

## Hand checks still to do

- #47: the Options step's Stop words line; Reject as stop words on the person's real Welsh project; editing the list
  and the candidates going at OK; Run the AI model after a statistics-only run (visible only with a model set up),
  its estimate and the review kept; a language with no list (Polish, Japanese).
- #44: New termbase from Extract on several monitors (one available on 30 November).
- #46: the Duplicates window's highlight.
- Notes 07 to 11's lists.

## Follow-ups

- Rejected rows taken out by stop words come back only with another run; there is no Undo for it.
- Run the AI model sends the best rows again for targets and base forms even when Ask the AI model already did some.
