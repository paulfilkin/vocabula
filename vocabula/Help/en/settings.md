# Settings

Open Settings with the cog in the top bar or Ctrl+,.  The pages are listed on the left: Up and Down move through them, and Ctrl+Tab and Ctrl+Shift+Tab move to the next or previous page from anywhere in the window.  **OK** keeps every page's changes; **Cancel** or Esc puts everything back.  F1 opens help on the page shown.

Settings that are chosen where they are used stay there: the workspace, the panels and their widths, the choices in the Terms panel, and the interface language (the language button in the top bar).

## General

- **Theme**: Match Windows, Light or Dark.  The theme shows at once while you choose, so you can judge it.  When a Windows contrast theme is on, vocabula follows it whatever is chosen here.
- **Theme for Light** and **Theme for Dark**: the theme each uses, the built-in one or one of your own (see [Themes](#themes)).  Match Windows uses one or the other, as Windows does.
- **Name for entry history**: written into the history of the entries you create and change.  Windows' user name to begin with.
- **Change history**: how long `.ttb` termbases keep the changes vocabula records: every change, a number of days, or a number of changes for each entry.  See [Change history](change-history.md).
- **Termbase files**: which program opens `.ttb` and `.sdltb` files, and **Use vocabula** to make it vocabula.  This changes Windows' setting at once, not on OK.  See [Opening and saving termbases](opening-and-saving.md#double-clicking-a-termbase).

## Themes

Your own colours and fonts for vocabula, to match your other tools or your company's colours, or to read more comfortably.  The page lists the built-in Light and Dark themes and your own, each with a strip of its main colours.  Choose which theme Light and Dark use on the [General](#general) page.

- **Edit…** opens one of your themes in the editor.  Double-clicking it does the same.
- **New…** asks for a name and the theme to start from, then opens the editor.  Nothing is saved until you choose Save there.
- **Duplicate** copies the theme chosen, built-in or your own, as "*name* copy".
- **Rename…** and **Delete** change your own themes.  A theme in use that you delete is replaced by the built-in one.
- **Import…** reads a theme file.  A file that isn't a vocabula theme, is damaged or sets a colour vocabula doesn't have is refused, with the reason, and nothing changes.  A theme with the same name as one of yours is imported as "*name* (2)".
- **Export…** writes the theme chosen to a file, to share or keep.  A built-in theme is written with all its colours.

The built-in themes can't be changed.  Changes on this page are saved at once: **Cancel** in Settings doesn't undo them.  Your themes are kept in `%AppData%\Vocabula\Themes`.  When a Windows contrast theme is on, vocabula uses its colours whatever theme is chosen.

### Editing a theme

The editor shows the theme's name and every colour it can set, in groups: brand and buttons, top bar, text, backgrounds and borders, highlighting, and warnings and errors; then its fonts.  Each colour has its name, where it shows, a swatch and its value.

- Click the swatch to choose the colour in Windows' colour dialog, or type its value as `#RRGGBB`.  The two top bar colours drawn over the bar are usually see-through, `#AARRGGBB`, where `AA` is how opaque.
- **Reset** puts one colour or font back to the built-in theme the theme is based on; **Reset group** and **Reset all** do the same for a group or everything.  A colour you leave alone comes from that built-in theme.
- Each change shows at once across vocabula.  **Save** keeps the theme; **Cancel** puts back what was there before.

**Fonts**: a font and a size in points, from 8 to 48, for four parts of vocabula: the **interface** (menus, buttons, lists, panels and windows), **headings**, the **terms** in the entry view and the **entry text** (field values).  Choose a font from the list of those installed, or type its name.  Smaller and larger text in each part keeps its proportion: captions shrink and grow with the interface, field names with the entry text.  Some notes and small print keep their own size, and zoom still makes everything larger or smaller.  A theme that names a font this computer doesn't have keeps the name, so it works where the font is installed, but shows the default font here, with a note.  A font left alone is vocabula's own, Segoe UI.  A theme's fonts still apply when a Windows contrast theme is on.

**Contrast**: the editor checks the colour pairs vocabula draws against WCAG AA, text at 4.5:1 and other marks such as borders and the focus frame at 3:1.  A pair below that is listed at the foot of the editor, as "*text* doesn't stand out enough from *background*", and marked beside both colours.  Under each of the two, **Try** offers the nearest darker and lighter shade of that colour that works with every colour it is paired with; click one to use it.  When no shade of a colour works, change one of the colours it is paired with instead.  Screen readers give the measured ratio with the colour's value.  You can still save the theme.

**The theme file** is a small JSON file, data only, which you can write by hand:

```json
{
  "format": "vocabula-theme",
  "version": 1,
  "name": "Harbour",
  "base": "dark",
  "colours": {
    "Brand": "#3FA7D6",
    "Surface": "#14202A"
  },
  "fonts": {
    "terms": { "family": "Atkinson Hyperlegible", "size": 21 }
  }
}
```

`base` is `light` or `dark`: the title bar and Windows' own controls follow it, and every colour the file doesn't set comes from that built-in theme.  The colours' names are vocabula's own, as an exported theme lists them.  `fonts` is optional: `interface`, `headings`, `terms` and `entry`, each with a `family`, a `size` or both.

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
