# Editing entries

The entry toolbar in the Terms panel has **New** (Ctrl+N), **Edit** (F2), **Duplicate** and **Delete**.  They are not offered for a termbase opened read-only.

- **New** starts an entry with the source and target languages, an empty term in each, and the fields the termbase requires.  With an [input model](input-models.md) chosen, it starts with the model's fields and values too.  It needs one termbase chosen, not All open termbases.
- **Edit** opens the entry shown in the editor.
- **Duplicate** opens a copy of the entry shown as a new entry.
- **Delete** deletes the entry shown, after asking.  Del in the terms list does the same; with several entries selected, it opens a [batch change](batch-changes.md) to delete them.
- **Batch…** changes or deletes many entries at once (see [Batch changes](batch-changes.md)).
- **Changes** shows the entry's change history, in a `.ttb` termbase (see [Change history](change-history.md)).

While an entry is being edited, the list, the toolbar and the Termbases panel are locked, so the termbase can't change underneath it.

## The editor

The editor shows the entry laid out like the view, with a control for each field:

| Field type | Control |
|---|---|
| Picklist | A drop-down of its values.  A stored value not in the list is kept and offered. |
| Date | A date picker.  The date is stored with the time you picked it, as MultiTerm stores dates. |
| Yes/no | A check box.  Only a value stored as √ shows ticked, as in MultiTerm. |
| Number, text | A box to type in. |
| Multimedia | A thumbnail of the image, and a Choose file… button. |

Each level (the entry, each language, each term) has **Add field**, offering the fields the termbase's structure allows there; a field that may occur only once is not offered again.  The cross on the right removes a field, a term or a language.  **Add term** adds a term to a language, and **Add language** a language the entry doesn't have yet.

## Saving and cancelling

**Save** (Ctrl+S) checks the entry first.  Problems that stop a save are listed above the entry: no term at all, an empty term, a required field missing, a field repeated that may occur once, an empty field, a picklist value not in its list, a number or date that isn't one.  Fix them and save again.  After a save the list is refreshed and the entry selected.

**Cancel** (Esc) leaves the editor, asking first if anything has changed.  Closing vocabula with unsaved changes asks too.

The name written into the history of the entries you create and change is set in [Settings](settings.md#general).  A term's history changes when its text does; a field that keeps its history (set in the termbase definition) gets its own, shown under it when **History** is on.

## Files

A multimedia field shows a thumbnail of its image and a **Choose file…** button.  Files up to 20 MB can be chosen; the file is stored in the termbase when the entry is saved.

## Cross-references

A text field can link words in it to a term of the same termbase or to a web address.  Select the text in the field's box and choose **Add link**, then either a language and term (vocabula checks the term exists) or a web address (http, https or mailto).  The field's links are listed under its box as "text → target", each with a button to remove it.

Links are placed on their text in the field.  If you retype a link's text away, the link is shown in the warning colour and kept until the text is back; it is not saved without its text.  In the entry view, links go to the term, entry or web page they point to.

## Changes by other programs

The editor remembers the entry as it was stored when you started editing.  If another program changes the entry meanwhile, Save asks before writing over its changes.  If another program deleted it, Save offers to add it as a new entry.

## Layout in the editor

The entry fields and each language fold in the editor as they do in the view, and stay folded in both.  The entry fields go above, below or beside the languages as chosen in the entry toolbar's Layout menu.  With entry fields off, they start folded in the editor, since fields being edited can't be hidden.  The View list and the other layout options apply to the view only: the editor always shows the whole entry.  See [The entry view](entry-view.md).
