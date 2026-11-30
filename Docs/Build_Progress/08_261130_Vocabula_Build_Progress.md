# Vocabula build progress 08, 30 November 2026: the window fits its monitor (#26)

## Kickoff prompt for the next session

Read `CLAUDE.md`, `Docs/Design/TDD_Vocabula_v0_1_0.md` and this note.  #26 is on `fix/26-window-fits-monitor` waiting
for review and a hand check on several monitors.  The issues filed on 29 November are then done; next are the import,
export and conversion parts (#15 to #19) and a possible issue for Save as `.sdltb` progress.

## Done

- #30 merged (#36).
- #26: the band in the issue's picture was the upper monitor's taskbar over a window straddling stacked screens.
  The fault the person meant: moved to a monitor with higher scaling, the window kept its size in scaled units (and
  its 960 × 600 minimum), grew in pixels and spread over all three monitors; nothing fitted it to the monitor it was
  on.  `Ui/WindowFit.cs` follows the main window's `WM_ENTERSIZEMOVE`, `WM_EXITSIZEMOVE` and `WM_DPICHANGED`: after a
  scaling change (when the drag ends, or at once otherwise) and when the window first appears, a window in its normal
  state is made no larger than its monitor's working area and moved inside it (`MonitorFromWindow`,
  `GetMonitorInfo`, `SetWindowPos`, in screen pixels), and its minimum size is lowered to the working area.
  Maximised windows are left to Windows.  Not attached in screenshot mode.  TDD 2, changelog.
- No unit test: window handling in the WPF layer.  Tests unchanged and passing.

## Hand checks

- [ ] Drag the window from a 100 % monitor to a 150 % or 200 % one: when let go, it fits that monitor.
- [ ] Win+Shift+Left/Right between monitors with different scaling: it fits at once.
- [ ] Change a monitor's scaling while vocabula is open on it: it fits.
- [ ] Maximised, moved between monitors: maximised on the new one, as before.
- [ ] Back on the large monitor, the window can be made as large as before and not smaller than 960 × 600.
- [ ] Start with a remembered size larger than the monitor (set `WindowWidth` in `settings.json`): it opens fitted.
- [ ] From earlier notes: the hand checks in notes 04 to 07, the update from 0.1.0.
