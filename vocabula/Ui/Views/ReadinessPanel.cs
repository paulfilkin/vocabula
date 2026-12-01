using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using Vocabula.Core;
using Vocabula.Resources;
using Vocabula.Terminology.Storage;

namespace Vocabula.Ui.Views;

/// <summary>
/// Ready for AI translation (#62, #91): the readiness check on a termbase, or on a filter's entries, in a panel beside
/// the Terms panel.  The chosen kind of finding is listed with its findings; choosing one shows its entry in the Terms
/// panel, and Next and Previous step through those not done.  When the termbase is written, the findings' entries are
/// checked again: a finding no longer found is ticked as done, and one found again is opened again.  A finding can be
/// ticked by hand too.  Change these entries… opens the Batch window on a kind's entries; findings about the termbase
/// as a whole offer its definition.
/// </summary>
public sealed class ReadinessPanel : ContentControl
{
    private enum State { Open, Fixed, Marked }

    private readonly Action<OpenTermbase, int> _showEntry;
    private readonly Func<OpenTermbase, IReadOnlyList<int>, BatchStart, bool> _changeEntries;
    private readonly Action<OpenTermbase> _editDefinition;
    private readonly AppSettings _settings;

    private readonly TextBlock _name = new() { TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) };
    private readonly ComboBox _among = new() { VerticalAlignment = VerticalAlignment.Center, MinWidth = 140 };
    private readonly TextBlock _summary = new() { TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 0) };
    private readonly TextBlock _done = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) };
    private readonly TextBlock _fields = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
    private readonly ProgressBar _progress = new() { Height = 4, Minimum = 0, Maximum = 1, Margin = new Thickness(0, 6, 0, 0), Visibility = Visibility.Hidden };
    private readonly ComboBox _kinds = new() { Margin = new Thickness(0, 12, 0, 0) };
    private readonly TextBlock _help = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 8) };
    private readonly WrapPanel _batches = new();
    private readonly ListBox _list = new() { BorderThickness = new Thickness(1), HorizontalContentAlignment = HorizontalAlignment.Stretch };
    private readonly Button _previous, _next;
    private readonly FrameworkElement _checked;
    private readonly DispatcherTimer _recheck = new() { Interval = TimeSpan.FromMilliseconds(600) };

    private OpenTermbase? _open;
    private CancellationTokenSource? _checking, _rechecking;
    private ReadinessReport? _report;
    private readonly Dictionary<ReadinessFinding, State> _state = new(ReferenceEqualityComparer.Instance);
    private bool _showing;

    /// <param name="showEntry">Shows an entry of a termbase in the Terms panel.</param>
    /// <param name="changeEntries">Opens the Batch window on the entries, starting on the change given; true when something changed.</param>
    /// <param name="editDefinition">Opens the termbase's definition.</param>
    public ReadinessPanel(Action<OpenTermbase, int> showEntry, Func<OpenTermbase, IReadOnlyList<int>, BatchStart, bool> changeEntries,
        Action<OpenTermbase> editDefinition, AppSettings settings)
    {
        _showEntry = showEntry;
        _changeEntries = changeEntries;
        _editDefinition = editDefinition;
        _settings = settings;
        Focusable = false;

        AutomationProperties.SetName(_among, Strings.Dup_SlotAmong);
        _among.SelectionChanged += async (_, _) => { if (!_showing && _open is not null) await Check(); };
        var again = UiKit.Button("SecondaryButton", Strings.Rdy_Again, async (_, _) => await Check(), icon: "Refresh");
        again.Margin = new Thickness(0, 6, 0, 0);
        var line = new WrapPanel();
        var check = new TextBlock { Text = Strings.Rdy_Check, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 6, 6, 0) };
        line.Children.Add(check);
        _among.Margin = new Thickness(0, 6, 8, 0);
        line.Children.Add(_among);
        line.Children.Add(again);

        var head = new StackPanel();
        head.Children.Add(_name);
        head.Children.Add(new TextBlock { Text = Strings.Rdy_Caption, Style = UiKit.Res<Style>("Caption"), TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.None, Margin = new Thickness(0, 0, 0, 4) });
        head.Children.Add(line);
        AutomationProperties.SetLiveSetting(_summary, AutomationLiveSetting.Polite);
        head.Children.Add(_summary);
        AutomationProperties.SetLiveSetting(_done, AutomationLiveSetting.Polite);
        head.Children.Add(_done);
        _fields.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        head.Children.Add(_fields);
        head.Children.Add(_progress);
        AutomationProperties.SetName(_progress, Strings.Rdy_Heading);
        AutomationProperties.SetName(_kinds, Strings.Rdy_Kinds);
        _kinds.SelectionChanged += (_, _) => ShowKind();
        head.Children.Add(_kinds);
        head.Children.Add(_help);
        head.Children.Add(_batches);

        _list.SetResourceReference(BorderBrushProperty, "Border");
        _list.SetResourceReference(BackgroundProperty, "Surface");
        ScrollViewer.SetHorizontalScrollBarVisibility(_list, ScrollBarVisibility.Disabled);
        _list.SelectionChanged += (_, _) =>
        {
            if (!_showing && _list.SelectedItem is ListBoxItem { Tag: ReadinessFinding f } && f.Entries.Count > 0 && _open is { } open)
                _showEntry(open, f.Entries[0]);
            UpdateSteps();
        };

        _previous = UiKit.Button("SecondaryButton", Strings.Rdy_Previous, (_, _) => Step(-1), tooltip: Strings.Rdy_PreviousTip);
        _next = UiKit.Button("SecondaryButton", Strings.Rdy_Next, (_, _) => Step(1), tooltip: Strings.Rdy_NextTip);
        _next.Margin = new Thickness(8, 0, 0, 0);
        var steps = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        steps.Children.Add(_previous);
        steps.Children.Add(_next);

        var root = new DockPanel { Margin = new Thickness(14, 10, 14, 14) };
        DockPanel.SetDock(head, Dock.Top);
        DockPanel.SetDock(steps, Dock.Bottom);
        root.Children.Add(head);
        root.Children.Add(steps);
        root.Children.Add(_list);
        _checked = root;

        _recheck.Tick += async (_, _) => { _recheck.Stop(); await Recheck(); };
        Content = UiKit.EmptyState("Check", Strings.Rdy_EmptyTitle, Strings.Rdy_EmptyText);
    }

    /// <summary>The termbase checked, or null when none is.</summary>
    public OpenTermbase? Termbase => _open;

    /// <summary>Checks a termbase, from all its entries; the one checked before is let go.</summary>
    public Task Start(OpenTermbase open)
    {
        if (!ReferenceEquals(open, _open))
        {
            Clear();
            _open = open;
            open.Termbase.Written += OnWritten;
            _showing = true;
            _among.Items.Clear();
            _among.Items.Add(new ComboBoxItem { Content = Strings.Rdy_AmongAll, Tag = null });
            foreach (var f in open.Termbase.Filters().Where(f => f.CanRun))
                _among.Items.Add(new ComboBoxItem { Content = string.Format(CultureInfo.CurrentCulture, Strings.Rdy_AmongFilter, LanguageManager.Data(f.Name)), Tag = f });
            _among.SelectedIndex = 0;
            _showing = false;
            _name.Text = LanguageManager.Data(open.Summary.Name);
            Content = _checked;
        }
        return Check();
    }

    /// <summary>Stops checking and lets the termbase go: the panel is empty again.</summary>
    public void Clear()
    {
        _checking?.Cancel();
        _rechecking?.Cancel();
        _recheck.Stop();
        if (_open is { } open) open.Termbase.Written -= OnWritten;
        _open = null;
        _report = null;
        _state.Clear();
        Content = UiKit.EmptyState("Check", Strings.Rdy_EmptyTitle, Strings.Rdy_EmptyText);
    }

    // ---- checking ----

    /// <summary>Checks the termbase again, keeping the kind chosen when it is still there; ticks start again.</summary>
    internal async Task Check()
    {
        if (_open is not { } open) return;
        _rechecking?.Cancel();
        _recheck.Stop();
        _checking?.Cancel();
        var cancel = _checking = new CancellationTokenSource();
        var filter = (_among.SelectedItem as ComboBoxItem)?.Tag as TermbaseFilter;
        var was = Kind;
        _summary.Text = Strings.Rdy_Checking;
        _done.Text = "";
        _progress.Value = 0;
        _progress.Visibility = Visibility.Visible;
        var progress = new Progress<double>(p => _progress.Value = p);
        string? source = _settings.BrowseSource, target = _settings.BrowseTarget;
        ReadinessReport report;
        try
        {
            report = await Task.Run(() =>
            {
                var among = filter is null ? null : open.Termbase.FilterEntries(filter.Conditions, source, target, cancel.Token);
                return open.Termbase.CheckReadiness(among, progress, cancel.Token);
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
        if (cancel.IsCancellationRequested || !ReferenceEquals(open, _open)) return;
        _progress.Visibility = Visibility.Hidden;
        _report = report;
        _state.Clear();
        foreach (var f in report.Findings) _state[f] = State.Open;
        _summary.Text = report.Findings.Count == 0
            ? string.Format(CultureInfo.CurrentCulture, Strings.Rdy_None, N(report.Entries))
            : string.Format(CultureInfo.CurrentCulture, Strings.Rdy_Found, N(report.Findings.Count), N(report.Entries));
        string Field(string? name) => name is null ? Strings.Rdy_FieldNone : LanguageManager.Data(name);
        _fields.Text = string.Format(CultureInfo.CurrentCulture, Strings.Rdy_FieldsRead, Field(report.StatusField), Field(report.DefinitionField), Field(report.SubjectField));

        _showing = true;
        _kinds.Items.Clear();
        foreach (var kind in report.Findings.Select(f => f.Kind).Distinct())
            _kinds.Items.Add(new ComboBoxItem { Tag = kind });
        UpdateCounts();
        _showing = false;
        if (_kinds.Items.Count == 0)
        {
            _kinds.Visibility = Visibility.Collapsed;
            _help.Text = Strings.Rdy_NoneText;
            _batches.Children.Clear();
            _list.Items.Clear();
            _list.Visibility = Visibility.Collapsed;
            UpdateSteps();
            return;
        }
        _kinds.Visibility = _list.Visibility = Visibility.Visible;
        _kinds.SelectedItem = _kinds.Items.Cast<ComboBoxItem>().FirstOrDefault(i => Equals(i.Tag, was)) ?? _kinds.Items[0];
    }

    /// <summary>The termbase was written: its findings' entries are checked again shortly (several writes, one check).</summary>
    private void OnWritten() => Dispatcher.BeginInvoke(() =>
    {
        if (_report is null) return;
        _recheck.Stop();
        _recheck.Start();
    });

    /// <summary>
    /// Checks the findings' entries again: a finding no longer found is done; one ticked as fixed that is found again
    /// is open again.  Those ticked by hand stay ticked.
    /// </summary>
    private async Task Recheck()
    {
        // A full check under way gives new findings anyway.
        if (_open is not { } open || _report is not { } report || _progress.Visibility == Visibility.Visible) return;
        _rechecking?.Cancel();
        var cancel = _rechecking = new CancellationTokenSource();
        var among = report.Findings.SelectMany(f => f.Entries).ToHashSet();
        IReadOnlyList<ReadinessFinding> later;
        try
        {
            later = await Task.Run(() => open.Termbase.CheckReadiness(among, cancel: cancel.Token).Findings, cancel.Token);
        }
        catch (OperationCanceledException) { return; }
        catch (Exception ex)
        {
            Log.Error("Checking the findings again failed.", ex);
            return;
        }
        if (cancel.IsCancellationRequested || !ReferenceEquals(report, _report)) return;
        foreach (var f in report.Findings)
        {
            var state = _state[f];
            if (state == State.Marked) continue;
            _state[f] = f.StillIn(later) ? State.Open : State.Fixed;
        }
        UpdateCounts();
        foreach (var item in _list.Items.Cast<ListBoxItem>()) ShowState(item);
    }

    // ---- the kinds and their findings ----

    private ReadinessKind? Kind => (_kinds.SelectedItem as ComboBoxItem)?.Tag as ReadinessKind?;

    private static string N(int n) => n.ToString("N0", CultureInfo.CurrentCulture);

    private static string Text(string key) => Strings.ResourceManager.GetString(key, Strings.Culture) ?? key;

    /// <summary>A finding in words: {0} the language, {1} the term, {2} its first value, {3} how many entries.</summary>
    internal static string Describe(ReadinessFinding f) => string.Format(CultureInfo.CurrentCulture, Text("Rdy_" + f.Kind),
        LanguageManager.Data(f.Language ?? ""), LanguageManager.Data(f.Term ?? ""), LanguageManager.Data(f.Values.FirstOrDefault() ?? ""), f.Entries.Count);

    private int OpenCount(ReadinessKind? kind = null) => _report?.Findings.Count(f => (kind is null || f.Kind == kind) && _state[f] == State.Open) ?? 0;

    /// <summary>The kinds' open counts and how many findings are done.</summary>
    private void UpdateCounts()
    {
        if (_report is not { } report) return;
        foreach (var item in _kinds.Items.Cast<ComboBoxItem>())
        {
            var kind = (ReadinessKind)item.Tag;
            var title = Text("Rdy_" + kind + "Title");
            item.Content = $"{title}   {N(OpenCount(kind))}";
            AutomationProperties.SetName(item, $"{title}, {N(OpenCount(kind))}");
        }
        var done = report.Findings.Count - OpenCount();
        _done.Text = done == 0 ? "" : string.Format(CultureInfo.CurrentCulture, Strings.Rdy_Done, N(done), N(report.Findings.Count));
        _done.Visibility = done == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>
    /// The batch changes a kind's findings offer (#78), each with its button's text and entries: terms without a status
    /// get one added where it is missing; a status value that isn't one to use is changed where it is exactly that value,
    /// one button per value.  Variants, definitions, terms in several entries and inflected forms need a decision for each
    /// entry, so they offer none: each finding opens its entries.
    /// </summary>
    private List<(string Label, IReadOnlyList<int> Entries, BatchStart Start)> BatchesFor(ReadinessKind kind, IReadOnlyList<ReadinessFinding> findings)
    {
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

    private void ShowKind()
    {
        if (_showing || Kind is not { } kind || _report is null || _open is not { } open) return;
        var findings = _report.Findings.Where(f => f.Kind == kind).ToList();
        _help.Text = Text("Rdy_" + kind + "Help");
        _batches.Children.Clear();
        if (findings.Any(f => f.Entries.Count > 0))
        {
            foreach (var (label, some, start) in BatchesFor(kind, findings))
            {
                var change = UiKit.Button("PrimaryButton", label, (_, _) => _changeEntries(open, some, start), icon: "Edit");
                change.IsEnabled = !open.Termbase.ReadOnly;
                change.Margin = new Thickness(0, 0, 8, 6);
                _batches.Children.Add(change);
            }
        }
        else
        {
            var definition = UiKit.Button("PrimaryButton", Strings.Def_Menu, (_, _) => _editDefinition(open), icon: "Edit");
            definition.IsEnabled = !open.Termbase.ReadOnly && !open.IsCloud;
            definition.Margin = new Thickness(0, 0, 8, 6);
            _batches.Children.Add(definition);
        }

        _showing = true;
        _list.Items.Clear();
        AutomationProperties.SetName(_list, Text("Rdy_" + kind + "Title"));
        foreach (var f in findings) _list.Items.Add(FindingRow(f));
        _showing = false;
        UpdateSteps();
    }

    private ListBoxItem FindingRow(ReadinessFinding f)
    {
        var text = Describe(f);
        var tick = new CheckBox { VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 8, 0) };
        AutomationProperties.SetName(tick, string.Format(CultureInfo.CurrentCulture, Strings.Rdy_MarkName, text));
        var words = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap };
        var body = new StackPanel();
        body.Children.Add(words);
        if (f.Entries.Count > 0)
        {
            var buttons = new WrapPanel { Margin = new Thickness(-6, 2, 0, 0) };
            foreach (var id in f.Entries.Take(6))
            {
                var open = UiKit.Button("GhostButton", string.Format(CultureInfo.CurrentCulture, Strings.Batch_SampleEntry, id), (_, _) => { if (_open is { } t) _showEntry(t, id); }, icon: "Open");
                AutomationProperties.SetName(open, string.Format(CultureInfo.CurrentCulture, Strings.Dup_OpenName, id));
                buttons.Children.Add(open);
            }
            body.Children.Add(buttons);
        }
        var row = new DockPanel();
        DockPanel.SetDock(tick, Dock.Left);
        row.Children.Add(tick);
        row.Children.Add(body);
        var item = new ListBoxItem { Content = row, Padding = new Thickness(8, 6, 8, 6), Tag = f };
        AutomationProperties.SetName(item, text);
        ShowState(item);
        tick.Click += (_, _) =>
        {
            _state[f] = tick.IsChecked == true ? State.Marked : State.Open;
            ShowState(item);
            UpdateCounts();
            UpdateSteps();
        };
        return item;
    }

    /// <summary>A finding's row as its state is: ticked and muted when done.</summary>
    private void ShowState(ListBoxItem item)
    {
        if (item is not { Tag: ReadinessFinding f, Content: DockPanel { Children: [CheckBox tick, StackPanel { Children: [TextBlock words, ..] }] } }) return;
        var done = _state.TryGetValue(f, out var state) && state != State.Open;
        tick.IsChecked = done;
        if (done) words.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        else words.ClearValue(TextBlock.ForegroundProperty);
        AutomationProperties.SetName(item, done ? string.Format(CultureInfo.CurrentCulture, Strings.Rdy_DoneName, Describe(f)) : Describe(f));
    }

    // ---- next and previous ----

    /// <summary>The next (or previous) finding not done after the one chosen, in any kind; its entry is shown.</summary>
    private void Step(int direction)
    {
        if (Target(direction) is not { } f) return;
        if (Kind != f.Kind) _kinds.SelectedItem = _kinds.Items.Cast<ComboBoxItem>().First(i => Equals(i.Tag, f.Kind));
        var item = _list.Items.Cast<ListBoxItem>().FirstOrDefault(i => ReferenceEquals(i.Tag, f));
        if (item is null) return;
        _list.SelectedItem = item;
        _list.ScrollIntoView(item);
        item.Focus();
    }

    private ReadinessFinding? Target(int direction)
    {
        if (_report is not { } report) return null;
        var all = report.Findings;
        var at = _list.SelectedItem is ListBoxItem { Tag: ReadinessFinding chosen } ? IndexOf(all, chosen) : -1;
        if (at < 0 && direction < 0) at = all.Count;
        for (var i = at + direction; i >= 0 && i < all.Count; i += direction)
            if (_state[all[i]] == State.Open) return all[i];
        return null;
    }

    private static int IndexOf(IReadOnlyList<ReadinessFinding> all, ReadinessFinding f)
    {
        for (var i = 0; i < all.Count; i++) if (ReferenceEquals(all[i], f)) return i;
        return -1;
    }

    private void UpdateSteps()
    {
        _previous.IsEnabled = Target(-1) is not null;
        _next.IsEnabled = Target(1) is not null;
    }
}
