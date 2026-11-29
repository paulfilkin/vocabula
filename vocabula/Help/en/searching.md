# Searching

Searching happens in the Terms panel, for the termbase chosen in the Termbases panel.  To search only some entries, choose a filter under the search box (see [Filters](filters.md)).

## Source and target languages

**Source** is the language you search in and the one the list shows.  **Target** is optional: with a target chosen, only entries with a term in that language are found, and the entry shows the target language second.  The swap button between them exchanges the two.  Source and target can't be the same language.

## The alphabetical list

While nothing has been searched, the list holds every term of the source language in alphabetical order, sorted by that language's rules.  Even a termbase with hundreds of thousands of terms scrolls smoothly.

## Searching

Type in the search box.  The hits follow as you type, a moment after you stop; Enter searches at once.  Up to 200 hits are listed; a [batch change](batch-changes.md) on the search hits covers all of them.  Esc, or emptying the box, goes back to the alphabetical list; Down moves into the list.  Ctrl+F goes to the search box from anywhere in the workspace.

In each hit the part that matched is marked, and beside it the list says how it matched.  Screen readers read the term, then how it matched.

## Best match

**Best match**, the search type chosen at first, looks for the term every way at once and puts the closest first.  Searching for `printer`:

| Order | How it matched | Finds |
|---|---|---|
| 1 | exact | `printer`, `Printer` |
| 2 | word form | `printers`: the same words in another form |
| 3 | starts with | `printer cartridge` |
| 4 | words | `laser printer`, and terms with every word you typed in any order (`dog cattle australian` finds `Australian Cattle Dog`) |
| 5 | contains | inside a word, such as part of a compound: `Drucker` finds `Laserdrucker` |
| 6 | word form | a form of the words among other words: `study` finds `case studies` |
| 7 | similar | typing errors and near spellings, word by word, with a score (70 % or more) |

Within each group, higher scores and shorter terms come first.

Best match doesn't mind how a term is typed:

- Capitals and small letters are the same, and so are accented and plain letters (`eclair` finds `éclair`) unless **Match accents** is chosen in the search options.
- `ß` and `ss` are the same, and so are `æ` and `ae`, `œ` and `oe`, and ligatures such as `ﬁ` and `fi`.
- Full-width and half-width letters are the same (`ｲﾝｸ` and `インク`).
- Hyphens and spaces don't count: `e-mail`, `email` and `e mail` all find each other.
- Chinese, Japanese, Korean and Thai, written without spaces, match anywhere in a term from a single character.

Word forms come from a stemmer for the language, which knows its endings: English, German, French, Spanish, Italian, Portuguese, Dutch, Swedish, Danish, Norwegian, Finnish and Russian.  Other languages match whole words instead.

## Other search types

When you want one kind of match only, choose another type beside the box:

| Search type | Finds |
|---|---|
| Best match | Every kind of match at once, the closest first (above). |
| Exact | Terms equal to the text, ignoring capitals; accents count. |
| Starts with | Terms starting with the text, ignoring capitals.  `*` stands for any letters and `?` for one. |
| Linguistic | Terms with every word you typed in some form: `study` finds `studies`.  Exact forms first. |
| Fuzzy | Terms spelt like the text, word by word, best first, each with its score (70 % or more). |
| Full text | Terms containing every word, then entries whose fields contain the text; a field hit names the field. |
| Pattern | Terms a regular expression matches, ignoring capitals, as in [batch changes](batch-changes.md#matching).  If the pattern has a mistake, the line above the list says at which character. |

## Search options

The button beside the search type opens the search options:

- **Search in**: **The source language**, or **Every language** of the termbase.  Searching every language, each hit names its language.
- **Match accents**: accents count in Best match, Linguistic and Fuzzy, so `e` no longer finds `é`.

The search type and the options are remembered.

## All open termbases

With more than one termbase open, choose **All open termbases** in the Termbases panel to search them all at once.  The languages offered are every language name any of them has.  The list waits for a search, which runs in each termbase that has the source language (by name, or else by language code, so EN-GB meets EN-US).  Hits are merged as one termbase orders them, each labelled with its termbase, and the entry view names the termbase.  Every search type works across termbases.

## Moving between entries

Back and Forward in the entry toolbar (Alt+Left and Alt+Right) move between the entries you have viewed.  Cross-references in an entry are links: select one to go to that entry or term, or to open a web address in your browser.
