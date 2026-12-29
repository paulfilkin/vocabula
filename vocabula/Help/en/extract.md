# Extracting terms

The Extract workspace finds candidate terms in your documents, Trados Studio projects and translation memories, finds their translations in bilingual files, and adds the ones you accept to a termbase.  It works by statistics on its own, and better with an AI model set up in Settings › Assistant.

The workspace has three panels, which fold, widen and close like those of the [Termbases workspace](termbases-workspace.md): **Sources**, **Candidates** and **Context**.

## Saving and opening an extraction

An extraction is kept as you work: its sources, languages and termbase, the candidates with their translations and what the AI model found, and your review.  vocabula opens it again the next time you start, so you can leave a long job and come back to it.  What the AI model found is kept, so it is never paid for twice.

At the top of the Sources panel are the extraction's name and three buttons:

- **New extraction** (Ctrl+N) starts again with nothing.
- **Open an extraction** (Ctrl+O) lists the ones you opened or saved last, then **Choose a file…**.
- **Save the extraction as…** (Ctrl+S) puts it in a file of its own (`.vextract`), named after it.  From then on that file is kept up to date.

An extraction not saved to a file of its own is kept for you until you start a new one, so vocabula asks first before New or Open would let one with candidates go.

When you open an extraction, the panel says which sources weren't found, such as a Trados Cloud project, which you add again, and which have changed since it was saved.  Their segments as they were saved stay, so the candidates and Context still work.  **Run** reads changed sources again, and your accepts, rejects and edits stay with the candidates still found.  This is so for every Run.

## Sources

The Sources panel takes you through three numbered steps.  Each one folds away with a click on its heading and then shows a one-line summary of what it holds: the sources, the languages and termbase, and whether the AI model is used.  A step that still needs something opens by itself.  **Run**, the estimate, the progress and the cost stay in view below the steps.

### 1 Sources

The sources you added, each with its kind (Studio project, Studio package, SDLXLIFF, TMX, document or Trados Cloud project) and languages, and a button to remove it.  **Add sources…** opens a window with a tab for each place sources come from:

- **Trados Studio projects** lists the projects in each Trados Studio version's projects list on this computer.  Tick projects, or find them with the search box.
- **Trados Cloud projects** lists the projects in a Trados Cloud account set up in [Settings › Trados Cloud](settings.md#trados-cloud), newest first, with their status, languages and date; archived projects too.  Tick projects to add: vocabula downloads each file's newest version and reads it directly.  The files are kept on this computer, so adding the project again downloads only files that have changed since.  Choose the account at the top when there is more than one; the circular arrow reads the list again.
- **Files and folders**: **Add files…** takes Studio projects (`.sdlproj`), project and return packages (`.sdlppx`, `.sdlrpx`, read without unpacking them), SDLXLIFF and TMX files, and documents: `.txt`, `.docx`, `.xlsx`, `.pptx`, HTML and XML.  **Add folder…** finds the Studio projects in a folder and the folders under it.  What you choose is listed on the tab until you add it.

What you tick or choose stays while you move between the tabs.  **Add** says how many sources you have chosen on all three tabs and adds them all.  While Trados Cloud projects download it becomes **Stop**, and the progress shows above it.  A TMX file can hold more than two languages; any of them can be the source or the target.

The Trados Studio projects list leaves out the Trados Cloud projects Studio shows while you are signed in, when their files aren't on this computer; add those from **Trados Cloud projects** instead.

### 2 Languages and termbase

Choose the **Source language**, and a **Target language** to find translations, or **None** for terms in one language.  A document has no language of its own, so its source language comes from the termbase; its target language can come from the termbase too, for [translation memory matches](#translation-memory-matches).  The **Termbase** starts as the one chosen in the Termbases workspace: terms already in it are marked, and accepted terms are added to it.  With no termbase chosen, the step says so and offers **Open termbase…** and **New termbase…**; a new termbase starts with the languages of your projects and memories.

The sources are read before you run: if nothing can be read in the source language, the line above **Run** says so and **Run** stays unavailable, so nothing is sent to an AI model.

### 3 Options

The options are in two groups: **Candidates**, for what counts as a candidate, and **AI model**, for what the AI model does.

| Option | What it does |
|---|---|
| Fewest occurrences, Most words in a term | A candidate occurs at least this often (2) and has at most this many words (5).  Chinese candidates have 2 to 6 characters. |
| Segments used for translations | Which segments of a Studio file count when finding translations: translated, approved, signed off or locked; or approved and signed off only.  Translation memories always count. |
| Find candidates, translations and base forms with the AI model | The AI model's steps, each on or off for a run, for example for a confidential document and a hosted model. |
| Segments the AI model reads | At most this many segments (1,000) are sent for candidates, each text once, spread evenly through the sources. |
| Terms sent for translations and base forms | The best candidates up to this number (200) are sent for translations and base forms.  Others can be sent from the Candidates panel. |

Without an AI model, the run uses statistics only: the list is longer and noisier, rare terms often get no translation, and terms keep the form that occurs most often.  The note at the top of the AI model group leads to Settings › Assistant.

### The estimate and Run

Before a run, the panel shows what the AI model's steps will send: requests and tokens, and the cost if you have set the model's prices in [Settings › Assistant](assistant.md#settings), or that a model on this computer is used.  **Run** (F5) finds the candidates; while it runs it becomes **Stop**.  A run whose estimate is over your spending limit asks first, and one that reaches the limit stops the AI model there and keeps what it found.

Under **Run**, the progress card lists the steps of the run, or of **Ask the AI model** and **Draft definitions**: reading the sources, finding candidates by statistics, pairing them with translations, and each AI model step that is on.  Each step is marked as waiting, under way, done, stopped or skipped, and the AI model's steps count their requests ("12 of 40"), with a bar under the step under way.  Below the steps are the time taken and, when the AI model is used, its tokens and cost: "about €0.03 of about €0.05" against the estimate.  The cost is worked out from the prices you set in [Settings › Assistant](assistant.md#settings), not from the service's bill.  Once a few requests are back, a line in the warning colour says when, at the rate so far, the whole will cost well over the estimate or more than your spending limit.  Reasoning models, which bill their thinking as output, are the usual cause; vocabula asks them to keep their reasoning low.  Without a price for the model the card says so, and **Set prices** opens Settings.  The card stays after the run until the next one.  While you are in another workspace, the status bar shows the step under way.

**Run the AI model**, beside **Run** once there are candidates, runs the AI model steps that are on in Options on the list as it stands, keeping your review.  The sources aren't read again.  It suits a list made by statistics alone and cleaned of [stop words](#stop-words) first: the AI model's candidates join the list, and translations and base forms are found for the best candidates you haven't rejected.  Its tooltip gives the estimate.

### Stop words

A candidate never starts or ends with a stop word: a grammar word such as "the", "of" or, in Welsh, "yn" and "ar gyfer".  vocabula has lists for Danish, Dutch, English, Finnish, French, German, Italian, Norwegian, Portuguese, Russian, Spanish, Swedish and Welsh.  For another language it uses the short words found in many of the sources' segments.

Under **Options**, the **Stop words** line gives the source language's count and how many are yours, and **Stop words…** opens the list.  Each word is marked built-in (or found in the sources), yours, or taken out.  **Take out** takes a built-in word out of the list, or removes one of yours; **Put back** puts a taken-out word back; **Restore the built-in list** undoes all your changes.  Type words under **Add words**, several at once, and select **Add**.  **OK** keeps the list for the language, for every extraction and for the Assistant's, and takes out of the list the candidates not yet reviewed that start or end with a stop word.

To build a list as you go: run with the AI model steps off, which is quick and costs nothing; choose the grammar words in the list and select **Reject as stop words**; then **Run the AI model** on what is left.

## How candidates are found

- **Statistics:** sequences of one to five words that don't cross punctuation and don't start or end with a [stop word](#stop-words) such as "the" or "of", grouped with their other forms ("ink cartridge", "ink cartridges"), and ranked by a score that favours longer sequences that occur often on their own.
- **The AI model** reads the segments and lists the terms in them.  Every term it gives must be in the segment it was given for, or it is left out; vocabula counts the occurrences, never the model.
- **Translations:** in a bilingual source, the words that occur in the same segments as a term are scored, and up to three are suggested.  The AI model then gives the exact translation in up to five segments for each term, and each one must be in that segment's translation.  The translation used most is preferred; the others are variants, and the term is marked as translated more than one way.
- **Base forms:** the AI model gives the dictionary form (singular, for example), which must be one of the forms in the text.

## Candidates

The list shows each candidate's review state, term, translation, occurrences, the number of documents, its score, what found it (statistics, the AI model, or both) and notes: already in the termbase, translated more than one way, or **Different translation?** when the termbase translates it otherwise.  Click a heading to sort by it.  Filter with the box, choose which to show, and tick **Terms in the termbase** to see those too.

A term in capitals isn't the same as a word in small letters: "aid" is new when the termbase has only "AIDS", and "AIDS" is new when it has only "aid".  A heading in capitals, such as "WARNING", counts as the termbase's "warning".  When a text has both "aid" and "AIDS", they are one candidate, and the more frequent of the two decides whether it is in the termbase.

| Command | What it does |
|---|---|
| Accept (Alt+A), Reject (Alt+R) | Marks the chosen candidates, and moves on to the next.  Again takes the mark away. |
| Reject as stop words (Alt+Shift+R) | Rejects the chosen candidates and makes their words [stop words](#stop-words).  Candidates not yet reviewed that start or end with one of them leave the list. |
| Edit (F2) | The term and translation become boxes in the row.  Enter keeps the change, Esc leaves it. |
| Merge (Ctrl+M) | Makes the chosen candidates one: the first, with the others' terms as its synonyms. |
| Ask the AI model | Finds translations and base forms for the chosen candidates. |
| Draft definitions | Drafts a definition for each chosen candidate. |
| Add accepted to termbase | Adds the accepted candidates as new entries. |
| Stop words… | Opens the source language's [stop words](#stop-words). |

The AI model commands show their estimate and ask before they send anything.

## Translation memory matches

A translation memory matches whole sentences, not terms on their own, so vocabula sends the sentences a candidate occurs in.  **Look up in a translation memory…** in the Candidates panel looks up the candidates chosen, or, with none chosen, every candidate without a translation that isn't rejected.  It needs a target language, and a translation memory lookup tool on one of your MCP servers (Settings › MCP servers; see [The Assistant](assistant.md#mcp-servers)).

In the window:

- **Lookup tool**: the tools of your connected servers that take a text, those that look up a memory first.
- **Text goes in**, **Source language goes in** and **Target language goes in**, and **Language codes**: which of the tool's settings take the text and the languages, guessed from its description, as in the [Translation check](translation-check.md).
- **Other settings (JSON)**: sent with every call, such as the memory to search.  When the tool needs settings vocabula can't fill, the line under the box names them.
- **Lowest score**: matches scoring less are left out.  A match without a score counts.
- **Then have the AI model pick the translations out**: with an AI model set up, it finds each candidate's translation in its matches, as it does in a bilingual file, at the usual cost.

**Prepare** shows what will be sent: up to three different segments of each candidate, how many calls and characters, and the first call's settings.  The service may count the calls against its limits or credits.  **Look up** sends them; **Cancel** stops.

A match is kept when it holds the candidate (in any of its forms) and scores enough.  Kept matches are added to the extraction as segments of their own, and the candidates are paired on them as on a bilingual file: a candidate with two or more matches gets translations by statistics, and the AI model, when chosen, checks and adds to them.  Translations found this way say **Translation memory**, and the matches are listed in Context.  The status bar says how many matches were kept and how many candidates now have a translation.  A candidate keeps the translation it had when the matches give it none.

The matches are saved with the extraction.  Running the extraction again starts without them.

## Context

The chosen candidate's forms in the text, its translations with their scores and **Use** to choose another, the termbase's entry when it is already there, a draft definition, and the segments it occurs in, with the term marked in the source and the translation marked in the target.

A draft definition says where it came from: a segment of the source that defines the term, or the AI model's own knowledge.  Check it before you keep it.

## Adding to a termbase

**Add accepted to termbase** adds each accepted candidate as a new entry: the term and its merged synonyms in the source language, and the translation in the target language.  Choose which of the termbase's fields get the first context sentence, the draft definition and a status, and the status value; the choices are kept for next time.  Candidates already in the termbase are left out unless they are translated differently.  The entries are added together, and **Undo** in the status bar takes them out again.

The results stay until the next run or until vocabula closes.

## With the Assistant

The [Assistant](assistant.md) can do all of this in conversation, on the same extraction: "Find the terms in the Pump project and translate them into German", "Show me the candidates translated more than one way", "Accept 3, 7 and 12".  It reviews with you rather than for you, and adds to a termbase only when you ask.  Anything that sends requests to a hosted AI model asks first, with the estimate.
