# The Termbases workspace

The workspace has three panels side by side: **Termbases**, **Terms** and **Termbase details**.  The termbase chosen in the first is the one the other two show, and the status bar names it too.  vocabula remembers the chosen termbase, the panels' widths and which are folded or closed.

## The Termbases panel

One row for each open termbase: its name, its number of entries, ".sdltb" for an `.sdltb`, and "Not saved" when its working copy has changes not yet saved.  The plus button in the header makes a new termbase (see [New termbases and termbase definitions](termbase-definition.md)) and the folder button opens termbases; the close button on a row closes that termbase.  Right-click a row for Show termbase details, Termbase definition…, Find duplicates…, Ready for AI translation…, Translation check…, Compact…, Import…, Export…, Glossary document…, Change history… (for a `.ttb`), Upload to Trados Cloud… and Close.

When more than one termbase is open, **All open termbases** comes first.  Choose it to search them all at once (see [Searching](searching.md#all-open-termbases)).

Below the list is **Recent**: the last ten termbases opened.  Double-click one, or select it and press Enter, to open it again; right-click to remove it from the list.

See [Opening and saving termbases](opening-and-saving.md).

## The Terms panel

The source and target languages, the search box and the list of terms on the left, and the selected entry on the right.  See [Searching](searching.md), [The entry view](entry-view.md) and [Editing entries](editing.md).

The divider between the list and the entry can be dragged.  The button at its top (or Ctrl+Shift+L) folds the list away, so the entry has the whole width, and brings it back.

## Termbase details

For the chosen termbase: its name, file and description; how many entries, languages and fields it has; each language with its number of terms; each field with its type; and any warnings about the file.  For an `.sdltb` it also says that vocabula works on a copy, whether the copy has unsaved changes, and offers **Save as .ttb…** and **Save as .sdltb…**.  **Termbase definition…** changes the termbase's languages and fields; **Find duplicates…** and **Compact…** are described in [Duplicates and compacting](duplicates-and-compacting.md), **Ready for AI translation…** in [Ready for AI translation](ready-for-ai.md), **Translation check…** in [Translation check](translation-check.md), **Glossary document…** in [Glossary document](glossary-document.md), **Change history…** (for a `.ttb`) in [Change history](change-history.md), and **Import…** and **Export…** in [Importing and exporting](import-export.md).  With All open termbases chosen, it shows a section for each.

## Folding, closing and bringing back panels

- The arrow in a panel's header folds it to a narrow strip at the edge.  Select the strip to open it again.
- The close button removes the panel.  Menu › **Panels** (or Ctrl+Shift+P) lists the panels, ticked when on show; choose one to bring it back or remove it.  The last panel on show can't be removed.
- Drag the gap between two open panels to change their widths.
- When the window is too narrow for every open panel, vocabula folds panels until they fit.

## Moving between panels

F6 moves the keyboard focus to the next panel and Shift+F6 to the previous one, the Assistant last.  On the panel with the focus, Ctrl+Shift+Minus folds it or opens it again, and Ctrl+Shift+W closes it.  These keys can be changed (see [Keyboard shortcuts](keyboard-shortcuts.md)).

## The Assistant

The **Assistant** button in the top bar shows or hides the Assistant panel on the right of any workspace.  It folds like the other panels.  See [The Assistant](assistant.md).
