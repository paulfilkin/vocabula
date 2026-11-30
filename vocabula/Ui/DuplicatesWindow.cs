using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Vocabula.Core;
using Vocabula.Resources;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Storage;

namespace Vocabula.Ui;

/// <summary>
/// Duplicate entries (#52): one line says what counts as the same ("Entries that share a term in any language,
/// ignoring case"); groups are listed on the left; a group's entries stand side by side on the right, each with Open
/// and Delete; Merge these entries… builds the merged entry, lists the differences to choose between, shows the result,
/// and saves it in one go.  Deleting and merging offer Undo in the status bar.  The line can narrow the search to a
/// filter's entries (#53).
/// </summary>
public sealed class DuplicatesWindow : Window
{
    private readonly OpenTermbase _open;
    private readonly string _user;
    private readonly Action<int> _showEntry;
    private readonly Action<BatchUndo, string> _offerUndo;
    private TtbTermbase Tb => _open.Termbase;

    private readonly ComboBox _language = new() { Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly ComboBox _match = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly ComboBox _among = new() { Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly string? _source, _target;
    private readonly TextBlock _summary = new() { TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 0) };
    private readonly ProgressBar _progress = new() { Height = 4, Minimum = 0, Maximum = 1, Margin = new Thickness(0, 6, 0, 0), Visibility = Visibility.Hidden };
    private readonly ListBox _groups = new() { BorderThickness = new Thickness(0) };
    private readonly ContentControl _right = new() { Focusable = false };
    private CancellationTokenSource? _finding;
    private Dictionary<string, int> _choices = [];

    /// <param name="source">The source language a filter's Source stands for (the Terms panel's), and <paramref name="target"/> its Target.</param>
    public DuplicatesWindow(OpenTermbase open, string user, Action<int> showEntry, Action<BatchUndo, string> offerUndo, string? source = null, string? target = null)
    {
        _open = open;
        _source = source;
        _target = target;
        _user = user;
        _showEntry = showEntry;
        _offerUndo = offerUndo;
        Title = string.Format(Strings.Dup_Title, LanguageManager.Data(open.Summary.Name));
        Width = 1180;
        Height = 760;
        MinWidth = 760;
        MinHeight = 480;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        UseLayoutRounding = true;
        FontFamily = UiKit.Res<FontFamily>("UiFont");
        FontSize = 13;
        this.Themed(BackgroundProperty, "Surface");
        this.Themed(ForegroundProperty, "Ink");
        ThemeManager.ApplyTitleBar(this);
        LanguageManager.Prepare(this);

        _language.Items.Add(new ComboBoxItem { Content = Strings.Batch_AnyLanguage, Tag = null });
        foreach (var l in Tb.Indexes) _language.Items.Add(new ComboBoxItem { Content = string.Format(Strings.Batch_InLanguage, LanguageManager.Data(l.Name)), Tag = l.Name });
        _language.SelectedIndex = 0;
        AutomationProperties.SetName(_language, Strings.Batch_SlotLanguage);
        foreach (var (m, label) in new[] { (DuplicateMatch.Exactly, Strings.Dup_Exactly), (DuplicateMatch.IgnoringCase, Strings.Dup_IgnoringCase), (DuplicateMatch.IgnoringCaseAndAccents, Strings.Dup_IgnoringAccents) })
            _match.Items.Add(new ComboBoxItem { Content = label, Tag = m });
        _match.SelectedIndex = 1;
        AutomationProperties.SetName(_match, Strings.Dup_SlotMatch);
        _among.Items.Add(new ComboBoxItem { Content = Strings.Dup_AmongAll, Tag = null });
        foreach (var f in Tb.Filters().Where(f => f.CanRun))
            _among.Items.Add(new ComboBoxItem { Content = string.Format(CultureInfo.CurrentCulture, Strings.Dup_AmongFilter, LanguageManager.Data(f.Name)), Tag = f });
        _among.SelectedIndex = 0;
        AutomationProperties.SetName(_among, Strings.Dup_SlotAmong);

        var line = new WrapPanel();
        line.Children.Add(new TextBlock { Text = Strings.Dup_Sentence, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0), FontSize = 14 });
        line.Children.Add(_language);
        line.Children.Add(_match);
        if (_among.Items.Count > 1) line.Children.Add(_among);
        var lineBox = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(14, 10, 14, 10), Child = line };
        lineBox.SetResourceReference(Border.BackgroundProperty, "BrandSoft");

        var head = new StackPanel();
        var heading = UiKit.Text(Strings.Dup_Heading, "H3");
        heading.Margin = new Thickness(0, 0, 0, 10);
        head.Children.Add(heading);
        head.Children.Add(lineBox);
        AutomationProperties.SetLiveSetting(_summary, AutomationLiveSetting.Polite);
        head.Children.Add(_summary);
        head.Children.Add(_progress);
        AutomationProperties.SetName(_progress, Strings.Dup_Heading);

        AutomationProperties.SetName(_groups, Strings.Dup_Groups);
        VirtualizingPanel.SetIsVirtualizing(_groups, true);
        _groups.SetResourceReference(BackgroundProperty, "Surface");
        _groups.SelectionChanged += (_, _) => ShowGroup();

        var columns = new Grid { Margin = new Thickness(0, 12, 0, 0) };
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(300), MinWidth = 200 });
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        columns.ColumnDefinitions.Add(new ColumnDefinition { MinWidth = 360 });
        var groupsBox = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Child = _groups };
        groupsBox.SetResourceReference(Border.BorderBrushProperty, "Border");
        columns.Children.Add(groupsBox);
        var splitter = new GridSplitter { Width = 10, HorizontalAlignment = HorizontalAlignment.Stretch, Background = Brushes.Transparent, Focusable = false };
        Grid.SetColumn(splitter, 1);
        columns.Children.Add(splitter);
        Grid.SetColumn(_right, 2);
        columns.Children.Add(_right);

        var close = UiKit.Button("SecondaryButton", Strings.Batch_Close, (_, _) => Close());
        close.IsCancel = true;
        close.MinWidth = 90;
        var footer = new DockPanel { Margin = new Thickness(0, 12, 0, 0), LastChildFill = false };
        DockPanel.SetDock(close, Dock.Right);
        footer.Children.Add(close);

        var root = new DockPanel();
        DockPanel.SetDock(head, Dock.Top);
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(head);
        root.Children.Add(footer);
        root.Children.Add(columns);
        var frame = new Border { Padding = new Thickness(20, 16, 20, 16), Child = root };
        frame.SetResourceReference(Border.BackgroundProperty, "Surface");
        Content = frame;
        Zoom.Prepare(this);
        HelpWindow.Prepare(this, () => HelpTopics.Duplicates);

        _language.SelectionChanged += async (_, _) => await Find();
        _match.SelectionChanged += async (_, _) => await Find();
        _among.SelectionChanged += async (_, _) => await Find();
        Closing += (_, _) => _finding?.Cancel();
        // Found when it opens (unless found already, for check pictures).
        Loaded += async (_, _) => { if (_finding is null) await Find(); _groups.Focus(); };
    }

    // ---- finding ----

    /// <summary>Finds the groups again, keeping the one chosen when it is still there.</summary>
    internal async Task Find(int? keepSelected = null)
    {
        _finding?.Cancel();
        var cancel = _finding = new CancellationTokenSource();
        var language = (_language.SelectedItem as ComboBoxItem)?.Tag as string;
        var match = (_match.SelectedItem as ComboBoxItem)?.Tag is DuplicateMatch m ? m : DuplicateMatch.IgnoringCase;
        var filter = (_among.SelectedItem as ComboBoxItem)?.Tag as TermbaseFilter;
        _summary.Text = Strings.Dup_Looking;
        _progress.Value = 0;
        _progress.Visibility = Visibility.Visible;
        var progress = new Progress<double>(p => _progress.Value = p);
        List<DuplicateGroup> groups;
        try
        {
            groups = await Task.Run(() =>
            {
                var among = filter is null ? null : Tb.FilterEntries(filter.Conditions, _source, _target, cancel.Token);
                return Tb.FindDuplicates(language, match, progress, cancel.Token, among);
            }, cancel.Token);
        }
        catch (OperationCanceledException) { return; }
        catch (Exception ex)
        {
            Log.Error("Finding duplicates failed.", ex);
            _summary.Text = Strings.Dup_Failed;
            _progress.Visibility = Visibility.Hidden;
            return;
        }
        if (cancel.IsCancellationRequested) return;
        _progress.Visibility = Visibility.Hidden;
        var entries = groups.SelectMany(g => g.Entries).Distinct().Count();
        _summary.Text = groups.Count == 0 ? Strings.Dup_None
            : string.Format(CultureInfo.CurrentCulture, Strings.Dup_Found, groups.Count.ToString("N0", CultureInfo.CurrentCulture), entries.ToString("N0", CultureInfo.CurrentCulture));
        var was = keepSelected ?? _groups.SelectedIndex;
        _groups.Items.Clear();
        foreach (var g in groups) _groups.Items.Add(GroupRow(g));
        if (_groups.Items.Count > 0) _groups.SelectedIndex = Math.Clamp(was < 0 ? 0 : was, 0, _groups.Items.Count - 1);
        else _right.Content = UiKit.EmptyState("Copy", Strings.Dup_NoneTitle, Strings.Dup_NoneText);
    }

    private static ListBoxItem GroupRow(DuplicateGroup g)
    {
        var text = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis };
        text.Inlines.Add(new Run(g.Term) { FontWeight = FontWeights.SemiBold });
        var detail = new Run("   " + string.Format(CultureInfo.CurrentCulture, Strings.Dup_GroupDetail, LanguageManager.Data(g.Language), g.Entries.Count));
        detail.SetResourceReference(TextElement.ForegroundProperty, "Muted");
        text.Inlines.Add(detail);
        var item = new ListBoxItem { Content = text, Tag = g, Padding = new Thickness(8, 5, 8, 5) };
        AutomationProperties.SetName(item, $"{g.Term}, {string.Format(CultureInfo.CurrentCulture, Strings.Dup_GroupDetail, g.Language, g.Entries.Count)}");
        return item;
    }

    private DuplicateGroup? Group => (_groups.SelectedItem as ListBoxItem)?.Tag as DuplicateGroup;

    // ---- a group: its entries side by side ----

    private void ShowGroup()
    {
        _choices = [];
        if (Group is not { } g) return;
        var entries = g.Entries.Select(id => Tb.GetEntry(id)).OfType<Entry>().ToList();
        var panel = new DockPanel();
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        var merge = UiKit.Button("PrimaryButton", Strings.Dup_Merge, (_, _) => ShowMerge(g), icon: "Copy");
        merge.IsEnabled = entries.Count > 1 && !Tb.ReadOnly;
        actions.Children.Add(merge);
        DockPanel.SetDock(actions, Dock.Top);
        panel.Children.Add(actions);

        var row = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var e in entries) row.Children.Add(EntryColumn(e, g));
        panel.Children.Add(new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = row, Focusable = false });
        _right.Content = panel;
    }

    private FrameworkElement EntryColumn(Entry e, DuplicateGroup g)
    {
        var column = new DockPanel { Width = 340, Margin = new Thickness(0, 0, 10, 0) };
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        var name = string.Format(CultureInfo.CurrentCulture, Strings.Batch_SampleEntry, e.Id);
        var open = UiKit.Button("GhostButton", Strings.Dup_Open, (_, _) => _showEntry(e.Id), icon: "Open");
        AutomationProperties.SetName(open, string.Format(CultureInfo.CurrentCulture, Strings.Dup_OpenName, e.Id));
        var delete = UiKit.Button("GhostButton", Strings.Br_Delete, async (_, _) => await Delete(e.Id), icon: "Trash");
        AutomationProperties.SetName(delete, string.Format(CultureInfo.CurrentCulture, Strings.Dup_DeleteName, e.Id));
        delete.IsEnabled = !Tb.ReadOnly;
        buttons.Children.Add(open);
        buttons.Children.Add(delete);
        DockPanel.SetDock(buttons, Dock.Right);
        head.Children.Add(buttons);
        head.Children.Add(new TextBlock { Text = name, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        DockPanel.SetDock(head, Dock.Top);
        column.Children.Add(head);
        column.Children.Add(Viewer(e, g, name));
        return column;
    }

    /// <summary>An entry drawn as the entry view draws it, with the shared term marked.</summary>
    private FrameworkElement Viewer(Entry e, DuplicateGroup? g, string name)
    {
        var options = new EntryRenderOptions { LanguageOrder = g is null ? [] : [g.Language], SourceIndex = g?.Language };
        var doc = EntryRenderer.Render(e, options, Tb.GetFile, _ => { });
        if (g is not null) Mark(doc.Blocks, g.Term);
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

    private async Task Delete(int id)
    {
        if (MessageDialog.Show(this, string.Format(CultureInfo.CurrentCulture, Strings.Dup_DeleteQuestion, id), Strings.App_Name, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;
        try
        {
            var result = await Task.Run(() =>
            {
                using var source = TermbaseHistory.From(ChangeSource.Duplicates);
                return Tb.DeleteEntries([id], _user);
            });
            Log.Info($"Deleted duplicate entry {id} in {System.IO.Path.GetFileName(_open.Path)}.");
            _offerUndo(result.Undo, string.Format(CultureInfo.CurrentCulture, Strings.Dup_Deleted, id));
        }
        catch (TermbaseException ex)
        {
            MessageDialog.Show(this, LibraryText.Describe(ex), Strings.App_Name, MessageBoxButton.OK, MessageBoxImage.Warning, MessageBoxResult.OK);
        }
        await Find(_groups.SelectedIndex);
    }

    // ---- merging ----

    private void ShowMerge(DuplicateGroup g)
    {
        var entries = g.Entries.Select(id => Tb.GetEntry(id)).OfType<Entry>().ToList();
        if (entries.Count < 2) return;
        var result = DuplicateMerge.Build(entries, Tb.Definition, _choices);
        var problems = EntryValidator.Check(result.Merged, Tb.Definition).Where(p => p.IsError).ToList();

        var left = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
        left.Children.Add(UiKit.Text(string.Format(CultureInfo.CurrentCulture, Strings.Dup_MergeTitle, entries.Count, entries[0].Id), "H3"));
        left.Children.Add(new TextBlock { Text = Strings.Dup_MergeCaption, Style = UiKit.Res<Style>("Caption"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 12) });
        if (result.Conflicts.Count == 0)
            left.Children.Add(new TextBlock { Text = Strings.Dup_NoDifferences, TextWrapping = TextWrapping.Wrap });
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
                    Content = string.Format(CultureInfo.CurrentCulture, Strings.Dup_Option, value, entryId),
                    GroupName = c.Key,
                    IsChecked = c.Chosen == i,
                    Margin = new Thickness(0, 2, 0, 2),
                };
                radio.Checked += (_, _) => { _choices[c.Key] = at; ShowMerge(g); };
                group.Children.Add(radio);
            }
            AutomationProperties.SetName(group, label);
            left.Children.Add(group);
        }
        if (problems.Count > 0)
        {
            var warn = new TextBlock { Text = string.Format(CultureInfo.CurrentCulture, Strings.Dup_MergeProblem, EntryEditor.Message(problems[0])), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 8) };
            warn.SetResourceReference(TextBlock.ForegroundProperty, "Warning");
            left.Children.Add(warn);
        }
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        var save = UiKit.Button("PrimaryButton", string.Format(CultureInfo.CurrentCulture, Strings.Dup_Save, entries[0].Id), async (_, _) => await SaveMerge(g, entries, result), icon: "Check");
        save.IsEnabled = problems.Count == 0;
        var back = UiKit.Button("SecondaryButton", Strings.Dup_Back, (_, _) => ShowGroup());
        back.Margin = new Thickness(8, 0, 0, 0);
        buttons.Children.Add(save);
        buttons.Children.Add(back);
        left.Children.Add(buttons);

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 240 });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.2, GridUnitType.Star) });
        grid.Children.Add(new ScrollViewer { Content = left, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
        var preview = new DockPanel();
        var previewHead = UiKit.Text(Strings.Dup_MergedEntry.ToUpper(CultureInfo.CurrentCulture), "SectionLabel");
        DockPanel.SetDock(previewHead, Dock.Top);
        preview.Children.Add(previewHead);
        preview.Children.Add(Viewer(result.Merged, g, Strings.Dup_MergedEntry));
        Grid.SetColumn(preview, 1);
        grid.Children.Add(preview);
        _right.Content = grid;
    }

    private async Task SaveMerge(DuplicateGroup g, IReadOnlyList<Entry> entries, MergeResult result)
    {
        var keep = entries[0].Id;
        var others = entries.Skip(1).Select(e => e.Id).ToList();
        try
        {
            Mouse.OverrideCursor = Cursors.Wait;
            var undo = await Task.Run(() => Tb.MergeEntries(keep, result.Merged, others, _user));
            Log.Info($"Merged entries {string.Join(", ", others)} into {keep} in {System.IO.Path.GetFileName(_open.Path)}.");
            _offerUndo(undo, string.Format(CultureInfo.CurrentCulture, Strings.Dup_Merged, entries.Count, keep));
        }
        catch (Exception ex) when (ex is TermbaseException or EntryChangedException)
        {
            Mouse.OverrideCursor = null;
            var text = ex is TermbaseException te ? LibraryText.Describe(te) : Strings.Dup_ChangedMeanwhile;
            MessageDialog.Show(this, text, Strings.App_Name, MessageBoxButton.OK, MessageBoxImage.Warning, MessageBoxResult.OK);
        }
        finally
        {
            Mouse.OverrideCursor = null;
        }
        _choices = [];
        await Find(_groups.SelectedIndex);
    }

    /// <summary>For check pictures: the first group's merge.</summary>
    internal void ShowFirstMerge()
    {
        if (_groups.Items.Count > 0 && Group is { } g) ShowMerge(g);
    }
}
