# Vocabula build progress 27, 30 November 2026: settings that stopped saving (#85)

## Kickoff prompt for the next session

Read `CLAUDE.md` and notes 26 and 27.  Check whether #83 (PR #84) and #85 are merged.

## Agreed

- Found while looking for lost Convert presets (note 26): settings.json can't hold a number that isn't finite.  A window
  position not yet known (NaN, before the first close) or taken from a maximised window with no restored bounds
  (infinity) failed every save.  Fix: keep the last real position and size, write such numbers by name, and log presets
  saved and deleted.

## Done

- `MainWindow.OnClosing` keeps the last real position and size when the bounds are empty or not finite.
- `AppSettings` writes and reads non-finite numbers by name (`JsonNumberHandling.AllowNamedFloatingPointLiterals`).
- `ConvertWorkspace.SavePreset` and `DeletePreset` log the preset and the number of presets.
- TDD 7, changelog.

## Checked

- Build clean.  Settings with a position of NaN, infinity and a real one each saved and read back with a preset, using
  the app's own JSON options (before the fix, NaN failed the save).  An infinite position read back is ignored on
  opening (`IsOnScreen`).

## Hand checks still to do

- Close vocabula maximised, open it again: it opens maximised and restores to its last real size.

## Follow-ups

- None.
