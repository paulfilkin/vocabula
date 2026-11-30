# Settings

Open Settings with the cog in the top bar or Ctrl+,.  The pages are listed on the left: Up and Down move through them, and Ctrl+Tab and Ctrl+Shift+Tab move to the next or previous page from anywhere in the window.  **OK** keeps every page's changes; **Cancel** or Esc puts everything back.  F1 opens help on the page shown.

Settings that are chosen where they are used stay there: the workspace, the panels and their widths, the choices in the Terms panel, and the interface language (the language button in the top bar).

## General

- **Theme**: Match Windows, Light or Dark.  The theme shows at once while you choose, so you can judge it.  When a Windows contrast theme is on, vocabula follows it whatever is chosen here.
- **Name for entry history**: written into the history of the entries you create and change.  Windows' user name to begin with.
- **Change history**: how long `.ttb` termbases keep the changes vocabula records: every change, a number of days, or a number of changes for each entry.  See [Change history](change-history.md).
- **Termbase files**: which program opens `.ttb` and `.sdltb` files, and **Use vocabula** to make it vocabula.  This changes Windows' setting at once, not on OK.  See [Opening and saving termbases](opening-and-saving.md#double-clicking-a-termbase).

## Zoom

The zoom level of everything below the top bar, and of vocabula's other windows, from 50 to 300 %.  It shows at once.  **Reset to 100%** goes back.  See [Accessibility](accessibility.md#zoom).

## Accessibility

**Follow Windows' text size**: Windows' text size (Windows Settings › Accessibility › Text size) multiplies into the zoom.  On at first.  The page shows the text size Windows has now.

## Entry view

How much of an entry to show, where its entry fields go, and the other layout options: the same choices as the entry toolbar's View list and Layout menu.  See [The entry view](entry-view.md).

**Show flags beside languages** (on at first) puts a flag, or the language's code where no flag fits, beside each language wherever languages are shown.  See [Flags](entry-view.md#flags).

## Keyboard shortcuts

Every command's shortcut, to change, remove or reset.  See [Keyboard shortcuts](keyboard-shortcuts.md).

## Updates

- **When to check**: when vocabula starts, or only when you ask.
- **Which releases**: stable releases, or beta releases as well.
- **Check now** checks at once on the channel chosen.

The page shows the version running and when vocabula last checked.  See [Updates](updates.md).

## Assistant

The AI model the Assistant uses, its key, limits, your instructions and what each tool may do by itself.  See [The Assistant](assistant.md#settings).

## Other programs

Lets programs on this computer, such as Claude Desktop, use the Assistant's tools.  See [The Assistant](assistant.md#other-programs).

## Trados Cloud

The Trados Cloud accounts vocabula works in.  vocabula signs in as a Trados Cloud application, never with your own Trados sign-in: an administrator creates the application in Trados Cloud under **Integrations › Applications** for a service user, and that user's groups decide what vocabula can see and change.  The application's **API Access** tab shows its client ID and secret.

- **Add account**, then fill in:
  - **Name**: your name for the account.  Left empty, Test the connection gives it the name Trados Cloud uses.
  - **Region**: where the account is kept.
  - **Account ID**: in Trados Cloud, **Manage Account › Account Information › Trados Account ID**.
  - **Client ID** and **Client secret**: from the application's API Access tab.  Once saved, the secret field shows only its first three and last four characters; typing a new one replaces it.
- **Test the connection** signs in and shows the service user's name and how many termbases and projects it can see.
- **Make default** chooses the account used when nothing says which.  **Remove account** asks first; the account's secret and sign-in token are deleted from this computer when you click OK.

The secret and the sign-in token are kept encrypted for your Windows account and never shown again.  Trados Cloud allows 16 sign-ins a day for each application, so vocabula keeps the token and reuses it for a day.  Changing the account ID, client ID, secret or region signs in again.  The accounts are used in the [Cloud workspace](cloud.md).
