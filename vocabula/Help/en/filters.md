# Filters

A filter shows only some entries: approved terms only, one subject, entries still missing a translation.  Filters are saved by name in the termbase, in the form Trados Studio and MultiTerm read, so a filter made in vocabula is offered there too, and theirs are offered here.

## Choosing a filter

The **Filter** list under the search box in the Terms panel offers **All entries** and each filter the termbase has.  Choose one and:

- the alphabetical list shows only the terms of its entries, and says which filter is on;
- searches find only its entries;
- **Batch…** offers its entries as the entries to change (see [Batch changes](batch-changes.md));
- the Duplicates window can look among its entries only (see [Duplicates and compacting](duplicates-and-compacting.md)).

The filter stays chosen for that termbase until you choose another, or close vocabula.  Filters work on one termbase at a time, so the list isn't offered for "All open termbases".

A filter made in another program that has no conditions vocabula can read (only MultiTerm's own form of them) is listed but can't be chosen.

## Making and changing a filter

The plus button beside the list makes a new filter; the pencil button changes the one chosen.  Neither is offered for a termbase opened read-only.

The Filter window has a name, an optional description, and the conditions, each a sentence with choices in it:

> Entries where **Status (on each term)** **in the source language** **is** **Approved**
>
> **and** **a term** **in German** **is missing**

- **What to look at**: a term, the first term of a language, any of the termbase's fields (with its place when the definition puts it in more than one), the date an entry was created or last changed, who created or last changed it, or its entry number.
- **Which language**, for terms and for fields on languages and terms: any language, the source or target language, or one language.  **Source** and **target** are the languages chosen in the Terms panel when the filter is used, so one filter serves every pair; Trados Studio uses its project's languages the same way.
- **How it compares** depends on the field's type: text and terms can be, start with, contain or end with a value (or not); picklist fields offer their values; numbers and dates can be more or less than, or between, two values; yes/no fields are ticked or not.  Anything can be **there** or **missing**; a term can **have synonyms** (more than one term in the language) or none; a text field can have a cross-reference.

Text is compared ignoring case, by the language's own rules.  Dates are written as 2026-11-28 and compare by the day.

**Add a condition** adds a sentence joined to the one before it by **and** or **or**.  Conditions joined by and are taken together before those joined by or, as in Trados Studio and MultiTerm: "A and B or C" means "(A and B) or C".

Below the conditions, the window counts how many entries match as you change them.  **Save filter** saves it and chooses it in the Terms panel.  **Delete filter** deletes it after asking.

## Filters in new termbases

A termbase made in vocabula starts with two filters: **Source has synonyms** and **No target term**.  Change or delete them as you like.

## Filters in other programs

- Trados Studio reads a filter's conditions and applies it in its termbase viewer and term recognition.  It compares a little differently: "is" on a term finds the word anywhere in a term, and "is not" on a field finds entries with any other value, where vocabula finds entries without the value.
- MultiTerm applies the stylesheet vocabula writes with each filter.  It looks at term fields on the term it found, where vocabula looks at every term of the entry.
