# Trados Cloud

The Cloud workspace works with the termbases in a Trados Cloud account: see their languages and fields, download one as a `.ttb`, export it, import a file into it, upload a `.ttb` as a new cloud termbase, and make termbase templates from MultiTerm definitions.

vocabula signs in as a Trados Cloud application with its client ID and secret, not with your own Trados sign-in.  Set up the account first in [Settings › Trados Cloud](settings.md#trados-cloud).  What vocabula can see and change is what the application's service user may see and change.

The workspace has three panels, which fold, widen and close like those of the [Termbases workspace](termbases-workspace.md): **Termbases**, **Termbase details** and **Templates**.  The Templates panel is folded away the first time.

## Termbases

Choose the account at the top when there is more than one.  The panel lists the termbases the account can see, with their languages and folder.  Type in the box to find a termbase by name.

- **Read the termbases again** (the circular arrow) reads the list again, for termbases made or changed in Trados Cloud since.
- **Upload a termbase** (the arrow up) opens the Upload window ([below](#uploading-a-termbase)).

Right-click a termbase to open it, see its details, download, export or import.

## Termbase details

The chosen termbase's folder, entry count, description, languages and fields, each field with its level (entry, language or term) and type.

### Opening a termbase to edit it

**Open** reads the termbase into a working copy and shows it in the [Termbases workspace](termbases-workspace.md), marked "Trados Cloud".  Search, browse and edit it there as any termbase: the entry editor, batch changes, duplicates and filters all work on the copy.

- Your changes stay in the copy.  The Termbases panel shows "Not saved" while there are changes Trados Cloud doesn't have yet.
- **Save to Trados Cloud** (in the Termbase details panel) sends the entries you added, changed and deleted.  Before changing or deleting an entry in Trados Cloud, vocabula reads it again: if someone changed or deleted it there since your copy was read, vocabula holds it back and asks whether to write yours over it.
- If Trados Cloud refuses an entry, for example because it has the same term twice in one language, the save carries on with the other entries.  vocabula then lists the refused entries with Trados Cloud's reason.  They stay as they are in your copy, not saved: correct them and save again.
- **Refresh** brings in what changed in Trados Cloud: new entries are added, changed ones replace the copy's, deleted ones go.  An entry changed both in your copy and in Trados Cloud stays as it is in your copy; vocabula lists them, and Save to Trados Cloud then asks about them.
- The copy stays when vocabula closes and opens again with it, as it was.  Closing the termbase removes the copy, asking first if it has changes not saved.  Open it again for a fresh copy.
- The languages and fields are the Trados Cloud termbase's: change them in Trados Cloud, then close the termbase here and open it again.  If they change while it is open, Save and Refresh say so.
- An entry saved to Trados Cloud goes as in an [upload](#uploading-a-termbase): fields inside fields become fields of their own, and multimedia and links are left out; vocabula says how many values were left out.
- Only the entry's own history comes from Trados Cloud: who made and last changed it, and when.

### Download as .ttb

Makes a new `.ttb` from the termbase, where you choose, and offers to open it.  The entries keep their history: who made and changed them, and when.

- A Trados Cloud termbase keeps a status on each term (preferred, admitted, and so on) apart from its fields.  The `.ttb` keeps it in a term field called **Trados Cloud status**, so it goes back if the termbase is uploaded again.
- A number field becomes a Number field if all its values are whole numbers, and a Text field if any has decimals.  vocabula says which fields became Text.
- Trados Cloud allows one name for fields of different types at different levels.  A `.ttb` doesn't, so the lower one is named with its level, for example **Status (term)**.

### Export

Saves the termbase as MultiTerm XML or TBX: choose the type in the save window.  Entries exported as MultiTerm XML carry the ID Trados Cloud knows them by, so a later import can replace them.

### Import file

Imports a MultiTerm XML or TBX file into the termbase.  Before it starts, vocabula reads a MultiTerm XML file and lists what Trados Cloud would leave out without saying so: languages and fields the termbase doesn't have, with how many entries hold each.  TBX files aren't checked.

Choose what happens to an entry already in the termbase: **replace it** with the file's entry, **leave it** as it is, or **merge** the two.  Trados Cloud knows an entry by its entry number, or by the ID in a file exported from Trados Cloud.  Afterwards vocabula shows the entry count before and after the import: Trados Cloud reports nothing more.

### Work in progress

Downloads, exports and imports run in Trados Cloud, one at a time.  The details panel shows how far they have got, and **Stop** ends one.  A `.ttb` half made by a stopped download is deleted.  Trados Cloud allows a limited number of requests a minute; vocabula waits when it is told to.

## Uploading a termbase

**Upload a termbase**, or **Upload to Trados Cloud** on a termbase's right-click menu in the Termbases workspace, makes a new termbase in the account shown in the Cloud workspace.

1. Choose an open termbase, or **Browse** for a `.ttb` file.
2. vocabula prepares it at once and says what won't fit in a Trados Cloud termbase:
   - **Fields inside other fields** become fields of their own at the same level, for example a Source inside a Definition.
   - **Multimedia fields** are left out, with their pictures and files.
   - **Links to other entries** are left out of the text they are in.
   - **Languages** Windows doesn't know have no code to give Trados Cloud, and are left out.
3. Check the name, description and copyright, and choose the folder.
4. **Upload**.  vocabula makes the termbase with the termbase's languages and fields, imports the entries and counts them.  The window says how many arrived.

Dates, yes-or-no fields and the Trados Cloud status are written the way Trados Cloud takes them.  The upload doesn't change the termbase it came from.

## The Assistant

The [Assistant](assistant.md) can list and search the account's termbases, open one, save its changes, refresh it and upload a termbase, as described above.  Saving and uploading always ask you first.

## Templates

The account's termbase templates: those Trados Cloud provides, then the account's own.  Choose one to see its languages and fields.

**Convert .xdt** reads a MultiTerm termbase definition (`.xdt`) and shows the languages and fields Trados Cloud makes of it.  Give the template a name and folder, then **Save template** to keep it in the account.
