using System.Globalization;
using System.Windows.Controls;
using Vocabula.Ai.Extraction;
using Vocabula.Cloud;
using Vocabula.Resources;

namespace Vocabula.Ui.Views;

/// <summary>
/// Trados Cloud projects as sources (#72, TDD 4.5, 13.5): an account's projects, read once and again on Refresh, and
/// adding ticked projects, which downloads each project's files (or keeps those whose version hasn't changed).  The Add
/// sources window shows the list and the download's progress; when the Assistant adds projects, the progress shows at
/// the foot of the panel.
/// </summary>
public sealed partial class ExtractSourcesPanel
{
    // The projects read last, and the account they were read for.
    private IReadOnlyList<CloudProject> _allCloudProjects = [];
    private string? _cloudListAccount;
    private CancellationTokenSource? _cloudFetch;

    /// <summary>A download's progress at the foot of the panel, when no window shows it.</summary>
    private readonly TextBlock _fetchState = new() { TextWrapping = System.Windows.TextWrapping.Wrap, FontSize = 12, Margin = new System.Windows.Thickness(0, 6, 0, 0) };

    /// <summary>Whether a project's files are being fetched.</summary>
    public bool CloudFetching => _cloudFetch is not null;

    /// <summary>The Trados Cloud accounts changed in Settings: the projects are read again when next asked for.</summary>
    public void ShowCloudAccounts()
    {
        _allCloudProjects = [];
        _cloudListAccount = null;
    }

    /// <summary>
    /// The account's projects as read last (the Assistant's tool finds projects by name in them), read now if not yet or
    /// when <paramref name="refresh"/> asks.  Throws <see cref="CloudException"/>.
    /// </summary>
    public async Task<IReadOnlyList<CloudProject>> CloudProjectsAsync(CloudAccount account, CancellationToken cancel, bool refresh = false)
    {
        if (!refresh && _cloudListAccount == account.Id && _allCloudProjects.Count > 0) return _allCloudProjects;
        var projects = await CloudProjects.ListAsync(new CloudTermbaseService(new TradosCloudClient(account, _workspace.Settings.Save)), cancel);
        _allCloudProjects = projects;
        _cloudListAccount = account.Id;
        return projects;
    }

    /// <summary>
    /// Adds Trados Cloud projects as sources: each project's files fetched (<see cref="CloudProjects.FetchAsync"/>), the
    /// progress sent to <paramref name="state"/> (or shown at the foot of the panel).  A project already added is fetched
    /// again, for files whose version changed.  Returns the projects added and the problems, as sentences (for the
    /// Assistant's tool as well).
    /// </summary>
    public async Task<(IReadOnlyList<ExtractionSource> Added, IReadOnlyList<string> Problems)> AddCloudProjectsAsync(CloudAccount account, IReadOnlyList<CloudProject> projects,
        CancellationToken cancel, IProgress<string>? state = null)
    {
        var added = new List<ExtractionSource>();
        var problems = new List<string>();
        if (_cloudFetch is not null || _workspace.IsBusy) return (added, problems);
        state ??= new Progress<string>(text => _fetchState.Text = text);
        _cloudFetch = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        _addSources.IsEnabled = false;
        var service = new CloudTermbaseService(new TradosCloudClient(account, _workspace.Settings.Save));
        try
        {
            foreach (var project in projects)
            {
                var progress = new Progress<(int Done, int Total)>(p =>
                    state.Report(string.Format(CultureInfo.CurrentCulture, Strings.Ex_CloudFetching, LanguageManager.Data(project.Name), p.Done, p.Total)));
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
                    state.Report(string.Format(CultureInfo.CurrentCulture, Strings.Ex_CloudFetched, LanguageManager.Data(project.Name), fetched.Downloaded, fetched.Reused));
                }
                catch (CloudException ex)
                {
                    problems.Add($"{LanguageManager.Data(project.Name)}: {CloudText.Describe(ex.Failure)}");
                }
            }
        }
        catch (OperationCanceledException)
        {
            state.Report(Strings.Cl_Stopped);
        }
        finally
        {
            _cloudFetch.Dispose();
            _cloudFetch = null;
            _addSources.IsEnabled = !_workspace.IsBusy;
            if (added.Count > 0) SourcesChanged();
        }
        return (added, problems);
    }
}
