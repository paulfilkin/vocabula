# Vocabula build progress 09, 30 November 2026: other MCP servers' tools in the Assistant (#22)

## Kickoff prompt for the next session

Read `CLAUDE.md`, `Docs/Design/TDD_Vocabula_v0_1_0.md` (12.9) and this note.  #22 is on `feature/22-mcp-client`
waiting for review; it is the last change for 0.1.2, which the person releases with multifariousRelease.  Weava's MCP
server is the one that matters; its sign-in was still being settled, so try it against Weava when it is ready.

## Done

- #26 merged (#37).
- #22, the whole issue, helper included:
  - `vocabula/Ai/Mcp/`: `McpClient` (stdio and Streamable HTTP), `McpHub`, `McpServerConfig` (and its import from
    Claude Desktop, Claude Code, Cursor and VS Code) and `McpOAuth` from Mycelia's port; `McpSetup` (SetupPlan,
    McpProbe, McpDocs) and `McpRegistry` from multifariousStudio.  `vocabula/Ai/ToolBudget.cs` (find_tools).  The
    sign-in callback is `http://127.0.0.1:47832/callback`, beside vocabula's own server at 47831.
  - The Assistant: `AssistantSession.Hub` and `McpTools()`; MCP tools named `server__tool` beside vocabula's own,
    approved the same way, Always allow kept with the server; the budget for OpenAI's 128 tools (and a stated smaller
    limit), 16 places for a model on this computer; a prompt section on where the tools come from; the pane's tools
    line counts servers and their tools.  The main window connects when the Assistant is first needed and after
    Settings › OK, refuses vocabula's own relay and server, and saves refreshed tokens.
  - Settings › MCP servers (`SettingsWindow.Mcp.cs`) from Mycelia's Options page with its sign-in part; the MCP Helper
    (`McpHelperWindow`) from multifariousStudio, its prompt now answering in the person's language.
  - About 280 strings in all eleven languages (`McpSrv_`, `Mcp_`, `McpOpt_`, `McpHelp_`, a few `Asst_`).  TDD 12.9
    (12.8's #69 line removed), the `assistant` help page's MCP servers section, the changelog.
  - Tests: `McpClientTests`, with a stand-in Streamable HTTP server.  Build clean; with test data 527 tests, 514
    passed, 13 skipped, none failed.  The accessibility report (every Settings page, MCP servers included) found no
    problems.  There is no command-line picture of Settings or the MCP Helper, so how they look is a hand check.
- The port was split between this session and three helpers (sign-in, setup and registry; the helper window; the
  translations of this session's strings), each writing its strings to a file merged here.

## Known gaps

- The MCP Helper's requests to the AI model aren't added to the Assistant's cost line, and it doesn't start Ollama.
- The translations of the MCP Helper's window title (MCP-Helfer, Ayudante de MCP, Aide MCP, Guida MCP, MCP ヘルパー,
  MCP 도우미, Помощник MCP, MCP 向导, دليل MCP, מסייע MCP) want a native speaker's look, as do all the translations.
- Server instructions (initialize's `instructions`) aren't passed to the model.

## Hand checks

- [ ] Add Weava (web address, browser sign-in): Sign in opens the browser, the status says signed in, Test connection
  lists its tools, OK; the Assistant's tools line counts it, and a question uses its tools with a card.
- [ ] A stdio server (the Language Weaver MCP or Trados PowerShell MCP from their repositories): Add, Test, OK; a tool
  call asks first; Always allow then runs without asking after a restart.
- [ ] With OpenAI and the Trados PowerShell server's 150 tools: the request goes through; a request for a tool not sent
  calls find_tools first.
- [ ] Import… on a Claude Desktop configuration with servers.
- [ ] MCP Helper…: look up "Language Weaver" or a server's address; Fill in the settings fills the chosen empty server.
- [ ] Adding vocabula's own relay (`vocabula.exe --mcp-relay`) is refused with the reason.
- [ ] Check pictures of Settings › MCP servers and the MCP Helper in light, dark, Arabic and high contrast.
