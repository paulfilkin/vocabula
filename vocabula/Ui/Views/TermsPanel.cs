using System.Collections;
using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using Vocabula.Core;
using Vocabula.Resources;
using Vocabula.Terminology.Search;
using Vocabula.Terminology.Storage;

namespace Vocabula.Ui.Views;

/// <summary>
/// The Terms panel (TDD 4), for the termbase chosen in the Termbases panel.  On the left: the source and target
/// languages, a search box and the list, which is the whole alphabetical index while nothing has been searched and the
/// hits after a search.  On the right: the selected entry, drawn by <see cref="EntryRenderer"/>.  Typing in the search
/// box searches after a short pause, on a background thread (#64); Enter searches at once.  Back and Forward move
/// between the entries viewed.  The divider
/// between list and entry has a button (and Ctrl+Shift+L) that folds the list away, giving the entry the whole width.
/// A filter chosen under the search box (#53) narrows the list and the searches to its entries, and the input model
/// chosen below it (#65) is what new entries start with.
/// </summary>
public sealed class TermsPanel : Grid
{
    private const int MaxHits = 200;
    private const double ListMinWidth = 200, ListMaxWidth = 600, EntryMinWidth = 240;

    /// <summary>The panel's least width with the list on show: list, divider, entry and margins.</summary>
    public const double LeastWidth = ListMinWidth + 14 + EntryMinWidth + 28;

    private readonly OpenTermbases _termbases;
    private readonly TermbaseSelection _selection;
    private readonly AppSettings _settings;
    private readonly Action<string> _status;

    private readonly ComboBox _source = new();
    private readonly ComboBox _target = new();
    private readonly TextBox _search = new();
    private readonly ComboBox _mode = new();
    private readonly Button _options;

    /// <summary>The pause after typing before the search runs (#64).</summary>
    private readonly System.Windows.Threading.DispatcherTimer _typing = new() { Interval = TimeSpan.FromMilliseconds(300) };

    /// <summary>Counts searches and returns to the index, so a search finishing after a later one is dropped.</summary>
    private int _searchRun;
    private readonly ComboBox _filter = new();
    private readonly Button _filterNew, _filterEdit;

    /// <summary>The entries of the filter chosen (#53), or null for all entries.</summary>
    private IReadOnlySet<int>? _filterEntries;

    /// <summary>The filter chosen in each termbase, by file, for this session.</summary>
    private readonly Dictionary<string, long> _chosenFilters = [];

    /// <summary>The input model (#65): what new entries start with, chosen per termbase for the session.</summary>
    private readonly ComboBox _inputModel = new();
    private readonly Button _modelNew, _modelEdit;
    private readonly Dictionary<string, long> _chosenModels = [];

    /// <summary>For check pictures: an example model, not saved, used as if chosen.</summary>
    private TermbaseInputModel? _exampleModel;
    private readonly ListBox _list = new();
    private readonly TextBlock _listInfo = UiKit.Text("", "Caption");
    private readonly EntryView _entryView;
    private readonly ComboBox _view = new();
    private readonly Button _layout;
    private readonly ContentControl _entryHost = new() { Focusable = false };
    private readonly Button _back, _forward, _newEntry, _edit, _duplicate, _delete, _batch, _changes;

    /// <summary>Opens the History window on an entry (#20); set by the workspace.</summary>
    public Action<OpenTermbase, int>? ShowHistory { get; set; }

    /// <summary>The number of the entry shown, for check pictures.</summary>
    internal int? ShownEntryId => ShownEntry()?.Id;

    /// <summary>The search the list shows, for a batch change on its hits (#51); null while the list is the index.</summary>
    private SearchQuery? _lastQuery;

    /// <summary>The last batch change, to put back until its termbase changes again (#51).</summary>
    private (OpenTermbase Open, BatchUndo Undo, Action Written)? _undo;

    /// <summary>A batch change offers Undo, with its message (null undo: the offer goes).</summary>
    public event Action<string, Func<Task>?>? UndoOffered;
    private readonly Border _leftPanel;
    private readonly DockPanel _toolbar;
    private EntryEditor? _editor;

    /// <summary>The termbase of the entry being edited.</summary>
    private OpenTermbase? _editing;
    private readonly ToggleButton _history = new();
    private readonly Grid _content = new();
    private readonly ContentControl _root = new() { Focusable = false };

    private readonly List<(string File, int Entry)> _backStack = [];
    private readonly List<(string File, int Entry)> _forwardStack = [];
    private (string File, int Entry)? _current;
    private bool _showingHits;
    private bool _quiet;

    public TermsPanel(OpenTermbases termbases, TermbaseSelection selection, AppSettings settings, Action<string> status)
    {
        _termbases = termbases;
        _selection = selection;
        _settings = settings;
        _status = status;
        _entryView = new EntryView(settings);

        // ---- left panel ----
        var left = new DockPanel { Margin = new Thickness(16, 12, 12, 16) };

        var langs = new Grid();
        langs.ColumnDefinitions.Add(new ColumnDefinition());
        langs.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        langs.ColumnDefinitions.Add(new ColumnDefinition());
        langs.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        langs.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var srcLabel = Label(Strings.Br_Source);
        var trgLabel = Label(Strings.Br_Target);
        SetColumn(trgLabel, 2);
        System.Windows.Automation.AutomationProperties.SetName(_source, Strings.Br_Source);
        System.Windows.Automation.AutomationProperties.SetName(_target, Strings.Br_Target);
        SetRow(_source, 1);
        SetRow(_target, 1);
        SetColumn(_target, 2);
        var swap = UiKit.IconButton("Convert", Strings.Br_Swap, (_, _) => Swap()).Directional();
        SetRow(swap, 1);
        SetColumn(swap, 1);
        swap.Margin = new Thickness(4, 0, 4, 0);
        langs.Children.Add(srcLabel);
        langs.Children.Add(trgLabel);
        langs.Children.Add(_source);
        langs.Children.Add(swap);
        langs.Children.Add(_target);
        _source.SelectionChanged += (_, _) => LanguagesChanged();
        _target.SelectionChanged += (_, _) => LanguagesChanged();
        DockPanel.SetDock(langs, Dock.Top);
        left.Children.Add(langs);

        var searchRow = new Grid { Margin = new Thickness(0, 14, 0, 0) };
        searchRow.ColumnDefinitions.Add(new ColumnDefinition());
        searchRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        searchRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        System.Windows.Automation.AutomationProperties.SetName(_search, Strings.Br_SearchBox);
        _search.ToolTip = Strings.Br_SearchTip;
        _search.TextChanged += (_, _) => Typed();
        _search.PreviewKeyDown += SearchKeys;
        _typing.Tick += (_, _) => RunSearch(background: true);
        foreach (var (mode, label) in ModeChoices)
            _mode.Items.Add(new ComboBoxItem { Content = label, Tag = mode });
        _mode.SelectedItem = _mode.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (SearchMode)i.Tag == settings.SearchMode) ?? _mode.Items[0];
        _mode.SelectionChanged += (_, _) => { _settings.SearchMode = Mode; if (_showingHits) RunSearch(); };
        System.Windows.Automation.AutomationProperties.SetName(_mode, Strings.Br_Mode);
        _mode.Margin = new Thickness(6, 0, 0, 0);
        SetColumn(_mode, 1);
        // Search options (#64): which languages, and whether accents count.
        _options = UiKit.IconButton("Options", Strings.Br_SearchOptions, (_, _) => ShowSearchOptions(), 15);
        _options.Margin = new Thickness(2, 0, 0, 0);
        SetColumn(_options, 2);
        searchRow.Children.Add(_search);
        searchRow.Children.Add(_mode);
        searchRow.Children.Add(_options);
        DockPanel.SetDock(searchRow, Dock.Top);
        left.Children.Add(searchRow);

        // The filter (#53): all entries or a saved filter's, with New and Edit beside it.
        var filterRow = new Grid { Margin = new Thickness(0, 8, 0, 0) };
        filterRow.ColumnDefinitions.Add(new ColumnDefinition());
        filterRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        filterRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        System.Windows.Automation.AutomationProperties.SetName(_filter, Strings.Br_Filter);
        _filter.ToolTip = Strings.Br_FilterTip;
        _filter.SelectionChanged += (_, _) => { if (!_quiet) FilterChanged(); };
        _filterNew = UiKit.IconButton("Plus", Strings.Br_FilterNew, (_, _) => EditFilter(null), 15);
        _filterEdit = UiKit.IconButton("Edit", Strings.Br_FilterEdit, (_, _) => EditFilter(ChosenFilter), 15);
        _filterNew.Margin = new Thickness(4, 0, 0, 0);
        SetColumn(_filterNew, 1);
        SetColumn(_filterEdit, 2);
        filterRow.Children.Add(_filter);
        filterRow.Children.Add(_filterNew);
        filterRow.Children.Add(_filterEdit);
        DockPanel.SetDock(filterRow, Dock.Top);
        left.Children.Add(filterRow);

        // The input model (#65): what new entries start with, with New and Edit beside it.
        var modelRow = new Grid { Margin = new Thickness(0, 8, 0, 0) };
        modelRow.ColumnDefinitions.Add(new ColumnDefinition());
        modelRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        modelRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        System.Windows.Automation.AutomationProperties.SetName(_inputModel, Strings.Br_InputModel);
        _inputModel.ToolTip = Strings.Br_InputModelTip;
        _inputModel.SelectionChanged += (_, _) => { if (!_quiet) InputModelChanged(); };
        _modelNew = UiKit.IconButton("Plus", Strings.Br_InputModelNew, (_, _) => EditInputModel(null), 15);
        _modelEdit = UiKit.IconButton("Edit", Strings.Br_InputModelEdit, (_, _) => EditInputModel(ChosenModel), 15);
        _modelNew.Margin = new Thickness(4, 0, 0, 0);
        SetColumn(_modelNew, 1);
        SetColumn(_modelEdit, 2);
        modelRow.Children.Add(_inputModel);
        modelRow.Children.Add(_modelNew);
        modelRow.Children.Add(_modelEdit);
        DockPanel.SetDock(modelRow, Dock.Top);
        left.Children.Add(modelRow);

        _listInfo.Margin = new Thickness(4, 10, 0, 4);
        DockPanel.SetDock(_listInfo, Dock.Top);
        left.Children.Add(_listInfo);

        _list.Style = UiKit.Res<Style>("PlainList");
        VirtualizingPanel.SetVirtualizationMode(_list, VirtualizationMode.Recycling);
        _list.ItemTemplate = (DataTemplate)XamlReader.Parse(ItemTemplate);
        System.Windows.Automation.AutomationProperties.SetName(_list, Strings.Br_List);
        _list.SelectionChanged += (_, _) => { if (!_quiet) ShowSelected(); };
        // Several entries can be selected (Ctrl and Shift), for a batch change or delete (#51).
        _list.SelectionMode = SelectionMode.Extended;
        left.Children.Add(_list);

        _leftPanel = new Border { Child = left, BorderThickness = new Thickness(0, 0, 1, 0) };
        _leftPanel.SetResourceReference(Border.BorderBrushProperty, "Border");
        var leftBorder = _leftPanel;

        // ---- entry ----
        // The buttons wrap onto a second line when the panel is narrow; History stays at the end of the first.
        var toolbar = new DockPanel { Margin = new Thickness(12, 10, 12, 0) };
        _toolbar = toolbar;
        var buttons = new WrapPanel();
        // Tooltips and accelerator keys show each command's shortcut from the table (TDD 4.4).
        _back = Shortcuts.Show(UiKit.IconButton("ArrowLeft", Strings.Br_Back, (_, _) => Step(_backStack, _forwardStack)).Directional(), "Termbases.Back", Strings.Br_Back);
        _forward = Shortcuts.Show(UiKit.IconButton("ArrowRight", Strings.Br_Forward, (_, _) => Step(_forwardStack, _backStack)).Directional(), "Termbases.Forward", Strings.Br_Forward);
        buttons.Children.Add(_back);
        buttons.Children.Add(_forward);
        _newEntry = Shortcuts.Show(UiKit.Button("GhostButton", Strings.Br_New, (_, _) => NewEntry(), icon: "Plus"), "Termbases.New", Strings.Br_NewTip);
        _edit = Shortcuts.Show(UiKit.Button("GhostButton", Strings.Br_Edit, (_, _) => EditEntry(), icon: "Edit"), "Termbases.Edit", Strings.Br_EditTip);
        _duplicate = UiKit.Button("GhostButton", Strings.Br_Duplicate, (_, _) => DuplicateEntry(), icon: "Copy");
        _delete = Shortcuts.Show(UiKit.Button("GhostButton", Strings.Br_Delete, (_, _) => DeleteEntry(), icon: "Trash"), "TermsList.Delete", Strings.Br_DeleteTip, Strings.Br_DeleteKey);
        // The entry's change history (#20), in .ttb termbases.
        _changes = UiKit.Button("GhostButton", Strings.Hist_EntryButton, (_, _) => { if (Shown is { } o && ShownEntry() is { } e) ShowHistory?.Invoke(o, e.Id); }, icon: "History", tooltip: Strings.Hist_EntryButtonTip);
        // Batch changes (#51): the sentence window, on the search hits, the selection or every entry.
        _batch = Shortcuts.Show(UiKit.Button("GhostButton", Strings.Br_Batch, (_, _) => Batch(), icon: "Update"), "Termbases.Batch", Strings.Br_BatchTip);
        var gap = new Border { Width = 1, Height = 22, Margin = new Thickness(8, 0, 8, 0) };
        gap.SetResourceReference(Border.BackgroundProperty, "Border");
        buttons.Children.Add(gap);
        foreach (var b in new[] { _newEntry, _edit, _duplicate, _delete, _batch, _changes }) buttons.Children.Add(b);

        // How much of the entry to show, and the Layout menu: where the entry fields go and the other options (#31).
        var gap2 = new Border { Width = 1, Height = 22, Margin = new Thickness(8, 0, 8, 0) };
        gap2.SetResourceReference(Border.BackgroundProperty, "Border");
        buttons.Children.Add(gap2);
        foreach (var (kind, label) in ViewChoices)
            _view.Items.Add(new ComboBoxItem { Content = label, Tag = kind });
        _view.SelectedItem = _view.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (EntryViewKind)i.Tag == settings.EntryView) ?? _view.Items[^1];
        _view.SelectionChanged += (_, _) =>
        {
            if ((_view.SelectedItem as ComboBoxItem)?.Tag is EntryViewKind kind && kind != _settings.EntryView)
            {
                _settings.EntryView = kind;
                Redraw();
            }
        };
        _view.ToolTip = Strings.Br_View;
        _view.VerticalAlignment = VerticalAlignment.Center;
        System.Windows.Automation.AutomationProperties.SetName(_view, Strings.Br_View);
        buttons.Children.Add(_view);
        _layout = UiKit.IconButton("Layout", Strings.Br_Layout, (_, _) => ShowLayoutMenu());
        _layout.Margin = new Thickness(4, 0, 0, 0);
        System.Windows.Automation.AutomationProperties.SetHelpText(_layout, Strings.Br_LayoutTip);
        buttons.Children.Add(_layout);

        _history.Content = UiKit.IconText("History", Strings.Br_History, 15);
        _history.IsChecked = settings.BrowseShowHistory;
        _history.Style = UiKit.Res<Style>("ToggleChip");
        _history.Checked += (_, _) => { _settings.BrowseShowHistory = true; Redraw(); };
        _history.Unchecked += (_, _) => { _settings.BrowseShowHistory = false; Redraw(); };
        System.Windows.Automation.AutomationProperties.SetName(_history, Strings.Br_History);
        DockPanel.SetDock(_history, Dock.Right);
        _history.VerticalAlignment = VerticalAlignment.Top;
        toolbar.Children.Add(_history);
        toolbar.Children.Add(buttons);
        var right = new DockPanel();
        DockPanel.SetDock(toolbar, Dock.Top);
        right.Children.Add(toolbar);
        right.Children.Add(_entryHost);

        _content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Clamp(settings.BrowseListWidth, ListMinWidth, ListMaxWidth)) });
        _content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _content.ColumnDefinitions.Add(new ColumnDefinition { MinWidth = EntryMinWidth });
        _content.Children.Add(leftBorder);

        // The divider: a drag handle, with a button at its top that folds the list away and brings it back (clear of
        // the handle's own grip in the middle).
        var divider = new Grid { Width = 14 };
        _splitter = new GridSplitter { Width = 14, HorizontalAlignment = HorizontalAlignment.Stretch, Background = System.Windows.Media.Brushes.Transparent, ResizeBehavior = GridResizeBehavior.PreviousAndNext, Focusable = false };
        _splitter.DragCompleted += (_, _) => _settings.BrowseListWidth = _content.ColumnDefinitions[0].ActualWidth;
        divider.Children.Add(_splitter);
        _listToggle = new Button { Style = UiKit.Res<Style>("IconButton"), Width = 14, Height = 28, Padding = new Thickness(0), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 12, 0, 0) };
        _listToggle.Click += (_, _) => ToggleList();
        divider.Children.Add(_listToggle);
        SetColumn(divider, 1);
        _content.Children.Add(divider);
        SetColumn(right, 2);
        _content.Children.Add(right);
        SetListCollapsed(settings.BrowseListCollapsed);
        SizeChanged += (_, _) => FitList();
        LayoutUpdated += (_, _) => FitList();

        Children.Add(_root);
        _list.KeyDown += (_, e) => Shortcuts.Run(e, [("TermsList.Delete", DeleteEntry)]);

        _termbases.Items.CollectionChanged += (_, _) => TermbasesChanged();
        _selection.Changed += TermbaseChanged;
        TermbasesChanged();
        TermbaseChanged();
    }

    /// <summary>An entry went into the editor (true) or came out of it (false); the termbase can't change meanwhile.</summary>
    public event Action<bool>? EditingChanged;

    /// <summary>True while an entry is being edited or added.</summary>
    public bool IsEditing => _editor is not null;

    private readonly GridSplitter _splitter;
    private readonly Button _listToggle;

    // ---- the keyboard shortcuts of the workspace (TermbasesWorkspace) ----

    /// <summary>Ctrl+F: the search box, with the list brought back if it was folded away.</summary>
    public void FocusSearch()
    {
        if (_settings.BrowseListCollapsed) SetListCollapsed(false);
        _search.Focus();
        _search.SelectAll();
    }

    /// <summary>Moves the keyboard focus into the panel: the search box, or the entry while the list is folded away.</summary>
    public void FocusInside()
    {
        if (!_settings.BrowseListCollapsed && _leftPanel.IsEnabled) _search.Focus();
        else _entryHost.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
    }

    public void Back() => Step(_backStack, _forwardStack);
    public void Forward() => Step(_forwardStack, _backStack);
    public void New() => NewEntry();
    public void Edit() => EditEntry();

    /// <summary>Ctrl+Shift+L and the divider's button: folds the list away or brings it back.</summary>
    public void ToggleList() => SetListCollapsed(!_settings.BrowseListCollapsed);

    /// <summary>
    /// The list's width: the one dragged to, but narrower when the panel is too narrow for it and the entry at its
    /// least (a narrow window, or a high zoom); never below the list's own least.  The width dragged to stays saved.
    /// </summary>
    private double ListWidthToFit()
    {
        var wanted = Math.Clamp(_settings.BrowseListWidth, ListMinWidth, ListMaxWidth);
        // The room the panel is given, not its own width, which grows past that when the columns' least widths do.
        var given = System.Windows.Controls.Primitives.LayoutInformation.GetLayoutSlot(this).Width;
        var room = given - 14 - EntryMinWidth;
        return given > 0 ? Math.Max(ListMinWidth, Math.Min(wanted, room)) : wanted;
    }

    /// <summary>Keeps the list's width fitted as the panel's width changes.</summary>
    private void FitList()
    {
        if (_settings.BrowseListCollapsed) return;
        var width = ListWidthToFit();
        var list = _content.ColumnDefinitions[0];
        if (Math.Abs(list.ActualWidth - width) > 0.5 && (list.ActualWidth > width || width <= _settings.BrowseListWidth)) list.Width = new GridLength(width);
    }

    private void SetListCollapsed(bool collapsed)
    {
        var hadFocus = _leftPanel.IsKeyboardFocusWithin;
        _settings.BrowseListCollapsed = collapsed;
        var list = _content.ColumnDefinitions[0];
        if (collapsed)
        {
            list.MinWidth = 0;
            list.Width = new GridLength(0);
        }
        else
        {
            list.MinWidth = ListMinWidth;
            list.Width = new GridLength(ListWidthToFit());
        }
        _leftPanel.Visibility = collapsed ? Visibility.Collapsed : Visibility.Visible;
        _splitter.IsEnabled = !collapsed;
        _splitter.Cursor = collapsed ? null : Cursors.SizeWE;
        // A panel with its side bar (the list), mirrored with the interface.
        var tip = collapsed ? Strings.Br_ListShow : Strings.Br_ListHide;
        var icon = UiKit.Icon("SidePanel", 13);
        icon.FlowDirection = LanguageManager.Direction;
        // Dimmed while the list is folded away.
        icon.Opacity = collapsed ? 0.65 : 1;
        _listToggle.Content = icon;
        System.Windows.Automation.AutomationProperties.SetName(_listToggle, tip);
        Shortcuts.Show(_listToggle, "Termbases.ToggleList", tip);
        // Folding the list while it has the focus moves the focus to the divider's button, so it isn't lost.
        if (hadFocus && collapsed) _listToggle.Focus();
    }

    /// <summary>The list item: the term with the parts that matched marked (#64), and how it matched (the match, a
    /// fuzzy score, a field, the language, the termbase).  The term takes the list's Tag as its direction (the source
    /// language's).</summary>
    private const string ItemTemplate = """
        <DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                      xmlns:v="clr-namespace:Vocabula.Ui.Views;assembly=Vocabula">
            <DockPanel>
                <TextBlock DockPanel.Dock="Right" Text="{Binding Detail}" Foreground="{DynamicResource Muted}" FontSize="11.5" Margin="8,0,0,0" VerticalAlignment="Center" />
                <TextBlock v:HitText.Item="{Binding}" TextTrimming="CharacterEllipsis" HorizontalAlignment="Left"
                           FlowDirection="{Binding Tag, RelativeSource={RelativeSource AncestorType=ListBox}}" />
            </DockPanel>
        </DataTemplate>
        """;

    private SearchMode Mode => (_mode.SelectedItem as ComboBoxItem)?.Tag is SearchMode m ? m : SearchMode.BestMatch;

    /// <summary>The search types in the list, Best match first (#64).</summary>
    private static (SearchMode Mode, string Label)[] ModeChoices =>
    [
        (SearchMode.BestMatch, Strings.Br_ModeBest), (SearchMode.Exact, Strings.Br_ModeExact), (SearchMode.Normal, Strings.Br_ModeNormal),
        (SearchMode.Linguistic, Strings.Br_ModeLinguistic), (SearchMode.Fuzzy, Strings.Br_ModeFuzzy), (SearchMode.FullText, Strings.Br_ModeFullText),
        (SearchMode.Pattern, Strings.Br_ModePattern),
    ];

    /// <summary>The termbase chosen in the Termbases panel, or null when "All open termbases" is.</summary>
    private OpenTermbase? Current => _selection.IsAll ? null : _selection.Current;

    private bool IsAll => _selection.IsAll;

    /// <summary>The termbase of the entry shown (in "All open termbases", the one its hit came from).</summary>
    private OpenTermbase? Shown => _current is { } c ? _termbases.Items.FirstOrDefault(t => t.FilePath == c.File) : null;

    /// <summary>
    /// The index of a termbase for a language chosen in "All open termbases": the same name, or else the same
    /// language by code (EN-GB matches EN-US), so termbases that name their languages differently still meet.
    /// </summary>
    private static TermIndex? MatchIndex(OpenTermbase open, TermIndex? wanted)
    {
        if (wanted is null) return null;
        var byName = open.Termbase.Indexes.FirstOrDefault(i => i.Name.Equals(wanted.Name, StringComparison.OrdinalIgnoreCase));
        if (byName is not null) return byName;
        var language = Terminology.Languages.MultiTermLocales.ToCulture(wanted.Locale)?.TwoLetterISOLanguageName;
        return language is null ? null : open.Termbase.Indexes.FirstOrDefault(i =>
            Terminology.Languages.MultiTermLocales.ToCulture(i.Locale)?.TwoLetterISOLanguageName == language);
    }

    private TermIndex? Source => (_source.SelectedItem as ComboBoxItem)?.Tag as TermIndex;

    private TermIndex? Target => (_target.SelectedItem as ComboBoxItem)?.Tag as TermIndex;

    // ---- termbases and languages ----

    private void TermbasesChanged()
    {
        // The termbase being edited was closed: the edit goes with it.
        if (_editor is not null && _editing is { } editing && !_termbases.Items.Contains(editing))
        {
            _editor = null;
            _editing = null;
            _leftPanel.IsEnabled = true;
            _toolbar.IsEnabled = true;
            EditingChanged?.Invoke(false);
        }
        _root.Content = _termbases.Items.Count == 0
            ? UiKit.EmptyState("Browse", Strings.Br_EmptyTitle, Strings.Br_EmptyText)
            : _content;
    }

    private void TermbaseChanged()
    {
        if (_quiet || (Current is null && !IsAll)) return;
        // The languages to choose from: the termbase's, or for all termbases every name any of them has.
        IReadOnlyList<TermIndex> indexes;
        if (Current is { } open)
        {
            indexes = open.Termbase.Indexes;
        }
        else
        {
            indexes = _termbases.Items.SelectMany(t => t.Termbase.Indexes)
                .GroupBy(i => i.Name, StringComparer.OrdinalIgnoreCase).Select(g => g.First())
                .OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }
        _quiet = true;
        _source.Items.Clear();
        _target.Items.Clear();
        _target.Items.Add(new ComboBoxItem { Content = Strings.Br_NoTarget, Tag = null });
        foreach (var i in indexes)
        {
            // With the language's flag (#54); the item reads as the name for screen readers and typing.
            _source.Items.Add(new ComboBoxItem { Content = new LanguageChoice(i.Name, i.Locale), ContentTemplate = LanguageFlag.ChoiceTemplate, Tag = i, ToolTip = i.Locale });
            _target.Items.Add(new ComboBoxItem { Content = new LanguageChoice(i.Name, i.Locale), ContentTemplate = LanguageFlag.ChoiceTemplate, Tag = i, ToolTip = i.Locale });
        }
        ComboBoxItem? Find(ComboBox box, string? name) =>
            box.Items.Cast<ComboBoxItem>().FirstOrDefault(i => i.Tag is TermIndex t && t.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        // Without a remembered choice: for all termbases, the languages most of them have; otherwise the first two.
        var common = Current is null
            ? indexes.OrderByDescending(i => _termbases.Items.Count(t => MatchIndex(t, i) is not null)).Select(i => i.Name).ToList()
            : indexes.Select(i => i.Name).ToList();
        _source.SelectedItem = Find(_source, _settings.BrowseSource) ?? Find(_source, common.FirstOrDefault()) ?? _source.Items[0];
        _target.SelectedItem = Find(_target, _settings.BrowseTarget)
            ?? (common.Count > 1 ? Find(_target, common[1]) : null)
            ?? _target.Items[0];
        _quiet = false;
        _current = null;
        _showingHits = false;
        FillFilters();
        FillInputModels();
        LanguagesChanged();
    }

    private void LanguagesChanged()
    {
        if (_quiet || Source is null) return;
        // Source and target the same language says nothing; the target falls back to none.
        if (Target is { } t && t.Name.Equals(Source.Name, StringComparison.OrdinalIgnoreCase))
        {
            _quiet = true;
            _target.SelectedIndex = 0;
            _quiet = false;
        }
        // Terms in the list and the search box read in the source language's direction, whatever the interface's.
        var direction = LanguageManager.DirectionOf(Source.Locale);
        _list.Tag = direction;
        _search.FlowDirection = direction;
        if (LanguageManager.XmlLanguageOf(Source.Locale) is { } xmlLang) _list.Language = _search.Language = xmlLang;
        _settings.BrowseSource = Source.Name;
        _settings.BrowseTarget = Target?.Name;
        // A filter's Source and Target are these languages.
        ComputeFilter();
        if (_showingHits) RunSearch();
        else ShowIndex();
        Redraw();
    }

    private void Swap()
    {
        if (Source is not { } s || Target is not { } t) return;
        _quiet = true;
        _source.SelectedItem = _source.Items.Cast<ComboBoxItem>().First(i => Equals(i.Tag, t));
        _target.SelectedItem = _target.Items.Cast<ComboBoxItem>().First(i => Equals(i.Tag, s));
        _quiet = false;
        LanguagesChanged();
    }

    // ---- the list ----

    /// <summary>The whole index alphabetically, virtualised, scrolled to what has been typed.</summary>
    private void ShowIndex()
    {
        _searchRun++;
        _typing.Stop();
        if (IsAll)
        {
            // Across termbases there is no single alphabetical index: the list waits for a search.
            _showingHits = false;
            _quiet = true;
            _list.ItemsSource = null;
            _quiet = false;
            _listInfo.Text = Strings.Br_AllHint;
            return;
        }
        if (Current is not { } open || Source is not { } src) return;
        var list = open.Termbase.TermList(src.Id);
        if (_filterEntries is { } entries) list = list.Only(entries);
        _showingHits = false;
        _lastQuery = null;
        _quiet = true;
        _list.ItemsSource = new IndexItems(list, open.FilePath);
        _quiet = false;
        _listInfo.Text = _filterEntries is null
            ? string.Format(CultureInfo.CurrentCulture, Strings.Br_IndexCount, list.Count, LanguageManager.Data(src.Name))
            : string.Format(CultureInfo.CurrentCulture, Strings.Br_IndexCountFiltered, list.Count, LanguageManager.Data(src.Name), LanguageManager.Data(ChosenFilter?.Name ?? ""));
        // With nothing typed and nothing shown yet, show the first entry of the list.
        if (_current is null && list.Count > 0)
        {
            _quiet = true;
            if (_list.SelectedIndex < 0) _list.SelectedIndex = 0;
            _quiet = false;
            ShowSelected();
        }
    }

    /// <summary>Typing searches after a short pause (#64); an empty box goes back to the alphabetical list.</summary>
    private void Typed()
    {
        _typing.Stop();
        if (_search.Text.Trim().Length == 0)
        {
            if (_showingHits || IsAll) ShowIndex();
            return;
        }
        _typing.Start();
    }

    private void SearchKeys(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Enter:
                if (_search.Text.Trim().Length == 0) ShowIndex();
                else RunSearch();
                e.Handled = true;
                break;
            case Key.Escape:
                _search.Clear();
                ShowIndex();
                e.Handled = true;
                break;
            case Key.Down:
                if (_list.Items.Count > 0)
                {
                    if (_list.SelectedIndex < 0) _list.SelectedIndex = 0;
                    (_list.ItemContainerGenerator.ContainerFromIndex(_list.SelectedIndex) as ListBoxItem)?.Focus();
                    ShowSelected();
                    e.Handled = true;
                }
                break;
        }
    }

    /// <summary>
    /// Searches the chosen termbase, or every open termbase with an index for the chosen language, in that language or
    /// with "every language" in all of them (#64).  Across termbases the hits are merged as one termbase orders them
    /// (<see cref="SearchRanking"/>), each labelled with its termbase.  Typing runs it on a background thread
    /// (<paramref name="background"/>); a search that finishes after a later one is dropped.
    /// </summary>
    private async void RunSearch(bool background = false)
    {
        _typing.Stop();
        if (Source is not { } src) return;
        var text = _search.Text.Trim();
        if (text.Length == 0) { ShowIndex(); return; }
        var mode = Mode;
        var run = ++_searchRun;
        if (mode == SearchMode.Pattern && new BatchMatch(MatchMode.Pattern, text).PatternError() is int at)
        {
            // A pattern being typed is often unfinished: say where it goes wrong and leave the list as it is.
            _listInfo.Text = string.Format(CultureInfo.CurrentCulture, Strings.Br_PatternError, at);
            return;
        }
        var searches = PlanSearch(src, text, mode);
        _lastQuery = IsAll ? null : searches.FirstOrDefault().Query;
        var culture = Terminology.Languages.MultiTermLocales.ToCulture(src.Locale) ?? CultureInfo.InvariantCulture;
        var comparer = culture.CompareInfo.GetStringComparer(CompareOptions.IgnoreCase);
        List<(SearchHit Hit, OpenTermbase Open)> hits;
        try
        {
            hits = background
                ? await Task.Run(() => Collect(searches, mode, comparer))
                : Collect(searches, mode, comparer);
        }
        catch (Exception ex)
        {
            if (run != _searchRun) return;
            Log.Error("Search failed.", ex);
            _status(Strings.Br_SearchFailed);
            return;
        }
        if (run != _searchRun) return;
        ShowHits(hits);
    }

    /// <summary>What to search in each termbase: its index for the source language (or, searching every language, its
    /// first when it hasn't that language), with the target, the filter and the options chosen.</summary>
    private List<(OpenTermbase Open, SearchQuery Query)> PlanSearch(TermIndex src, string text, SearchMode mode)
    {
        var plan = new List<(OpenTermbase, SearchQuery)>();
        var targets = IsAll ? _termbases.Items.ToList() : Current is { } one ? [one] : [];
        var everyLanguage = _settings.SearchAllLanguages;
        foreach (var open in targets)
        {
            var index = IsAll ? MatchIndex(open, src) : src;
            if (index is null && everyLanguage) index = open.Termbase.Indexes.FirstOrDefault();
            if (index is null) continue;
            var target = IsAll ? MatchIndex(open, Target) : Target;
            // A termbase without the target language has no entries with a target term.
            if (Target is not null && target is null) continue;
            plan.Add((open, new SearchQuery(text, index.Id)
            {
                Mode = mode,
                MaxHits = MaxHits,
                TargetIndexId = target?.Id,
                Entries = IsAll ? null : _filterEntries,
                MatchAccents = _settings.SearchMatchAccents,
                IndexIds = everyLanguage ? open.Termbase.Indexes.Select(i => i.Id).ToList() : null,
            }));
        }
        return plan;
    }

    /// <summary>Runs the searches (on any thread) and merges their hits.</summary>
    private static List<(SearchHit Hit, OpenTermbase Open)> Collect(List<(OpenTermbase Open, SearchQuery Query)> searches, SearchMode mode, StringComparer comparer)
    {
        var hits = searches.SelectMany(s => s.Open.Termbase.Search(s.Query).Select(h => (Hit: h, s.Open))).ToList();
        return searches.Count <= 1 ? hits : SearchRanking.Order(hits, h => h.Hit, mode, comparer).Take(MaxHits).ToList();
    }

    private void ShowHits(List<(SearchHit Hit, OpenTermbase Open)> hits)
    {
        var items = hits.Select(h => new ListItem(h.Hit.Term, h.Hit.EntryId, Detail(h.Hit, h.Open), h.Open.FilePath) { Highlights = h.Hit.Highlights }).ToList();
        _showingHits = true;
        _quiet = true;
        _list.ItemsSource = items;
        _quiet = false;
        _listInfo.Text = items.Count == 0
            ? Strings.Br_NoHits
            : string.Format(CultureInfo.CurrentCulture, items.Count >= MaxHits ? Strings.Br_HitsMax : Strings.Br_Hits, items.Count);
        if (!IsAll && _filterEntries is not null)
            _listInfo.Text += "  " + string.Format(CultureInfo.CurrentCulture, Strings.Br_InFilter, LanguageManager.Data(ChosenFilter?.Name ?? ""));
        if (items.Count > 0)
        {
            // Show the first hit directly: replacing the list can leave the selection at the same index without a
            // change event, which kept the entry from before the search on screen.
            _quiet = true;
            _list.SelectedIndex = 0;
            _quiet = false;
            ShowSelected();
        }
    }

    /// <summary>
    /// What the list says beside a hit (#64): how it matched (Best match and Linguistic), its score (Fuzzy), or the
    /// field it was found in (Full text); then its language when every language is searched, and its termbase across
    /// termbases.  Screen readers hear it after the term.
    /// </summary>
    private string Detail(SearchHit h, OpenTermbase open)
    {
        var parts = new List<string>();
        var how = h.FieldName ?? (Mode switch
        {
            SearchMode.BestMatch or SearchMode.Linguistic => MatchLabel(h),
            _ when h.Score < 100 => string.Format(CultureInfo.CurrentCulture, Strings.Br_MatchScore, h.Score),
            _ => null,
        });
        if (how is { Length: > 0 }) parts.Add(how);
        if (_settings.SearchAllLanguages && open.Termbase.Indexes.FirstOrDefault(i => i.Id == h.IndexId) is { } index) parts.Add(LanguageManager.Data(index.Name));
        if (IsAll) parts.Add(LanguageManager.Data(open.Summary.Name));
        return string.Join(" · ", parts);
    }

    private static string MatchLabel(SearchHit h) => h.Match switch
    {
        MatchKind.Exact => Strings.Br_MatchExact,
        MatchKind.WordForm or MatchKind.WordFormWithin => Strings.Br_MatchWordForm,
        MatchKind.StartsWith => Strings.Br_MatchStartsWith,
        MatchKind.Words => Strings.Br_MatchWords,
        MatchKind.Contains => Strings.Br_MatchContains,
        MatchKind.Similar => string.Format(CultureInfo.CurrentCulture, Strings.Br_MatchSimilar, h.Score),
        _ => "",
    };

    /// <summary>The search options under their button (#64): search the source language or every language, and whether
    /// accents count.  Each choice searches again at once.</summary>
    private void ShowSearchOptions()
    {
        var menu = new ContextMenu { PlacementTarget = _options, Placement = PlacementMode.Bottom };
        var searchIn = new MenuItem { Header = Strings.Br_SearchIn };
        foreach (var (all, label) in new[] { (false, Strings.Br_SearchInSource), (true, Strings.Br_SearchInAll) })
        {
            var item = new MenuItem { Header = label, IsCheckable = true, IsChecked = _settings.SearchAllLanguages == all };
            item.Click += (_, _) => { _settings.SearchAllLanguages = all; if (_showingHits) RunSearch(); };
            searchIn.Items.Add(item);
        }
        menu.Items.Add(searchIn);
        menu.Items.Add(new Separator());
        var accents = new MenuItem { Header = Strings.Br_MatchAccents, IsCheckable = true, IsChecked = _settings.SearchMatchAccents };
        accents.Click += (_, _) => { _settings.SearchMatchAccents = accents.IsChecked; if (_showingHits) RunSearch(); };
        System.Windows.Automation.AutomationProperties.SetHelpText(accents, Strings.Br_MatchAccentsTip);
        menu.Items.Add(accents);
        menu.IsOpen = true;
    }

    // ---- the filter (#53) ----

    /// <summary>The filter chosen, or null for all entries.</summary>
    private TermbaseFilter? ChosenFilter => (_filter.SelectedItem as ComboBoxItem)?.Tag as TermbaseFilter;

    /// <summary>The termbase's filters to choose from: all entries first, then each saved filter (those vocabula can't run shown but not chosen).</summary>
    private void FillFilters(long? choose = null)
    {
        var wasQuiet = _quiet;
        _quiet = true;
        _filter.Items.Clear();
        _filter.Items.Add(new ComboBoxItem { Content = Strings.Br_FilterNone, Tag = null });
        var open = Current;
        if (open is not null)
        {
            try
            {
                foreach (var f in open.Termbase.Filters())
                {
                    var item = new ComboBoxItem { Content = f.Name, Tag = f, IsEnabled = f.CanRun };
                    item.ToolTip = f.CanRun ? (f.Description.Length > 0 ? f.Description : null) : Strings.Br_FilterCantRun;
                    if (!f.CanRun) System.Windows.Automation.AutomationProperties.SetHelpText(item, Strings.Br_FilterCantRun);
                    _filter.Items.Add(item);
                }
            }
            catch (Exception ex)
            {
                Log.Error("Reading the termbase's filters failed.", ex);
            }
        }
        var wanted = choose ?? (open is not null && _chosenFilters.TryGetValue(open.FilePath, out var id) ? id : null);
        _filter.SelectedItem = _filter.Items.Cast<ComboBoxItem>().FirstOrDefault(i => i.Tag is TermbaseFilter f && f.Id == wanted && f.CanRun) ?? _filter.Items[0];
        // Filters work on one termbase at a time.
        _filter.IsEnabled = open is not null;
        _filter.ToolTip = open is null ? Strings.Br_FilterOneTermbase : Strings.Br_FilterTip;
        _filterNew.IsEnabled = open is { Termbase.ReadOnly: false };
        _filterEdit.IsEnabled = open is { Termbase.ReadOnly: false } && ChosenFilter is not null;
        _quiet = wasQuiet;
    }

    private void FilterChanged()
    {
        if (Current is { } open)
        {
            if (ChosenFilter is { } f) _chosenFilters[open.FilePath] = f.Id;
            else _chosenFilters.Remove(open.FilePath);
        }
        _filterEdit.IsEnabled = Current is { Termbase.ReadOnly: false } && ChosenFilter is not null;
        _current = null;
        ComputeFilter();
        if (_showingHits) RunSearch();
        else ShowIndex();
        Redraw();
    }

    /// <summary>The chosen filter's entries, with the source and target languages chosen here.</summary>
    private void ComputeFilter()
    {
        _filterEntries = null;
        if (IsAll || Current is not { } open || ChosenFilter is not { CanRun: true } f) return;
        try
        {
            _filterEntries = open.Termbase.FilterEntries(f.Conditions, Source?.Name, Target?.Name);
        }
        catch (Exception ex)
        {
            Log.Error($"Filter {f.Id} failed.", ex);
            _status(Strings.Br_FilterFailed);
        }
    }

    /// <summary>The Filter window: a new filter, or the one chosen.  Saving chooses it; deleting goes back to all entries.</summary>
    private void EditFilter(TermbaseFilter? filter)
    {
        if (_editor is not null || Current is not { Termbase.ReadOnly: false } open) return;
        var window = new FilterWindow(open, filter, Source?.Name, Target?.Name, (id, name) => FilterSaved(open, id, name)) { Owner = UiKit.OwnerOf(this) };
        window.ShowDialog();
    }

    private void FilterSaved(OpenTermbase open, long? id, string name)
    {
        if (id is long saved) _chosenFilters[open.FilePath] = saved;
        else _chosenFilters.Remove(open.FilePath);
        _status(string.Format(CultureInfo.CurrentCulture, id is null ? Strings.Filter_Deleted : Strings.Filter_Saved, LanguageManager.Data(name)));
        if (Current != open) return;
        FillFilters(id);
        FilterChanged();
    }

    /// <summary>For check pictures and the accessibility report (#53): the Filter window with an example filter, not shown.</summary>
    internal FilterWindow? FilterWindowForCheck()
    {
        if (Current is not { } open || Source is not { } src) return null;
        var status = open.Termbase.Definition.Fields.FirstOrDefault(f => f.Type == Terminology.Definition.FieldType.Picklist);
        var conditions = new List<FilterCondition>();
        if (status is not null)
        {
            var place = open.Termbase.Definition.TermLevel?.Children.Any(c => c.Name == status.Name) == true ? FilterLevel.Term
                : open.Termbase.Definition.IndexLevel?.Children.Any(c => c.Name == status.Name) == true ? FilterLevel.Language : FilterLevel.Entry;
            conditions.Add(FilterCondition.OnField(status.Name, place, FilterCondition.Source, FilterOperator.Equals, status.Picklist.FirstOrDefault() ?? ""));
        }
        conditions.Add(FilterCondition.Term(FilterCondition.Target, FilterOperator.IsMissing));
        conditions.Add(FilterCondition.Term(FilterCondition.Source, FilterOperator.HasSynonyms) with { And = false });
        var example = new TermbaseFilter(0, Strings.Filter_ExampleName, "", conditions, true);
        return new FilterWindow(open, example, src.Name, Target?.Name, (_, _) => { });
    }

    /// <summary>For check pictures (#53): chooses the termbase's first filter vocabula can run.</summary>
    public void ChooseFirstFilter()
    {
        if (_filter.Items.Cast<ComboBoxItem>().FirstOrDefault(i => i.Tag is TermbaseFilter { CanRun: true }) is { } item) _filter.SelectedItem = item;
    }

    // ---- the input model (#65) ----

    /// <summary>The input model chosen, or null for none.</summary>
    private TermbaseInputModel? ChosenModel => (_inputModel.SelectedItem as ComboBoxItem)?.Tag as TermbaseInputModel;

    /// <summary>The termbase's input models to choose from: none first, then each saved one.</summary>
    private void FillInputModels(long? choose = null)
    {
        var wasQuiet = _quiet;
        _quiet = true;
        _inputModel.Items.Clear();
        _inputModel.Items.Add(new ComboBoxItem { Content = Strings.Br_InputModelNone, Tag = null });
        var open = Current;
        if (open is not null)
        {
            try
            {
                foreach (var m in open.Termbase.InputModels())
                    _inputModel.Items.Add(new ComboBoxItem { Content = m.Name, Tag = m, ToolTip = m.Description.Length > 0 ? m.Description : null });
            }
            catch (Exception ex)
            {
                Log.Error("Reading the termbase's input models failed.", ex);
            }
        }
        var wanted = choose ?? (open is not null && _chosenModels.TryGetValue(open.FilePath, out var id) ? id : null);
        _inputModel.SelectedItem = _inputModel.Items.Cast<ComboBoxItem>().FirstOrDefault(i => i.Tag is TermbaseInputModel m && m.Id == wanted) ?? _inputModel.Items[0];
        // New entries need one termbase, and so do input models.
        _inputModel.IsEnabled = open is not null;
        _inputModel.ToolTip = open is null ? Strings.Br_InputModelOneTermbase : Strings.Br_InputModelTip;
        _modelNew.IsEnabled = open is { Termbase.ReadOnly: false };
        _modelEdit.IsEnabled = open is { Termbase.ReadOnly: false } && ChosenModel is not null;
        _quiet = wasQuiet;
    }

    private void InputModelChanged()
    {
        if (Current is { } open)
        {
            if (ChosenModel is { } m) _chosenModels[open.FilePath] = m.Id;
            else _chosenModels.Remove(open.FilePath);
        }
        _modelEdit.IsEnabled = Current is { Termbase.ReadOnly: false } && ChosenModel is not null;
    }

    /// <summary>The input model chosen for a termbase, read afresh (it may have changed with the definition), or null.</summary>
    private TermbaseInputModel? ModelFor(OpenTermbase open)
    {
        if (_exampleModel is not null) return _exampleModel;
        if (!_chosenModels.TryGetValue(open.FilePath, out var id)) return null;
        try
        {
            return open.Termbase.InputModels().FirstOrDefault(m => m.Id == id);
        }
        catch (Exception ex)
        {
            Log.Error("Reading the chosen input model failed.", ex);
            return null;
        }
    }

    /// <summary>The Input model window: a new model, or the one chosen.  Saving chooses it; deleting goes back to none.</summary>
    private void EditInputModel(TermbaseInputModel? model)
    {
        if (_editor is not null || Current is not { Termbase.ReadOnly: false } open) return;
        var window = new InputModelWindow(open, model, (id, name) => InputModelSaved(open, id, name)) { Owner = UiKit.OwnerOf(this) };
        window.ShowDialog();
    }

    private void InputModelSaved(OpenTermbase open, long? id, string name)
    {
        if (id is long saved) _chosenModels[open.FilePath] = saved;
        else _chosenModels.Remove(open.FilePath);
        _status(string.Format(CultureInfo.CurrentCulture, id is null ? Strings.InputModel_Deleted : Strings.InputModel_Saved, LanguageManager.Data(name)));
        if (Current == open) FillInputModels(id);
    }

    /// <summary>
    /// For check pictures and the accessibility report (#65): an example model on the chosen termbase, not saved, with a
    /// picklist field on each term starting on its last value and read-only, and the first entry field required.
    /// </summary>
    private TermbaseInputModel? ExampleModel(OpenTermbase open)
    {
        var def = open.Termbase.Definition;
        var fields = new List<InputModelField>();
        if (def.Structure.Children.FirstOrDefault(c => c.Level == Terminology.Definition.StructureLevel.Field) is { } entryField)
            fields.Add(new InputModelField(entryField.Name, DefinitionUsage.Place.Entry, Required: true));
        if (def.IndexLevel?.Children.FirstOrDefault(c => c.Level == Terminology.Definition.StructureLevel.Field) is { } languageField)
            fields.Add(new InputModelField(languageField.Name, DefinitionUsage.Place.Language));
        foreach (var node in def.TermLevel?.Children.Where(c => c.Level == Terminology.Definition.StructureLevel.Field) ?? [])
        {
            var fd = def.Field(node.Name);
            fields.Add(fd is { Type: Terminology.Definition.FieldType.Picklist, Picklist.Count: > 0 }
                ? new InputModelField(node.Name, DefinitionUsage.Place.Term, fd.Picklist[^1], ReadOnly: true)
                : new InputModelField(node.Name, DefinitionUsage.Place.Term));
        }
        return fields.Count == 0 ? null : new TermbaseInputModel(0, Strings.InputModel_ExampleName, "", fields);
    }

    /// <summary>For check pictures (#65): the Input model window with the example model, not shown.</summary>
    internal InputModelWindow? InputModelWindowForCheck() =>
        Current is { } open && ExampleModel(open) is { } model ? new InputModelWindow(open, model, (_, _) => { }) : null;

    /// <summary>For check pictures (#65): a new entry in the editor, started from the example model.</summary>
    public void NewEntryWithExampleModel()
    {
        if (Current is not { } open || ExampleModel(open) is not { } model) return;
        _exampleModel = model;
        NewEntry();
    }

    // ---- the entry ----

    private void ShowSelected()
    {
        if (_list.SelectedItem is not ListItem item) return;
        Navigate(item.File, item.EntryId, record: true);
    }

    private void Navigate(string file, int entryId, bool record)
    {
        if (record && _current is { } now && now != (file, entryId))
        {
            _backStack.Add(now);
            if (_backStack.Count > 100) _backStack.RemoveAt(0);
            _forwardStack.Clear();
        }
        _current = (file, entryId);
        Redraw();
    }

    private void Step(List<(string File, int Entry)> from, List<(string File, int Entry)> to)
    {
        while (from.Count > 0)
        {
            var target = from[^1];
            from.RemoveAt(from.Count - 1);
            if (!_termbases.Items.Any(t => t.FilePath == target.File)) continue;
            if (_current is { } now) to.Add(now);
            if (!IsAll) SelectTermbase(target.File);
            Navigate(target.File, target.Entry, record: false);
            return;
        }
    }

    private void SelectTermbase(string file)
    {
        if (_termbases.Items.FirstOrDefault(t => t.FilePath == file) is { } open && Current != open) _selection.Select(open);
    }

    private void Redraw()
    {
        if (_editor is not null) return;
        _back.IsEnabled = _backStack.Count > 0;
        _forward.IsEnabled = _forwardStack.Count > 0;
        var open = Shown;
        var entry = open is null ? null : open.Termbase.GetEntry(_current!.Value.Entry);
        // New needs one termbase to put the entry in; the others act on the entry shown.
        _newEntry.IsEnabled = Current is { Termbase.ReadOnly: false };
        _edit.IsEnabled = _duplicate.IsEnabled = _delete.IsEnabled = open is { Termbase.ReadOnly: false } && entry is not null;
        _changes.Visibility = open?.Termbase.RecordHistory == true ? Visibility.Visible : Visibility.Collapsed;
        _changes.IsEnabled = entry is not null && _editor is null;
        // A batch works on one termbase (#51).
        _batch.IsEnabled = Current is { Termbase.ReadOnly: false };
        if (entry is null)
        {
            _entryHost.Content = UiKit.EmptyState("Browse", Strings.Br_NoEntryTitle, Strings.Br_NoEntryText);
            return;
        }
        var options = new EntryRenderOptions
        {
            LanguageOrder = new[] { Source?.Name, Target?.Name }.OfType<string>().ToList(),
            SourceIndex = Source?.Name,
            TargetIndex = Target?.Name,
            ShowHistory = _history.IsChecked == true,
            TermbaseName = IsAll ? open!.Summary.Name : null,
            ChangeEverywhere = !IsAll && Current is { Termbase.ReadOnly: false } ? ChangeEverywhere : null,
        };
        // The layout chosen in the toolbar and Settings is the view's own (EntryView).
        _entryView.Show(entry, options, open!.Termbase.GetFile, Follow, _current!.Value, EntryView.NameOf(entry));
        _entryHost.Content = _entryView;
    }

    /// <summary>The View list's choices (#31).</summary>
    public static IReadOnlyList<(EntryViewKind Kind, string Label)> ViewChoices =>
    [
        (EntryViewKind.TermsOnly, Strings.Br_ViewTerms),
        (EntryViewKind.TermFields, Strings.Br_ViewTermFields),
        (EntryViewKind.Full, Strings.Br_ViewFull),
    ];

    /// <summary>The choices for the entry fields' place (#31).</summary>
    public static IReadOnlyList<(EntryFieldsPlace Place, string Label)> PlaceChoices =>
    [
        (EntryFieldsPlace.Above, Strings.Br_PlaceAbove),
        (EntryFieldsPlace.Below, Strings.Br_PlaceBelow),
        (EntryFieldsPlace.Beside, Strings.Br_PlaceBeside),
        (EntryFieldsPlace.Off, Strings.Br_PlaceOff),
    ];

    /// <summary>
    /// The Layout menu under its button: where the entry fields go (only with the full entry, the one view that shows
    /// them), languages side by side, source and target only, and compact spacing.  Each choice shows at once.
    /// </summary>
    private void ShowLayoutMenu()
    {
        var menu = new ContextMenu { PlacementTarget = _layout, Placement = PlacementMode.Bottom };
        var fields = new MenuItem { Header = Strings.Entry_Fields, IsEnabled = _settings.EntryView == EntryViewKind.Full };
        foreach (var (place, label) in PlaceChoices)
        {
            var item = new MenuItem { Header = label, IsCheckable = true, IsChecked = _settings.EntryFieldsPlace == place };
            item.Click += (_, _) => { _settings.EntryFieldsPlace = place; Redraw(); };
            fields.Items.Add(item);
        }
        menu.Items.Add(fields);
        menu.Items.Add(new Separator());
        foreach (var (label, get, set) in new (string, Func<bool>, Action<bool>)[]
        {
            (Strings.Br_SideBySide, () => _settings.EntryLanguagesSideBySide, v => _settings.EntryLanguagesSideBySide = v),
            (Strings.Br_SourceTargetOnly, () => _settings.EntrySourceTargetOnly, v => _settings.EntrySourceTargetOnly = v),
            (Strings.Br_Compact, () => _settings.EntryCompact, v => _settings.EntryCompact = v),
        })
        {
            var item = new MenuItem { Header = label, IsCheckable = true, IsChecked = get() };
            item.Click += (_, _) => { set(item.IsChecked); Redraw(); };
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    /// <summary>A view chosen by its shortcut (TDD 4.4): as if chosen from the View list.  Not while editing.</summary>
    public void SetView(EntryViewKind kind)
    {
        if (_editor is not null) return;
        _view.SelectedItem = _view.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (EntryViewKind)i.Tag == kind) ?? _view.SelectedItem;
    }

    /// <summary>The History switch by its shortcut (TDD 4.4).  Not while editing.</summary>
    public void ToggleHistory()
    {
        if (_editor is null) _history.IsChecked = _history.IsChecked != true;
    }

    /// <summary>The entry view's layout changed elsewhere (Settings): the View list follows, and the entry is drawn again.</summary>
    public void LayoutChanged()
    {
        _view.SelectedItem = _view.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (EntryViewKind)i.Tag == _settings.EntryView) ?? _view.SelectedItem;
        Redraw();
    }

    /// <summary>Follows a cross-reference: a web address opens in the browser, an entry or term opens here.</summary>
    private void Follow(LinkTarget target)
    {
        if (Shown is not { } open) return;
        switch (target.Kind)
        {
            case LinkKind.Web:
                Process.Start(new ProcessStartInfo(target.Value) { UseShellExecute = true });
                return;
            case LinkKind.Entry when int.TryParse(target.Value, out var id) && open.Termbase.GetEntry(id) is not null:
                Navigate(open.FilePath, id, record: true);
                return;
            case LinkKind.Term:
                var indexes = target.Index is { } name
                    ? open.Termbase.Indexes.Where(i => i.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                    : open.Termbase.Indexes;
                foreach (var index in indexes)
                {
                    var hit = open.Termbase.Search(new SearchQuery(target.Value, index.Id) { Mode = SearchMode.Exact, MaxHits = 1 }).FirstOrDefault();
                    if (hit is null) continue;
                    Navigate(open.FilePath, hit.EntryId, record: true);
                    return;
                }
                break;
        }
        _status(string.Format(CultureInfo.CurrentCulture, Strings.Br_LinkNotFound, LanguageManager.Data(target.Value)));
    }

    // ---- editing ----

    /// <summary>The entry shown, if it is in the selected termbase.</summary>
    private Terminology.Model.Entry? ShownEntry() =>
        Shown is { } open && _current is { } c ? open.Termbase.GetEntry(c.Entry) : null;

    private IReadOnlyList<string> LanguageOrder => new[] { Source?.Name, Target?.Name }.OfType<string>().ToList();

    private void NewEntry()
    {
        if (_editor is not null || Current is not { Termbase.ReadOnly: false } open) return;
        var languages = new[] { Source?.Name, Target?.Name }.OfType<string>()
            .Select(n => open.Termbase.Definition.Index(n)).OfType<Terminology.Definition.IndexDefinition>();
        StartEditing(open, EntryEditor.NewEntry(open.Termbase.Definition, languages, ModelFor(open)), isNew: true);
    }

    /// <summary>Opens the entry shown in the editor.</summary>
    public void EditShown() => EditEntry();

    /// <summary>Chooses "All open termbases" (if <paramref name="all"/>) and runs a search, for check pictures.</summary>
    public void SearchFor(string text, bool all, string? source = null)
    {
        if (all) _selection.SelectAll();
        if (source is not null && _source.Items.Cast<ComboBoxItem>().FirstOrDefault(i => i.Tag is TermIndex t && t.Name.Equals(source, StringComparison.OrdinalIgnoreCase)) is { } lang)
            _source.SelectedItem = lang;
        _search.Text = text;
        RunSearch();
    }

    private void EditEntry()
    {
        if (_editor is not null || Shown is not { Termbase.ReadOnly: false } open || ShownEntry() is not { } entry) return;
        StartEditing(open, entry, isNew: false);
    }

    private void DuplicateEntry()
    {
        if (_editor is not null || Shown is not { Termbase.ReadOnly: false } open || ShownEntry() is not { } entry) return;
        StartEditing(open, entry.Duplicate(), isNew: true);
    }

    private void DeleteEntry()
    {
        // Several selected: a batch delete of them, with its preview (#51).
        if (_editor is null && _list.SelectedItems.Count > 1 && Current is { Termbase.ReadOnly: false })
        {
            var ids = _list.SelectedItems.OfType<ListItem>().Select(i => i.EntryId).Distinct().ToList();
            OpenBatch(new BatchStart { Verb = BatchVerb.Delete, Selected = ids, Scope = "selected" });
            return;
        }
        if (_editor is not null || Shown is not { Termbase.ReadOnly: false } open || ShownEntry() is not { } entry) return;
        var term = entry.Language(Source?.Name ?? "")?.Terms.FirstOrDefault()?.Text ?? entry.Languages.SelectMany(l => l.Terms).FirstOrDefault()?.Text ?? "";
        var question = string.Format(CultureInfo.CurrentCulture, Strings.Br_DeleteQuestion, entry.Id, LanguageManager.Data(term));
        if (MessageDialog.Show(Window.GetWindow(this), question, Strings.App_Name, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;
        try
        {
            var position = _list.SelectedIndex;
            open.Termbase.DeleteEntry(entry.Id, _settings.UserName);
            Log.Info($"Deleted entry {entry.Id} in {Path.GetFileName(open.FilePath)}.");
            _status(string.Format(CultureInfo.CurrentCulture, Strings.Br_Deleted, entry.Id));
            _current = null;
            _backStack.RemoveAll(s => s == (open.FilePath, entry.Id));
            _forwardStack.RemoveAll(s => s == (open.FilePath, entry.Id));
            RefreshList();
            if (_list.Items.Count > 0) _list.SelectedIndex = Math.Clamp(position, 0, _list.Items.Count - 1);
            else Redraw();
        }
        catch (TermbaseException ex)
        {
            MessageDialog.Show(Window.GetWindow(this), LibraryText.Describe(ex), Strings.App_Name, MessageBoxButton.OK, MessageBoxImage.Warning, MessageBoxResult.OK);
        }
    }

    private void StartEditing(OpenTermbase open, Terminology.Model.Entry entry, bool isNew)
    {
        var copy = isNew ? entry : entry.Clone();
        _editor = new EntryEditor(open, copy, isNew, _settings.UserName, LanguageOrder, _settings,
            saved: id => FinishEditing(open, id),
            cancelled: () => FinishEditing(open, null),
            model: ModelFor(open));
        _editing = open;
        _leftPanel.IsEnabled = false;
        _toolbar.IsEnabled = false;
        EditingChanged?.Invoke(true);
        _entryHost.Content = _editor;
    }

    private void FinishEditing(OpenTermbase open, int? savedId)
    {
        _editor = null;
        _editing = null;
        _leftPanel.IsEnabled = true;
        _toolbar.IsEnabled = true;
        EditingChanged?.Invoke(false);
        if (savedId is int id)
        {
            _status(string.Format(CultureInfo.CurrentCulture, Strings.Br_Saved, id));
            RefreshList();
            Navigate(open.FilePath, id, record: true);
            SelectInList(id);
        }
        else Redraw();
    }

    // ---- batch changes (#51) ----

    /// <summary>The Batch window, on the search hits, the selection or every entry.</summary>
    public void Batch()
    {
        var selected = _list.SelectedItems.OfType<ListItem>().Select(i => i.EntryId).Distinct().ToList();
        OpenBatch(new BatchStart
        {
            Selected = selected.Count > 1 ? selected : [],
            Scope = selected.Count > 1 ? "selected" : _showingHits && _lastQuery is not null ? "hits" : _filterEntries is not null ? "filter" : "all",
        });
    }

    /// <summary>For check pictures and the accessibility report (#51): the Batch window with an example sentence, not shown.</summary>
    internal BatchWindow? BatchWindowForCheck(string which)
    {
        if (Current is not { } open) return null;
        var start = which switch
        {
            "delete" => new BatchStart { Verb = BatchVerb.Delete, FieldChosen = true, Match = new BatchMatch(MatchMode.StartsWith, "a") },
            "pattern" => new BatchStart { FieldChosen = true, Match = new BatchMatch(MatchMode.Pattern, @"^(\w+)") },
            _ => new BatchStart { FieldChosen = true, Match = new BatchMatch(MatchMode.Contains, "e") },
        };
        var window = new BatchWindow(open, start with { Search = _showingHits ? _lastQuery : null, Scope = _showingHits && _lastQuery is not null ? "hits" : "all" },
            _settings.UserName, (_, _) => { });
        window.SetExampleValue(which == "pattern" ? "[$1]" : which == "change" ? "E" : "");
        return window;
    }

    /// <summary>"Change this everywhere…" from a value's menu in the entry view: the sentence starts with it.</summary>
    private void ChangeEverywhere(string? field, string value, string? language) =>
        OpenBatch(new BatchStart
        {
            Field = field,
            FieldChosen = true,
            Language = language,
            Match = new BatchMatch(MatchMode.Exactly, value),
            Scope = "all",
        });

    /// <summary>
    /// The Batch window on some entries of a termbase, starting on the change given (verb, field, match), from the
    /// Ready for AI translation panel (#62, #78, #91).  True when something changed.
    /// </summary>
    public bool OpenBatchFor(OpenTermbase open, IReadOnlyList<int> entries, BatchStart start)
    {
        if (_editor is not null || open.Termbase.ReadOnly || entries.Count == 0) return false;
        SelectTermbase(open.FilePath);
        if (Current != open) return false;
        var changed = false;
        var window = new BatchWindow(open, start with { Selected = entries, Scope = "selected", FieldChosen = start.Field is not null },
            _settings.UserName, (result, change) => { changed = result.Changed + result.Deleted > 0; BatchDone(open, result, change); }) { Owner = UiKit.OwnerOf(this) };
        window.ShowDialog();
        return changed;
    }

    private void OpenBatch(BatchStart start)
    {
        if (_editor is not null || Current is not { Termbase.ReadOnly: false } open) return;
        start = start with
        {
            Search = _showingHits ? _lastQuery : null,
            Filter = _filterEntries is { } entries && ChosenFilter is { } f ? (f.Name, entries.ToList()) : null,
        };
        if (start.Scope == "filter" && start.Filter is null) start = start with { Scope = "all" };
        if (start.Scope == "hits" && start.Search is null) start = start with { Scope = "all" };
        var window = new BatchWindow(open, start, _settings.UserName, (result, change) => BatchDone(open, result, change)) { Owner = UiKit.OwnerOf(this) };
        window.ShowDialog();
    }

    private void BatchDone(OpenTermbase open, BatchResult result, BatchChange change)
    {
        ForgetUndo();
        var text = change.Verb == BatchVerb.Delete
            ? string.Format(CultureInfo.CurrentCulture, Strings.Batch_DoneDelete, result.Deleted.ToString("N0", CultureInfo.CurrentCulture))
            : string.Format(CultureInfo.CurrentCulture, Strings.Batch_DoneChange, result.Changed.ToString("N0", CultureInfo.CurrentCulture));
        if (result.Skipped > 0) text += " " + string.Format(CultureInfo.CurrentCulture, Strings.Batch_DoneSkipped, result.Skipped.ToString("N0", CultureInfo.CurrentCulture));
        AfterBatch();
        if (result.Changed + result.Deleted == 0) { _status(text); return; }
        OfferUndo(open, result.Undo, text);
    }

    /// <summary>
    /// After a batch change, a merge or a delete (#51, #52): the message in the status bar with Undo, which lasts until
    /// the termbase changes again, through vocabula or anything else it notices.
    /// </summary>
    public void OfferUndo(OpenTermbase open, BatchUndo undo, string text)
    {
        ForgetUndo();
        AfterBatch();
        void Written() => Dispatcher.BeginInvoke(new Action(ForgetUndo));
        open.Termbase.Written += Written;
        _undo = (open, undo, Written);
        UndoOffered?.Invoke(text, () => Undo(open, undo));
    }

    /// <summary>What the panel shows, for the Assistant's context (TDD 12): the entry shown and its termbase, the
    /// languages, the search while the list shows its hits, the filter and input model chosen, and whether an entry is
    /// being edited.</summary>
    public sealed record AssistantView(OpenTermbase? ShownTermbase, int? Entry, string? Source, string? Target, string? Search,
        string? Filter, string? InputModel, bool Editing);

    public AssistantView ForAssistant() => new(Shown, _current?.Entry, Source?.Name, Target?.Name,
        _showingHits && _search.Text.Trim().Length > 0 ? _search.Text.Trim() : null, ChosenFilter?.Name, ChosenModel?.Name, IsEditing);

    /// <summary>After the Assistant changed entries (TDD 12): the list and the entry drawn again, as after a batch.</summary>
    public void AfterAssistantChange() => AfterBatch();

    /// <summary>Shows an entry of a termbase in the panel (from the check panels, #52, #91, #93).</summary>
    public void ShowEntry(OpenTermbase open, int entryId)
    {
        if (_editor is not null) return;
        SelectTermbase(open.FilePath);
        Navigate(open.FilePath, entryId, record: true);
    }

    private void ForgetUndo()
    {
        if (_undo is not { } u) return;
        u.Open.Termbase.Written -= u.Written;
        _undo = null;
        UndoOffered?.Invoke("", null);
    }

    private async Task Undo(OpenTermbase open, BatchUndo undo)
    {
        ForgetUndo();
        if (!_termbases.Items.Contains(open)) return;
        try
        {
            await Task.Run(() => open.Termbase.UndoBatch(undo, _settings.UserName));
            _status(string.Format(CultureInfo.CurrentCulture, Strings.Batch_Undone, (undo.ChangedCount + undo.DeletedCount).ToString("N0", CultureInfo.CurrentCulture)));
        }
        catch (TermbaseException ex)
        {
            Log.Warn($"Batch undo refused: {ex.Message}");
            _status(string.Format(CultureInfo.CurrentCulture, Strings.Batch_UndoFailed, LibraryText.Describe(ex)));
        }
        AfterBatch();
    }

    /// <summary>The list and entry after a batch or its undo: entries may have changed or gone.</summary>
    private void AfterBatch()
    {
        _current = _current is { } c && Shown?.Termbase.GetEntry(c.Entry) is null ? null : _current;
        RefreshList();
        Redraw();
    }

    /// <summary>After a change: the alphabetical index again, or the same search again.</summary>
    private void RefreshList()
    {
        // An entry changed may now be in the filter, or out of it.
        ComputeFilter();
        if (_showingHits) RunSearch();
        else ShowIndex();
    }

    private void SelectInList(int entryId)
    {
        if (_list.ItemsSource is IndexItems items && Source is { } src && Current is { } open
            && open.Termbase.GetEntry(entryId)?.Language(src.Name)?.Terms.FirstOrDefault()?.Text is { } text)
        {
            var i = items.IndexOf(new ListItem(text, entryId, "", open.FilePath));
            if (i >= 0)
            {
                _quiet = true;
                _list.SelectedIndex = i;
                _list.ScrollIntoView(_list.SelectedItem);
                _quiet = false;
            }
        }
    }

    /// <summary>
    /// Before leaving (closing the window): if an entry is being edited with unsaved changes, asks whether to save
    /// them.  False means stay.
    /// </summary>
    public bool ConfirmLeave()
    {
        if (_editor is not { Dirty: true } editor) return true;
        var answer = MessageDialog.Show(Window.GetWindow(this), Strings.Ed_SaveQuestion, Strings.App_Name, MessageBoxButton.YesNoCancel, MessageBoxImage.Question, MessageBoxResult.Yes);
        if (answer == MessageBoxResult.Cancel) return false;
        if (answer == MessageBoxResult.Yes)
        {
            editor.Save();
            return _editor is null;
        }
        return true;
    }

    private static TextBlock Label(string text)
    {
        var t = UiKit.Text(text, "Caption");
        t.Margin = new Thickness(2, 0, 0, 4);
        return t;
    }

    /// <summary>A row of the list: what it shows and the entry it opens.</summary>
    public sealed record ListItem(string Text, int EntryId, string Detail, string File)
    {
        /// <summary>The parts of the term a search matched, marked in the list (#64).</summary>
        public IReadOnlyList<TextSpan> Highlights { get; init; } = [];

        /// <summary>Rows are the same row whatever is marked in them.</summary>
        public bool Equals(ListItem? other) =>
            other is not null && Text == other.Text && EntryId == other.EntryId && Detail == other.Detail && File == other.File;

        public override int GetHashCode() => HashCode.Combine(Text, EntryId, Detail, File);

        /// <summary>
        /// What screen readers announce for the row, and what typing in the list finds: the term and its detail (the
        /// field or score of a search hit).  A record's own text would read out every member (#29).
        /// </summary>
        public override string ToString() => Detail.Length == 0 ? Text : $"{Text}, {Detail}";
    }

    /// <summary>
    /// The alphabetical index as a list the ListBox can virtualise: items are made only for the rows on screen, so
    /// a termbase with hundreds of thousands of terms scrolls as smoothly as a small one.
    /// </summary>
    private sealed class IndexItems(TermList list, string file) : IList
    {
        public TermList List { get; } = list;
        public int Count => List.Count;
        public object? this[int index]
        {
            get { var t = List[index]; return new ListItem(t.Text, t.EntryId, "", file); }
            set => throw new NotSupportedException();
        }
        public bool IsReadOnly => true;
        public bool IsFixedSize => true;
        public bool IsSynchronized => false;
        public object SyncRoot => this;
        public IEnumerator GetEnumerator() { for (var i = 0; i < Count; i++) yield return this[i]; }
        public int IndexOf(object? value) => value is ListItem item ? FindIndex(item) : -1;
        public bool Contains(object? value) => IndexOf(value) >= 0;
        public int Add(object? value) => throw new NotSupportedException();
        public void Clear() => throw new NotSupportedException();
        public void Insert(int index, object? value) => throw new NotSupportedException();
        public void Remove(object? value) => throw new NotSupportedException();
        public void RemoveAt(int index) => throw new NotSupportedException();
        public void CopyTo(Array array, int index) { for (var i = 0; i < Count; i++) array.SetValue(this[i], index + i); }

        private int FindIndex(ListItem item)
        {
            for (var i = List.Find(item.Text); i < Count && List.Comparer.Equals(List[i].Text, item.Text); i++)
                if (List[i].EntryId == item.EntryId) return i;
            return -1;
        }
    }
}

/// <summary>A command that runs an action, for key bindings.</summary>
public sealed class RelayCommand(Action run) : ICommand
{
    public event EventHandler? CanExecuteChanged { add { } remove { } }
    public bool CanExecute(object? parameter) => true;
    public void Execute(object? parameter) => run();
}
