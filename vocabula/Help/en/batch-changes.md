# Batch changes

A batch change changes or deletes many entries at once: renaming a picklist value everywhere, fixing a repeated mistake in terms, adding a field to every entry, removing obsolete entries.  You say what to do in one sentence, see every change before anything is written, and can undo it afterwards.

## Opening it

- Select **Batch…** in the entry toolbar.
- Right-click a term or a field's value in the entry view and choose **Change this everywhere…**.  The sentence starts with that value.
- Select several entries in the terms list (Ctrl or Shift with a click, or Shift with the arrow keys) and press Del.  The sentence starts as "delete the selected entries".

Batch changes work on one termbase at a time, so they aren't offered for "All open termbases", while an entry is being edited, or for a termbase opened read-only.

## The sentence

The window is one sentence with choices in it, for example:

> In **the 340 search hits**, **change** **Status** where it **is exactly** **Approved** to **Preferred**.

- **Which entries**: the hits of the current search (all of them, not only the 200 the list shows), the entries selected in the list, or every entry.
- **What to do**:
  - **change** values that match to a new value;
  - **set** a field to a value, adding it where it's missing;
  - **add** a field with a value, except where it can't repeat and is already there;
  - **remove** values that match;
  - **delete** entries, all of them or those where a value matches.
- **What it works on**: terms, or one of the termbase's fields.  You don't choose a level: the field's place in the definition decides.  A field placed at more than one level offers "wherever it is" or one of them, and terms and fields on languages or terms offer "in any language" or one language.
- **Picklist fields** offer their values in a list, so a value that isn't in the picklist can't be typed.

## Matching

| Choice | What matches |
|---|---|
| has any value | every value |
| contains | the text anywhere in the value |
| is exactly | the whole value |
| starts with | the start of the value |
| matches the wildcard | the whole value, with `*` for any text and `?` for one character: `colo*r` matches colour and color |
| matches the pattern | a regular expression, anywhere in the value |

**Match case** is off at first: case is then ignored by the language's own rules, as in searching.

When changing, "contains" replaces every occurrence of the text, "starts with" replaces the start, and the others replace the whole value.  With a pattern, the new value can use what the pattern's groups matched: `$1` for the first bracketed group, `$2` for the second.  For example, change Definition where it matches the pattern `(\d+) ?mm` to `$1 mm`.  A pattern that isn't valid says where under the sentence.  A pattern that runs too long on one value leaves that entry out, and the preview says so.

A change that leaves a term or a field empty removes it.

## The preview

Under the sentence, a moment after each change you make, the preview counts the entries that will change and lists them, each with its changes before and after.  The first 200 are listed; the count covers them all.

Entries the change would make invalid are left out and listed under **Left out** with the reason: a value not in the picklist, a field repeated that can't repeat, an entry left with no terms.  Problems an entry had before don't count.

The button says what it will do, such as **Change 340 entries**.  It's available once the preview has something to change.

## Running and undoing

The change is made all at once, with a progress bar.  **Cancel** stops it, and nothing changes; if anything goes wrong, nothing changes either.  Deleting asks once more.

Each entry that changes gets your name (from [Settings](settings.md#general)) in its history.  A term whose text changed gets it too, and so does a field that keeps its history.

Afterwards the status bar says what was done, with **Undo**.  Undo puts every entry back as it was, deleted ones included, with their numbers and files.  It's offered until the termbase next changes.  If another program changed one of those entries in the meantime, Undo says so and changes nothing.

For an `.sdltb`, the change goes into its working copy, like any other change, until you save the termbase (see [Opening and saving termbases](opening-and-saving.md#sdltb-termbases)).
