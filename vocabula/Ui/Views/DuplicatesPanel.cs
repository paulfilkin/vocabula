using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Threading;
using Vocabula.Core;
using Vocabula.Resources;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Storage;

namespace Vocabula.Ui.Views;

/// <summary>
/// Duplicate entries (#52, #93) in a panel beside the Terms panel.  One line says what counts as the same ("Entries
/// that share a term in any language, ignoring case"), and can narrow the search to a filter's entries (#53).  The
/// groups follow, each with its entries to open or delete; choosing one shows its first entry in the Terms panel, and
/// Next and Previous step through those not done.  Merge… builds the merged entry, lists the differences to choose
/// between, shows the result and saves it in one go.  Deleting and merging offer Undo in the status bar.  When the
/// termbase is written the groups are found again: a group no longer there is ticked as done, and one ticked by hand
/// stays ticked.
/// </summary>
public sealed class DuplicatesPanel : ContentControl
{
    private enum State { Open, Fixed, Marked }

    /// <summary>A group as found, kept up to date by later searches, and whether it is done.</summary>
    private sealed class Row(DuplicateGroup group)
    {
        public DuplicateGroup Group { get; set; } = group;
        public State State { get; set; }
        public ListBoxItem? Item { get; set; }
    }

    private readonly Action<OpenTermbase, int> _showEntry;
    private readonly Action<OpenTermbase, BatchUndo, string> _offerUndo;
    private readonly AppSettings _settings;

    private readonly TextBlock _name = new() { TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 8) };
    private readonly ComboBox _language = new() { Margin = new Thickness(0, 4, 6, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly ComboBox _match = new() { Margin = new Thickness(0, 4, 6, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly ComboBox _among = new() { Margin = new Thickness(0, 4, 0, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _summary = new() { TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 0) };
    private readonly TextBlock _done = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) };
    private readonly ProgressBar _progress = new() { Height = 4, Minimum = 0, Maximum = 1, Margin = new Thickness(0, 6, 0, 0), Visibility = Visibility.Hidden };
    private readonly ListBox _list = new() { BorderThickness = new Thickness(1), HorizontalContentAlignment = HorizontalAlignment.Stretch };
    private readonly Button _previous, _next;
    private readonly FrameworkElement _groupsView, _searched;
    private readonly ContentControl _body = new() { Focusable = false };
    private readonly DispatcherTimer _refind = new() { Interval = TimeSpan.FromMilliseconds(600) };

    private OpenTermbase? _open;
    private CancellationTokenSource? _finding, _refinding;
    private readonly List<Row> _rows = [];
    private Dictionary<string, int> _choices = [];
    private bool _showing;

    private TtbTermbase? Tb => _open?.Termbase;

    /// <param name="showEntry">Shows an entry of a termbase in the Terms panel.</param>
    /// <param name="offerUndo">Offers Undo for a deletion or merge in the status bar, with the words to show.</param>
    public DuplicatesPanel(Action<OpenTermbase, int> showEntry, Action<OpenTermbase, BatchUndo, string> offerUndo, AppSettings settings)
    {
        _showEntry = showEntry;
        _offerUndo = offerUndo;
        _settings = settings;
        Focusable = false;

        foreach (var (m, label) in new[] { (DuplicateMatch.Exactly, Strings.Dup_Exactly), (DuplicateMatch.IgnoringCase, Strings.Dup_IgnoringCase), (DuplicateMatch.IgnoringCaseAndAccents, Strings.Dup_IgnoringAccents) })
            _match.Items.Add(new ComboBoxItem { Content = label, Tag = m });
        _match.SelectedIndex = 1;
        AutomationProperties.SetName(_language, Strings.Batch_SlotLanguage);
        AutomationProperties.SetName(_match, Strings.Dup_SlotMatch);
        AutomationProperties.SetName(_among, Strings.Dup_SlotAmong);
        foreach (var box in new[] { _language, _match, _among })
            box.SelectionChanged += async (_, _) => { if (!_showing && _open is not null) await Find(); };

        var line = new WrapPanel();
        line.Children.Add(new TextBlock { Text = Strings.Dup_Sentence, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 6, 0) });
        line.Children.Add(_language);
        line.Children.Add(_match);
        line.Children.Add(_among);
        var lineBox = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 6, 12, 10), Child = line };
        lineBox.SetResourceReference(Border.BackgroundProperty, "BrandSoft");

        var head = new StackPanel();
        head.Children.Add(_name);
        head.Children.Add(lineBox);
        AutomationProperties.SetLiveSetting(_summary, AutomationLiveSetting.Polite);
        head.Children.Add(_summary);
        AutomationProperties.SetLiveSetting(_done, AutomationLiveSetting.Polite);
        head.Children.Add(_done);
        head.Children.Add(_progress);
        AutomationProperties.SetName(_progress, Strings.Dup_Heading);

        _list.SetResourceReference(BorderBrushProperty, "Border");
        _list.SetResourceReference(BackgroundProperty, "Surface");
        AutomationProperties.SetName(_list, Strings.Dup_Groups);
        ScrollViewer.SetHorizontalScrollBarVisibility(_list, ScrollBarVisibility.Disabled);
        _list.SelectionChanged += (_, _) =>
        {
            if (!_showing && Chosen is { } row && _open is { } open) _showEntry(open, row.Group.Entries[0]);
            UpdateSteps();
        };
        _previous = UiKit.Button("SecondaryButton", Strings.Rdy_Previous, (_, _) => Step(-1), tooltip: Strings.Dup_PreviousTip);
        _next = UiKit.Button("SecondaryButton", Strings.Rdy_Next, (_, _) => Step(1), tooltip: Strings.Dup_NextTip);
        _next.Margin = new Thickness(8, 0, 0, 0);
        var steps = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        steps.Children.Add(_previous);
        steps.Children.Add(_next);
        var groups = new DockPanel();
        DockPanel.SetDock(steps, Dock.Bottom);
        groups.Children.Add(steps);
        groups.Children.Add(_list);
        _groupsView = groups;

        var root = new DockPanel { Margin = new Thickness(14, 10, 14, 14) };
        head.Margin = new Thickness(0, 0, 0, 12);
        DockPanel.SetDock(head, Dock.Top);
        root.Children.Add(head);
        root.Children.Add(_body);
        _searched = root;

        _refind.Tick += async (_, _) => { _refind.Stop(); await Refind(); };
        Content = Empty;
    }

    private static FrameworkElement Empty => UiKit.EmptyState("Copy", Strings.Dup_EmptyTitle, Strings.Dup_EmptyText);

    /// <summary>The termbase searched, or null when none is.</summary>
    public OpenTermbase? Termbase => _open;

    /// <summary>Finds a termbase's duplicates, in any language, ignoring case; the one searched before is let go.</summary>
    public Task Start(OpenTermbase open)
    {
        if (!ReferenceEquals(open, _open))
        {
            Clear();
            _open = open;
            open.Termbase.Written += OnWritten;
            _showing = true;
            _language.Items.Clear();
            _language.Items.Add(new ComboBoxItem { Content = Strings.Batch_AnyLanguage, Tag = null });
            foreach (var l in open.Termbase.Indexes)
                _language.Items.Add(new ComboBoxItem { Content = string.Format(CultureInfo.CurrentCulture, Strings.Batch_InLanguage, LanguageManager.Data(l.Name)), Tag = l.Name });
            _language.SelectedIndex = 0;
            _among.Items.Clear();
            _among.Items.Add(new ComboBoxItem { Content = Strings.Dup_AmongAll, Tag = null });
            foreach (var f in open.Termbase.Filters().Where(f => f.CanRun))
                _among.Items.Add(new ComboBoxItem { Content = string.Format(CultureInfo.CurrentCulture, Strings.Dup_AmongFilter, LanguageManager.Data(f.Name)), Tag = f });
            _among.SelectedIndex = 0;
            _among.Visibility = _among.Items.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
            _showing = false;
            _name.Text = LanguageManager.Data(open.Summary.Name);
            Content = _searched;
        }
        return Find();
    }

    /// <summary>Stops searching and lets the termbase go: the panel is empty again.</summary>
    public void Clear()
    {
        _finding?.Cancel();
        _refinding?.Cancel();
        _refind.Stop();
        if (_open is { } open) open.Termbase.Written -= OnWritten;
        _open = null;
        _rows.Clear();
        _choices = [];
        Content = Empty;
    }

    // ---- finding ----

    private (string? Language, DuplicateMatch Match, TermbaseFilter? Filter) Settings() => (
        (_language.SelectedItem as ComboBoxItem)?.Tag as string,
        (_match.SelectedItem as ComboBoxItem)?.Tag is DuplicateMatch m ? m : DuplicateMatch.IgnoringCase,
        (_among.SelectedItem as ComboBoxItem)?.Tag as TermbaseFilter);

    private Task<List<DuplicateGroup>> Search(TtbTermbase tb, IProgress<double>? progress, CancellationToken cancel)
    {
        var (language, match, filter) = Settings();
        string? source = _settings.BrowseSource, target = _settings.BrowseTarget;
        return Task.Run(() =>
        {
            var among = filter is null ? null : tb.FilterEntries(filter.Conditions, source, target, cancel);
            return tb.FindDuplicates(language, match, progress, cancel, among);
        }, cancel);
    }

    /// <summary>Finds the groups again; ticks start again.</summary>
    internal async Task Find()
    {
        if (_open is not { } open) return;
        _refinding?.Cancel();
        _refind.Stop();
        _finding?.Cancel();
        var cancel = _finding = new CancellationTokenSource();
        _summary.Text = Strings.Dup_Looking;
        _done.Visibility = Visibility.Collapsed;
        _progress.Value = 0;
        _progress.Visibility = Visibility.Visible;
        List<DuplicateGroup> groups;
        try
        {
            groups = await Search(open.Termbase, new Progress<double>(p => _progress.Value = p), cancel.Token);
        }
        catch (OperationCanceledException) { return; }
        catch (Exception ex)
        {
            Log.Error("Finding duplicates failed.", ex);
            _summary.Text = Strings.Dup_Failed;
            _progress.Visibility = Visibility.Hidden;
            return;
        }
        if (cancel.IsCancellationRequested || !ReferenceEquals(open, _open)) return;
        _progress.Visibility = Visibility.Hidden;
        var entries = groups.SelectMany(g => g.Entries).Distinct().Count();
        _summary.Text = groups.Count == 0 ? Strings.Dup_None
            : string.Format(CultureInfo.CurrentCulture, Strings.Dup_Found, N(groups.Count), N(entries));
        _rows.Clear();
        _rows.AddRange(groups.Select(g => new Row(g)));
        _choices = [];
        ShowGroups();
    }

    private static string N(int n) => n.ToString("N0", CultureInfo.CurrentCulture);

    /// <summary>The termbase was written: the groups are found again shortly (several writes, one search).</summary>
    private void OnWritten() => Dispatcher.BeginInvoke(() =>
    {
        if (_rows.Count == 0) return;
        _refind.Stop();
        _refind.Start();
    });

    /// <summary>
    /// Finds the groups again: a group still there keeps its row with its entries as they now are; one no longer there
    /// is done; one ticked as done that is there again is open again.  Those ticked by hand stay ticked.
    /// </summary>
    private async Task Refind()
    {
        // A search under way gives new groups anyway.
        if (_open is not { } open || _rows.Count == 0 || _progress.Visibility == Visibility.Visible) return;
        _refinding?.Cancel();
        var cancel = _refinding = new CancellationTokenSource();
        List<DuplicateGroup> later;
        try
        {
            later = await Search(open.Termbase, null, cancel.Token);
        }
        catch (OperationCanceledException) { return; }
        catch (Exception ex)
        {
            Log.Error("Finding duplicates again failed.", ex);
            return;
        }
        if (cancel.IsCancellationRequested || !ReferenceEquals(open, _open)) return;
        foreach (var row in _rows)
        {
            var now = row.Group.FoundIn(later);
            if (now is not null) row.Group = now;
            if (row.State != State.Marked) row.State = now is null ? State.Fixed : State.Open;
        }
        // A merge being chosen stays on show; saving it checks the entries haven't changed meanwhile.
        ShowGroups(keepView: _body.Content != _groupsView && _rows.Count > 0);
    }

    // ---- the groups ----

    private Row? Chosen => (_list.SelectedItem as ListBoxItem)?.Tag as Row;

    /// <summary>The groups' list as they now are, on show unless <paramref name="keepView"/> keeps a merge on show.</summary>
    private void ShowGroups(bool keepView = false)
    {
        var was = Chosen;
        _showing = true;
        _list.Items.Clear();
        foreach (var row in _rows) _list.Items.Add(row.Item = GroupRow(row));
        if (was?.Item is { } item) _list.SelectedItem = item;
        _showing = false;
        UpdateCounts();
        UpdateSteps();
        if (keepView) return;
        _body.Content = _rows.Count == 0 ? UiKit.EmptyState("Copy", Strings.Dup_NoneTitle, Strings.Dup_NoneText) : _groupsView;
    }

    private void UpdateCounts()
    {
        var done = _rows.Count(r => r.State != State.Open);
        _done.Text = done == 0 ? "" : string.Format(CultureInfo.CurrentCulture, Strings.Rdy_Done, N(done), N(_rows.Count));
        _done.Visibility = done == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private static string Describe(DuplicateGroup g) =>
        $"{g.Term}, {string.Format(CultureInfo.CurrentCulture, Strings.Dup_GroupDetail, LanguageManager.Data(g.Language), g.Entries.Count)}";

    private ListBoxItem GroupRow(Row row)
    {
        var g = row.Group;
        var done = row.State != State.Open;
        var tick = new CheckBox { VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 8, 0), IsChecked = done };
        AutomationProperties.SetName(tick, string.Format(CultureInfo.CurrentCulture, Strings.Rdy_MarkName, Describe(g)));
        var title = new TextBlock { TextWrapping = TextWrapping.Wrap };
        title.Inlines.Add(new Run(g.Term) { FontWeight = FontWeights.SemiBold });
        var detail = new Run("   " + string.Format(CultureInfo.CurrentCulture, Strings.Dup_GroupDetail, LanguageManager.Data(g.Language), g.Entries.Count));
        detail.SetResourceReference(TextElement.ForegroundProperty, "Muted");
        title.Inlines.Add(detail);
        if (done) title.SetResourceReference(TextBlock.ForegroundProperty, "Muted");

        var body = new StackPanel();
        body.Children.Add(title);
        if (!done)
        {
            foreach (var id in g.Entries)
            {
                var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(-6, 2, 0, 0) };
                var open = UiKit.Button("GhostButton", string.Format(CultureInfo.CurrentCulture, Strings.Batch_SampleEntry, id), (_, _) => { if (_open is { } t) _showEntry(t, id); }, icon: "Open");
                AutomationProperties.SetName(open, string.Format(CultureInfo.CurrentCulture, Strings.Dup_OpenName, id));
                var delete = UiKit.IconButton("Trash", string.Format(CultureInfo.CurrentCulture, Strings.Dup_DeleteName, id), async (_, _) => await Delete(id));
                delete.IsEnabled = Tb?.ReadOnly == false;
                line.Children.Add(open);
                line.Children.Add(delete);
                body.Children.Add(line);
            }
            var merge = UiKit.Button("SecondaryButton", Strings.Dup_Merge, (_, _) => ShowMerge(row), icon: "Copy");
            merge.IsEnabled = g.Entries.Count > 1 && Tb?.ReadOnly == false;
            merge.HorizontalAlignment = HorizontalAlignment.Left;
            merge.Margin = new Thickness(0, 6, 0, 0);
            body.Children.Add(merge);
        }

        var content = new DockPanel();
        DockPanel.SetDock(tick, Dock.Left);
        content.Children.Add(tick);
        content.Children.Add(body);
        var item = new ListBoxItem { Content = content, Padding = new Thickness(8, 6, 8, 6), Tag = row };
        AutomationProperties.SetName(item, done ? string.Format(CultureInfo.CurrentCulture, Strings.Rdy_DoneName, Describe(g)) : Describe(g));
        tick.Click += (_, _) =>
        {
            row.State = tick.IsChecked == true ? State.Marked : State.Open;
            ShowGroups();
        };
        return item;
    }

    // ---- next and previous ----

    /// <summary>The next (or previous) group not done after the one chosen; its first entry is shown.</summary>
    private void Step(int direction)
    {
        if (Target(direction) is not { Item: { } item }) return;
        _list.SelectedItem = item;
        _list.ScrollIntoView(item);
        item.Focus();
    }

    private Row? Target(int direction)
    {
        var at = Chosen is { } chosen ? _rows.IndexOf(chosen) : -1;
        if (at < 0 && direction < 0) at = _rows.Count;
        for (var i = at + direction; i >= 0 && i < _rows.Count; i += direction)
            if (_rows[i].State == State.Open) return _rows[i];
        return null;
    }

    private void UpdateSteps()
    {
        _previous.IsEnabled = Target(-1) is not null;
        _next.IsEnabled = Target(1) is not null;
    }

    // ---- deleting ----

    private async Task Delete(int id)
    {
        if (_open is not { } open) return;
        var owner = Window.GetWindow(this);
        if (MessageDialog.Show(owner, string.Format(CultureInfo.CurrentCulture, Strings.Dup_DeleteQuestion, id), Strings.App_Name, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;
        var user = _settings.UserName;
        try
        {
            var result = await Task.Run(() =>
            {
                using var source = TermbaseHistory.From(ChangeSource.Duplicates);
                return open.Termbase.DeleteEntries([id], user);
            });
            Log.Info($"Deleted duplicate entry {id} in {System.IO.Path.GetFileName(open.Path)}.");
            _offerUndo(open, result.Undo, string.Format(CultureInfo.CurrentCulture, Strings.Dup_Deleted, id));
        }
        catch (TermbaseException ex)
        {
            MessageDialog.Show(owner, LibraryText.Describe(ex), Strings.App_Name, MessageBoxButton.OK, MessageBoxImage.Warning, MessageBoxResult.OK);
        }
    }

    // ---- merging ----

    private void ShowMerge(Row row)
    {
        if (Tb is not { } tb) return;
        var g = row.Group;
        var entries = g.Entries.Select(id => tb.GetEntry(id)).OfType<Entry>().ToList();
        if (entries.Count < 2) return;
        var result = DuplicateMerge.Build(entries, tb.Definition, _choices);
        var problems = EntryValidator.Check(result.Merged, tb.Definition).Where(p => p.IsError).ToList();

        var choices = new StackPanel();
        choices.Children.Add(UiKit.Text(string.Format(CultureInfo.CurrentCulture, Strings.Dup_MergeTitle, entries.Count, entries[0].Id), "H3"));
        choices.Children.Add(new TextBlock { Text = Strings.Dup_MergeCaption, Style = UiKit.Res<Style>("Caption"), TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.None, Margin = new Thickness(0, 4, 0, 12) });
        if (result.Conflicts.Count == 0)
            choices.Children.Add(new TextBlock { Text = Strings.Dup_NoDifferences, TextWrapping = TextWrapping.Wrap });
        foreach (var c in result.Conflicts)
        {
            var where = string.Join(" · ", new[] { c.Language, c.Term }.Where(x => x is not null).Select(x => LanguageManager.Data(x!)));
            var label = where.Length == 0 ? c.Field : $"{c.Field}   {where}";
            var group = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
            group.Children.Add(new TextBlock { Text = label, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4), TextWrapping = TextWrapping.Wrap });
            for (var i = 0; i < c.Options.Count; i++)
            {
                var at = i;
                var (entryId, value) = c.Options[i];
                var radio = new RadioButton
                {
                    Content = new TextBlock { Text = string.Format(CultureInfo.CurrentCulture, Strings.Dup_Option, value, entryId), TextWrapping = TextWrapping.Wrap },
                    GroupName = c.Key,
                    IsChecked = c.Chosen == i,
                    Margin = new Thickness(0, 2, 0, 2),
                };
                AutomationProperties.SetName(radio, string.Format(CultureInfo.CurrentCulture, Strings.Dup_Option, value, entryId));
                radio.Checked += (_, _) => { _choices[c.Key] = at; ShowMerge(row); };
                group.Children.Add(radio);
            }
            AutomationProperties.SetName(group, label);
            choices.Children.Add(group);
        }
        if (problems.Count > 0)
        {
            var warn = new TextBlock { Text = string.Format(CultureInfo.CurrentCulture, Strings.Dup_MergeProblem, EntryEditor.Message(problems[0])), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 8) };
            warn.SetResourceReference(TextBlock.ForegroundProperty, "Warning");
            choices.Children.Add(warn);
        }

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        var save = UiKit.Button("PrimaryButton", string.Format(CultureInfo.CurrentCulture, Strings.Dup_Save, entries[0].Id), async (_, _) => await SaveMerge(entries, result), icon: "Check");
        save.IsEnabled = problems.Count == 0;
        var back = UiKit.Button("SecondaryButton", Strings.Dup_Back, (_, _) => { _choices = []; ShowGroups(); });
        back.Margin = new Thickness(8, 0, 0, 0);
        buttons.Children.Add(save);
        buttons.Children.Add(back);

        // The choices above, the merged entry below, each scrolling; the buttons stay at the bottom.
        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star), MinHeight = 120 });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1.2, GridUnitType.Star), MinHeight = 120 });
        grid.Children.Add(new ScrollViewer { Content = choices, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
        var previewHead = UiKit.Text(Strings.Dup_MergedEntry.ToUpper(CultureInfo.CurrentCulture), "SectionLabel");
        previewHead.Margin = new Thickness(0, 10, 0, 4);
        Grid.SetRow(previewHead, 1);
        grid.Children.Add(previewHead);
        var preview = Viewer(tb, result.Merged, g, Strings.Dup_MergedEntry);
        Grid.SetRow(preview, 2);
        grid.Children.Add(preview);
        var view = new DockPanel();
        DockPanel.SetDock(buttons, Dock.Bottom);
        view.Children.Add(buttons);
        view.Children.Add(grid);
        _body.Content = view;
    }

    /// <summary>An entry drawn as the entry view draws it, with the shared term marked.</summary>
    private static FrameworkElement Viewer(TtbTermbase tb, Entry e, DuplicateGroup g, string name)
    {
        var options = new EntryRenderOptions { LanguageOrder = [g.Language], SourceIndex = g.Language };
        var doc = EntryRenderer.Render(e, options, tb.GetFile, _ => { });
        Mark(doc.Blocks, g.Term);
        AutomationProperties.SetName(doc, name);
        var viewer = new FlowDocumentScrollViewer { Document = doc, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, IsToolBarVisible = false, BorderThickness = new Thickness(1) };
        viewer.SetResourceReference(BorderBrushProperty, "Border");
        AutomationProperties.SetName(viewer, name);
        return viewer;
    }

    private static void Mark(BlockCollection blocks, string term)
    {
        foreach (var block in blocks)
        {
            if (block is Section s) Mark(s.Blocks, term);
            else if (block is Paragraph p && new TextRange(p.ContentStart, p.ContentEnd).Text.Trim() is { } text
                     && string.Compare(text, term, CultureInfo.CurrentCulture, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) == 0)
            {
                p.SetResourceReference(TextElement.BackgroundProperty, "Highlight");
                p.SetResourceReference(TextElement.ForegroundProperty, "OnHighlight");
            }
        }
    }

    private async Task SaveMerge(IReadOnlyList<Entry> entries, MergeResult result)
    {
        if (_open is not { } open) return;
        var keep = entries[0].Id;
        var others = entries.Skip(1).Select(e => e.Id).ToList();
        var user = _settings.UserName;
        try
        {
            Mouse.OverrideCursor = Cursors.Wait;
            var undo = await Task.Run(() => open.Termbase.MergeEntries(keep, result.Merged, others, user));
            Log.Info($"Merged entries {string.Join(", ", others)} into {keep} in {System.IO.Path.GetFileName(open.Path)}.");
            _offerUndo(open, undo, string.Format(CultureInfo.CurrentCulture, Strings.Dup_Merged, entries.Count, keep));
        }
        catch (Exception ex) when (ex is TermbaseException or EntryChangedException)
        {
            Mouse.OverrideCursor = null;
            var text = ex is TermbaseException te ? LibraryText.Describe(te) : Strings.Dup_ChangedMeanwhile;
            MessageDialog.Show(Window.GetWindow(this), text, Strings.App_Name, MessageBoxButton.OK, MessageBoxImage.Warning, MessageBoxResult.OK);
        }
        finally
        {
            Mouse.OverrideCursor = null;
        }
        _choices = [];
        ShowGroups();
    }

    /// <summary>For check pictures: the first group's merge.</summary>
    internal void ShowFirstMerge()
    {
        if (_rows.FirstOrDefault(r => r.Group.Entries.Count > 1) is { } row) ShowMerge(row);
    }
}
