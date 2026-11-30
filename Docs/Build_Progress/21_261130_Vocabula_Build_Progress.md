# Vocabula build progress 21, 30 November 2026: glossary documents (#18, closing #16)

## Kickoff prompt for the next session

Read `CLAUDE.md`, `Docs/Design/TDD_Vocabula_v0_1_0.md` (9.22 and the Glossary document window in 4) and notes 19 to
21.  Check whether #18's pull request is merged (it closes #16 too) and the main checkout is level with `origin/main`.
Go through the hand checks below.

## Agreed

- #16 is an umbrella; #18 was its last open part.
- #18 became a glossary document the person designs, in Word (.docx), not HTML and RTF: a cover page, chosen content
  and labels, a dictionary or a table, letter headings and contents, and the formatting, with layouts saved by name.
  HTML, PDF and printing are left to Word.  The issue was reworded to match.

## Done

- `terminology/Exchange/Glossary.cs`: `GlossaryLayout`, `GlossaryField`, `GlossaryWords`, `GlossaryContent` and its
  records.  `terminology/Exchange/GlossaryDocx.cs`: the writer, styles, sections, TOC, pictures (`ImageSize`).
- `Ui/GlossaryWindow.cs` and `GlossarySettings` in `AppSettings.Glossary`; Glossary document… in Termbase details and a
  row's right-click; `--glossary`.
- 83 strings in all eleven files; help `glossary-document.md` with links from the index and the Termbases workspace;
  TDD 4 and 9.22; changelog; CLAUDE.md.

## Checked

- Build clean.  Four tests in `GlossaryTests`, the documents checked by `OpenXmlValidator`.  Full suite: the known local
  failure only.
- A picture of the window with its preview on Vocabula sample.
- The preview read the filter choice from a background thread at first, which WPF refuses and the picture run hung on;
  it is read on the interface thread now.

## Hand checks still to do

- A document opened in Word: the cover, the contents filled in on opening, letters on new pages, both arrangements,
  a logo, Arabic or Hebrew, restyling a style.
- A saved layout used with another termbase.
- A large termbase's time to write.

## Follow-ups

- None.
