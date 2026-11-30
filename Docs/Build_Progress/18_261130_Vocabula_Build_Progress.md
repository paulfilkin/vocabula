# Vocabula build progress 18, 30 November 2026: Ready for AI translation (#62)

## Kickoff prompt for the next session

Read `CLAUDE.md`, `Docs/Design/TDD_Vocabula_v0_1_0.md` (9.20 and the Ready for AI translation window in 4) and notes 16
to 18.  Check whether #62's pull request is merged and the main checkout is level with `origin/main`.  Go through the
hand checks below.

## Agreed

- A readiness check in the library, worded by the application, with a window like Duplicates and a tool for the
  Assistant (`check_readiness`).
- Inflected forms by the Snowball stemmers only, shown as possible; no AI model step.
- Change these entries… through the Batch window on the entries, starting on the field concerned.

## Done

- `terminology/Storage/Readiness.cs`: `ReadinessKind` (ten kinds), `ReadinessFinding`, `ReadinessReport`,
  `TtbTermbase.CheckReadiness`.
- `Ui/ReadinessWindow.cs`; Ready for AI translation… in Termbase details and a row's right-click; `TermsPanel.OpenBatchFor`;
  `--readiness` for check pictures.
- `check_readiness` in the Assistant's checking group.
- 52 strings in all eleven files; help page `ready-for-ai.md` with links from the index, the Termbases workspace and
  the Assistant pages; TDD 4 and 9.20; changelog; CLAUDE.md.

## Checked

- Build clean.  Four tests in `ReadinessTests`, `check_readiness` in `AssistantToolTests`, the codes' strings in
  `InterfaceStringsTests`.  Full suite: the known local failure only (the empty `TMX Extract test.ttb`).
- The window run by hand on copies of IATE - FIGS and Vocabula sample.

## Hand checks still to do

- Change these entries… on a real termbase: the Batch window starts on the right field, and the check runs again.
- The time on a large termbase (IATE, 38,279 entries).
- Right to left and high contrast.

## Follow-ups

- #63 and #64.
