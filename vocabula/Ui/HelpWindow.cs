using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Vocabula.Resources;

namespace Vocabula.Ui;

/// <summary>
/// vocabula's help (TDD 11, #34): the contents on the left, filtered by a search box, and the page on the right.  Links
/// between pages open them here, links to a heading scroll to it, web addresses open in the browser.  Back and
/// Forward move between the pages seen.  One window: F1 elsewhere shows its page in the window already open.  Follows
/// the theme, the zoom and the interface's direction; English pages read left to right in any interface.
/// </summary>
public sealed class HelpWindow : Window
{
    private static HelpWindow? _open;

    private readonly ListBox _contents = new();
    private readonly TextBox _search = new();
    private readonly TextBlock _noResults = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(4, 8, 4, 0), Visibility = Visibility.Collapsed };
    /// <summary>
    /// The page: a read-only RichTextBox rather than a document viewer, because it gives screen readers its links (as
    /// the update window's release notes do); the viewer kept them from the automation tree.
    /// </summary>
    private readonly RichTextBox _page = new()
    {
        IsReadOnly = true,
        IsDocumentEnabled = true,
        AcceptsTab = false,
        IsReadOnlyCaretVisible = false,
        BorderThickness = new Thickness(0),
        Background = Brushes.Transparent,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
    };
    private readonly Button _back, _forward;
    private readonly List<string> _backStack = [], _forwardStack = [];
    /// <summary>Every page's Markdown and the language it is in, read once for the search box.</summary>
    private readonly Dictionary<string, (string Markdown, string Language)> _texts = [];
    private string? _current;
    private bool _quiet;

    /// <summary>The headings of the page shown, by id, to scroll to.</summary>
    private readonly Dictionary<string, Block> _anchors = [];

    /// <summary>
    /// Shows help on <paramref name="topic"/> ("page" or "page#heading"): in the window already open, or a new one.  A
    /// window left disabled by a dialog opened since (Settings) is replaced by a new one.
    /// </summary>
    public static void Open(Window? owner, string topic)
    {
        if (_open is { IsLoaded: true, IsEnabled: true } window)
        {
            if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
            window.Activate();
            window.Navigate(topic, record: true);
            return;
        }
        _open?.Close();
        // Owned by the main window only: one owned by a dialog would close with it.  Opened from a dialog, it is a window
        // of its own, which the dialog does not disable.
        var main = Application.Current.MainWindow;
        owner ??= main;
        _open = new HelpWindow { Owner = owner == main && main is { IsLoaded: true } ? main : null };
        if (_open.Owner is null) CentreOn(_open, owner);
        _open.Closed += (s, _) => { if (ReferenceEquals(_open, s)) _open = null; };
        _open.Show();
        _open.Navigate(topic, record: false);
    }

    /// <summary>
    /// A help window of its own, opened from a dialog, opens centred over that dialog, on its monitor (#44), rather than
    /// in the middle of the primary screen.
    /// </summary>
    private static void CentreOn(Window help, Window? opener)
    {
        if (opener is not { IsLoaded: true })
        {
            help.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            return;
        }
        help.WindowStartupLocation = WindowStartupLocation.Manual;
        help.Left = opener.Left + (opener.ActualWidth - help.Width) / 2;
        help.Top = Math.Max(opener.Top, opener.Top + (opener.ActualHeight - help.Height) / 2);
    }

    /// <summary>F1 in a window: help on what <paramref name="topic"/> says is on screen there.</summary>
    public static void Prepare(Window window, Func<string> topic) =>
        window.KeyDown += (_, e) => Shortcuts.Run(e, [("Window.Help", () => Open(window, topic()))]);

    private HelpWindow()
    {
        Title = Strings.Help_Title;
        Width = 980;
        Height = 720;
        MinWidth = 560;
        MinHeight = 380;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        UseLayoutRounding = true;
        UiKit.Typeface(this);
        this.Themed(BackgroundProperty, "Surface");
        this.Themed(ForegroundProperty, "Ink");
        ThemeManager.ApplyTitleBar(this);
        LanguageManager.Prepare(this);

        // Left: the search box over the contents.
        _search.ToolTip = Strings.Help_Search;
        System.Windows.Automation.AutomationProperties.SetName(_search, Strings.Help_Search);
        _search.TextChanged += (_, _) => Filter();
        _search.KeyDown += (_, e) =>
        {
            // Enter opens the first page found; Down goes into the list.
            if (e.Key == Key.Enter && _contents.Items.Cast<ListBoxItem>().FirstOrDefault(i => i.Visibility == Visibility.Visible) is { } first)
            {
                _contents.SelectedItem = first;
                e.Handled = true;
            }
            else if (e.Key == Key.Down && _contents.SelectedItem is ListBoxItem selected)
            {
                selected.Focus();
                e.Handled = true;
            }
        };
        _contents.Style = UiKit.Res<Style>("PlainList");
        System.Windows.Automation.AutomationProperties.SetName(_contents, Strings.Help_Contents);
        _contents.SelectionChanged += (_, _) =>
        {
            if (!_quiet && _contents.SelectedItem is ListBoxItem { Tag: string page }) Navigate(page, record: true);
        };
        _noResults.Text = Strings.Help_NoResults;
        _noResults.SetResourceReference(TextBlock.ForegroundProperty, "Muted");

        var left = new DockPanel { Width = 250, Margin = new Thickness(16, 14, 12, 16) };
        var searchLabel = UiKit.Text(Strings.Help_Search, "SectionLabel");
        DockPanel.SetDock(searchLabel, Dock.Top);
        left.Children.Add(searchLabel);
        DockPanel.SetDock(_search, Dock.Top);
        left.Children.Add(_search);
        DockPanel.SetDock(_noResults, Dock.Top);
        left.Children.Add(_noResults);
        var contentsLabel = UiKit.Text(Strings.Help_Contents, "SectionLabel");
        contentsLabel.Margin = new Thickness(0, 16, 0, 6);
        DockPanel.SetDock(contentsLabel, Dock.Top);
        left.Children.Add(contentsLabel);
        left.Children.Add(_contents);
        var leftBorder = new Border { Child = left, BorderThickness = new Thickness(0, 0, 1, 0) };
        leftBorder.SetResourceReference(Border.BorderBrushProperty, "Border");

        // Right: Back and Forward over the page.
        _back = Shortcuts.Show(UiKit.IconButton("ArrowLeft", Strings.Br_Back, (_, _) => Step(_backStack, _forwardStack)).Directional(), "Help.Back", Strings.Br_Back);
        _forward = Shortcuts.Show(UiKit.IconButton("ArrowRight", Strings.Br_Forward, (_, _) => Step(_forwardStack, _backStack)).Directional(), "Help.Forward", Strings.Br_Forward);
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(16, 10, 16, 0) };
        bar.Children.Add(_back);
        bar.Children.Add(_forward);
        var right = new DockPanel();
        DockPanel.SetDock(bar, Dock.Top);
        right.Children.Add(bar);
        right.Children.Add(_page);

        var root = new DockPanel();
        DockPanel.SetDock(leftBorder, Dock.Left);
        root.Children.Add(leftBorder);
        root.Children.Add(right);
        Content = root;

        foreach (var page in HelpContent.Pages())
        {
            if (HelpContent.Load(page) is not { } loaded) continue;
            _texts[page] = loaded;
            var title = HelpMarkdown.Title(loaded.Markdown) ?? page;
            var item = new ListBoxItem { Content = title, Tag = page, Padding = new Thickness(8, 5, 8, 5) };
            System.Windows.Automation.AutomationProperties.SetName(item, title);
            _contents.Items.Add(item);
        }

        KeyDown += (_, e) =>
        {
            Shortcuts.Run(e,
            [
                ("Help.Back", () => Step(_backStack, _forwardStack)),
                ("Help.Forward", () => Step(_forwardStack, _backStack)),
                ("Window.Help", () => Navigate(HelpTopics.Contents, record: true)),
            ]);
            // Esc closes, as in any of vocabula's windows that only shows something.
            if (!e.Handled && e.Key == Key.Escape)
            {
                Close();
                e.Handled = true;
            }
        };
        Zoom.Prepare(this);
        UpdateButtons();
    }

    /// <summary>Shows a page, scrolled to a heading when the topic names one.</summary>
    private void Navigate(string topic, bool record)
    {
        var hash = topic.IndexOf('#');
        var page = hash < 0 ? topic : topic[..hash];
        var anchor = hash < 0 ? null : topic[(hash + 1)..];
        if (page != _current)
        {
            if (record && _current is { } now)
            {
                _backStack.Add(now);
                _forwardStack.Clear();
            }
            Show(page);
        }
        if (anchor is not null && _anchors.TryGetValue(anchor, out var block))
            // Once laid out: the heading to the top, by its position (a RichTextBox doesn't scroll to a block itself).
            Dispatcher.BeginInvoke(() =>
            {
                var rect = block.ContentStart.GetCharacterRect(LogicalDirection.Forward);
                if (!rect.IsEmpty) _page.ScrollToVerticalOffset(Math.Max(0, _page.VerticalOffset + rect.Top - 8));
            }, System.Windows.Threading.DispatcherPriority.ContextIdle);
        else if (anchor is null)
            Dispatcher.BeginInvoke(() => _page.ScrollToHome(), System.Windows.Threading.DispatcherPriority.Loaded);
        UpdateButtons();
    }

    private void Step(List<string> from, List<string> to)
    {
        if (from.Count == 0) return;
        var page = from[^1];
        from.RemoveAt(from.Count - 1);
        if (_current is { } now) to.Add(now);
        Navigate(page, record: false);
    }

    private void UpdateButtons()
    {
        _back.IsEnabled = _backStack.Count > 0;
        _forward.IsEnabled = _forwardStack.Count > 0;
    }

    /// <summary>Draws a page, or says it is missing.</summary>
    private void Show(string page)
    {
        _current = page;
        _anchors.Clear();
        var loaded = _texts.TryGetValue(page, out var known) ? known : HelpContent.Load(page);
        var markdown = loaded?.Markdown ?? "# " + string.Format(CultureInfo.CurrentCulture, Strings.Help_Missing, page);
        var language = loaded?.Language ?? "en";
        var doc = Render(HelpMarkdown.Parse(markdown), page);
        // A page reads in its own language's direction, whatever the interface's.
        doc.FlowDirection = LanguageManager.DirectionOf(language);
        _page.Document = doc;
        System.Windows.Automation.AutomationProperties.SetName(_page, HelpMarkdown.Title(markdown) ?? page);
        System.Windows.Automation.AutomationProperties.SetName(doc, HelpMarkdown.Title(markdown) ?? page);
        _quiet = true;
        _contents.SelectedItem = _contents.Items.Cast<ListBoxItem>().FirstOrDefault(i => (string)i.Tag == page);
        _quiet = false;
    }

    /// <summary>The search box: pages whose text contains every word typed.</summary>
    private void Filter()
    {
        var words = _search.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var any = false;
        foreach (var item in _contents.Items.Cast<ListBoxItem>())
        {
            var text = _texts.TryGetValue((string)item.Tag, out var page) ? page.Markdown : "";
            var match = words.All(w => text.Contains(w, StringComparison.CurrentCultureIgnoreCase));
            item.Visibility = match ? Visibility.Visible : Visibility.Collapsed;
            any |= match;
        }
        _noResults.Visibility = any ? Visibility.Collapsed : Visibility.Visible;
    }

    // ---- drawing a page ----

    private FlowDocument Render(IEnumerable<HelpBlock> blocks, string page)
    {
        var doc = new FlowDocument
        {
            FontSize = 14,
            PagePadding = new Thickness(28, 12, 32, 32),
            TextAlignment = TextAlignment.Left,
            IsOptimalParagraphEnabled = false,
            ColumnWidth = 760,
            LineHeight = 21,
        };
        // The theme's interface and heading fonts; the help keeps its own sizes (#105).
        doc.SetResourceReference(FlowDocument.FontFamilyProperty, "UiFont");
        doc.SetResourceReference(FlowDocument.ForegroundProperty, "Ink");
        doc.SetResourceReference(FlowDocument.BackgroundProperty, "Surface");
        foreach (var block in blocks)
        {
            switch (block)
            {
                case HelpHeading h:
                    var heading = new Paragraph
                    {
                        FontWeight = FontWeights.SemiBold,
                        FontSize = h.Level switch { 1 => 24, 2 => 18, _ => 15 },
                        Margin = h.Level switch { 1 => new Thickness(0, 0, 0, 12), 2 => new Thickness(0, 20, 0, 6), _ => new Thickness(0, 14, 0, 4) },
                    };
                    if (h.Level == 1) heading.SetResourceReference(TextElement.FontFamilyProperty, "DisplayFont");
                    AddInlines(heading.Inlines, h.Text, page);
                    _anchors.TryAdd(h.Id, heading);
                    doc.Blocks.Add(heading);
                    break;
                case HelpParagraph p:
                    var paragraph = new Paragraph { Margin = new Thickness(0, 0, 0, 10) };
                    AddInlines(paragraph.Inlines, p.Text, page);
                    doc.Blocks.Add(paragraph);
                    break;
                case HelpNote n:
                    var note = new Paragraph { Margin = new Thickness(0, 2, 0, 12), Padding = new Thickness(12, 8, 12, 8), BorderThickness = new Thickness(3, 0, 0, 0) };
                    note.SetResourceReference(Block.BorderBrushProperty, "Brand");
                    note.SetResourceReference(TextElement.BackgroundProperty, "SurfaceAlt");
                    AddInlines(note.Inlines, n.Text, page);
                    doc.Blocks.Add(note);
                    break;
                case HelpList list:
                    var l = new List { MarkerStyle = list.Ordered ? TextMarkerStyle.Decimal : TextMarkerStyle.Disc, Margin = new Thickness(0, 0, 0, 10), Padding = new Thickness(22, 0, 0, 0) };
                    foreach (var text in list.Items)
                    {
                        var item = new Paragraph { Margin = new Thickness(0, 1, 0, 3) };
                        AddInlines(item.Inlines, text, page);
                        l.ListItems.Add(new ListItem(item));
                    }
                    doc.Blocks.Add(l);
                    break;
                case HelpTable t:
                    doc.Blocks.Add(Table(t, page));
                    break;
            }
        }
        return doc;
    }

    private Table Table(HelpTable t, string page)
    {
        var columns = t.Rows.Count == 0 ? 1 : t.Rows.Max(r => r.Length);
        var table = new Table { CellSpacing = 0, Margin = new Thickness(0, 2, 0, 12), BorderThickness = new Thickness(1, 1, 0, 0) };
        table.SetResourceReference(System.Windows.Documents.Table.BorderBrushProperty, "Border");
        for (var c = 0; c < columns; c++) table.Columns.Add(new TableColumn());
        var group = new TableRowGroup();
        for (var r = 0; r < t.Rows.Count; r++)
        {
            var row = new TableRow();
            var header = t.Header && r == 0;
            if (header) row.SetResourceReference(TableRow.BackgroundProperty, "SurfaceAlt");
            for (var c = 0; c < columns; c++)
            {
                var paragraph = new Paragraph { Margin = new Thickness(0) };
                if (header) paragraph.FontWeight = FontWeights.SemiBold;
                AddInlines(paragraph.Inlines, c < t.Rows[r].Length ? t.Rows[r][c] : "", page);
                var cell = new TableCell(paragraph) { Padding = new Thickness(8, 4, 8, 4), BorderThickness = new Thickness(0, 0, 1, 1) };
                cell.SetResourceReference(TableCell.BorderBrushProperty, "Border");
                row.Cells.Add(cell);
            }
            group.Rows.Add(row);
        }
        table.RowGroups.Add(group);
        return table;
    }

    private void AddInlines(InlineCollection inlines, string text, string page)
    {
        var at = 0;
        foreach (System.Text.RegularExpressions.Match m in HelpMarkdown.Inline().Matches(text))
        {
            if (m.Index > at) inlines.Add(new Run(text[at..m.Index]));
            if (m.Groups["target"].Success)
            {
                var target = m.Groups["target"].Value;
                var link = new Hyperlink(new Run(m.Groups["text"].Value));
                link.SetResourceReference(TextElement.ForegroundProperty, "Brand");
                if (HelpMarkdown.Target(target, page) is { } inside)
                {
                    var topic = inside.Anchor is null ? inside.Page : inside.Page + "#" + inside.Anchor;
                    link.Click += (_, _) => Navigate(topic, record: true);
                }
                else if (Uri.TryCreate(target, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http")
                {
                    link.ToolTip = uri.AbsoluteUri;
                    link.Click += (_, _) => Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
                }
                inlines.Add(link);
            }
            else if (m.Groups["bold"].Success)
            {
                var bold = new Bold();
                AddInlines(bold.Inlines, m.Groups["bold"].Value, page);
                inlines.Add(bold);
            }
            else if (m.Groups["italic"].Success)
            {
                var italic = new Italic();
                AddInlines(italic.Inlines, m.Groups["italic"].Value, page);
                inlines.Add(italic);
            }
            else if (m.Groups["code"].Success)
            {
                var code = new Run(m.Groups["code"].Value) { FontFamily = new FontFamily("Cascadia Mono, Consolas") };
                code.SetResourceReference(TextElement.BackgroundProperty, "SurfaceAlt");
                inlines.Add(code);
            }
            at = m.Index + m.Length;
        }
        if (at < text.Length) inlines.Add(new Run(text[at..]));
    }
}
