# Opening and saving termbases

## Opening

Select the folder button in the Termbases panel, or press Ctrl+O, and choose one or more files.  You can also name termbases on the command line.  vocabula reads the file in the background; if it can't open it, it says why.

Termbases open when vocabula closes are opened again the next time it starts.  If one has gone missing, the status bar says so.

## Double-clicking a termbase

The installer can make vocabula the program that opens `.ttb` termbases (ticked at first) and `.sdltb` termbases (unticked at first), with vocabula's icon.  Double-click a termbase and it opens in vocabula.  If vocabula is already open, the termbase opens in that window, which comes to the front; there is only ever one vocabula.

Settings › General › **Termbase files** shows what opens each kind of file now, with **Use vocabula** to change it.  If you have chosen another program in Windows ("Always use this app"), Windows keeps that choice: vocabula then opens Windows' Default apps page, where you can choose vocabula instead.

## .ttb termbases

A `.ttb` is the SQLite termbase Trados Studio uses.  vocabula works on it directly: every saved entry is written to the file at once, and there is nothing else to save.

A `.ttb` that can't be written, such as one with the Windows read-only attribute, opens read-only: you can search and read it, but not change its entries or definition.  To change it, clear the attribute in the file's Properties and open it again.

Other programs can have the same file open.  When another program changes an entry you are editing, vocabula asks before writing over it (see [Editing entries](editing.md#changes-by-other-programs)).

## .sdltb termbases

An `.sdltb` is MultiTerm's termbase format.  vocabula opens it without MultiTerm or Trados Studio installed: it converts the file into a **working copy** of its own and works on that.  The `.sdltb` itself is not changed until you save it.  A large termbase takes a while to convert.  While it opens, it has a row of its own in the Termbases panel with the stage it has reached and a bar: reading the file (or downloading it, when it is a OneDrive file kept online only), copying its tables, building the index, building the terms, and opening.  The status bar shows the same.  The **×** on the row stops it, and nothing is left behind.

If you open a file with the same name as a termbase that is already open from another folder, vocabula asks first, so the same termbase isn't opened twice by mistake.  When two open termbases share a name, each row shows its folder.

- Changes go into the working copy.  The Termbases panel shows "Not saved" in the warning colour while the copy has changes the file doesn't.
- The working copy stays when vocabula closes, so the termbase opens again with its changes.
- Opening an `.sdltb` again uses its working copy when the file hasn't changed.  If both the file and the copy have changed, vocabula asks which to keep.
- Closing an `.sdltb` with unsaved changes asks first, because closing removes its working copy.

### Saving an .sdltb

In the Termbase details panel:

- **Save as .ttb…** writes the working copy as a `.ttb`, beside the `.sdltb` unless you choose another place.  The `.ttb` then takes the `.sdltb`'s place in the list.
- **Save as .sdltb…** writes an `.sdltb`, over the original unless you choose another place.  If another program has changed the file since it was opened, vocabula asks first.  The new file replaces the old one only once it is complete.

## Trados Cloud termbases

A termbase in Trados Cloud opens with **Open** in the [Cloud workspace](cloud.md#opening-a-termbase-to-edit-it).  vocabula reads it into a working copy, which the Termbases workspace shows like any other termbase, marked "Trados Cloud".  Changes stay in the copy until **Save to Trados Cloud**; **Refresh** brings in changes made in Trados Cloud.  The copy stays when vocabula closes, and closing the termbase removes it, asking first if it has changes not saved.

## Closing

Select the close button on the termbase's row, or right-click the row and choose Close.

## Recent termbases

The Recent list under the open termbases holds the last ten opened.  Double-click one or press Enter to open it again; right-click to remove it.
