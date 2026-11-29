# Duplicates and compacting

When termbases are merged or filled from several sources, the same concept can arrive more than once.  vocabula finds entries that share a term, shows them side by side, and merges them into one.  Compacting makes a file smaller after many deletions.

## Finding duplicates

Select **Find duplicates…** in Termbase details, or right-click a termbase in the Termbases panel.  The Duplicates window opens beside the main window and looks straight away.

The line at the top says what counts as the same: entries that share a term **in any language** or in one language, compared **exactly**, **ignoring case**, or **ignoring case and accents**.  Terms are compared by each language's own rules; widths count as the same too, so half-width and full-width katakana match.  Change either choice and the search runs again.

Groups are listed on the left, such as "printer, English, 3 entries".  Choose one, with the mouse or the arrow keys, and its entries stand side by side on the right, with the shared term marked.

For each entry:

- **Open** shows it in the Terms panel.
- **Delete** deletes it, after asking.  The status bar offers **Undo**.

## Merging

**Merge these entries…** builds one entry from the group:

- Languages and terms are combined.  The same term in a language becomes one term, with the fields of both.
- Fields that can repeat keep every different value.  The same value isn't repeated.
- Where a field that occurs once has different values, such as Status Approved in one entry and Forbidden in another, each difference is listed with a choice for each value and the entry it came from.  The first entry's value is chosen at first.

The merged entry is shown beside the choices and changes as you choose.  It's checked as the editor checks an entry; if something stops it being saved, it says what.

**Merge into entry 12** saves it, all at once:

- The lowest-numbered entry becomes the merged one, with your name in its history.  Terms and fields keep their own history.
- The other entries are deleted.  Their files go to the merged entry first.
- Cross-references to the deleted entries' numbers, anywhere in the termbase, now point to the merged entry.

The status bar offers **Undo**, which puts all of the entries back as they were, until the termbase next changes (see [Batch changes](batch-changes.md#running-and-undoing)).

## Compacting

Deleting entries leaves free space inside the file.  **Compact…**, in Termbase details or on a termbase's right-click menu, says how big the file is and how much of it is free, and on **Yes** rebuilds the file without it.  The status bar then gives the size before and after.

Close the termbase in other programs, such as Trados Studio, first: compacting can't run while another program is using the file, and says so.  The entries, their numbers and Undo for a batch change are not affected.

An `.sdltb` isn't compacted here: saving it writes a new, compact file (see [Opening and saving termbases](opening-and-saving.md#sdltb-termbases)).
