using System.Globalization;
using System.Text;
using Vocabula.Resources;

namespace Vocabula.Ui;

/// <summary>
/// The help pages (TDD 11): Markdown files in Help\&lt;language&gt;\ beside the program, shipped by the installer.  A page
/// in the interface language is used when there is one, otherwise the English.  The keyboard shortcuts page has its
/// tables made from the shortcut table (4.4) where <see cref="HelpTopics.ShortcutsPlaceholder"/> stands.
/// </summary>
public static class HelpContent
{
    public static string Folder => Path.Combine(AppContext.BaseDirectory, "Help");

    /// <summary>A page as Markdown, and the language it is written in; null when there is no such page.</summary>
    public static (string Markdown, string Language)? Load(string page, bool currentShortcuts = true)
    {
        if (page.Length == 0 || page.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || page.Contains("..", StringComparison.Ordinal)) return null;
        var culture = CultureInfo.CurrentUICulture;
        foreach (var language in new[] { culture.Name, culture.TwoLetterISOLanguageName, "en" }.Distinct())
        {
            var file = Path.Combine(Folder, language, page + ".md");
            if (!File.Exists(file)) continue;
            var text = File.ReadAllText(file);
            if (text.Contains(HelpTopics.ShortcutsPlaceholder, StringComparison.Ordinal))
                text = text.Replace(HelpTopics.ShortcutsPlaceholder, ShortcutsMarkdown(currentShortcuts));
            return (text, language);
        }
        return null;
    }

    /// <summary>The pages in the order the contents page links to them, contents first; then any not linked from it.</summary>
    public static IReadOnlyList<string> Pages()
    {
        var pages = new List<string> { HelpTopics.Contents };
        if (Load(HelpTopics.Contents) is { } contents)
            foreach (var link in HelpMarkdown.Links(contents.Markdown))
                if (HelpMarkdown.Target(link, HelpTopics.Contents) is { } t && !pages.Contains(t.Page)) pages.Add(t.Page);
        var english = Path.Combine(Folder, "en");
        if (Directory.Exists(english))
            foreach (var file in Directory.GetFiles(english, "*.md").Order(StringComparer.Ordinal))
                if (Path.GetFileNameWithoutExtension(file) is { } name && !pages.Contains(name)) pages.Add(name);
        return pages;
    }

    /// <summary>
    /// The keyboard shortcuts as tables, one per place they work: each command with its shortcut now and its default
    /// (or, for the HTML export, the defaults alone), then the fixed keys.
    /// </summary>
    public static string ShortcutsMarkdown(bool current)
    {
        var md = new StringBuilder();
        foreach (var scope in Enum.GetValues<ShortcutScope>())
        {
            md.Append("## ").AppendLine(Shortcuts.ScopeName(scope)).AppendLine();
            md.AppendLine(current
                ? $"| {Strings.Help_Command} | {Strings.Help_Shortcut} | {Strings.Help_Default} |"
                : $"| {Strings.Help_Command} | {Strings.Help_Shortcut} |");
            md.AppendLine(current ? "|---|---|---|" : "|---|---|");
            foreach (var command in ShortcutTable.Commands.Where(c => c.Scope == scope))
            {
                var @default = command.Default is { } d ? Shortcuts.Display(d) : Strings.Kb_None;
                md.AppendLine(current
                    ? $"| {Shortcuts.NameOf(command)} | {Shortcuts.Display(command.Id)} | {@default} |"
                    : $"| {Shortcuts.NameOf(command)} | {@default} |");
            }
            md.AppendLine();
        }
        md.Append("## ").AppendLine(Strings.Help_FixedKeys).AppendLine();
        md.AppendLine(Strings.Kb_FixedNote);
        return md.ToString();
    }
}
