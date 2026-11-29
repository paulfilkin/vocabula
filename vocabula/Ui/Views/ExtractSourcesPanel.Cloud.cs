using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Vocabula.Ai.Extraction;
using Vocabula.Cloud;
using Vocabula.Resources;

namespace Vocabula.Ui.Views;

/// <summary>
/// The Sources panel's Trados Cloud projects section (#72, TDD 4.5, 13.5): the account (when there is more than one), a
/// search over the projects' names, Refresh, the projects newest first with their status, languages and date, and Add
/// ticked projects, which downloads each project's files (or keeps those whose version hasn't changed) with Stop.  The
/// list is read the first time the section is open.  Without an account it says where to set one up.
/// </summary>
public sealed partial class ExtractSourcesPanel
{
    private readonly ComboBox _cloudAccount = new() { Margin = new Thickness(0, 6, 0, 0) };
    private readonly TextBox _cloudSearch = new();
    private readonly ListBox _cloudProjects = new() { MaxHeight = 220, MinHeight = 60 };
    private readonly TextBlock _cloudState = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 6, 0, 0) };
    private readonly StackPanel _cloudBody = new();
    private readonly StackPanel _cloudNoAccount = new();
    private Button? _cloudAdd;
    private IReadOnlyList<CloudProject> _allCloudProjects = [];
    private bool _cloudLoaded;
    private CancellationTokenSource? _cloudFetch;

    private IReadOnlyList<CloudAccount> CloudAccounts => _workspace.Settings.TradosCloud.Ready;

    private CloudAccount? CloudAccount => (_cloudAccount.SelectedItem as ComboBoxItem)?.Tag as CloudAccount;

    /// <summary>Whether a project's files are being fetched.</summary>
    public bool CloudFetching => _cloudFetch is not null;

    private FrameworkElement CloudSection()
    {
        var page = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
        page.Children.Add(Note(Strings.Ex_CloudProjectsHint));

        _cloudNoAccount.Children.Add(Note(Strings.Cl_NoAccount));
        var setUp = UiKit.Button("SecondaryButton", Strings.Cl_SetUp, (_, _) => _openSettings("TradosCloud"), icon: "Settings");
        setUp.HorizontalAlignment = HorizontalAlignment.Left;
        setUp.Margin = new Thickness(0, 8, 0, 0);
        _cloudNoAccount.Children.Add(setUp);
        page.Children.Add(_cloudNoAccount);

        AutomationProperties.SetName(_cloudAccount, Strings.Cl_Account);
        _cloudAccount.SelectionChanged += async (_, _) => { if (!_quiet) await LoadCloudProjects(); };
        _cloudBody.Children.Add(_cloudAccount);
        var searchLine = new DockPanel { Margin = new Thickness(0, 6, 0, 4) };
        var refresh = UiKit.IconButton("Refresh", Strings.Ex_CloudRefresh, async (_, _) => await LoadCloudProjects());
        refresh.Margin = new Thickness(6, 0, 0, 0);
        DockPanel.SetDock(refresh, Dock.Right);
        searchLine.Children.Add(refresh);
        AutomationProperties.SetName(_cloudSearch, Strings.Ex_SearchCloudProjects);
        _cloudSearch.ToolTip = Strings.Ex_SearchCloudProjects;
        _cloudSearch.TextChanged += (_, _) => FillCloudProjects();
        searchLine.Children.Add(_cloudSearch);
        _cloudBody.Children.Add(searchLine);
        AutomationProperties.SetName(_cloudProjects, Strings.Ex_CloudProjects);
        // Captions wrap to the panel's width rather than scroll sideways.
        ScrollViewer.SetHorizontalScrollBarVisibility(_cloudProjects, ScrollBarVisibility.Disabled);
        _cloudBody.Children.Add(_cloudProjects);
        _cloudAdd = UiKit.Button("SecondaryButton", Strings.Ex_AddProjects, async (_, _) => await AddOrStopCloud(), icon: "Plus");
        _cloudAdd.HorizontalAlignment = HorizontalAlignment.Left;
        _cloudAdd.Margin = new Thickness(0, 6, 0, 0);
        _cloudBody.Children.Add(_cloudAdd);
        AutomationProperties.SetLiveSetting(_cloudState, AutomationLiveSetting.Polite);
        _cloudBody.Children.Add(_cloudState.Themed(TextBlock.ForegroundProperty, "Muted"));
        page.Children.Add(_cloudBody);
        ShowCloudAccounts();
        return page;
    }

    /// <summary>The accounts again (after Settings), the one shown last kept when it is still there.</summary>
    public void ShowCloudAccounts()
    {
        _quiet = true;
        var keep = CloudAccount?.Id ?? _workspace.Settings.CloudAccount;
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
        _cloudLoaded = false;
        if (_cloudExpander?.IsExpanded == true) _ = LoadCloudProjects();
    }

    /// <summary>Screenshot mode without accounts: invented projects, nothing sent.</summary>
    private bool Sample => _workspace.Settings.ReadOnly && CloudAccounts.Count == 0;

    private CloudTermbaseService? CloudService => CloudAccount is { } a ? new CloudTermbaseService(new TradosCloudClient(a, _workspace.Settings.Save)) : null;

    /// <summary>The account's projects, read from Trados Cloud (once, and again on Refresh).</summary>
    private async Task LoadCloudProjects()
    {
        _cloudLoaded = true;
        if (Sample)
        {
            _allCloudProjects = CloudSamples.Projects;
            FillCloudProjects();
            return;
        }
        if (CloudService is not { } service) return;
        _cloudProjects.Items.Clear();
        _cloudState.Text = Strings.Ex_CloudLoading;
        try
        {
            using var cancel = new CancellationTokenSource(TimeSpan.FromMinutes(2));
            _allCloudProjects = await CloudProjects.ListAsync(service, cancel.Token);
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
    }

    private void FillCloudProjects()
    {
        _cloudProjects.Items.Clear();
        var filter = _cloudSearch.Text.Trim();
        foreach (var p in _allCloudProjects.Where(p => filter.Length == 0 || p.Name.Contains(filter, StringComparison.CurrentCultureIgnoreCase)))
        {
            var text = new StackPanel();
            text.Children.Add(new TextBlock { Text = p.Name, TextTrimming = TextTrimming.CharacterEllipsis }.InDirection(LanguageManager.DirectionOfText(p.Name, LanguageManager.Direction)));
            var caption = ProjectCaption(p);
            var line = UiKit.Text(caption, "Caption");
            line.TextWrapping = TextWrapping.Wrap;
            text.Children.Add(line);
            var box = new CheckBox { Content = text, Tag = p };
            AutomationProperties.SetName(box, $"{p.Name}, {caption}");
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

    private async Task AddOrStopCloud()
    {
        if (_cloudFetch is not null)
        {
            _cloudFetch.Cancel();
            return;
        }
        var ticked = _cloudProjects.Items.OfType<ListBoxItem>().Select(i => i.Content).OfType<CheckBox>().Where(b => b.IsChecked == true).Select(b => (CloudProject)b.Tag).ToList();
        if (ticked.Count == 0 || CloudAccount is not { } account || Sample) return;
        var (_, problems) = await AddCloudProjectsAsync(account, ticked, CancellationToken.None);
        foreach (var box in _cloudProjects.Items.OfType<ListBoxItem>().Select(i => i.Content).OfType<CheckBox>()) box.IsChecked = false;
        if (problems.Count > 0)
            MessageDialog.Show(Window.GetWindow(this), string.Join("\n\n", problems), Strings.Ws_Extract, MessageBoxButton.OK, MessageBoxImage.Warning, MessageBoxResult.OK);
    }

    /// <summary>
    /// Adds Trados Cloud projects as sources: each project's files fetched (<see cref="CloudProjects.FetchAsync"/>), with
    /// the progress in the section and Stop on its button.  A project already added is fetched again, for files whose
    /// version changed.  Returns the projects added and the problems, as sentences (for the Assistant's tool as well).
    /// </summary>
    public async Task<(IReadOnlyList<ExtractionSource> Added, IReadOnlyList<string> Problems)> AddCloudProjectsAsync(CloudAccount account, IReadOnlyList<CloudProject> projects, CancellationToken cancel)
    {
        var added = new List<ExtractionSource>();
        var problems = new List<string>();
        if (_cloudFetch is not null || _workspace.IsBusy) return (added, problems);
        _cloudFetch = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        if (_cloudAdd is not null) _cloudAdd.Content = UiKit.IconText("Stop", Strings.Cl_Stop);
        var service = new CloudTermbaseService(new TradosCloudClient(account, _workspace.Settings.Save));
        try
        {
            foreach (var project in projects)
            {
                var progress = new Progress<(int Done, int Total)>(p =>
                    _cloudState.Text = string.Format(CultureInfo.CurrentCulture, Strings.Ex_CloudFetching, LanguageManager.Data(project.Name), p.Done, p.Total));
                try
                {
                    var fetched = await CloudProjects.FetchAsync(service, account.Id, project, progress, _cloudFetch.Token);
                    if (fetched.Project.Files.Count == 0)
                    {
                        problems.Add(string.Format(Strings.Ex_CloudNoFiles, LanguageManager.Data(project.Name)));
                        continue;
                    }
                    var source = ExtractionSource.FromCloud(fetched.Project);
                    Session.Sources.RemoveAll(s => s.Path == source.Path);
                    Session.Sources.Add(source);
                    added.Add(source);
                    _cloudState.Text = string.Format(CultureInfo.CurrentCulture, Strings.Ex_CloudFetched, LanguageManager.Data(project.Name), fetched.Downloaded, fetched.Reused);
                }
                catch (CloudException ex)
                {
                    problems.Add($"{LanguageManager.Data(project.Name)}: {CloudText.Describe(ex.Failure)}");
                }
            }
        }
        catch (OperationCanceledException)
        {
            _cloudState.Text = Strings.Cl_Stopped;
        }
        finally
        {
            _cloudFetch.Dispose();
            _cloudFetch = null;
            if (_cloudAdd is not null) _cloudAdd.Content = UiKit.IconText("Plus", Strings.Ex_AddProjects);
            if (added.Count > 0) SourcesChanged();
        }
        return (added, problems);
    }

    /// <summary>The account's projects as read last (the Assistant's tool finds projects by name in them), read now if not yet.</summary>
    public async Task<IReadOnlyList<CloudProject>> CloudProjectsAsync(CloudAccount account, CancellationToken cancel)
    {
        if (CloudAccount?.Id == account.Id && _cloudLoaded && _allCloudProjects.Count > 0) return _allCloudProjects;
        return await CloudProjects.ListAsync(new CloudTermbaseService(new TradosCloudClient(account, _workspace.Settings.Save)), cancel);
    }
}
