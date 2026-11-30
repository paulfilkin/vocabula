using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Vocabula.Core;
using Vocabula.Resources;
using Vocabula.Terminology.Storage;

namespace Vocabula.Ui;

/// <summary>
/// Ready for AI translation (#62): the readiness check on a termbase, or on a filter's entries.  The kinds of finding
/// are listed on the left with their counts; the chosen kind's findings on the right, each with its entries to open,
/// and Change these entries… opens the Batch window on them, starting on the field concerned.  Findings about the
/// termbase as a whole offer its definition.
/// </summary>
public sealed class ReadinessWindow : Window
{
    private readonly OpenTermbase _open;
    private readonly Action<int> _showEntry;
    private readonly Func<IReadOnlyList<int>, BatchStart, bool> _changeEntries;
    private readonly Action _editDefinition;
    private readonly string? _source, _target;
    private TtbTermbase Tb => _open.Termbase;

    private readonly ComboBox _among = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _summary = new() { TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 0) };
    private readonly TextBlock _fields = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
    private readonly ProgressBar _progress = new() { Height = 4, Minimum = 0, Maximum = 1, Margin = new Thickness(0, 6, 0, 0), Visibility = Visibility.Hidden };
    private readonly ListBox _kinds = new() { BorderThickness = new Thickness(0) };
    private readonly ContentControl _right = new() { Focusable = false };
    private CancellationTokenSource? _checking;
    private ReadinessReport? _report;

    /// <param name="changeEntries">Opens the Batch window on the entries, starting on the change given; true when something changed.</param>
    /// <param name="source">The source language a filter's Source stands for (the Terms panel's), and <paramref name="target"/> its Target.</param>
    public ReadinessWindow(OpenTermbase open, Action<int> showEntry, Func<IReadOnlyList<int>, BatchStart, bool> changeEntries, Action editDefinition,
        string? source = null, string? target = null)
    {
        _open = open;
        _showEntry = showEntry;
        _changeEntries = changeEntries;
        _editDefinition = editDefinition;
        _source = source;
        _target = target;
        Title = string.Format(CultureInfo.CurrentCulture, Strings.Rdy_Title, LanguageManager.Data(open.Summary.Name));
        Width = 1100;
        Height = 740;
        MinWidth = 720;
        MinHeight = 460;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        UseLayoutRounding = true;
        FontFamily = UiKit.Res<FontFamily>("UiFont");
        FontSize = 13;
        this.Themed(BackgroundProperty, "Surface");
        this.Themed(ForegroundProperty, "Ink");
        ThemeManager.ApplyTitleBar(this);
        LanguageManager.Prepare(this);

        _among.Items.Add(new ComboBoxItem { Content = Strings.Rdy_AmongAll, Tag = null });
        foreach (var f in Tb.Filters().Where(f => f.CanRun))
            _among.Items.Add(new ComboBoxItem { Content = string.Format(CultureInfo.CurrentCulture, Strings.Rdy_AmongFilter, LanguageManager.Data(f.Name)), Tag = f });
        _among.SelectedIndex = 0;
        AutomationProperties.SetName(_among, Strings.Dup_SlotAmong);

        var head = new StackPanel();
        var heading = UiKit.Text(Strings.Rdy_Heading, "H3");
        heading.Margin = new Thickness(0, 0, 0, 6);
        head.Children.Add(heading);
        head.Children.Add(new TextBlock { Text = Strings.Rdy_Caption, Style = UiKit.Res<Style>("Caption"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) });
        if (_among.Items.Count > 1)
        {
            var line = new WrapPanel();
            line.Children.Add(new TextBlock { Text = Strings.Rdy_Check, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
            line.Children.Add(_among);
            head.Children.Add(line);
        }
        AutomationProperties.SetLiveSetting(_summary, AutomationLiveSetting.Polite);
        head.Children.Add(_summary);
        _fields.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        head.Children.Add(_fields);
        head.Children.Add(_progress);
        AutomationProperties.SetName(_progress, Strings.Rdy_Heading);

        AutomationProperties.SetName(_kinds, Strings.Rdy_Kinds);
        _kinds.SetResourceReference(BackgroundProperty, "Surface");
        _kinds.SelectionChanged += (_, _) => ShowKind();

        var columns = new Grid { Margin = new Thickness(0, 12, 0, 0) };
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(300), MinWidth = 200 });
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        columns.ColumnDefinitions.Add(new ColumnDefinition { MinWidth = 360 });
        var kindsBox = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Child = _kinds };
        kindsBox.SetResourceReference(Border.BorderBrushProperty, "Border");
        columns.Children.Add(kindsBox);
        var splitter = new GridSplitter { Width = 10, HorizontalAlignment = HorizontalAlignment.Stretch, Background = Brushes.Transparent, Focusable = false };
        Grid.SetColumn(splitter, 1);
        columns.Children.Add(splitter);
        Grid.SetColumn(_right, 2);
        columns.Children.Add(_right);

        var again = UiKit.Button("SecondaryButton", Strings.Rdy_Again, async (_, _) => await Check(), icon: "Refresh");
        var close = UiKit.Button("SecondaryButton", Strings.Batch_Close, (_, _) => Close());
        close.IsCancel = true;
        close.MinWidth = 90;
        var footer = new DockPanel { Margin = new Thickness(0, 12, 0, 0), LastChildFill = false };
        DockPanel.SetDock(close, Dock.Right);
        footer.Children.Add(close);
        footer.Children.Add(again);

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
        HelpWindow.Prepare(this, () => HelpTopics.Readiness);

        _among.SelectionChanged += async (_, _) => await Check();
        Closing += (_, _) => _checking?.Cancel();
        // Checked when it opens (unless checked already, for check pictures).
        Loaded += async (_, _) => { if (_checking is null) await Check(); _kinds.Focus(); };
    }

    // ---- checking ----

    /// <summary>Checks the termbase again, keeping the kind chosen when it is still there.</summary>
    internal async Task Check()
    {
        _checking?.Cancel();
        var cancel = _checking = new CancellationTokenSource();
        var filter = (_among.SelectedItem as ComboBoxItem)?.Tag as TermbaseFilter;
        var was = Kind;
        _summary.Text = Strings.Rdy_Checking;
        _progress.Value = 0;
        _progress.Visibility = Visibility.Visible;
        var progress = new Progress<double>(p => _progress.Value = p);
        ReadinessReport report;
        try
        {
            report = await Task.Run(() =>
            {
                var among = filter is null ? null : Tb.FilterEntries(filter.Conditions, _source, _target, cancel.Token);
                return Tb.CheckReadiness(among, progress, cancel.Token);
            }, cancel.Token);
        }
        catch (OperationCanceledException) { return; }
        catch (Exception ex)
        {
            Log.Error("The readiness check failed.", ex);
            _summary.Text = Strings.Rdy_Failed;
            _progress.Visibility = Visibility.Hidden;
            return;
        }
        if (cancel.IsCancellationRequested) return;
        _progress.Visibility = Visibility.Hidden;
        _report = report;
        string N(int n) => n.ToString("N0", CultureInfo.CurrentCulture);
        _summary.Text = report.Findings.Count == 0
            ? string.Format(CultureInfo.CurrentCulture, Strings.Rdy_None, N(report.Entries))
            : string.Format(CultureInfo.CurrentCulture, Strings.Rdy_Found, N(report.Findings.Count), N(report.Entries));
        string Field(string? name) => name is null ? Strings.Rdy_FieldNone : LanguageManager.Data(name);
        _fields.Text = string.Format(CultureInfo.CurrentCulture, Strings.Rdy_FieldsRead, Field(report.StatusField), Field(report.DefinitionField), Field(report.SubjectField));

        _kinds.Items.Clear();
        foreach (var group in report.Findings.GroupBy(f => f.Kind))
            _kinds.Items.Add(KindRow(group.Key, group.Count()));
        if (_kinds.Items.Count == 0)
        {
            _right.Content = UiKit.EmptyState("Check", Strings.Rdy_NoneTitle, Strings.Rdy_NoneText);
            return;
        }
        _kinds.SelectedItem = _kinds.Items.Cast<ListBoxItem>().FirstOrDefault(i => Equals(i.Tag, was)) ?? _kinds.Items[0];
    }

    private static ListBoxItem KindRow(ReadinessKind kind, int count)
    {
        var text = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis };
        text.Inlines.Add(new Run(Text("Rdy_" + kind + "Title")) { FontWeight = FontWeights.SemiBold });
        var detail = new Run("   " + count.ToString("N0", CultureInfo.CurrentCulture));
        detail.SetResourceReference(TextElement.ForegroundProperty, "Muted");
        text.Inlines.Add(detail);
        var item = new ListBoxItem { Content = text, Tag = kind, Padding = new Thickness(8, 5, 8, 5) };
        AutomationProperties.SetName(item, $"{Text("Rdy_" + kind + "Title")}, {count.ToString("N0", CultureInfo.CurrentCulture)}");
        return item;
    }

    private ReadinessKind? Kind => (_kinds.SelectedItem as ListBoxItem)?.Tag as ReadinessKind?;

    private static string Text(string key) => Strings.ResourceManager.GetString(key, Strings.Culture) ?? key;

    /// <summary>A finding in words: {0} the language, {1} the term, {2} its first value, {3} how many entries.</summary>
    internal static string Describe(ReadinessFinding f) => string.Format(CultureInfo.CurrentCulture, Text("Rdy_" + f.Kind),
        LanguageManager.Data(f.Language ?? ""), LanguageManager.Data(f.Term ?? ""), LanguageManager.Data(f.Values.FirstOrDefault() ?? ""), f.Entries.Count);

    /// <summary>
    /// The batch changes a kind's findings offer (#78), each with its button's text and entries: terms without a status
    /// get one added where it is missing; a status value that isn't one to use is changed where it is exactly that value,
    /// one button per value.  Variants, definitions, terms in several entries and inflected forms need a decision for each
    /// entry, so they offer none: each finding opens its entries.
    /// </summary>
    private List<(string Label, IReadOnlyList<int> Entries, BatchStart Start)> BatchesFor(ReadinessKind kind, IReadOnlyList<ReadinessFinding> findings)
    {
        static string N(int n) => n.ToString("N0", CultureInfo.CurrentCulture);
        var list = new List<(string, IReadOnlyList<int>, BatchStart)>();
        if (_report?.StatusField is not { } status) return list;
        switch (kind)
        {
            case ReadinessKind.NoStatus:
            {
                var entries = findings.SelectMany(f => f.Entries).Distinct().ToList();
                list.Add((entries.Count == 1 ? Strings.Rdy_ChangeOne : string.Format(CultureInfo.CurrentCulture, Strings.Rdy_Change, N(entries.Count)), entries,
                    new BatchStart { Verb = BatchVerb.Add, Field = status }));
                break;
            }
            case ReadinessKind.StatusNotInPicklist or ReadinessKind.StatusNotRecognised:
                foreach (var value in findings.GroupBy(f => f.Values.FirstOrDefault() ?? "", StringComparer.Ordinal).Where(g => g.Key.Length > 0))
                {
                    var entries = value.SelectMany(f => f.Entries).Distinct().ToList();
                    list.Add((string.Format(CultureInfo.CurrentCulture, entries.Count == 1 ? Strings.Rdy_ChangeValueOne : Strings.Rdy_ChangeValue, LanguageManager.Data(value.Key), N(entries.Count)), entries,
                        new BatchStart { Verb = BatchVerb.Change, Field = status, Match = new BatchMatch(MatchMode.Exactly, value.Key, MatchCase: true) }));
                }
                break;
        }
        return list;
    }

    // ---- a kind: what it means and its findings ----

    private void ShowKind()
    {
        if (Kind is not { } kind || _report is null) return;
        var findings = _report.Findings.Where(f => f.Kind == kind).ToList();
        var panel = new DockPanel();
        var top = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
        top.Children.Add(UiKit.Text(Text("Rdy_" + kind + "Title"), "H3"));
        top.Children.Add(new TextBlock { Text = Text("Rdy_" + kind + "Help"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 8) });
        var entries = findings.SelectMany(f => f.Entries).Distinct().ToList();
        if (entries.Count > 0)
        {
            var batches = new WrapPanel();
            foreach (var (label, some, start) in BatchesFor(kind, findings))
            {
                var change = UiKit.Button("PrimaryButton", label, async (_, _) => { if (_changeEntries(some, start)) await Check(); }, icon: "Edit");
                change.IsEnabled = !Tb.ReadOnly;
                change.Margin = new Thickness(0, 0, 8, 6);
                batches.Children.Add(change);
            }
            if (batches.Children.Count > 0) top.Children.Add(batches);
        }
        else
        {
            var definition = UiKit.Button("PrimaryButton", Strings.Def_Menu, (_, _) => _editDefinition(), icon: "Edit");
            definition.IsEnabled = !Tb.ReadOnly && !_open.IsCloud;
            definition.HorizontalAlignment = HorizontalAlignment.Left;
            top.Children.Add(definition);
        }
        DockPanel.SetDock(top, Dock.Top);
        panel.Children.Add(top);

        var list = new ListBox { BorderThickness = new Thickness(1), HorizontalContentAlignment = HorizontalAlignment.Stretch };
        list.SetResourceReference(BorderBrushProperty, "Border");
        list.SetResourceReference(BackgroundProperty, "Surface");
        AutomationProperties.SetName(list, Text("Rdy_" + kind + "Title"));
        VirtualizingPanel.SetIsVirtualizing(list, true);
        VirtualizingPanel.SetVirtualizationMode(list, VirtualizationMode.Recycling);
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        foreach (var f in findings) list.Items.Add(FindingRow(f));
        panel.Children.Add(list);
        _right.Content = panel;
    }

    private ListBoxItem FindingRow(ReadinessFinding f)
    {
        var row = new DockPanel();
        var buttons = new WrapPanel { VerticalAlignment = VerticalAlignment.Center, MaxWidth = 320 };
        foreach (var id in f.Entries.Take(6))
        {
            var open = UiKit.Button("GhostButton", string.Format(CultureInfo.CurrentCulture, Strings.Batch_SampleEntry, id), (_, _) => _showEntry(id), icon: "Open");
            AutomationProperties.SetName(open, string.Format(CultureInfo.CurrentCulture, Strings.Dup_OpenName, id));
            buttons.Children.Add(open);
        }
        DockPanel.SetDock(buttons, Dock.Right);
        row.Children.Add(buttons);
        var text = Describe(f);
        row.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
        var item = new ListBoxItem { Content = row, Padding = new Thickness(8, 4, 8, 4), Tag = f };
        AutomationProperties.SetName(item, text);
        return item;
    }
}
