# The Assistant

The Assistant is an AI model you talk to in the Assistant panel.  It reads and searches the termbases open in vocabula, and adds, changes, checks and merges entries when you ask.  Every change waits for your approval, and each request's changes can be reverted.

The **Assistant** button in the top bar, or Ctrl+Shift+A, shows the panel and puts the keyboard in its message box.  The panel folds like the others (see [The Termbases workspace](termbases-workspace.md)).

## Asking

Type a request and press Enter; Shift+Enter starts a new line.  While a request runs, the button becomes **Stop**, and Esc in the box stops it too.  Some examples:

- "Which terms for printer are in this termbase?"
- "Add an entry for stethoscope, with the German Stethoskop, subject Medical."
- "Set the status of every German term in the selected entry to Approved."
- "Which English terms are translated differently into German?"
- "Fill in the missing German definitions as drafts."

The Assistant knows what is on screen when you ask: the termbase chosen, the source and target languages, the entry shown and the search.  "This entry" means the entry shown.  It replies in the language you write in.

What the Assistant writes itself, such as a definition or a translation, is its draft: check it before you rely on it.

## What you see

- Each step the Assistant takes is a line with the tool it used.  Click it to see what was sent and what came back.
- Some MCP servers mark part of an answer as meant for you.  It is shown under the step in a frame with the server's name, in the server's own words.  **Show all** shows the rest of a long one.
- Searches and checks show every entry they find in a list, with **Open**, which shows the entry in the Terms panel.
- **Allow this?** cards ask before a change: **Allow** once, **Always allow** that tool from now on, or **Decline**.  Deleting and merging entries always ask, and have no Always allow.
- At the end of a request that changed entries, **Changed in this request** lists each change, with **Revert**, which puts them all back.  Revert works while nothing else has changed those entries since.
- If the reply says something was changed and nothing was, a note says so.

Under the model's name, the panel shows the tokens this conversation has used and, if you have set the model's prices in Settings, what they cost.  The services report tokens but not costs, so the cost is worked out from your prices and is approximate.  "At least" means some requests went to a model without prices.  Without a price for the model, the line says so and **Set prices** under it opens Settings.

While the Assistant works, the line above the box says what it is doing (thinking, or the tool it is running) and, after a couple of seconds, how long it has taken.  When it runs a term extraction, the line also gives the step under way.

**Copy the conversation** and **New conversation** are in the panel's header.  The conversation is kept, encrypted for your Windows account, until you start a new one; typing `/clear` does the same.

## What the Assistant can do

| Reading | Changing | Checking |
|---|---|---|
| List the open termbases, read a termbase's definition, search terms (every search type), list entries alphabetically, read entries, show an entry, read this help | Add entries, change entries (fields, terms, languages), delete entries, preview and run a batch change (see [Batch changes](batch-changes.md)) | Find duplicates and merge entries (see [Duplicates and compacting](duplicates-and-compacting.md)), run a filter, find entries missing a term or a field, check entries for problems, find terms translated differently, check a termbase is ready for AI translation (see [Ready for AI translation](ready-for-ai.md)) |

The Assistant can also work in the [Extract workspace](extract.md): add sources and set the languages and termbase, run an extraction, list and read the candidates, review them with you (accept, reject, edit, merge, each listed with Revert), ask the AI model about chosen candidates, and add the accepted ones to the termbase.  What it does shows in the workspace, and what you do there it sees.  A step that sends requests to a hosted AI model always asks first and shows the estimate, whatever the tool's setting; adding to a termbase always asks.

The Assistant can also work with [Trados Cloud](cloud.md), in the accounts set up in Settings › Trados Cloud: list an account's termbases, read one's languages and fields, search one with Trados Cloud's own search, and open one as a working copy, which it then reads and changes like any open termbase.  It can save that copy's changes to Trados Cloud, refresh it with changes made there, and upload an open termbase as a new cloud termbase.  Saving and uploading change a termbase other people may use and can't be reverted from the pane, so they always ask; entries someone changed in Trados Cloud since are held back unless you agree to write over them.

History (who created or changed an entry, and when) is written with the name in Settings › General, as when you edit by hand.

## Settings

Settings › Assistant chooses the AI model:

| Setting | What it does |
|---|---|
| Service | Anthropic, OpenAI, or an OpenAI-compatible service: Azure OpenAI, Google Gemini, Mistral, DeepSeek, Ollama or LM Studio on this computer, or any other. |
| Address | For an OpenAI-compatible service: choose one from the list or type it.  For Azure OpenAI, put your resource's name in place of `your-resource`. |
| API key | Encrypted for your Windows account.  Once saved, the field shows only its first three and last four characters, such as `sk-…X9aQ`, so you can tell which key it is; typing a new key replaces it.  A service on this computer needs none. |
| Model | Type a name, or **List the service's models**.  **Test** sends one short message with these settings. |
| Context size, thinking, starting Ollama | For Ollama on this computer: how much of the conversation the model sees at once, whether it thinks before answering, and whether vocabula starts Ollama when needed.  An Ollama vocabula started stops when vocabula closes. |
| Longest answer, steps per request | Limits on each reply and on how often the Assistant goes back to the model in one request. |
| Your instructions | Added to every conversation, for example which status new entries get. |
| Tools | Each tool is Allow, Ask first or Off.  **Don't ask before tools run** makes Ask first count as Allow, except deleting and merging. |
| Costs | What you pay for the chosen model per million tokens, from the service's price list: input, output and, if the service charges less for it, cached input.  Each model keeps its own prices.  **Currency** is written after amounts as you type it (GBP, EUR, $).  **Spending limit for a term extraction run**: a run whose estimate is over it asks first, and a run that reaches it stops and keeps what it has found (see [Extracting terms](extract.md)). |

The Assistant sends your requests, with the terms and entries it reads, to the service chosen.  A service on this computer, such as Ollama, keeps everything on it.

## MCP servers

The Assistant can also use the tools of other MCP servers: machine translation, dictionaries, Trados or Weava, for example.  Set them up in Settings › MCP servers.

- **MCP Helper…** sets a server up for you: type its name, its address, its documentation page or a configuration snippet.  It looks the server up in the MCP Registry, finds out how it signs in, and, with an AI model set up, explains what to do and answers questions.  **Fill in the settings** puts what it found into the list.
- **Add** starts an empty server; **Import…** reads the servers you set up for Claude Desktop, Claude Code, Cursor or VS Code.
- **Add Weava** adds RWS's Weava with its address filled in.  Weava signs in with the client ID and secret of a Trados application that an administrator has registered for Weava.  Under **Sign in with**, type them as **This client ID and secret** (from the application's **API Access** tab), or choose a Trados Cloud account from [Settings › Trados Cloud](settings.md), which shares the token vocabula already keeps for it.  Tools that only read are allowed; the others ask first.  Typing "Weava" or its address into the MCP Helper does the same.
- **Test connection** on Weava says when it shows no tools, or no transformation tools: which tools a client sees is set for the tenant and the client, and RWS enables the transformation tools per account.  Each tenant has a daily allowance of tool calls; once it is used up, Weava refuses calls until the next day.
- For a web address, **Trados Cloud account** chooses an account whose client ID and secret sign in to the server, in place of the browser or a header.
- A server is either **a command on this computer**, which vocabula starts, or **a web address**.  For a web address, sign in with the browser (**Sign in**), or set a header with a key the service gave you.  Keys, secrets and tokens are kept encrypted.
- **Test connection** connects once and lists the server's tools.  Each tool can be allowed, asked about first, or switched off; **Its tools** sets the rest, and tools the server marks as only reading can be allowed together.

Servers that are on connect when the Assistant is first used, and again after you press OK in Settings.  The line under the model's name says how many are connected and how many tools they give.  A server's tools work like vocabula's own: those that ask first show a card, and **Always allow** remembers the answer for that tool.  The AI service may take only so many tools at once (OpenAI takes 128): the Assistant then sends vocabula's own and the ones that best fit your request, and finds others when it needs them.

A translation tool of one of these servers can also check that the service applies a termbase's terms: see [Translation check](translation-check.md).

What a server's tools return comes from that service.  The Assistant treats it as data, and sends it to the AI model with the rest of the conversation.  That includes a part the server marked as meant for you.

## Other programs

Settings › Other programs lets programs on this computer, such as Claude Desktop or Claude Code, use the Assistant's tools on the termbases open in vocabula, through the Model Context Protocol (MCP).  It is off until you turn it on.

1. Tick **Let other programs use vocabula's tools** and press OK.  vocabula listens on 127.0.0.1 only, at the port shown, and every program needs the token.
2. **Copy for Claude Desktop** copies an entry for Claude Desktop's configuration file, under `mcpServers`; it starts vocabula's relay, which reads the token itself.  Restart Claude Desktop after adding it.
3. **Copy for Claude Code** copies the command that adds vocabula to Claude Code, with the token; run it in a terminal.

vocabula must be open for programs to reach it.  A tool that changes entries asks you in the Assistant panel first, named with the program, whatever your Settings say; the change can be reverted there.  If the program stops waiting before you answer, or you don't answer within five minutes, the question is withdrawn and nothing is changed.  **New token** makes a new one; programs using the old one must be connected again.
