# Vocabula build progress 19, 30 November 2026: Translation check (#63)

## Kickoff prompt for the next session

Read `CLAUDE.md`, `Docs/Design/TDD_Vocabula_v0_1_0.md` (9.21 and the Translation check window in 4) and notes 17 to 19.
Check whether #63's pull request is merged and the main checkout is level with `origin/main`.  Go through the hand
checks below.

## Agreed

- The test text from entries with a preferred target term: the source term's context sentence, or the term alone.
  No AI model step for terms without context (possible later as an option).
- One call per target language, numbered lines, read back by number or as a whole; inflection by the stemmers.
- The tool's parameters guessed from its schema and shown for correcting; what will be sent shown before sending.
- No Assistant tool: the Assistant can call a server's translation tool itself.

## Done

- `terminology/Exchange/TranslationCheck.cs`: `TranslationTestItem`, `TranslationOutcome`, `TranslationResult`,
  `Build`, `Item`, `Text`, `Evaluate`, `Contains`.
- `vocabula/Ai/Mcp/McpTranslation.cs`: `TextParameters`, `TakesText`, `Rank`, `Guess`, `Code`, `Arguments`,
  `ReadTranslation`, `CheckAsync`.
- `Ui/TranslationCheckWindow.cs`; Translation check… in Termbase details and a row's right-click;
  `TermbasesWorkspace.McpHub` (the Assistant's hub); `--translation-check`.
- 46 strings in all eleven files; help page `translation-check.md` with links from the index, the Termbases workspace
  and the Assistant pages; TDD 4 and 9.21; changelog; CLAUDE.md.

## Checked

- Build clean.  Five tests in `TranslationCheckTests`, one of them against the stand-in MCP server (now
  `internal` in `McpClientTests`); the outcomes' strings in `InterfaceStringsTests`.  Full suite: the known local
  failure only.
- A picture of the window with no server connected.

## Hand checks still to do

- A real run with a machine translation MCP server: the guessed parameters, the codes, the answer read, the results.
- A tool whose answer is JSON, and one that loses the line numbers.
- Several target languages, Cancel during a call, a failed call.
- Right to left and high contrast.

## Follow-ups

- #64.
