# Vocabula build progress 31, 2 December 2026: what the translation check doesn't measure (#116)

## Kickoff prompt for the next session

Read `CLAUDE.md` and note 31.  #116 is merged (PR #117) and `main` is level with `origin/main`.  The Weava hand
checks from note 30 are still open.  Board 11 has #23, #24 and #25 in Todo.

## Agreed

- #116: say in the translation check's help what the check doesn't measure.  It reports whether a preferred term
  appears, not whether the sentence around it is right, and its test text is one short sentence for each term.
- No change to the design of the Assistant, the MCP server, Ready for AI translation or the translation check.

## Done

- #116 (PR #117): a paragraph at the end of Results in `vocabula/Help/en/translation-check.md`.  A term counted as
  used can still be in a wrong sentence; the one-sentence-per-term test text may come out better than a long
  document.

## Checked

- Nothing built or run: help text only, no links added.  CI's Build and test ran on PR #117.

## Documents

- Help `translation-check.md`.  No TDD, string or changelog change.

## Hand checks still to do

- From note 30, still open:
  - Weava with its own client ID and secret: Test connection lists the tools; the token is kept across a restart.
  - Weava with a Trados Cloud account: Test connection lists the tools.
  - A Weava server saved before #110 (browser sign-in on) loads corrected, its tool policies kept.
  - The MCP Helper with "Weava" typed: Settings selects or adds the Weava server.
  - The Weava editor in Arabic (right to left), at 200 % zoom, and with Narrator.

## Follow-ups

- Ready for AI translation could flag a source term that contains another entry's source term ("after surgery" and
  "surgery"), which a translation service may apply twice or wrongly.  Not raised.
- From note 30: the translations of "tenant" and "transformation tools" are guesses; a command-line option that opens
  Settings on a page would allow check pictures for it.
- The skill's `references\` folder is missing from the installed plugin copy (`AppData\Roaming\Claude\rpm\…`); the
  copy in `~\.claude\skills\` has it.
