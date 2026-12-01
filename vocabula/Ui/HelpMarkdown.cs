using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Vocabula.Ui;

/// <summary>A part of a help page (TDD 11).</summary>
public abstract record HelpBlock;

/// <summary>A heading, with the id links reach it by ("Termbase details" is "termbase-details").</summary>
public sealed record HelpHeading(int Level, string Text, string Id) : HelpBlock;

public sealed record HelpParagraph(string Text) : HelpBlock;

/// <summary>A paragraph set apart: a tip or a note ("&gt; " in the Markdown).</summary>
public sealed record HelpNote(string Text) : HelpBlock;

public sealed record HelpList(bool Ordered, IReadOnlyList<string> Items) : HelpBlock;

public sealed record HelpTable(IReadOnlyList<string[]> Rows, bool Header) : HelpBlock;

/// <summary>
/// The Markdown help pages are written in (TDD 11): # headings, paragraphs, - and 1. lists, | tables |, &gt; notes, and
/// inline **bold**, *italic*, `code` and [links](page.md#heading).  Read into blocks that the help window and the HTML
/// export each draw.  No WPF and no interface text, so the tests compile it in.
/// </summary>
public static partial class HelpMarkdown
{
    public static List<HelpBlock> Parse(string markdown)
    {
        var blocks = new List<HelpBlock>();
        var lines = (markdown ?? "").Replace("\r\n", "\n").Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].Trim();
            if (line.Length == 0) continue;

            if (Heading().Match(line) is { Success: true } h)
            {
                var text = h.Groups[2].Value.Trim();
                blocks.Add(new HelpHeading(h.Groups[1].Length, text, Slug(text)));
                continue;
            }
            if (IsTableRow(line))
            {
                var rows = new List<string>();
                while (i < lines.Length && IsTableRow(lines[i].Trim())) rows.Add(lines[i++].Trim());
                i--;
                var header = rows.Count > 1 && IsSeparator(rows[1]);
                blocks.Add(new HelpTable(rows.Where(r => !IsSeparator(r)).Select(Cells).ToList(), header));
                continue;
            }
            if (Bullet().IsMatch(line))
            {
                var ordered = char.IsDigit(line[0]);
                var items = new List<string>();
                while (i < lines.Length)
                {
                    var current = lines[i].Trim();
                    if (Bullet().Match(current) is { Success: true } item && char.IsDigit(current[0]) == ordered)
                        items.Add(item.Groups[1].Value.Trim());
                    // An item's text may go on over the next lines, indented.
                    else if (current.Length > 0 && lines[i].StartsWith(' ') && items.Count > 0 && !IsTableRow(current))
                        items[^1] += " " + current;
                    else break;
                    i++;
                }
                i--;
                blocks.Add(new HelpList(ordered, items));
                continue;
            }
            var note = line.StartsWith('>');
            var paragraph = new StringBuilder(note ? line.TrimStart('>').Trim() : line);
            // The lines of a paragraph run on until a blank line or another kind of block.
            while (i + 1 < lines.Length)
            {
                var next = lines[i + 1].Trim();
                if (next.Length == 0 || Heading().IsMatch(next) || IsTableRow(next) || Bullet().IsMatch(next) || next.StartsWith('>') != note) break;
                paragraph.Append(' ').Append(note ? next.TrimStart('>').Trim() : next);
                i++;
            }
            blocks.Add(note ? new HelpNote(paragraph.ToString()) : new HelpParagraph(paragraph.ToString()));
        }
        return blocks;
    }

    /// <summary>A heading's id: lower case, letters and digits kept, spaces and hyphens as one hyphen.</summary>
    public static string Slug(string heading)
    {
        var text = new StringBuilder();
        foreach (var c in Inline().Replace(heading, m => m.Groups["text"].Success ? m.Groups["text"].Value : m.Groups["bold"].Success ? m.Groups["bold"].Value
                     : m.Groups["italic"].Success ? m.Groups["italic"].Value : m.Groups["code"].Value).ToLower(CultureInfo.InvariantCulture))
        {
            if (char.IsLetterOrDigit(c)) text.Append(c);
            else if ((c is ' ' or '-') && text.Length > 0 && text[^1] != '-') text.Append('-');
        }
        return text.ToString().Trim('-');
    }

    /// <summary>The page's title: its first heading.</summary>
    public static string? Title(string markdown) =>
        Parse(markdown).OfType<HelpHeading>().FirstOrDefault()?.Text;

    /// <summary>Every link's target in a page: "page.md", "page.md#heading", "#heading" or an https address.</summary>
    public static IEnumerable<string> Links(string markdown) =>
        Inline().Matches(markdown ?? "").Where(m => m.Groups["target"].Success).Select(m => m.Groups["target"].Value);

    /// <summary>A link target as the page and heading it leads to; null for a web address.</summary>
    public static (string Page, string? Anchor)? Target(string target, string currentPage)
    {
        if (target.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || target.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return null;
        var hash = target.IndexOf('#');
        var page = hash < 0 ? target : target[..hash];
        var anchor = hash < 0 ? null : target[(hash + 1)..];
        if (page.EndsWith(".md", StringComparison.OrdinalIgnoreCase)) page = page[..^3];
        return (page.Length == 0 ? currentPage : page, anchor);
    }

    /// <summary>[text](target), **bold**, *italic*, `code`.</summary>
    [GeneratedRegex(@"\[(?<text>[^\]]+)\]\((?<target>[^)\s]+)\)|\*\*(?<bold>.+?)\*\*|(?<![*\w])\*(?<italic>[^*\s](?:[^*]*?[^*\s])?)\*(?![*\w])|`(?<code>[^`]+)`")]
    public static partial Regex Inline();

    [GeneratedRegex(@"^(#{1,6})\s+(.*)$")]
    private static partial Regex Heading();

    [GeneratedRegex(@"^(?:[-*]|\d+[.)])\s+(.*)$")]
    private static partial Regex Bullet();

    private static bool IsTableRow(string line) => line.StartsWith('|') && line.Length > 1 && line.IndexOf('|', 1) > 0;

    private static bool IsSeparator(string row) => Regex.IsMatch(row, @"^\|?\s*:?-{2,}:?\s*(\|\s*:?-{2,}:?\s*)*\|?$");

    private static string[] Cells(string row) => row.Trim().Trim('|').Split('|').Select(c => c.Trim()).ToArray();
}

/// <summary>
/// Where F1 leads (TDD 11): a help page, and a heading in it after "#".  The tests check that each exists.
/// </summary>
public static class HelpTopics
{
    public const string Contents = "index";
    public const string GettingStarted = "getting-started";
    public const string Workspace = "termbases-workspace";
    public const string Details = "termbases-workspace#termbase-details";
    public const string OpeningAndSaving = "opening-and-saving";
    public const string Definition = "termbase-definition";
    public const string Searching = "searching";
    public const string EntryView = "entry-view";
    public const string Editing = "editing";
    public const string Links = "editing#cross-references";
    public const string Shortcuts = "keyboard-shortcuts";
    public const string Settings = "settings";
    public const string Accessibility = "accessibility";
    public const string Updates = "updates";
    public const string Batch = "batch-changes";
    public const string Duplicates = "duplicates-and-compacting";
    public const string Readiness = "ready-for-ai";
    public const string TranslationCheck = "translation-check";
    public const string Glossary = "glossary-document";
    public const string History = "change-history";
    public const string Filters = "filters";
    public const string InputModels = "input-models";
    public const string Assistant = "assistant";
    public const string Extract = "extract";
    public const string ExtractMemory = "extract#translation-memory-matches";
    public const string Convert = "convert";
    public const string Cloud = "cloud";
    public const string ImportExport = "import-export";
    public const string ThemeEditor = "settings#editing-a-theme";

    /// <summary>The line in the keyboard shortcuts page that the shortcuts' tables take the place of.</summary>
    public const string ShortcutsPlaceholder = "{{shortcuts}}";

    /// <summary>The heading for a Settings page, by the key Settings remembers it by.</summary>
    public static string SettingsPage(string key) => key switch
    {
        "General" => Settings + "#general",
        "Themes" => Settings + "#themes",
        "Zoom" => Settings + "#zoom",
        "Accessibility" => Settings + "#accessibility",
        "EntryView" => Settings + "#entry-view",
        "Shortcuts" => Settings + "#keyboard-shortcuts",
        "Updates" => Settings + "#updates",
        "Assistant" => Assistant + "#settings",
        "OtherPrograms" => Assistant + "#other-programs",
        "McpServers" => Assistant + "#mcp-servers",
        "TradosCloud" => Settings + "#trados-cloud",
        _ => Settings,
    };

    /// <summary>The keys of Settings' pages, for the tests.</summary>
    public static readonly string[] SettingsPages = ["General", "Themes", "Zoom", "Accessibility", "EntryView", "Shortcuts", "Updates", "Assistant", "OtherPrograms", "TradosCloud"];

    public static readonly string[] All =
        [Contents, GettingStarted, Workspace, Details, OpeningAndSaving, Searching, EntryView, Editing, Links, Shortcuts, Settings, Accessibility, Updates, Assistant, Cloud, ThemeEditor];
}
