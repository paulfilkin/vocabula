# Vocabula build progress 20, 30 November 2026: translation memory matches in Extract (#64)

## Kickoff prompt for the next session

Read `CLAUDE.md`, `Docs/Design/TDD_Vocabula_v0_1_0.md` (9.14, the Extract workspace in 4) and notes 18 to 20.  Check
whether #64's pull request is merged and the main checkout is level with `origin/main`.  Go through the hand checks
below.

## Agreed

- Extract only.  Termbase entries missing a target language are left to the Assistant, which can call a lookup tool
  and edit entries; a follow-up issue if wanted.
- Matches become segments of the extraction and are paired as a bilingual file is (statistics from two matches, the
  model's targets step when chosen).
- A document's target language can come from the termbase, so documents can be looked up too.
- The issue's "ranked above machine translation" doesn't apply: Extract has no machine translation step.

## Done

- `terminology/Extraction/MemoryLookup.cs`: `MemoryMatch`, `SegmentsToSend`, `Accept`, `AddMatches`, `Pair`, `Mark`.
  `CandidateMethods.Memory`; `TermPairing.Pair` takes `alsoIn`.
- `vocabula/Ai/Mcp/McpMemory.cs`: `MemoryPlan`, `MemoryOutcome`, `Rank`, `Unfilled`, `PerCall`, `Other`, `Arguments`,
  `Plan`, `ReadMatches`, `LookupAsync`.
- `ExtractionSession.AddMemoryMatchesAsync`; a run removes match segments first.
- `Ui/Views/ExtractMemoryWindow.cs`; Look up in a translation memory… in the Candidates panel; match segments in Context;
  `ExtractWorkspace.McpHub`; the termbase's languages as targets for documents; `--extract-memory`.
- 35 strings in all eleven files; help `extract.md` (Translation memory matches); TDD 4 and 9.14; changelog; CLAUDE.md.

## Checked

- Build clean.  Four tests in `MemoryLookupTests`, one against the stand-in MCP server.  Full suite: the known local
  failure only.
- A picture of the window with no server connected.

## Hand checks still to do

- A real lookup tool: the guessed parameters, the other settings for a memory id, the matches read, the pairing and
  the model's step.
- A document with the termbase's target language, looked up.
- Saving and opening an extraction with matches; running again drops them.

## Follow-ups

- Termbase entries missing a target language from their context sentences, if wanted.
