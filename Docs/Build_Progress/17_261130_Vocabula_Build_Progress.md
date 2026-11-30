# Vocabula build progress 17, 30 November 2026: Weava and Trados Cloud sign-in for MCP servers (#66)

## Kickoff prompt for the next session

Read `CLAUDE.md`, `Docs/Design/TDD_Vocabula_v0_1_0.md` (12.9 and 13.1) and notes 15 to 17.  Check whether #57's and
#66's pull requests are merged and the main checkout is level with `origin/main`.  Go through the hand checks below.
Nothing about Weava that isn't public goes into the repository, issues or pull requests.

## Agreed

- Weava easy to connect: one button in Settings › MCP servers, signing in with a Trados Cloud account already set up,
  as editantML does, so the token kept for the Cloud workspace is shared and costs no extra sign-ins.
- Any server at a web address can sign in with a Trados Cloud account, not only Weava.
- Public wording only: what vocabula does, and that an administrator enables the account's application for the server.

## Done

- `Ai/Mcp/McpTradosSignIn.cs`: `McpTradosSignIn` (the account's token through `TradosCloudClient.AccessTokenAsync`,
  the accounts and save hooks) and `McpPresets` (Weava's address, `IsWeava`, the Weava preset).
- `McpServerConfig.TradosAccount`; `HttpTransport` takes the account's token before browser sign-in, renews it once on
  401, and words 401 and 403 for an account.
- Settings › MCP servers: Add Weava (selects an existing Weava server instead of adding another) and the Trados Cloud
  account field.  The MCP page now shares the Cloud page's working copy (`CloudCopy`), as it is built first.
- The MCP Helper knows Weava by name and address and gives the server the preset's settings.
- `AssistantText.Describe` words `CloudException`.
- 12 strings in all eleven files; help `assistant.md`; TDD 12.9; changelog.

## Checked

- Build clean.  Two new tests in `McpClientTests`: the preset, and a stand-in server receiving the account's kept token,
  refusing it (the words name the account's application) and the account missing.

## Hand checks still to do

- Add Weava with a real Trados Cloud account whose application is enabled for Weava: Test connection lists the tools.
- Add Weava without an account: browser sign-in.
- The MCP Helper with "Weava" typed.
- A picture of Settings › MCP servers with Weava added (no command-line option opens Settings for pictures).

## Follow-ups

- #62, #63 and #64, filed earlier, build on this connection.
