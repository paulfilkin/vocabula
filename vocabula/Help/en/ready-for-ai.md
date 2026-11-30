# Ready for AI translation

Translation services that apply a termbase with an AI model read more than the term pairs: each term's status, the definitions and the forms the terms are held in.  A termbase that is unclear there gives weaker results without saying why.  The readiness check lists the places to look at, with the entries concerned.

## Checking a termbase

Select **Ready for AI translation…** in Termbase details, or right-click a termbase in the Termbases panel.  The Ready for AI translation panel opens beside the Terms panel and checks straight away.  When the termbase has filters, **Check** can be narrowed to a filter's entries.  The panel folds and closes like the others; Menu › Panels brings it back and checks the termbase chosen.

The line under the check says how many findings there are, and which fields were read as status, definition and subject.  vocabula recognises them by name: Status, Term status or Usage status; Definition; Subject, Subject field or Domain, for example.  **Check again** runs the check once more.

Choose a kind of finding in the list under it, with how many are still to do.  The panel says what it means and what to do, and lists the findings, each with its entries.  Select a finding, or one of its entry numbers, and the entry is shown in the Terms panel beside it.  **Next** and **Previous** step through the findings not yet done, across all the kinds.

## Ticking off findings

When you save an entry, or the termbase changes in any other way, the findings' entries are checked again.  A finding that is no longer found is ticked and greyed, and the line under the check says how many are done.  One that comes back is unticked.  You can tick a finding yourself too, such as an inflected form you mean to keep.  The ticks last until you check again or close the panel.

## What it finds

| Finding | What to do |
|---|---|
| No status field | Add a picklist field for status at term level in the [termbase definition](termbase-definition.md), with values such as Preferred, Admitted and Forbidden. |
| Terms without a status | Give each term a status, so the AI model knows whether to use it. |
| Status not in the picklist | Change the value to one of the status field's own values. |
| Status not understood | The status field is text, and the value doesn't say whether to use the term.  Values such as Preferred, Admitted, Deprecated or Forbidden do. |
| No definition field | Add a text field for definitions at entry level in the termbase definition. |
| Preferred terms without a definition | Add a definition, so the AI model can tell when the term applies. |
| Same term, nothing apart | A term in several entries with no definition or subject that differs.  Give each entry its own, or merge them with [Find duplicates](duplicates-and-compacting.md). |
| Variants not marked | Several terms in a language of an entry have the same status, or none.  Mark the one to use as preferred, and the others as admitted or forbidden. |
| Possible inflected forms | A term that looks like another term with an ending, such as "printers" beside "printer".  Terms are best held in their base form.  These are found by the language's stemmer, for the languages that have one, so check each before changing it. |
| Languages without a region | The language's code has no country or region, such as EN rather than EN-GB.  A full code lets a translation service match the termbase to a project's languages. |

## Changing the entries

For terms without a status, **Change these entries…** opens the [Batch window](batch-changes.md) on their entries, ready to add a status to the terms that have none; the statuses already there stay as they are.  For a status value that isn't one to use, **Change "value" in N entries…** opens it ready to change that value, and only that value, to one you choose.  Variants, missing definitions, terms in several entries and inflected forms need a decision for each entry, so open their entries from the list instead.  When a batch change has run, the findings it fixed are ticked, and the status bar offers **Undo**.  For findings about the termbase as a whole, **Termbase definition…** opens its definition.

The [Assistant](assistant.md) can run the same check when you ask whether a termbase is ready for AI translation.
