# Vocabula build progress 05, 30 November 2026: progress and costs (#28)

## Kickoff prompt for the next session

Read `CLAUDE.md`, `Docs/Design/TDD_Vocabula_v0_1_0.md` and this note.  #28 is on `feature/28-progress-and-costs`
waiting for review.  Open issues worth taking next: #27 (termbase counts after Extract adds entries, probably a
missing `OpenTermbase.Refresh()`), #30 (progress while a large `.sdltb` opens), #26 (redrawing after a move to
another monitor).

## Done

- #29 merged (#31), and its note 04 update (#32, #33).
- #28: `RunProgress` (no WPF): the steps of an operation and where each stands, the time, and the model's tokens and
  cost since the operation started.  `ExtractionSession.Plan`, `PlannedRun` and `PlannedAsk` give the steps from the
  options.  `ExtractProgressCard` at the foot of the Sources panel, replacing the progress and cost lines; the cost
  against the estimate, a note that it comes from the prices set, Set prices for a hosted model with none, nothing
  for a model on this computer.  `ExtractWorkspace.Begin` and `End` drive it for runs, questions to the model and the
  Assistant's tools; the status bar follows the steps only while the workspace is out of view, then says Finished or
  Stopped.  The Assistant: "no price set for <model>" on the conversation's line with Set prices under it, the
  seconds a request has taken beside the busy line, and the Extract step on the busy line while an Extract tool runs
  (`StageChanged`, `AssistantSession.ShowProgress`).
- Strings: 23 new, `Ex_RunCost` removed, in all eleven languages.  TDD 4.5 and 12.7, the `extract` and `assistant`
  help pages, the changelog.
- Tests: `RunProgressTests` (the plan for each set of options, steps done, stopped and skipped, the estimate kept
  only when every step has a price).  `AssistantTests` now expects "no price set for <model>" on the conversation's
  line where it expected tokens only.  With test data: 517 tests, 504 passed, 13 skipped, none failed.
- The plan had a `--extract-progress` option for check pictures; it wasn't needed, as `--extract` already ends with
  the card showing a finished statistics run.

## Check pictures

`vocabula/shots/28-*`: light, dark, Arabic, 200 %, high contrast; the accessibility report found no problems.  The
pictures show a statistics run only: a run with a model needs a model set up, so the model steps, tokens, cost and
Set prices are hand checks.  In high contrast the Sources panel's drop-downs show no text; that is their own
drawing, not this change, and worth an issue.

## Hand checks

- [ ] A run with a hosted model and prices set: the model steps count requests, the bar fills, the cost shows
  "about X of about Y" with the note.
- [ ] The same without prices: the card and the Assistant's line say no price is set, and Set prices opens Settings ›
  Assistant.
- [ ] Stop during a model step: that step shows Stopped, later ones Skipped.
- [ ] Ask the AI model and Draft definitions on chosen candidates: the card lists only their steps, with that
  operation's cost.
- [ ] The Assistant running an extraction while the Termbases workspace is shown: its busy line gives the step and
  the seconds; the status bar gives the step, then Finished.
- [ ] From earlier notes: the update from 0.1.0 to 0.1.1, the #29 hand checks in note 04.
