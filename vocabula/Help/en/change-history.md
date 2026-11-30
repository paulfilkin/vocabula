# Change history

vocabula records every change it makes to a `.ttb` termbase: each entry added, changed or deleted, by whom, when, and what changed.  The record is kept inside the termbase file, so it travels with it.  The name recorded is the one in Settings › General.

Changes made in other programs, such as Trados Studio, are not recorded.  `.sdltb` termbases, and termbases from Trados Cloud, keep no change history: save an `.sdltb` as `.ttb` to have one.

## An entry's changes

Select **Changes** in the entry toolbar of the Terms panel.  The window lists the entry's changes, newest first: what was done (added, changed or deleted), where it was done (editing, a batch change, an import, an update from a file, an undo, a restore, a definition change, the Assistant, Duplicates or Extract), who made it and when.

## The termbase's changes

Select **Change history…** in Termbase details, or right-click a termbase in the Termbases panel.  The window lists every change, newest first, with its entry.  Narrow the list by:

- **From** and **To**: the days the changes were made, both included.
- **Person**: who made them.
- **Language**: changes to terms or fields in that language.
- **Field**: changes to that field.

- **Changed in another program**: only changes after which another program changed or deleted the entry (see below).

The newest 5,000 changes are listed; narrow the list to see older ones.

## Grouping by date

**Group by** puts the changes under a heading for each **Day** (Today, Yesterday, then the date), **Week** (This week, then the week by its first day, as your Windows region sets it), **Month** or **Year**, with the number of changes; **None** lists them without headings.  The newest group is open and the others folded.  Click a heading, or select it and press Enter, Space, Left or Right, to fold or open it.  vocabula remembers the choice.  Export includes every change listed, folded or not.

## Changes made in another program

vocabula doesn't record changes other programs make, but it notices them.  When another program, such as Trados Studio, changed or deleted an entry after one of vocabula's changes, that change has a warning line in the list: "Then changed in another program", with the name and time that program wrote into the entry when it wrote them.  It is found when vocabula next changes the entry, or, for the entry's newest change, by comparing it with the entry as it is now.

## What changed

Choose a change to see what it did, side by side: **Where** (the field, or the language and term), the value **Before** and the value **After**.  A value that went is shown in red, with "(removed)" after it; a new one in green, with "(new)" before it.

If another program changed the entry after this change, the window says so, with the name and time that program wrote into the entry as its last change: the version after the change then includes that program's changes too.

**Restore as before** puts the entry back as it was before the change, after asking.  The restore is a change of its own, so it is listed too and can be undone the same way.  A deleted entry comes back with its number.  Pictures and other files the entry had are not kept in the history: a file removed since doesn't come back.

**Show in Terms panel** shows the entry as it is now in the Terms panel and brings the main window to the front.  The History window has its own button on the taskbar to come back to.

## Exporting

**Export…** saves the changes listed as an Excel workbook, a CSV file or a web page (HTML): one row for each difference, with when, who, what, where it was done, the entry and its term, the values before and after, and whether another program changed the entry afterwards.

## How long changes are kept

Settings › General › **Change history**:

- **Keep every change** (to begin with).
- **Keep changes for** a number of **days**.
- **Keep the last** number of **changes of each entry**.

The choice applies to every `.ttb` termbase when it is opened, and to the open ones when you select OK.
