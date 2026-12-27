# Translation check

When a termbase is meant to steer a translation service, the translation check shows whether it does.  vocabula makes a short test text from the termbase's entries, sends it through a translation tool of one of your MCP servers, and checks the translation for the preferred terms and the forbidden ones.

The check uses the MCP servers set up in Settings › MCP servers (see [The Assistant](assistant.md#mcp-servers)), such as a machine translation service.

## Setting it up

Select **Translation check…** in Termbase details, or right-click a termbase in the Termbases panel.  The Translation check panel opens beside the Terms panel with its settings.  It folds and closes like the other panels, and only one of Translation check, Ready for AI translation and Duplicates is on show at a time.

- **Translation tool**: the tools of your connected servers that take a text, those that translate first.
- **Text goes in**, **Source language goes in** and **Target language goes in**: which of the tool's settings take the text and the languages.  vocabula guesses them from the tool's description; change them when the guess is wrong.  A tool without a source language setting detects it itself: choose (none).
- **Language codes**: `de-DE` or `de`, as the tool expects.  When the tool lists the codes it takes, vocabula uses one of those.
- **Source language** and **Target languages**: one call is made for each target language ticked.
- **Entries to use**: 20, 50 or 100 entries chosen at random, or all of them; and, when the termbase has filters, which entries to choose from.

An entry is used when it has a term in the source language and a preferred term in the target language.  The term's context sentence is sent when it has one that contains the term; otherwise the term on its own.  Status and context fields are recognised by name, as in [Ready for AI translation](ready-for-ai.md).  Without a status field, the first target term is the one expected.

## Sending

**Prepare** shows what will be sent before anything is: how many terms, calls and characters, the server and tool, and the first call's settings with the text, one numbered line for each term.  The service may count the calls against its limits or credits.  **Send** sends them, one target language at a time; **Cancel** stops after the call in progress.  **Change settings** goes back to the settings.

## Results

One row for each term and target language, with problems first:

| Result | Meaning |
|---|---|
| Used | A preferred term is in the translation, in capitals or small letters.  A term in capitals is found only in the same capitals: "it" isn't the term "IT", and "pdf" isn't found for "PDF" unless the entry has it as a term too. |
| Used in another form | A preferred term is there in another form, such as a plural, by the language's stemmer.  In a German compound with a hyphen only the last part can differ: "Geräte-Handbuchs" is a form of "Geräte-Handbuch", "Gerät-Handbuch" is a different term.  After a term in capitals the ending is in small letters: "LEDs" is a form of "LED", "aid" isn't a form of "AIDS". |
| Admitted term used | An admitted term is there, and no preferred one. |
| Not used | None of the entry's target terms is there. |
| Forbidden term used | A term marked forbidden or deprecated is there, whatever else is. |

Each row shows the translated line and its entry; choose a row, or its entry number, and the entry is shown in the Terms panel.  **Next** and **Previous** step through the problems not yet ticked.  Tick a row when you have dealt with it: the panel doesn't tick rows itself, because finding out whether a change worked means sending the text again.  When the translation loses the line numbers, each term is looked for in the whole translation, and the results say so.

What the service returns is checked as text: a term that appears for another reason counts as used.

A term counted as used can still be in a wrong sentence: the check doesn't look at its grammar or at the words around it, so read the translated line too.  Each term is sent in a short sentence of its own, so a long document, with several terms in one sentence or one term inside another, may come out worse than the check shows.
