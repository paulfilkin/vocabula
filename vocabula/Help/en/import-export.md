# Importing and exporting

vocabula imports and exports MultiTerm XML, the format Trados Studio and MultiTerm use to move entries between termbases; spreadsheets: Excel (`.xlsx`), CSV and tab-separated text, and OpenDocument (`.ods`, import only); and the glossary formats [TBX, UTX and TMX](#tbx-utx-and-tmx).  A termbase definition file (`.xdt`) can go with an export, so that a new termbase has the same languages and fields.

## Importing

Select **Import…** in Termbase details, or right-click a termbase in the Termbases panel.  The Import window opens beside the main window.

1. Choose the **file**.  vocabula reads it straight away and compares it with the termbase; nothing is written yet.  For a spreadsheet, check where its columns go (below).
2. Choose what to do with the **entries in the file**:
   - **Add each one as a new entry**.  Each gets a new number.
   - **Match entries with the same entry number**: for a file exported from this termbase and changed elsewhere.
   - **Match entries that share a term in** a language you choose: for a file from somewhere else.
3. When matching, choose what happens **when an entry matches**:
   - **Merge** adds the terms, languages and field values the entry doesn't have yet.  Where a field allows only one value and the two differ, the termbase's value stays.
   - **Overwrite** replaces the entry with the file's.
   - **Leave it as it is**.
4. And **when no entry matches**: **Add it as a new entry**, or **Leave it out**.
5. Select **Import**.

The summary says what the import will do, such as "120 entries in the file: 12 new, 30 changed, 78 the same as in the termbase", and anything that won't go in:

- Entries whose terms match more than one entry are left out, since it isn't clear which they belong to.
- Languages and fields the termbase doesn't have are left out, with how many entries use each.  Add them to the [termbase definition](termbase-definition.md) first if you want them.
- Entries with no terms in the termbase's languages are left out.
- Entries in the termbase that aren't in the file stay as they are.

Entries keep the history the file gives them: who made and last changed them, and when.  An entry with no history gets yours.

The import is written in one go, so stopping it leaves the termbase as it was.  If an entry it would change has been changed in the meantime, nothing is written; the file is compared again so you can check the summary and import again.  Afterwards the status bar offers **Undo**, which takes the whole import back until the termbase next changes (see [Batch changes](batch-changes.md#running-and-undoing)).

### Spreadsheets

A spreadsheet's first sheet is read.  Its first row names the columns, and each row below is an entry.  Under **Columns**, each column is listed with an example of what it holds and where it goes:

- **Terms in** a language.  A column named after a language, by code or by name (`en-GB`, `de`, `German`, `Deutsch`), goes there.
- **Entry number**, for matching (a column called `entry number`).
- An **entry field**, a **language field** or a **term field** of this termbase.  A column named after a field goes where the termbase places that field, with the language of the terms column before it.
- **Made by**, **Made on**, **Last changed by** and **Last changed on**: the entry's history.
- **Leave out**.

A column whose language or field the termbase doesn't have is marked "not in this termbase" and left out.  Columns from files vocabula exported are tagged, so they go back where they came from.  Change any of them and the file is compared again.  vocabula keeps your choices for files with the same columns.

Several synonyms, or several values of a field, can share a cell, separated by the character under the columns (`|` to start with).  When a term field has as many values as there are terms, each term gets its own.  Rows with the same entry number become one entry, so a file with a row for each synonym reads back whole.

Dates become the termbase's dates, and yes, true, 1 or x in a yes/no field ticks it.

To keep a spreadsheet in step with a termbase, export it with its entry numbers, edit it, and bring the changes back with [Update from file](#updating-from-a-changed-file).

### Multimedia files

A MultiTerm XML file names each multimedia file in its field.  The files themselves are in a folder beside it called `media_` followed by the file's name, such as `media_Glossary` for `Glossary.xml`.  vocabula takes them from there.  If a file isn't there, the field keeps its name only, and the summary says how many are missing.

## Updating from a changed file

For a file kept beside a termbase, such as a spreadsheet exported from it and edited elsewhere.  vocabula lists what is different, entry by entry, and changes only what you accept.

Select **Update from file…** in Termbase details, or right-click a termbase in the Termbases panel.

1. Choose the **file**.  For a spreadsheet, check where its columns go, as when [importing](#spreadsheets).
2. Entries are matched **by entry number, then by a term in** a language you choose.  A row with no entry number, such as one added in the spreadsheet, is matched on its terms in that language.
3. Check the changes, then select **Update**.

Only what the file holds is compared.  For a spreadsheet, that is the columns it has: if it has English and German terms and nothing else, an entry's other languages and its fields stay as they are, and a German term that was there keeps its own fields.  A MultiTerm XML file holds whole entries, so a changed entry takes the file's.

The summary gives the number of entries in the file and how many are changed, new, only in the termbase and the same.  Below it, the changes are listed in groups, each with **All** and **None**:

- **Changed**: entries the file changes.  Select one to see what would change: terms and values removed are shown in red, those added in the accent colour.
- **New**: entries in the file the termbase doesn't have.
- **Only in the termbase**: entries not in the file.  These are not ticked to start with; ticked, they are deleted, and vocabula asks before deleting.
- **Matching more than one entry**: entries whose terms are in more than one entry.  They are left out; give them an entry number in the file.

Only the ticked entries are changed.  The update is written in one go, so stopping it leaves the termbase as it was.  If an entry has been changed in the meantime, nothing is written and the file is compared again.  Afterwards the status bar offers **Undo**, which takes the whole update back, deleted entries included.

## Exporting

Select **Export…** in Termbase details, or right-click a termbase in the Termbases panel.

- The **format**: MultiTerm XML, an Excel workbook, comma-separated values, tab-separated text, or one of the [glossary formats](#tbx-utx-and-tmx).
- The **file** starts beside the termbase, named after it.  Choose another with **Choose…**.
- **Entries**: all of them, or the entries of one of the termbase's [filters](filters.md).
- **Also save the termbase definition (.xdt) beside the file** is ticked to start with.  With it, MultiTerm or vocabula can make a termbase with the same languages and fields before importing.

For MultiTerm XML, multimedia files go in the `media_` folder beside the file, as Trados Studio and MultiTerm expect.  The status bar says how many entries and files were exported.

A spreadsheet has an `entry number` column, then the entry fields, then for each language its terms, its fields and its terms' fields.  Choose:

- The **languages**, in the order shown (the Terms panel's source and target first).
- The character **between synonyms and values in one cell**.
- **Each synonym on a row of its own**: each row holds one term and its fields, with the entry's number.  Without it, a term field gives each term's first value.
- **History columns**: who made and last changed each entry, and when.
- For Excel, **Group the field columns** so they can be folded away and only the terms shown.

Multimedia fields give their file names only.  The header row stays in view in Excel.

## TBX, UTX and TMX

These are the formats other terminology tools exchange glossaries in.  Import reads any of them, and Update from file too; Export writes them.

- **TBX** comes in versions and dialects.  vocabula reads all of them and writes TBX v3 (TBX-Basic, TBX-Min, TBX-Core), TBX v2 (TBX-Basic, or the default template) and TBX 2002.  If you're not sure, choose TBX v3, TBX-Basic: it holds the most and most tools read it.
- **UTX 1.11** is a simple bilingual list: a source term and its translation on each line, with part of speech and status.  Tick the two languages, the source first.  A `.txt` file that starts `#UTX` is read as UTX.
- **TMX** is the translation memory format, used here as a glossary: each entry becomes a unit with the first term of each language you tick.

TBX names its fields by standard data categories.  vocabula matches your fields to them by name: Definition, Context, Part of speech, Status, Gender, Term type, Subject, Source, Customer and Note, among others.  Values such as Noun, Approved or Forbidden become TBX's own (noun, preferredTerm-admn-sts, deprecatedTerm-admn-sts) and come back as your termbase's.  A field TBX-Basic, TBX-Min or TBX-Core doesn't have is written as a note, `Product::Photo printer`, which vocabula reads back into the field; TBX-Core keeps only terms.  When importing, a data category goes into your field that stands for it, or into a field of its name, which you add to the [termbase definition](termbase-definition.md) first if you want it.

## A new termbase from a definition file

In the New termbase window, choose **Load a definition** and the `.xdt` file.  The termbase gets its languages and fields; then import the entries into it.  See [New termbases and termbase definitions](termbase-definition.md).
