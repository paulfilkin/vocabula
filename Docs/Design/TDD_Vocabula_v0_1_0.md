# Vocabula technical design, version 0.1.0

The design record.  Each version that changes the design gets a copy of this file under its own version's name.
The plan, scope and decisions are in `../Vocabula_Investigation_and_Plan.md`.

## 1. Purpose and constraint

Vocabula is a 64-bit, high-DPI terminology application for Windows 10 and 11.  It must install and run without
Trados Studio or MultiTerm: no reference to, loading of or starting of any of their assemblies, COM servers or
executables.  See the plan's constraint section for what that means for each area.

The name is written "vocabula", lowercase, wherever a person sees it (#43): the wordmark, the title bar and every
interface string in every language (even at the start of a sentence; `InterfaceStringsTests` checks), the `.exe`'s
product name and description, and the installer, shortcuts and Settings › Apps.  File and folder names
(`Vocabula.exe`, `%AppData%\Vocabula`), assembly names, the installer's `AppId` and the update client's product slug
and user agent keep their form, so installations, settings and updates are found where they were.  The design
documents name the project as before.

## 2. Platform

| Item | Choice |
|---|---|
| Runtime | .NET 10, `net10.0-windows`, WPF with the Fluent theme |
| Architecture | x64 only (`PlatformTarget` and `RuntimeIdentifier` win-x64) |
| DPI | Per-monitor V2 in `app.manifest`; layout rounding on; all icons are vector geometry.  The main window fits the monitor it is on (`Ui/WindowFit.cs`, #26): after its scaling changes (when a drag ends, or at once otherwise) and when it first appears, a window in its normal state is made no larger than the monitor's working area and moved inside it, in screen pixels, and its minimum size (960 × 600) is lowered to the working area; maximised windows are Windows' to fit.  Not in screenshot mode |
| Packages | None in 0.1.0.  Allowed later: `Microsoft.Data.Sqlite` (Phase 1), `DocumentFormat.OpenXml` (Phase 5) |
| .sdltb helper | `Vocabula.Jet.exe`, .NET Framework 4.8, x86, beside the application (3) |
| Distribution | Self-contained publish, Inno Setup per-user installer (`vocabula/Vocabula.iss`) |

## 3. .sdltb and .ttb

Vocabula works on SQLite.  `.ttb` is opened and saved natively.  `.sdltb` (a Jet 4 database) is converted on open
into a working copy and written only on an explicit Save as .sdltb.

- **The helper** (`jet/`, `Vocabula.Jet.exe`): Jet 4.0 OLE DB is 32-bit only, so a 32-bit program does the Jet
  work.  It is on .NET Framework 4.8, which Windows 10 and 11 include with `System.Data.OleDb`, so it needs no
  package and no second .NET runtime (about 14 KB).  It knows nothing about termbases: `read <file> [--skip …]`
  streams every table's rows to standard output, and `write <file>` creates a Jet 4 file with ADOX and runs the
  statements and inserts it reads from standard input, one prepared statement per table, committing every 20,000
  rows.  The stream format is `jet/JetProtocol.cs`, compiled into the helper and the library.  The helper is built
  with the library and copied beside the application and the tests.  Reading through the 64-bit Access driver,
  when present, is not built: the helper works on every machine.
- **Working copies** (`Ui/WorkingCopies.cs`): each is a folder under `%LocalAppData%\Vocabula\Working` holding the
  `.ttb` and `source.json`: the `.sdltb`'s path, its fingerprint (size, time, SHA-256) when opened or last saved, and
  whether the copy has unsaved changes (set by the termbase's `Written` event).  Opening an `.sdltb` reuses its copy
  when the file is unchanged, or when the copy has changes and the person keeps them (asked when the file has
  changed too; at start-up the copy is kept without asking); otherwise it converts again.  Closing the termbase
  removes its copy, after asking if it has unsaved changes.  Copies stay when Vocabula exits, so `.sdltb` termbases
  reopen with their changes.  Screenshot mode puts copies in a temporary folder and removes it.
- **Opening's progress** (#30): `OpenTermbases.OpenAsync` reports `OpenProgress` (a stage, done and total) and can be
  stopped.  The stages: the file read for its fingerprint (`FileFingerprint.Of` and `Matches` read 1 MB at a time,
  reporting bytes and stopping between chunks), called Downloading when `FileFingerprint.IsOnlineOnly` finds a
  cloud-files placeholder (Windows' recall-on-open, recall-on-data-access or offline attributes, as OneDrive's
  "online only" files have: the first read is the download); Copying the tables (Jet's rows, once it has counted
  them); Building the index; Building the terms (entries); and Opening (the termbase opened and summarised, no count).
  Cancel stops between stages and inside the counted ones (the Jet helper is killed), and the half-made working copy
  is removed.  While a termbase opens it is in `OpenTermbases.Opening` (`OpeningTermbase`); a second Open of the same
  file waits for the first.  The library words nothing: `LibraryText.Describe(OpenProgress)` does (megabytes for
  reading, counts for copying and terms).
- **Save as .ttb** (the first button; beside the `.sdltb` by default): the copy is checkpointed and copied there,
  and that `.ttb` takes the `.sdltb`'s place in the list.
- **Save as .sdltb** (over the original by default): asks first if another program has changed the file since it
  was opened or last saved; the file is written beside the target and replaces it only when complete.  The copy
  then belongs to the file saved, with no unsaved changes.
- Timings on IATE FIGS (356 MB, 38,279 entries): to `.ttb` 14 s, to `.sdltb` 50 s.

## 4. Application shell

- **Top bar** (56 px, `TopBar` brush): the icon and wordmark, the workspace tabs, and at the end the update
  notice (when there is one), the Assistant button, the language button (6.1), the Settings button (a cog, 4.2) and
  the menu button.  Each has a tooltip and a name for screen readers.  Below 1240 px wide the Assistant and update
  buttons show their icons only, and below 1140 px the workspace tabs do too, with their names as tooltips.
- **Workspaces**, in tab order: Termbases, Convert, Extract, Cloud.  Convert is 4.6, Extract 4.5, Cloud 13.2.  The workspace open at exit is reopened at
  start-up; "Browse", the workspace before the Termbases panels (#28), is read as Termbases.
- **Termbases workspace** (`Ui/Views/TermbasesWorkspace.cs`): three folding panels (4.1), and between Terms and
  Termbase details the check panels (Ready for AI translation, Duplicates, Translation check; #91, #93), one of them
  on show at a time.  The termbase chosen in
  the first (`Ui/TermbaseSelection.cs`: one termbase, "All open termbases", or none) is the one the other two show;
  it is remembered.  A termbase just opened becomes the chosen one; at start-up the one chosen last time is.
  Shortcuts anywhere in the workspace: Ctrl+O opens, Ctrl+Shift+N new termbase, Ctrl+F searches, Ctrl+N new entry,
  F2 edit, Alt+Left and
  Alt+Right back and forward, Ctrl+Shift+L folds the terms list away; each brings the Terms panel back if it was
  removed and opens it if it was folded.
- **Termbases panel** (`Ui/Views/TermbaseListPanel.cs`, `TermbaseActions.cs`, `Ui/OpenTermbases.cs`): New termbase
  (the plus button in its header, Ctrl+Shift+N; below) and Open (the folder button: the Windows file dialog, `.ttb`
  and `.sdltb`, several files at once), then a row per open termbase (name, entries, ".sdltb" for one, "Not saved"
  in the warning colour when its working copy has unsaved changes, and a close button; right-click: Show termbase
  details, Termbase definition…, Find duplicates…, Compact…, Import…, Update from file…, Export…, Upload to Trados
  Cloud…, Close), with
  "All open termbases" first
  when more than one is open.  Enter or a double-click on a row goes on to its terms.  Below, the Recent list
  (double-click or Enter opens; right-click removes).  While an entry is being edited the list is locked.  Opening
  reads the file on a background thread; an error shows its reason.  A termbase that takes more than 300 ms to open
  gets a row under the open ones while it opens (#30): its name, the stage and how far it has got (3), a bar (moving
  without a percentage while the stage isn't counted) and a button that stops it; the status bar follows the stages
  too, and says when opening was stopped.  Opening a file whose name matches a termbase already open or being opened
  from another folder asks first, naming that folder (not at start-up); two open termbases with the same name show
  their folders in their rows.  Closing an `.sdltb` with unsaved changes asks first.  Open termbases are remembered and opened
  again at start-up (quietly: a missing file only shows in the status bar); the last ten are kept as recent.
- **Counts after writes** (#27): an open termbase's summary (`OpenTermbase.Summarise`: name, entry count, term count
  per language, fields) is read when it opens and when its definition changes, and again after its entries are
  written.  `OpenTermbases` follows each termbase's `Written` (raised on the thread that wrote, by the editor, batch
  changes, import, duplicates, Extract and the Assistant alike), and 400 ms after the last write gathers the summary
  on a background thread, takes it up on the interface thread and raises `SummaryChanged`; a later write starts the
  wait again, so a burst of writes counts once, and a closed termbase is left alone.  The Termbases panel redraws on
  it, and Termbase details for the termbase it shows.
- **Termbase details panel** (`Ui/Views/TermbaseDetailsPanel.cs`): for the chosen termbase, its name, file,
  description, entry, language and field counts, each language with its term count, each field with its type, and
  the file's warnings; for an `.sdltb`, that Vocabula works on a copy, whether the copy has unsaved changes (in the
  warning colour), and Save as .ttb… and Save as .sdltb… (3); Termbase definition… (below), Find duplicates… and
  Compact… (#52, below) for a termbase not opened read-only (Compact… unavailable for an `.sdltb`, whose saving writes a
  new, compact file), Import…, Update from file… (#15) and Export… (#81, below).  The two panels get these as one `TermbaseTools` record from
  the workspace.  With "All open termbases", a section per termbase,
  each a named group for screen readers.  A row's Show termbase details brings this panel back (and
  chooses that termbase) if it was removed.
- **Terms panel** (`Ui/Views/TermsPanel.cs`): on the left the source and target languages (with a swap button), a
  search box with the search type, and the list; on the right the selected entry.  The divider between them is
  dragged to resize the list and has a button at its top (a panel icon, also Ctrl+Shift+L) that folds the list away
  so the entry has the whole width, and brings it back; folding it while the list has the focus moves the focus to
  that button.  The entry's toolbar wraps onto a second line when the panel is narrow.  The panel's least width is
  the list's (200), the divider and the entry's (240).  When the panel is narrower than the list's dragged width
  and the entry's least (a narrow window, a high zoom), the list gives way down to its least; the dragged width
  stays saved and comes back when there is room.
  - While nothing has been searched, the list is the source language's whole alphabetical index, virtualised so
    any size scrolls smoothly.  **Searching** (#64): typing searches 300 ms after the last key, on a background
    thread (`TermsPanel.RunSearch`; a search finishing after a later one, or after a return to the index, is dropped by
    a counter); Enter searches at once; Esc or an empty box goes back to the index; Down moves into the list.  At most
    200 hits.  The search type list offers Best match (the default), Exact, Starts with (`SearchMode.Normal`, with
    wildcards), Linguistic, Fuzzy, Full text and Pattern (9.5); a pattern with a mistake leaves the list as it is and
    says where (`Br_PatternError`).  The options button beside it (`I.Options`) opens a menu: Search in the source
    language or every language (`SearchQuery.IndexIds`), and Match accents.  Each row draws the term with the
    matched parts marked (`HitText`: semi-bold, `OnHighlight` on `Highlight`) and beside it how it matched: the tier for Best match
    and Linguistic ("exact", "word form", "starts with", "words", "contains", "similar 86%"), the score for Fuzzy, the
    field for Full text, then the language when every language is searched and the termbase across termbases;
    screen readers hear the term and that (`ListItem.ToString`).
  - The entry is drawn by `Ui/EntryRenderer.cs`, Vocabula's own rendering (not the termbase's layouts): entry
    number and class, entry fields, then each language (source first with a teal bar, target next with a copper
    bar, the rest in entry order) with its fields and terms, and each term with its fields.  Sub-fields are
    indented; right-to-left languages are set right to left.  History shows when the History switch is on.
    Stored images are shown at their pixel size up to 360 wide.  Cross-references are links: `Ulink` opens
    the browser (http, https and mailto only), `Clink` goes to that entry number, `Tlink` ("Index:term" or a term)
    goes to the entry with that term.  The text can be selected and copied.
  - **Entry view layout** (#31, `Ui/EntryView.cs`, `Ui/EntryLayout.cs`): the entry toolbar has a View list and a
    Layout button (a menu); Settings › Entry view (4.2) has the same choices.  Each choice shows at once and is
    remembered.
    - **View**: Terms only (each language with its terms), Terms and term fields (the fields on terms too), Full
      entry (everything: entry, language and term fields).  History shows wherever its level is shown.
    - **Entry fields** (Layout menu, only with Full entry, the one view that shows them): above the languages (the
      default), below them, beside them, or off.  Beside, they are a column of their own on the interface's trailing
      side (the right; the left in Arabic and Hebrew), scrolling on its own, so the languages start at the top; the
      gap between the columns is dragged to resize it (`EntryFieldsWidth`, at least 200, and the languages keep at
      least 320).  Off leaves one folded line, "Entry fields", which opens them for the entry shown until another
      is shown.
    - **Source and target side by side**: the two in columns (source on the interface's leading side), the other
      languages stacked below them.  **Source and target languages only** leaves the others out (all are shown if
      the entry has neither).  **Compact spacing**: less space between the parts and smaller terms.
    - **Narrow**: below 520 of width for the languages, side by side goes back to stacked; below 560 for the whole
      entry, entry fields beside go below.  Widths are in zoomed units, so a high zoom gives way the same as a
      narrow panel.
    - **Folding**: the entry fields, each language and the fields of each term have a heading (`FoldHeading`): a
      chevron and the section's name, a button that folds the section to one line and opens it again (click, Enter
      or Space).  A folded section's line says how many fields or terms it holds.  The chevron after a term folds
      the fields of every term in that language.  What is folded is remembered by kind and language name, not by
      entry (`EntryFolded`: "Entry", "Language:English", "TermFields:English"), so it stays folded for the next
      entry; the view is drawn again where it was, with the focus kept on the heading.
  - Back and Forward (Alt+Left, Alt+Right) move between the entries viewed; Ctrl+F goes to the search box.
  - The languages, search type and options, history switch, list width, whether the list is folded away and the
    entry view's layout are remembered.  The search type is kept as `SearchMode`, a new name in #64 so that everyone
    starts on Best match once; the old `BrowseMode` is passed over.
  - **Editing** (`Ui/EntryEditor.cs`): New (Ctrl+N), Edit (F2), Duplicate and Delete (Del in the list, after a
    question) in the entry toolbar, for termbases not opened read-only.  The editor shows the entry laid out like
    the view, with a control per field type: picklist a drop-down of its values (a stored value not in the list is
    kept and offered), date a date picker, yes/no a check box, number and text a box.  Fields with cross-references
    and multimedia fields have their own controls (below).  Each level offers Add field with
    the fields its structure allows (those that may occur once only while absent); languages and terms can be added
    and removed.  A new entry starts with the source and target languages, an empty term in each and the mandatory
    fields.  The list and toolbar are locked while editing.  Save (Ctrl+S) checks the entry first (9.6) and lists
    the problems; Cancel (Esc) asks before throwing changes away, and so does closing the window.  After a save the
    list is refreshed and the entry selected.  With an input model chosen (#65, below), new entries, added languages
    and added terms also start with the model's fields at that place, filled with its values (`EntryEditor.StartFields`),
    Add field fills a model field with its value, the model's required fields count as mandatory at Save
    (`TermbaseInputModel.Require`), and a read-only field with a value is shown disabled, with no remove button and a
    tooltip and help text saying why.  The user name for history is set in Settings › General (4.2),
    Windows' user name by default.
  - **Multimedia fields** show a thumbnail of an image and a Choose file button (files up to 20 MB); the file is
    stored when the entry is saved.
  - **Cross-references**: a text field lists its links under the box ("text → target", removable).  Add link
    takes the text selected in the box and asks for a term of this termbase (language and term, checked to exist;
    written `Tlink="Index:term"`) or a web address (`Ulink`, http, https or mailto).  Links are placed on the
    first occurrence of their text after the previous link; a link whose text has been retyped away is shown in
    the warning colour and kept until its text is back, but not saved without it.
  - **Changes by other programs**: the editor keeps the entry's stored text from when editing began.  If another
    program changed it meanwhile, Save asks before writing over it; if it was deleted, Save offers to add it as a
    new entry.
  - **Layout in the editor** (#31): the entry fields and each language fold as in the view, sharing what the view
    has folded.  The entry fields go above, below or beside the languages as chosen for the view (beside going below
    when the editor is narrower than 560); off, they start folded above the languages and open for that edit, since
    fields being edited can't be hidden.  The view, side by side, source and target only and compact spacing apply
    to the view only: the editor always shows the whole entry.  A new entry's first empty term to fill in is looked
    for in the languages not folded.
  - **Filters** (#53, `Ui/FilterWindow.cs`, 9.12): a Filter list under the search box offers All entries and the
    termbase's filters (those without conditions vocabula can read listed but not chosen, with a tooltip saying so),
    with New (plus) and Edit (pencil) beside it for a termbase not opened read-only.  The filter chosen narrows the
    alphabetical list (`TermList.Only`) and searches (`SearchQuery.Entries`), and the line above the list names it; its
    Source and Target are the languages chosen in the panel, and it is evaluated again when they change and after
    every write.  It is remembered per termbase for the session.  Not offered for "All open termbases".  The Filter
    window: name, description, and the conditions as sentences, one per condition, from the phrases `Filter_RowFirst`
    ("Entries where {subject} {language} {operator} {value}") and `Filter_Row` ("{join} …"), with `Filter_RowBetween`
    for two values; the subject is a term, the first term, a field (with its place when the definition puts it at more
    than one), created or changed on or by, or the entry number; the operators follow the subject's type (6.1);
    picklist values in a list; the language only where it applies; a remove button per condition and Add a condition.
    A moment after each change it counts the matching entries on a background thread.  Save filter writes it
    (`SaveFilter`; a name in use is refused with the message); Delete filter asks first.  `--filter edit|list` shows
    the window with an example, or chooses the first filter, for check pictures and the accessibility report.
  - **Input models** (#65, `Ui/InputModelWindow.cs`, 9.13): an Input model list under the Filter list offers No input
    model and the termbase's input models, with New (plus) and Edit (pencil) beside it for a termbase not opened
    read-only; not offered for "All open termbases".  The model chosen is remembered per termbase for the session and
    read afresh when an edit starts (it may have followed a definition change); it applies to New and to editing.  The
    Input model window: name, description, and the fields the definition places on the entry, each language and each
    term, under those headings (named groups); per field a tick (New entries start with it), the starting value (a list
    with "(none)" for a picklist, a date picker, a Yes box, or a text box; none for multimedia), Required (ticked and
    unavailable when the definition makes it mandatory) and Read-only.  Save input model needs a name and a field
    ticked; a name in use is refused with the message; Delete input model asks first.  `--input-model edit|new` shows
    the window with an example model, or a new entry started from it, for check pictures and the accessibility report.
  - **Batch changes** (#51, `Ui/BatchWindow.cs`, 9.10): Batch… in the entry toolbar (and a shortcut-table command, no
    default key), Change this everywhere… on a term's or field value's right-click menu in the entry view (with Copy),
    and Del with several entries selected in the list (the list allows Ctrl and Shift selection) open the Batch
    window, for the termbase chosen (not "All open termbases", not while editing, not read-only).
    - **One sentence**: "In [entries], [verb] [terms or field] [place] [language] where it [match] [text] to [value]."
      Each verb has its own phrase (`Batch_Sentence…`), a whole translated sentence with named places (`{scope}`,
      `{verb}`…) where the choices go, so word order follows the language; choices it doesn't need are left out (the
      place only for a field placed at more than one level, the language only for terms and fields on languages or
      terms, the text for "has any value").  Entries: the current search's hits (every hit, the search run again
      without its 200 cap), the selected entries, or every entry, each with its count.  Verbs: change, set, add,
      remove, delete (all of the entries, or those where a value matches).  Matching: has any value, contains, is
      exactly, starts with, matches the wildcard, matches the pattern; Match case; a pattern's problem shows under the
      sentence with its position, and hints explain `$1` and wildcards.  Picklist fields offer their values in lists.
    - **Live preview**: a moment after each change, on a background thread with a progress bar (cancelled by the next
      change): the count that will change and stay, and the first 200 entries with each change, before struck through
      and after (screen readers hear "Status: Approved to Preferred"); entries left out with the reason (an error the
      change brings in, using the editor's problem wording, or a pattern that ran too long).
    - **Running**: the button names what it does ("Change 340 entries"); deleting asks first; a progress bar and
      Cancel; on success the window closes and the status bar says what was done, with **Undo** (`MainWindow.OfferUndo`),
      offered until the termbase is written again (its `Written` event).  Undo runs `UndoBatch` and says what it put
      back, or why it couldn't.
    - `--batch change|pattern|delete` shows the window with an example sentence and its preview, for check pictures and
      the accessibility report (8).
  - **All open termbases**: with more than one termbase open, the Termbases panel has "All open termbases".  Its
    languages are every language name any termbase has, defaulting to those most of them share.  The list waits
    for a search, which runs in each termbase with an index for the source language (same name, or else the same
    language by code: EN-GB meets EN-US; searching every language, any termbase) and, with a target, only in those
    that have it.  Hits are merged as one termbase orders them (`SearchRanking`, 9.5), up to 200, each labelled with
    its termbase, and the entry view names the termbase.  Every search type works across termbases.  Edit, Duplicate and Delete act on the entry shown, in its own termbase; New needs one termbase.
  - Source and target can't be the same language: the target falls back to none.
- **New termbase and Termbase definition** (`Ui/TermbaseDefinitionWindow.cs`, `Ui/TermbaseTemplates.cs`, #50): one
  window for both, with no pages to step through; on the left the definition, on the right a preview.
  - **Start from** (new termbase only): cards for Empty (the person's own language, from Windows' regional settings,
    and no fields), Bilingual glossary (Subject and Note for each entry, Status for each term), Multilingual
    termbase (Subject, Note and Image for each entry; Definition and Source for each language; Status, Part of speech,
    Context and Note for each term), Load a definition (an `.xdt` chosen with the file dialog, `Xdt.Read`, 9.15; its
    name, description and copyright used while the person hasn't typed their own; a file that can't be read is said and
    the card goes back) and, with a termbase open, Copy a termbase (its definition).  The templates are
    vocabula's own, with field names and picklist values in the interface language, since they become the
    termbase's own names.  Choosing another card after changes asks first; the name, description, copyright and
    file stay.
  - **Name and file**: name, description, copyright and, for a new termbase, the file (in Documents, named after the
    termbase until the person types or browses to another).
  - **Languages**: chips with each language's name and code; a type-ahead box lists every language Windows knows
    (9.3) by name, English name, native name or code, languages on their own first, and Enter or a click adds one.
    A language is named by its English name, as termbases usually are.  A chip's pencil opens it to change its name
    and code (Enter or Change applies, Esc cancels); its cross removes it.  For a language with terms both say how
    many terms follow or go when the definition is saved (#57).
  - **Fields**, grouped by where they go: Entry, Each language, Each term.  Add field at a level offers a new field
    or one the termbase already has elsewhere (type and values are then shared, and its details say where else it
    is).  A field's line shows its name, type, required, can repeat, sub-fields and the entries using it; it opens
    to its details: name, type, picklist values (added, reordered, removed), Required, Can repeat (unavailable for a
    yes/no field, which occurs once, as in MultiTerm; #12), Keep its history,
    description and sub-fields (one level deep).  Fields move up and down, to another level (Move to, or dragged by
    their handle onto a level or before another field) and are removed with their buttons.  For an open termbase,
    what entries use can be renamed and removed (#57, 9.4): a used field's name can be changed (its hint says how
    many entries follow) and it can be removed, everywhere or from one level; a picklist value can be renamed in
    place (its pencil, Enter keeps, Esc doesn't), and removing one entries use opens a menu of what they get
    instead: another value of the list, or none (the field goes from them).  A used field keeps its type, and can't
    be moved from where entries use it.
  - **Changes to entries** (open termbase only, #57): the window remembers each language, field and value as it
    was when it opened, by the object it is now, and from that makes a `DefinitionChanges` (9.4).  While it isn't
    empty a section below the fields lists, a moment after each change, what saving will do with the entries it
    touches (`PreviewDefinition`), such as "Remove the field Note: 120 entries lose it".  Save asks first with the
    same lines (Yes or No, No the default).
  - **Preview**: Entry, a sample entry drawn by the entry renderer as entries will be (a term in each language and
    every field with a value of its type), or Editor, the real editor on a scratch termbase made from the
    definition again after each change (in the temporary folder, removed with the window).  It follows changes a
    moment after they are made.
  - **Create** or **Save** is enabled as soon as the definition is complete (`DefinitionCheck`, 9.2) and, for a new
    termbase, the file is a `.ttb` that doesn't exist; otherwise the first problem shows beside it.  For an open
    termbase the note says to close it in other programs first, since they keep its definition while it is open.
    Create makes the file (`TtbTermbase.Create`) and opens it; Save changes the definition and the entries in one
    transaction (`UpdateDefinition` with the changes and the user name from Settings; an `.sdltb`'s working copy then
    has unsaved changes) and the panels draw it again.  A
    refusal is shown and the window stays open.  Closing with changes asks first.  Not while an entry is being
    edited: the editor works from the definition as it is.
  - Opened from the Termbases panel's header, Ctrl+Shift+N and Menu › New termbase…; Termbase definition… from a
    row's right-click and the Termbase details panel.  F1 opens its help page.
- **Duplicates** (`Ui/Views/DuplicatesPanel.cs`, #52, #93, 9.11): a check panel (4.1) beside the Terms panel for one
  termbase, not for a read-only one.  One line says what counts as the same ("Entries that share a term [in any
  language] [ignoring case]"; exactly, ignoring case, or ignoring case and accents), and the search runs on opening
  and on each change, on a background thread with progress.  The groups follow ("printer, English, 3 entries", named
  so for screen readers), each with its entries (Entry N, which shows it in the Terms panel through
  `TermsPanel.ShowEntry`, and a bin that deletes it after asking, with Undo in the status bar) and **Merge these
  entries…**.  Choosing a group shows its first entry; **Next** and **Previous** step through the groups not done.
  The merge shows the differences to choose between (radio buttons per value, "Approved (entry 12)", each group named
  with its field) above the merged entry, drawn by the entry renderer with the shared term marked (`Highlight`), again
  after each choice and checked with `EntryValidator`; **Merge into entry N** saves it and offers Undo
  (`TermsPanel.OfferUndo`, shared with batch changes), and Back returns to the groups.  On `TtbTermbase.Written`
  (after 600 ms, several writes giving one search) the groups are found again with the same choices:
  `DuplicateGroup.FoundIn` (the same language, the same term ignoring case and accents, a shared entry) keeps a
  group's row with its entries as they now are, or ticks it as resolved and greys it.  A group can be ticked by hand,
  and a hand tick stays.  A merge being chosen stays on show.  Ticks last until the search runs again or the panel is
  removed.  `--duplicates groups|merge` pictures the main window with the panel for check pictures and the
  accessibility report.
- **Ready for AI translation** (`Ui/Views/ReadinessPanel.cs`, #62, #91, 9.20): a check panel (4.1) beside the Terms
  panel for one termbase; read-only termbases too, with changing switched off.  Ready for AI translation… in the
  Termbase details panel and a row's right-click.  The check runs on opening, on Check again and on choosing a filter's
  entries (when the termbase has filters), on a background thread with progress.  A line counts the findings and says
  which fields were read as status, definition and subject.  A list of the kinds found with how many are still to do
  (`Rdy_<kind>Title`); for the chosen kind, what it means and what to do (`Rdy_<kind>Help`), and its findings
  (`Rdy_<kind>`: {0} the language, {1} the term, {2} the value, {3} how many entries), each with a tick box and up to
  six entry numbers that show the entry in the Terms panel; choosing a finding shows its first entry.  **Next** and
  **Previous** step through the findings not done, across kinds.  On `TtbTermbase.Written` (after 600 ms, several
  writes giving one check) the findings' entries are checked again and `ReadinessFinding.StillIn` decides each (the
  same kind and language, a shared entry or none for the termbase as a whole, and the same term except for variants):
  one no longer found is ticked and greyed, one found again is opened again, and one ticked by hand stays ticked.  A
  line says how many are done.  Ticks last until the check runs again or the panel is removed.  The batch changes a kind offers
  (`BatchesFor`, #78) open the Batch window on their entries (`TermsPanel.OpenBatchFor` with a `BatchStart`, scope
  "selected"): Terms without a status, **Change these N entries…** adding the status field where it is missing; a
  status not in the list or not recognised, **Change "value" in N entries…** for each value, changing the status field
  where it is exactly that value.  Variants, missing definitions, a term in several entries and inflected forms need a
  decision for each entry, so they offer no batch change, only their entries.  After a change the findings it fixed
  are ticked and the status bar offers Undo.  Findings about the termbase as a
  whole offer Termbase definition….  `--readiness` pictures the main window with the panel for check pictures and
  reports.
- **Translation check** (`Ui/Views/TranslationCheckPanel.cs`, #63, #93, 9.21): a check panel (4.1) beside the Terms
  panel for one termbase.  Translation check… in the Termbase details panel and a row's right-click.  First the
  settings: the connected servers' tools that take a text (`McpTranslation.TakesText`, ordered by `Rank`), refilled
  when the hub changes, with a line when none is connected; which parameters take the text and the languages (guessed by
  `McpTranslation.Guess`, (none) for a language); the code form; the source language and target languages (check
  boxes, the Terms panel's target ticked); 20, 50, 100 or all entries (at random, a seed per Prepare); a filter's entries.
  **Prepare** builds the items on a background thread and shows what will be sent: terms, calls and characters, the
  server and tool, the note that calls may count against the service's limits or credits, and the first call's
  arguments as JSON, in place of the settings, with **Change settings** to go back.  **Send** makes one call per
  target language (`McpTranslation.CheckAsync`) with progress and Cancel; a failed call is reported and the others go
  on.  The results: counts by outcome, a line when the numbers were
  lost, and a row per term and language (forbidden first, then by outcome) with the expected term, the outcome
  (`Tc_Outcome<outcome>`; Brand, Ink or Warning), forbidden terms found (Danger), the translated line, the entry to
  show in the Terms panel and a tick box.  Choosing a row shows its entry; **Next** and **Previous** step through the
  problems (a forbidden term, or no preferred term) not ticked.  Rows are ticked by hand only: whether a change worked
  means calling the service again.  The hub is the Assistant's (`TermbasesWorkspace.McpHub`, given by the main
  window), so the servers connect when first needed.  `--translation-check` pictures the main window with the panel
  for check pictures.
- **Glossary document** (`Ui/GlossaryWindow.cs`, #18, 9.22): a window beside the main window for one termbase;
  Glossary document… in the Termbase details panel and a row's right-click.  The choices on the left in sections
  (Layout, Cover page, Content, Arrangement, Formatting), the preview on the right: a `FlowDocument` drawn from the same
  `GlossaryContent` (the first 30 entries) with the layout's font, sizes, colour and arrangement, again 400 ms after a
  change, on a background thread (the filter read on the interface thread first).  Layouts are kept by name in
  `AppSettings.Glossary` (`GlossarySettings`: the layouts, the one used last, Open after saving); Save layout replaces
  one of the same name.  The fields offered are the definition's placements (each field at each level of the entry
  structure), each with its label.  A new layout has the termbase's name as its title and its definition field shown.
  Save .docx… writes it (`GlossaryDocx.Write`) off the interface thread and opens it.  The document's words (Contents,
  Page {0}, Prepared for {0}, Prepared by {0}, Version {0}, the forbidden mark) are interface strings (`Gls_Word*`).
  `--glossary` shows it with its preview for check pictures.
- **Change history** (`Ui/HistoryWindow.cs`, #20, 9.23): a window beside the main window, for a termbase (Change
  history… in the Termbase details panel and a row's right-click, for termbases that record) or one entry (Changes in
  the Terms panel's entry toolbar).  The termbase's has filters (From and To `DatePicker`s, Person from
  `HistoryUsers`, Language and Field from the definition, Changed in another program for `OutsideOnly`), each applied as
  it changes.  Group by (None, Day, Week, Month, Year; `AppSettings.HistoryGroup`, Day to begin with) puts headings in
  the list by `HistoryGroups.Start` (the week from the region's first day): Today, Yesterday or the day (`D`), This week
  or Week of the first day, the month (`Y`), the year, each with its count.  The newest group is open and the others
  folded; a heading folds and opens by click, Enter, Space, Left and Right (mirrored right to left), its automation name
  saying open or folded, and the states are kept while the list is filled again.  The list on the left (the newest
  5,000), newest first: the kind (added in the brand colour, deleted in the danger colour) and where it was done, the
  entry (termbase only), who and when, and a line in the warning colour with the warning icon when another program
  changed or deleted the entry after it (`HistoryRecord.Outside`).  An empty Before or After cell says (new) or
  (removed) in the muted colour.  On the right the chosen change: a grid of Where, Before and After from
  `EntryDiff` over its versions, a note when another program changed the entry in between (with the user and date of the
  entry-level modification in the version after it, when that isn't this change's own), Restore as before (asks, then
  `RestoreEntry` off the interface thread and the Terms panel refreshed) and Show in Terms panel (shows the entry and
  activates the main window).  The window is placed over the main window and then made a window of its own (no owner,
  a taskbar button), so the main window can come in front of it; it closes with vocabula.  Export… writes the list
  through `TableExport`, a row per difference.  `--history termbase|entry` shows it for check pictures.
- **Import…** (`Ui/ImportWindow.cs`, #81): beside the main window, not while an entry is being edited.  The file (typed
  or chosen, `.xml`); the entries in it added as new (the default, since another termbase's numbers mean nothing here),
  matched on entry number, or matched on a term in a chosen language; for those that match, Merge, Overwrite or Leave
  it as it is, and for those that don't, Add or Leave it out (both disabled when adding as new).  The file is compared
  (`TermbaseImport.Compare`, 9.15) on a background thread when it or the matching changes, the count read so far in the
  summary; the summary (a polite live region) says how many entries are new, changed and the same, and notes, in the
  warning colour where something is lost, ambiguous matches, entries only in the termbase, entries with no terms here,
  languages and fields left out with their entry counts ("French (entries: 12)"), and multimedia files not found.
  Import is offered when the choices would write something; it runs `ApplyImport` with progress, Close becomes Stop,
  and closing the window stops it.  Done, the window closes and the status bar offers Undo with the counts; an entry
  changed since the comparison says so and compares again.  `--import <file>` shows it for check pictures.
  For a spreadsheet (#82, 9.16) a Columns section comes after the file: a row per column (its header, up to three
  values from it, and a list of where it goes: left out, entry number, terms in each language, each field where the
  definition places it, per language for language and term fields, sub-fields, the four history columns), starting from
  the mapping kept for files with the same headers (`AppSettings.SheetMappings`, lower-case headers in order) or
  `Spreadsheet.Guess`; a column whose language or field the termbase lacks is listed as "(not in this termbase; left
  out)".  A change is kept and compares again from the table already read.  The separator between synonyms and values
  in a cell (`AppSettings.SheetSeparator`, `|`) is below it.  The file box, the Columns section and the separator are
  `Ui/ExchangeFile.cs`, shared with Update from file.
- **Update from file…** (`Ui/UpdateWindow.cs`, #15, 9.17): beside the main window, not while an entry is being edited,
  not for a termbase opened read-only.  The file and, for a spreadsheet, its columns and separator as in Import.
  Entries are matched by entry number, then by a term in a chosen language (to start with, the first language the
  spreadsheet has terms in; choosing one keeps it).  The file is compared on a background thread when it, a column or
  the language changes; the summary (a polite live region) gives the entries in the file and how many are changed, new,
  only in the termbase and the same.  Below it, the review: a list with a group each for Changed, New, Only in the
  termbase and Matching more than one entry, each with its count and All and None, and a tick box per entry (all ticked
  but Only in the termbase, whose tick deletes the entry; the ambiguous ones have none and say why).  Beside it, what
  would change in the chosen entry: a line per difference (`EntryDiff`), terms and values removed in the danger colour
  and added in the brand colour, the whole entry for a new one.  Update N asks first when entries would be deleted, runs
  `ApplyUpdate` with progress (Close becomes Stop), then closes and offers Undo in the status bar with the counts; an
  entry changed since the comparison says so and compares again.  `--update <file>` shows it for check pictures.
- **Export…** (`Ui/ExportWindow.cs`, #81, #82): the format (MultiTerm XML, Excel, CSV, tab-separated text; the file's
  extension follows it), the file (beside the termbase, named after it; Documents for a Trados Cloud copy), all entries
  or a filter's (Source and Target as the Terms panel has them), and "Also save the termbase definition (.xdt) beside
  the file" (ticked).  A spreadsheet also takes its languages (ticked, the Terms panel's source and target first), the
  separator, each synonym on a row of its own, the history columns and, for Excel, grouped field columns (ticked).
  Asks before replacing either file; writes on a background thread with Stop; the status bar says how many entries
  (and multimedia files, and where) were exported.  `--export [xml|excel|csv|txt|tbx3basic|tbx3min|tbx3core|tbx2basic|
  tbx2|tbx2002|utx|tmx]` shows it.  The glossary formats (#17, 9.18): TBX v3 (TBX-Basic, TBX-Min, TBX-Core), TBX v2
  (TBX-Basic, default template) and TBX 2002, UTX (the languages, two of them: the first two ticked on choosing it,
  the first the source) and TMX (the languages); the definition is offered for MultiTerm XML and spreadsheets only.
- **Compact…** (`TermbaseActions.Compact`, #52): says the file's size and its free space (one decimal, in MB) and on
  Yes compacts it on a background thread, then says the size before and after; with no free space it says so.
  Refused, with nothing changed, while another program uses the file.  It doesn't end a batch's Undo.
- **Assistant panel**: as in Mycelia, a folding panel (4.1) on the right of whichever workspace is shown.  The top
  bar's Assistant button shows or hides it, and so does its own close button; shown, it folds to a strip like the
  workspace's panels.  At least 300 wide, and never so wide that the workspace's open panels lose their least width;
  dragged by the gap to its left.  Width, shown and folded are remembered.  Ctrl+Shift+A shows it, open, with the
  keyboard in its message box.  Its body is the Assistant pane (12.5).
- **Menu**: what isn't a setting: New termbase… (Ctrl+Shift+N), Panels (4.1, Ctrl+Shift+P), Help (11, F1), Check for updates… (10), About Vocabula,
  Exit.
- **Update notice**: an "Update available" button in the top bar, left of the Assistant button, shown only when a
  check has found a newer version (10).
- **Status bar**: status text on the left (a polite live region for screen readers), the version on the right.  In
  the Termbases workspace, beside the version, the chosen termbase ("Termbase: name", or "All open termbases"; nothing
  when none is open), its place (path, or Trados Cloud › account › name) as the tooltip, so it is known with the
  Termbases panel folded or closed (#78).  It follows `TermbaseSelection.Changed` and the workspace shown.
- **Window placement**: position, size and maximised state are remembered; a position no longer on any monitor is
  ignored.
- **One vocabula per user** (`Core/SingleInstance.cs`, #55): the first start holds a named mutex and listens on a
  named pipe, both named with the user's SID, the pipe taking only the same user.  A later start (a termbase
  double-clicked while vocabula is open) lets the running vocabula take the foreground, sends it the files' full paths
  (a header line, then a path a line) and exits; the running vocabula comes to the front, restored if minimised, and
  opens them as Open does, in the Termbases workspace.  A start that finds the name held but free (a vocabula that let
  go to restart in another language) is the first at once; one held but not listening (a vocabula closing) waits up
  to 5 seconds, then runs anyway.  Screenshot, report, help-export and `--check` runs stand apart.
- **Termbase files** (`Ui/FileTypes.cs`, `Vocabula.iss`, #55): vocabula's file types `Vocabula.Termbase.ttb` and
  `Vocabula.Termbase.sdltb`, per user under `HKCU\Software\Classes` (so no administrator rights, and ahead of a
  registration for all users): named "vocabula termbase", with vocabula's icon (`Vocabula.exe,0`) and an open command
  of `Vocabula.exe "%1"`, offered in Open with for both extensions, and vocabula registered with Windows as an
  application for them (`Software\multifarious\vocabula\Capabilities`, `RegisteredApplications`), so it is listed in
  Default apps.  The installer's tasks "Open .ttb termbases with vocabula" (ticked) and "Open .sdltb termbases with
  vocabula" (unticked) make it the extension's default; an update keeps the choice; uninstalling removes it all.
  Trados Studio registers `.ttb` for all users as "Trados Termbase" with its icon but no open command, which is why
  such files showed Studio's icon and opened nothing.  A choice the person made in Windows ("Always use this app")
  is protected by Windows and can only be changed there.
- **Flags beside languages** (`Ui/LanguageFlag.cs`, #54): a 16 x 12 flag (5.2), or where none fits a small box with
  the language's code (`LanguageFlags.Badge`: AR, EO, ES for ES-419), before each language's name in the entry view's
  and the editor's language headings, the Source and Target lists (each item a `LanguageChoice` drawn by a template,
  so the closed list draws its own copy), the Termbase details languages, and the New termbase and Termbase
  definition window's language chips and type-ahead list.  Which flag is `LanguageFlags` (9.3).  Flags have a thin
  edge in `BorderStrong` so white flags show on light panels, never mirror, and are passed over by screen readers
  (6.4).  Settings › Entry view › Show flags beside languages (on by default, `ShowFlags`) turns them off everywhere
  at once.

### 4.1 Folding panels

`Ui/FoldPanel.cs`, ported from Mycelia's `FoldPanel` and `FoldLayout` with the changes below.

- **A panel** is a card with a 48 px header (icon, title, its own buttons, a close button that removes it (#30),
  and the fold button, an arrow towards the edge it folds to) above its body.  Folded, it is a 36 px strip: the arrow
  pointing back, the icon and the title written downwards, all one button that opens it again.
- **A layout** puts panels side by side with 12 px gaps, which are drag handles between two open panels.  One panel
  fills the space left (the Terms panel); when it is folded the nearest open one does.  The last open panel can't be
  folded.  Too narrow for the open panels at their least widths, the layout folds panels until they fit: those
  folding towards the end first (from the end), then those towards the start, so the details go before the list of
  termbases.
- **Removing and bringing back** (#30): every panel of the Termbases workspace has a close button, hidden on the last
  one on show; removing the only open panel opens another.  Menu › Panels (and Ctrl+Shift+P, which opens that list on
  its own under the menu button) lists Termbases, Terms, Termbase details and Assistant, ticked when on show;
  choosing one removes it or brings it back, open, in its place and at its width, with the focus in it.  The last
  workspace panel on show can't be unticked.  Choosing a Termbases panel from another workspace goes to Termbases
  first.  When the Terms panel is removed, the next panel on show takes the space left.
- **Check panels** (#91, #93): a panel can be transient (`FoldPanel.Transient`): removed when the layout starts, and
  whether it is on show isn't remembered (its width and fold are).  The Termbases workspace's three check panels are
  transient; bringing one removes the other two (`TermbasesWorkspace.BringCheck`), removing one lets its termbase go,
  and closing a termbase removes a check panel on it.  Menu › Panels lists them too, and bringing one back from there
  starts it on the termbase chosen.
- **Remembered** in `settings.json`: widths dragged to (`PanelWidths`), folded panels (`FoldedPanels`) and removed
  panels (`HiddenPanels`), each under "Layout.Panel" (`Termbases.Details`); the Assistant's in `AssistantWidth`,
  `AssistantOpen` and `AssistantFolded`.  Screenshot mode starts with every panel open.
- **Keyboard and screen readers** (#28, #29): each panel is a pane named with its title.  F6 and Shift+F6 move the
  focus to the next or previous panel on show (the Assistant last): into it when open (the Termbases list's chosen
  row, the search box, or the first control), onto its strip when folded.  On the panel with the focus,
  Ctrl+Shift+Minus folds it or opens it again from its strip, and Ctrl+Shift+W closes it (not the last one; for the
  Assistant, hides it) (#30); the fold, strip and close buttons show these keys in their tooltips and give them to
  screen readers as accelerator keys.  The strip and every header button are
  ordinary buttons with names ("Show Terms", "Fold Terms away", "Close Termbase details").  Folding a panel that has
  the focus moves the focus to its strip; removing one moves it to the first panel; opening one by its strip moves
  the focus into it.
- **Right to left**: the layout mirrors with the window, panels fold towards the mirrored edges, and the arrows
  mirror with it (`LanguageManager.Direction`).

### 4.2 Settings

`Ui/SettingsWindow.cs`, opened by the cog in the top bar or Ctrl+,: Vocabula's settings as a list of pages on the left
(icon and name, about 200 px) and the chosen page beside it under its title, scrolling when it doesn't fit (#38).  The
window opens at 760 x 560, can be resized down to 620 x 420, and opens on the page used last (`SettingsPage`).  OK
saves every page; Cancel, Esc or closing puts everything back.  Up and Down move through the list and change the page,
Tab goes from the list into the page and then to OK and Cancel, and Ctrl+Tab and Ctrl+Shift+Tab move to the next or previous page from anywhere in the window.
For screen readers the list is named "Settings pages" and each page is a group named with its title.  In Arabic and
Hebrew the list is on the right.  A page is added with one call (`AddPage`: key, title, icon, content).

- **General**: the theme (Match Windows, Light, Dark), which shows at once while chosen so it can be judged, and goes
  back on Cancel; and the name written into the history of entries (Windows' user name by default; an empty box
  keeps the name as it was).  **Termbase files** (#55, 4): for `.ttb` and `.sdltb`, what opens them now as Windows
  reports it (a program; vocabula; a type registered with no program, named; or nothing), and **Use vocabula**, which
  acts at once rather than on OK: it registers the file types as the installer does (so it works without installing)
  and makes vocabula the default; when Windows keeps the person's own choice, it says so and opens Windows' Default
  apps page.  Disabled in screenshot mode.
- **Zoom** (4.3): the level, shown at once and put back on Cancel, and Reset to 100%.
- **Accessibility** (6.4): Follow Windows' text size (on by default), shown at once and put back on Cancel, with the
  text size Windows has now.
- **Entry view** (#31): the View (Terms only, Terms and term fields, Full entry), where the entry fields go (above,
  below, beside, off) and the three layout options, as in the entry toolbar (4).  Below them, under Languages, Show
  flags beside languages (#54).  Kept by OK, which draws the entry, the language lists and the details again.
- **Keyboard shortcuts** (4.4).
- **Updates** (10).
- **Assistant** and **Other programs** (#18): the AI model, its limits and the tools' policies, and the MCP server (12.6).
- **Trados Cloud** (#17): the accounts and Test the connection (13.1).
- Settings that are chosen where they are used stay there: the workspace, panels and their widths (4.1), the
  Browse choices in the Terms panel, and the interface language (the top bar's language button, 6.1).

### 4.3 Zoom

`Ui/Zoom.cs` and the main window (#32).  One zoom level, as one scale (`Zoom.Transform`, a layout transform) shared by
everything it applies to: in the main window, everything between the top bar and the status bar (the workspace and
the Assistant); and the whole of every other Vocabula window (Settings, About, the update window, the link dialog),
whose size also grows with the level when it opens, never beyond the screen (`Zoom.Prepare`).  A change shows at once
in every open window, so Settings' own Zoom page scales Settings as it is chosen.  The main window's top bar and
status bar stay as they are, so the way back is always in reach; menus and tooltips keep their own size.  vocabula's
message box (6.4) follows the zoom like the other windows.

- **Levels**: 50, 67, 75, 80, 90, 100, 110, 125, 150, 175, 200, 250 and 300 %.
- **Keys**: Ctrl+Plus and Ctrl+Minus (main keyboard or number pad) step in and out, Ctrl+0 goes back to 100 %, and
  Ctrl with the mouse wheel over the zoomed area steps too.  Ctrl+Shift+Minus is still the panel fold (4.1).  The keys
  and wheel work in every Vocabula window (`Zoom.Prepare`): in Settings they choose the level on its Zoom page, kept by
  OK and put back by Cancel; elsewhere they save it at once, as in the main window (`Zoom.Change`).
- **Feedback**: the status bar says "Zoom 125 %", which screen readers read out (it is a polite live region).
- **Settings › Zoom** (4.2) chooses the level from a list, with Reset to 100%.
- **Remembered**: `Zoom` in `settings.json`; a value off the list goes to the nearest level.
- **Fitting**: panels and toolbars are measured in zoomed units, so at a high zoom the layout folds panels to fit
  (4.1), toolbars wrap and the terms list narrows (4); checked at 200 % in a 1280 x 800 window, in English and Arabic.
- **Windows' text size** (6.4) multiplies into the same scale unless Settings › Accessibility turns it off: 125 %
  text at a zoom of 120 % draws at 150 %.  The level shown, chosen and saved is the person's own, without it.
- `--zoom 200` sets the zoom for one run, not saved (8).
- The three keys can be changed (4.4); the Zoom page's note names the keys in use.

### 4.4 Keyboard shortcuts

`Ui/ShortcutTable.cs`, `Ui/Shortcuts.cs` and Settings › Keyboard shortcuts (#39).

- **One table**: every command with a shortcut has an id, a name (a resource key), where it works and a default.
  Every place that handles a key asks the table (`Shortcuts.Matches`, or `Shortcuts.Run` in a scope's KeyDown
  handler, after the focused control has had the key); none is written in code.  The table holds no interface text,
  so the tests compile it in.  Number-pad Plus, Minus and digits count as the main keyboard's.
- **Scopes**: Everywhere (the main window, and the zoom keys in every window), the Termbases workspace, the terms list
  and the entry editor.  Everywhere overlaps every scope, and the workspace overlaps the list and the editor; the
  list and the editor are never active together.
- **Defaults**:

  | Command | Default | Where |
  |---|---|---|
  | Open help | F1 | Everywhere |
  | Open Settings | Ctrl+, | Everywhere |
  | Show the Panels list | Ctrl+Shift+P | Everywhere |
  | Next panel, previous panel | F6, Shift+F6 | Everywhere |
  | Fold or open the panel, close the panel | Ctrl+Shift+Minus, Ctrl+Shift+W | Everywhere |
  | Zoom in, zoom out, zoom to 100% | Ctrl+Plus, Ctrl+Minus, Ctrl+0 | Everywhere |
  | Show the Assistant | Ctrl+Shift+A | Everywhere |
  | Open a termbase | Ctrl+O | Termbases workspace |
  | Search the terms | Ctrl+F | Termbases workspace |
  | New entry, edit the entry | Ctrl+N, F2 | Termbases workspace |
  | Back, forward | Alt+Left, Alt+Right | Termbases workspace |
  | Fold the terms list away or bring it back | Ctrl+Shift+L | Termbases workspace |
  | View: terms only, terms and term fields, full entry; show or hide history | none | Termbases workspace |
  | Batch changes | none | Termbases workspace |
  | Delete the entry | Del | Terms list |
  | Save the entry, leave without saving | Ctrl+S, Esc | Entry editor |
  | Back in help, forward in help | Alt+Left, Alt+Right | Help window |

- **Fixed keys**, which can't be given to a command: Tab, Enter, Esc, Space, the Windows and menu keys, F10, Alt+F4
  and Print Screen; arrows, Home, End, Page Up and Down and Backspace except with Alt; Ctrl+A, C, V, X, Y and Z; Ctrl
  or Shift with Del or Ins.  A letter, digit or punctuation key needs Ctrl or Alt, so typing is never taken; F-keys,
  Del and Ins may stand alone.  The search box's Enter, Esc and Down and Settings' Ctrl+Tab are not commands.  Esc
  for leaving the editor is a default that can't be recorded, so only Reset gives it back.
- **Shown where they work**: tooltips ("New entry (Ctrl+N)"), the Panels menu item, the Zoom page's note and screen
  readers' accelerator keys come from the table (`Shortcuts.Show`) and follow a change at once.  Keys are named in
  the interface language: Strg and Umschalt in German, Entf for Del, the arrows' names; punctuation as the keyboard
  layout in use types it.
- **Settings › Keyboard shortcuts**: a search box (by name or keys), Reset all, and the commands grouped by where they
  work, each a named group for screen readers.  Each command shows its shortcut, with Change, Reset and Remove (named
  "Change the shortcut for New entry" and so on).  Change records: every key goes to it (the zoom keys and Ctrl+Tab
  wait), the row says "Press keys…", and a polite live region says what to press and what came of it.  Ctrl, Shift
  and Alt alone wait for the key; Esc or Tab stop; a fixed key or a typing key without Ctrl or Alt is refused, saying
  why, and recording goes on.  A shortcut another command uses where this one works asks (vocabula's message box)
  whether to swap: Yes gives the other command this one's old shortcut, No changes nothing.  Reset also asks when the
  default is taken.  OK applies everything without a restart; Cancel puts it back.
- **Remembered**: only the changes, as `Shortcuts` in `settings.json` (command id to "Ctrl+Shift+L", "" for none);
  unknown ids and unreadable keys are passed over.
- **Help** (11): "Open help" (F1) works everywhere; the help window's Back and Forward (Alt+Left, Alt+Right) are a
  scope of their own, overlapping only Everywhere.
- **Extract workspace** (4.5): Run (F5), Accept (Alt+A), Reject (Alt+R), Edit (F2), Merge (Ctrl+M), Filter (Ctrl+F),
  and Ask the AI model, Draft definitions and Add accepted to termbase without a default; a scope of its own,
  overlapping only Everywhere.
- Later commands join the table when they are built.

### 4.5 The Extract workspace (`Ui/Views/Extract*.cs`, `Ai/Extraction/ExtractionSession.cs`, #16)

Three folding panels (4.1) under the layout key `Extract`, like the Termbases workspace's; Menu › Panels lists them
while the workspace is on show, F6 moves through them, and F1 opens the `extract` help page.  One
`ExtractionSession` (no WPF, so the tests drive it) holds the sources, languages, termbase, the last run's rows and
the model with its cost; results are kept in an extraction file (#49, below).

- **Sources** (`ExtractSourcesPanel`, #29): three numbered steps (`Expander`s with a number badge), each open or
  folded as left (`ExtractOptions.SourcesOpen`, `LanguagesOpen`, `OptionsOpen`; Options folded at first), and folded
  showing a one-line summary: the sources' names (or none yet); the languages and termbase ("en-GB → fr-FR ·
  Extraction Test", or what is still to choose); "Statistics only" or "Statistics and AI model".  A step that needs
  something opens itself when the panel is made and when the sources change: Sources with none, otherwise Languages
  with no source language, or no termbase unless None was chosen here.  Below the steps, outside the scrolling, a
  footer with the estimate, Run, the progress, the cost and a Trados Cloud download's progress when the Assistant
  started it; each line is collapsed while empty.
- **The extraction** (#49), above the steps: its name (the file's, or New extraction, the path as a tooltip) with New
  (Ctrl+N), Open (Ctrl+O: a menu of the eight extractions opened or saved last, `ExtractOptions.Recent`, then Choose a
  file…; the file dialog straight away without any) and Save as (Ctrl+S); the three are Extract's shortcuts.  New and
  Open ask first when the extraction isn't in a file of its own and has candidates (`Exn_LetGoAsk`).  Below, in the
  warning colour, the sources opening didn't find (their saved segments stay; a Trados Cloud project is always added
  again) and those changed since the save.  `ExtractWorkspace.Changed` starts a two-second timer at each change (a
  run's end, a review change through `RefreshCount`, the list rebuilt, the estimate after a source or language
  change); when it fires, `SaveNow` writes the extraction to its file, or to `ExtractionProject.AutosavePath`
  (`%LocalAppData%\Vocabula\Extract\autosave.vextract`), off the interface thread, a failure logged and said once in
  the status bar, and `ExtractOptions.Current` names the file (empty for the autosave).  The first time the workspace
  is shown, that file or the autosave is opened (`RestoreOnce`); not with `AppSettings.ReadOnly` (check pictures).
  An opened extraction's languages stay in the lists while it has candidates, though its sources are missing.
  `--extract-open <file>` opens one for check pictures.
- **1 Sources**: the sources chosen, each with its kind (Studio project, Studio package, SDLXLIFF, TMX, document,
  Trados Cloud project) and languages and a remove button
  (`ExtractionSource.Open`: a TMX's languages are both its source and target choices; a document has none), and
  **Add sources…**, which opens `ExtractSourcesWindow`: one tab each (`ToggleChip` radio buttons; the last kept in
  `ExtractOptions.AddTab`) for Trados Studio projects from `StudioProjects.Installed()` (projects that are there,
  read when the panel is made), with a search box and tick boxes; Trados Cloud projects (13.5); files and folders:
  Add files (the file dialog, every kind 9.14 reads) and Add folder (`OpenFolderDialog`, then `StudioProjects.Scan`)
  put them in a list on the tab, each with a remove button.  Ticks and the list stay while switching tabs; Add counts
  what is chosen on all three ("Add 3"), adds the Studio projects and files (`AddPaths`, which skips sources already
  there and reports those that can't be read), then downloads the Trados Cloud projects with Stop on the button and
  the progress above it, and closes.  Stop keeps the window open with the projects not yet added still ticked;
  closing it during a download stops the download first.
- **2 Languages and termbase**: the source language comes from the sources, and for documents the termbase's languages too; the target defaults to a
  bilingual source's first, None (one language) once chosen.  The termbase is an open one or None; it starts as the
  Termbases workspace's chosen termbase (the first open one with All open termbases), unless None was chosen here
  (`ExtractWorkspace.CurrentTermbase`, set by the main window).  With None, a box under the list says a termbase is
  needed (a document's language comes from it) and offers **Open termbase…** (the Termbases workspace's file dialog)
  and **New termbase…** (the New termbase window starting with the sources' languages,
  `ExtractionSession.LanguagesForNewTermbase` and `TermbaseDefinitionWindow.UseLanguages`, which the Empty, Glossary
  and Multilingual cards keep); the termbase opened or made is then chosen.  Run stays unavailable while there is no
  source language.  Its indexes are matched by code, then by language (`IndexFor`).  The Trados Studio projects list
  leaves out the Trados Cloud projects Studio lists while signed in whose files aren't here (#9): an entry of
  `projects.xml` with a `LanguageCloudLocation` whose folder has no language folders (`StudioProjects.ReadList`); the
  Add sources window's Trados Cloud tab reads those through the API.  The sources are read before Run is offered, with
  or without a model: when nothing is read in the source language, the estimate's line says so and Run stays
  unavailable.  `RunAsync` also stops after reading when there are no segments, so nothing goes to the model.
- **3 Options** (`ExtractOptions` in `settings.json` under `Extract`), in two groups: Candidates (fewest occurrences,
  most words, stop words, the segments that count) and AI model (the three model steps, segments the model reads (1,000) and
  terms sent for translations and base forms (200)); without a model ready (`AssistantSettings.HasKey` and a model)
  the model options are off and a note at the top of the group leads to Settings › Assistant.  Stop words (#47) is a
  line with the source language's count and how many are the person's, and Stop words…, which opens
  `ExtractStopWordsWindow`: the list with Find, each word marked built-in (or found in the sources, for a language
  with no list), yours or taken out (struck through); Take out (a built-in word is marked, one of yours goes), Put
  back, Restore the built-in list (asks), and Add (several at once).  OK keeps the words
  (`ExtractionSession.SetStopWords`: what isn't in the baseline as added, what the baseline has and was taken out as
  removed, in `ExtractOptions.StopWords` by two-letter code) and takes out of the list the candidates not yet reviewed
  that start or end with a stop word now (`RemoveStopWordRows`).  `--extract-stop-words` with `--extract` shows the
  window for check pictures.
- **Translation memory matches** (`ExtractMemoryWindow`, #64, 9.14): Look up in a translation memory… in the Candidates
  panel, for the rows chosen or every row without a translation that isn't rejected; it needs a target language (for
  document sources, the termbase's other languages are offered as targets, none chosen by default).  The window, modal:
  the connected servers' tools that take a text (`McpMemory.Rank`), the parameters guessed (`McpTranslation.Guess`) and
  the code form, other settings as a JSON object with the tool's required settings still unfilled named under it
  (`McpMemory.Unfilled`), the lowest score (70 by default) and the AI model's step (on when a model is ready and its
  targets step is on).  Prepare shows the plan (`McpMemory.Plan`: candidates, segments, calls, characters, the first
  call's arguments) and the note on limits or credits; Look up sends it with progress and Cancel and closes with the
  outcome, which the panel adds through `ExtractWorkspace.Busy` (`ExtractionSession.AddMemoryMatchesAsync`) and reports
  in the status bar (matches kept and read, calls, candidates translated, answers not read, calls failed).  Context
  lists a row's match segments (Translation memory, the score) with the translation taken marked, and a suggestion from
  them says Translation memory.  The hub is the Assistant's (`ExtractWorkspace.McpHub`).  `--extract-memory` with
  `--extract` shows the window for check pictures.
- **The footer**: the estimate reads the sources in the
  background and shows `EstimateRun` (candidates exactly; targets and base forms by `RoughEstimate` from the
  segments' average length).  Run becomes Stop.  Below it, the progress card (`ExtractProgressCard`, #28), shown
  from the first operation on and kept as a summary until the next: the operation's steps
  (`ExtractionSession.Plan`, set as `RunAsync`, `AskAboutAsync` and `DraftDefinitionsAsync` start; `PlannedRun` and
  `PlannedAsk` give them from the options, in the run's order), each with a mark and its state (`RunProgress`:
  waiting, under way with requests done of all, done, stopped, skipped), a bar under the step under way
  (indeterminate until a model step knows its requests), the time, and for an operation with a model step the
  tokens and the cost since it started (`RunProgress.Follow` takes the model in use; asking about rows reuses the
  run's model, so what it had used before is left out).  The cost is "about X of about Y" against the estimate when
  every step had a price, with a note that it comes from the prices set and isn't the service's bill.  While it runs,
  `RunProgress.ProjectedCost` (#48) scales the estimate by what the requests back cost against what was estimated for
  them (each model step's estimated cost times its share of requests done), from three requests on; a line in the
  warning colour, a polite live region, gives it when it passes the spending limit ("where the AI model stops") or is
  more than a quarter over the estimate.  A model on
  this computer costs nothing; a hosted model with no price says so, with Set prices (Settings › Assistant).  The
  heading names the step under way, or Finished or Stopped, and is a polite live region.  `ExtractWorkspace.Busy` and
  `RunForTool` start and end it (`Begin`, `End`); while the workspace is out of view the status bar shows each step
  (`ExtractionTexts.StageLine`) and then Finished or Stopped, and `StageChanged` passes the step to the Assistant's
  busy line (12.7).
- **The run** (`ExtractionSession.RunAsync`): reading and statistics off the interface thread; the model's candidates;
  known terms marked from the termbase's source index; pairing; the model's targets and base forms for the best
  `ModelTerms`; translations compared with the termbase's target index.  Stop during reading or statistics ends the
  run with nothing; Stop or the spending limit during a model step ends the model's part, and the rest goes on.  A
  run whose estimate is over the limit asks first (`ExtractWorkspace.Busy`).  The statistics use the person's stop
  words for the source language (`StopWordsFor`).
- **Run the AI model** (#47), beside Run after a run, with a model ready and a model step on (`CanRunModel`): the AI
  model steps switched on, on the list as it stands (`RunModelAsync`), for a list made by statistics alone and cleaned
  of stop words.  The sources aren't read again and the review is kept: the model's candidates join the list (new ones
  marked known, paired, and numbered after the others), the list takes the new ranking, then targets and base forms
  for the best `ModelTerms` rows not rejected or added (`EstimateModelRun` for its estimate, in its tooltip and before
  it starts).
- **Candidates** (`ExtractCandidatesPanel`): a `PlainList` with a template of eight columns (review, term,
  translation, occurrences, documents, score, found by, notes; no translation column in a single-language run) and
  headings that sort; a filter, a view (all, not reviewed, accepted, rejected) and Terms in the termbase (known terms
  not translated differently are hidden otherwise).  Accept and Reject mark the chosen rows (again clears) and move
  on; Edit puts boxes in the row (Enter keeps, Esc leaves; a term or target the same as found is not kept as an edit);
  Merge keeps the first in the list's order with the others as synonyms (`ExtractionSession.Merge`); Ask the AI model
  and Draft definitions show the estimate and ask, then run `AskAboutAsync` or `DraftDefinitionsAsync` and report
  each step in the status bar.  Reject as stop words (Alt+Shift+R, #47) rejects the chosen rows, makes their words
  stop words of the source language (`RejectAsStopWords`) and takes out the rows not yet reviewed that start or end
  with one; Stop words… opens the same window as Options.  The notes column shows its whole text as a tooltip.
- **Context** (`ExtractContextPanel`): the term, base form note, merged synonyms, forms with counts, the translations
  (logDice, segments taken, method; the preferred in bold) with Use, unmatched segments, the termbase's entry and its
  translations (in the danger colour when different), the draft definition and where it came from, and at most 60
  segments with the term marked in the source and the translation taken there marked in the target.
- **Adding** (`ExtractAddWindow`, `ExtractionSession.EntriesToAdd`): the context sentence into a term-level text field,
  the draft definition into an entry- or language-level text field, a status into a term-level text or picklist field
  with its value; the choices kept in `ExtractOptions`.  Each accepted row not only known becomes an entry: the term
  and merged synonyms in the source index, the translation in the target index, the fields where the definition
  places them.  `AddEntries` in one transaction; the rows become Added and Undo is offered in the status bar through
  the Terms panel (`OfferUndo`).
- Right to left (6.2): terms, translations, segments and names are drawn in their own language's direction
  (`LanguageManager.InDirection`, by language code or, for names, by the first letter), aligned to the interface's
  start edge when it differs; language codes go through `LanguageManager.Data`.
- `SourceException`s are worded from `SrcErr_<code>` (`ExtractWorkspace.SourceText`); `InterfaceStringsTests` checks
  each code has its string.
- Tests (`ExtractionSessionTests`): sources and languages, reading once, a run by statistics with known terms and a
  translation differing from the termbase, merging and the entries with their fields, rough estimates.

### 4.6 The Convert workspace (`Ui/Views/ConvertWorkspace.cs`, `ConvertSettings.cs`, #19)

Three folding panels (4.1) under the layout key `Convert`; F1 opens the `convert` help page.  The conversion is the
library's `Converter` (9.19), one file at a time on a background thread.

- **Files**: a list (name, folder below it) of the files dropped anywhere on the workspace or added with Add files…
  (Ctrl+O, the modern file dialog, several at once) and Add folder… (`OpenFolderDialog`, several); a folder adds the
  files in it and its subfolders `Converter.CanRead` takes, each once.  Remove and Clear the list; the count, or a hint
  when empty, below.
- **Output**: Preset, an editable list of `ConvertSettings.Presets` by name (choosing one loads its choices; Save keeps
  the choices under the name typed, replacing one of that name; Delete removes it); Convert to (the fourteen
  `ConvertFormat`s, .ttb and .sdltb first, labelled as in the Export window); Save the files beside each file or in a
  folder (typed or Choose…, `OpenFolderDialog`); When a file is already there (number, the default; replace; skip);
  Format settings (#81) under Convert to: Pictures in a folder beside each file (spreadsheets and TBX), and for
  spreadsheets Glossary Converter's tags, history columns, a row per synonym, grouped field columns (Excel only) and
  the separator (the Export window's own strings where they are the same); a muted note for MultiTerm XML (pictures in
  its folder), termbases (pictures inside) and UTX, TMX and TBX-Core (terms only); kept in `ConvertChoices` and
  presets.
  Languages and fields (#83, `ConvertWorkspace.Fields.cs`): a line saying what the field list holds (languages,
  fields, ignored; a note when a large termbase was read in part) and Fields…, which opens `ConvertFieldsWindow`.  When
  the file list changes, `Converter.Survey` runs in the background (300 ms later, the last one cancelled; the list given
  so headings are read by it) and `FieldList.AddFound` adds what is new, saving the choices.  The list is
  `ConvertChoices.Fields` (`Copy` clones it for presets); the log starts with what it holds and the names ignored.
  The Fields window (`Ui/Views/ConvertFieldsWindow.cs`), as Glossary Converter's field list: a list (Name, Field type,
  Content, Language; ignored rows struck through and named so), with Language… (a searchable list of the languages
  Windows knows, neutral and regional, by name and code), Field type… (Language, Entry, Index, Term, Sub-field), Content…
  (Boolean, Date, Media, Number, Picklist, Text, with the picklist's values one on each line), Ignore on/off, Add… (a
  name and a field type; a language then asks which), Delete (also the Delete key), Move up, Move down and Clear the
  list (asks).  It works on a copy; OK keeps it.  `--convert-fields` with `--convert` shows it for check pictures.
  Bilingual output with source and target (code or name; UTX ticks and locks it); Termbase properties (name,
  description, copyright) for .ttb, .sdltb and MultiTerm XML; Merge the files into one (#57) with how (keep every
  entry, combine by a term in a language, by an entry field's value), the language or field, regional varieties as one,
  and a master termbase (asked about before the run, as it is changed in place); Content filter (#57), checked as it
  is typed, its error in the warning colour below (a polite live region), refusing to run until it reads.  Every
  change is kept in `AppSettings.Convert.Current`.
  Below, outside the scrolling: Convert (F5; Stop while it runs), a bar, and a polite live line with the file under
  way and then the totals, also in the status bar.  Shortcuts are in the `Convert` scope, which overlaps only Window.
- **Log**: a read-only text box: a line to start (date, files, format), a line per file (entries read, left out, failed
  and written, and the outputs; or its error, worded by `LibraryText`; or the outputs skipped), the pictures written
  and their folder, pictures left out (by the format, or not wanted), fields the format has no place for (#81),
  Stopped, and the totals.  Saved as `vocabula convert yyyy-MM-dd HHmmss.log` (UTF-8 with a byte order mark) in the output folder or
  beside the first file.
- `--convert <file>` (again for more files) converts them with the choices as they are, for check pictures;
  `--convert-merge <language>` merges them by a term in it (regional varieties as one) and `--convert-filter <text>`
  filters them (#57).  Merged, the log has a line per file (read, left out, left out by the filter) and one for the
  output (combined, failed, written).  With `--convert-fields` the files are added and read and the Fields window shown
  on their list instead (#83).

## 5. Theme

`ThemeManager` puts three dictionaries into the application's resources: the Fluent theme (Light, Dark or HC), the
palette (`Ui/Themes/Light.xaml`, `Dark.xaml` or `HighContrast.xaml`) and `Ui/Theme.xaml` (type, icons, styles).  Changing theme swaps
the first two; styles use `DynamicResource`, so open windows redraw in place.  Title bars follow through
`DwmSetWindowAttribute` (immersive dark mode).  "Match Windows" reads `AppsUseLightTheme` at start-up and when
chosen.  Light and Dark each use a theme: the built-in palette, or one of the person's own over it (5.3).

The palette comes from the Vocabula mark: deep teal `#0E6E6E` is the brand colour (buttons, focus, selections) and
warm copper the accent (the selected tab's bar, keyboard focus frames), `#D27334` in the interface: a shade darker
than the mark's `#D97736`, so focus frames reach 3:1 on the window (6.4).  Neutrals are tinted towards the teal.  The
dark palette uses lighter tints of both (`#4FB3AE`, `#E8925A`) so text and marks stay readable.  Input and button
borders (`BorderStrong`) are dark enough for 3:1 on panels in both.  Matches marked in text (search hits, a term in
its segments in Extract's Context, a duplicate's shared term) are `OnHighlight` on `Highlight`, the copper accent behind
near-black text, which stands out at 3:1 from the panel in both palettes (#46); in high contrast, the system's
highlight colours.

**High contrast** (#29): while a Windows contrast theme is on, `HighContrast.xaml` takes the place of the palette,
whatever theme is chosen, with Fluent's HC dictionary.  Every key there is one of Windows' system colours, so the
person's contrast theme decides every colour: text in window text, panels in the window colour, brand and selections
in the highlight, links in the hot-track colour; no greys and no tints.  The selected row of a list also gets an edge
in the highlight (`SelectedEdge`, transparent in the other palettes).  Vocabula follows the contrast theme being
turned on, off or changed while it runs.  `--high-contrast` forces the palette for a run, with whatever system
colours are in use (for checks; some Fluent HC controls draw poorly without a real contrast theme).

### 5.1 The mark and the icon

The mark is the person's own artwork, *The Neural Lexicon*: a teal faceted hexagon cut into a V, with a copper
triangle inside, on a transparent 256 x 256 grid.  The SVGs are in `Docs/Design/Artwork/`:

| File | Use |
|---|---|
| `vocabula-icon.svg` | The master, as supplied |
| `vocabula-icon-small.svg` | 16 to 24 px: the gap between cap and shell widened from about 14 to about 28 units (1.7 px at 16 px), the core kept about 28 units from the V, outer verticals on x=32 and x=224 and the core's top on y=96 so they fall on whole pixels |
| `vocabula-icon-mono-light.svg`, `-mono-dark.svg` | Single-colour versions (white, `#151D24`) for title bars, installers and watermarks |
| `vocabula-icon-1024.png` | Splash screens, website headers, installer banners (written by `tools/make-icon.ps1`) |

In `Ui/Theme.xaml` they are `IconImage`, `IconSmallImage` and `IconMonoLightImage`, each starting with a transparent
256-unit square so the artwork's padding survives scaling.  `tools/make-icon.ps1` writes `Resources/Vocabula.ico`
at 16, 20, 24, 32, 40, 48, 64, 128 and 256 px: `IconSmallImage` up to 24 px, `IconImage` from 32 px.  The top bar
and the About window show the full-colour mark.

The master's channels are not all the same width: about 14 units between cap and shell, about 22 between the core
and the V, and 20 to 44 between the core's top and the cap.  The mark is used as supplied; only the small version
changes them.  Teal on a dark taskbar (`#1C1C1C`) has a contrast of about 2.8:1: dimmer than on light, still
legible in the close-ups at 16 to 32 px.

Type: Segoe UI Variable (Text for the interface, Display for headings), falling back to Segoe UI on Windows 10.
Windows' font fallback covers the scripts terms come in.

### 5.2 Flags

The one agreed exception to vocabula's own graphics (#54): the flags beside languages (4) are the open flag-icons set
(github.com/lipis/flag-icons, 7.6.0, MIT licence, © 2013 Panayiotis Lipiridis), chosen by the person over drawing
vocabula's own.

- **In the repository**: `Docs/Design/Flags/` holds the set's SVGs as published, 4:3 (`4x3/`) and square (`1x1/`),
  271 each, and its `LICENSE`.  Only the 4:3 form is used.
- **Drawn sharp**: WPF can't show SVG, so `tools/FlagConvert` (a console program outside the solution, no packages,
  run by hand when the set is updated) turns each 4:3 SVG into a XAML `DrawingGroup` in `vocabula/Ui/Flags/<name>.xaml`
  (3.4 MB in all).  It reads the SVG the set uses: paths, rectangles, circles and ellipses, groups and `use`,
  transforms, clip paths, linear and radial gradients, mid markers (the stars of the US flag), units such as `pt`,
  and inherited styles; it stops on anything else, naming the file and the reason.  Path data keeps the source's
  segments and digits; a move's extra pairs become lines and the fill rule is given (`F0`, `F1`).  Every drawing
  starts with a transparent frame of the 640 x 480 box, so flags that aren't rectangles (Nepal) keep their shape.
- **In the program**: the drawings are embedded resources (`Flags.<name>`, not compiled as pages), read with
  `XamlReader` when first shown, frozen and kept.
- **Credit**: About names the set and its licence and opens `ThirdPartyNotices.txt`, which is copied beside the
  program, so the installer ships it.

### 5.3 Themes of the person's own

People make their own themes (#21): the colours and fonts (#105), saved per user, exported and imported.

- **The model** (`Ui/ThemeFile.cs`, no WPF, compiled into the tests): a `CustomTheme` has an id, a name, a base
  (`light` or `dark`) and the colours it sets, by the palette's keys.  `ThemeKeys` lists the 25 keys a theme can set,
  each in a group by role (brand and buttons, top bar, text, backgrounds and borders, highlighting, warnings), not by
  part of the application, because each colour is shared across parts.  `SelectedEdge` (high contrast only) and
  Fluent's eleven accent keys are not among them: `ThemeContrast.Accents` works the accents out from `Brand`,
  `BrandHover` and `BrandPressed`, as the built-in palettes pair them (the lighter steps tints of the brand, the
  darker a shade of the pressed colour).  A key a theme doesn't set comes from its base palette.
- **The file**: JSON, data only, at most 64 KB: `format` (`vocabula-theme`), `version` (1), `name` (1 to 60
  characters), `base` and `colours` (`#RRGGBB` or `#AARRGGBB`, written in capitals in the editor's order).
  `ThemeFile.Read` checks everything before a theme is used and refuses the whole file with a code
  (`ThemeProblem`: too large, not JSON, not a theme, a newer version, a bad name or base, an unknown key, a bad
  colour) and the key or version concerned, which the application words.  The id isn't in the file.
- **The store** (`ThemeStore`): one `<id>.json` per theme in `%AppData%\Vocabula\Themes`, the id sixteen lower-case
  hex digits fixed when the theme is made, so renaming changes only the name inside.  A file that doesn't read is
  passed over.  Export writes `<name>.json`; an import gets a new id, and "name (2)" when the name is taken.
- **Using a theme**: settings keep `LightTheme` and `DarkTheme` (7), `Light` and `Dark` for the built-in ones.
  `ThemeManager.Apply` loads the theme for the side chosen and sets its colours, and the accents, over a fresh copy
  of the base palette before swapping it in, so open windows redraw in place as before.  A theme that has gone is
  replaced by the built-in one.  The base decides the title bar and Fluent's dictionary.  High contrast still takes
  over whatever is chosen (6.4).  The mark's colours are written into its drawings (5.1), so no theme changes them.
- **Settings**: General gains Theme for Light and Theme for Dark, shown at once and kept by OK.  The Themes page lists
  the built-in themes and the person's own, each with a strip of seven of its colours (drawn in those colours, not
  themed), and Edit, New (a name and a theme to start from, then the editor), Duplicate, Rename, Delete, Import and
  Export.  The page acts on the files at once; Settings' Cancel doesn't undo it.  The built-in themes can't be edited,
  renamed or deleted.
- **The editor** (`Ui/ThemeEditorWindow.cs`): the name, then each group's colours, each with its name and where it
  shows (`Theme_Key_<key>`, `Theme_Desc_<key>`), a swatch that opens Windows' colour dialog (`ChooseColor`, which
  keeps a colour's transparency), its value and Reset (to the base); Reset group and Reset all.  A colour the same as
  the base's is left out of the file.  Every change goes through `ThemeManager.Preview`, so it shows across vocabula
  at once; Save writes the theme, Cancel puts back what was shown.
- **Fonts** (#105): a theme sets a family and a size (8 to 48 points) for four roles, `ThemeFonts.Roles`: interface
  (`UiFont`; body 13, captions 12, section labels 11, workspace tabs 13.5), headings (`DisplayFont`; H1 26, H2 18,
  H3 14), terms in the entry view (`TermFont`; 19, compact 16) and entry text (`EntryFont`; 13.5, field names and
  history 11.5, the entry's title 12).  One size per role: each step keeps its proportion to the role's default
  (`ThemeFonts.Sizes`, to the half point).  The families and sizes are not in `Theme.xaml`: `ThemeManager` puts
  them, from the theme or the defaults, in a fourth dictionary after it, so styles, `MainWindow.xaml`, the entry
  view, help and the Assistant's text reach them through `DynamicResource` and change live.  Every window calls
  `UiKit.Typeface` in its constructor.  The other literal sizes in code (notes, small print) stay, and zoom scales
  everything as before.  The name beside the mark in the top bar keeps its own face.  A family not installed is kept
  in the theme but drawn in the default, with a note in the editor.  Fonts apply in high contrast too.  The file's
  optional `fonts` object holds `interface`, `headings`, `terms` and `entry`, each with `family`, `size` or both; an
  unknown role, an empty name or a size out of range refuses the file (`ThemeProblem.UnknownFont`, `BadFont`,
  `BadSize`).  The editor's Fonts group follows the colours: a family box (installed fonts, or typed), a size and
  Reset for each role.
- **Contrast**: `ThemeContrast.Pairs` is the list `ContrastTests` checks the built-in palettes with (6.4).  The editor
  lists the pairs below their ratio at its foot in words, "*a* doesn't stand out enough from *b*" (a polite live
  region), and marks both colours' rows, with the measured ratio as the value box's help text for screen readers.
  Under each marked colour, `ThemeContrast.Shades` offers the nearest darker and lighter shade, same hue and
  saturation, lightness in steps of 0.5 %, that passes against every colour it is paired with (the others as they
  are), as buttons that use it; when neither way passes, the row says to change a partner instead (decision 15 on
  #21).  It never stops a save.  A see-through colour isn't judged and gets no shades.

## 6. Strings

Every user-visible string is in `Resources/Strings.resx`, keys `Component_Purpose`.  The SDK generates the public
`Vocabula.Resources.Strings` class at build time; XAML uses `{x:Static res:Strings.Key}`.  Each other language is a
`Strings.<culture>.resx` beside it, built into a satellite assembly (`<culture>\Vocabula.resources.dll`).

### 6.1 Interface languages

| Code | Language | Code | Language |
|---|---|---|---|
| en | English (the neutral resources) | ko | 한국어 |
| de | Deutsch | ru | Русский |
| es | Español | zh-CN | 中文(简体) |
| fr | Français | ar | العربية |
| it | Italiano | he | עברית |
| ja | 日本語 | | |

- German to Chinese are the languages Trados Studio ships; Arabic and Hebrew are Vocabula's own additions.
- The words follow the interface glossary (`Docs/Research/Interface_Glossary.md`, kept on the development machine): for
  Studio's languages, the words translators know from Studio and MultiTerm, for Arabic and Hebrew the usual words.
- **The translations are by Claude Code from the English and the glossary.  None has been reviewed by a native
  speaker; each needs that review before release.**
- `Ui/LanguageManager.cs` chooses the language once at start-up, before the first window: the setting, or with
  none (Match Windows, the default) Windows' display language (`CultureInfo.InstalledUICulture`) when Vocabula has
  it (Chinese: Simplified only), otherwise English.  It sets `CurrentUICulture` only: dates and numbers keep
  following Windows' regional settings (`CurrentCulture`), and the editor's date picker is given that culture.
- The language button in the top bar (a globe) lists Match Windows and each language in its own name (in its own
  direction and glyphs, and named so for screen readers).  A
  change is saved and asks whether to restart now; Yes closes the window as usual (unsaved edits are asked about)
  and starts Vocabula again.
- Each window calls `LanguageManager.Prepare`, which sets its `FlowDirection` and its `xml:lang` (so Windows' font
  fallback draws Japanese and Chinese with their own glyphs).
- Tests (`InterfaceStringsTests`): every language file has every key, none empty, the same placeholders as the
  English, and file filters with the same patterns.
- **The installer** (#23) has the same eleven languages.  `vocabula/Installer/Languages.iss`, included by
  `Vocabula.iss`, lists them, English first (the fallback), and holds vocabula's own texts: the termbase file options
  and the file type's name.  The heading and the type's name are the interface's `Ft_Title` and `Ft_TypeName`, so
  Settings and the installer write the same name.  The rest of the wizard, the desktop shortcut and launch options
  included, is in Inno Setup's own translations; Simplified Chinese, which Inno Setup 6 doesn't come with, is its
  official file from 7.1.1, unmodified, beside `Languages.iss`.  Setup always asks for the language, with Windows'
  own already chosen, except in a silent update.  The choice doesn't reach the application, which keeps its own
  setting.  Tests (`InstallerLanguageTests`): every interface language is there with every text, and the shared two
  match.

### 6.2 Right to left

In Arabic and Hebrew every window is `FlowDirection.RightToLeft`, which WPF mirrors as a whole: top bar, tabs,
panels, lists, toolbars, dialogs, the entry view and the editor.  Icons don't mirror (the `Icon` style is left to
right), except those that point a direction: Back, Forward and swap (`UiKit.Directional`).  The Vocabula mark never
mirrors.  Menus and tooltips take the direction of the element they belong to.  vocabula's message box (6.4) mirrors
like any other window, its buttons included.

Content keeps its own direction:

- Terms take their language's direction (`LanguageManager.DirectionOf` from the locale), in the entry view, the
  editor's term boxes, the Browse list and the search box (the source language's), with the language's `xml:lang`.
- Field values take the direction of the language they belong to; an entry field, the direction of its text's first
  strong letter.
- Names and values put into interface strings ("English (EN-US)", a field name in a message, a termbase name in the
  status bar) go through `LanguageManager.Data`, which in a right-to-left interface puts a left-to-right mark at
  each end of left-to-right data so its order and brackets survive.  (WPF ignores the embedding controls LRE and
  PDF.)  Termbase names and descriptions shown on their own take their text's direction (`OwnDirection`).
- File paths and web addresses are always left to right.
- Digits are not substituted (`NumberSubstitution` European on every window): numbers appear as Windows' regional
  settings format them.
- A paragraph in the other direction from the interface (an English term in an Arabic interface, an Arabic term in
  an English one) is aligned to the interface's start edge, beside its language's bar, and reads in its own
  direction.
- Longer text written by a person or a model (the Assistant's replies, a server's own text, the MCP Helper's instructions
  and answers, and the questions put to both) reads in the direction of most of its letters, leaving out code and web
  addresses (`TextDirection.MostlyRightToLeft`, #141).  By its first letter, an Arabic reply that begins with an English
  term would read left to right.  One direction goes for the whole text, streamed or not, and it is aligned to its own
  start edge, so that bullets and numbers are beside it.  Text without letters reads left to right.  `ChatText` sets the
  direction whenever its text is set; the release notes, always in English, are set left to right (10).
- In a link chip in the editor the arrow points from the text to the target in the interface's reading direction.

`--screenshot` flips a right-to-left picture back, as `RenderTargetBitmap` draws the root with its mirroring.

### 6.3 Messages from the library and the update client

The terminology library, the update client and the Trados Cloud client hold no interface text.  What they report is a code with values, and
the application words it from the resources:

| Reported as | Codes | Strings | Worded by |
|---|---|---|---|
| `TermbaseException.Error` (opening, saving, deleting) | `TermbaseError` | `TbErr_<code>` | `Ui/LibraryText.cs` |
| `TtbTermbase.Warnings` (shown on the Termbases view) | `TermbaseWarningKind` | `TbWarn_<code>` | `Ui/LibraryText.cs` |
| `EntryProblem` (checking an entry before it is saved) | `ProblemKind` | `Pr_<code>` | `EntryEditor` |
| `DefinitionEffect` (what a definition change does to entries, #57) | `EffectKind`, `DefinitionUsage.Place` | `Eff_<code>`, `Eff_Place<code>` | `TermbaseDefinitionWindow.Describe` |
| `UpdateFailure` (checking for and installing updates) | `UpdateProblem` | `Upd_Err<code>` | `UpdateService.Describe` |
| `CloudFailure` (Trados Cloud, 13) | `CloudProblem` | `Cloud_Err<code>`, then `Cloud_TraceId` | `Ui/CloudText.Describe` |

Values are inserted with `LanguageManager.Data`, so file and table names, entry numbers, language codes and the
reasons SQLite and the XML reader give (in English) keep their own direction.  `TermbaseException.Message` stays in
English for the log.  The library's `ArgumentException` and read-only `InvalidOperationException` checks are for
programming mistakes the interface never makes, and stay in English.  A test checks that every code has its string,
and the completeness test that every language has every string.

### 6.4 Accessibility

Vocabula aims at WCAG 2.2 level AA, read for a desktop program as WCAG2ICT does (#29).  How each part is met:

- **Contrast** (1.4.3, 1.4.11): `ContrastTests` reads the Light and Dark palettes and checks every pair the interface
  draws: text at 4.5:1 (body text, captions, links, buttons, the top bar, warnings) and non-text at 3:1 (icons, the
  keyboard focus frame, input and button borders, the selected tab's bar).  Dividers and panel edges are decorative
  and not checked.  A new colour pair goes into `ThemeContrast.Pairs`, which the test reads and the theme editor
  flags with (5.3).  Every key is in all three palettes (a test).
- **High contrast**: the system colours throughout (5).
- **Resize text** (1.4.4): zoom from 50 to 300 % (4.3), and Windows' text size (Settings › Accessibility › Text size,
  100 to 225 %, the `TextScaleFactor` Windows keeps) multiplied into it, followed live.  Settings › Accessibility
  can turn that off (`FollowTextSize`).
- **Reflow** (1.4.10): panels fold, toolbars wrap and lists narrow to fit at high zoom (4.1, 4.3).
- **Keyboard** (2.1.1, 2.1.4, 2.4.3, 2.4.7): every action has a key or a Tab stop, and the keys can be changed or
  removed (4.4); F6 moves between panels (4.1); the focus
  frame is copper, 3:1 on the window.  Tab order follows reading order; in Settings, the page list, the page, then
  OK and Cancel.
- **Names, roles, values** (4.1.2): every control has a name for screen readers, from its text or
  `AutomationProperties.Name` for icon buttons.  Flags and code boxes (4) are never the only cue: the language's name
  and code show beside them, so screen readers pass over them (their automation peer has no children and is neither
  a control nor content).  The terms list's rows are named with the term and its detail
  (`ListItem.ToString`), the entry view and its document with the entry number, panels and Settings pages as named
  groups.  The entry view's section headings (#31) are buttons with the expand/collapse pattern: named in ordinary
  case ("Danish DA", "Entry fields", "Fields of bero"), they report folded or open and announce the change; they
  are Tab stops in reading order, each language's heading followed by its terms' chevrons.
- **Status messages** (4.1.3): the status bar is a polite live region (4).
- **Language** (3.1.1, 3.1.2): each window has the interface language's `xml:lang`, each term its own (6.1, 6.2).
- **Message box**: `Ui/MessageDialog.cs` replaces Windows' `MessageBox` everywhere, so every message has the
  interface language's buttons (Windows words Yes and No in its own language), the theme, right to left and the
  zoom.  `MessageDialog.Show` takes the same arguments as `MessageBox.Show` without the options.  Enter presses the
  default button, Esc the one that changes nothing (No in a Yes/No question, Cancel where there is one), and Ctrl+C
  copies the title and message.  Screen readers hear the message with each button (help text), as with Windows'
  box.  Windows' own box is used only when an error comes before the theme is loaded.
- **Self-check**: `--a11y-report <file>` (`Ui/AccessibilityReport.cs`) runs like `--screenshot`, walks the
  automation tree of the main window and every Settings page (what Narrator and NVDA read), follows Tab through
  each, and lists controls without a name or named after a type.  With a termbase given on the command line it
  covers the lists too.  It checks names and order only; what is spoken, and whether a person can work with only a
  keyboard or a screen reader, take the hand checks in the build progress note.

## 7. Settings, secrets and log

- Settings: `%AppData%\Vocabula\settings.json` (`Ui/AppSettings.cs`): theme and the themes Light and Dark use (5.3),
  interface language (null for
  Match Windows), workspace, window placement, folding panels and the Assistant panel (4.1), the search type and
  options (4), the entry view's layout
  and folded sections (4), whether flags show (4), keyboard shortcuts changed from the defaults (4.4), updates (10), the
  Assistant and its MCP server (`Assistant`, 12.6; keys and the token encrypted), the Trados Cloud accounts
  (`TradosCloud`, 13.1; secrets and tokens encrypted).  A damaged file is
  replaced with
  defaults.  A number that isn't finite is written by name ("NaN"), so a window position not yet known doesn't fail
  the save; on closing, a maximised window with no restored bounds keeps the last real position and size (#85).
  Saving and deleting a Convert preset are logged with the number of presets.
- Secrets: `Core/SecretStore.cs`, Windows DPAPI for the current user through crypt32, values prefixed `dpapi:`.  A saved
  API key or Trados Cloud secret is shown in its empty field masked (`SecretStore.Mask`: the first 3 and last 4
  characters, dots for a value under 16), drawn over the box (`UiKit.SecretBox`) and given to screen readers as its help
  text; the value is never put in the box, so typing replaces it (#51).
- The Assistant's conversation: `%LocalAppData%\Vocabula\Assistant\conversation.json`, encrypted (12.4).
- Log: `%LocalAppData%\Vocabula\Logs\vocabula-yyyyMMdd.log`, kept 14 days.  No secrets or termbase content.
  Unhandled exceptions are logged and shown as a message.

## 8. Command line

| Argument | Effect |
|---|---|
| `--workspace <name>` | Start on that workspace (Termbases, Convert, Extract, Cloud; Browse is read as Termbases).  In screenshot mode the Cloud workspace shows an invented account, its termbases and templates (13.2) |
| `--theme light\|dark\|system\|<name>` | Theme for this run, not saved; a name chooses one of the person's own themes (5.3) |
| `--theme-editor` | For check pictures and reports: the theme editor on the theme named with `--theme`, or on an example dark theme with a few colours set, one pair below AA (5.3, #21); nothing is saved |
| `--assistant` | Show the Assistant panel |
| `--language <code>` | Interface language for this run (6.1), not saved |
| `--noautoupdate` | No update check at start-up (10); Check for updates… still works |
| `--search text`, `--source name`, `--all`, `--edit` | For check pictures: run a search in the Terms panel (in that source language, across all open termbases) and open the entry shown in the editor |
| `--export-help <folder>` | Write the help pages as HTML there and exit (11) |
| `--extract <file> [--extract-select <term>] [--source <code>]` | For check pictures and reports: the Extract workspace with that source run by statistics (the model steps left out) in that source language, and that candidate chosen (4.5); the picture waits for the run (`ScreenshotRunner.Hold`) |
| `--extract-add studio\|cloud\|files` | For check pictures and reports: the Extract workspace's Add sources window on that tab (4.5, #29) |
| `--input-model edit\|new` | For check pictures and reports: the Input model window on the chosen termbase with an example model (the first entry field required, the first language field, each term field, a picklist on its last value and read-only), or a new entry started from that model in the editor |
| `--filter edit\|list` | For check pictures and reports: the Filter window on the chosen termbase with an example filter and its count, or the first filter chosen in the Terms panel |
| `--import <file>`, `--export [xml\|excel\|csv\|txt]` | For check pictures and reports: the Import window on the chosen termbase with that file compared, or the Export window in that format (#81, #82) |
| `--duplicates groups\|merge` | For check pictures and reports: the main window with the Duplicates panel on the chosen termbase, its groups found, and with `merge` the first group's merge (#52, #93) |
| `--readiness` | For check pictures and reports: the main window with the Ready for AI translation panel on the chosen termbase, checked (#62, #91) |
| `--translation-check` | For check pictures and reports: the main window with the Translation check panel on the chosen termbase (#63, #93) |
| `--extract-memory` | With `--extract`: the translation memory lookup window on the candidates without a translation (#64) |
| `--glossary` | For check pictures and reports: the Glossary document window on the chosen termbase with its preview (#18) |
| `--history termbase\|entry` | For check pictures and reports: the History window on the chosen termbase, or on the entry the Terms panel shows (#20) |
| `--batch change\|pattern\|delete` | For check pictures and reports: the Batch window on the chosen termbase with an example sentence (terms containing "e" to "E", a pattern with a group, deleting entries whose terms start with "a") and its preview |
| `--definition new\|multilingual\|edit` | For check pictures and reports: the New termbase window (from the glossary or the multilingual template) or the chosen termbase's definition, with the first field of each level open |
| `--entry-view terms\|termfields\|full`, `--entry-fields above\|below\|beside\|off` | The entry view's layout (4), for check pictures; in an ordinary run it is kept like a choice in the toolbar |
| a file path | Open that termbase (several may be given) instead of those open last time, and show the Termbases workspace |
| `--screenshot <png>` | Open behind other windows, draw 120 frames, save the picture, exit.  No settings or log are read or written; the version is hidden |
| `--a11y-report <file>` | Run as `--screenshot` does, in front, and write the accessibility report (6.4) instead of a picture |
| `--high-contrast` | The high-contrast palette for this run, with the system colours in use (5) |
| `--mcp-relay [--port n]` | No window: relays MCP messages between standard input and output and the running vocabula's server (12.6), for Claude Desktop.  Outside the one-vocabula-per-user rule; no log |
| `--check` | No window: checks the published program with a termbase of its own and ends with exit code 0, or 1 when a step fails (8.1) |
| `--size WxH` | Window size for the picture (default 1440x900) |
| `--zoom percent` | Zoom for this run (50 to 300), not saved (4.3) |
| `--scale n` | Picture resolution, 0.5 to 4 (default the monitor's) |

### 8.1 Checking the published program (`Core/SelfCheck.cs`, #156)

`Vocabula.exe --check` finds a published program with a file missing or of the wrong version, which the unit tests
can't: they run on the build, in a folder of their own.  The release build runs it before it makes the installer, and
CI on every pull request that needs a build, after publishing with the installer's own command.

- **Steps**: make a `.ttb` termbase with an entry; open it, change the entry and save it; open it again and read the
  change; search for a term (by its start and in the full-text index); save the termbase as `.sdltb`; open the `.sdltb`
  and read the entry; write the termbase to an Excel file and read it back.  The files go in a folder of their own,
  `vocabula-check-<id>`, in the user's temporary folder, deleted at the end, also after a failure.
- **Output**: a line on standard output for each step, `Passed: <step>`, in English and UTF-8.  The first step that
  fails gives `Failed: <step>: <error>`, with the errors behind it on the same line, and ends the check.
- **Exit code**: 0, or 1 when a step fails.
- **Stands apart**: it runs while another vocabula is open, and reads and writes no settings and no log.
- **No message box**: `App.OnStartup` does nothing before `--check`, and the rest of the start-up is a method of its own,
  because .NET loads the DLLs a method uses when it is entered.  The steps are in a class of their own for the same
  reason, so a DLL that can't be loaded is the failure of the step that needs it.
- **Before vocabula runs**: with one of WPF's DLLs missing the program ends with .NET's own exit code, not 1, and the
  error on standard error.  With `hostfxr.dll` or `hostpolicy.dll` missing .NET shows a message box of its own; a program
  that runs `--check` prevents it by setting the environment variable `DOTNET_DISABLE_GUI_ERRORS` to 1, as CI does.
- **Waiting for it**: `Vocabula.exe` is a windowed program, so PowerShell waits for it, and has its exit code, only when
  its output is piped (`& .\Vocabula.exe --check | Out-Host`).
- **Not checked**: the window, the Assistant, Trados Cloud and the installer.

## 9. Terminology library

`terminology/Vocabula.Terminology.csproj` (net10.0-windows, no UI) holds the model and the storage, so the tests can
use it; the 32-bit `.sdltb` helper (3) shares only its stream format.  Package: `Microsoft.Data.Sqlite`.

### 9.1 Entries (`Model/`)

- An `Entry` is its full MultiTerm XML `conceptGrp`, kept whole, so elements Vocabula has no view for survive.
  `LanguageGroup`, `TermGroup`, `Field` and `Transaction` are views over it, with methods that add elements in
  their place (entry: concept, system, history, fields, languages; language: language, fields, terms; term: term,
  history, fields).
- `EntryXml` converts between the short tags termbases store and full MultiTerm XML, element names only.  The
  result is the same XML, not always the same bytes: `&apos;` may come back as `'`, `<l/>` as `<l />`, and `sY` as
  `sy`.
- `EntryRows` derives the rows an entry needs in the term table and the field index:
  - terms: one per `term` of each language group, tabs and line breaks replaced by spaces, trimmed;
  - field index: entry class, history (user and date rows) and fields of each level (0 entry, 1 language,
    2 term), every term (`tG/t`), the first non-empty term (`tG/t[1]`), and one row per cross-reference holding
    `_#_hasXref_#_|` and the link's target.  Values over 50 characters are cut to 50, with the full text kept.

  Both are rebuilt whole from the XML on every write; nothing is diffed.

### 9.2 Definitions (`Definition/`)

- `TermbaseDefinition` reads and writes the definition XML: languages (name, code, target-only), fields (type,
  history, picklist), the structure tree (entry, language and term levels, fields at each, with mandatory, multiple
  and read-only), case sensitivity, name, description and copyright.  Elements it has no view for are kept.  Some
  definitions have no `IsTargetOnly` items; the reader allows for that.
- `SchemaBuilder` generates the entry schema from the definition.  The rules are in the class comment; they were
  taken from the schemas in existing termbases and reproduce them exactly.  Termbases from older MultiTerm versions
  have no `Clink` in their cross-references; Vocabula writes the current form.  Field data types are `string`,
  `ui4` (number), `date`, `boolean`, `enumeration` (with the picklist values) and `file`; a field that keeps its
  history holds a `transacGrp` after its `descrip`; a mandatory field's last occurrence level starts at 1, a once-only
  field's ends at 1.  All confirmed against a termbase made in MultiTerm 19 for #12
  (`Made _In_MultiTerm\Made4vocabula.sdltb` in the test data), whose schema vocabula reproduces exactly.
- `EntryTemplates` makes the empty, sample and full template entries with Vocabula's own sample text.
- `DefinitionCheck` (#50) lists what stops a definition being created or saved, as codes with values (6.3): no name,
  no languages, a language twice (by name or code), a field without a name or twice, a picklist with no values or a
  value twice, a name or value holding `|` or `'` (the schema separates values with `|` and the field index quotes
  names with `'`), a field placed twice at one level, a field placed but not defined.
- `Clone` copies a definition through its XML; `IndexLevel` and `TermLevel` are the structure's levels.
- Fields inside a field (sub-fields) go into the schema after their field's `descrip`, as entries hold them.  Not
  yet compared with a termbase that has them.

### 9.3 Language codes (`Languages/MultiTermLocales.cs`)

Termbase language codes are mostly culture names in capitals (`EN`, `EN-GB`).  A short table holds the exceptions
(`ES-EM`, `NO-NY`, `SH-B2`…).  Unknown codes are kept and reported as having no culture.  `All` lists every
culture Windows knows, neutral and specific, with its code, keeping only codes that read back as the same culture.

`LanguageFlags` (#54) names the flag for a code, vocabula's own rules: a code with a country takes its country
(`EN-GB` gb, `PT-BR` br), Europe (150) the EU flag, other groups of countries (419, 001) none; Catalan, Basque,
Galician, Welsh and Scottish Gaelic take their regions' flags (`es-ct`, `es-pv`, `es-ga`, `gb-wls`, `gb-sct`); a
language on its own takes a table (EN gb, DE de, PT pt, ZH cn, ZH-Hant tw…), and languages of many countries or none
(AR, EO, LA and other constructed languages) take none; any other takes the country Windows makes it specific with.
None means the code shows instead (4).

### 9.4 .ttb storage (`Storage/`)

- `TtbSchema` holds the tables, pragmas, indexes, full-text table and triggers exactly as Studio's own definition
  has them (`Docs/Research/TTB_Schema.sql`).  `CompleteValue` allows null, as in Studio's definition; files made by
  Studio's converter have it `NOT NULL`.
- `TtbTermbase.Create` writes a new file from a definition: tables, WAL mode, the starting rows (unique ids, the
  schema as the `definition` system value, indexes, fields, the termbase properties 1, 2, 4 and 5, the name,
  description and copyright blobs), the definition as catalogue object -2, and a "Default input model" catalogue
  entry holding the definition, and Vocabula's layout (9.8).  It has no filters or import and export definitions
  yet (see 10).
- `TtbTermbase.Open` checks the tables, reads the definition (an error if it is missing or unreadable) and the
  indexes, and lists what is wrong but usable as warnings: no schema, a language with no index, no name.  Errors
  and warnings are codes with values (`Storage/TermbaseErrors.cs`, 6.3).  Opened for writing, a file SQLite can only
  open read-only (the read-only attribute, permissions, read-only media; SQLite says nothing, so `Open` asks
  `sqlite3_db_readonly`) is opened read-only, with `WriteProtected` set (#89); the application logs it, and every
  change is then unavailable as for any read-only termbase.
- One connection stays open, with `synchronous=NORMAL` and a 30-second busy timeout.  Calls are serialised with a
  lock.
- Writes, each one transaction (immediate, so it holds the write lock from the start):
  - add: a new `mtConcepts` row gives the number, which goes into `<concept>`; origination and modification
    history at entry and term level where there is none; then the text, terms and field index rows;
  - update: the entry-level modification history is replaced; terms and field index rows are deleted and
    rebuilt from the XML, and the text is rewritten, so a term removed from the XML leaves the term table too;
  - delete: refused if another program has a row in `mtLocks`; otherwise terms, multimedia blobs, field index rows
    and the concept go.
  A term whose language has no index stops the write and nothing changes.  Numbers are never reused.
- `Usage` (#50) says what entries use of the definition: terms per language (the term table), entries using each
  field and at which level (the field index's paths), the picklist values in use, and, when the structure has
  sub-fields (not in the field index), the fields inside fields, read from the entries.
- `UpdateDefinition` (#50) saves a changed definition in one transaction: the definition (object -2), the default
  input model, the `definition` schema value, the name, description and copyright blobs, and the index and field
  tables (new ones added, ones no longer wanted removed, a type changed).  It refuses, with a code and nothing
  changed, a definition `DefinitionCheck` finds incomplete, and leaving out what entries use: a language with terms
  (a changed code counts as leaving it out), a field entries use, a used field's type, a used picklist value, a
  field from a level where entries use it, unless its `DefinitionChanges` say otherwise (below).  The termbase then
  reads its definition again, also after a refusal, and writing raises `Written` (so an `.sdltb`'s working copy is
  marked changed).
- **Renaming and removing what entries use** (#57, `Storage/DefinitionChanges.cs`).  A changed definition alone can't
  say a field was renamed (it looks like one removed and another added), so `DefinitionChanges` says, by the names
  as stored: languages renamed (name and code), fields renamed, picklist values renamed or replaced by another (or by
  none), and languages, fields and fields at one place (entry, language, term, inside a field) removed.
  `UpdateDefinition(definition, changes, user)` then, in the same transaction: renames index rows in place (they keep
  their ids, so term rows stay theirs) and field rows (in two steps, as the name is the key and two may swap);
  allows leaving out what the changes remove; reads every entry, 500 at a time, and rewrites each one `EntryRewrite`
  changes (removals, then values, field renames and language renames, with `Tlink` cross-references "Old:term"
  following a renamed language), giving it an entry-level modification by `user` and rebuilding its term, field
  index and full-text rows; deletes an entry left with no terms because its only terms were in removed languages
  (refused if another program has it locked); and only then deletes the removed indexes.  Anything else entries use
  and the changes don't cover is refused as before, and a refusal at any point leaves the file as it was.
  `PreviewDefinition(changes)` reads only: per change, the entries it touches (from the term table and the field
  index; values in sub-fields aren't counted), and how many entries would be deleted (`EffectKind`, `DefinitionEffect`,
  worded by the interface from `Eff_` strings, 6.3).
- `AddEntries` and `UpdateEntries` (#18, `Storage/TtbTermbase.Changes.cs`): several entries added, or changed, in one
  transaction, each with the history an add or an edit gives it; they return a `BatchUndo` (9.10).  `UpdateEntries`
  refuses, with nothing changed, an entry deleted, or changed by another program since its expected text was read, or
  locked by another program.
- `Checkpoint` moves the write-ahead log into the file before it is copied.
- `GetFile` reads a file stored for a multimedia field: `mtBlobs.Blob` is a small XML wrapper whose first child
  holds the file as base64, and `Name` is its extension.
- History dates are local time, `yyyy-MM-ddTHH:mm:ss`.
- Every write method above also records the change in the change history when `RecordHistory` is on (9.23).

### 9.5 Browsing and search (`Search/`, `Storage/TtbTermbase.Search.cs`)

- **Browse list** (`TermList`): all terms of one index, sorted by Windows' rules for the index's language, ignoring
  case, ties in entry order.  SQLite's own ordering only folds ASCII case and sorts accents by code point, so it is
  not used.  Built in memory on first use and kept until the termbase changes: Vocabula's own writes clear it, and
  SQLite's `data_version` shows when another program has written.  `Find` gives the position of the first term at
  or after a text, for jumping in the list.
- **Search** (`TtbTermbase.Search`) of one index, or with `SearchQuery.IndexIds` of several merged (every language,
  #64), at most 25 hits by default, optionally only entries with a term in a target index or of a filter.  Each hit
  says how it matched (`MatchKind`), its score, its index and the parts of the term that matched
  (`Highlights`, spans of the term).  Best match, Linguistic and Fuzzy are ranked (`SearchRanking`: by `MatchKind`,
  then score, then shorter terms, then alphabetically); the others are alphabetical, field hits after term hits.
  - Normal ("Starts with"): terms starting with the text, ignoring case by the language's rules.  `*` stands for any
    letters and `?` for one; a pattern not ending in a wildcard still means "starts with".
  - Exact: terms equal to the text, ignoring case only.
  - Best match (#64): every term in its best tier, in this order: exact (folded and compact, below); the same words
    in another form (as many words, every stem the same, not the same words); starts with; has every word of the
    text in any order; contains the text (inside a word, a compound's part; from three letters, or one in scripts
    written without spaces); has every word in some form among others; similar.  Similar is fuzzy word by word:
    each word of the text takes its best `Fuzzy.Score` (from 50) among the term's words, the term scores their
    average less 2 for each word it has beyond the text's, at least `MinimumScore` (70); 100 only for a term that is
    the text, folded.
  - Linguistic: terms with every word of the text by stem (by the word itself where the language has no stemmer);
    exact, words, word form or word form among others.
  - Fuzzy: the similar tier alone over every term, best first.
  - Full text: terms containing every word (the full-text index, which ignores case but not accents), then entries
    whose fields contain the text, ignoring case by the language's rules (a SQLite function registered by
    Vocabula, since `LIKE` only folds ASCII).  A field hit shows the entry's first term in the index and names the
    field.
  - Pattern: terms a .NET regular expression matches, ignoring case, through `BatchMatcher` (9.10, `Find` gives the
    first match for the highlight); a term on which it runs past 500 ms is passed over.  An invalid pattern throws.
- **Folding** (`Search/TermKey.cs`, #64): case by the language's rules (Turkish and Azeri dotted and dotless i),
  accents left out after Latin, Greek and Cyrillic letters (not `й`) unless `MatchAccents`, `ß` and `ẞ` as `ss`,
  `æ` and `œ` as `ae` and `oe`, NFKC (ligatures such as `ﬁ`, full- and half-width forms), every dash as `-`, every
  space as one space, curly apostrophes as straight, soft hyphens left out.  The compact form also leaves out
  spaces and hyphens.  Each folded character keeps the span of the term it came from, for highlights.  Words are
  runs of letters, digits and marks.
- **Search index** (`Search/SearchIndex.cs`, #64): each term of a `TermList` folded and compact, and its words
  folded and stemmed, with a table from each folded word to the terms that have it (the similar tier scores each
  distinct word once).  Built on the list's first Best match, Linguistic, Fuzzy or Full text search and kept with the
  list (`TermList.SearchIndex`), one with accents left out and, when asked for, one with them counting.
- **Stemmers** (`Search/Stemming/`, #64): vocabula's own C# from the Snowball 3.2.0 algorithms for English, German,
  French, Spanish, Italian, Portuguese, Dutch (Snowball's current Dutch, not the older Porter-based one), Swedish,
  Danish, Norwegian (nb, nn, no), Finnish and Russian, chosen by the index's language (`Stemmers.For`).  A stemmer
  takes the word in lower case with its accents; the stem is then folded like the word.  Stateless, one instance
  shared across threads.  Each gives Snowball's published stem for every word of Snowball's own vocabulary for its
  language (checked in development; a sample in the tests).
- Timings on IATE FIGS (English index, 41,358 terms): list 110 ms, normal search 3 ms, fuzzy 408 ms with the
  search index built, full text 297 ms, Best match 108 ms (once the index is built).

### 9.6 Editing and validation

- `Entry` editing: `Clone`, `Duplicate` (no number, no history), removing languages, terms and fields, setting a
  field's value (plain text; a field with cross-references would lose them, so the editor doesn't offer it),
  adding sub-fields.
- `EntryValidator.Check` against the definition.  Errors stop a save: no term at all, a language the termbase
  doesn't have, an empty term, a missing mandatory field, a field that may occur once occurring more often, an
  empty field, a picklist value not in the list, a number or date that isn't one.  A field the structure doesn't
  place at that level is a warning only, since termbases filled by other programs often have them.
- `FieldValues`, as MultiTerm 19's editor writes them (#12): a date as `yyyy-MM-dd-HH:mm:ss`, the day with the time
  it was set (the editor's date picker gives the day and the time it is picked; a date not changed keeps its text);
  read also as a day alone and other common forms, as converters write them.  A yes/no field holds `√` when ticked,
  and only `√` counts as ticked, as in MultiTerm (a converter's `Yes` shows unticked and is kept unless the box is
  changed); unticked, the field is removed.  Numbers are written as typed, with a full stop.
- MultiTerm's editor also refuses to save an entry without a mandatory field, as `EntryValidator` does, though its
  import lets such entries in by default.
- Files: `Field.AttachFile` puts a new file on a multimedia field (as an annotation on its `descripGrp`, with the
  file name as the value).  On save, inside the write transaction, storage stores it (`mtBlobs`, base64 in lines of
  76 inside the `<root><file1 dt:dt="bin.base64">` wrapper, the extension as `Name`, `ConceptId` the entry) and
  points the field's `multimedia` attribute at it; a field pointing at another entry's file (after Duplicate) gets
  its own copy; and this entry's files that no field points at are deleted.
- Links: `Field.Links` reads the cross-references; `Field.SetValue(text, links)` writes text with them.
- Conflicts: `GetStoredText` gives an entry's stored text; `UpdateEntry(…, expectedStored)` refuses with
  `EntryChangedException` (changed, or deleted) when the stored text is no longer that.
- On update, storage compares the entry with the stored one, as MultiTerm keeps history (#12): a term with no
  history is new and gets origination and modification; a term whose text changed gets a new modification; a term
  whose fields alone changed, and unchanged terms, keep theirs.  The entry-level modification is always renewed.
- Fields that keep their history (#12): on add, each gets origination and modification; on update, one with none is
  new and gets both, and one whose value differs from every value the stored entry had for that field gets a new
  modification.  The history goes after the field's `descrip`, inside its `descripGrp`, as MultiTerm writes it, and
  the field index has no rows for it.  The entry view shows it under the field when History is on.

### 9.7 Converting .sdltb (`Storage/TtbTermbase.Sdltb.cs`, `Storage/JetHelper.cs`, `Languages/MultiTermSortKey.cs`)

- **To .ttb** (`ImportSdltb`): a new `.ttb` with Vocabula's tables; `mtSystem`, `mtTermbaseProps`, `mtFields`,
  `mtIndexes` (ids in the order read), `mtCatalog` (an empty description becomes ""), `mtCatalogObjects`,
  `UniqueIDs`, `mtLocks`, `mtBlobs`, `mtSearchStats` (dates as `yyyy-MM-ddTHH:mm:ss`) and `mtConcepts` copied with
  their ids; then the indexes, full-text table and triggers, and the term table and field index rebuilt from each
  entry by `.ttb` rules (9.1).  The `I_<index>` tables and `mtFieldsValues` are not read.  An entry that isn't
  well-formed XML is kept as it is, with no terms, and counted in the report.  A file without `mtConcepts`,
  `mtIndexes`, `mtCatalogObjects` or `mtSystem` is refused (`MissingTables`).  The result equals Studio's own
  migration in entries, terms and catalogue.
- **To .sdltb** (`ExportSdltb`, in one read transaction): the tables as MultiTerm makes them (read from existing
  files: column types and sizes, primary keys, `mtCatalogUnique`, indexes created after the rows); the same tables
  copied back; and from each entry, a batch of 500 at a time:
  - `I_<index>` rows: the term (tabs and line breaks as spaces, plain spaces trimmed, at most 250 characters), its
    sort key (at most 388 bytes), a term id counted from 1, the entry and `topterm` 1 for the first term of a
    language group, 0 for the others;
  - `mtFieldsValues` by `.sdltb` rules (`EntryRows.SdltbFieldValues`): terms and field values trimmed of plain
    spaces, no `tG/t[1]` row, no complete value for multimedia fields and cross-reference targets, and a number
    field's value as MultiTerm sorts numbers (`EntryRows.SdltbNumber`, #12): five decimals, padded with zeros to 25
    characters, a minus sign taking the first (`-000000000000000003.75000`), with the value as written as the
    complete value; text that isn't a number stays as it is.  MultiTerm's older files also leave history's complete
    value empty; newer ones (2014) have it, and so does Vocabula;
  - `UniqueIDs`: each counter the next free number, never lower than it was.
- **Sort keys**: `LCMapStringEx` of the term in its language with `LCMAP_SORTKEY`, plus `NORM_IGNORECASE` unless the
  definition is case-sensitive and `NORM_IGNORESYMBOLS` when it ignores non-letters, and one more 0 byte.  They
  match the sample termbases byte for byte except where Windows' sorting tables have changed since those were made:
  Chinese and Japanese, digits, apostrophes and hyphens, Spanish "ch", Welsh digraphs.
- **Errors** (6.3): `JetHelperMissing`, `SdltbUnreadable` and `SdltbNotWritten` carry the helper's reason, which is
  Jet's message in Windows' language.

### 9.8 Layout for other programs' viewers

Trados Studio's Termbase Viewer draws an entry with a layout from the termbase's catalogue (object type 2); with
none it shows nothing.  `Storage/VocabulaLayout.cs` is Vocabula's own layout, written from what the viewer reads
(found in the investigation):

- the root's `Object`: `BackColor` (a Windows RGB number; without it the background is black), `ShowFlags`,
  `BackOption`, `BackImage`, `Localization` 0;
- `StyleSheet/CSS/LayoutCSS`: CSS the viewer adds to the page;
- `StyleSheet/XSLT`: an XSLT 1.0 stylesheet applied to the entry as full MultiTerm XML (root `conceptGrp`).  The
  viewer replaces `language/@type='Source' and language/@lang='Source'` (and Target, and "Any index" for the
  rest) with the languages shown, removes any `msxsl:script` (Vocabula's has none) and marks searched text with
  `highl` elements.

The layout shows the entry number, entry fields, then the source language (teal bar), the target (copper bar) and
the others, each with fields and terms; term fields, sub-fields indented, cross-references underlined; history
not shown.  New termbases get it; a termbase with no layout at all gets it when Vocabula opens it for writing
(`AddedLayout`).  Termbases that have layouts are not touched.

### 9.9 Tests

`tests/Vocabula.Tests` (xUnit v3, run with `dotnet test --project tests\Vocabula.Tests`; `global.json` selects the
Microsoft Testing Platform).  Tests that need real termbases read the folder named by `VOCABULA_TESTDATA` and are
skipped without it.  CI (`.github/workflows/ci.yml`, the "Build and test" check) runs them on every pull request
and every push to `main`, without that folder, with `dotnet test --project … -c Release
-p:TreatWarningsAsErrors=true` (the testing platform refuses `-warnaserror`, which `dotnet test` passes on to it).  The folder is outside the repository; on the development machine it holds `.sdltb` samples and `.ttb` files converted from them during
development.  Against those files the tests check, for every entry, that it converts both ways unchanged and that
the derived term and field index rows equal the stored ones; and for every definition, that it reads and writes
back the same and that the generated schema equals the stored one.  For storage they check a new file's tables,
columns, indexes, triggers and starting rows; that add, update and delete keep terms, field index rows and the
full-text index right; that a failed write changes nothing; that another connection can read during writes; that
existing files open; and that saving every entry of a real termbase back unchanged leaves its term table identical.
With `VOCABULA_TESTOUT` set, a test writes "Vocabula sample.ttb" there to open in other programs.  Search tests
cover browse order (case, accents, Japanese), each mode, target-required, the list following changes made by
Vocabula and by another connection, and timings on IATE (written to `search-timing.txt` in `VOCABULA_TESTOUT`).

`.sdltb` tests (`SdltbTests`) read copies of the samples, never the originals.  Without test data they check sort
keys and a termbase Vocabula makes (terms, a cross-reference, a stored file, Japanese) going to `.sdltb` and back,
that a failed write leaves the target as it was and no temporary file, and that a file that isn't an `.sdltb` is
refused with nothing left behind.  These need only Windows' Jet engine.  With test data: sort keys against the
stored ones, every table of every sample `.sdltb` under 20 MB unchanged after going to `.ttb` and back (entries,
definition, catalogue, files, field index, terms with their `topterm`), the conversion equal to Studio's migration,
and IATE both ways with timings (`sdltb-timing.txt`).

The update client (10) is compiled into the tests from `vocabula/Updates/UpdateClient.cs`, as it needs nothing
from the application.  With a key made in the test and a stand-in HTTP handler, the tests check semver order, the
signed message's form, that a genuine installer passes, and that a changed byte, a wrong size, a missing file, an
unknown key id, another key's signature, another channel, another product and a signature that isn't Base64 are
each refused, that a failed download leaves no file, and how the latest-release answer is compared with the running
version (newer, required, same, older, a beta on the stable channel, another product, incomplete, server errors).

`DefinitionChangeTests` (#50, no test data): a definition's checks, a clone sharing nothing, usage (terms, fields,
places, picklist values), a saved change (languages and fields added and removed, picklist values, name and
description) read back from the file with its tables, schema and input model and the entry still valid, each refusal
leaving the termbase as it was, sub-fields in the schema, every language of `MultiTermLocales.All` reading back, and a
write-protected file opening read-only and left unchanged (#89).

`LanguageFlagsTests` (#54): the flag for each kind of code, none for AR, EO, LA, ES-419 and unknown codes, the
badge's text, every language of `MultiTermLocales.All` taking a flag the set has or none, and every drawing in
`vocabula/Ui/Flags` reading as a 640 x 480 drawing.

`FilterTests` (#53): conditions on terms (exactly ignoring case, is not, starts and ends with, synonyms, missing,
the first term, Source and Target with and without a target language), on fields of each type (picklist, text,
number with MultiTerm's padded form, date by the day, yes/no), history and the entry number; and before or; a filter
made elsewhere read from `<conds>` (and one with only a stylesheet not runnable); saving, renaming, a name in use and
deleting; the stylesheet run as MultiTerm runs it, selecting the same entries; starter filters in a new termbase; the
list, a search, a batch scope and duplicates narrowed by a filter; and, with test data, every filter in the test data
read and run, and the IATE timing.

`DuplicateTests` (#52): finding by language and comparison (case, accents, German, half- and full-width Japanese),
a later search telling which groups are gone (`DuplicateGroup.FoundIn`, #93), a merge combining terms and fields with its differences and choices, saving a merge (others deleted, files copied,
links repointed, history, search) and its undo back to the stored text, a merge with a locked entry changing nothing,
compacting after deletions (smaller, no free pages, entries and search unchanged), and the IATE timing (with test
data).

`BatchTests` (#51, no test data except the IATE timing): matching by each mode and case, replacements (with pattern
groups and named groups), invalid patterns, changing a picklist value (preview counts and samples, run, history),
a value not in the picklist left out with its reason, terms changed with their browse, search and full-text rows,
removing a leading article with a pattern, removing every term left out, Set and Add (once-only respected), Remove
where a value matches, Delete where and its undo (numbers, rows), undo restoring stored text exactly, undo refused
after a later change, a cancelled run and a failed run (a locked entry) changing nothing, and search hits beyond 200.
`InterfaceStringsTests` also checks every language keeps the batch sentences' named places.

`FieldTypesTests` (#12): without test data, the schema's types (`ui4` for numbers), a history field's `transacGrp`
and the mandatory and once-only levels, numbers as `.sdltb` field indexes hold them, and a field's history on add and
update with the term's left alone; with test data, the schema generated for `Made4vocabula.sdltb` equal to the one
MultiTerm stored, and the values MultiTerm's editor wrote (dates with times, `√`, a number, field history, synonyms)
read as valid.

`DefinitionRewriteTests` (#57, no test data): renaming a language (index id kept, entries' language and code, a
link following it, history, browse and full-text search), removing a language (its terms, the full-text rows, an
entry left with none deleted), renaming a field (entries, field index, field table), two fields swapping names,
removing a field everywhere and from one place, renaming, replacing and clearing picklist values, each preview line
and count, a refused change leaving entries, tables and definition as they were, and the entry rewrite on its own
(sub-fields included).

`BestMatchTests` (#64, no test data): each tier's example found in one search, best first, with its kind and
highlight; a compound's part; word order and typing errors; word forms in Best match and Linguistic; folding (case,
accents and Match accents, hyphens and spaces, `ß`, full width, half-width katakana, one Japanese character) and its
map back to the term; Pattern with an invalid pattern; every language at once; the older modes' kinds and highlights.
`SearchTests` times Best match on IATE.  `StemmerTests`: each stemmer against 150 of Snowball's words and stems in
`tests/Vocabula.Tests/Stemming/` (BSD licence, `ThirdPartyNotices.txt`), and with `VOCABULA_SNOWBALL` naming a copy
of the snowball-data repository, against every word of its vocabulary.

`InputModelTests` (#65, no test data): a model saved, read back and saved over, a field the definition doesn't place
left out, the default model passed over and not deleted, a name in use refused; the stored schema walked as Trados
Studio's reader walks it (every field with `default` and `readOnly`, only the model's fields, sub-fields with them,
`minOccurs` 1 for required); required fields checked through `Require`; a definition change renaming a field and a
value and removing a place followed; and a model surviving `.sdltb` and back.

`AssistantTests` (#18, no test data) compile in `vocabula/Ai/` with the log, the secret store and `Strings.resx` (the
`Strings` class is generated in the test project too), and drive the request loop with a scripted model: a reply,
approvals allowed and declined (the declined wording), Always allow saved but never for a tool that always asks, a call
refused before any card, Stop while a card waits (every call answered), an empty reply not kept, the step limit, no key,
the context on the message for a hosted model with every request starting with the same tools and system prompt and the
Anthropic cache marks, a model on this computer with the context in its prompt and tools in groups, the conversation
encrypted and read back, a reply claiming changes that weren't made, a program asked whatever the settings say, and
context fitting.  `AssistantToolTests` run every terminology tool on a scratch termbase through a stand-in host (ids, not
paths; refusals naming the tool to use; adding, changing, deleting, batch changes and merging, each reverted), the
library's `AddEntries` and `UpdateEntries` with `UndoBatch`, and the MCP server over the loopback address (the token,
a web page's Origin refused, the handshake, the tool list with its hints, a call).  `McpServerTests` (#160) hold a call
open as an approval does: the stream begun before the answer, progress and comment lines, JSON for a client that takes only
that, each way of cancelling, a cancellation for another session or request doing nothing, and the relay passing a
cancellation on and ending the session with its input.  `AssistantTests` check the card: withdrawn when the program goes,
also as Allow is pressed, not answered in time, and an allowed tool running to its end.

`SingleInstanceTests` compile in `vocabula/Core/SingleInstance.cs` and check the hand-over message, a second start
handing its files to the first through the pipe (from another thread, as a mutex's owning thread could take it again),
and a start after the first has let go becoming the first; each test uses names of its own.

`SelfCheckTests` compile in `vocabula/Core/SelfCheck.cs` (8.1) and check that every step passes with a line each, that a
failed step ends the check with exit code 1 and its error on one line, and that the folder is deleted both times.  CI
then publishes vocabula and runs `--check` on the published program.

The shortcut table (4.4) is compiled in the same way from `vocabula/Ui/ShortcutTable.cs` (the test project uses WPF
for its key types).  `ShortcutTableTests` check that shortcuts read back what they write, that the number pad
counts as the main keys, that ids are unique and no two defaults clash, that every default may be chosen (except
Esc for leaving the editor), which keys are fixed and which need Ctrl or Alt, that conflicts count only where both
commands work, that the settings keep only the changes and pass over unknown ones, and that every command has its
name in `Strings.resx`.

### 9.10 Batch changes (`Storage/Batch.cs`, `Storage/TtbTermbase.Batch.cs`, #51)

- `BatchChange`: a verb (Change, Set, Add, Remove, Delete), a field or the terms (null), a `BatchMatch` (mode Any,
  Contains, Exactly, StartsWith, Wildcard, Pattern; the text; match case), the new value or replacement, and
  optionally a language and a place.  `BatchMatcher` compares by the value's language (`CompareInfo`, ignoring case
  unless asked) and replaces: every occurrence for Contains, the start for StartsWith, through the regular expression
  (with `$1`, `${name}`) for Pattern, the whole value otherwise.  Wildcards (`*`, `?`) match the whole value.
  Patterns run with a 500 ms timeout per value.
- `BatchRewrite.Apply(entry, change, definition)` changes one entry's XML and returns the edits (place, language,
  term, field, before, after) and the errors it brings in (`EntryValidator` errors the entry didn't already have).
  Change and Remove act on the matching values; a result that is empty removes the term or field.  Set gives every
  place the definition puts the field (in the language chosen) the value, adding it where it's missing; Add adds one
  except where the field can't repeat and is there.  Delete marks the entry when a value matches (always for Any).
- `BatchScope`: a search (run again without a cap), a list of entry numbers, or all.
- `PreviewBatch` reads every entry in scope, 500 at a time, and applies the change in memory: counts (changes,
  unchanged, left out) and the first 200 samples and skips.  Progress and cancel.
- `RunBatch` does the same in one immediate transaction: entries with problems are left out; changed entries are
  saved as an edit is (term, field index and full-text rows; entry modification by the user, terms whose text
  changed, fields that keep history, #12); deleted entries go with their rows and files, refused for an entry another
  program has locked.  Cancel or any failure rolls back.  It returns the counts and a `BatchUndo`: each changed
  entry's text before and after and its files, each deleted entry's text and files.  `DeleteEntries` is a Delete of
  given entries.
- `UndoBatch` puts it back in one transaction: refused (`BatchChangedSince`) if a changed or added entry's text is no
  longer what the batch left or a deleted number is in use; otherwise files and text are restored, rows rebuilt, deleted
  entries inserted again under their numbers, and added entries (`BatchUndo.Added`, #18) deleted.
- Timings on IATE FIGS (38,279 entries; every term of one language changed, 37,759 entries): preview 2.2 s, run 34 s,
  undo 32 s.

### 9.11 Duplicates and compacting (`Storage/Duplicates.cs`, #52)

- `FindDuplicates(language, match)` reads each index's terms (one language or all) and groups them by a key:
  the trimmed term (exactly), or the language's sort key ignoring case, width and kana type (and non-spacing marks for
  accents) after Unicode NFKC, which folds width variants the language's own rules may keep apart (half-width
  katakana).  Groups with two or more entries, each named by its most common spelling, alphabetical per language.
  IATE FIGS (38,279 entries, 5 languages, ignoring case and accents): 4,195 groups in 2.0 s.
- `DuplicateMerge.Build(entries, definition, choices)` is a pure function: the first entry is kept and the others'
  languages, terms and fields added to it; the same term in a language becomes one with its fields combined; repeatable
  fields keep each distinct value (placed after the field's other values); a once-only field with different values is
  a `MergeConflict` (key, field, language, term, each value with its entry), settled by the choices (first value
  otherwise).  Fields compare by their `descrip` (cross-references included) and sub-fields, not history.
- `MergeEntries(keep, merged, others, user)`: one transaction; refused if an entry is gone (`EntryChangedException`)
  or another program has one locked.  The merged entry is written first (files of the others copied to it, history
  stamped as an edit's), then the others are deleted, then every `Clink` to their numbers is pointed at the kept one
  (those entries get a modification too).  Returns a `BatchUndo` for `UndoBatch`.
- `CompactInfo` (size with the write-ahead log, free pages × page size) and `Compact`: checkpoint, `VACUUM`,
  checkpoint; SQLite's busy or locked becomes `CompactBusy`.  Entry and term ids keep their values (both are
  `INTEGER PRIMARY KEY`), so the browse lists and a batch's Undo stay valid.

### 9.12 Filters (`Storage/Filters.cs`, `Storage/TtbTermbase.Filters.cs`, #53)

The format is in `Docs/Research/TTB_Format_Findings.md` section 8.

- `FilterCondition` mirrors a `<conds>/<cond>`: index (a language, `Source`, `Target`, any, the entry), path (`tG/t`,
  `tG/t[1]`, `dG[d/@type='F']/d`, history `trG[tr/@type='origination|modification']/tr|dt`, `c`), level, operator
  (the 16 of the format, numbered as stored), two values, and with the condition before (and) or not (or), and which
  terms.  `TermbaseFilter`: catalogue number, name, description, conditions, and whether vocabula can run it.
- `FilterXml.Read` takes the conditions from `<conds>`; a body without them (only MultiTerm's stylesheet) gives
  null, and the filter is listed but can't run.  `FilterXml.Write` writes all three parts: `<conds>` for Trados
  Studio; `<Filter>`, a stylesheet with one named template per condition that writes 1 or 0 from `count($path)`, the
  path absolute with `l/@type` and `l/@lang` from the definition (or `Source` and `Target` for MultiTerm to replace),
  term-level fields on `tG[position() = 1]` as MultiTerm writes them; and `<Paths>` for MultiTerm's filter editor
  (`prevOp`, `CondPath`, `parent` as MultiTerm's own filters have them; `id` and `selOp` confirmed only for the
  cases in its samples).  `FilterTests` run the stylesheet with `XslCompiledTransform` on each entry as MultiTerm does
  and compare its entries with vocabula's.
- `Filters`, `SaveFilter(id, name, description, conditions)` (new or over an existing one; a name in use, ignoring
  case, is `FilterNameTaken`), `DeleteFilter`: catalogue type 1, `SystemObject` 0, vocabula's catalogue version.
  `Create` takes starter filters (`StarterFilter`, `SystemObject` 1); the application gives "Source has synonyms" and
  "No target term", named in the interface language.
- `FilterEntries(conditions, source, target)`: each condition's entries, groups joined by and intersected and the
  groups unioned, as Studio and MultiTerm combine them.  Source and Target stand for the languages given (null:
  no language, so nothing matches).  Values come from `mtTerms` (terms) or `mtFieldsValues` (fields, history, the
  first term, research 2.5), with `CompleteValue` (not the 50-character `Value`); text compares ignoring case by the
  language's rules, dates by the day (`FilterXml.DateKey`), numbers as numbers (MultiTerm's padded form included),
  yes/no by `√`.  Is not, doesn't start with and doesn't contain are every entry without such a value; is missing every
  entry without a non-empty value; has synonyms two or more terms in the language, no synonyms fewer than two.
  These differ from Studio's SQL where Studio's isn't what a person expects (research 8.5) but write the same stored
  form.  IATE FIGS (38,279 entries): "Source has synonyms" and "no target term and source contains 'ion'" in 0.4 s.
- `TermList.Only(entries)` (the list in its order, for those entries), `SearchQuery.Entries`, and
  `FindDuplicates(…, among)`; batch changes take a filter's entries as `BatchScope.Of`.

### 9.13 Input models (`Storage/InputModels.cs`, `Storage/TtbTermbase.InputModels.cs`, #65)

The format is in `Docs/Research/TTB_Format_Findings.md` 8.8.

- `InputModelField`: name, place (entry, language, term), starting value, required (only ever stricter than the
  definition), read-only.  `TermbaseInputModel`: catalogue number, name, description, fields; `Require(definition)`
  gives the definition with the required fields mandatory, for checking an entry.
- `InputModelXml.Write(definition, fields)`: the definition cut down to the model's fields at the three levels (a kept
  field's sub-fields stay), required fields mandatory and read-only marked in the tree, as definition XML; then in its
  schema every `descrip` element type gets `default` (the value; empty for sub-fields) and `readOnly` (`yes` or `no`),
  which Trados Studio's reader expects on every field.  `Read(body)` takes the fields from the schema: name, place by
  the group the field is in, `default`, `readOnly`, required from the last occurrence level's `minOccurs`.  Models made
  elsewhere read the same way.
- `InputModels()` lists catalogue type 3 except "Default input model".  `SaveInputModel(id, name, description, fields)`
  (new or over one; a name in use, the default's included, ignoring case, is `InputModelNameTaken`; fields the
  definition doesn't place where the model says are left out), `DeleteInputModel` (never the default).  Catalogue
  version and `SystemObject` 0 as for filters.
- `UpdateDefinition` writes each model again against the new definition in the same transaction, following renamed
  fields and picklist values (`DefinitionChanges`) and leaving out fields removed or no longer placed there.
- Models are catalogue objects, so they go to `.sdltb` and back with the catalogue.

### 9.14 Sources for term extraction (`Extraction/`, #16)

Saved extractions (#49): `ExtractionFile.Write(segments, candidates, pairings)` and `Read` keep the segments (document,
location, source, target, status, lock), each candidate (key, shown form, words, forms with counts, occurrences, segments,
documents, C-value, methods, base form, draft definition) and its pairing (the segments that count, the fewest a
variant needs, each suggestion with its forms, shared and target segments, Dice, methods, base form and the segments it
is taken in) as JSON, rebuilt exactly (`CandidatePairing.Recount` gives preferred, variants and unmatched).  Known terms
and the termbase's translations are not kept: they are compared again on opening.  `Stamp` is a file's size and last
change.  The application's `ExtractionProject` (`vocabula/Ai/Extraction/`, no WPF) keeps around it `.vextract`: vocabula's
own JSON with `vocabula: extraction` and a version (a later one is refused as `ProjectError.Newer`, anything else that
can't be read as `Unreadable`), the languages, the termbase's path as opened (an `.sdltb`, not its copy), each
source's path, kind, name and stamp, every row (the list's, then the merged ones) with its number, state, edits and
the rows merged into it, how many are the list's, what the AI model used and cost in all (`SpentInAll`, carried across
the models of several runs), and the library's part.  Written through `.part` and moved.  `Open` replaces the session
(`Clear`, then `Restore`): the sources it can open (a Trados Cloud project and a missing file are reported), the
segments counted as read for these sources and languages, the rows and the cost; sources whose stamp differs are
reported and read again by the next run.  A run carries the review over by candidate key: the state and edits of
each reviewed row go to the candidate with the same key.  Tests (`ExtractionProjectTests`).

The plan is on #16; the research is in `Docs/Research/Term_Extraction_Research.md`.  The readers are read-only and
give `SourceSegment`s one at a time: document, location (a number, a cell such as `Sheet1!B4`, or slide and paragraph
such as `3.2`; no words), source, target (null where there is none), `SegmentStatus` and lock.  Texts are cleaned
(`SourceFiles.Clean`: white space runs made one space, soft hyphens and zero-width characters out), so a term can be
checked against them as they are.  A file that can't be read is a `SourceException` with a `SourceError` code
(`NotFound`, `Unreadable`, `NoProjectInPackage`, `NotASource`).  `SourceFiles.KindOf` tells the kinds apart by
extension.

- `SdlxliffReader`: each trans-unit read as an element through an `XmlReader`; segments are the `seg` marks of
  `seg-source` and `target`, matched by `mid`, which paired tags may wrap.  A placeholder (`x`, `bx`, `ex`, `ph`)
  becomes a space, other elements keep their text, a mark whose `mtype` ends in `-deleted` (tracked deletions,
  review feedback) is left out.  `translate="no"` units are skipped.  Status from `sdl:seg`'s `conf` (none is
  `NotTranslated`), lock from `locked`.  A `seg-source` without segment marks (Studio's copy in the source
  language) is one segment, located by the unit's id.  `Languages` reads the first `file` element's languages.
- `TmxReader`: `Languages` lists every language the units use, the header's `srclang` first; `Read(path, source,
  target)` reads two of them, matched ignoring case, from `xml:lang` or TMX 1.1's `lang`.  `bpt`, `ept` and `sub` are
  left out with their content, `ph`, `it` and `ut` become a space, `hi` keeps its text.  Units with no source text are
  skipped; segments have `NoStatus`.
- `StudioProject.Open`: a `.sdlproj`, or a `.sdlppx` or `.sdlrpx` read as a zip file without unpacking.  Source and
  target languages from `LanguageDirections`; for each `Translatable` project file, each language's newest
  `FileVersion` whose file name ends `.sdlxliff` (a later version can be the translated original), its
  `PhysicalPath` relative to the project's folder.  `Segments(target)` reads that language's files with
  translations; `Segments()` the first target language's files that are there, for their source (Studio's
  source-language copies aren't segmented), or the source-language files where there are none.  Files that aren't there are listed with `Exists` false and skipped.
- `StudioProjects.Installed()`: for each `%APPDATA%\Trados\Trados Studio\Studio<n>`, newest first, the projects
  folder its `ProjectProviders.json` names (`LocalDataFolder`), then each `Documents\Studio <year>\Projects` not
  already found (versions without that file); each folder's `projects.xml` gives name, path, status and creation
  date.  `Scan(folder)` finds `.sdlproj` files under a folder.  On the development machine: three versions, 104
  projects, 52,650 segments in 12 s.
- `DocumentReader`: one segment per paragraph, no target, `NoStatus`.  `.txt` by line (byte order mark, else UTF-8
  when valid, else the ANSI code page); `.docx` (Open XML SDK) the body with tables and text boxes, then headers,
  footers, footnotes, endnotes, leaving out tracked deletions, moved-away text and field codes; `.xlsx` text cells
  (shared, inline, formula strings) sheet by sheet with `OpenXmlReader`, phonetic readings out; `.pptx` each slide's
  paragraphs then its notes; HTML as text split at block elements, with the head, scripts, styles and comments out
  and character references decoded; XML by element, an element with text of its own being one segment with its
  children's text.  No PDF: Studio projects already hold PDFs as SDLXLIFF.
- `BcmReader` (#72): a BCM document, the JSON a Trados Cloud file version of type bcm downloads as, read with
  `JsonDocument` (no RWS library).  Files, their paragraph units (structure-only units skipped), each unit's source and
  target paragraph; segments anywhere in a paragraph (tag pairs at paragraph level may wrap them), matched by
  `segmentNumber`.  In a segment: `text` kept; `tagPair`, `locked`, `comment`, `terminology` and inserted
  `revision`/`feedback` keep their text; `placeholderTag` and `structureTag` become a space; `revision` or `feedback`
  whose type is Deleted is left out.  Status from the target segment's `confirmationLevel` (the seven values
  SDLXLIFF's `conf` has; none or no target segment: not translated); lock from the unit's or either segment's
  `isLocked`.  Location is the segment number, document the file's original name.  The node types and values are
  from real files of the development account and the BCM model library, read and not referenced.
- Tests (`ExtractionSourceTests`, `BcmReaderTests`) use invented files; with test data, every `.sdlproj` there is read.

Candidates by statistics (`Extraction/Candidates.cs`, `Tokens.cs`, `StopWords.cs`):

- `Tokens.Chunks` splits a segment's source into chunks: runs of tokens with only spaces between them, so a
  candidate never crosses punctuation or a sentence end.  A word is a run of letters, digits and marks holding a
  hyphen, apostrophe, full stop or slash between two such characters (`ink-jet`, `v2.0`, `TCP/IP`).  Japanese is
  split where the script changes: kanji and katakana runs are words, hiragana runs joiners (inside a candidate,
  never at its ends); `・` separates.  Chinese has no script changes inside its text, so each Han character is a
  token and candidates are 2 to 6 characters (the person's choice, 29 November 2026).
- `StopWords`: Snowball's lists (snowballstem.org, BSD licence) for the twelve languages with a stemmer, and
  vocabula's own Welsh list (#47: articles, prepositions with their mutated and joined forms, pronouns, possessives,
  the forms of bod, particles, conjunctions, quantifiers), in `Extraction/StopWords/` as embedded resources, words
  before a `|` comment.  A language with no list uses `Frequent`: words of at most 4 letters found in at least 5% of
  the segments, from 40 segments up.  `Apply(baseline, added, removed)` gives the person's list (lower case by the
  language's rules, NFKC); `CandidateOptions.StopWords` passes it to the run, which otherwise takes the language's
  list or `Frequent`.  `StartsOrEnds` and `WordsOf` serve cleaning the list without a run.
- `CandidateExtractor.Extract(segments, culture, options)`: each token gets an id by its key (lower case by the
  language's rules, NFKC, stemmed by the Snowball stemmer, folded with accents kept by `TermKey`), so forms share
  ids.  Sequences of 1 to `MaxWords` (5) ids are counted a length at a time, each only where its prefix and suffix
  one shorter were frequent; those occurring `MinFrequency` (2) times or more whose first and last tokens are words,
  not stop words, with a letter, are candidates (a single word needs two characters in spaced scripts).  C-value is
  log2(words + 1) × (frequency − the average frequency of the longer candidates holding it); 0 or less is left
  out.  Ranked by C-value, documents, frequency.  A `TermCandidate` has its shown form (most frequent, then fewest
  capitals), every form with its count, every occurrence as segment and span of the source, segments, documents,
  C-value, `Methods` (Statistics; Model comes with the model step) and `Known`.  With one occurrence allowed, a
  short sentence of five words or fewer outranks the phrases inside it, as C-value counts them nested.
- `MarkKnown(candidates, index)` sets `Known` from `SearchIndex.FindSame`: a term that is a form folded
  (`MatchKind.Exact`) or has the same words in another form in the same order, by dictionaries built on first use.
- **Terms in capitals** (`Search/Capitals.cs`, #153): folded and stemmed, "AIDS" is the same as "aid" and "IT" the same
  as "it", so `FindSame` compares the capitals too, by the rule Translation check has (9.21).
  - The term's capitals count: "aid" isn't the termbase's "AIDS", nor "pdf" its "PDF"; "LEDs" is its "LED".
  - The text's capitals count where only the stem is the same: "AIDS" isn't the termbase's "aid", nor "TRAYS" its
    "tray".  Where the letters are the same they don't, as a heading in capitals can't be told from an abbreviation:
    "WARNING" is "warning", and "PIN" is "pin".
  - Every term with the same key is tried, one in the same capitals first, so a termbase with "aid" and "AIDS" gives
    each its own.
  - Extraction joins a text's "aid" and "AIDS" into one candidate.  The form shown, the most frequent, decides whether
    it is known: the forms whose capitals make them another term are not looked up (`SearchIndex.FormsLike`).
- On the development machine: 80,767 English segments of a TMX in 1.4 s at 258 MB, 33,239 Italian in 1.7 s.
  Without a general-language comparison, common words (use, select; essere, deve) rank high; judging termhood is
  the model's step.
- Tests (`CandidateTests`): sequences and stop words, C-value, grouping by stem, documents, Japanese, Chinese, known
  terms, each language's list.  (`KnownTermCapitalsTests`, #153): terms and texts in capitals, both in one termbase,
  both in one candidate, translations.  (`StopWordTests`, #47): the Welsh list, `Frequent`, own words added and taken out, a
  run with the list given, the changes kept and Reject as stop words, the AI model run on the list as it stands.

Pairing by statistics (`Extraction/Pairing.cs`):

- `TermPairing.Counts(segment, which)`: a segment counts when it has a target and, with `TranslatedOrLocked` (the
  default), is Translated, Translation approved, Signed off or locked, or with `ApprovedOnly`, Translation approved or
  Signed off.  TMX segments (`NoStatus`) always count.  The single-language side uses every segment.
- `TermPairing.Pair(segments, candidates, target, options)`: the counting targets go through the same counting as
  candidates (`GramCounter`, internal, shared with `CandidateExtractor`), by segment, at least `MinCooccurrences` (2)
  segments.  Each target sequence is numbered and each segment's sequences kept as packed triples.  For each
  candidate (in parallel), the target sequences in its counting segments are scored by Dice (2 × shared / (source
  segments + target segments)) and logDice (14 + log2 Dice).  From the best twelve, a sequence inside a longer one
  is dropped where the longer one is in at least 80% of its shared segments (Dice scores a part, Cue, about as well
  as the whole, Version Cue); the best `MaxSuggestions` (3) stay.  Each segment is taken by the best-scored suggestion
  in it, or, when the target language has stop words, by a longer suggestion in it holding that one (Mac OS rather
  than OS); without stop words a longer one may only add a function word (של Version Cue).  `CandidatePairing` has
  the counting segments, the suggestions (`TargetSuggestion`: shown form, forms with counts, shared segments, target
  segments, Dice, logDice, segments taken), `Preferred` (taken in the most segments), `Variants` (others taken in at
  least `MinCooccurrences`), `Unmatched` and `DifferentTranslations`.
- `TermPairing.CompareWithTermbase(pairings, targetTerms)`: for a candidate with `Known`, its entry's terms in the
  target language (`KnownTargets`), and `DifferentFromTermbase` when none of them is `FindSame` of a form of the
  preferred translation ("different translation?"), with the same rule for terms in capitals (#153).
- On the development machine: 74,405 candidates of the English-Hebrew TMX paired in 2.3 s, 469 MB at the peak
  for reading, candidates and pairing together.  Different inflections are separate suggestions (statele membre,
  statelor membre); base forms are the model's step.
- Tests (`PairingTests`): segment statuses, Dice and logDice, preferred and variants, the longer suggestion taking
  its segments, approved only, too few shared segments, known terms against the termbase.

The AI model steps (`vocabula/Ai/Extraction/`, no WPF; the checks in the library's `Extraction/ModelResults.cs`):

- `ExtractionModel` calls the model chosen in Settings › Assistant directly, not through the chat, with
  `ChatProviderOptions.Temperature` 0 until a service refuses it (a `ChatException` naming temperature: OpenAI's
  reasoning models), then without it for the rest of the run.  Likewise `ReasoningEffort` "low" (#48), sent to OpenAI
  and compatible services as `reasoning_effort` (a reasoning model's thinking is billed as output), until a service
  refuses it (a `ChatException` naming reasoning: models that don't reason); Anthropic and Ollama run without extended
  thinking already.  `ExtractionPrompts` holds the four fixed prompts
  (English, the languages named in each request) and the four reply tools; a reply is the tool call's arguments, or
  JSON written as text from the first brace to the last.  Each request's tokens go into `Spent` (`CostTally`, 12.7),
  and no request is sent once the run has cost the spending limit; a step stopped by the limit or by the person keeps
  what it has (`StepReport`: requests, answers, dropped, how it ended).
- Candidates: `ModelSample.ForCandidates` takes each source text once, at most `MaxSegments` (1,000), evenly through
  the source; batches of 40 segments or 6,000 characters, numbered from 1 in each.  `CandidateExtractor.AddModelTerms`
  checks each term is in its segment (`ModelChecks.FindIn`: exactly, or ignoring case with the text's spelling;
  white space made single), marks a candidate whose key it shares as found by both, and makes the others candidates
  of their own, their occurrences counted by code in every segment (by tokens, or by text where the term holds
  punctuation the tokens can't, as C++), with C-value log2(words + 1) × frequency.
- Targets: `TermPairing.SegmentsForModel` picks at most five segments per term: unmatched, then the variants', then the
  rest, each spread; ten terms per request, each item the term, the source segment, its translation and the
  statistical suggestions.  `ApplyModelTargets` drops a target not in its segment's target (the statistical choice
  stays there), takes a target matching a suggestion's form (folded, accents kept) as that suggestion (marked Model
  too), makes another a suggestion of the model's own (no Dice), gives the segment to it or, for null, to none, and
  counts again.
- Base forms: 50 terms per request, the source terms and then, when paired, the preferred translations and variants;
  `UseBaseForm` keeps one only if it is among the term's forms ignoring case (`ModelChecks.FormAmong`), else the most
  frequent form stays.  `Entry` is the base form or the most frequent form.
- Definitions, on request: ten terms per request, each with at most five of its segments by their numbers in the
  source.  `UseDefinition` marks a draft as from the source only when the segment it names was sent and holds the
  term; otherwise it is the model's own.  Every definition is a `DraftDefinition`.
- The estimate (`Estimate…`): the requests the step would send, built as for the run; input tokens as the Assistant
  counts them (`ContextFit`), output 20 tokens per answer (60 per definition), and the cost at the model's price (0
  on this computer, none without a price).  `OverLimit` says when an estimate is over the spending limit.
- Which terms get targets, base forms and definitions is the caller's choice (the Extract workspace, slice 5): the
  steps take the lists given.
- Tests (`ExtractionModelTests`, with a scripted model): terms checked and joined, temperature refused, JSON as text,
  targets checked and applied, a target of the model's own, base forms, definitions, the estimate, the running cost
  and the limit, stopping, sampling and batches, costs, the checks.

- **Translation memory matches** (`Extraction/MemoryLookup.cs`, `Ai/Mcp/McpMemory.cs`, #64): a candidate's segments
  to send (`SegmentsToSend`: up to three different texts, spread through its occurrences, never a match segment); a
  `MemoryMatch` (source, target, score 0 to 100) accepted when its score is at least the lowest (no score counts), it has
  a target, and its source holds one of the candidate's forms as whole words (anywhere in unspaced scripts) or, with
  the language's stemmer, word by word by stems.  `AddMatches` appends each different source and target as a segment
  (`Document` = `MemoryLookup.Document`, `Location` the score) and gives each candidate's match segments; `Pair` runs
  `TermPairing.Pair` with them (its `alsoIn`) over all the segments' targets and marks suggestions taken in a match
  segment `CandidateMethods.Memory` (`Mark`, again after the model's step).  `ExtractionSession.AddMemoryMatchesAsync`
  pairs the rows on their matches (a row keeps its pairing when the matches give no preferred translation), runs the
  model's targets step on them when chosen, compares with the termbase, and counts the rows translated; a run removes
  the match segments first.  The matches are saved with the extraction's segments (#49).  `McpMemory`: `Rank`
  ("memory", "_tm", then "lookup", "concordance", "fuzzy"), `Unfilled`, `PerCall` (50 where the text parameter takes a
  list, otherwise 1), `Other`, `Arguments` (other settings, then the text or texts and languages), `Plan` (each text
  once), `ReadMatches` (any JSON object with a source and a target under the usual names, strings, string lists or
  objects with a text, a score as a number or "92%", a share up to 1 as a percentage; null for an answer that isn't
  JSON) and `LookupAsync` (the calls in turn, a failed call noted and the others going on, then each candidate's matches
  from the calls its segments went in).  Tests: `MemoryLookupTests`.

### 9.15 MultiTerm XML, definition files and importing (`Exchange/`, `Storage/TtbTermbase.Import.cs`, #81)

The first part of the archive's #15 (#81); the other formats (#82 to #84), the Convert workspace (#85) and updating a
termbase from a changed file (#15, 9.17) build on it.  Research: `Docs/Research/TTB_Format_Findings.md` 4.2 and 4.3.

- **`MultiTermXml`**: `ReadConcepts(path)` gives each `conceptGrp` in turn through an `XmlReader` (no DTDs, no
  resolver, whitespace kept); a root other than `mtf` is `ImportNotMultiTermXml`, XML that can't be read
  `ImportUnreadable` (the reader's reason).  The Trados Cloud mapping (13.2) reads its exports through it.
  `Write(termbase, path, ids, progress, cancel)` writes as Studio does: UTF-16, `mtf`, each entry in its long form
  without the termbase's `multimedia` and `id` attributes, and each stored file in `media_<file name>` beside it under
  its field's value (made a safe file name, the stored extension added when it has none).  Written to `<path>.part` and
  moved into place, so a stopped export leaves nothing.  All entries, or those given in that order (a filter's).
- **`Xdt`**: an `.xdt` is the `Output` element a termbase stores as its definition (`TermbaseDefinition.Load` and
  `ToXml`); MultiTerm's are plain UTF-8.  `Read` words a missing element as `DefinitionIncomplete` and unreadable XML
  as `DefinitionUnreadable`; `Write` writes UTF-8 without a byte order mark.
- **`TermbaseImport.Compare(termbase, path, options)`** reads the file and changes nothing.  Each entry is fitted to the
  termbase first: `multimedia` and `id` attributes dropped (they are another termbase's), whitespace between elements
  dropped (a field's own value keeps it), each language mapped to the termbase's index by name, then by code (renamed
  to the index's name and code) or left out, fields the definition doesn't have left out at any level, empty terms and
  languages without terms dropped; an entry with no term left counts as `Empty`.  Languages and fields left out are
  counted by entries using them; multimedia fields whose file isn't in the media folder are counted.  Then it is
  matched: by number (`EntryNumber`: an entry with the file's number), by term (`Term`: the entries with any of its
  terms in the chosen index, exactly as written, `EntriesWithTerm`), or not (`AddAsNew`).  More than one match is
  `Ambiguous`; one is `Changed` or `Unchanged` by content (no number, history or multimedia ids, no whitespace between
  elements), with the matched entry's stored text kept; none is `New`.  When matching, the termbase's entries no file
  entry matched are listed (`OnlyInTermbase`).
- **`ApplyImport(comparison, matched, unmatched, user)`**: one transaction.  New entries are added (`AddInside`, as
  `AddEntries` does: history kept when the file gives it, the importer's when it doesn't) or left; changed ones are
  overwritten with the file's entry or merged (`DuplicateMerge.Build` with the termbase's entry first, so the
  termbase's value stays where a field allows one; a merge that adds nothing counts as unchanged) through
  `UpdateInside` (as `UpdateEntries`), or left; unchanged and ambiguous ones are left.  Multimedia fields with no stored
  file get the media folder's file (`AttachFile`).  An entry whose text isn't what the comparison saw (or is gone, or
  locked) refuses the whole import (`EntryChangedException`); a second file entry matching the same entry builds on
  the first.  Stopping rolls back.  Returns the counts and a `BatchUndo` for `UndoBatch`.
- Tests (`ExchangeTests`): export and import give back the same entries, files and history; `.xdt` read and write and a
  termbase made from it; matching by number with Leave, Merge (the termbase's once-only value kept), Undo and
  Overwrite; matching by term with an ambiguous match and entries only in the termbase; languages by code, languages,
  fields and files left out and counted; an entry changed since the comparison; files that aren't MultiTerm XML.  With
  `VOCABULA_TESTDATA`, MultiTerm's own export of the field-types termbase imports into a termbase made from its `.xdt`
  with nothing left out, and exported again compares as unchanged entry by entry.

### 9.16 Spreadsheets (`Exchange/SheetTable.cs`, `Exchange/Spreadsheet.cs`, #82)

Spreadsheets go through the same Compare and Apply as MultiTerm XML (9.15): their rows become MultiTerm XML entries,
which `TermbaseImport.Compare(termbase, concepts, path, options)` takes like a file's.  Rules from
`Docs/Research/GlossaryConverter_Mechanics.md`.

- **`SheetTable.Read`**: the first sheet as text, by extension.  Excel (`.xlsx`, `.xlsm`) through OpenXml's reader a
  row at a time: shared and inline strings, `true`/`false` for yes/no, a number in a date format (Excel's built-in ones,
  or a custom format with a day or year part) as `yyyy-MM-dd` (with ` HH:mm:ss` when it has a time), other numbers in
  invariant form; missing rows and cells are empty.  OpenDocument (`.ods`) from `content.xml`: the first table, typed
  values (date, float, boolean) before the shown text, paragraphs as lines, `text:s` spaces; repeated rows and cells
  written out, a sheet's long empty tails left out.  Delimited text (`.csv`, `.txt`, `.tsv`): the text by its byte order
  mark, else UTF-8, else Latin-1; the separator the most of the first 20 lines hold (tab, then semicolon, then comma
  when level); quoted values with doubled quotes and line breaks.  The first non-empty row is the headers (trailing
  empty ones cut); empty rows are dropped.  Unreadable files are `ImportUnreadable`.
- **`Spreadsheet.Guess(headers, definition)`**: Glossary Converter's tags anywhere in a header (`>>E<<` entry field,
  `>>I<<` terms, `>>L<<` language field, `>>T<<` term field, `>>S<<` field inside the field before, `>>X…<<` left out);
  untagged, `entry number` and `_H_CN`, `_H_CD`, `_H_MN`, `_H_MD` (made by and on, changed by and on); then a language:
  the termbase's by name or MultiTerm code, a code or name Windows knows (en-GB, EN_GB, Deutsch, English (United
  Kingdom)) matched to the termbase's language with that culture, or to its one language of that language for a
  neutral code (en); a language the termbase lacks keeps its English name and is left out when compared.  Anything else
  is a field: where the definition places it (term, language, entry, in that order, for the language before it), and
  for a field the termbase lacks, an entry field before the first language and a term field after it.  Language and
  term fields belong to the terms column before them.
- **`Spreadsheet.ToConcepts(table, columns, definition, separator)`**: a row is an entry.  Terms are split on the
  separator; a term field with as many parts as there are terms (empty parts included) gives each term its own, else
  its values go to the first term; a field that may repeat is split too, one that may not is kept whole.  Dates are
  written as MultiTerm writes them, yes/no as √ (yes, true, 1, x and the like; no leaves the field out).  Sub-fields go
  inside the field of the column before.  The history columns become the entry's origination and modification.  Rows
  with the same entry number are merged (`DuplicateMerge.Build`), so a file with a row per synonym reads back whole.
- **`Spreadsheet.Write(termbase, path, options, ids)`** (`SheetWriteOptions`: languages in order, separator, a row per
  synonym, history, grouping): columns are `entry number`, the history columns, the entry fields (`Name>>E<<`, their
  sub-fields `>>S<<`), and for each language its terms (`Name>>I<<`), its fields (`>>L<<`) and its terms' fields
  (`>>T<<`), from the definition's structure; at each level the fields go in the order the entries hold them
  (`FieldOrder`, from the first 1,000 entries, each field ranked where first met; #81), so a round trip keeps an entry's
  order even where it differs from the definition's, and fields no entry holds follow.  Tags can be left out
  (`SheetWriteOptions.Tags`, #81).  A row per entry: synonyms and repeated values joined with the
  separator; a term field gives each term's first value in turn (all of one term's values when it is alone).  With a
  row per synonym, each row holds one term and its values, entry and language fields on the first.  Line breaks in
  values become spaces; multimedia fields give their file names.  Excel: inline strings, a frozen bold header on a
  light fill, widths from the first 200 rows (10 to 60, terms at least 18), field columns at outline level 1 when
  grouped.  CSV (comma) and text (tab): UTF-8 with a byte order mark, quoted where a value holds the separator or a
  quote or has spaces at its ends.  Written to `<path>.part` and moved.
- Tests (`SpreadsheetTests`): Excel, CSV and text, a row per entry and per synonym, read back with history as
  unchanged entry by entry (the Excel files valid by OpenXml's validator); an edited CSV compares as its changes and
  merges; tags, codes, names and fields recognised; delimited text; OpenDocument.  With `VOCABULA_TESTDATA`, the
  field-types spreadsheet maps with nothing left out into a termbase made from its `.xdt` and imports.

### 9.17 Updating from a changed file (`Exchange/TermbaseUpdate.cs`, `Storage/TtbTermbase.Import.cs`, #15)

For a file kept beside a termbase, typically a spreadsheet exported from it (9.16) and edited elsewhere: the file is
compared with the termbase, the differences listed entry by entry, and only the ones accepted written.  It builds on
the import comparison (9.15).

- **Matching**: `ImportMatch.NumberThenTerm`.  A file entry with a number is matched to the entry with that number;
  one without (a row added in the spreadsheet) is matched on its terms in the chosen language, as `Term` does.  More
  than one match is `Ambiguous`, none is `New`, and the termbase's entries no file entry matched are `OnlyInTermbase`.
- **`FileCoverage`**: what the file holds of each entry.  `Everything` for MultiTerm XML: a matched entry takes the
  file's whole (its number kept).  `Of(columns)` for a spreadsheet: the term languages, entry fields, language fields
  and term fields its columns fill (a sub-field goes with its field).  `Cover(existing, incoming, definition)` starts
  from the termbase's entry and replaces only those places: covered entry fields; each covered language's terms, a term
  the termbase had keeping its uncovered fields and its history; covered language and term fields.  A field whose values
  are the same is left where it is, so an unedited file compares as unchanged.  A language left with no term is
  removed.  Number and entry history are the termbase's.  `TermbaseImport.Compare` takes it as `coverage` and compares
  the covered entry with the stored one.
- **`EntryDiff.Between(before, after)`**: the differences for the review, as `EntryDifference` records: a term added or
  removed (by language), with its fields (#20), and a field added, removed or changed (entry, language or term level,
  with the values before and after).  No interface text; the window words them.  The change history uses it too (9.23).
- **`ApplyUpdate(comparison, accepted, deletions, user)`**: one transaction.  The accepted `New` entries are added and
  the accepted `Changed` ones written through `UpdateInside` against the stored text the comparison saw; the chosen
  entries only in the termbase are deleted, each checked against the text the review showed and for a lock.  Anything
  changed since refuses the whole update (`EntryChangedException`).  Stopping rolls back.  Returns `UpdateResult`
  (added, updated, deleted and a `BatchUndo` for `UndoBatch`, which also brings deleted entries back).
- Tests (`TermbaseUpdateTests`): an unedited partial spreadsheet compares as unchanged; an edited one changes only its
  columns' parts, with the differences listed; only accepted changes and chosen deletions are written, and Undo
  restores them; matching by number falls back to the term; an entry changed since the comparison refuses the update;
  a MultiTerm XML file replaces whole entries.  TBX, UTX and TMX (#17, 9.18) replace what their entries hold:
  `FileCoverage.Found` takes the languages they have terms in and the fields they have at each level.

### 9.18 TBX, UTX and TMX glossaries (`Exchange/Tbx.cs`, `Utx.cs`, `TmxGlossary.cs`, `DataCategories.cs`, #17)

The standard exchange formats, read into entries as MultiTerm XML holds them, so import (9.15), its compare, merge and
Undo, and Update from file (9.17) take them as they are (`ExchangeFormats.ReadEntries`, by extension; a `.txt` whose
first line starts `#UTX` is UTX).  A file that isn't the format its name says is `ImportWrongFormat`.

- **`DataCategories`**: the TBX data categories vocabula maps (definition, context, subjectField, partOfSpeech,
  administrativeStatus, grammaticalGender, termType, geographicalUsage, source, customerSubset, projectSubset, note),
  each with its element (`termNote`, `descrip`, `admin`, `note`), the levels it may sit at, its picklist, the field
  name a termbase gets for it, and the field names that stand for it (Status, Gender, Subject, Comment…).  A field is a
  category by its name; a value a picklist value by its meaning (Noun, Approved → preferredTerm-admn-sts, Forbidden →
  deprecatedTerm-admn-sts, Masculine…), and back as the termbase field's own picklist value with that meaning.
  TBX-Basic has all of them; TBX-Min subjectField, partOfSpeech, administrativeStatus and customerSubset; TBX-Core
  none.  Languages: a code as the termbase's language of that code or language (`Spreadsheet.LanguageOf`), written as
  the culture's name (en-GB).
- **`Tbx.ReadConcepts`**: TBX 2002 (`martif`, `ntig`/`termGrp`), v2 (`martif`, `tig`) and v3 (`tbx`, `conceptEntry`,
  `langSec`, `termSec`; DCA style, and DCT style with a category as an element of its module's namespace), no DTDs.
  `descrip`, `admin` and `termNote` by their type, groups flattened, `<note>name::value</note>` as that field and
  another note as the Note field, `transacGrp` (origination and modification) as history.  An entry whose id ends in
  a number takes it (`c12`), for matching by number.
- **`Tbx.Write(termbase, path, dialect)`**: `TbxDialect` Tbx2002, V2Default, V2Basic, V3Core, V3Min, V3Basic; UTF-8,
  through `.part`.  The header names the termbase (and for 2002 and v2 the DCS or XCS); entries are `c` and their
  number.  At each level the fields in the order termNote, descrip, admin, note; a category the dialect has, at a level
  it may sit at, with a value its picklist has, goes in its element; otherwise TBX 2002 and the v2 default template
  write `descrip` with the field's name (or the category's element as it is), the others `<note>name::value</note>`.
  Sub-fields follow their field at the same level.  History as `transacGrp` (`transactionType`, the date as
  yyyy-MM-dd, `responsibility`), except in TBX-Core and TBX-Min.  TBX 2002 puts the term and its term notes in
  `termGrp` inside `ntig`.
- **`Utx`**: UTX 1.11, tab-separated, UTF-8 with a byte order mark: `#UTX 1.11; en-GB/de-DE; date; dictionary name: …`,
  then `#src  tgt  src:pos  term status  src:comment  concept ID`.  A row per pair of terms (each source term with
  its translation; extra translations with the first source term), part of speech in UTX's words (noun, properNoun,
  verb, adjective, adverb), status as approved, provisional, forbidden or non-standard (from the four TBX statuses),
  the source term's note as the comment, the entry's number as the concept ID.  Reading groups rows by concept ID and
  takes `tgt:pos`, `tgt:comment`, `comment`, and other `src:`/`tgt:` columns as term fields.
- **`TmxGlossary`**: TMX 1.4, `creationtool="vocabula"`; a `tu` per entry (`tuid` its number, `creationdate`/`creationid`
  and `changedate`/`changeid` its history), the entry's fields as its `prop`s, a `tuv` per chosen language with its
  first term in `seg` and the language's and term's fields as its `prop`s.  Reading takes any TMX this way, a Trados
  `prop` type (`x-Status:SinglePicklist`) as its name, a `note` as the Note field.
- Without test files from other programs, the tests check vocabula's own: `GlossaryExchangeTests` writes and reads each
  dialect, UTX and TMX back (terms, fields, picklist values, history where kept), checks each TBX dialect's rules
  (root and type, namespace, element names, categories and their levels, picklist values, no history in Core and
  Min, terms only in Core), a DCT-style TBX v3 from elsewhere, and the formats told apart.  The official TBX schemas
  are not used (their licence is to be checked first).

### 9.19 Conversion (`Exchange/Converter.cs`, #19)

`Converter.Convert(input, options, work)` converts one file through a termbase, so every format vocabula reads goes to
every format it writes by the same readers and writers as import and export:

- **Reading**: a `.ttb` is copied into the work folder (with its write-ahead log) and opened, so the input is never
  touched; an `.sdltb` is imported there through the Jet helper (`ImportSdltb`); a spreadsheet is read with its
  columns as `Spreadsheet.Guess` recognises them against an empty definition (no language column is
  `ImportNoLanguageColumns`); MultiTerm XML, TBX, UTX and TMX through `ExchangeFormats.ReadEntries`.  Entries without a
  term are left out.  `DefinitionOf` makes the definition from the entries: their languages in the order met and each
  field at the levels it was met at (sub-fields under their field), text, more than once.  The entries go into a new
  `.ttb` in the work folder in batches of 500; a batch refused is added one by one and each entry refused counted as
  failed.
- **Writing**: `ConvertOptions` (format, output folder or none for beside the input, existing files, bilingual with
  source and target, name, description, copyright, the definition beside MultiTerm XML, the user).  `OutputPath`: the
  input's name with the format's extension, `.output` before it when that is the input, a suffix for a bilingual
  pair; an existing file replaced, numbered (`name (2).ext`) or skipped.  A .ttb or .sdltb is a new termbase with the
  properties chosen (written as `.part.ttb` and moved, or exported to .sdltb from it); the others are
  `MultiTermXml.Write` (and `Xdt.Write`), `Spreadsheet.Write`, `Tbx.Write`, `Utx.Write` and `TmxGlossary.Write`.
- **Bilingual**: the source language (by code or name, `Spreadsheet.LanguageOf`; the first without one) with the
  target, or with each other language in turn; per pair a termbase of the two languages with each entry's first term
  of each, entries without both left out, the files named `_source_target` by their codes.  A language not in the
  file is `ConvertNoLanguage`.  UTX is always bilingual.
- `ConvertedFile`: the outputs, those skipped, the entries read, left out, failed and written, or the error (a
  `TermbaseException`, I/O); stopping throws.  `FilesIn(folder)` lists a folder's readable files.
- **Format settings and pictures** (#81, `Exchange/Pictures.cs`): `ConvertOptions.Sheet` (`SheetOptions`: history
  columns, a row per synonym, grouped field columns, Glossary Converter's tags, `SheetWriteOptions.Tags`, and the
  separator) and `ConvertOptions.Pictures`.  A picture's folder is `media_<name>` beside its file
  (`MultiTermXml.MediaFolder`).  Writing: before a glossary output, `Pictures.Name` gives each stored picture of the
  working copy a safe, unique file name (`photo (2).png` for a second file of one name) as its field's value,
  rewriting the entries as they are (`TtbTermbase.RewriteAsIs`: no history, nothing in the change history); after a
  spreadsheet or TBX output (not TBX-Core) `Pictures.Write` puts the files in its folder, as `MultiTermXml.Write`
  always does.  A termbase output, and each bilingual pair's termbase, carries the pictures across (`Pictures.Carry`:
  each stored file attached to its field, so the new termbase stores it).  Reading: a file's `media_` folder makes a
  field whose every value names a file in it a picture field (`FieldsWithFiles`, `DefinitionOf`'s pictures) and its
  files are attached (`Pictures.Attach`).  Merging keeps each input's pictures in a `Pictures.Store` under names unique
  among them, attached to the combined entries as they go into the merged termbase.  Not carried: pictures into a
  master termbase.  `ConvertedFile.Pictures`, `PicturesLeftOut` (UTX, TMX and TBX-Core, or pictures not wanted) and
  `FieldsLeftOut` (the fields UTX, TMX and TBX-Core have no place for).
- **Field list** (#83, `Exchange/FieldList.cs`), as Glossary Converter keeps one: `FieldListRow`s, each a name as it is
  in the files, a `FieldKind` (Language, EntryField, IndexField, TermField, SubField), a content `FieldType` with its
  picklist values, a language code for a language (neutral or regional), and Ignore; their order is a spreadsheet's
  column order.  Names are never changed, so one list reads and writes and a round trip needs nothing reversed.
  `Definition()`: the list as a definition (languages by name with their codes, fields with their types at their
  levels, a sub-field inside the field above it), which `Spreadsheet.Guess` and `ToConcepts` and the other readers read
  a file by: a heading named in the list as a language holds that language's terms, a field heading its level and type.
  `Apply(entry)`: ignored languages and fields left out, a language given its code, a field at another level moved
  there (up once, a value already there not repeated; down to each language or term).  `ApplyTypes(definition, entries,
  original)`: the list's types and picklist values (a picklist without values takes the entries'), or for fields it
  doesn't name the type in the termbase they came from.  `ColumnOrder()` and `LanguageOrder` give
  `SheetWriteOptions.Order` and `.Languages`.  `ConvertOptions.Fields`: a file is read by the list's definition (and the
  spreadsheet separator chosen), its entries put through `Apply`, pictures attached for fields with files in the
  `media_` folder or that the list says are Media, the definition made and `ApplyTypes`; a termbase's entries are read
  from its copy with their pictures, filtered, put through the list into a new working copy (its codes, description and
  copyright kept); a merge puts every file's entries through it before they combine.  `AddFound(survey)` adds the
  languages and fields not in the list, rows already there unchanged.  `Converter.Survey(inputs, options)`: each file
  read as Convert reads it (a termbase's first `SurveyLimit`, 20,000, entries; `Partial`), surveyed
  (`FieldList.Survey`: languages and fields in the order met, entries using each, three examples, the termbase's type or
  one guessed: yes/no, number, date, a picklist when at most twelve short values are used twice each on average, Media
  from a `media_` folder, else text) and combined; a file that can't be read is passed over.
- Tests (`FieldListTests`): a survey and the list filled from it, rows already there kept; headings read as the list
  says (a heading as a language with its code, a picklist with its values, an ignored field left out); one list for a
  CSV to a termbase, to Excel and back, nothing changed; columns in the list's order; a field moved by the list; the
  list as JSON.
- Tests (`ConvertPicturesTests`): pictures beside Excel, CSV, TBX v3 Basic, TBX v2 and MultiTerm XML outputs and back
  into a termbase; termbase to termbase; two pictures of one name, the input untouched; pictures not wanted and UTX's
  left-out pictures and fields; a merge of two files with a picture of one name each; spreadsheet settings and
  untagged headings read back.
- Tests (`ConverterTests`): a spreadsheet to a termbase with its languages, fields and properties; each written format
  converted back to the same terms; bilingual output per pair and for one pair, and a missing language; existing files
  numbered and skipped, and `.output`; a folder with a bad file and a subfolder; a termbase converted without being
  touched.
- **Content filter** (#57, `ContentFilter`): Glossary Converter's syntax (`Docs/Research/GlossaryConverter_Mechanics.md`,
  Content filter), read by recursive descent: OR of ANDs of NOTs of conditions or bracketed filters, keywords in any
  case.  A condition is a path (names joined by dots, quoted when they hold spaces; one name an entry field or
  CreationDate, ModificationDate, CreatedBy, ChangedBy; `Lang.Term` the terms; `Lang.Field` a language field;
  `Lang.Term.Field` a term field; sub-fields count with fields), an operator (`=`, `==`, `!=`, `!==`, `<`, `>`) and a
  value (quoted or a word).  `=`, `==` and their negations match the value as a regular expression for the whole
  value (`^(?:value)$`, ignoring case for `=` and `!=`, a second's timeout), `*any*` and `*none*` whether there is a
  value; `<` and `>` compare as numbers, then dates, then text, any value counting.  A language is the entry's by
  name, code, culture name, two-letter code, English or native name (`IsLanguage`).  A mistake is
  `ConvertFilterInvalid` with the place (1 for the first character; a bad pattern at its start) and the text there.
  `ConvertOptions.Filter`: a file's entries that fail are left out before the termbase is made, or deleted from a
  termbase's copy; `ConvertedFile.Filtered` counts them.
- **Merging** (#57, `Converter.Merge(inputs, options, merge)`): each file's entries read (a termbase's from a copy or
  through the Jet helper), those without a term and those the filter leaves out dropped, each file reported (read,
  left out, filtered, or its error, the others going on).  `MergeOptions.SubLanguages`: each language whose culture
  has a neutral parent becomes it (`CombineSubLanguages`: en-GB and en-US become English, `EN`, their terms and fields
  in one group).  `Combine`: by term (the entries' terms in the language, `IsLanguage`, ignoring case) or by an entry
  field's value, entries joined through any shared key (union-find) and merged by `DuplicateMerge.Build` in their
  order, `Combined` counting those merged into others.  Written as one output named after the first file with
  `_merged`, by the same `Write` (bilingual output and properties too).  With `Master`, through import instead
  (`TermbaseImport.Compare` and `ApplyImport`: matched by term in the master's language when combining by term, merged,
  the rest added; matching more than one entry left out); an .sdltb master through a working copy, exported again.
- Tests (`ConvertMergeFilterTests`): conditions by each path and operator, `*any*`, `*none*`, dates; precedence and
  brackets; mistakes and their places; files merged as they are, by term and by field; regional varieties as one;
  into a master termbase; the filter in a conversion, a termbase's conversion and a merge.

### 9.20 Readiness for AI translation (`Storage/Readiness.cs`, #62)

Translation services that apply a termbase with an AI model read each term's status, the definitions and the term
forms besides the term pairs.  `TtbTermbase.CheckReadiness(among, progress, cancel)` reads every entry (or a filter's)
a page at a time and gives a `ReadinessReport`: the fields taken as status, definition and subject (by name,
`DataCategories.OfField`: administrativeStatus, definition, subjectField), the findings in the order of their kinds,
and the entries checked.  No interface text: a `ReadinessFinding` is a `ReadinessKind`, the language and term (null
for the termbase as a whole), the entries and the values, worded by the application (`Rdy_<kind>`; a test checks every
kind has its string).

- **LanguageNoRegion**: a language whose code is no culture or a neutral one (`EN`, not `EN-GB`).
- **NoStatusField** and **NoDefinitionField**: once each, for the termbase, instead of a finding for every term.
- **NoStatus**: a term without a status value.  **StatusNotInPicklist**: a value outside the status field's picklist.
  **StatusNotRecognised**: with a text status field, a value that means none of preferred, admitted, deprecated or
  superseded (`DataCategories.ToPicklist`).
- **ApprovedNoDefinition**: a term whose status means preferred, with no definition on its entry, its language or
  itself.
- **SameTermNothingApart**: from `FindDuplicates` ignoring case, the entries of a group whose definitions and
  subjects (entry, language and term levels, ignoring case) are the same as another's, none counting as the same.
- **VariantsNotMarked**: a language of an entry with several terms whose statuses all mean the same, or none, so
  nothing says which to use.
- **InflectedForm**: in a language with a Snowball stemmer, a term whose last word is another term's plus an ending of
  one or two letters with the same stem (printers beside printer), in any entry; the base form is the value.  Possible
  only: the help says to check each.
- Tests (`ReadinessTests`): each kind on a termbase made for it and none on a ready entry, a termbase without status
  or definition fields, a text status field read by meaning, checking only some entries, and a check of the entries
  again telling which findings were fixed (`ReadinessFinding.StillIn`, #91).  `AssistantToolTests`
  call `check_readiness`.

### 9.21 Translation check (`Exchange/TranslationCheck.cs`, `Ai/Mcp/McpTranslation.cs`, #63)

Whether a translation service applies a termbase's terms: a short test text from the termbase goes through another MCP
server's translation tool (12.9) and the translation is checked.

- **The items** (`TranslationCheck.Build`): up to N entries (all when N is null), in entry order or shuffled by a seed,
  from a filter's entries when given; an entry gives an item when it has a source term and a target term marked
  preferred (status by `DataCategories`; without a status field, or no target term with a status, the first target
  term is the one expected).  The item keeps the first source term, the sentence (the source term's first context
  sentence containing it, on one line, otherwise the term) and the preferred, admitted (and unmarked) and forbidden
  (deprecated, superseded) target terms.  `Text` numbers the sentences one per line ("1. …").
- **Reading the translation** (`Evaluate`): the lines by their numbers (`1.`, `1)`, `1:` and full-width forms) when
  each is there once, otherwise the whole translation for every item (`LineFound` false).  Terms are found folded as
  searching folds them (`TermKey.Fold`, accents counting), as whole words, or anywhere in languages written without
  spaces; with the target language's stemmer, word by word by their stems.  Outcomes: `Used` (a preferred term as it
  is), `UsedInflected` (by stems), `AdmittedUsed`, `NotUsed`; forbidden terms found are listed apart, by stems too.
- **Hyphenated compounds** (`Stemmer.OnlyLastPartInflects`, #124): true for German only, where the last part alone
  inflects.  A part joined to the next by a hyphen, in the term or in the text, then has to be the same word once
  folded; the match's last word, and words separated by spaces, are compared by stem.  So "Geräte-Handbuchs" is a form
  of "Geräte-Handbuch" and "Gerät-Handbuch" isn't.  In the other languages every part is compared by stem, because the
  first can inflect ("timbres-poste", "passers-by").  German matches lost by this: "Roten-Liste-Art" for
  "Rote-Liste-Art", "Geraete-Handbuch" for "Geräte-Handbuch" and "Rot-Kabel" for "rotes Kabel".  Search, extraction,
  memory lookup and Ready for AI translation don't use the property.
- **Terms in capitals** (`Search/Capitals.cs`, #147): folded and stemmed, "IT" is the same as "it" and "AIDS"
  the same as "aid".  So a word of the term with two or more letters, all capitals, has to be in the text in the same
  capitals, with nothing or only small letters after them; so does a term that is one capital letter.  The stems still
  have to be equal, so the rule only takes matches away: "LEDs" is a form of "LED", "aid" isn't one of "AIDS", and "its
  services" isn't "IT services".  A place that doesn't fit is passed over and the search goes on.  It holds with a
  stemmer and without one, and the capitals are read from the text and the term as they are written, not folded.
  - Compared as before: words with a digit ("SO2"), words with capitals and small letters ("MistJet"), scripts without
    capitals, and terms of several words without a small letter ("PAPER TRAY", "COVID-19"), where the capitals are only
    a way of writing.
  - Matches lost by this: an abbreviation the text writes with small letters ("pdf" for "PDF", "rpm" for "RPM", "NOx"
    for "NOX"), which the entry can have as a term of its own, and a plural in a heading in capitals ("LEDS" for
    "LED").  A heading in capitals can't tell the two apart the other way either: "HOW IT WORKS" has "IT".
  - The English stemmer leaves "PCs", "DVDs", "CDs" and "NGOs" as they are, so they aren't found for "PC", "DVD", "CD"
    and "NGO"; they weren't before the rule either.
- **The tool** (`McpTranslation`, no interface text): `TextParameters` (string or string-array parameters), `Rank`
  ("translat" in the name, then the description; file and document tools last), `Guess` (the text, source and target
  parameters by their names, then by "lang" or "locale"; two-letter codes when a language parameter's allowed values
  are all short), `Code` (the culture's name or language, matched to the parameter's allowed values when it has them),
  `Arguments` (the text as a one-item list where the parameter takes a list), `ReadTranslation` (from JSON, the first
  field named like a translation, breadth first, string lists joined by lines; otherwise the answer as it is), and
  `CheckAsync` (one call through `McpHub.CallAsync`; a tool error is an `McpException` with its text).
- Tests (`TranslationCheckTests`): the items from context sentences and statuses, a filter, a count and a seed; reading
  back by lines and as a whole, inflected, admitted and forbidden terms; whole words and unspaced scripts; hyphenated
  compounds in German, French and English; terms in capitals with the stemmer, without it and with a caller's own;
  guessing the parameters, codes, arguments and reading answers; a run against the stand-in MCP server
  (`McpClientTests.StandIn`).

### 9.22 Glossary documents (`Exchange/Glossary.cs`, `Exchange/GlossaryDocx.cs`, #18)

A Word glossary made from a termbase for a customer.  No interface text: the layout's texts are the person's, and the
document's own words come in a `GlossaryWords`.

- **The layout** (`GlossaryLayout`, kept in the settings by name): the cover (title, subtitle, customer, prepared by,
  date or empty for today's, version, introduction, a picture file); the content (languages in order or all, the sort
  language, `GlossaryField`s by name, level and label, pictures, forbidden terms shown, marked or left out); the
  arrangement (dictionary or table, letter headings, a page per letter, a contents page); the formatting (A4 or
  Letter, landscape, margin, font, text and term sizes, colour, running header, page numbers).  `Clone` copies it
  whole.
- **The content** (`GlossaryContent.Build`): each entry (or a filter's) with the languages shown, its terms (a
  forbidden one by the status field's meaning, `DataCategories`), the chosen fields' values (`GlossaryValue`: column,
  label, value) and pictures by level; sorted by the sort language's first term by its culture's rules, ignoring case
  (an entry without it by its first term shown), with its letter (`Letter`: the first letter or digit, accents taken
  off, in capitals; # for a digit or none).  The table's field columns are the chosen fields' labels (or names).
- **The document** (`GlossaryDocx.Write`, `DocumentFormat.OpenXml`): styles Normal (the font and size), Title,
  Subtitle, Glossary Cover Line, Heading 1 (the colour, a rule below, outline level 1), TOC Heading, toc 1, Glossary
  Term, Glossary Language Line, Glossary Field, Glossary Table Heading, header, footer, and the character styles
  Glossary Language (small capitals), Glossary Label (italic, grey), Glossary Term Inline, Glossary Forbidden (struck
  through) and Hyperlink.  The cover is a section of its own without header or footer; the contents a TOC field over
  Heading 1 whose result is the letters as links to their bookmarks, with UpdateFieldsOnOpen so Word adds the page
  numbers.  Letters in runs of the same letter, each a Heading 1 with a bookmark (and a page break before when asked).
  Dictionary: the heading term, entry fields and pictures, each language's line (its name, the terms, a forbidden one
  struck and marked), term and language fields and pictures.  Table: a grid with a repeated heading row in the colour,
  rows that don't split, terms per language on lines, field columns.  Every run carries its language (`w:lang`, bidi
  or East Asian); right-to-left paragraphs and runs are marked `bidi` and `rtl`.  Pictures inline, sized from their
  headers (`ImageSize`: PNG, JPEG, GIF, BMP), at most 300 pixels wide (220 on the cover).  The page size, orientation
  and margins on each section; the header (title · customer) and the footer (Page {0} with a PAGE field) on the last.
- Tests (`GlossaryTests`): the content (languages, sort, letters, fields, forbidden, a filter, a count); a dictionary
  document valid by `OpenXmlValidator` with its cover, sections, TOC, letters, terms, right to left, the forbidden
  mark, fields, pictures, header, footer, settings and styles; a table document valid, its rows and page set-up, no
  header, footer or settings; letters and `Clone`.

### 9.23 Change history (`Storage/History.cs`, `Storage/TtbTermbase.History.cs`, `Exchange/TableExport.cs`, #20)

Every add, change and delete Vocabula makes in a `.ttb`, recorded in the file in a table of Vocabula's own, in the same
transaction as the change, so a write that fails or is stopped records nothing.

- **When**: `TtbTermbase.RecordHistory`, off unless turned on.  The application turns it on for the `.ttb` files people
  open (`OpenTermbases.OpenTtbAsync`), not for the working copies of `.sdltb` and Trados Cloud termbases, nor for the
  termbases conversions make; Convert's merge into a master `.ttb` records.  Changes other programs make aren't seen.
- **The table** `vocabulaHistory`, made on the first recorded change (`CREATE TABLE IF NOT EXISTS`, with indexes on
  entry and number, and on time): number, entry, kind (`HistoryKind`: 1 added, 2 changed, 3 deleted), source
  (`ChangeSource`, by number: editing, batch, import, update from file, undo, restore, definition change, Assistant,
  duplicates, Extract), user, time (local, `yyyy-MM-ddTHH:mm:ss`), the entry's first term (after the change, before it for
  a delete), the languages and fields it touched (tab-separated with a tab at each end, for `instr` filters), the
  entry's stored text before the change (none for an add) and a fingerprint of its text after (the first eight bytes of
  its SHA-256; none for a delete).  The text after a change is the text before the entry's next recorded change, or the
  entry as stored now, so an add costs no text and an import of many entries stays small.
- **Recording**: each write method starts a change (`Recording`: user, time, source) inside its lock and transaction;
  `WriteEntry` reads the stored text before writing and records an add or a change, and `DeleteRows` (now used by every
  delete, `DeleteEntry` and a definition change's included) records a delete.  `UndoBatch` writes back the exact stored
  text and records that.  The source is the method's own, unless the caller set one with `TermbaseHistory.From` on its
  asynchronous flow (the Assistant's tool runs, Extract's add, Duplicates' delete).  `DeleteEntry`, `DeleteEntries` and
  `UndoBatch` take the user.  A change that alters nothing but the entry's own history (`transacGrp`) isn't listed; the
  last change's fingerprint moves on instead.  The touched languages and fields come from `EntryDiff.Between` (9.17).
- **Changes by other programs**: a column `Outside` (added to a table made without it) is set on the entry's last
  change when Vocabula records a new one and the stored text before it doesn't match that change's fingerprint.
  `History` returns each record's `Outside` (`HistoryOutside`: the user and time of the entry-level modification in the
  version after it, when that isn't the change's own, and whether the entry was deleted): for a marked change from the
  next change's text before, for an entry's newest change from the entry as stored now.  `OutsideOnly` lists only
  those (marked changes and each entry's newest, then checked).
- **Reading**: `History(HistoryQuery)` (one entry, or from and to days inclusive, user, language, field, changes by other
  programs only; newest first, limited); `HistoryUsers`; `GetHistoryVersions(id)`: the text before and after, and `ChangedOutside` when the text
  after doesn't match the fingerprint (another program changed the entry in between).
- **Restoring** (`RestoreEntry(id, text, user)`): one transaction, recorded as a restore; the entry gets the old text
  with a modification by the user, or, deleted since, is added again under its number.  Refused when another program
  has it locked.  Files are not kept in the history, so a field pointing at a file removed since keeps its name only.
- **Keeping** (`HistoryKeeping`: all, days, changes per entry; `AppSettings.HistoryKeep`, `HistoryKeepDays`,
  `HistoryKeepVersions`, Settings › General): applied as changes are recorded (an entry's oldest past the number; older
  than the days, once per write) and by `PruneHistory` when a termbase opens and when the setting changes.
- **Grouping** (`HistoryGroups.Start(time, grouping, firstDay)`): the start of the day, week (from the first day given),
  month or year a time falls in, for the window's headings.
- **Exporting** (`TableExport.Write`): a table by the file's extension, `.xlsx` through the spreadsheet writer (one sheet
  named after the title), `.csv`, or an HTML page with the interface language and direction.  The headings and cells come
  worded from the application.
- Tests (`HistoryTests`): nothing recorded with recording off; add, change and delete with their versions and touched
  languages and fields; a failed write records nothing; a save that changes nothing; another program's change noticed;
  batch, undo, the Assistant and a definition change as sources; changes followed by another program's change or delete,
  with who and when, and the filter for them; an old table given its `Outside` column; restore, also after a delete;
  keeping by changes and by days; the filters; the date groups; the export as HTML, CSV and a valid workbook.
- To check by hand: that Studio opens and works on a `.ttb` with the table.

## 10. Updates

Signed updates from multifarious.filkin.com, through the multifariousUpdates WordPress plugin, for releases made
with multifariousRelease.  Ported from Mycelia (`familyTree/Updates/`), itself from multifariousStudio.

- **Where from**: `Updates/UpdateService.cs`, `UpdateConfig`: the plugin's latest-release endpoint for the product
  slug `vocabula`, and the public keys by key id.  The key id is `ms-2026-1`, the id the publisher gave Vocabula's
  key in the plugin; it is a different key from multifariousStudio's of the same id.  A new key is added here
  before the plugin switches to it.  The private key is on the publisher's computer only.
- **Checking**: `Updates/UpdateClient.cs` asks `…/latest?channel=stable|beta&current=<version>`, with a user agent
  of "Vocabula/<version>" and nothing about the person.  A stable check is never offered a pre-release.  A release
  is Available when newer than the running version and Required when the running one is below its
  `minimumVersion`.  Downloads come only from the endpoint's own host over HTTPS.
- **Verifying**: the installer is downloaded to `%TEMP%\Vocabula\Updates\VocabulaSetup-<version>.exe` (the
  server's file name isn't signed, so it isn't used) and kept only when its size, SHA-256 and ECDSA P-256
  signature all match.  The signed message is `multifarious-update-v1`, the slug, the version, the release's
  channel, the SHA-256 (lower case) and the size, one per line; the signature is DER, Base64.  Anything that
  doesn't match deletes the file and nothing is installed.  The folder is emptied at the next start.
- **Messages**: the client holds no interface text.  It reports an `UpdateProblem` and its values, and
  `UpdateService.Describe` makes the sentence from `Strings.resx` (`Upd_Err…`), byte counts grouped in the
  interface language and other values (key ids, system messages) inserted left to right.
- **At start-up**: once the main window has loaded, a quiet check on the chosen channel, unless Settings › Updates
  says to check only when asked, `--noautoupdate` is given, or in screenshot mode.  A newer version shows the
  update notice in the top bar.  A version found earlier and not yet installed shows the notice straight away,
  without asking the server.  A failed check is logged and tried again at the next start.
- **When asked**: Menu › Check for updates…, the update notice and Settings › Updates › Check now check at once
  and say what they found (up to date, failed with the reason, or the offer).
- **The offer** (`Updates/UpdateWindow.cs`): the version, whether it is required or a beta, the date published,
  the release notes (Markdown shown formatted by `Ui/ChatText.cs`, left to right in any interface, and an https
  link to more when the release has one), and Download and Install with the size.  A progress bar shows the
  download and the check; Cancel stops it; problems are shown in the window and nothing changes.
- **Installing**: once verified, the main window closes as it always does (an entry with unsaved changes is asked
  about, and keeping it stops the update), and `App.OnExit` starts the installer with
  `/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS`.  The installer is per user, so there is no UAC
  prompt, and after a silent install it starts Vocabula again (`Vocabula.iss`).
- **Settings › Updates** (`Ui/SettingsWindow.cs`, 4.2): check at start-up or only when
  asked, stable releases or betas as well, Check now on the channel chosen (before OK), the running version and
  when it last checked.  OK saves; changing the channel forgets a version found on the other one.  Settings:
  `Updates` in settings.json (channel, automatic check, last check, the version found and whether it is required).
- **Releasing**: multifariousRelease reads the notes from `Docs/CHANGELOG_Vocabula.md`, whose sections are headed
  `## <version> - unreleased` until released, and offers to replace "unreleased" with the date.

## 11. Help

vocabula's help (#34): Markdown pages shown in its own Help window, shipped with the program, and the same pages as
HTML for the website.

- **Pages**: `vocabula/Help/en/*.md`, copied beside the program (`Help\en\`) by the build and publishing, so the
  installer ships them and they work without a network.  Contents (`index.md`), getting started, the Termbases
  workspace, opening and saving, new termbases and definitions, searching, the entry view, editing, keyboard
  shortcuts, settings, accessibility and updates.  Later features add their pages as they land.  English only for now; a page in
  `Help\<language>\` (`de`, `zh-CN`…) is used instead of the English when there is one, so translating needs no code.
  The pages are unreviewed like the interface strings, and have no pictures yet (they would date while the
  interface is still changing).
- **Markdown** (`Ui/HelpMarkdown.cs`, no WPF): `#` headings, paragraphs, `-` and `1.` lists (items may run on over
  indented lines), tables, `>` notes, and inline bold, italic, code and links.  A heading's id is its text in lower
  case with spaces as hyphens ("Termbase details" is `termbase-details`).  Links name a page and heading
  (`editing.md#cross-references`), a heading on the same page (`#contents`), or a web address.
- **The keyboard shortcuts page** has `{{shortcuts}}` where tables made from the shortcut table go (4.4): for each
  scope, every command with its shortcut now and its default, then the fixed keys.  So the list always matches the
  program, including the person's own shortcuts.
- **The Help window** (`Ui/HelpWindow.cs`): a search box (pages containing every word typed; Enter opens the first,
  Down goes into the list) and the contents on the left; Back and Forward (Alt+Left and Alt+Right, from the
  shortcut table's Help window scope) over the page on the right.  Links between pages open them in the window,
  links to a heading scroll to it, web addresses open in the browser.  Esc closes it; F1 in it shows the contents.
  One window: F1 elsewhere shows its page there.  It is owned by the main window, or stands alone when opened from a
  dialog, so the dialog neither closes it nor leaves it disabled.  It follows the theme, zoom and high contrast; in
  Arabic and Hebrew the window mirrors and English pages still read left to right.  The page is a read-only
  RichTextBox, which gives screen readers its links by name (a document viewer kept them out of the automation
  tree); Tab moves between links and Enter follows one.
- **F1** (the shortcut table's "Open help", 4.4) opens help on what is on screen (`HelpTopics`): in the main window,
  by what has the keyboard focus (the editor, the entry view, the terms list and search box, the Termbases panel, the
  details; the Assistant to its page; another workspace goes to getting started; anything else to the contents); in Settings,
  the heading of the page shown; in the New termbase and Termbase definition window, its page; in the link dialog,
  cross-references; in the update window, updates; in About, the
  contents.  Menu › Help opens it as F1 would.
- **Online**: `--export-help <folder>` (8) writes each page as HTML with the contents beside it and a stylesheet in
  vocabula's light palette, links leading to the .html files, and the shortcuts' defaults.  Uploading to
  multifarious.filkin.com is done by hand; the window gets a link to the online help once it has an address.
- **Tests** (`HelpTests`, compiling in `HelpMarkdown.cs`): every page has a title and is reachable from the contents,
  every link between pages and every heading link leads somewhere that exists, every F1 topic (and every Settings
  page's) exists, the shortcuts page has its placeholder, and the Markdown is read into the right blocks and ids.

## 12. Assistant (#18)

An AI model the person talks to in the Assistant panel, which uses vocabula's own tools on the open termbases, and the
same tools served to other programs over MCP.  Ported from Mycelia and HoboLibris, following `LLM_Assistant_Approach.md`
(beside the repositories).  `vocabula/Ai/` has no WPF, so the tests compile it in (9.9); the pane and Settings pages are
in `Ui/`, the host in `MainWindow.Assistant.cs`.  No packages: plain HTTP and `System.Text.Json`.

### 12.1 Providers (`Ai/ChatProviders.cs`, `OllamaChatProvider.cs`, `OllamaServer.cs`)

- The conversation is vocabula's own types (`UserTurn`, `AssistantTurn`, `ToolResultsTurn`); each provider turns them
  into its API's body when sending.  `UserTurn.Context` is what was on screen, sent after the person's text, labelled as
  coming from vocabula.
- **Anthropic** (Messages API): the system prompt marked `cache_control` for an hour, the last block of the last message
  for five minutes.  **OpenAI** (chat completions, `max_completion_tokens`).  **OpenAI-compatible**: the same with a
  base address, offered ready-made for Ollama, LM Studio, Azure OpenAI (its key in an `api-key` header), Google Gemini,
  Mistral and DeepSeek, or any other.  **Ollama** on this computer (port 11434) goes through its own `/api/chat`:
  context size (16,384 by default), `truncate: false`, thinking off unless chosen, streamed and drawn at most every
  150 ms.
- Models are read from the service (`ListModelsAsync`; OpenAI's chat models only), a built-in list until then.  The
  default is Anthropic's `claude-sonnet-5-5`.
- `OllamaServer` checks Ollama answers and starts `ollama serve` with no window when asked (Settings, or a request with
  Start Ollama when needed), in a job object so it ends with vocabula; one started otherwise is never stopped.  Before a
  request to Ollama the model is checked to be installed, and the installed ones are named when it isn't.

### 12.2 The request loop (`Ai/AssistantSession.cs`)

- Runs on the interface thread.  The person's message goes with the context; each step sends the system prompt, the
  conversation and the tools; a reply without tool calls ends the request; at most `MaxSteps` steps (20).
- Each tool call: `Check` first (a call that can do nothing is answered without a card); then, if the tool's policy is
  Ask (or it always asks), an approval card: Allow, Always allow (saved as the tool's policy; not offered for tools that
  always ask) or Decline (the result says nothing was done and not to try again).  Results over 40,000 characters are
  cut.
- A request that changed entries ends with **Changed in this request** (`ChangesMade`): each change's line from its
  tool, and Revert, which runs each change's undo, last first, and says why if one can't be.  With no change, a reply
  that claims one (English patterns) gets a note.
- Stop answers waiting cards as declined and every open tool call with "Cancelled by the person."; a refused request
  (no key, Ollama not running, a model not installed) is taken out of the conversation; an empty reply isn't kept and is
  said.  A service's refusal is shown with its message; one saying the conversation is too long says what to do.
- **Hosted models**: every tool in a fixed order, with `get_context` first; a system prompt that doesn't change within a
  conversation; the context on each message, kept with it.  No tool groups: with about 30 tools they cost more than
  they save (HoboLibris, 26 November 2026).
- **Models on this computer**: tools in groups (`Ai/ToolGroups.cs`): those of no group (reading, searching, showing,
  the help) and editing from the start, checking on `use_tools`; a short prompt with the context in it, the turns sent
  without it; the conversation fitted to the context (`ContextFit`: old results first, then old exchanges, then the
  current results cut); after an empty reply, one retry with a note naming each group's tools.
- The prompts' rules come from observed failures in Mycelia and HoboLibris, each with its date in a comment.

### 12.3 Tools (`Ai/Tools/`)

- `AssistantTool`: a name, a title (interface language), a description and JSON Schema (English, for the model), a
  policy, whether it changes things or always asks, its group, `Check`, `Describe` (the approval card's sentence) and
  `Run`.  `Costs` (#16) says whether a call would send requests to a hosted AI model: such a call asks whatever the
  policy and Don't ask before tools run say, and its card has no Always allow.  `ToolOutcome` carries the result, a summary, something to draw under the step (`Show`: an
  `EntryList`, each row with Open, or a `ServerMessage`, 12.9), the change's line and its undo.
- Termbases have short ids, "t-" and eight hex characters of a hash of the full path (`TermIds`); paths never reach the
  model.  A termbase may also be named by its name; with none, it is the chosen one or the only one.  A wrong id,
  language or field is refused with a sentence naming the tool that gives the right ones.
- Reading: `list_termbases`, `get_termbase` (languages, fields with types, picklists and places, filters, input
  models), `search_terms` (every search type, a language or all, a target, a filter; the pane draws up to 200 hits, the
  model gets 30), `list_entries` (alphabetical pages), `get_entry` (up to 20, as JSON: `EntryJson`), `show_entry`,
  `read_help`.
- Editing: `add_entries` and `update_entries` (up to 50; the changes are set, add or remove a field, add, change or
  remove a term, and remove a language; values are normalised to the field's type and the picklist's spelling),
  `delete_entries` (always asks), `preview_batch` and `run_batch` (9.10).  Each is built in memory and checked with
  `EntryValidator` before the card (only problems the change brings in stop it), written in one transaction, and
  reverted with `UndoBatch`.  History is by the user name in Settings.
- Checking: `find_duplicates`, `merge_entries` (always asks; conflicts settled by the kept entry or by choices),
  `run_filter`, `find_missing` (no term in a language, or a field missing at a place), `check_entries` (the editor's
  errors), `find_inconsistencies` (one source term, folded, in several entries with different target terms).
- Extraction (`ExtractTools`, group `extraction`, #16), on the Extract workspace's own `ExtractionSession` through
  `IExtractHost` (the main window, which runs work through `ExtractWorkspace.RunForTool`: busy, progress, the cost, Stop
  from the workspace or the pane; errors back to the model): `get_extraction` (sources, languages, termbase, options,
  whether a model is ready, the run's counts, reports and cost), `add_extraction_sources` (paths, folders searched for
  projects, Studio projects by name; remove), `set_extraction` (languages checked against the sources, the termbase by
  id, the options), `run_extraction` (asks with the estimate when the model's steps would go to a hosted model, and says
  when it is over the spending limit; returns the counts and the best 25), `list_candidates` (pages of 50; filter,
  state, terms in the termbase, sort), `get_candidate` (forms, translations, the termbase's terms, the draft definition,
  10 segments), `review_candidates` (accept, reject, clear, edits, merge; Revert puts back a `ReviewSnapshot`),
  `ask_model_about_candidates` (translations and base forms, or definitions; asks with the estimate for a hosted
  model), `add_accepted_to_termbase` (always asks; the fields given or chosen last; Revert with `UndoBatch` and the rows
  accepted again).  Candidates are named by `CandidateRow.Number`, their rank in the run.  Both prompts say to review
  candidates with the person and to add to a termbase only when asked.  A `SourceException` or `ChatException` in a
  tool goes back to the model as its result.
- Trados Cloud (`CloudTools`, group `cloud`, #17, 13.4) through `ICloudHost` (the main window): `list_cloud_termbases`,
  `get_cloud_termbase`, `search_cloud_termbase`, `open_cloud_termbase`, `save_to_cloud` and `upload_to_cloud` (both
  always ask: they change a shared termbase and can't be reverted), `refresh_from_cloud` (asks by default).
  `list_termbases` marks a cloud copy (`trados_cloud`, `unsaved`).  `add_extraction_sources` also takes Trados Cloud
  projects (13.5, #72).

### 12.4 Conversations (`Ai/ConversationStore.cs`)

One conversation, not one per termbase: requests often span termbases.  It is kept until New conversation (or
`/clear`), encrypted with DPAPI: the items shown and the turns sent, the context with each turn, so a reopened
conversation sends the same bytes.  Screenshot runs keep none.

### 12.5 The pane (`Ui/AssistantPane.cs`)

The model and tool count, a banner while there is no key, the conversation, and the message box with Send or Stop.
Enter sends, Shift+Enter starts a line and Esc stops: the box's own keys, as the search box's are, not commands.
Replies are formatted Markdown (`ChatText`) with Copy; tool lines are buttons that show what was sent and what came
back; approval cards, lists of entries, servers' own text and changes are named groups for screen readers; the end of a
request is said in the status bar (a live region).  Copy the conversation and New conversation (after asking) are in the
panel's header.  Replies and the person's messages read in the direction of their own text (6.2, #141).

- **A server's own text** (`ServerMessage`, #139, 12.9) is formatted as a reply is, in a frame headed "From" and the
  server's name in Settings, so it isn't taken for vocabula's or the Assistant's words, and in the text's own direction
  in any interface.  Past 50 lines or 5,000
  characters it shows its beginning, whole lines, and Show all.  The limit is high so that a caveat at the end is seldom
  hidden.  Copy the conversation and the saved conversation have the text as the server sent it.
- **Numbered lists** in `ChatText` keep their first number, on screen and in Copy: a list with blank lines between its
  items is a list for each item, and each used to start at 1 (#139).
- `--screenshot` or `--a11y-report` with `--assistant` fills the pane with an invented exchange (`AssistantSample`).

### 12.6 Settings and other programs (`Ui/SettingsWindow.Assistant.cs`, `Ai/Server/`)

- Settings › Assistant: service, address (with the ready-made ones), API key (encrypted, per service), model (with the
  service's list), Test, Ollama's context size, thinking and starting, longest answer, steps, the person's instructions,
  Don't ask before tools run, and each tool's policy.
- Settings › Other programs: the MCP server, off by default.  `McpServer` (from Mycelia) is MCP Streamable HTTP on
  127.0.0.1 only, port 47831 by default (Mycelia uses 47821).  Every request needs the bearer
  token (32 random bytes, encrypted in the settings), and a request with a web page's Origin or another Host is
  refused.  It serves `get_context` and every tool not switched off, with `readOnlyHint` and `destructiveHint` (tools
  that always ask) from the tools themselves, and the system prompt as its instructions.  Calls run on the interface
  thread through `RunForProgramAsync`: the tool's policy applies but Don't ask before tools run doesn't, the card names
  the program, and a change is listed with Revert.  Copy for Claude Desktop
  gives an entry that starts `Vocabula.exe --mcp-relay`, which reads the token from the settings; Copy for Claude Code
  gives the `claude mcp add` command with the token; New token makes another.  A port in use is said in the status bar.
- Waiting for an approval (#160).  Claude Code closes the connection after 60 seconds without an answer (measured with
  2.1.358), so a `tools/call` from a client that accepts `text/event-stream` is answered as a stream: the headers at once,
  the result as one event, and every 15 seconds meanwhile (`McpServer.KeepAlive`) a progress notification, if the client
  gave a `progressToken`, or a comment line.  Every other request, and a client that takes only JSON, gets one JSON
  answer.
- A call is cancelled by `notifications/cancelled` for it in its own session, by its connection closing (checked twice a
  second) and by DELETE of its session; it then gets no answer.  MCP advises against taking a closed connection as a
  cancellation.  vocabula does, because Claude Code gives no other sign and an answer could not be delivered later.
- Cancelling withdraws a card still waiting (`ApprovalRequest.Withdraw`): it shows that the program stopped waiting, and
  nothing is done.  A tool already allowed runs to its end, so no change is left half made; hence the two tokens of
  `IMcpServerHost.RunAsync`, `gone` and `stop`.  A card not answered within five minutes is withdrawn as "Not answered in
  time".  The program is told which it was, and only a person's Decline is reported as declined.
- The relay passes cancellations on as it does every message.  When its input ends it gives open calls two seconds, then
  ends the session, which withdraws their cards.  `App` runs it off the interface thread, which waits for it: run on
  that thread, its first await never resumed and it answered nothing.

### 12.7 Costs (`Ai/TokenCost.cs`, #16)

- The services report tokens, not costs, so the person sets prices per million tokens for each model in Settings ›
  Assistant (`AssistantSettings.Prices`, by `PriceKey`: service and model): input, output and, optionally, cached
  input.  One `Currency`, written after amounts as the person types it, and `ExtractionLimit`, the most a term
  extraction run may cost.  A model on this computer has no prices and costs nothing; the page says so.
- `TokenCost.Of`: input and cache writes at the input price, cache reads at the cached price (or the input price),
  output at the output price; null without input and output prices.  Anthropic's higher price for cache writes isn't
  counted.  `CostTally` adds up tokens and cost, with whether any request had a price and whether a hosted one had
  none ("at least" then); `TokenCost.Line` words it (`Cost_*` strings), tokens only when nothing had a price.
- The Assistant's conversation keeps its tally (`AssistantSession.Spent`, saved with the conversation as
  `SavedSpending`, cleared with it); the pane shows it under the tools line, "This conversation: …".
- Term extraction keeps a tally per run (`ExtractionModel.Spent`, 9.14); the Extract workspace's progress card shows
  an operation's share of it (4.5).
- No price (#28): when a hosted request had none and the model has none (`AssistantSession.PriceMissing`), the
  conversation's line adds "no price set for <model>" and the pane shows Set prices under it, which opens Settings.
  vocabula has no price list of its own: prices change and would be wrong.
- The busy line (#28): the pane shows the seconds a request has taken from two on, beside the busy line and not
  announced; while one of the Extract tools runs, `AssistantSession.ShowProgress` adds the Extract step to the tool's
  name ("Run extraction… AI model: finding translations, 12 of 40 requests").

### 12.8 Not built

- Measuring token use: the approach's measuring kit is kept outside the repository for when it is wanted.

### 12.9 Other MCP servers (`Ai/Mcp/`, `Ai/ToolBudget.cs`, `Ui/SettingsWindow.Mcp.cs`, `Ui/McpHelperWindow.cs`, #22)

The other direction from 12.6: the Assistant uses the tools of MCP servers the person connects (machine translation,
dictionaries, Trados, Weava).  Ported from multifariousStudio's `Core/Mcp` by way of Mycelia's `Ai/Mcp` (client, hub,
settings, browser sign-in), and from multifariousStudio's MCP Helper (setup, registry, the helper window).  What the
person sees is in the resources (`McpSrv_*`, `Mcp_*`, `McpOpt_*`, `McpHelp_*`); the hub's log, what goes to servers
and what is written for the model stay English.

- **Settings** (`AssistantSettings.McpServers`, `McpServerConfig`): per server an id (letters, digits, `_`, the start
  of its tools' names), name, on or off, and a transport: stdio (command, arguments, folder, environment) or Streamable
  HTTP (address, headers, browser sign-in).  Environment and header values, the client secret and the tokens are kept
  encrypted (`SecretStore`).  A timeout for each answer (60 s), the policy for its tools (Ask), each tool's own policy,
  and "allow tools the server marks read-only" (`annotations.readOnlyHint`).  `ImportFromJson` reads the `mcpServers`
  list of Claude Desktop, Claude Code, Cursor and VS Code.
- **The client** (`McpClient`): JSON-RPC 2.0, protocol 2025-06-18, no third-party package.  stdio: the command found on
  PATH as a command prompt would (`.cmd` and `.bat` through `cmd.exe`), one message per line, standard error kept for
  the log; closing ends the input, waits two seconds, then ends the process tree.  Streamable HTTP: every message
  POSTed, answers as JSON or server-sent events, the session id and protocol version sent back, DELETE at the end; a
  15-second connect timeout with reasons a person can act on.  Server requests are answered (ping, roots/list empty,
  anything else not supported); tools/list follows its cursor; a changed tool list is read again.
- **Browser sign-in** (`McpOAuth`): OAuth 2.1 with PKCE by the MCP authorization rules: the server's protected resource
  metadata (RFC 9728) or its 401 challenge, the authorization server's metadata (RFC 8414), the person's own client or
  one registered automatically (RFC 7591), the resource parameter (RFC 8707).  vocabula listens on
  `http://127.0.0.1:47832/callback` only while signing in (vocabula's own server is 47831).  Tokens are refreshed a
  minute before they expire and when refused, and `McpOAuth.TokensChanged` has the main window save them.
- **The hub** (`McpHub`, on `AssistantSession.Hub`): one connection per server switched on, made when the Assistant is
  first needed and brought in line after Settings › OK (`ApplyAsync`); a call to a dropped connection connects once more.
  `Refuse` (set by the main window) never connects to vocabula itself: a command that is vocabula or has `--mcp-relay`,
  or the loopback address at vocabula's own port.  Closed with the window.
- **The Assistant** (`AssistantSession.McpTools`): each connected server's tools not Off, named `server__tool` for the
  model (`AssistantTool.ModelName`: cleaned, shortened with a hash past 64), described `[server] description`, Changes
  unless read-only, approved like vocabula's own (the card says when the server calls a tool destructive); Always allow
  is kept with the server under the tool's own name.  The prompt says where they come from and that their results are
  data.
- **Parts marked for the person** (#139): a text part of an answer whose `annotations.audience` contains `user`, alone or
  with `assistant`, is shown under the step (12.5) and goes to the model too.  `McpClient.IsForPerson` is the only place
  the mark is read; a malformed mark counts as none.  `McpCallResult.ForPerson` holds the parts and `Text` stays the
  whole answer, so machine translation and translation memory don't change.  A line before the answer tells the model
  that the person has been shown the part, named by its opening words unless the whole answer is marked; it goes first
  because long results are cut at the end (12.2).  An error shows nothing, and images and resources aren't shown.  The
  MCP roadmap of 16 November 2026 considers deprecating these annotations; vocabula goes on supporting them if it does.
- **How many tools are sent**: `ToolBudget`: OpenAI and OpenAI-compatible services take at most 128 tools (a smaller
  limit a service states in its error is used for the rest of the session); a model on this computer gets vocabula's own tools, find_tools and 16
  of the servers'.  When not all fit, vocabula's own and find_tools go, then the servers' tools used or found in the
  conversation, then those whose names and descriptions best match the request; find_tools searches the rest and what it
  finds is sent from the next step.  The pane's tools line counts the servers connected and their tools.
- **Settings › MCP servers** (`SettingsWindow.Mcp.cs`): the list with each server's state; MCP Helper…, Add, Import…,
  Remove; the fields above; a header made from a user name and token (Basic) or a token (Bearer); Sign in (Stop waiting
  while it waits) and Sign out; Test connection (connects once, lists the tools for their policies, keeps a refreshed
  token); Allow all and Ask for all; the activity log.  A working copy kept by OK.
- **The MCP Helper** (`McpHelperWindow`, `McpSetup`, `McpRegistry`): the person names a server, or gives its address,
  documentation page or a configuration snippet; the helper looks it up in the MCP Registry
  (registry.modelcontextprotocol.io), asks the address how it signs in (`McpProbe`), reads its documentation, has the AI
  model (when one is set up) explain what to do, asks for the details still needed, and Fill in the settings fills in the
  chosen server when it is empty, otherwise a new one.
- **Trados Cloud accounts and Weava** (`McpTradosSignIn`, `McpPresets`, #66): a server at a web address can name a
  Trados Cloud account (`McpServerConfig.TradosAccount`, its id).  Its token is the account's client-credentials token
  (`TradosCloudClient.AccessTokenAsync`, 13.1), kept with the account and shared with the Cloud workspace, so the server
  costs no extra sign-ins; it takes the place of browser sign-in and is renewed once when the server answers 401.  A
  401 or 403 then says an administrator has to enable the account's application for the server.  The main window points
  `McpTradosSignIn.Accounts` at the saved accounts, and Settings at its working copy while it is open.
- **Weava** (`McpPresets`, `McpTradosSignIn.TokenAsync(config)`, #66, #110): a server at a host under `t2.trados.com`
  is Weava's, and connects as Weava does, not as a generic server.  It signs in with a client ID and secret alone, by
  the client-credentials grant, with the sign-in service and audience fixed (`TradosCloudClient.RequestTokenAsync`):
  either a Trados Cloud account's (which needs no account ID for this; `CloudAccount.HasCredentials`) or its own
  (`McpServerConfig.Credentials`, the secret and the token encrypted, the token kept until five minutes before it
  expires and saved through `McpOAuth.TokensChanged`).  No browser sign-in and no headers: `McpPresets.Correct` takes
  them off a Weava server when the settings load and when it is edited, keeping its tool policies.  A 401 or 403 says
  the client isn't registered for the tenant; a refused client ID and secret, missing credentials and the tenant's
  daily allowance of tool calls (`IsDailyLimit`, in an HTTP refusal, a JSON-RPC error or a tool's result) each have
  their words.  Test connection explains no tools (visibility is configuration) and absent transformation tools
  (enabled per account).  Add Weava adds `McpPresets.Weava` (read-only tools allowed, the rest Ask, the default Trados
  Cloud account if there is one) or selects the one there; in Settings the Weava server shows its own fields (what it
  is and where, Sign in with: this client ID and secret or an account) in place of the transport's.  The MCP Helper,
  given Weava's name or address, hands it to Settings without probing it.
- Tests (`McpClientTests`): importing a Claude configuration, tool policies, model names, ToolBudget and find_tools, and
  the client and hub against a stand-in Streamable HTTP server (connect, list, call, switch off, unreachable, refused;
  signed in with a Trados Cloud account's kept token, refused, the account missing), and Weava: the preset, the
  correction, its own credentials against a stand-in sign-in service (the token kept and reused, no typed header sent,
  each refusal's words), an account without an account ID, and the daily limit (`McpPresets.TestHost` makes the
  stand-in Weava's for one test).  Parts marked for the person (#139): marked, mixed, unmarked, malformed and an error
  here; what is shown, sent to the model, saved and copied in `AssistantTests`.

## 13. Trados Cloud (#17)

Through the Public API with the person's own credentials: a Trados Cloud application (Integrations › Applications)
whose service user's groups decide what vocabula can see and change.  Never through Studio's own sign-in or its
internal endpoints.  The termbase endpoints as they answer, captured from a development account, are in
`Docs/Research/Trados_Cloud_API.md`; the first survey is `Docs/Research/MultiTerm_Inventory.md` (C2).

### 13.1 Accounts and the client (`Cloud/TradosCloud.cs`, `Ui/SettingsWindow.Cloud.cs`)

- **The client** (`TradosCloudClient`, copied from multifariousStudio's `Services/TradosCloud.cs`), no WPF and no
  interface text, compiled into the tests as it is.  A client-credentials token from
  `https://sdl-prod.eu.auth0.com/oauth/token` (audience `https://api.sdl.com`), sent as a Bearer token with the account
  ID in `X-LC-Tenant` to `https://<api host>/public-api/v1/`.  The sign-in service allows 16 tokens a day for each
  application, so the token is kept, encrypted, with its client ID and expiry, and reused until five minutes before
  it expires; a new one is saved at once.  A 401 renews the token once; a second is `WrongAccount`.  Requests go one at
  a time across all accounts; a 429 waits until `X-RateLimit-Reset` when that is at most a minute away, once.  JSON
  requests time out after 60 s, file transfers after 15 minutes.  `GetAsync`, `SendJsonAsync`, `UploadAsync`
  (multipart, a `properties` part then `file`) and `DownloadAsync` (into a temporary file in the folder given, never
  over an existing file).  Requests are logged by method, path and status, without the query, token or content.
- **Problems** (6.3): `CloudException` carries a `CloudFailure`: a `CloudProblem` with its values (`NotSetUp`,
  `SignInUnreachable`, `SignInRefused`, `SignInFailed`, `NoToken`, `Unreachable`, `WrongAccount` on 401, `NotAllowed` on
  403, `NotFound` on 404, `RateLimited` on 429, `Refused` otherwise, `BadAnswer` for JSON that can't be read), the
  service's `errorCode`, the HTTP status and the `X-LC-TraceId`, which the sentence ends with.  The service's message
  and details are inserted in English.
- **Regions**: read from `https://api.cloud.trados.com/global-region/v1/regions` when Settings opens; the EU and CA
  regions known when this was written stand in when it can't be read.  The token comes from the same sign-in service
  in every region.
- **Accounts** (`AppSettings.TradosCloud`, a `CloudSettings`): a list of `CloudAccount`s (an id, the person's name for
  it, region and its API and web hosts, account ID, client ID, the secret and the token, both encrypted with DPAPI)
  and the default account.  An account is ready when it has an account ID, client ID and secret.  A changed secret,
  client ID, account ID or region forgets the token.  `Find` takes an id, a name (any case) or an account ID.
- **Settings › Trados Cloud** (4.2): what an application is and where its client ID and secret are; the accounts (name,
  then region, Default, or what it still needs), Add account, Make default, Remove account (which asks first, and
  deletes the secret and token from this computer on OK); for the chosen account its name, region, account ID, client
  ID and secret (never shown; Remove secret), and **Test the connection**: signs in and gives the service user's name,
  the host, and how many termbases and projects it can see (`users/me`, `termbases?top=1`, `projects?top=1`,
  `accounts`).  An account with no name takes the one Trados Cloud gives it.  The token it gets is kept with the
  working copy, saved by OK.  The page is a working copy like the others; Test the connection is disabled in
  screenshot mode.
- Tests (`CloudClientTests`) run the client against a stand-in for the sign-in service and the API.

### 13.2 Cloud termbases (`Cloud/CloudTermbases.cs`, `CloudMapping.cs`, `CloudTransfers.cs`, `Ui/Views/Cloud*.cs`)

- **The service** (`CloudTermbaseService`, no WPF): termbases (a hundred a request; the list gives languages but never
  fields, so a termbase is read on its own for them, `CloudTermbase.FieldsRead`), one termbase, its entry count (from
  `entries?top=1`), templates, folders (the folders above each from the top, the root left out; the root itself is
  named by the interface, not by its id) and the service user's own folder, making a termbase or a template, converting
  an `.xdt`, and the export and import jobs.  A job is asked about every second until `done`; any status but
  `queued` and `processing` is `JobFailed`, and one not done in 30 minutes `JobTooLong`.  An export is downloaded as
  soon as it is done.
- **Mapping** (`CloudMapping`), the decisions agreed for #17:
  - Download: languages named with their English names and coded as MultiTerm codes them; fields defined from the
    structure, one field for one name at several levels with one type, "Name (level)" for a name another type has at a
    higher level; a double field is Number when every exported value is whole and Text otherwise; the term's
    `systemStatus` (`SYSTEM TermStatus` in the export) goes into a term-level Text field, "Trados Cloud status".
    Entries keep their history (`AddEntries` adds none to an entry that has some), lose the export's `alternativeId`
    and user ids, and their values are converted: `true` to `√` (false is no value), dates to `yyyy-MM-dd-HH:mm:ss`.
  - Upload: a field's sub-fields become fields at its level (allowed more than once); multimedia fields are left out
    with their values; links (`xref`) are taken out of the text they are in; a language Windows doesn't know has no
    cloud code and is left out; "Trados Cloud status" goes back as the term's status.  Number becomes double, so a
    double that came down as Text goes back as text.  Each entry is written with only what the cloud's own export has
    (concept, history, fields, languages, terms), its number as the concept, which becomes the cloud entry's
    `humanReadableId`; values the cloud's way (`true`/`false`, `yyyy-MM-dd HH:mm:ss`).  What changed is counted
    (`UploadCounts`) before anything is sent.
  - Import check: the languages (by code, any case) and fields (by level and name) of a MultiTerm XML file the
    termbase doesn't have, with how many entries hold each.  TBX isn't checked.
- **Transfers** (`CloudTransfers`), files read a `conceptGrp` at a time, work files in `%LocalAppData%\Vocabula\Cloud`:
  download (the termbase read again for its fields, exported, a new `.ttb` made and filled 500 entries at a time; a
  half-made `.ttb` is deleted), upload (prepare: the MultiTerm XML written and counted; then the termbase made, the
  file imported with `overwrite`, the entries counted), import (the count before and after: the service reports
  nothing else).
- **The workspace** (`CloudWorkspace`, 4.1 panels under "Cloud"; Menu › Panels, F6 and F1 follow it):
  - Termbases: the ready accounts (the one shown last, `AppSettings.CloudAccount`, or the default), a search over the
    names, Refresh and Upload a termbase, a row per termbase (name, languages, folder) with Show details, Download as
    .ttb, Export and Import file on right-click.  Without an account, a note and Set up an account (Settings › Trados
    Cloud).
  - Termbase details: folder, entries (counted when chosen, with the fields read then), copyright, description,
    languages with flags, fields with level and type; Download as .ttb (the save dialog, then Open it now?; a `.ttb`
    open in vocabula isn't overwritten), Export (MultiTerm XML or TBX by the dialog's file type), Import file (the
    check, then `CloudImportWindow`: what would be left out, and replace, leave or merge duplicates).  Below them the
    task under way, its progress (a bar, a polite live region) and Stop, or how the last ended.  One task at a time.
  - Templates (folded the first time the workspace is shown, `AppSettings.CloudSeen`): Convert .xdt, the templates
    (Trados Cloud's, then the account's), the chosen one's languages and fields.  `CloudTemplateWindow` names a
    converted structure and saves it in a folder.
  - `CloudUploadWindow`: an open termbase or a `.ttb` file, prepared at once with what won't fit listed; name,
    description, copyright (from the termbase) and folder (the service user's own first); Upload with progress, and
    Cancel as Stop while it works.  The Termbases panel's right-click menu has Upload to Trados Cloud, which opens it
    on the Cloud workspace.
  - Screenshot mode (no settings, no sign-in) shows an invented account with termbases, templates and folders
    (`CloudSamples`), for check pictures.
  - Icons: `I.Upload` (Update's arrow turned up) and `I.Refresh`, drawn for this.
- Tests (`CloudTermbaseTests`) run the service against a stand-in answering in the captured shapes, and the mapping both
  ways on invented data.  Download, upload and a round trip (download, upload, download again: the same entries) were
  run against the development account.

### 13.3 Working copies (`Cloud/CloudCopies.cs`, `CloudEntries.cs`, `Ui/OpenTermbases.cs`, #17)

A cloud termbase opened to edit (Open in the Cloud workspace) is a working copy, as an `.sdltb` is (3): a `.ttb` made
from it, edited with the Termbases workspace as it is, its changes sent by Save to Trados Cloud.

- **Reading** (`CloudCopies.ReadAsync`): the termbase read on its own (fields), every entry listed as JSON with every part
  (`CloudTermbaseService.EntryParts`, a hundred a request, written to a work file a line each), each turned into the
  shape the cloud's export has (`CloudEntries.ToExportShape`: languages by code, fields by name, the term's status as
  `SYSTEM TermStatus`, the entry's history from `createdAt`/`createdBy` and `lastModifiedAt`/`lastModifiedBy`) and
  through the download mapping (13.2) into a new `.ttb`.  Read from JSON rather than an export: an export has no entry
  ids; JSON gives them, at the cost of history below the entry, which the cloud keeps.
- **The copy**: `%LocalAppData%\Vocabula\Cloud\Copies\<account>-<termbase>\` with `termbase.ttb` and `copy.json`
  (`CloudCopyState`): account, termbase, name, when read, the structure then (language codes and field ids), whether
  it has changes not sent, and for each entry by its number in the `.ttb`, its cloud id, the fingerprint of its content
  in the cloud (`CloudEntries.Hash`: values, languages, terms and statuses, not ids, dates or users) and of its stored
  text in the `.ttb`, as of when the two last agreed.  An entry is added here when it has no cloud id, changed when its
  stored text's fingerprint differs, deleted when its number is gone.
- **In the Termbases workspace** (`OpenTermbase.Cloud`, a `CloudSource`): its address is `trados-cloud:<account>/<termbase>`,
  remembered with the open termbases (not the recent ones) and opened again at start-up from the copy as it was.  The
  row says Trados Cloud; the details show where it is (Trados Cloud › account › name), a box like the `.sdltb` one
  (that vocabula works on a copy, when it was read, changes not saved) with Save to Trados Cloud, Refresh and, while
  one runs, Stop.  Any write to the `.ttb` but the copy's own Save and Refresh marks it changed.  Its definition can't be
  edited here (Termbase definition is disabled, with why); Upload to Trados Cloud isn't offered for it.  Closing it
  removes the copy, asking first when it has changes.
- **Save** (`CloudCopies.SaveAsync`): the structure checked first (`StructureChanged` when the cloud's languages or field
  ids aren't the copy's).  Each changed or deleted entry is read from the cloud; one whose fingerprint isn't the one
  recorded changed there since (a conflict), one not there was deleted there (gone).  Both are held back; the person is
  asked whether to write theirs over them, which saves again with `overwrite` (a gone one is made again).  Otherwise a
  changed entry is replaced by PUT, a deleted one deleted, a new one made by POST, each then read back for its new
  fingerprint.  The state is saved after every entry, so a stopped Save loses nothing.  An entry the service refuses
  (`CloudCopies.IsEntryRefusal`: `Refused` with a 4xx status, such as 409 `conflict` for the same term twice in one
  language, detail `concept.languages[0].terms[2].text: duplicate`) is left as it is in the copy, still a change, and
  listed in `CloudSaveResult.Refused` (`CloudRefusal`: the entry number and the `CloudFailure`); the other entries are
  still sent, and the copy stays marked changed.  Any other failure (sign-in, 403, 404, the rate limit, unreachable,
  5xx) ends the Save as before, the entries sent so far staying sent.  The Termbases panel adds the refused count to
  the status line and lists the first ten with the service's reason (`CloudText.Describe`); after an `overwrite`
  pass, that pass's refusals are the ones listed.  Entries go through the
  upload mapping (13.2) into JSON (`CloudEntries.ToJson`): the PUT keeps the ids of the languages the cloud entry has
  now (the service refuses one without), every value names its field's id and name, terms are made again; values of
  fields renamed on reading go back to their cloud field; values with no cloud field are counted.
- **Refresh** (`CloudCopies.RefreshAsync`): the structure checked; every entry listed; one new in the cloud is added,
  one changed there replaces the copy's when the copy hasn't changed it (else listed and kept), one deleted there is
  deleted when the copy hasn't changed it (else kept).  Values convert by the copy's field types.
- Tests (`CloudCopyTests`) run reading, local changes, Save (with conflicts, gone entries and an entry refused with
  409 for a duplicate term) and Refresh against an in-memory stand-in that holds to the service's rules for PUT.  The same was run against the development account:
  read, a change and a new entry saved, a cloud change refreshed, a change on both sides held back and then written
  over, a delete saved.

### 13.4 The Assistant's tools (`Ai/Tools/CloudTools.cs`, #17)

In the group `cloud` (12.3), through `ICloudHost`, which the main window implements: the ready accounts and the
default one, a service per account, whether a download, save or upload is under way (the Cloud workspace's or the
Termbases panel's), the working copy an open termbase is, its unsaved changes, and opening, saving and refreshing a
copy as the interface does.

- Accounts are named by the person's name for them (`account`, the default one when left out); account and client ids
  never reach the model.  Cloud termbases are named by the service's id or by name.
- `list_cloud_termbases`: the account's termbases (id, name, language codes, folder, `open_as` with the copy's termbase
  id and unsaved counts when it is open) and the accounts' names.
- `get_cloud_termbase`: languages (code and name), fields (level, type, picklist values, whether repeated), entry
  count, folder, description, `open_as`.
- `search_cloud_termbase`: the cloud's term search (`CloudTermbaseService.SearchTermsAsync`; normal, linguistic or
  fuzzy; a language by code or name, an optional target language): up to 30 hits, and the terms by language of the
  first 10 entries hit.
- `open_cloud_termbase`: opens the working copy (13.3) and shows it in the Termbases workspace; gives its termbase id,
  which every terminology tool takes.  No card: it only reads from the cloud.
- `save_to_cloud`: always asks; the card gives the termbase and the entries added, changed and deleted, and with
  `overwrite` that entries changed in the cloud since are written over.  Refused before the card when there is nothing
  to save or the copy is read-only.  Held-back entries go back to the model by entry number with a note to tell the
  person; refused ones as `refused` (entry, status and the service's reason) with a note that they weren't sent and
  need correcting.  A change line (with the refused count when there are any), no Revert.
- `refresh_from_cloud`: asks by default; entries changed on both sides go back to the model.  A change line, no Revert.
- `upload_to_cloud`: always asks; an open termbase that isn't a cloud copy, with a name and a folder by name or path
  (the service user's own when left out).  The card says what won't fit when anything doesn't.  The Cloud workspace
  shows the new termbase when it shows that account.
- A call while vocabula is already working with Trados Cloud is refused with a sentence; `CloudException` and file
  problems go back to the model as its result.  Both system prompts say changes reach Trados Cloud only with
  `save_to_cloud`, when the person asks.
- Tests (`CloudToolTests`) run the tools against the in-memory cloud of `CloudCopyTests`, with copies opened for real.

### 13.5 Trados Cloud projects as extraction sources (`Cloud/CloudProjects.cs`, `Ui/Views/ExtractSourcesPanel.Cloud.cs`, #72)

- **Projects** (`CloudProjects.ListAsync`): every project the service user sees, a hundred a request, newest first
  (`createdAt`), with status (created, inProgress, completed, archived; all are listed) and language directions.
- **Files** (`FetchAsync`): the project's target files; for each, its newest version of type bcm, read from the
  version list (the latest version can be a native file made from the translation); downloaded with
  `.../versions/{v}/download` into `%LocalAppData%\Vocabula\Cloud\Projects\<account>-<project>\` as
  `<language>-<file>-<version>.bcm.json`, unless that file is there already.  `project.json` lists the files kept;
  versions no longer the newest and files no longer in the project are removed.  Files without a bcm version are
  passed over; a project with none can't be added.
- **The source** (`CloudProjectCopy`, `ExtractionSource.FromCloud`, `SourceKind.CloudProject`): its address
  `trados-cloud-project:<account>/<project>` tells it apart; source language and target languages from the project's
  directions (those with files); its segments are a target language's files read by `BcmReader`, or for one language
  the first target language's files for their source text, as for a Studio project.  Adding a project again fetches it
  again: only changed files download.
- **The Add sources window's tab** (`ExtractSourcesWindow`, #29): the account (shown when there is more than one;
  without any, Set up closes the window and opens Settings › Trados Cloud), a search over names, Refresh, the projects
  with tick boxes and a caption (status, languages, date; wrapping).  The list is read the first time the tab is shown
  and kept by the panel (`ExtractSourcesPanel.CloudProjectsAsync`) until Refresh, another account or a change in
  Settings.  The window's Add downloads the ticked projects (`AddCloudProjectsAsync`) with Stop on its button and the
  progress and what was downloaded and kept above it; when the Assistant adds projects, the same lines show at the
  foot of the Sources panel.  Screenshot mode shows invented projects.
- **The Assistant** (12.3): `add_extraction_sources` takes `cloud_projects` by name and `cloud_account`; they go
  through `IExtractHost.AddCloudProjectsAsync`, the panel's own fetch.  `get_extraction` gives each source's kind.
- Tests (`CloudProjectTests`, and in `ExtractToolTests`) run listing, fetching (the newest bcm version, reuse, a new
  version replacing the old) and reading against a stand-in.  Against the development account: the 59 projects
  listed; a ten-file project fetched (ten downloaded, then none) and read.

## 14. Not built yet

- Changing the type of a field entries use, and moving a used field to another level (its values would have to move
  in every entry).
- Import and export definitions as catalogue objects, and more than one layout (new termbases get two filters, #53).
  Import and export themselves are MultiTerm XML (9.15), spreadsheets (9.16) and TBX, UTX and TMX (9.18), and
  updating from a changed file is 9.17.
  For comparison, a new termbase in MultiTerm 19 gets six layouts, one filter ("Source contains synonyms"), no input models, three import
  definitions (default, synchronise on entry number, synchronise on term) and seven export definitions (MultiTerm
  XML, MultiTerm 5, HTML, RTF dictionary, tab-delimited, a term list and TBX).  Whether Studio's
  viewer shows entries with Vocabula's layout is to be checked with "Vocabula sample.ttb".
- Entry views the person defines (which fields, which languages), saved by name: left out of #31 until its views
  are in use.
- Reading `.sdltb` directly through the 64-bit Access driver (3).
- Translated help pages, and the help online.
- The change history (9.23, #20): keeping the text after a change as well, so another program's change shows its own
  before and after; and whether Trados Studio writes history dates in UTC where Vocabula and MultiTerm write local
  time.
