using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Vocabula.Cloud;
using Vocabula.Resources;
using Vocabula.Terminology.Extraction;

namespace Vocabula.Ui.Views;

/// <summary>
/// Add sources (#29, TDD 4.5): where the Extract workspace's sources come from, one tab each.  Trados Studio projects
/// from each Studio version's projects list, with a search box and tick boxes; Trados Cloud projects (#72, 13.5), with
/// the account, a search box, Refresh and tick boxes; files and folders, chosen with the file and folder dialogs and
/// listed until added.  One Add button adds everything chosen on every tab and closes; while Trados Cloud projects
/// download it becomes Stop and the progress shows above it.  The tab shown last is remembered.
/// </summary>
public sealed class ExtractSourcesWindow : Window
{
    private readonly ExtractSourcesPanel _panel;
    private readonly ExtractWorkspace _workspace;
    private readonly Action<string> _openSettings;
    private readonly RadioButton _studioTab, _cloudTab, _filesTab;
    private readonly FrameworkElement _studioPage, _cloudPage, _filesPage;

    private readonly TextBox _projectSearch = new();
    private readonly ListBox _projects = new();
    private readonly ComboBox _cloudAccount = new() { Margin = new Thickness(0, 6, 0, 0) };
    private readonly TextBox _cloudSearch = new();
    private readonly ListBox _cloudProjects = new();
    private readonly TextBlock _cloudState = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 6, 0, 0) };
    private readonly DockPanel _cloudBody = new();
    private readonly StackPanel _cloudNoAccount = new();
    private readonly ListBox _files = new();
    private readonly List<string> _chosenFiles = [];
    private readonly TextBlock _state = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) };
    private readonly Button _add, _close;
    private readonly HashSet<string> _tickedStudio = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _tickedCloud = [];
    private IReadOnlyList<CloudProject> _allCloudProjects = [];
    private bool _cloudLoaded, _quiet, _closeAfterStop;
    private CancellationTokenSource? _fetch;

    public ExtractSourcesWindow(ExtractSourcesPanel panel, ExtractWorkspace workspace, Action<string> openSettings)
    {
        _panel = panel;
        _workspace = workspace;
        _openSettings = openSettings;
        Title = Strings.Ex_AddSourcesTitle;
        Width = 600;
        Height = 620;
        MinWidth = 460;
        MinHeight = 440;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        this.Themed(BackgroundProperty, "Surface");
        ThemeManager.ApplyTitleBar(this);
        LanguageManager.Prepare(this);

        // The tabs: one switch each, only one on at a time.
        var tabs = new WrapPanel { Margin = new Thickness(0, 0, 0, 14) };
        AutomationProperties.SetName(tabs, Strings.Ex_AddSourcesTitle);
        _studioTab = Tab(Strings.Ex_StudioProjects, "studio");
        _cloudTab = Tab(Strings.Ex_CloudProjects, "cloud");
        _filesTab = Tab(Strings.Ex_FilesAndFolders, "files");
        foreach (var tab in new[] { _studioTab, _cloudTab, _filesTab }) tabs.Children.Add(tab);

        _studioPage = StudioPage();
        _cloudPage = CloudPage();
        _filesPage = FilesPage();
        var pages = new Grid { Children = { _studioPage, _cloudPage, _filesPage } };

        // Add and Close, with the download's progress and what is chosen above them.
        AutomationProperties.SetLiveSetting(_state, AutomationLiveSetting.Polite);
        _state.Themed(TextBlock.ForegroundProperty, "Muted");
        _add = UiKit.Button("PrimaryButton", Strings.Ex_AddButton, async (_, _) => await AddOrStop(), icon: "Plus");
        _add.IsDefault = true;
        _close = UiKit.Button("SecondaryButton", Strings.Cl_Close, (_, _) => Close());
        _close.IsCancel = true;
        _close.Margin = new Thickness(8, 0, 0, 0);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Children = { _add, _close } };
        var foot = new StackPanel { Margin = new Thickness(0, 14, 0, 0), Children = { _state, buttons } };

        var root = new DockPanel();
        DockPanel.SetDock(tabs, Dock.Top);
        DockPanel.SetDock(foot, Dock.Bottom);
        root.Children.Add(tabs);
        root.Children.Add(foot);
        root.Children.Add(pages);
        Content = new Border { Padding = new Thickness(20, 16, 20, 16), Child = root }.Themed(Border.BackgroundProperty, "Surface");
        Zoom.Prepare(this);
        HelpWindow.Prepare(this, () => HelpTopics.Extract + "#sources");

        Closing += (_, e) =>
        {
            // Closing while projects download stops the download first, then closes; the projects already fetched stay added.
            if (_fetch is null) return;
            _closeAfterStop = true;
            _fetch.Cancel();
            e.Cancel = true;
        };
        FillProjects();
        ShowCloudAccounts();
        FillFiles();
        ShowTab(_workspace.Session.Options.AddTab);
        ShowChosen();
    }

    private RadioButton Tab(string text, string key)
    {
        var tab = new RadioButton { Content = text, Tag = key, GroupName = "ExtractSourcesTabs", Style = UiKit.Res<Style>("ToggleChip"), Margin = new Thickness(0, 0, 8, 6) };
        AutomationProperties.SetName(tab, text);
        tab.Checked += (_, _) => TabChosen(key);
        return tab;
    }

    /// <summary>Shows a tab: "studio", "cloud" or "files" (Trados Studio projects for anything else).</summary>
    public void ShowTab(string key)
    {
        var tab = key switch { "cloud" => _cloudTab, "files" => _filesTab, _ => _studioTab };
        if (tab.IsChecked == true) TabChosen((string)tab.Tag);
        else tab.IsChecked = true;
    }

    private void TabChosen(string key)
    {
        _studioPage.Visibility = key == "studio" ? Visibility.Visible : Visibility.Collapsed;
        _cloudPage.Visibility = key == "cloud" ? Visibility.Visible : Visibility.Collapsed;
        _filesPage.Visibility = key == "files" ? Visibility.Visible : Visibility.Collapsed;
        if (_workspace.Session.Options.AddTab != key)
        {
            _workspace.Session.Options.AddTab = key;
            _workspace.Settings.Save();
        }
        // The account's projects are read the first time the tab is shown.
        if (key == "cloud" && !_cloudLoaded) _ = LoadCloudProjects(refresh: false);
    }

    private static TextBlock Note(string text) =>
        new TextBlock { Text = text, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) }.Themed(TextBlock.ForegroundProperty, "Muted");

    // ---- Trados Studio projects ----

    private FrameworkElement StudioPage()
    {
        var page = new DockPanel();
        var top = new StackPanel();
        top.Children.Add(Note(Strings.Ex_StudioProjectsHint));
        _projectSearch.Margin = new Thickness(0, 0, 0, 6);
        AutomationProperties.SetName(_projectSearch, Strings.Ex_SearchProjects);
        _projectSearch.ToolTip = Strings.Ex_SearchProjects;
        _projectSearch.TextChanged += (_, _) => FillProjects();
        top.Children.Add(_projectSearch);
        DockPanel.SetDock(top, Dock.Top);
        page.Children.Add(top);
        AutomationProperties.SetName(_projects, Strings.Ex_StudioProjects);
        page.Children.Add(_projects);
        return page;
    }

    private void FillProjects()
    {
        _projects.Items.Clear();
        var all = _panel.StudioProjectList;
        var filter = _projectSearch.Text.Trim();
        foreach (var p in all.Where(p => filter.Length == 0 || p.Name.Contains(filter, StringComparison.CurrentCultureIgnoreCase)))
        {
            var name = new TextBlock { Text = p.Name, TextTrimming = TextTrimming.CharacterEllipsis }.InDirection(LanguageManager.DirectionOfText(p.Name, LanguageManager.Direction)).Themed(TextBlock.ForegroundProperty, "Ink");
            var box = new CheckBox { Content = name, Tag = p.Path, ToolTip = p.Path, IsChecked = _tickedStudio.Contains(p.Path) };
            AutomationProperties.SetName(box, p.Name);
            box.Click += (_, _) => Tick(_tickedStudio, p.Path, box.IsChecked == true);
            _projects.Items.Add(new ListBoxItem { Content = box, Padding = new Thickness(4, 2, 4, 2) });
        }
        if (_projects.Items.Count == 0)
            _projects.Items.Add(new ListBoxItem { Content = UiKit.Text(all.Count == 0 ? Strings.Ex_NoStudio : Strings.Ex_NoProjectsMatch, "Caption"), IsEnabled = false });
    }

    private void Tick<T>(HashSet<T> ticked, T key, bool on)
    {
        if (on) ticked.Add(key);
        else ticked.Remove(key);
        ShowChosen();
    }

    // ---- Trados Cloud projects ----

    private IReadOnlyList<CloudAccount> CloudAccounts => _workspace.Settings.TradosCloud.Ready;

    private CloudAccount? CloudAccount => (_cloudAccount.SelectedItem as ComboBoxItem)?.Tag as CloudAccount;

    /// <summary>Screenshot mode without accounts: invented projects, nothing sent.</summary>
    private bool Sample => _workspace.Settings.ReadOnly && CloudAccounts.Count == 0;

    private FrameworkElement CloudPage()
    {
        var page = new DockPanel();
        var hint = Note(Strings.Ex_CloudProjectsHint);
        DockPanel.SetDock(hint, Dock.Top);
        page.Children.Add(hint);

        _cloudNoAccount.Children.Add(Note(Strings.Cl_NoAccount));
        var setUp = UiKit.Button("SecondaryButton", Strings.Cl_SetUp, (_, _) =>
        {
            // Settings opens over the workspace, so this window closes first.
            Close();
            _openSettings("TradosCloud");
        }, icon: "Settings");
        setUp.HorizontalAlignment = HorizontalAlignment.Left;
        setUp.Margin = new Thickness(0, 4, 0, 0);
        _cloudNoAccount.Children.Add(setUp);
        DockPanel.SetDock(_cloudNoAccount, Dock.Top);
        page.Children.Add(_cloudNoAccount);

        var top = new StackPanel();
        AutomationProperties.SetName(_cloudAccount, Strings.Cl_Account);
        _cloudAccount.SelectionChanged += async (_, _) => { if (!_quiet) await LoadCloudProjects(refresh: false); };
        top.Children.Add(_cloudAccount);
        var searchLine = new DockPanel { Margin = new Thickness(0, 6, 0, 6) };
        var refresh = UiKit.IconButton("Refresh", Strings.Ex_CloudRefresh, async (_, _) => await LoadCloudProjects(refresh: true));
        refresh.Margin = new Thickness(6, 0, 0, 0);
        DockPanel.SetDock(refresh, Dock.Right);
        searchLine.Children.Add(refresh);
        AutomationProperties.SetName(_cloudSearch, Strings.Ex_SearchCloudProjects);
        _cloudSearch.ToolTip = Strings.Ex_SearchCloudProjects;
        _cloudSearch.TextChanged += (_, _) => FillCloudProjects();
        searchLine.Children.Add(_cloudSearch);
        top.Children.Add(searchLine);
        DockPanel.SetDock(top, Dock.Top);
        _cloudBody.Children.Add(top);
        AutomationProperties.SetLiveSetting(_cloudState, AutomationLiveSetting.Polite);
        _cloudState.Themed(TextBlock.ForegroundProperty, "Muted");
        DockPanel.SetDock(_cloudState, Dock.Bottom);
        _cloudBody.Children.Add(_cloudState);
        AutomationProperties.SetName(_cloudProjects, Strings.Ex_CloudProjects);
        // Captions wrap to the window's width rather than scroll sideways.
        ScrollViewer.SetHorizontalScrollBarVisibility(_cloudProjects, ScrollBarVisibility.Disabled);
        _cloudBody.Children.Add(_cloudProjects);
        page.Children.Add(_cloudBody);
        return page;
    }

    /// <summary>The accounts, the one shown last kept; without any, where to set one up.</summary>
    private void ShowCloudAccounts()
    {
        _quiet = true;
        var keep = _workspace.Settings.CloudAccount;
        _cloudAccount.Items.Clear();
        foreach (var a in CloudAccounts) _cloudAccount.Items.Add(new ComboBoxItem { Content = CloudText.NameOf(a), Tag = a });
        _cloudAccount.SelectedItem = _cloudAccount.Items.Cast<ComboBoxItem>().FirstOrDefault(i => ((CloudAccount)i.Tag).Id == keep)
            ?? _cloudAccount.Items.Cast<ComboBoxItem>().FirstOrDefault(i => i.Tag == _workspace.Settings.TradosCloud.Default)
            ?? _cloudAccount.Items.Cast<ComboBoxItem>().FirstOrDefault();
        _quiet = false;
        var any = CloudAccounts.Count > 0 || Sample;
        _cloudNoAccount.Visibility = any ? Visibility.Collapsed : Visibility.Visible;
        _cloudBody.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        _cloudAccount.Visibility = CloudAccounts.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>The account's projects: those read before, or read from Trados Cloud now (and again on Refresh).</summary>
    private async Task LoadCloudProjects(bool refresh)
    {
        _cloudLoaded = true;
        if (Sample)
        {
            _allCloudProjects = CloudSamples.Projects;
            FillCloudProjects();
            return;
        }
        if (CloudAccount is not { } account) return;
        _tickedCloud.Clear();
        _cloudProjects.Items.Clear();
        _cloudState.Text = Strings.Ex_CloudLoading;
        try
        {
            using var cancel = new CancellationTokenSource(TimeSpan.FromMinutes(2));
            _allCloudProjects = await _panel.CloudProjectsAsync(account, cancel.Token, refresh);
            _cloudState.Text = "";
        }
        catch (CloudException ex)
        {
            _allCloudProjects = [];
            _cloudState.Text = CloudText.Describe(ex.Failure);
        }
        catch (OperationCanceledException)
        {
            _allCloudProjects = [];
            _cloudState.Text = Strings.Opt_CloudTimedOut;
        }
        FillCloudProjects();
        ShowChosen();
    }

    private void FillCloudProjects()
    {
        _cloudProjects.Items.Clear();
        var filter = _cloudSearch.Text.Trim();
        foreach (var p in _allCloudProjects.Where(p => filter.Length == 0 || p.Name.Contains(filter, StringComparison.CurrentCultureIgnoreCase)))
        {
            var text = new StackPanel();
            text.Children.Add(new TextBlock { Text = p.Name, TextTrimming = TextTrimming.CharacterEllipsis }.InDirection(LanguageManager.DirectionOfText(p.Name, LanguageManager.Direction)).Themed(TextBlock.ForegroundProperty, "Ink"));
            var caption = ProjectCaption(p);
            var line = UiKit.Text(caption, "Caption");
            line.TextWrapping = TextWrapping.Wrap;
            text.Children.Add(line);
            var box = new CheckBox { Content = text, Tag = p, IsChecked = _tickedCloud.Contains(p.Id) };
            AutomationProperties.SetName(box, $"{p.Name}, {caption}");
            box.Click += (_, _) => Tick(_tickedCloud, p.Id, box.IsChecked == true);
            var item = new ListBoxItem { Content = box, Padding = new Thickness(4, 2, 4, 2) };
            AutomationProperties.SetName(item, $"{p.Name}, {caption}");
            _cloudProjects.Items.Add(item);
        }
        if (_cloudProjects.Items.Count == 0 && _cloudState.Text.Length == 0)
            _cloudProjects.Items.Add(new ListBoxItem { Content = UiKit.Text(_allCloudProjects.Count == 0 ? Strings.Ex_NoCloudProjects : Strings.Ex_NoProjectsMatch, "Caption"), IsEnabled = false });
    }

    /// <summary>"In progress · en-GB → de-DE, fr-FR · 01/11/2026": the status in the interface's words, codes left to right.</summary>
    private static string ProjectCaption(CloudProject p)
    {
        var status = p.Status switch
        {
            "created" => Strings.Ex_StatusCreated,
            "inProgress" => Strings.Ex_StatusInProgress,
            "completed" => Strings.Ex_StatusCompleted,
            "archived" => Strings.Ex_StatusArchived,
            var other => LanguageManager.Data(other),
        };
        var languages = LanguageManager.Data($"{p.SourceLanguage} → {string.Join(", ", p.TargetLanguages)}");
        return p.Created is { } at ? $"{status} · {languages} · {at.ToLocalTime().ToString("d", CultureInfo.CurrentCulture)}" : $"{status} · {languages}";
    }

    // ---- Files and folders ----

    private FrameworkElement FilesPage()
    {
        var page = new DockPanel();
        var top = new StackPanel();
        top.Children.Add(Note(Strings.Ex_FilesHint));
        var files = UiKit.Button("SecondaryButton", Strings.Ex_AddFiles, (_, _) => ChooseFiles(), icon: "Plus");
        files.Margin = new Thickness(0, 0, 8, 6);
        var folder = UiKit.Button("SecondaryButton", Strings.Ex_AddFolder, (_, _) => ChooseFolder(), icon: "Open");
        folder.Margin = new Thickness(0, 0, 8, 6);
        top.Children.Add(new WrapPanel { Children = { files, folder } });
        DockPanel.SetDock(top, Dock.Top);
        page.Children.Add(top);
        AutomationProperties.SetName(_files, Strings.Ex_FilesAndFolders);
        page.Children.Add(_files);
        return page;
    }

    private void ChooseFiles()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Title = Strings.Ex_AddFiles, Filter = Strings.Ex_FileFilter, Multiselect = true, CheckFileExists = true };
        if (dialog.ShowDialog(this) == true) AddChosen(dialog.FileNames);
    }

    private void ChooseFolder()
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = Strings.Ex_FolderTitle };
        if (dialog.ShowDialog(this) != true) return;
        var found = StudioProjects.Scan(dialog.FolderName).ToList();
        if (found.Count == 0)
        {
            MessageDialog.Show(this, string.Format(Strings.Ex_NoProjectsInFolder, LanguageManager.Data(dialog.FolderName)), Strings.Ws_Extract,
                MessageBoxButton.OK, MessageBoxImage.Information, MessageBoxResult.OK);
            return;
        }
        AddChosen(found);
    }

    private void AddChosen(IEnumerable<string> paths)
    {
        foreach (var path in paths)
            if (!_chosenFiles.Contains(path, StringComparer.OrdinalIgnoreCase)) _chosenFiles.Add(path);
        FillFiles();
        ShowChosen();
    }

    /// <summary>The files and projects chosen on this tab, each with its folder and a remove button.</summary>
    private void FillFiles()
    {
        _files.Items.Clear();
        foreach (var path in _chosenFiles.ToList())
        {
            var name = System.IO.Path.GetFileName(path);
            var row = new DockPanel();
            var remove = UiKit.IconButton("Close", string.Format(Strings.Ex_Remove, name), (_, _) =>
            {
                _chosenFiles.Remove(path);
                FillFiles();
                ShowChosen();
            }, 14);
            DockPanel.SetDock(remove, Dock.Right);
            row.Children.Add(remove);
            var text = new StackPanel { ToolTip = path };
            text.Children.Add(new TextBlock { Text = name, TextTrimming = TextTrimming.CharacterEllipsis }.InDirection(LanguageManager.DirectionOfText(name, LanguageManager.Direction)).Themed(TextBlock.ForegroundProperty, "Ink"));
            text.Children.Add(UiKit.Text(System.IO.Path.GetDirectoryName(path) ?? "", "Caption").LeftToRight());
            row.Children.Add(text);
            var item = new ListBoxItem { Content = row, Padding = new Thickness(4, 2, 4, 2), HorizontalContentAlignment = HorizontalAlignment.Stretch };
            AutomationProperties.SetName(item, name);
            _files.Items.Add(item);
        }
        if (_files.Items.Count == 0)
            _files.Items.Add(new ListBoxItem { Content = UiKit.Text(Strings.Ex_NoFilesChosen, "Caption"), IsEnabled = false });
    }

    // ---- Adding ----

    private int ChosenCount => _tickedStudio.Count + _tickedCloud.Count + _chosenFiles.Count;

    /// <summary>Add with how many are chosen on all the tabs ("Add 3"); unavailable with none.</summary>
    private void ShowChosen()
    {
        if (_fetch is not null) return;
        var n = ChosenCount;
        var text = n == 0 ? Strings.Ex_AddButton : string.Format(CultureInfo.CurrentCulture, Strings.Ex_AddCount, n);
        _add.Content = UiKit.IconText("Plus", text);
        AutomationProperties.SetName(_add, text);
        _add.IsEnabled = n > 0;
    }

    /// <summary>
    /// Add: the Studio projects and files first, then the Trados Cloud projects, downloaded with the progress shown and
    /// Stop on the button.  The window closes when all is added; problems are said first.
    /// </summary>
    private async Task AddOrStop()
    {
        if (_fetch is not null)
        {
            _fetch.Cancel();
            return;
        }
        if (ChosenCount == 0 || _workspace.IsBusy) return;
        var paths = _panel.StudioProjectList.Select(p => p.Path).Where(_tickedStudio.Contains).Concat(_chosenFiles).ToList();
        if (paths.Count > 0) _panel.AddPaths(paths, this);
        _tickedStudio.Clear();
        _chosenFiles.Clear();
        var projects = _allCloudProjects.Where(p => _tickedCloud.Contains(p.Id)).ToList();
        if (projects.Count > 0 && CloudAccount is { } account && !Sample)
        {
            _fetch = new CancellationTokenSource();
            _add.Content = UiKit.IconText("Stop", Strings.Cl_Stop);
            AutomationProperties.SetName(_add, Strings.Cl_Stop);
            _close.IsEnabled = false;
            IReadOnlyList<Ai.Extraction.ExtractionSource> added;
            IReadOnlyList<string> problems;
            bool stopped;
            try
            {
                (added, problems) = await _panel.AddCloudProjectsAsync(account, projects, _fetch.Token, new Progress<string>(text => _state.Text = text));
            }
            finally
            {
                stopped = _fetch.IsCancellationRequested;
                _fetch.Dispose();
                _fetch = null;
                _close.IsEnabled = true;
            }
            if (problems.Count > 0)
                MessageDialog.Show(this, string.Join("\n\n", problems), Strings.Ws_Extract, MessageBoxButton.OK, MessageBoxImage.Warning, MessageBoxResult.OK);
            // Stop keeps the window open, with the projects not yet added still ticked, unless it was closed.  A cloud
            // source's address ends with its project's id.
            if (stopped && !_closeAfterStop)
            {
                _tickedCloud.RemoveWhere(id => added.Any(s => s.Path.EndsWith("/" + id, StringComparison.Ordinal)));
                FillProjects();
                FillFiles();
                FillCloudProjects();
                ShowChosen();
                return;
            }
        }
        Close();
    }
}
