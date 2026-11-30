# Converting glossaries

The Convert workspace converts glossaries and termbases from one format to another, many files at once.  It reads everything vocabula imports, and termbases: MultiTerm XML, Excel, CSV, tab-separated text, OpenDocument, TBX, UTX, TMX, `.ttb` and `.sdltb`.  It writes every format vocabula exports, and `.ttb` and `.sdltb` termbases.

The workspace has three panels, which fold, widen and close like those of the [Termbases workspace](termbases-workspace.md): **Files**, **Output** and **Log**.

## Files

Drop files or folders anywhere on the workspace, or use **Add files…** (Ctrl+O) and **Add folder…**.  A folder adds the files in it and its subfolders that vocabula can read.  **Remove** takes the chosen files off the list; **Clear the list** takes them all.

A spreadsheet's columns are recognised as when [importing](import-export.md#spreadsheets): a column named after a language, by code or by name (`en-GB`, `German`, `Deutsch`), holds its terms; other columns are fields, of the entry before the first language and of the terms after it.  A spreadsheet with no language column can't be converted, and the log says so.

## Output

- **Preset**: choose one to use its choices.  To keep the choices below for another time, type a name and choose **Save**; **Delete** removes the preset named.
- **Convert to**: the format, as in the Export window, with termbases first.  For TBX, see [TBX, UTX and TMX](import-export.md#tbx-utx-and-tmx).
- **Save the files**: beside each file, or in one folder.  Each file is named after its input, with the format's extension; when that would be the input itself, `.output` is added (`glossary.output.csv`).
- **When a file is already there**: give the new file a number (`glossary (2).tbx`), replace it, or leave it and skip.
- **Bilingual output**: two languages in each file.  Each entry keeps the first term of each, and entries without both are left out.  Give the **source language** and **target language** by code or name (`en-GB`, `English`); without a source, each file's first language is used, and without a target there is a file for each other language.  Files are named after their languages: `glossary_en-GB_de-DE.tbx`.  UTX is always bilingual.
- **Termbase properties**: the name, description and copyright of a `.ttb`, `.sdltb` or the definition (`.xdt`) beside MultiTerm XML.  Empty keeps each file's own.

**Convert** (F5) converts the files one after another; while it runs it becomes **Stop**.  The choices are kept for next time.

## Log

The log says, for each file, how many entries were read, left out (no term, or not in both languages of a bilingual file), failed (refused as entries) and written, and to which files.  A file that couldn't be read says why, and the others go on.  The log is saved as `vocabula convert` with the date and time, in the output folder or beside the first file.

Merging several files into one, and filtering entries by their content, are still to come.
