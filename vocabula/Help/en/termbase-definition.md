# New termbases and termbase definitions

A termbase's **definition** says which languages it has and which fields its entries can hold: where each field goes, its type, and whether it is required or can repeat.  vocabula uses one window to make a new termbase and to change the definition of one that is open.

## Making a new termbase

Select the plus button in the Termbases panel's header, press Ctrl+Shift+N, or choose Menu › **New termbase…**.

1. Choose where to **start from**:
   - **Empty**: your own language and no fields.
   - **Bilingual glossary**: a subject and a note for each entry, and a status for each term.
   - **Multilingual termbase**: a subject, a note and an image for each entry; a definition and its source for each language; a status, part of speech, context and note for each term.
   - **Load a definition**: the languages and fields of a termbase definition file (`.xdt`), as MultiTerm saves one or vocabula exports one (see [Importing and exporting](import-export.md)).  Its name, description and copyright are used unless you have typed your own.
   - **Copy a termbase**: the languages and fields of a termbase you have open (choose which under the cards).
2. Give the termbase a **name**, and a description and copyright if you want them.  The **file** follows the name, in your Documents folder, until you type another or choose one with **Browse…**.
3. Add the **languages** and change the **fields** as you need (below).
4. Select **Create termbase**.  The termbase is made and opened.

The templates' field names and values are in vocabula's interface language, because they become the termbase's own names.  You can change any of them before creating the termbase.

Choosing another starting point once you have made changes asks first, since it replaces the languages and fields.  Your name, description, copyright and file stay.

## Languages

Type a language's name or code in the box under the languages, such as `German`, `Deutsch` or `de-CH`.  A list of matching languages appears, languages on their own (German) before those of a country or region (German (Switzerland)).  Press Enter to add the first, or press the Down arrow and choose another.

Each language shows as a chip with its code.  The pencil on a chip changes the language's name and code, and the cross removes it.

## Fields

Fields are grouped by where they go:

- **Entry**: once for each entry, such as a subject.
- **Each language**: for each language of an entry, such as a definition.
- **Each term**: for each term, such as its status.

**Add field** under a group adds a new field there, or places a field the termbase already has at another level too.  A field placed at two levels shares its type and values; its details say where else it is.

Each field's line shows its name, type, whether it is required or can repeat, and its sub-fields.  Select the line, or press Enter on it, to open its **details**:

- **Field name** and **Type**: text, picklist, number, date, yes/no or multimedia (an image or other file).
- **Values**, for a picklist: type a value and press Enter, or select **Add**.  The arrows reorder the values and the cross removes one.
- **Required**: every entry needs the field there.  **Can repeat**: more than one is allowed there.  A yes/no field occurs once, so it can't repeat.
- **Keep its history**: who changed the field and when.
- **Description**: a note for the people who fill it in.
- **Sub-fields**: fields inside this one, such as a source inside a definition.

To move a field, use the arrows on its line to move it up or down, or **Move to…** to put it at another level.  You can also drag it by the handle at the start of its line onto another field or level.  The bin removes it.

## The preview

Beside the definition, the preview shows a sample entry as entries will look, with a term in each language and every field filled in.  Choose **Editor** to see the editor a new entry will open in instead; you can try it, and nothing you do there is kept.  The preview follows each change.

## Changing an open termbase's definition

Right-click the termbase in the Termbases panel and choose **Termbase definition…**, or select **Termbase definition…** in the Termbase details panel.  The same window opens without the starting points or the file.  Make your changes and select **Save**.

Languages and fields can be added, removed and reordered, made required or not, and given new values.  What the termbase's entries already use can change too, and the entries change with it when you save:

- **Rename a language or change its code**: select the pencil on its chip, type the new name or code, and press Enter or select **Change** (Esc cancels).  Its terms follow.
- **Remove a language**: the cross on its chip.  Its terms go from the entries, and an entry whose only terms were in that language is deleted.
- **Rename a field**: change its name in its details.  The entries that use it follow.
- **Remove a field**: the bin on its line.  It goes from the entries that have it at that level; removed from every level, it goes from the termbase.
- **Rename a picklist value**: the pencil beside it, then type the new name and press Enter (Esc cancels).
- **Remove a picklist value entries use**: the cross beside it opens a list of what those entries get instead: another value, or **No value**, which removes the field from them.

A field entries use keeps its type, and can't be moved to another level where its values would have to move.  The tooltips say how many terms or entries each change touches.

## Changes to entries

While the definition renames or removes something entries use, **Changes to entries** below the fields lists what saving will do, such as "Remove the field Note: 120 entries lose it".  **Save** asks first with the same list.  Everything is done at once: if anything goes wrong, nothing changes.  Each entry that changes gets your name (from [Settings](settings.md#general)) and the time in its history.  This can't be undone, so for a termbase that matters, keep a copy first.

Close the termbase in other programs, such as Trados Studio, before saving: they keep its definition while they have it open.

For an `.sdltb`, the change goes into its working copy, like any other change, until you save the termbase (see [Opening and saving termbases](opening-and-saving.md#sdltb-termbases)).

While an entry is being edited, save or cancel it first: the editor works from the definition as it is.

## If something is missing

**Create termbase** and **Save** wait until the definition is complete.  Until then the note beside them says what is missing, such as a name, a language, or values for a picklist.  Names and values can't hold `|` or `'`, because termbases use those characters to separate and quote them.
