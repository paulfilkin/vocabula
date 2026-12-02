# Vocabula build progress 29, 1 December 2026: CLAUDE.md, the Readme picture and custom themes (#101, #103, #21)

## Kickoff prompt for the next session

Read `CLAUDE.md` and note 29.  #21 is built on `feature/21-custom-themes`, not committed: do the hand checks, then
commit and open the pull request when asked.  #105 (fonts and sizes) builds on it.

## Agreed

- #101: the rules `~\.claude\CLAUDE.md` holds for every repository came out of `CLAUDE.md`, and so did the version
  numbers, which had gone stale.
- #103: the Readme's Extract picture showed the old pale highlighting; retaken from the current build.
- #21 split: colours here, fonts and sizes in #105 (one family and size per role: interface, headings, terms, entry
  text).  Decisions 1 to 14 are on #21: JSON theme files, Fluent's accents worked out from the brand, colours grouped
  by role (each colour is shared across parts of the application), the Themes page acting on files at once, themes
  stored by a fixed id.  Decision 15, after trying the page: the contrast flags are sentences, not ratios, and each
  flagged colour offers the nearest darker and lighter shade that passes against all its partners.

## Done

- #101 (PR #102) and #103 (PR #104), merged.
- #21, on the branch:
  - `Ui/ThemeFile.cs` (no WPF, compiled into the tests): `CustomTheme`, `ThemeKeys` (25 keys by group),
    `ThemeFile.Read`/`Write` with `ThemeProblem` codes, `ThemeStore` (`%AppData%\Vocabula\Themes\<id>.json`).
  - `Ui/ThemeContrast.cs`: the contrast pairs moved out of `ContrastTests`, the ratio, `Failures`, `Shades` (the
    passing shades, decision 15) and `Accents`.
  - `ThemeManager.Apply(choice, light, dark)`, `Preview`, `BaseColours`, `FullColours`; a theme's colours over a fresh
    copy of its base palette.
  - Settings: Theme for Light and Theme for Dark on General (`AppSettings.LightTheme`, `DarkTheme`); the Themes page
    (`SettingsWindow.Themes.cs`); `ThemeEditorWindow` with Windows' colour dialog (`ChooseColor`), Reset, and the
    contrast list.
  - `--theme <name>` and `--theme-editor`.
  - 122 strings in all eleven languages (the translations by a subagent, unreviewed), help (`settings.md`: Themes,
    Editing a theme), TDD 5, 5.3 (new), 6.4, 7 and 8, changelog under 0.1.6, `CLAUDE.md`.
  - Tests: `ThemeFileTests` (round trip, every refusal, the store, the keys against the palettes, the accents, the
    contrast failures, the shades offered, a string for every code, group and colour).

## Checked

- Build clean; tests 636 passing, 37 skipped without test data.
- Check pictures: the theme editor (an example dark theme, one pair flagged), and the main window with a theme of
  one's own applied through `--theme <name>` (the file written to `%AppData%\Vocabula\Themes` and removed after).
- Accessibility reports for Settings and the editor: no problems.  The Themes page's buttons are disabled in
  screenshot and report runs (they write files), so its Tab order past the list isn't in the report.

## Hand checks still to do

- The Themes page in a real run: New from Dark, edit, Save; Duplicate, Rename, Delete (one in use falls back to the
  built-in); Export, then Import (arrives as "name (2)"); import a foreign JSON file (refused with the reason).
- Windows' colour dialog: the colour comes back, and a see-through top bar colour keeps its transparency.
- General: choose a theme for Dark, Cancel, and the colours go back; OK, restart, and it is still used.
- Match Windows with a light and a dark theme of one's own, switching Windows' app mode.
- A Windows contrast theme on with a theme of one's own chosen: the contrast theme wins.
- The editor and the page in Arabic (right to left) and at 200 % zoom.
- Narrator on the editor: each colour's name, value, and the ratio as help text; the Try buttons' names.
- The Try buttons: a click uses the shade, the flags clear, and the focus lands on the colour's value.

## #105, fonts and sizes (on `feature/105-theme-fonts-and-sizes`, not committed)

- Decisions 1 to 7 on #105: every window follows the interface font through `UiKit.Typeface` (beyond #21's decision
  4); one size per role, the steps in proportion; fonts apply in high contrast; 8 to 48 points; a missing font falls
  back with a note; the font keys move out of `Theme.xaml` into a dictionary `ThemeManager` adds after it.
- Done: `ThemeFonts` and the `fonts` object in the theme file, `ThemeManager.Type`, `Theme.xaml` and `MainWindow.xaml`
  on `DynamicResource`, 21 windows and the two small dialogs on `UiKit.Typeface`, the entry view, help and the
  Assistant's text on the keys, the editor's Fonts group, 15 strings in all languages, help, TDD 5.3, changelog,
  `CLAUDE.md`.
- Beyond the plan: `ThemeFile.Read` threw on a version or size written as text instead of refusing the file; both
  are refused now, with tests.  The version case came from #21.
- Checked: build clean, tests 648 passing; the default look unchanged in a picture; a theme with Georgia at larger
  sizes applied across the main window; the accessibility report on the editor, no problems.
- Hand checks: choose fonts and sizes in the editor and watch them apply; a typed font that isn't installed shows
  the note; Reset for a role and for the group; a theme with fonts exported and imported.

## Follow-ups
- Reset puts a colour back to the base palette (Light or Dark), not to the theme a new one was started from; Cancel
  covers going back to how the editor opened.  Change if that reads wrong in use.
