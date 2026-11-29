# Input models

An input model says which fields a new entry starts with, and the values they start with.  Use one when you add many entries by hand and want the same fields filled in each time: a subject on every entry, a status on every term, a definition in each language.

Input models are saved by name in the termbase, in the form Trados Studio reads, and Studio's termbase viewer lists them.  Studio uses an input model its own way: a new entry there starts with the model's required fields and its read-only fields that have a value, and other fields get their value when they are added.

## Choosing an input model

The **Input model** list under the Filter list in the Terms panel offers **No input model** and each input model the termbase has.  With one chosen:

- **New** starts the entry with its fields, each filled with its value, as well as the fields the termbase requires.
- **Add language** and **Add term** in the editor start the new language or term with its fields too.
- **Add field** fills a field the model has with its value.
- **Save** refuses an entry while a field the model makes required is missing, as it does for the fields the termbase requires.  An empty field is refused as always, so remove a field you don't want to fill in.
- A read-only field with a value can't be changed or removed.

The input model stays chosen for that termbase until you choose another, or close vocabula.  Input models work on one termbase at a time, so the list isn't offered for "All open termbases".

## Making and changing an input model

The plus button beside the list makes a new input model; the pencil button changes the one chosen.  Neither is offered for a termbase opened read-only.

The window lists the fields the termbase places on the entry, on each language and on each term.  For each field:

| Choice | What it does |
|---|---|
| The field's name | Tick it to start new entries with this field. |
| The value | What the field starts with: a picklist value, a date, yes, or text.  Leave it empty to start the field empty. |
| Required | The field must be filled in before the entry can be saved.  A field the termbase definition already requires is ticked and can't be unticked. |
| Read-only | With a value, the field can't be changed or removed in new entries.  Use it for a value every new entry must have, such as a status of Draft. |

**Save input model** saves it in the termbase and chooses it; a name another input model already has is refused.  **Delete input model** deletes it, after asking.

## When the definition changes

Input models follow changes to the termbase definition (see [New termbases and termbase definitions](termbase-definition.md)): a renamed field or picklist value is renamed in each input model, and a field that is removed, or no longer placed where the model has it, goes from the model.

## Input models from other programs

Input models made in MultiTerm are listed too, and read the way Trados Studio reads them.  Every termbase also has a "Default input model", which holds the termbase definition; Trados Studio passes over it, and so does vocabula.
