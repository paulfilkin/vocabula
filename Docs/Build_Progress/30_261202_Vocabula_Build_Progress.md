# Vocabula build progress 30, 2 December 2026: Weava's own connection (#110)

## Kickoff prompt for the next session

Read `CLAUDE.md` and note 30.  #110 is merged (PR #111) and `main` is level with `origin/main`.  Do the hand checks
below against the real Weava server.  Board 11 has #23, #24 and #25 in Todo.  Nothing about Weava that isn't public
goes into the repository, issues or pull requests.

## Agreed

- Connecting to Weava wasn't working, and #66 had added Weava as a preset of the generic MCP server: every generic
  sign-in option on show, and browser sign-in when no Trados Cloud account was chosen.  Weava now connects as Weava.
- Decisions 1 to 5 are on #110:
  1. Credentials typed on the Weava server, or a Trados Cloud account's, which needs no account ID for this.
  2. No browser sign-in for Weava.
  3. Weava stays in Settings › MCP servers with its own editor.
  4. Other web-address servers keep signing in with a Trados Cloud account.
  5. Branch `feature/110-weava-connection` (the Feature form, not Bug).
- The MCP clients registration at Weava's end was confirmed as set up, the same as editantML's, which works.

## Done

- `McpServerConfig.Credentials` (`McpClientCredentials`): client ID, secret and kept token, encrypted.
- `TradosCloudClient.RequestTokenAsync`: the client-credentials request, shared by the Cloud workspace and Weava.
  `CloudAccount.HasCredentials` and `CloudSettings.WithCredentials`; `AccessTokenAsync` needs no account ID.
- `McpTradosSignIn.TokenAsync(config)`: an account's token or the server's own, saved through
  `McpOAuth.TokensChanged`.
- `McpPresets`:
  - `Weava` without browser sign-in;
  - `Correct`, run in `AppSettings.Load` and on edit, which drops browser sign-in and headers from a Weava server and keeps its tool policies;
  - `IsDailyLimit`;
  - `TestHost`, an `AsyncLocal` that makes a stand-in server Weava's for one test.
- `HttpTransport`: no headers for Weava; 401 and 403 worded as the client not registered for the tenant; the daily
  limit worded in an HTTP refusal, a JSON-RPC error and a tool's result.  Test connection explains no tools and
  absent transformation tools.
- Settings › MCP servers: Weava's own fields (intro with its address, Sign in with, client ID, secret) in place of
  the transport's.  The MCP Helper hands "Weava" or its address to Settings unprobed (`ChoseWeava`).
- 13 new strings and one changed in all eleven languages (translations by a subagent, unreviewed);
  `McpOpt_WeavaAddedBrowser` and `Mcp_NoteWeava` removed.  TDD 12.9, help `assistant.md`, changelog under 0.1.7.

## Checked

- Build clean.  Tests 653 passing, 37 skipped without test data (CI's command).
- Five new tests in `McpClientTests`:
  - the preset;
  - the correction;
  - its own credentials against a stand-in sign-in service: the token kept and reused, a typed header not sent, and each refusal's words;
  - an account without an account ID;
  - the daily limit.

## Hand checks still to do

- Weava with its own client ID and secret: Test connection lists the tools; the token is kept across a restart.
- Weava with a Trados Cloud account: Test connection lists the tools.
- A Weava server saved before #110 (browser sign-in on) loads corrected, its tool policies kept.
- The MCP Helper with "Weava" typed: Settings selects or adds the Weava server.
- The Weava editor in Arabic (right to left), at 200 % zoom, and with Narrator.  No command-line option opens Settings,
  so it has no check picture or accessibility report.

## Follow-ups

- The translations of "tenant" (no file had one before) and "transformation tools" are guesses; Hebrew "דייר" reads
  as a residential tenant.  Worth a look when the translations are reviewed.
- A command-line option that opens Settings on a page would allow check pictures and the accessibility report for it.
- Note 29 is still untracked beside this one.
