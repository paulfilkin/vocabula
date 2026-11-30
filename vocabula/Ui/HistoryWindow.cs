using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using Vocabula.Core;
using Vocabula.Resources;
using Vocabula.Terminology.Exchange;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Storage;

namespace Vocabula.Ui;

/// <summary>
/// Change history (#20, TDD 9.23): the changes vocabula recorded in a .ttb termbase, newest first, or one entry's.  The
/// termbase's can be filtered by dates, person, language and field.  The chosen change shows what differs, before and
/// after side by side, and can be undone by putting the entry back as it was before it; the list exports as Excel, CSV
/// or HTML.
/// </summary>
public sealed class HistoryWindow : Window
{
    private readonly OpenTermbase _open;
    private readonly int? _entryId;
    private readonly AppSettings _settings;
    private string _user => _settings.UserName;
    private readonly Action<int> _showEntry;
    private readonly Action _changed;
    private TtbTermbase Tb => _open.Termbase;

    private readonly DatePicker _from = Picker();
    private readonly DatePicker _to = Picker();
    private readonly ComboBox _person = new() { MinWidth = 140, VerticalAlignment = VerticalAlignment.Center };
    private readonly ComboBox _language = new() { MinWidth = 140, VerticalAlignment = VerticalAlignment.Center };
    private readonly ComboBox _field = new() { MinWidth = 140, VerticalAlignment = VerticalAlignment.Center };
    private readonly ComboBox _grouping = new() { MinWidth = 120, VerticalAlignment = VerticalAlignment.Center };
    private readonly CheckBox _outsideOnly = new() { Content = Strings.Hist_OutsideOnly, VerticalAlignment = VerticalAlignment.Center };

    /// <summary>The groups folded or open, by their start, kept while the list is filled again.</summary>
    private readonly Dictionary<DateTime, bool> _folded = [];
    private readonly TextBlock _summary = new() { TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 0) };
    private readonly ListBox _changes = new() { BorderThickness = new Thickness(0) };
    private readonly StackPanel _detail = new();
    private readonly Button _export;
    private IReadOnlyList<HistoryRecord> _records = [];
    private Window? _main;
    private bool _filling;

    /// <summary>The most changes listed; the summary says when there are more.</summary>
    private const int Limit = 5000;

    /// <param name="entryId">One entry's changes; null for the termbase's, with the filters.</param>
    /// <param name="showEntry">Shows an entry in the Terms panel.</param>
    /// <param name="changed">After a restore, so the Terms panel shows the entry as it now is.</param>
    public HistoryWindow(OpenTermbase open, int? entryId, AppSettings settings, Action<int> showEntry, Action changed)
    {
        _open = open;
        _entryId = entryId;
        _settings = settings;
        _showEntry = showEntry;
        _changed = changed;
        Title = entryId is { } id
            ? string.Format(CultureInfo.CurrentCulture, Strings.Hist_EntryTitle, id, LanguageManager.Data(EntryName(id)))
            : string.Format(CultureInfo.CurrentCulture, Strings.Hist_Title, LanguageManager.Data(open.Summary.Name));
        Width = entryId is null ? 1100 : 960;
        Height = 720;
        MinWidth = 700;
        MinHeight = 440;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        UseLayoutRounding = true;
        FontFamily = UiKit.Res<FontFamily>("UiFont");
        FontSize = 13;
        this.Themed(BackgroundProperty, "Surface");
        this.Themed(ForegroundProperty, "Ink");
        ThemeManager.ApplyTitleBar(this);
        LanguageManager.Prepare(this);

        var head = new StackPanel();
        var heading = UiKit.Text(Title, "H3");
        heading.Margin = new Thickness(0, 0, 0, 6);
        head.Children.Add(heading);
        head.Children.Add(new TextBlock { Text = Strings.Hist_Caption, Style = UiKit.Res<Style>("Caption"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) });
        if (entryId is null) head.Children.Add(Filters());
        head.Children.Add(Grouping());
        AutomationProperties.SetLiveSetting(_summary, AutomationLiveSetting.Polite);
        head.Children.Add(_summary);

        AutomationProperties.SetName(_changes, Strings.Hist_List);
        _changes.SetResourceReference(BackgroundProperty, "Surface");
        ScrollViewer.SetHorizontalScrollBarVisibility(_changes, ScrollBarVisibility.Disabled);
        _changes.SelectionChanged += (_, _) => ShowChange();
        // A group's heading folds and opens it: click, Space or Enter, Left and Right (Right to left mirrored).
        _changes.PreviewKeyDown += (_, e) =>
        {
            if ((_changes.SelectedItem as ListBoxItem)?.Tag is not Group g) return;
            var rtl = FlowDirection == FlowDirection.RightToLeft;
            var fold = e.Key switch
            {
                System.Windows.Input.Key.Left => !rtl,
                System.Windows.Input.Key.Right => rtl,
                System.Windows.Input.Key.Space or System.Windows.Input.Key.Enter => !g.Folded,
                _ => (bool?)null,
            };
            if (fold is not { } f) return;
            SetFolded(g, f);
            e.Handled = true;
        };

        var columns = new Grid { Margin = new Thickness(0, 12, 0, 0) };
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(340), MinWidth = 220 });
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        columns.ColumnDefinitions.Add(new ColumnDefinition { MinWidth = 340 });
        var listBox = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Child = _changes };
        listBox.SetResourceReference(Border.BorderBrushProperty, "Border");
        columns.Children.Add(listBox);
        var splitter = new GridSplitter { Width = 10, HorizontalAlignment = HorizontalAlignment.Stretch, Background = Brushes.Transparent, Focusable = false };
        Grid.SetColumn(splitter, 1);
        columns.Children.Add(splitter);
        var detail = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = _detail, Focusable = false };
        Grid.SetColumn(detail, 2);
        columns.Children.Add(detail);

        _export = UiKit.Button("SecondaryButton", Strings.Hist_Export, async (_, _) => await Export(), icon: "Upload");
        var close = UiKit.Button("SecondaryButton", Strings.Batch_Close, (_, _) => Close());
        close.IsCancel = true;
        close.MinWidth = 90;
        var footer = new DockPanel { Margin = new Thickness(0, 12, 0, 0), LastChildFill = false };
        DockPanel.SetDock(close, Dock.Right);
        footer.Children.Add(close);
        footer.Children.Add(_export);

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
        HelpWindow.Prepare(this, () => HelpTopics.History);

        Loaded += (_, _) =>
        {
            // Placed over the main window, then a window of its own, so Show in Terms panel can bring the main window
            // in front of it; it has a taskbar button to come back to, and closes with vocabula.
            _main = Owner;
            Owner = null;
            ShowInTaskbar = true;
            // The chosen change takes the focus; focusing the list would choose its first row, a heading.
            if (_changes.SelectedItem is ListBoxItem chosen) chosen.Focus();
            else _changes.Focus();
        };
        Fill();
    }

    private static DatePicker Picker() => new()
    {
        MinWidth = 130,
        VerticalAlignment = VerticalAlignment.Center,
        Language = System.Windows.Markup.XmlLanguage.GetLanguage(CultureInfo.CurrentCulture.IetfLanguageTag),
    };

    private string EntryName(int id)
    {
        var entry = Tb.GetEntry(id);
        var term = entry?.Languages.SelectMany(l => l.Terms).Select(t => t.Text).FirstOrDefault(t => t.Length > 0);
        if (term is null) term = Tb.History(new HistoryQuery { EntryId = id, Limit = 1 }).FirstOrDefault()?.Term;
        return term ?? "";
    }

    /// <summary>The termbase's filters: from and to, person, language and field, each applied as it changes.</summary>
    private FrameworkElement Filters()
    {
        _person.Items.Add(new ComboBoxItem { Content = Strings.Hist_Anyone, Tag = null });
        foreach (var name in Tb.HistoryUsers()) _person.Items.Add(new ComboBoxItem { Content = LanguageManager.Data(name), Tag = name });
        _language.Items.Add(new ComboBoxItem { Content = Strings.Hist_AnyLanguage, Tag = null });
        foreach (var l in Tb.Definition.Languages) _language.Items.Add(new ComboBoxItem { Content = LanguageManager.Data(l.Name), Tag = l.Name });
        _field.Items.Add(new ComboBoxItem { Content = Strings.Hist_AnyField, Tag = null });
        foreach (var f in Tb.Definition.Fields.OrderBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase))
            _field.Items.Add(new ComboBoxItem { Content = LanguageManager.Data(f.Name), Tag = f.Name });
        _person.SelectedIndex = _language.SelectedIndex = _field.SelectedIndex = 0;
        AutomationProperties.SetName(_from, Strings.Hist_From);
        AutomationProperties.SetName(_to, Strings.Hist_To);
        AutomationProperties.SetName(_person, Strings.Hist_Person);
        AutomationProperties.SetName(_language, Strings.Hist_Language);
        AutomationProperties.SetName(_field, Strings.Hist_Field);

        var line = new WrapPanel();
        foreach (var (label, control) in new (string, Control)[] { (Strings.Hist_From, _from), (Strings.Hist_To, _to), (Strings.Hist_Person, _person), (Strings.Hist_Language, _language), (Strings.Hist_Field, _field) })
        {
            line.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 6, 4) });
            control.Margin = new Thickness(0, 4, 16, 4);
            line.Children.Add(control);
        }
        _from.SelectedDateChanged += (_, _) => Fill();
        _to.SelectedDateChanged += (_, _) => Fill();
        _person.SelectionChanged += (_, _) => Fill();
        _language.SelectionChanged += (_, _) => Fill();
        _field.SelectionChanged += (_, _) => Fill();
        return line;
    }

    private HistoryQuery Query(int limit) => new()
    {
        EntryId = _entryId,
        From = _from.SelectedDate,
        To = _to.SelectedDate,
        User = (_person.SelectedItem as ComboBoxItem)?.Tag as string,
        Language = (_language.SelectedItem as ComboBoxItem)?.Tag as string,
        Field = (_field.SelectedItem as ComboBoxItem)?.Tag as string,
        OutsideOnly = _outsideOnly.IsChecked == true,
        Limit = limit,
    };

    /// <summary>Lists the changes the filters ask for, keeping the one chosen when it is still there.</summary>
    internal void Fill()
    {
        if (_filling) return;
        _filling = true;
        try
        {
            var was = (_changes.SelectedItem as ListBoxItem)?.Tag as HistoryRecord;
            _records = Tb.History(Query(Limit + 1));
            var more = _records.Count > Limit;
            if (more) _records = _records.Take(Limit).ToList();
            _changes.Items.Clear();
            AddRows();
            _summary.Text = _records.Count == 0 ? (Tb.HasHistory ? Strings.Hist_NoneFound : Strings.Hist_None)
                : more ? string.Format(CultureInfo.CurrentCulture, Strings.Hist_CountLimited, Limit.ToString("N0", CultureInfo.CurrentCulture))
                : _records.Count == 1 ? Strings.Hist_CountOne
                : string.Format(CultureInfo.CurrentCulture, Strings.Hist_Count, _records.Count.ToString("N0", CultureInfo.CurrentCulture));
            _export.IsEnabled = _records.Count > 0;
            var again = was is null ? null : _changes.Items.Cast<ListBoxItem>().FirstOrDefault(i => i.Tag is HistoryRecord r && r.Id == was.Id);
            if (again is not null) Select(again);
            else SelectFirstChange();
            if (_changes.Items.Count == 0) ShowChange();
        }
        finally
        {
            _filling = false;
        }
    }

    // ---- grouping by date ----

    /// <summary>A group's heading in the list: its start, its changes' rows, and whether it is folded.</summary>
    private sealed class Group(DateTime start, string label, List<ListBoxItem> rows)
    {
        public DateTime Start { get; } = start;
        public string Label { get; } = label;
        public List<ListBoxItem> Rows { get; } = rows;
        public bool Folded { get; set; }
        public ListBoxItem? Item { get; set; }
        public System.Windows.Shapes.Path? Chevron { get; set; }
    }

    private HistoryGrouping CurrentGrouping => (_grouping.SelectedItem as ComboBoxItem)?.Tag as HistoryGrouping? ?? HistoryGrouping.None;

    /// <summary>Group by (day, week, month, year or none, remembered), and for the termbase, only changes another program followed.</summary>
    private FrameworkElement Grouping()
    {
        foreach (var (grouping, label) in new[]
        {
            (HistoryGrouping.None, Strings.Hist_GroupNone), (HistoryGrouping.Day, Strings.Hist_GroupDay), (HistoryGrouping.Week, Strings.Hist_GroupWeek),
            (HistoryGrouping.Month, Strings.Hist_GroupMonth), (HistoryGrouping.Year, Strings.Hist_GroupYear),
        })
            _grouping.Items.Add(new ComboBoxItem { Content = label, Tag = grouping });
        _grouping.SelectedItem = _grouping.Items.Cast<ComboBoxItem>().First(i => (HistoryGrouping)i.Tag == _settings.HistoryGroup);
        AutomationProperties.SetName(_grouping, Strings.Hist_GroupBy);
        _grouping.SelectionChanged += (_, _) =>
        {
            _settings.HistoryGroup = CurrentGrouping;
            _folded.Clear();
            Fill();
        };
        _outsideOnly.ToolTip = Strings.Hist_OutsideOnlyTip;
        _outsideOnly.Checked += (_, _) => Fill();
        _outsideOnly.Unchecked += (_, _) => Fill();

        var line = new WrapPanel { Margin = new Thickness(0, 2, 0, 0) };
        line.Children.Add(new TextBlock { Text = Strings.Hist_GroupBy, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 6, 4) });
        _grouping.Margin = new Thickness(0, 4, 16, 4);
        line.Children.Add(_grouping);
        if (_entryId is null)
        {
            _outsideOnly.Margin = new Thickness(0, 4, 16, 4);
            line.Children.Add(_outsideOnly);
        }
        return line;
    }

    /// <summary>
    /// The changes' rows, under a heading for each day, week, month or year when grouped.  The newest group is open and
    /// the others folded, unless folded or opened while the window is open.
    /// </summary>
    private void AddRows()
    {
        var grouping = CurrentGrouping;
        if (grouping == HistoryGrouping.None)
        {
            foreach (var r in _records) _changes.Items.Add(Row(r));
            return;
        }
        var firstDay = CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek;
        var first = true;
        foreach (var run in _records.GroupBy(r => HistoryGroups.Start(r.Time, grouping, firstDay)))
        {
            var rows = run.Select(Row).ToList();
            var g = new Group(run.Key, GroupLabel(run.Key, grouping, firstDay), rows) { Folded = _folded.TryGetValue(run.Key, out var f) ? f : !first };
            first = false;
            _changes.Items.Add(Heading(g));
            foreach (var row in rows)
            {
                row.Visibility = g.Folded ? Visibility.Collapsed : Visibility.Visible;
                _changes.Items.Add(row);
            }
        }
    }

    /// <summary>A group's name: Today, Yesterday or the day; the week by its first day; the month; the year.</summary>
    private static string GroupLabel(DateTime start, HistoryGrouping grouping, DayOfWeek firstDay)
    {
        var culture = CultureInfo.CurrentCulture;
        return grouping switch
        {
            HistoryGrouping.Day when start == DateTime.Today => Strings.Hist_Today,
            HistoryGrouping.Day when start == DateTime.Today.AddDays(-1) => Strings.Hist_Yesterday,
            HistoryGrouping.Day => start.ToString("D", culture),
            HistoryGrouping.Week when start == HistoryGroups.Start(DateTime.Today, grouping, firstDay) => Strings.Hist_ThisWeek,
            HistoryGrouping.Week => string.Format(culture, Strings.Hist_WeekOf, start.ToString("D", culture)),
            HistoryGrouping.Month => start.ToString("Y", culture),
            _ => start.Year.ToString(culture),
        };
    }

    private ListBoxItem Heading(Group g)
    {
        var line = new DockPanel();
        g.Chevron = UiKit.Icon(g.Folded ? "ArrowRight" : "ArrowDown", 14);
        // A folded group's arrow points the way the text reads.
        if (g.Folded && FlowDirection == FlowDirection.RightToLeft) g.Chevron.FlowDirection = FlowDirection.RightToLeft;
        g.Chevron.Margin = new Thickness(0, 0, 6, 0);
        line.Children.Add(g.Chevron);
        line.Children.Add(new TextBlock
        {
            Text = string.Format(CultureInfo.CurrentCulture, Strings.Hist_GroupHeading, g.Label, g.Rows.Count.ToString("N0", CultureInfo.CurrentCulture)),
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
        });
        var item = new ListBoxItem { Content = line, Tag = g, Padding = new Thickness(8, 6, 8, 6) };
        item.SetResourceReference(BackgroundProperty, "SurfaceAlt");
        item.MouseLeftButtonUp += (_, _) => SetFolded(g, !g.Folded);
        g.Item = item;
        NameHeading(g);
        return item;
    }

    private static void NameHeading(Group g)
    {
        if (g.Item is null) return;
        AutomationProperties.SetName(g.Item, string.Format(CultureInfo.CurrentCulture, g.Folded ? Strings.Hist_GroupFoldedName : Strings.Hist_GroupOpenName,
            g.Label, g.Rows.Count.ToString("N0", CultureInfo.CurrentCulture)));
    }

    private void SetFolded(Group g, bool folded)
    {
        if (g.Folded == folded) return;
        g.Folded = folded;
        _folded[g.Start] = folded;
        foreach (var row in g.Rows) row.Visibility = folded ? Visibility.Collapsed : Visibility.Visible;
        if (g.Chevron is { } chevron)
        {
            chevron.Data = UiKit.Res<Geometry>(folded ? "I.ArrowRight" : "I.ArrowDown");
            chevron.FlowDirection = folded && FlowDirection == FlowDirection.RightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        }
        NameHeading(g);
        if (g.Item is { } item) AutomationProperties.SetHelpText(item, folded ? Strings.Hist_GroupFolded : Strings.Hist_GroupOpen);
    }

    /// <summary>Chooses a row, opening its group if it is folded.</summary>
    private void Select(ListBoxItem item)
    {
        if (item.Visibility != Visibility.Visible
            && _changes.Items.Cast<ListBoxItem>().Select(i => i.Tag).OfType<Group>().FirstOrDefault(g => g.Rows.Contains(item)) is { } g)
            SetFolded(g, false);
        _changes.SelectedItem = item;
        _changes.ScrollIntoView(item);
    }

    /// <summary>Chooses the newest change, in the first group.</summary>
    private void SelectFirstChange()
    {
        if (_changes.Items.Cast<ListBoxItem>().FirstOrDefault(i => i.Tag is HistoryRecord) is { } first) Select(first);
        else ShowChange();
    }

    private static string When(DateTime time) => time.ToString("g", CultureInfo.CurrentCulture);

    internal static string KindText(HistoryKind kind) => kind switch
    {
        HistoryKind.Added => Strings.Hist_Added,
        HistoryKind.Deleted => Strings.Hist_Deleted,
        _ => Strings.Hist_Changed,
    };

    internal static string SourceText(ChangeSource source) => source switch
    {
        ChangeSource.Batch => Strings.Hist_SrcBatch,
        ChangeSource.Import => Strings.Hist_SrcImport,
        ChangeSource.Update => Strings.Hist_SrcUpdate,
        ChangeSource.Undo => Strings.Hist_SrcUndo,
        ChangeSource.Restore => Strings.Hist_SrcRestore,
        ChangeSource.Definition => Strings.Hist_SrcDefinition,
        ChangeSource.Assistant => Strings.Hist_SrcAssistant,
        ChangeSource.Duplicates => Strings.Hist_SrcDuplicates,
        ChangeSource.Extract => Strings.Hist_SrcExtract,
        _ => Strings.Hist_SrcEditing,
    };

    /// <summary>A change in the list: what and where from, the entry (for the termbase's list), who and when.</summary>
    private ListBoxItem Row(HistoryRecord r)
    {
        var panel = new StackPanel { Margin = new Thickness(2, 3, 2, 3) };
        var what = string.Format(CultureInfo.CurrentCulture, Strings.Hist_RowWhat, KindText(r.Kind), SourceText(r.Source));
        var first = new TextBlock { Text = what, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
        first.SetResourceReference(TextBlock.ForegroundProperty, r.Kind switch { HistoryKind.Added => "Brand", HistoryKind.Deleted => "Danger", _ => "Ink" });
        panel.Children.Add(first);
        if (_entryId is null)
            panel.Children.Add(new TextBlock { Text = string.Format(CultureInfo.CurrentCulture, Strings.Hist_RowEntry, r.EntryId, LanguageManager.Data(r.Term)), TextWrapping = TextWrapping.Wrap });
        var who = new TextBlock { Text = string.Format(CultureInfo.CurrentCulture, Strings.Hist_RowWho, LanguageManager.Data(r.User), When(r.Time)), FontSize = 12, TextWrapping = TextWrapping.Wrap };
        who.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        panel.Children.Add(who);
        // Another program changed the entry after this change (#20).
        var outside = r.Outside is { } o ? OutsideText(o) : null;
        if (outside is not null)
        {
            var line = new DockPanel { Margin = new Thickness(0, 3, 0, 0) };
            var icon = UiKit.Icon("Warning", 14);
            icon.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "Warning");
            icon.Margin = new Thickness(0, 1, 6, 0);
            icon.VerticalAlignment = VerticalAlignment.Top;
            line.Children.Add(icon);
            var text = new TextBlock { Text = outside, FontSize = 12, TextWrapping = TextWrapping.Wrap };
            text.SetResourceReference(TextBlock.ForegroundProperty, "Warning");
            line.Children.Add(text);
            panel.Children.Add(line);
        }
        var item = new ListBoxItem { Content = panel, Tag = r, Padding = new Thickness(_grouping.SelectedIndex > 0 ? 26 : 8, 4, 8, 4) };
        var name = _entryId is null
            ? $"{what}, {string.Format(CultureInfo.CurrentCulture, Strings.Hist_RowEntry, r.EntryId, r.Term)}, {who.Text}"
            : $"{what}, {who.Text}";
        AutomationProperties.SetName(item, outside is null ? name : $"{name}, {outside}");
        return item;
    }

    /// <summary>Where a difference is, as people read it: the field, or the language, term and field.</summary>
    internal static string Where(EntryDifference d)
    {
        // A term added or removed is its own value: its language is where.
        var place = d.Term is { } term && d.Field is not null ? $"{d.Language} › {term}" : d.Language ?? "";
        return d.Field is { } field ? (place.Length > 0 ? $"{place} › {field}" : field) : place.Length > 0 ? place : Strings.Hist_EntryLevel;
    }

    /// <summary>The chosen change: who, when and where from, then each difference with its value before and after.</summary>
    private void ShowChange()
    {
        _detail.Children.Clear();
        if ((_changes.SelectedItem as ListBoxItem)?.Tag is not HistoryRecord r || Tb.GetHistoryVersions(r.Id) is not { } v) return;

        var heading = new TextBlock
        {
            Text = string.Format(CultureInfo.CurrentCulture, Strings.Hist_Heading, KindText(r.Kind), LanguageManager.Data(r.User), When(r.Time)),
            FontWeight = FontWeights.SemiBold,
            FontSize = 15,
            TextWrapping = TextWrapping.Wrap,
        };
        _detail.Children.Add(heading);
        _detail.Children.Add(Muted(string.Format(CultureInfo.CurrentCulture, Strings.Hist_Via, SourceText(r.Source),
            string.Format(CultureInfo.CurrentCulture, Strings.Hist_RowEntry, r.EntryId, LanguageManager.Data(r.Term)))));
        if (r.Outside is { } outside) _detail.Children.Add(Note(OutsideNote(outside), "Warning"));
        else if (v.ChangedOutside) _detail.Children.Add(Note(Strings.Hist_Outside, "Warning"));

        var differences = Differences(v);
        if (differences.Count == 0) _detail.Children.Add(Muted(Strings.Hist_NoDifferences));
        else _detail.Children.Add(Table(differences));

        var buttons = new WrapPanel { Margin = new Thickness(0, 14, 0, 0) };
        if (r.Kind != HistoryKind.Added && v.Before is { } before)
        {
            var restore = UiKit.Button("SecondaryButton", Strings.Hist_Restore, async (_, _) => await Restore(r, before), icon: "Undo", tooltip: Strings.Hist_RestoreTip);
            restore.IsEnabled = !Tb.ReadOnly;
            restore.Margin = new Thickness(0, 0, 8, 8);
            buttons.Children.Add(restore);
        }
        if (_entryId is null && Tb.GetStoredText(r.EntryId) is not null)
        {
            var show = UiKit.Button("SecondaryButton", Strings.Hist_OpenEntry, (_, _) =>
            {
                _showEntry(r.EntryId);
                _main?.Activate();
            }, icon: "Open", tooltip: Strings.Hist_OpenEntryTip);
            show.Margin = new Thickness(0, 0, 8, 8);
            buttons.Children.Add(show);
        }
        if (buttons.Children.Count > 0) _detail.Children.Add(buttons);
    }

    /// <summary>The note above the differences: another program changed the entry after this change, by whom and when when it said.</summary>
    private static string OutsideNote(HistoryOutside o) =>
        o.Deleted ? Strings.Hist_OutsideDeleted
        : o.Time is { } time ? string.Format(CultureInfo.CurrentCulture, Strings.Hist_OutsideBy, LanguageManager.Data(o.User), When(time))
        : Strings.Hist_Outside;

    /// <summary>The line in the list: then changed (or deleted) in another program, by whom and when when it said.</summary>
    internal static string OutsideText(HistoryOutside o) =>
        o.Deleted ? Strings.Hist_RowOutsideDeleted
        : o.Time is { } time ? string.Format(CultureInfo.CurrentCulture, Strings.Hist_RowOutside, o.User, When(time))
        : Strings.Hist_RowOutsideUnknown;

    private static List<EntryDifference> Differences(HistoryVersions v)
    {
        static Entry Parse(string? text)
        {
            if (text is null) return Entry.New();
            try { return Entry.FromStored(text); }
            catch (System.Xml.XmlException) { return Entry.New(); }
        }
        return EntryDiff.Between(Parse(v.Before), Parse(v.After));
    }

    private static TextBlock Muted(string text) =>
        new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 2, 0, 6) }.Themed(TextBlock.ForegroundProperty, "Muted");

    private static Border Note(string text, string key)
    {
        var box = new Border { CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 6, 10, 6), Margin = new Thickness(0, 4, 0, 8) };
        box.SetResourceReference(Border.BackgroundProperty, key + "Soft");
        box.Child = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap }.Themed(TextBlock.ForegroundProperty, key);
        return box;
    }

    /// <summary>The differences side by side: where, the value before (struck when it went) and after.</summary>
    private static FrameworkElement Table(IReadOnlyList<EntryDifference> differences)
    {
        var grid = new Grid { Margin = new Thickness(0, 6, 0, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 120 });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.4, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.4, GridUnitType.Star) });
        void Cell(int row, int column, string text, string? key = null, bool header = false)
        {
            var block = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 12, 0) };
            if (header) block.FontWeight = FontWeights.SemiBold;
            if (key is not null) block.SetResourceReference(TextBlock.ForegroundProperty, key);
            var border = new Border { Padding = new Thickness(6, 5, 0, 5), BorderThickness = new Thickness(0, 0, 0, 1), Child = block };
            border.SetResourceReference(Border.BorderBrushProperty, "Border");
            if (header) border.SetResourceReference(Border.BackgroundProperty, "SurfaceAlt");
            Grid.SetRow(border, row);
            Grid.SetColumn(border, column);
            grid.Children.Add(border);
        }
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Cell(0, 0, Strings.Hist_Where, header: true);
        Cell(0, 1, Strings.Hist_Before, header: true);
        Cell(0, 2, Strings.Hist_After, header: true);
        var row = 1;
        foreach (var d in differences)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Cell(row, 0, LanguageManager.Data(Where(d)));
            // A value that wasn't there, or went, says so in grey rather than leaving the cell empty.
            if (d.Before is null) Cell(row, 1, Strings.Hist_NoBefore, "Muted");
            else Cell(row, 1, LanguageManager.Data(d.Before), d.After is null ? "Danger" : null);
            if (d.After is null) Cell(row, 2, Strings.Hist_NoAfter, "Muted");
            else Cell(row, 2, LanguageManager.Data(d.After), d.Before is null ? "Brand" : null);
            row++;
        }
        AutomationProperties.SetName(grid, Strings.Hist_Differences);
        return grid;
    }

    // ---- restoring ----

    private async Task Restore(HistoryRecord r, string before)
    {
        var question = string.Format(CultureInfo.CurrentCulture, Strings.Hist_RestoreQuestion, r.EntryId, LanguageManager.Data(r.Term));
        if (MessageDialog.Show(this, question, Strings.App_Name, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        try
        {
            await Task.Run(() => Tb.RestoreEntry(r.EntryId, before, _user));
            Log.Info($"Restored entry {r.EntryId} in {System.IO.Path.GetFileName(_open.FilePath)} as before change {r.Id}.");
            _changed();
            Fill();
            SelectFirstChange();
        }
        catch (Exception ex) when (ex is TermbaseException or Microsoft.Data.Sqlite.SqliteException or System.Xml.XmlException)
        {
            MessageDialog.Show(this, ex is TermbaseException te ? LibraryText.Describe(te) : ex.Message, Strings.App_Name, MessageBoxButton.OK, MessageBoxImage.Warning, MessageBoxResult.OK);
        }
    }

    // ---- exporting ----

    /// <summary>The changes listed, one row per difference, as Excel, CSV or HTML.</summary>
    private async Task Export()
    {
        var dialog = new SaveFileDialog
        {
            Title = Strings.Hist_Export.TrimEnd('…'),
            Filter = Strings.Hist_ExportFilter,
            DefaultExt = ".xlsx",
            AddExtension = true,
            OverwritePrompt = true,
            FileName = Clean(Title) + ".xlsx",
        };
        if (dialog.ShowDialog(this) != true) return;
        var path = dialog.FileName;
        var records = _records.ToList();
        var title = Title;
        _export.IsEnabled = false;
        try
        {
            var rows = await Task.Run(() => ExportRows(Tb, records));
            var headers = new[] { Strings.Hist_ColWhen, Strings.Hist_ColPerson, Strings.Hist_ColChange, Strings.Hist_ColSource, Strings.Hist_ColEntry, Strings.Hist_ColTerm, Strings.Hist_Where, Strings.Hist_Before, Strings.Hist_After, Strings.Hist_ColOutside };
            var language = CultureInfo.CurrentUICulture.IetfLanguageTag;
            await Task.Run(() => TableExport.Write(path, title, headers, rows, language, CultureInfo.CurrentUICulture.TextInfo.IsRightToLeft));
            Log.Info($"Exported {records.Count} changes of {System.IO.Path.GetFileName(_open.FilePath)} to {System.IO.Path.GetFileName(path)}.");
            _summary.Text = string.Format(CultureInfo.CurrentCulture, Strings.Hist_Exported, records.Count.ToString("N0", CultureInfo.CurrentCulture), LanguageManager.Data(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageDialog.Show(this, string.Format(CultureInfo.CurrentCulture, Strings.Hist_ExportFailed, ex.Message), Strings.App_Name, MessageBoxButton.OK, MessageBoxImage.Warning, MessageBoxResult.OK);
        }
        finally
        {
            _export.IsEnabled = _records.Count > 0;
        }
    }

    private static string Clean(string name) =>
        string.Concat(name.Select(c => System.IO.Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)).Trim();

    /// <summary>The rows of the export: a change with no difference shown gets one row of its own.</summary>
    internal static List<string[]> ExportRows(TtbTermbase tb, IReadOnlyList<HistoryRecord> records)
    {
        var rows = new List<string[]>();
        foreach (var r in records)
        {
            string[] Start() => [r.Time.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture), r.User, KindText(r.Kind), SourceText(r.Source),
                r.EntryId.ToString(CultureInfo.InvariantCulture), r.Term];
            var differences = tb.GetHistoryVersions(r.Id) is { } v ? Differences(v) : [];
            var outside = r.Outside is { } o ? OutsideText(o) : "";
            if (differences.Count == 0) rows.Add([.. Start(), "", "", "", outside]);
            foreach (var d in differences) rows.Add([.. Start(), Where(d), d.Before ?? "", d.After ?? "", outside]);
        }
        return rows;
    }
}
