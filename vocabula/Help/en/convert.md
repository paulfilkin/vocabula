# Converting glossaries

The Convert workspace converts glossaries and termbases from one format to another, many files at once.  It reads everything vocabula imports, and termbases: MultiTerm XML, Excel, CSV, tab-separated text, OpenDocument, TBX, UTX, TMX, `.ttb` and `.sdltb`.  It writes every format vocabula exports, and `.ttb` and `.sdltb` termbases.

The workspace has three panels, which fold, widen and close like those of the [Termbases workspace](termbases-workspace.md): **Files**, **Output** and **Log**.

## Files

Drop files or folders anywhere on the workspace, or use **Add files…** (Ctrl+O) and **Add folder…**.  A folder adds the files in it and its subfolders that vocabula can read.  **Remove** takes the chosen files off the list; **Clear the list** takes them all.

A spreadsheet's columns are recognised as when [importing](import-export.md#spreadsheets): a column named after a language, by code or by name (`en-GB`, `German`, `Deutsch`), holds its terms; other columns are fields, of the entry before the first language and of the terms after it.  A spreadsheet with no language column can't be converted, and the log says so.

## Output

- **Preset**: choose one to use its choices.  To keep the choices below for another time, type a name and choose **Save**; **Delete** removes the preset named.
- **Convert to**: the format, as in the Export window, with termbases first.  For TBX, see [TBX, UTX and TMX](import-export.md#tbx-utx-and-tmx).
- **Format settings**: what the chosen format can take (see [Format settings and pictures](#format-settings-and-pictures)).
- **Languages and fields**: the field list, which says what each language and field of your files is (see [Languages and fields](#languages-and-fields)).
- **Save the files**: beside each file, or in one folder.  Each file is named after its input, with the format's extension; when that would be the input itself, `.output` is added (`glossary.output.csv`).
- **When a file is already there**: give the new file a number (`glossary (2).tbx`), replace it, or leave it and skip.
- **Bilingual output**: two languages in each file.  Each entry keeps the first term of each, and entries without both are left out.  Give the **source language** and **target language** by code or name (`en-GB`, `English`); without a source, each file's first language is used, and without a target there is a file for each other language.  Files are named after their languages: `glossary_en-GB_de-DE.tbx`.  UTX is always bilingual.
- **Termbase properties**: the name, description and copyright of a `.ttb`, `.sdltb` or the definition (`.xdt`) beside MultiTerm XML.  Empty keeps each file's own.

**Convert** (F5) converts the files one after another; while it runs it becomes **Stop**.  The choices are kept for next time.

### Format settings and pictures

**Pictures in a folder beside each file** (for spreadsheets and TBX): the pictures of picture fields go in a folder named `media_` and the output's name, beside it, and each picture field holds its file's name, in the cell or, in TBX, in a note.  Two different pictures with the same name get names of their own (`photo (2).png`).  MultiTerm XML always has this folder, as Trados Studio and MultiTerm expect, and a termbase keeps its pictures inside the file.  Untick it to write the names only; the log counts the pictures not written.

Converting goes the other way too: when a spreadsheet, TBX or MultiTerm XML file has its `media_` folder beside it, a field whose values are all files in that folder becomes a picture field, and the pictures go into the termbase.  Merged files keep their own pictures.

For spreadsheets (Excel, CSV and text):

- **Glossary Converter's tags in the column headings**, such as `Note>>T<<`, say exactly what each column holds, so the file reads back as it was written.  Without them a heading is the language's or field's name alone, and reading recognises the columns as it does any spreadsheet.
- **History columns**: who made each entry and when, and who changed it last and when.
- **Each synonym on a row of its own**, with the entry's number, instead of all in one cell.
- **Group the field columns** (Excel), so they can be folded away.
- **Between synonyms, and between a field's values**: `|` to begin with.

UTX, TMX and TBX-Core hold terms only: their fields and pictures are left out, and the log names the fields and counts the pictures.

### Languages and fields

The field list says what each language and field of your files is, by its name in them, as Glossary Converter's field list does.  It works both ways: files are read by it and written by it, so one preset converts a termbase to a spreadsheet and the spreadsheet back again, with nothing to reverse.  Names are never changed.

When files are added, vocabula reads them and adds to the list what is new in them: each language with its code, and each field with the level it was found at and the content it looks like.  Rows already in the list keep what you set.  A large termbase is read for its first 20,000 entries.  The line under **Languages and fields** says how many languages and fields the list holds and how many are ignored.

**Fields…** opens the list: a row for each name, with its **Field type**, **Content** and **Language**.  Choose a row and:

- **Language…**: the language the name stands for.  Choose a language on its own, such as English, or a regional one, such as English (Ireland); type in the box to find it.  A column heading such as `en-us` or `Term` is then read as that language's terms, and written back under the same heading.
- **Field type…**: Language, Entry field, Index field (each language), Term field, or Sub-field (inside the field above it in the list).  A field found at another level is moved there: up, a value goes in once; down, it goes to each language or term.
- **Content…**: Boolean, Date, Media (pictures, from the folder beside the file), Number, Picklist or Text.  For a picklist, write its values one on each line.  A termbase made by Convert takes these types and values.
- **Ignore on/off**: an ignored language or field is left out.
- **Add…** adds a row by name, **Delete** removes one, and **Move up** and **Move down** set the order: a spreadsheet's columns follow it.  **Clear the list** empties it; adding files fills it again.

**OK** keeps the changes.  The list is kept with the choices and saved with a preset.  The log says at the start of each run what the list holds and which names it ignores.

### Merging files into one

Tick **Merge the files into one** to make one output from all the files, named after the first with `_merged` (`glossary_merged.tbx`).  Choose how entries come together:

- **Keep every entry as it is**: one file's entries after another's.
- **Combine entries sharing a term in a language**: give the language by code or name.  Entries with the same term in it, whatever its capitals, become one entry with all their terms and fields.
- **Combine entries with the same value of a field**: give the entry field's name, such as an ID.

**Treat regional varieties as one language** makes en-GB, en-US and en one language, English, before entries are combined.

**Into a master termbase**: choose a `.ttb` or `.sdltb` and the entries go into it instead of a new file.  When combining by term, an entry with the same term as one of the master's is merged into it; the others are added.  The master is changed in place, so vocabula asks first.

### Content filter

Only entries that pass the filter are converted or merged; the log counts those left out.  A filter is one or more conditions, `place operator value`:

| Place | What it looks at |
|---|---|
| `Status` | an entry field |
| `German.Term` | the terms in a language, by name or code (`de`, `de-DE`) |
| `German.Note` | a language field |
| `German.Term.Gender` | a field of the terms |
| `CreationDate`, `ModificationDate`, `CreatedBy`, `ChangedBy` | the entry's history |

| Operator | Passes when |
|---|---|
| `=` | a value matches, capitals ignored |
| `==` | a value matches, capitals counting |
| `!=`, `!==` | no value matches |
| `<`, `>` | a value is less or more: numbers, dates (`2026-01-01`) or text |

A value matches as a whole: `ink` matches only "ink", `ink.*` anything starting with it (a regular expression).  `*any*` passes when there is any value, `*none*` when there is none.  Put a name or value with spaces in quotes: `"Part of speech" = noun`.

Join conditions with `AND`, `OR` and `NOT`; `NOT` binds first, then `AND`, then `OR`, and brackets change that:

`German.Term = *any* AND NOT (Status = Forbidden OR Status = Deprecated)`

A filter that can't be read is said under the box, with where, and nothing is converted until it's put right.

## Log

The log says, for each file, how many entries were read, left out (no term, or not in both languages of a bilingual file), failed (refused as entries) and written, and to which files.  A file that couldn't be read says why, and the others go on.  The log is saved as `vocabula convert` with the date and time, in the output folder or beside the first file.

