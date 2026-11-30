# Vocabula build progress 14, 30 November 2026: TBX, UTX and TMX glossaries (#17)

## Kickoff prompt for the next session

Read `CLAUDE.md`, `Docs/Design/TDD_Vocabula_v0_1_0.md` (9.18 especially) and notes 12 to 14.  Check whether #17's pull
request is merged and the main checkout is level with `origin/main`.  Go through the hand checks below, then take the
next open issue; #19 (the Convert workspace) builds on this one.

## Done

- `Exchange/DataCategories.cs`: the TBX data categories, their elements, levels and picklists, field names and
  aliases, value meanings; languages of glossary files.
- `Exchange/Tbx.cs`: reads TBX 2002, v2 and v3 (DCA and DCT style); writes TBX 2002, v2 Default and Basic, v3 Core,
  Min and Basic.  Fields a dialect lacks as `descrip` (2002, v2 Default) or `<note>name::value</note>`.
- `Exchange/Utx.cs` (UTX 1.11) and `Exchange/TmxGlossary.cs` (TMX 1.4 as a glossary).
- `ExchangeFormats`: Tbx, Utx, Tmx; `.txt` starting `#UTX` is UTX; `ReadEntries` for the formats that hold entries.
  `TermbaseImport.Compare(path)` reads any of them; Update from file takes them with `FileCoverage.Found`.
- `TermbaseError.ImportWrongFormat`.
- Import's file filter; the Export window's twelve formats, its languages for UTX (two, the first two ticked) and TMX,
  the definition only for MultiTerm XML and spreadsheets; `--export` takes the new names.
- Help (import-export, "TBX, UTX and TMX"), TDD 4 and 9.18, changelog, CLAUDE.md.

## Checked

- Build clean.  Tests with test data: 567, all pass but the empty `TMX Extract test.ttb` (note 13).  Sixteen new in
  `GlossaryExchangeTests`.
- Pictures of the Export window with UTX (light) and TBX v3 Basic (dark).

## Hand checks still to do

- TBX from Trados Cloud's export (Public API) and from MultiTerm Convert (TBX 2002) imported into a termbase.
- A TBX v3 Basic file checked by an outside validator (the LTAC schemas), and opened in another tool.
- UTX and TMX glossaries opened in the tools that use them.

## Follow-ups

- The official TBX schemas as test resources, once their licence allows it.
- Sub-fields are written after their field at the same level, not in `descripGrp`.
- History in TBX keeps the day, not the time.
