using System.Runtime.CompilerServices;
using Vocabula.Ui;

namespace Vocabula.Tests;

/// <summary>
/// The help pages (vocabula/Help/en, TDD 11) and their Markdown reader (vocabula/Ui/HelpMarkdown.cs): every page has
/// a title and is reachable from the contents, every link and every F1 topic leads somewhere that exists.
/// </summary>
public sealed class HelpTests
{
    private static string Folder([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "vocabula", "Help", "en"));

    private static Dictionary<string, string> Pages() =>
        Directory.GetFiles(Folder(), "*.md").ToDictionary(f => Path.GetFileNameWithoutExtension(f), File.ReadAllText);

    private static HashSet<string> Ids(string markdown) =>
        HelpMarkdown.Parse(markdown).OfType<HelpHeading>().Select(h => h.Id).ToHashSet();

    [Fact]
    public void Every_page_has_a_title()
    {
        var pages = Pages();
        Assert.NotEmpty(pages);
        Assert.Empty(pages.Where(p => HelpMarkdown.Parse(p.Value).FirstOrDefault() is not HelpHeading { Level: 1 }).Select(p => p.Key));
    }

    [Fact]
    public void Every_page_is_reachable_from_the_contents()
    {
        var pages = Pages();
        var reached = new HashSet<string> { HelpTopics.Contents };
        var queue = new Queue<string>(reached);
        while (queue.Count > 0)
        {
            var page = queue.Dequeue();
            foreach (var link in HelpMarkdown.Links(pages[page]))
                if (HelpMarkdown.Target(link, page) is { } t && pages.ContainsKey(t.Page) && reached.Add(t.Page)) queue.Enqueue(t.Page);
        }
        Assert.Empty(pages.Keys.Except(reached));
    }

    [Fact]
    public void Every_link_leads_to_a_page_and_heading_that_exist()
    {
        var pages = Pages();
        var broken = new List<string>();
        foreach (var (page, markdown) in pages)
        {
            foreach (var link in HelpMarkdown.Links(markdown))
            {
                if (HelpMarkdown.Target(link, page) is not { } t) continue;
                if (!pages.TryGetValue(t.Page, out var target)) broken.Add($"{page}: {link}");
                else if (t.Anchor is { } anchor && !Ids(target).Contains(anchor)) broken.Add($"{page}: {link}");
            }
        }
        Assert.Empty(broken);
    }

    [Fact]
    public void Every_help_topic_exists()
    {
        var pages = Pages();
        var topics = HelpTopics.All.Concat(HelpTopics.SettingsPages.Select(HelpTopics.SettingsPage));
        var missing = topics.Where(topic =>
        {
            var hash = topic.IndexOf('#');
            var page = hash < 0 ? topic : topic[..hash];
            return !pages.TryGetValue(page, out var markdown) || (hash >= 0 && !Ids(markdown).Contains(topic[(hash + 1)..]));
        });
        Assert.Empty(missing);
        // Every Settings page has its own heading, not the page's top.
        Assert.DoesNotContain(HelpTopics.Settings, HelpTopics.SettingsPages.Select(HelpTopics.SettingsPage));
    }

    [Fact]
    public void The_shortcuts_page_has_its_place_for_the_tables() =>
        Assert.Contains(HelpTopics.ShortcutsPlaceholder, Pages()[HelpTopics.Shortcuts]);

    [Fact]
    public void Markdown_is_read_into_blocks()
    {
        var blocks = HelpMarkdown.Parse("""
            # A title

            First line
            second line.

            - one
              more
            - two

            1. first

            > A note
            > on two lines.

            | A | B |
            |---|---|
            | 1 | 2 |
            """);
        Assert.Collection(blocks,
            b => Assert.Equal(new HelpHeading(1, "A title", "a-title"), b),
            b => Assert.Equal("First line second line.", Assert.IsType<HelpParagraph>(b).Text),
            b => Assert.Equal(["one more", "two"], Assert.IsType<HelpList>(b) is { Ordered: false } l ? l.Items : []),
            b => Assert.True(Assert.IsType<HelpList>(b).Ordered),
            b => Assert.Equal("A note on two lines.", Assert.IsType<HelpNote>(b).Text),
            b => Assert.Equal(2, Assert.IsType<HelpTable>(b) is { Header: true } t ? t.Rows.Count : 0));
    }

    [Theory]
    [InlineData("Termbase details", "termbase-details")]
    [InlineData("Saving an .sdltb", "saving-an-sdltb")]
    [InlineData("Cross-references", "cross-references")]
    [InlineData("**Bold** and `code`", "bold-and-code")]
    public void Headings_get_ids(string heading, string id) => Assert.Equal(id, HelpMarkdown.Slug(heading));

    [Fact]
    public void Link_targets_name_a_page_and_heading()
    {
        Assert.Equal(("editing", "cross-references"), HelpMarkdown.Target("editing.md#cross-references", "index"));
        Assert.Equal(("searching", (string?)null), HelpMarkdown.Target("searching.md", "index"));
        Assert.Equal(("index", "contents"), HelpMarkdown.Target("#contents", "index"));
        Assert.Null(HelpMarkdown.Target("https://example.com/", "index"));
    }
}
