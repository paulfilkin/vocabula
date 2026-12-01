using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Vocabula.Resources;
using Vocabula.Updates;

namespace Vocabula.Ui;

/// <summary>
/// Settings (the cog in the top bar, or Ctrl+,): Vocabula's settings, a list of pages on the left and the chosen page
/// beside it (TDD 4.2).  General: the theme, the themes Light and Dark use, and the name written into entry history.
/// Themes: the built-in themes and the person's own (TDD 5.3, #21; SettingsWindow.Themes.cs).  Zoom (TDD 4.3).  Accessibility
/// (TDD 6.4).  Entry view: the entry toolbar's View and Layout choices (TDD 4, #31).  Updates
/// (TDD 10): automatic or manual check, the stable or beta channel, and Check now.  MCP servers: other servers' tools for the
/// Assistant (#22, TDD 12.9).  Trados Cloud: the accounts (TDD 13).  The theme shows at once while chosen; OK saves
/// everything, Cancel puts everything back.  The window opens on the page used last time.  A page is added with
/// <see cref="AddPage"/>.
/// </summary>
public sealed partial class SettingsWindow : Window
{
    private readonly AppSettings _settings;
    private readonly ListBox _pages = new();
    private readonly TextBlock _pageTitle = new();
    private readonly ContentControl _pageHost = new() { Focusable = false };

    /// <summary>One page: the key the settings remember it by, its title, icon and content.</summary>
    private sealed record Page(string Key, string Title, string Icon, FrameworkElement Content);
    private readonly RadioButton _themeSystem = new() { Content = Strings.Opt_ThemeSystem, GroupName = "theme" };
    private readonly RadioButton _themeLight = new() { Content = Strings.Opt_ThemeLight, GroupName = "theme" };
    private readonly RadioButton _themeDark = new() { Content = Strings.Opt_ThemeDark, GroupName = "theme" };
    private readonly TextBox _userName = new() { MaxLength = 100 };
    private readonly RadioButton _keepAll = new() { Content = Strings.Hist_KeepAll, GroupName = "historyKeep" };
    private readonly RadioButton _keepDays = new() { GroupName = "historyKeep" };
    private readonly RadioButton _keepVersions = new() { GroupName = "historyKeep" };
    private readonly TextBox _keepDaysCount = new() { Width = 64, MaxLength = 5, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBox _keepVersionsCount = new() { Width = 64, MaxLength = 5, VerticalAlignment = VerticalAlignment.Center };
    private readonly RadioButton _automaticCheck = new() { Content = Strings.Opt_CheckAtStart, GroupName = "updateCheck" };
    private readonly RadioButton _manualCheck = new() { Content = Strings.Opt_CheckManually, GroupName = "updateCheck" };
    private readonly RadioButton _stableChannel = new() { Content = Strings.Opt_Stable, GroupName = "updateChannel" };
    private readonly RadioButton _betaChannel = new() { Content = Strings.Opt_Beta, GroupName = "updateChannel" };

    /// <summary>The theme when the window opened, put back by Cancel.</summary>
    private readonly ThemeChoice _themeBefore;

    private readonly ComboBox _zoom = new() { Width = 160, HorizontalAlignment = HorizontalAlignment.Left };

    /// <summary>The zoom when the window opened, put back by Cancel.</summary>
    private readonly double _zoomBefore;

    private readonly CheckBox _followTextSize = new() { Content = Strings.Opt_FollowTextSize };

    // Entry view (#31): the same choices as the entry toolbar's View list and Layout menu.
    private readonly List<(RadioButton Button, EntryViewKind Kind)> _views = [];
    private readonly List<(RadioButton Button, EntryFieldsPlace Place)> _places = [];
    private readonly CheckBox _sideBySide = new() { Content = Strings.Br_SideBySide };
    private readonly CheckBox _sourceTargetOnly = new() { Content = Strings.Br_SourceTargetOnly };
    private readonly CheckBox _compact = new() { Content = Strings.Br_Compact };
    private readonly CheckBox _showFlags = new() { Content = Strings.Opt_ShowFlags };

    // Keyboard shortcuts (TDD 4.4, #39): a working copy, kept by OK.
    private Dictionary<string, Shortcut?> _keys = Shortcuts.Current;
    private readonly TextBox _keySearch = new() { Width = 260, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly StackPanel _keyGroups = new();
    private readonly TextBlock _keyStatus = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 4), MinHeight = 18 };
    private readonly Dictionary<string, (TextBlock Keys, Button Change, FrameworkElement Row)> _keyRows = [];

    /// <summary>The command whose shortcut is being recorded, or null.</summary>
    private string? _recording;

    /// <summary>Whether Windows' text size was followed when the window opened, put back by Cancel.</summary>
    private readonly bool _followBefore;

    /// <summary>Shows a zoom level in the main window without saving it; set by the main window.</summary>
    public Action<double>? PreviewZoom { get; set; }

    /// <summary>Check now on the channel chosen here, which needn't be saved yet; set by the main window.</summary>
    public Func<string, Task>? CheckForUpdatesNow { get; set; }

    /// <param name="tools">The Assistant's tools, for their policies on the Assistant page (TDD 12).</param>
    /// <param name="ollama">The Assistant's Ollama server, started and stopped from the Assistant page.</param>
    /// <param name="hub">The Assistant's other MCP servers, for their state and log on the MCP servers page (#22).</param>
    public SettingsWindow(AppSettings settings, IReadOnlyList<Ai.AssistantTool>? tools = null, Ai.OllamaServer? ollama = null, Ai.Mcp.McpHub? hub = null)
    {
        _settings = settings;
        _hub = hub;
        _assistantTools = tools ?? [];
        _ollama = ollama;
        _themeBefore = settings.Theme;
        _zoomBefore = settings.Zoom;
        _followBefore = Zoom.FollowTextSize;
        Title = Strings.Opt_Title;
        Width = 760;
        Height = 560;
        MinWidth = 620;
        MinHeight = 420;
        ResizeMode = ResizeMode.CanResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        UseLayoutRounding = true;
        FontFamily = UiKit.Res<FontFamily>("UiFont");
        FontSize = 13;
        this.Themed(BackgroundProperty, "Surface");
        this.Themed(ForegroundProperty, "Ink");
        ThemeManager.ApplyTitleBar(this);
        LanguageManager.Prepare(this);

        // The list of pages, and the chosen page with its title beside it.
        _pages.Style = UiKit.Res<Style>("PlainList");
        _pages.Width = 200;
        _pages.Margin = new Thickness(0, 0, 16, 0);
        System.Windows.Automation.AutomationProperties.SetName(_pages, Strings.Opt_Pages);
        _pages.SelectionChanged += (_, _) => ShowPage();
        _pageTitle.Style = UiKit.Res<Style>("H2");
        _pageTitle.Margin = new Thickness(4, 0, 0, 10);

        AddPage("General", Strings.Opt_General, "Theme", GeneralPage());
        AddPage("Themes", Strings.Theme_Page, "Layout", ThemesPage());
        AddPage("Zoom", Strings.Opt_Zoom, "Zoom", ZoomPage());
        AddPage("Accessibility", Strings.Opt_Accessibility, "Accessibility", AccessibilityPage());
        AddPage("EntryView", Strings.Opt_EntryView, "Layout", EntryViewPage());
        AddPage("Shortcuts", Strings.Kb_Title, "Keyboard", ShortcutsPage());
        AddPage("Updates", Strings.Opt_Updates, "Update", UpdatesPage());
        AddPage("Assistant", Strings.Assistant_Title, "Assistant", AssistantPage());
        AddPage("McpServers", Strings.McpOpt_Title, "Options", McpPage());
        AddPage("OtherPrograms", Strings.Opt_OtherPrograms, "Link", OtherProgramsPage());
        AddPage("TradosCloud", Strings.Opt_Cloud, "Cloud", CloudPage());
        _pages.SelectedItem = _pages.Items.Cast<ListBoxItem>().FirstOrDefault(i => ((Page)i.Tag).Key == settings.SettingsPage) ?? _pages.Items[0];

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        var ok = UiKit.Button("PrimaryButton", Strings.Common_OK, (_, _) => { Apply(); DialogResult = true; });
        ok.IsDefault = true;
        ok.MinWidth = 90;
        var cancel = UiKit.Button("SecondaryButton", Strings.Ed_Cancel, (_, _) => { DialogResult = false; });
        cancel.IsCancel = true;
        cancel.MinWidth = 90;
        cancel.Margin = new Thickness(8, 0, 0, 0);
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);

        var panel = new DockPanel { Margin = new Thickness(20, 16, 20, 20) };
        DockPanel.SetDock(buttons, Dock.Bottom);
        panel.Children.Add(buttons);
        var rule = new Border { Width = 1, Margin = new Thickness(0, 0, 16, 0) };
        rule.SetResourceReference(Border.BackgroundProperty, "Border");
        var page = new DockPanel();
        DockPanel.SetDock(_pageTitle, Dock.Top);
        page.Children.Add(_pageTitle);
        page.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = _pageHost, Focusable = false });
        var columns = new DockPanel();
        DockPanel.SetDock(_pages, Dock.Left);
        DockPanel.SetDock(rule, Dock.Left);
        columns.Children.Add(_pages);
        columns.Children.Add(rule);
        columns.Children.Add(page);
        panel.Children.Add(columns);
        // The buttons come first for the docking, but last for the Tab key: the page list, the page, then OK and Cancel.
        System.Windows.Input.KeyboardNavigation.SetTabNavigation(panel, System.Windows.Input.KeyboardNavigationMode.Local);
        System.Windows.Input.KeyboardNavigation.SetTabIndex(columns, 0);
        System.Windows.Input.KeyboardNavigation.SetTabIndex(buttons, 1);
        // Each a group of its own, or the Tab key would ignore the order given here.
        System.Windows.Input.KeyboardNavigation.SetTabNavigation(columns, System.Windows.Input.KeyboardNavigationMode.Local);
        System.Windows.Input.KeyboardNavigation.SetTabNavigation(buttons, System.Windows.Input.KeyboardNavigationMode.Local);
        Content = panel;
        // Zoom (TDD 4.3): this window follows the zoom the person has chosen.
        Zoom.Prepare(this, ChooseZoom);
        // F1: help on the page shown (TDD 11).
        HelpWindow.Prepare(this, () => HelpTopics.SettingsPage(((_pages.SelectedItem as ListBoxItem)?.Tag as Page)?.Key ?? ""));

        // Ctrl+Tab and Ctrl+Shift+Tab: the next or previous page, from anywhere in the window.
        PreviewKeyDown += (_, e) =>
        {
            if (Shortcuts.Recording || e.Key != System.Windows.Input.Key.Tab || (System.Windows.Input.Keyboard.Modifiers & System.Windows.Input.ModifierKeys.Control) == 0) return;
            var back = (System.Windows.Input.Keyboard.Modifiers & System.Windows.Input.ModifierKeys.Shift) != 0;
            var count = _pages.Items.Count;
            _pages.SelectedIndex = (_pages.SelectedIndex + (back ? count - 1 : 1)) % count;
            e.Handled = true;
        };

        // While a shortcut is recorded, every key goes to it, before anything else in the window sees it.
        PreviewKeyDown += RecordKey;

        // Closed without OK (Cancel, Esc, the title bar): the theme goes back to what it was.
        Closed += (_, _) =>
        {
            Shortcuts.Recording = false;
            if (DialogResult != true && (PendingTheme != _themeBefore || _lightId != _lightBefore || _darkId != _darkBefore))
                ThemeManager.Apply(_themeBefore, _lightBefore, _darkBefore);
            if (DialogResult != true)
            {
                Zoom.FollowTextSize = _followBefore;
                PreviewZoom?.Invoke(_zoomBefore);
            }
            _settings.SettingsPage = ((_pages.SelectedItem as ListBoxItem)?.Tag as Page)?.Key ?? _settings.SettingsPage;
        };
    }

    /// <summary>
    /// Adds a page to the list: its key (what the settings remember), title, icon and content.  The content is wrapped
    /// once in a group named with the title, so screen readers announce the page.
    /// </summary>
    private void AddPage(string key, string title, string icon, FrameworkElement content)
    {
        var item = new ListBoxItem { Content = UiKit.IconText(icon, title), Tag = new Page(key, title, icon, new NamedGroup(title) { Content = content }), Padding = new Thickness(10, 8, 10, 8) };
        System.Windows.Automation.AutomationProperties.SetName(item, title);
        _pages.Items.Add(item);
    }

    /// <summary>The number of pages, for the accessibility report (TDD 6.4).</summary>
    internal int PageCount => _pages.Items.Count;

    /// <summary>Shows a page by its place in the list, for the accessibility report.</summary>
    internal void SelectPage(int index) => _pages.SelectedIndex = index;

    /// <summary>The title of the page shown.</summary>
    internal string PageTitle => _pageTitle.Text;

    /// <summary>The chosen page beside the list, under its title.</summary>
    private void ShowPage()
    {
        if ((_pages.SelectedItem as ListBoxItem)?.Tag is not Page page) return;
        _pageTitle.Text = page.Title;
        _pageHost.Content = page.Content;
    }

    private FrameworkElement GeneralPage()
    {
        var current = _settings.Theme switch { ThemeChoice.Light => _themeLight, ThemeChoice.Dark => _themeDark, _ => _themeSystem };
        current.IsChecked = true;
        // The theme shows at once, so it can be judged before OK.
        foreach (var button in new[] { _themeSystem, _themeLight, _themeDark })
            button.Checked += (_, _) => PreviewTheme();
        PrepareThemes();

        _userName.Text = _settings.UserName;
        _userName.HorizontalAlignment = HorizontalAlignment.Left;
        _userName.Width = 300;
        System.Windows.Automation.AutomationProperties.SetName(_userName, Strings.Opt_UserName);

        var page = new StackPanel { Margin = new Thickness(4, 0, 4, 4) };
        page.Children.Add(Label(Strings.Opt_Theme));
        page.Children.Add(_themeSystem);
        page.Children.Add(_themeLight);
        page.Children.Add(_themeDark);
        page.Children.Add(ThemeChoices());
        page.Children.Add(Note(Strings.Opt_ThemeChoicesNote));
        var nameLabel = Label(Strings.Opt_UserName, 14);
        nameLabel.TextWrapping = TextWrapping.Wrap;
        page.Children.Add(nameLabel);
        page.Children.Add(_userName);
        page.Children.Add(HistorySection());
        page.Children.Add(FileTypesSection());
        return page;
    }

    /// <summary>
    /// Change history (#20): how long .ttb termbases keep the changes vocabula records, everything, a number of days or a
    /// number of changes per entry.  Kept by OK and applied to the open termbases.
    /// </summary>
    private FrameworkElement HistorySection()
    {
        var section = new StackPanel();
        section.Children.Add(Label(Strings.Hist_Keeping, 18));
        _keepDaysCount.Text = _settings.HistoryKeepDays.ToString(CultureInfo.CurrentCulture);
        _keepVersionsCount.Text = _settings.HistoryKeepVersions.ToString(CultureInfo.CurrentCulture);
        System.Windows.Automation.AutomationProperties.SetName(_keepDaysCount, Strings.Hist_KeepDaysCount);
        System.Windows.Automation.AutomationProperties.SetName(_keepVersionsCount, Strings.Hist_KeepVersionsCount);
        // "Keep for [365] days": the number inside the sentence, the sentence split at its placeholder.
        static FrameworkElement Choice(RadioButton button, string sentence, string name, TextBox count)
        {
            var parts = sentence.Split("{0}");
            button.Content = parts[0].TrimEnd();
            System.Windows.Automation.AutomationProperties.SetName(button, name);
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 0) };
            row.Children.Add(button);
            count.Margin = new Thickness(6, 0, 6, 0);
            count.GotKeyboardFocus += (_, _) => button.IsChecked = true;
            row.Children.Add(count);
            if (parts.Length > 1) row.Children.Add(new TextBlock { Text = parts[1].Trim(), VerticalAlignment = VerticalAlignment.Center });
            return row;
        }
        section.Children.Add(_keepAll);
        section.Children.Add(Choice(_keepDays, Strings.Hist_KeepDays, Strings.Hist_KeepDaysChoice, _keepDaysCount));
        section.Children.Add(Choice(_keepVersions, Strings.Hist_KeepVersions, Strings.Hist_KeepVersionsChoice, _keepVersionsCount));
        (_settings.HistoryKeep switch
        {
            Terminology.Storage.HistoryKeepKind.Days => _keepDays,
            Terminology.Storage.HistoryKeepKind.Versions => _keepVersions,
            _ => _keepAll,
        }).IsChecked = true;
        section.Children.Add(Note(Strings.Hist_KeepingNote));
        return section;
    }

    /// <summary>
    /// Termbase files (TDD 4, #55): for .ttb and .sdltb, the program that opens them now, and Use vocabula.  It acts at
    /// once (it is Windows' setting, not one OK keeps).  When Windows keeps the person's own choice, it opens Windows'
    /// Default apps page and says why.
    /// </summary>
    private FrameworkElement FileTypesSection()
    {
        var section = new StackPanel();
        section.Children.Add(Label(Strings.Ft_Title, 18));
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
        status.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        System.Windows.Automation.AutomationProperties.SetLiveSetting(status, System.Windows.Automation.AutomationLiveSetting.Polite);
        foreach (var (extension, _) in FileTypes.Types)
        {
            var row = new DockPanel { Margin = new Thickness(0, 4, 0, 0), LastChildFill = true };
            var current = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
            Button? use = null;
            void Show()
            {
                var vocabula = FileTypes.IsVocabula(extension);
                var handler = FileTypes.Handler(extension);
                // Registered by another program (its name and icon) but with nothing to open it: say so.
                var typeName = handler is null ? FileTypes.TypeName(extension) : null;
                current.Text = string.Format(CultureInfo.CurrentCulture,
                    vocabula ? Strings.Ft_OpensWithVocabula
                    : handler is not null ? Strings.Ft_OpensWith
                    : typeName is not null ? Strings.Ft_RegisteredOnly
                    : Strings.Ft_OpensWithNothing,
                    extension, LanguageManager.Data(handler ?? typeName ?? ""));
                if (use is not null) use.IsEnabled = !vocabula && !_settings.ReadOnly;
            }
            use = UiKit.Button("SecondaryButton", Strings.Ft_Use, (_, _) =>
            {
                if (FileTypes.MakeDefault(extension, Strings.Ft_TypeName))
                    status.Text = string.Format(CultureInfo.CurrentCulture, Strings.Ft_Done, extension);
                else
                {
                    status.Text = string.Format(CultureInfo.CurrentCulture, Strings.Ft_WindowsChoice, extension);
                    FileTypes.OpenDefaultApps();
                }
                Show();
            });
            System.Windows.Automation.AutomationProperties.SetName(use, string.Format(CultureInfo.CurrentCulture, Strings.Ft_UseFor, extension));
            use.Margin = new Thickness(12, 0, 0, 0);
            DockPanel.SetDock(use, Dock.Right);
            row.Children.Add(use);
            row.Children.Add(current);
            Show();
            section.Children.Add(row);
        }
        section.Children.Add(status);
        return section;
    }

    /// <summary>
    /// Zoom (TDD 4.3): the level of the area below the top bar, shown at once while chosen and put back by Cancel, and
    /// a Reset to 100 %.  The keys and Ctrl+wheel do the same from the main window.
    /// </summary>
    private FrameworkElement ZoomPage()
    {
        foreach (var level in Zoom.Levels)
            _zoom.Items.Add(new ComboBoxItem { Content = level.ToString("P0", CultureInfo.CurrentCulture), Tag = level });
        _zoom.SelectedItem = _zoom.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (double)i.Tag == Zoom.Nearest(_settings.Zoom));
        _zoom.SelectionChanged += (_, _) => { if (SelectedZoom is { } z) PreviewZoom?.Invoke(z); };
        System.Windows.Automation.AutomationProperties.SetName(_zoom, Strings.Opt_Zoom);
        var reset = UiKit.Button("SecondaryButton", Strings.Opt_ZoomReset, (_, _) =>
            _zoom.SelectedItem = _zoom.Items.Cast<ComboBoxItem>().First(i => (double)i.Tag == Zoom.Normal));
        reset.HorizontalAlignment = HorizontalAlignment.Left;
        reset.Margin = new Thickness(0, 12, 0, 0);

        var page = new StackPanel { Margin = new Thickness(4, 0, 4, 4) };
        page.Children.Add(Label(Strings.Opt_ZoomLevel));
        page.Children.Add(_zoom);
        page.Children.Add(reset);
        page.Children.Add(Note(string.Format(System.Globalization.CultureInfo.CurrentCulture, Strings.Opt_ZoomNote,
            Shortcuts.Display("Window.ZoomIn"), Shortcuts.Display("Window.ZoomOut"), Shortcuts.Display("Window.ZoomReset"))));
        return page;
    }

    private double? SelectedZoom => (_zoom.SelectedItem as ComboBoxItem)?.Tag as double?;

    /// <summary>
    /// The zoom keys and Ctrl with the mouse wheel in this window: they choose the level on the Zoom page, so it shows
    /// at once and is kept by OK or put back by Cancel, like a level chosen from the list.
    /// </summary>
    private void ChooseZoom(double level) =>
        _zoom.SelectedItem = _zoom.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (double)i.Tag == Zoom.Nearest(level)) ?? _zoom.SelectedItem;

    /// <summary>
    /// Accessibility (TDD 6.4): whether Windows' text size (Settings › Accessibility › Text size in Windows) multiplies
    /// into the zoom.  Shown at once while chosen and put back by Cancel, like the zoom.
    /// </summary>
    private FrameworkElement AccessibilityPage()
    {
        _followTextSize.IsChecked = Zoom.FollowTextSize;
        _followTextSize.Checked += (_, _) => PreviewFollow(true);
        _followTextSize.Unchecked += (_, _) => PreviewFollow(false);

        var page = new StackPanel { Margin = new Thickness(4, 0, 4, 4) };
        page.Children.Add(Label(Strings.Opt_TextSize));
        page.Children.Add(_followTextSize);
        page.Children.Add(Note(string.Format(CultureInfo.CurrentCulture, Strings.Opt_TextSizeNote, Zoom.WindowsTextScale())));
        return page;
    }

    private void PreviewFollow(bool follow)
    {
        Zoom.FollowTextSize = follow;
        PreviewZoom?.Invoke(SelectedZoom ?? Zoom.Current);
    }

    /// <summary>
    /// Entry view (TDD 4, #31): how much of an entry to show, where the entry fields go, and the other layout options,
    /// as in the entry toolbar; and whether flags show beside languages (#54).  Kept by OK.
    /// </summary>
    private FrameworkElement EntryViewPage()
    {
        var page = new StackPanel { Margin = new Thickness(4, 0, 4, 4) };
        page.Children.Add(Label(Strings.Br_View));
        foreach (var (kind, label) in Views.TermsPanel.ViewChoices)
        {
            var button = new RadioButton { Content = label, GroupName = "entryView", IsChecked = _settings.EntryView == kind };
            _views.Add((button, kind));
            page.Children.Add(button);
        }
        page.Children.Add(Label(Strings.Entry_Fields, 14));
        foreach (var (place, label) in Views.TermsPanel.PlaceChoices)
        {
            var button = new RadioButton { Content = label, GroupName = "entryFields", IsChecked = _settings.EntryFieldsPlace == place };
            _places.Add((button, place));
            page.Children.Add(button);
        }
        page.Children.Add(Label(Strings.Br_Layout, 14));
        _sideBySide.IsChecked = _settings.EntryLanguagesSideBySide;
        _sourceTargetOnly.IsChecked = _settings.EntrySourceTargetOnly;
        _compact.IsChecked = _settings.EntryCompact;
        page.Children.Add(_sideBySide);
        page.Children.Add(_sourceTargetOnly);
        page.Children.Add(_compact);
        page.Children.Add(Note(Strings.Opt_EntryViewNote));
        // Flags beside languages, wherever languages are shown (#54).
        page.Children.Add(Label(Strings.Opt_Languages, 14));
        _showFlags.IsChecked = _settings.ShowFlags;
        page.Children.Add(_showFlags);
        page.Children.Add(Note(Strings.Opt_ShowFlagsNote));
        return page;
    }

    /// <summary>
    /// Keyboard shortcuts (TDD 4.4, #39): every command of the table, grouped by where it works, with its shortcut and
    /// Change, Reset and Remove.  Change records the next keys pressed; a shortcut another command uses where this one
    /// works asks whether to swap them.  Kept by OK, without a restart.
    /// </summary>
    private FrameworkElement ShortcutsPage()
    {
        var page = new StackPanel { Margin = new Thickness(4, 0, 4, 4) };
        page.Children.Add(Label(Strings.Kb_Search));
        var top = new DockPanel { LastChildFill = false };
        System.Windows.Automation.AutomationProperties.SetName(_keySearch, Strings.Kb_Search);
        _keySearch.ToolTip = Strings.Kb_Search;
        _keySearch.TextChanged += (_, _) => FilterKeys();
        top.Children.Add(_keySearch);
        var resetAll = UiKit.Button("SecondaryButton", Strings.Kb_ResetAll, (_, _) =>
        {
            _keys = ShortcutTable.Resolve(null);
            ShowKeys();
            _keyStatus.Text = Strings.Kb_AllReset;
        });
        DockPanel.SetDock(resetAll, Dock.Right);
        top.Children.Add(resetAll);
        page.Children.Add(top);

        // Read out as it changes: what to press while recording, and what came of it.
        System.Windows.Automation.AutomationProperties.SetLiveSetting(_keyStatus, System.Windows.Automation.AutomationLiveSetting.Polite);
        _keyStatus.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        page.Children.Add(_keyStatus);

        foreach (var scope in Enum.GetValues<ShortcutScope>())
        {
            var title = Shortcuts.ScopeName(scope);
            var rows = new StackPanel();
            rows.Children.Add(Label(title.ToUpper(System.Globalization.CultureInfo.CurrentCulture), 10));
            foreach (var command in ShortcutTable.Commands.Where(c => c.Scope == scope))
                rows.Children.Add(KeyRow(command));
            _keyGroups.Children.Add(new NamedGroup(title) { Content = rows });
        }
        page.Children.Add(_keyGroups);
        page.Children.Add(Note(Strings.Kb_FixedNote));
        ShowKeys();
        return page;
    }

    /// <summary>One command: its name, its shortcut, and Change, Reset and Remove (named with the command for screen readers).</summary>
    private FrameworkElement KeyRow(ShortcutCommand command)
    {
        var name = Shortcuts.NameOf(command);
        var row = new Grid { Margin = new Thickness(0, 2, 0, 2) };
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var label = new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = name };
        row.Children.Add(label);
        var keys = new TextBlock { VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeights.SemiBold, Margin = new Thickness(8, 0, 8, 0) };
        Grid.SetColumn(keys, 1);
        row.Children.Add(keys);

        Button Action(string text, string spoken, int column, Action run)
        {
            var b = UiKit.Button("GhostButton", text, (_, _) => run());
            System.Windows.Automation.AutomationProperties.SetName(b, string.Format(System.Globalization.CultureInfo.CurrentCulture, spoken, name));
            Grid.SetColumn(b, column);
            row.Children.Add(b);
            return b;
        }
        var change = Action(Strings.Kb_Change, Strings.Kb_ChangeFor, 2, () => StartRecording(command.Id));
        Action(Strings.Kb_Reset, Strings.Kb_ResetFor, 3, () => Assign(command.Id, command.Default));
        Action(Strings.Kb_Remove, Strings.Kb_RemoveFor, 4, () => Assign(command.Id, null));
        _keyRows[command.Id] = (keys, change, row);
        return row;
    }

    /// <summary>Each command's shortcut as it stands in the working copy.</summary>
    private void ShowKeys()
    {
        foreach (var (id, (keys, change, _)) in _keyRows)
        {
            keys.Text = id == _recording ? Strings.Kb_PressKeys : _keys.GetValueOrDefault(id) is { } s ? Shortcuts.Display(s) : Strings.Kb_None;
            System.Windows.Automation.AutomationProperties.SetHelpText(change, keys.Text);
        }
        FilterKeys();
    }

    /// <summary>The search box: commands whose name or shortcut contains the text; groups left empty are hidden.</summary>
    private void FilterKeys()
    {
        var text = _keySearch.Text.Trim();
        foreach (var command in ShortcutTable.Commands)
        {
            var (keys, _, row) = _keyRows[command.Id];
            var match = text.Length == 0
                || Shortcuts.NameOf(command).Contains(text, StringComparison.CurrentCultureIgnoreCase)
                || keys.Text.Contains(text, StringComparison.CurrentCultureIgnoreCase);
            row.Visibility = match ? Visibility.Visible : Visibility.Collapsed;
        }
        foreach (var group in _keyGroups.Children.OfType<NamedGroup>())
            group.Visibility = ((StackPanel)group.Content).Children.OfType<Grid>().Any(r => r.Visibility == Visibility.Visible) ? Visibility.Visible : Visibility.Collapsed;
    }

    private void StartRecording(string id)
    {
        _recording = id;
        Shortcuts.Recording = true;
        ShowKeys();
        _keyStatus.Text = string.Format(System.Globalization.CultureInfo.CurrentCulture, Strings.Kb_Recording, Shortcuts.NameOf(ShortcutTable.Find(id)!));
        _keyRows[id].Change.Focus();
    }

    private void StopRecording(string status)
    {
        _recording = null;
        Shortcuts.Recording = false;
        ShowKeys();
        _keyStatus.Text = status;
    }

    /// <summary>
    /// While recording: Esc or Tab stops; Ctrl, Shift and Alt alone wait for the key; a fixed key or a typing key
    /// without Ctrl or Alt is refused and recording goes on; anything else is given to the command.
    /// </summary>
    private void RecordKey(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (_recording is not { } id) return;
        e.Handled = true;
        var key = Shortcuts.KeyOf(e);
        if (key is System.Windows.Input.Key.LeftCtrl or System.Windows.Input.Key.RightCtrl or System.Windows.Input.Key.LeftShift
            or System.Windows.Input.Key.RightShift or System.Windows.Input.Key.LeftAlt or System.Windows.Input.Key.RightAlt
            or System.Windows.Input.Key.LWin or System.Windows.Input.Key.RWin)
            return;
        if (key is System.Windows.Input.Key.Escape or System.Windows.Input.Key.Tab)
        {
            StopRecording(Strings.Kb_NotChanged);
            return;
        }
        var shortcut = new Shortcut(Shortcut.Normal(key), System.Windows.Input.Keyboard.Modifiers);
        var problem = ShortcutTable.Check(shortcut);
        if (problem != ShortcutProblem.None)
        {
            _keyStatus.Text = string.Format(System.Globalization.CultureInfo.CurrentCulture,
                problem == ShortcutProblem.Fixed ? Strings.Kb_ProblemFixed : Strings.Kb_ProblemNeedsModifier, Shortcuts.Display(shortcut));
            return;
        }
        StopRecording("");
        Assign(id, shortcut);
    }

    /// <summary>
    /// Gives a command a shortcut (or none).  If another command uses it where this one works, asks whether to swap:
    /// the other takes this command's old shortcut.
    /// </summary>
    private void Assign(string id, Shortcut? shortcut)
    {
        var name = Shortcuts.NameOf(ShortcutTable.Find(id)!);
        if (shortcut is { } s && ShortcutTable.Conflicts(id, s, _keys).ToList() is { Count: > 0 } others)
        {
            var question = string.Format(System.Globalization.CultureInfo.CurrentCulture, Strings.Kb_ConflictQuestion,
                Shortcuts.Display(s), string.Join(", ", others.Select(Shortcuts.NameOf)), name);
            if (MessageDialog.Show(this, question, Strings.Kb_Title, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
            {
                _keyStatus.Text = Strings.Kb_NotChanged;
                _keyRows[id].Change.Focus();
                return;
            }
            var old = _keys.GetValueOrDefault(id);
            foreach (var other in others) _keys[other.Id] = old;
        }
        _keys[id] = shortcut;
        ShowKeys();
        _keyStatus.Text = string.Format(System.Globalization.CultureInfo.CurrentCulture, Strings.Kb_Changed, name,
            shortcut is { } now ? Shortcuts.Display(now) : Strings.Kb_None);
        _keyRows[id].Change.Focus();
    }

    private FrameworkElement UpdatesPage()
    {
        var u = _settings.Updates;
        _automaticCheck.IsChecked = u.AutomaticCheck;
        _manualCheck.IsChecked = !u.AutomaticCheck;
        _stableChannel.IsChecked = UpdateService.ChannelOf(u.Channel) == "stable";
        _betaChannel.IsChecked = !_stableChannel.IsChecked;

        var last = u.LastCheckUtc is { } at
            ? string.Format(Strings.Opt_LastChecked, at.ToLocalTime().ToString("g", CultureInfo.CurrentCulture))
            : Strings.Opt_NotChecked;
        var status = Note(string.Format(Strings.Opt_UpdatesStatus, LanguageManager.Data(UpdateService.Client.Current.ToString()), last));
        var checkNow = UiKit.Button("SecondaryButton", Strings.Opt_CheckNow, async (_, _) =>
        {
            if (CheckForUpdatesNow is not null) await CheckForUpdatesNow(_betaChannel.IsChecked == true ? "beta" : "stable");
        });
        checkNow.HorizontalAlignment = HorizontalAlignment.Left;
        checkNow.Margin = new Thickness(0, 14, 0, 0);
        checkNow.IsEnabled = !_settings.ReadOnly;

        var page = new StackPanel { Margin = new Thickness(4, 0, 4, 4) };
        page.Children.Add(Label(Strings.Opt_WhenToCheck));
        page.Children.Add(_automaticCheck);
        page.Children.Add(_manualCheck);
        page.Children.Add(Label(Strings.Opt_WhichReleases, 14));
        page.Children.Add(_stableChannel);
        page.Children.Add(_betaChannel);
        page.Children.Add(checkNow);
        page.Children.Add(status);
        return page;
    }

    private static TextBlock Label(string text, double above = 0) =>
        new() { Text = text, Style = UiKit.Res<Style>("SectionLabel"), Margin = new Thickness(0, above, 0, 6) };

    private static TextBlock Note(string text)
    {
        var note = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 12, 0, 0) };
        return note.Themed(TextBlock.ForegroundProperty, "Muted");
    }

    /// <summary>OK: the choices into the settings, which the caller saves.</summary>
    private void Apply()
    {
        _settings.Theme = PendingTheme;
        _settings.LightTheme = _lightId;
        _settings.DarkTheme = _darkId;
        if (_userName.Text.Trim() is { Length: > 0 } name) _settings.UserName = name;
        _settings.HistoryKeep = _keepDays.IsChecked == true ? Terminology.Storage.HistoryKeepKind.Days
            : _keepVersions.IsChecked == true ? Terminology.Storage.HistoryKeepKind.Versions
            : Terminology.Storage.HistoryKeepKind.All;
        if (int.TryParse(_keepDaysCount.Text, NumberStyles.Integer, CultureInfo.CurrentCulture, out var days) && days > 0) _settings.HistoryKeepDays = days;
        if (int.TryParse(_keepVersionsCount.Text, NumberStyles.Integer, CultureInfo.CurrentCulture, out var versions) && versions > 0) _settings.HistoryKeepVersions = versions;
        if (SelectedZoom is { } zoom) _settings.Zoom = zoom;
        _settings.FollowTextSize = _followTextSize.IsChecked == true;

        _settings.EntryView = _views.Where(v => v.Button.IsChecked == true).Select(v => v.Kind).DefaultIfEmpty(_settings.EntryView).First();
        _settings.EntryFieldsPlace = _places.Where(p => p.Button.IsChecked == true).Select(p => p.Place).DefaultIfEmpty(_settings.EntryFieldsPlace).First();
        _settings.EntryLanguagesSideBySide = _sideBySide.IsChecked == true;
        _settings.EntrySourceTargetOnly = _sourceTargetOnly.IsChecked == true;
        _settings.EntryCompact = _compact.IsChecked == true;
        _settings.ShowFlags = _showFlags.IsChecked == true;
        LanguageFlag.Show = _settings.ShowFlags;

        _settings.Shortcuts = ShortcutTable.Overrides(_keys);
        Shortcuts.Load(_settings.Shortcuts);

        var u = _settings.Updates;
        u.AutomaticCheck = _automaticCheck.IsChecked == true;
        var channel = _betaChannel.IsChecked == true ? "beta" : "stable";
        // A version found on the other channel no longer applies; the next check finds what this one offers.
        if (channel != UpdateService.ChannelOf(u.Channel))
        {
            u.AvailableVersion = string.Empty;
            u.AvailableRequired = false;
        }
        u.Channel = channel;

        ApplyAssistant();
        ApplyMcp();
        ApplyCloud();
    }
}
