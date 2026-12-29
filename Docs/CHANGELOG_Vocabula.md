# Vocabula changelog

## 0.1.12 - 29 December 2026

- `Vocabula.exe --check` checks an installed or published vocabula without opening a window: it makes a small termbase
  of its own in a temporary folder, opens, changes, saves and searches it, converts it to `.sdltb` and back and writes an
  Excel file.  It ends with exit code 0, or 1 with the step that failed and the error.  Run before the installer is
  made, it finds a fault like the one in 0.1.10's installer.  The checks on every change to vocabula run it too (#156).
- A change another program asked for, such as Claude Code, was still made when it was allowed after the program had
  stopped waiting, so a program that tried again could make it twice.  The question is now withdrawn when the program
  stops waiting, and nothing is changed.  Claude Code gave up after a minute; it now waits while the question is shown,
  for up to five minutes.  A question left unanswered shows "Not answered in time", not "Declined" (#160).
- Claude Desktop, connected with **Copy for Claude Desktop**, got no answer from vocabula: the relay it starts stopped at
  the first message.  It answers now (#160).
- With vocabula in Arabic or Hebrew, the Assistant's replies in English had full stops and colons at the wrong end of the
  line, and figures could be read in the wrong order.  A reply now reads in the direction of its own language in any
  interface language, and so do your own messages and the text in the MCP Helper (#141).
- Term extraction took a word for a term in capitals already in the termbase and left it out of the list: "aid" with
  "AIDS" in the termbase, for example.  It now compares the capitals, for terms and for **Different translation?**, so
  "aid" shows as new.  A heading in capitals, such as "WARNING", is still the termbase's "warning" (#153).

## 0.1.11 - 28 December 2026

- vocabula 0.1.10 couldn't open a `.ttb` termbase: it stopped with "Could not load file or assembly
  'SQLitePCLRaw.core…'", because three files in its installer were of an earlier version.  0.1.8 and 0.1.9 very likely
  had the same fault.  The installer has the right files again.  Termbases were not damaged, and nothing else has
  changed since 0.1.10 (#154).
- An update from 0.1.7 also brings the changes of 0.1.8, 0.1.9 and 0.1.10.  The main ones: the installer is in the
  same eleven languages as the interface, the Assistant shows the part of an MCP server's answer that is meant for the
  person, and Translation check tells hyphenated German compounds and terms in capitals apart from other words.

## 0.1.10 - 27 December 2026

- Translation check found a term in capitals where the translation had another word: "it" counted as "IT", and a
  translation with "aid" was reported as using a forbidden "AIDS".  A term in capitals is now found only in the same
  capitals, with or without an ending in small letters: "LEDs" is still a form of "LED".  An abbreviation written in
  small letters, such as "pdf" for "PDF", is no longer found, unless the entry has it as a term of its own (#147).

## 0.1.9 - 26 December 2026

- The Assistant shows the part of an MCP server's answer that the server marked as meant for the person: under the step,
  in the server's own words, with the server's name.  Before, the person saw only what the AI model chose to repeat
  (#139).
- Numbered lists in the Assistant's replies, the release notes and the MCP Helper keep their numbers when there are blank
  lines between the items; every item was shown as 1 (#139).

## 0.1.8 - 24 December 2026

- The installer is in the same eleven languages as the interface.  It asks which to use, with Windows' own already
  chosen; updates from inside vocabula don't ask (#23).
- Translation check took a different hyphenated German compound for another form of the term: "Gerät-Handbuch" counted
  as "Geräte-Handbuch", and a translation with "Geräte-Handbuch" was reported as using a forbidden "Gerät-Handbuch".
  In German, only the ending of a hyphenated compound's last part can now differ (#124).

## 0.1.7 - 2 December 2026

- Weava connects as Weava, not as any MCP server: it signs in with a client ID and secret alone, typed on the Weava
  server or taken from a Trados Cloud account (which no longer needs an account ID for this), and shows only those
  fields.  Browser sign-in, which couldn't work for Weava, is gone, and a Weava server set up earlier is put right.
  Refusals say what to fix: the client ID and secret, the client's registration for the tenant, a short tool list,
  or the tenant's daily allowance of tool calls.  The MCP Helper hands Weava to its own settings (#110).

## 0.1.6 - 1 December 2026

- Themes of your own: Settings has a Themes page where you make, duplicate, rename, delete, import and export themes,
  and an editor that sets every colour of the interface, grouped by role, each change shown at once.  Pairs of
  colours below WCAG AA contrast are listed and marked as you choose, each with the nearest darker and lighter shades
  that would work, one click to use, without stopping you.  Theme for Light and
  Theme for Dark on the General page choose the theme each uses, so Match Windows can pair a light and a dark theme of
  your own.  Themes are small JSON files, checked before use; a damaged or foreign file is refused with the reason.
  A Windows contrast theme still takes over (#21).
- Themes set fonts too: a font and a size for the interface, headings, the terms in the entry view and the entry
  text, shown at once as you choose.  Captions, labels and the other steps keep their proportion (#105).

## 0.1.5 - 1 December 2026

- Duplicates and Translation check are panels beside the Terms panel too, like Ready for AI translation, and one of
  the three is on show at a time.  Next and Previous step through the groups or the problems.  Duplicate groups that
  a merge, deletion or change resolves are ticked off; translation results are ticked by hand (#93).
- Ready for AI translation is a panel beside the Terms panel instead of a window, so the entries its findings show are
  no longer hidden behind it.  Next and Previous step through the findings, and saving an entry checks it again: the
  findings it fixed are ticked off.  A finding can be ticked by hand too (#91).
- A `.ttb` with the read-only attribute opened as if it could be changed, and saving its definition or an entry
  stopped with "attempt to write a readonly database".  A `.ttb` that can't be written now opens read-only, with its
  changes unavailable (#89).

## 0.1.4 - 30 November 2026

- Convert has a field list, as Glossary Converter does: what each language and field of the files is, by its name in
  them, filled in as files are added.  Fields… sets each one's field type (language, entry, index, term or
  sub-field), content (with picklist values), the language a heading stands for (neutral or regional), whether it is
  ignored, and the column order.  The list works both ways and is kept with presets, so one preset converts a termbase
  to a spreadsheet and back (#83).
- Settings could stop saving for the rest of a session after vocabula was closed while maximised, or before it was
  first closed, so choices such as Convert presets could be lost.  Settings now always save, and the window keeps its
  last real position and size (#85).
- Convert has format settings.  Pictures go in a folder beside a spreadsheet or TBX file, named in their fields, and
  come back into picture fields when the file is converted into a termbase, so a round trip keeps them; converting a
  termbase to a termbase, and merging, keep pictures too.  For spreadsheets: Glossary Converter's tags in the
  headings, history columns, a row per synonym, grouped field columns and the separator, kept with presets.  The log
  says what a format leaves out: pictures, and the fields UTX, TMX and TBX-Core have no place for.  Spreadsheets,
  from Convert and Export, put the field columns in the order the entries hold them, so a round trip keeps it (#81).
- Converting a read-only termbase stopped with "Access to the path … is denied": Convert's copy of it was read-only
  too.  The copy is now writable, and removing temporary files never stops a conversion (#76).
- Ready for AI translation: Change these entries… for terms without a status opened a batch change that changed
  nothing.  It now adds a status where one is missing and keeps the others; a status value not in the list gets a
  button of its own that changes only that value; and findings that need a decision for each entry, such as variants
  and missing definitions, no longer offer a batch change (#78).

## 0.1.3 - 30 November 2026

- Change history: vocabula records every entry it adds, changes or deletes in a .ttb termbase, with who, when and
  what changed, inside the file.  Changes in the Terms panel shows an entry's changes, and Change history… in Termbase
  details the termbase's, filtered by dates, person, language and field.  Each change shows its values before and
  after side by side, and Restore as before puts the entry back.  The list exports as Excel, CSV or HTML, and Settings
  › General says how long changes are kept.  The list can be grouped by day, week, month or year, and a change after
  which another program, such as Trados Studio, changed the entry is flagged, with a filter for those.  .sdltb
  termbases keep no change history (#20).

- Glossary document… makes a Word (.docx) glossary of a termbase, or a filter's entries, for a customer: a cover page
  with title, customer, date, version, logo and introduction; the languages, fields and labels you choose; a
  dictionary or a table, with letter headings and a contents page; and the page, fonts, sizes and colour.  A preview
  shows the cover and the first entries, and layouts are saved by name for other termbases.  The document uses Word's
  own styles, so it can be restyled, printed or saved as PDF in Word (#18).

- Look up in a translation memory… in the Extract workspace sends the sentences of candidates without a translation
  to a translation memory lookup tool on one of your MCP servers.  Matches that hold the candidate and score enough are
  added to the extraction and paired as a bilingual file is, with the AI model's step when chosen, and the
  translations found say Translation memory.  A document's target language can now be one of the termbase's
  languages (#64).

- Translation check… sends a short text made from a termbase's entries through a translation tool of one of your MCP
  servers and checks the translation: for each term and target language, whether the preferred term was used, in
  another form, an admitted one instead, none, or a forbidden one.  It shows what will be sent first, since the
  service may count the calls against its limits or credits (#63).

- Ready for AI translation… checks a termbase for what translation with an AI model reads besides the terms: terms
  without a status or with one the termbase doesn't have, preferred terms without a definition, a term in several
  entries with nothing to tell them apart, variants whose status doesn't say which to use, possible inflected forms,
  and languages without a country or region.  Each finding opens its entries, and Change these entries… opens a batch
  change on them.  The Assistant can run the same check (#62).

- Settings › MCP servers adds RWS's Weava with one button, its address filled in, signing in with your Trados Cloud
  account and sharing the token vocabula already keeps for it, or in the browser without one.  Any server at a web
  address can sign in with a Trados Cloud account, and the MCP Helper knows Weava by name (#66).

- A saved API key in Settings › Assistant, and a saved Trados Cloud client secret, show masked in their field, such as
  `sk-…X9aQ`, so you can tell which key is saved (#51).
- Term extraction leaves grammar words out of Welsh candidates with a stop word list of its own, and out of a
  language with no list by the short words found in many segments.  Stop words can be reviewed, added and taken out
  for each language in the Extract workspace, a candidate can be rejected with its words made stop words, and the
  list is cleaned at once.  Run the AI model runs the AI model steps on the list as it stands, keeping the review, so
  a quick run by statistics can be cleaned before anything is sent.  The notes column shows its whole text on
  hovering (#47).
- Term extraction asks reasoning models, such as OpenAI's gpt-5, to keep their reasoning low, which is billed as
  output and made runs cost more and take longer than estimated.  While a run goes on, the progress card says when,
  at the rate so far, it will cost well over the estimate or more than the spending limit (#48).
- An extraction is kept as you work and opened again when vocabula starts, with its sources, candidates, the AI
  model's results and your review, so a long job can be left and picked up later.  New, Open and Save as in the
  Sources panel start one afresh, open one from the recent ones or a file, and save it to a .vextract file of its own.
  Sources missing or changed since the save are said; Run reads changed ones again, and accepts, rejects and edits
  stay with the candidates found again (#49).
- Import, export and Update from file take the glossary formats: TBX (reading every version; writing TBX v3 Basic,
  Min and Core, TBX v2 Basic and default, and TBX 2002), UTX 1.11 and TMX.  Fields are matched to TBX's data categories
  by name and their values to its picklists, and fields a dialect doesn't have travel as notes that come back as the
  fields (#17).
- The Convert workspace converts glossaries and termbases between formats in a batch: files and folders dropped or
  added; any format vocabula reads, termbases included, to any it writes; presets; the output beside each file or in
  one folder, with existing files numbered, replaced or skipped; bilingual output, a file per pair of languages;
  termbase properties; and a log of what each file gave, saved beside the outputs (#19).
- The Convert workspace merges files into one, keeping every entry or combining those that share a term in a language
  or a field's value, with regional varieties as one language if chosen, or into a master termbase; and a content
  filter in Glossary Converter's syntax converts only the entries that pass (#57).
- Update from file… compares a changed file with a termbase, typically a spreadsheet exported from it and edited, and
  lists the differences entry by entry: changed, new, only in the termbase, and matching more than one entry, each
  change shown term by term and field by field.  Only the ticked changes are written, entries only in the termbase
  are deleted only when ticked, and Undo takes the update back.  A spreadsheet changes only what its columns hold, so
  the rest of each entry stays as it is.  Entries are matched by entry number, then by a term (#15).
- Windows opened from vocabula open centred over it, on its monitor, and stay above it.  New termbase started from the
  Extract workspace used to open on another monitor, as did some windows opened from a workspace not on screen (#44).
- Matches marked in text stand out: the term in its segments in the Extract workspace's Context panel, search hits in
  the Terms panel and a duplicate's shared term are now on the logo's orange, in the light and dark themes, and in the
  system's highlight colours in high contrast, where they used not to show at all (#46).

## 0.1.2 - 30 November 2026

- The Assistant can use the tools of other MCP servers, such as machine translation, dictionaries, Trados or Weava,
  beside vocabula's own.  Settings › MCP servers adds them: a command on this computer or a web address, with browser
  sign-in or a key, imported from Claude Desktop, Claude Code, Cursor or VS Code, or set up with the MCP Helper, which
  looks a server up in the MCP Registry and explains its setup.  Each tool can be allowed, asked about or switched
  off, and the Assistant finds a server's tools when not all of them fit in one request (#22).
- The Extract workspace's Sources panel is now three numbered steps: Sources, Languages and termbase, and Options.
  Each folds to a one-line summary, and a step that needs something opens itself.  Run, the estimate, the progress
  and the cost stay in view below them.  Add sources… opens a window with a tab each for Trados Studio projects,
  Trados Cloud projects and files and folders, and one Add button for everything chosen (#29).
- The Extract workspace shows a progress card under Run: the steps of the run, or of asking the AI model about
  candidates, each marked as waiting, under way, done, stopped or skipped, with the AI model's requests counted, the
  time taken, and the tokens and cost against the estimate.  Without a price for the model, the card and the
  Assistant say so and offer Set prices.  The Assistant's busy line shows how long a request has taken and, while it
  runs an extraction, the step under way (#28).
- Opening a large termbase shows its progress in a row of the Termbases panel: reading the file (or downloading it,
  when it is a OneDrive file kept online only), copying the tables, building the index, building the terms and
  opening, with a bar and a button that stops it and leaves nothing behind.  Opening a second file with the same
  name asks first, and two open termbases with the same name show their folders (#30).
- vocabula's window fits the monitor it is moved to.  On a monitor with higher display scaling it used to keep its
  size and spread onto the monitors beside it; it is now made no larger than the monitor and kept inside its edges,
  and the same happens at start-up when the size remembered no longer fits (#26).
- The Termbases panel and Termbase details now update their entry and term counts after entries are added, changed
  or deleted, whether in the editor, by a batch change, import, merging duplicates, Extract or the Assistant (#27).

## 0.1.1 - 29 November 2026

- The Extract workspace's Trados Studio projects list leaves out Trados Cloud projects whose files aren't on this
  computer, and Run isn't offered when nothing can be read in the source language, so no requests go to an AI model
  (#9).

## 0.1.0 - 29 November 2026

The application shell, opening, browsing, searching and editing .ttb termbases, and opening and saving .sdltb.

- A 64-bit window that stays sharp at any display scaling, with workspaces for Termbases, Convert, Extract and
  Cloud, each showing what it will do.
- The Termbases workspace is three panels side by side.  Termbases: open termbases (and the recently opened ones),
  one row each; choose one, or "All open termbases", and the other panels follow it.  Terms: browse and search the
  chosen termbase and read, edit and add entries.  Termbase details: its description, languages with their term
  counts and fields with their types.  Each panel folds to a narrow strip and opens again with a click, panels can
  be widened by dragging the gap between them, and Vocabula remembers the layout.  Any panel can be closed, and Menu
  › Panels (or Ctrl+Shift+P) brings it back.  Termbases open when Vocabula closed are opened again next time, and a termbase can also be opened by
  naming it on the command line.  The status bar names the termbase being worked on, beside the version.
- From the keyboard: F6 and Shift+F6 move between panels, Ctrl+Shift+Minus folds or opens the panel you are in and
  Ctrl+Shift+W closes it, Ctrl+O opens a termbase, and Ctrl+Shift+L folds the list
  of terms away so an entry has the whole width (the button at the top of the divider does the same).
- .sdltb termbases open too, with nothing else installed: Vocabula converts each into a copy of its own and works on
  that, so the file itself is not changed until you save.  Save as .ttb (beside the .sdltb by default) or Save as
  .sdltb, which writes the term index as MultiTerm sorts it, and asks first if another program has changed the file
  since it was opened.  Changes not yet saved stay in the copy and open again with it; closing the termbase asks
  before throwing them away.
- Browsing: choose source and target languages, browse the alphabetical list or search
  it, and read the selected entry with its fields, images and history.
  Cross-references open the entry or web page they point to; Back and Forward move between entries viewed.
- The entry view shows as much as you choose: terms only, terms with their fields, or the full entry.  Entry fields
  such as definitions and notes can go above or below the languages, in a column of their own beside them, or be
  folded away until wanted.  Source and target can sit side by side, other languages can be left out, and spacing
  can be made compact.  Every section (the entry fields, each language, the fields of the terms) folds to one line
  with a click or Enter, and stays folded for the next entry.  The choices are in the entry toolbar's View list and
  Layout button and in Settings › Entry view; the editor folds and places entry fields the same way.
- Keyboard shortcuts can be changed in Settings › Keyboard shortcuts: search the commands, press a new shortcut for
  any of them, swap with a command that already uses it, remove one, or reset one or all.  Changes work at once,
  show in tooltips and to screen readers, and are remembered.  Keys Windows, screen readers and typing rely on stay
  fixed.  The entry views and the History switch can be given shortcuts too.
- Help: press F1 anywhere, or choose Menu › Help, for help on what you are working on, in a window of its own with
  the contents, a search box, and links between pages.  It covers getting started, the Termbases workspace, opening
  and saving `.ttb` and `.sdltb`, searching, the entry view, editing, keyboard shortcuts (listed with your own),
  settings, accessibility and updates.  The pages come with vocabula and need no network; they are in English for
  now.
- `.ttb` termbases open with vocabula when double-clicked, with vocabula's icon (an installer option, ticked; `.sdltb`
  as an option too).  A termbase double-clicked while vocabula is open opens in that window: there is only one
  vocabula.  Settings › General shows what opens termbase files and can make it vocabula.
- New termbases: Menu › New termbase…, the plus button in the Termbases panel or Ctrl+Shift+N opens one window, with
  no pages to step through.  Start empty, from a bilingual glossary, from a multilingual termbase with definitions,
  or from a copy of an open termbase's definition; name it, add languages by typing their name or code, and add
  fields where they belong (each entry, each language, each term), with their type, picklist values, required, can
  repeat and sub-fields.  A sample entry beside it shows how entries will look, or the editor they will open in, as
  you go.  Create is ready as soon as the termbase is complete; what is missing shows beside it.  Termbase
  definition… (right-click a termbase, or in Termbase details) changes an open termbase the same way: languages and
  fields can be added, and those no entry uses removed or changed.
- Searching finds a term however it was typed: Best match looks every way at once and puts the closest first, exact,
  other forms of the same words (`printers`, `studies`), starts with, every word in any order, inside a compound
  (`Laserdrucker` for `Drucker`), then similar spellings with a score.  Capitals, accents, `ß`, ligatures, full- and
  half-width letters, hyphens and spaces don't stand in the way.  The matched part is marked and each hit says how it
  matched.  Hits follow as you type.  For one kind of match only: Exact, Starts with, Linguistic, Fuzzy, Full text or
  Pattern (a regular expression).  The search options search every language at once and make accents count.  Word
  forms come from stemmers for English, German, French, Spanish, Italian, Portuguese, Dutch, Swedish, Danish,
  Norwegian, Finnish and Russian.
- The Assistant: ask an AI model about your termbases in the Assistant panel (Ctrl+Shift+A).  It searches and reads
  entries, adds and changes them, deletes and merges them, makes batch changes, finds duplicates, gaps, problems and
  terms translated differently, and runs filters.  Every change waits for your approval, entries it finds are listed
  with Open, and each request's changes are listed with Revert.  It works with Anthropic, OpenAI and any
  OpenAI-compatible service (Azure OpenAI, Google Gemini, Mistral, DeepSeek), and with Ollama or LM Studio on your own
  computer; keys and the conversation are encrypted for your Windows account.  Settings › Other programs lets Claude
  Desktop, Claude Code and other MCP programs on this computer use the same tools, with your approval in vocabula.
- The Extract workspace: find candidate terms in Trados Studio projects (from each Studio version's projects list,
  a folder, or project and return packages), SDLXLIFF, TMX and documents (Word, Excel, PowerPoint, text, HTML, XML),
  with their translations in bilingual files.  It works by statistics on its own, and with an AI model finds more
  terms, exact translations and dictionary forms, each checked against the text, and drafts definitions on request.
  Review the candidates (accept, reject, edit, merge), see each one's segments, and add the accepted ones to a
  termbase as new entries with context, definition and status in fields of your choice, with Undo.  Terms already in
  the termbase are marked, and so are those translated differently there.  The termbase is the one chosen in the
  Termbases workspace; with none, the workspace offers to open one or make a new one, since a document's language
  comes from it.  The Assistant can run an extraction and
  review it with you in conversation; anything that sends requests to a hosted AI model asks first with the estimate.
- Costs: set what you pay for each model per million tokens in Settings › Assistant, and the Assistant panel shows
  each conversation's tokens and approximate cost as it goes.  A spending limit for term extraction runs goes with
  them.
- Trados Cloud accounts in Settings › Trados Cloud: add one or more, each with its region, account ID and a Trados
  Cloud application's client ID and secret, choose the default, and Test the connection to see what the account can
  reach.  The secret and sign-in token are kept encrypted, and the token is reused for a day, as Trados Cloud allows
  16 sign-ins a day for each application.
- The Cloud workspace: the termbases in a Trados Cloud account, with their languages and fields.  Download one as a
  .ttb, with its entries' history; export it as MultiTerm XML or TBX; import a file into it, told first what Trados
  Cloud would leave out; and upload a .ttb as a new cloud termbase, told first what won't fit (fields inside fields
  become fields of their own, multimedia fields and links are left out).  Upload to Trados Cloud is also on a
  termbase's menu in the Termbases workspace.  The Templates panel lists the account's termbase templates and makes
  one from a MultiTerm termbase definition (.xdt).
- Edit a Trados Cloud termbase in vocabula: Open reads it into a working copy that the Termbases workspace shows like
  any termbase, with search, the entry editor, batch changes and filters.  Save to Trados Cloud sends what you added,
  changed and deleted, and asks before writing over entries someone else changed there since; Refresh brings in
  their changes.  An entry Trados Cloud refuses (the same term twice in a language, say) doesn't stop the save: it
  stays unsaved in the copy and is listed with Trados Cloud's reason.  The copy keeps your changes between sessions
  until you save them.
- Import and export MultiTerm XML, the format Trados Studio and MultiTerm exchange terminology in.  Import compares
  the file with the termbase first and says what it will do: entries added as new, or matched on entry number or on a
  term, then merged, overwritten or left; languages and fields the termbase doesn't have are named and left out.  It
  runs in one go with Undo.  Export writes all entries or a filter's, multimedia files beside them, and the termbase
  definition (.xdt).  A new termbase can start from an .xdt.
- Import and export spreadsheets: Excel, CSV and tab-separated text, and OpenDocument for import.  Columns are
  recognised by language code or name and by field, and listed so you can say where each goes; your choices are kept
  for files with the same columns.  Exports carry entry numbers and tagged columns, so an edited spreadsheet imports
  back onto the entries it came from.  Synonyms and repeated values share a cell, or go on a row each.
- Extract terms from Trados Cloud projects: the Extract workspace lists an account's projects, and adding one
  downloads each file's newest version and reads it directly, keeping it so that only changed files download again.
  The Sources panel is now in three folding sections (Trados Studio projects, Trados Cloud projects, files and
  folders), and each chosen source says what kind it is.  The Assistant can add Trados Cloud projects too.
- The Assistant works with Trados Cloud too: it lists and searches an account's termbases, opens one to read and
  change it, saves the changes, refreshes it and uploads a termbase.  Saving and uploading always ask you first.
- Input models: choose an input model in the Terms panel and new entries start with its fields, already filled with
  their values (Subject: Legal on the entry, Status: Draft on each term), so the same fields are completed every
  time.  The model can make fields required, so an entry isn't saved without them, or read-only.  Input models are
  saved in the termbase in the form Trados Studio reads, and Studio's termbase viewer lists them.  They follow renamed and removed fields when the termbase definition changes.
- Filters: a Filter list under the search box in the Terms panel shows only the entries of a filter, in the list,
  searches, batch changes and the Duplicates window.  Filters are made as sentences ("Entries where Status is
  Approved and a term in German is missing"), on terms, fields of every type, history and entry numbers, joined by
  and and or, with a count of the entries that match.  They are saved in the termbase in the form Trados Studio and
  MultiTerm read, and theirs are offered too.  New termbases start with "Source has synonyms" and "No target term".
- Duplicates: Find duplicates… lists entries that share a term, in one language or any, exactly or ignoring case or
  accents, and shows each group's entries side by side.  Open or delete one, or merge them: terms and fields are
  combined, the differences listed to choose between, and the merged entry shown before it's saved; links to the
  merged-away entries follow, and Undo puts them all back.  Compact… makes a termbase file smaller after many
  deletions and says by how much.
- Batch changes: change, set, add or remove a field's values or terms, or delete entries, across the search hits,
  the selected entries or the whole termbase.  You say what to do in one sentence ("In the 340 search hits, change
  Status where it is exactly Approved to Preferred"), with matching by contains, exactly, starts with, wildcards or
  regular expressions (with groups in the replacement), and a live preview shows every change before and after, and
  any entry the change would make invalid.  Changes run all at once, with progress and Cancel, and Undo in the status
  bar puts everything back.  Start from Batch… in the entry toolbar, Change this everywhere… on a value's right-click
  menu, or Del with several entries selected.
- Field types work as MultiTerm 19 writes them, checked against a termbase made in MultiTerm: dates with the time
  they were set (the dates MultiTerm writes now read as valid), yes/no fields ticked only by √ and occurring once,
  number fields typed as MultiTerm types them and sorted as it sorts them in `.sdltb` files, and fields that keep
  their history getting it when added or changed.  A term's history changes when its text does, not its fields.
- What entries already use can be reshaped in Termbase definition…: rename a language or change its code, rename a
  field or a picklist value, remove a language, a field (everywhere or from one level) or a picklist value (choosing
  what entries get instead).  "Changes to entries" lists what saving will do and how many entries it touches, and
  Save asks first.  The entries, their terms and the search indexes change with the definition, all at once or not
  at all, and each entry changed gets your name in its history.
- Flags beside languages: in the entry view and the editor, the Source and Target lists, Termbase details and the New
  termbase window.  A language takes its country's flag (EN-GB, PT-BR), or a usual one when it has no country (the
  United Kingdom for EN); where no flag fits (Arabic, Esperanto, Latin America) its code shows in a small box
  instead.  The name and code always show beside it.  Settings › Entry view turns flags off.  The flags are the open
  flag-icons set (MIT licence), credited in About with the licence beside the program.
- Entries can be created, edited, duplicated and deleted.  The editor offers the fields the termbase's structure
  allows, with a drop-down for picklists, a date picker and a check box for yes/no fields, and checks the entry
  before saving.  Your name for the history of entries is set in Settings.
- Images and other files can be added to multimedia fields, and links to other terms or web pages added to text
  fields.  If another program changes an entry while you edit it, Vocabula asks before saving over it.
- With several termbases open, "All open termbases" searches them all at once.
- Termbases Vocabula creates carry a layout of their own, so Trados Studio's Termbase Viewer can show their
  entries.  A termbase with no layout gets it when Vocabula opens it.
- An Assistant panel on the right that the top bar shows and hides, and that folds and can be resized like the
  others.
- Light and dark themes, or matching Windows.
- Zoom from 50 % to 300 %: Ctrl+Plus, Ctrl+Minus and Ctrl+0, Ctrl with the mouse wheel, or Settings › Zoom.  The
  panels and terms list fit themselves to the room, Settings and Vocabula's other windows follow the zoom too, and
  the level is remembered.
- Accessibility, aiming at WCAG 2.2 AA: colours checked for contrast, Windows' contrast themes followed throughout,
  Windows' text size multiplied into the zoom (Settings › Accessibility turns that off), screen readers given a name
  for every control, including each row of the terms list, and a sensible Tab order in Settings.  Messages and
  questions come in vocabula's own box: in the interface language (Yes and No included), themed, right to left in
  Arabic and Hebrew, and zoomed.
- The interface in English, German, Spanish, French, Italian, Japanese, Korean, Russian, Chinese (Simplified),
  Arabic and Hebrew, using the words of Trados Studio's own interface in each of its languages.  Matches Windows'
  display language by default, or choose one from the globe at the top right (after a restart).  Dates and numbers follow Windows'
  regional settings.  The translations have not yet been reviewed by native speakers.
- The reasons a termbase can't be opened or an entry saved or deleted, and the warnings about a termbase, are in the
  interface's language too.
- In Arabic and Hebrew the whole interface reads right to left, while terms and field values keep their own
  language's direction.
- Automatic updates from multifarious.filkin.com: Vocabula checks quietly when it starts and shows "Update
  available" in the top bar when there is a newer version.  The update window shows what's new; Download and
  Install checks that the file is the publisher's genuine, signed release before anything is installed, then
  Vocabula closes, updates and starts again.  Menu › Check for updates… checks at any time.
- Settings, from the cog at the top right (or Ctrl+,), with its pages listed down the left side: the theme (shown at once while you choose), your name for
  entry history, and updates (check at start-up or only when asked, and stable releases only or betas as well).
- The interface language is chosen from the globe at the top right.  In a narrow window the top bar shows icons
  only, with their names as tooltips.
- The Vocabula mark as the program icon, in the top bar and in the About window, with a version drawn for 16 to 24
  pixels that keeps its shapes apart.  The interface takes its colours from the mark: deep teal and warm copper.
- About window with the version.
- The name is written "vocabula", lowercase, everywhere: the title bar, every message and window in every language,
  the installer, the Start menu and desktop shortcuts, and the program's file properties.
- The window's position and size, the workspace, the panels and the Assistant are remembered between sessions.
- Internal: a terminology library with the entry and termbase definition model: reading and writing entries and
  definitions, the field index rules, schema and template generation, and language codes, with xUnit tests that
  check them against real termbases.
- Internal: .ttb storage: creating termbases, opening and checking them, and adding, changing and deleting entries,
  each in one transaction that another program can work alongside.
- Internal: a small 32-bit helper, Vocabula.Jet.exe, reads and writes .sdltb files through the database engine that
  comes with Windows.  Every entry of the sample termbases converts to .ttb and back unchanged.
- Internal: browsing in proper alphabetical order for each language, and normal, wildcard, exact, fuzzy and full-text
  search, quick on large termbases.
- Internal: settings in `%AppData%\Vocabula`, a daily log in `%LocalAppData%\Vocabula\Logs`, DPAPI encryption ready
  for keys, all interface text in one resource file, a screenshot mode for checks, and an installer script.
- Internal: every pull request runs the tests on GitHub as well as the build.
