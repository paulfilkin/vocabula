using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Vocabula.Cloud;
using Vocabula.Resources;

namespace Vocabula.Ui.Views;

/// <summary>
/// The Cloud workspace (TDD 4, 13.2, #17): three folding panels.  Termbases: the chosen account's termbases.  Termbase
/// details: the chosen one's structure, and downloading, exporting and importing.  Templates: the account's termbase
/// templates and converting an .xdt.  Work with the service runs one task at a time, in the background, with its
/// progress and Stop in the details panel.  In screenshot mode, which signs in nowhere, an invented account is shown.
/// </summary>
public sealed class CloudWorkspace : ContentControl
{
    private readonly FoldPanel _termbasesPanel, _detailsPanel, _templatesPanel;
    private readonly Action<string> _status;
    private readonly Action _openSettings;
    private readonly Func<string, Task> _openTermbase;
    private readonly Action<OpenTermbase> _showTermbase;
    private CancellationTokenSource? _cancel;
    private (IReadOnlyList<CloudFolder> Folders, string Home)? _folders;

    /// <param name="showTermbase">Shows an open termbase in the Termbases workspace (after Open).</param>
    public CloudWorkspace(AppSettings settings, OpenTermbases termbases, Action<string> status, Action openSettings, Func<string, Task> openTermbase, Action<OpenTermbase> showTermbase)
    {
        _showTermbase = showTermbase;
        Focusable = false;
        Settings = settings;
        OpenTermbases = termbases;
        _status = status;
        _openSettings = openSettings;
        _openTermbase = openTermbase;
        Sample = settings.ReadOnly && settings.TradosCloud.Ready.Count == 0;

        Termbases = new CloudTermbasesPanel(this);
        Details = new CloudDetailsPanel(this);
        Templates = new CloudTemplatesPanel(this);
        _termbasesPanel = new FoldPanel { Key = "Termbases", Title = Strings.Cl_Termbases, Icon = "Cloud", Side = FoldSide.Start, Size = new GridLength(320), MinSize = 260, CanRemove = true, Body = Termbases };
        _detailsPanel = new FoldPanel { Key = "Details", Title = Strings.Cl_Details, Icon = "Info", Side = FoldSide.Start, MinSize = 360, CanRemove = true, Body = Details };
        _templatesPanel = new FoldPanel { Key = "Templates", Title = Strings.Cl_Templates, Icon = "Layout", Side = FoldSide.End, Size = new GridLength(340), MinSize = 260, CanRemove = true, Body = Templates };
        Layout = new FoldLayout(settings, "Cloud") { Margin = new Thickness(12) };
        Layout.SetPanels(_termbasesPanel, _detailsPanel, _templatesPanel);
        // The templates are folded away the first time the workspace is shown.
        if (!settings.CloudSeen)
        {
            _templatesPanel.SetFolded(true);
            settings.CloudSeen = true;
        }
        Content = Layout;
        IsVisibleChanged += async (_, _) => { if (IsVisible && !_loaded) await LoadAsync(); };
    }

    private bool _loaded;

    public AppSettings Settings { get; }
    public OpenTermbases OpenTermbases { get; }
    public CloudTermbasesPanel Termbases { get; }
    public CloudDetailsPanel Details { get; }
    public CloudTemplatesPanel Templates { get; }
    public FoldLayout Layout { get; }

    /// <summary>Screenshot mode without accounts: invented termbases and templates, nothing sent.</summary>
    public bool Sample { get; }

    /// <summary>The account shown, or null when none is set up.</summary>
    public CloudAccount? Account { get; private set; }

    public CloudTermbaseService? Service => Account is null || Sample ? null : new CloudTermbaseService(new TradosCloudClient(Account, Settings.Save));

    public IReadOnlyList<CloudTermbase> AllTermbases { get; private set; } = [];
    public IReadOnlyList<CloudTemplate> AllTemplates { get; private set; } = [];
    public CloudTermbase? Current { get; private set; }

    public bool IsBusy => _cancel is not null;
    public event Action? BusyChanged;

    public void SetStatus(string text) => _status(text);

    public void OpenSettings() => _openSettings();

    // ---- Accounts and lists ----

    /// <summary>The accounts that can be used: the ready ones, or the invented one in screenshot mode.</summary>
    public IReadOnlyList<CloudAccount> Accounts => Sample ? [CloudSamples.Account] : Settings.TradosCloud.Ready;

    /// <summary>Settings were changed (accounts added or removed): the account and its lists again.</summary>
    public async Task SettingsChangedAsync()
    {
        _loaded = false;
        if (IsVisible) await LoadAsync();
    }

    private async Task LoadAsync()
    {
        _loaded = true;
        var accounts = Accounts;
        Account = accounts.FirstOrDefault(a => a.Id == Settings.CloudAccount) ?? (Sample ? accounts[0] : Settings.TradosCloud.Default);
        Termbases.ShowAccounts();
        await ReloadAsync();
    }

    public async Task ChooseAccountAsync(CloudAccount account)
    {
        if (account == Account) return;
        Account = account;
        if (!Sample) Settings.CloudAccount = account.Id;
        _folders = null;
        await ReloadAsync();
    }

    /// <summary>The account's termbases and templates read again; the chosen termbase stays chosen if it is still there.</summary>
    public async Task ReloadAsync()
    {
        var keep = Current?.Id;
        AllTermbases = [];
        AllTemplates = [];
        Current = null;
        if (Sample)
        {
            AllTermbases = CloudSamples.Termbases;
            AllTemplates = CloudSamples.Templates;
            Termbases.Show(null);
            Templates.Show(null);
            Choose(AllTermbases[0]);
            return;
        }
        if (Service is not { } service)
        {
            Termbases.Show(null);
            Templates.Show(null);
            Details.Show();
            return;
        }
        Termbases.ShowLoading();
        try
        {
            using var cancel = new CancellationTokenSource(TimeSpan.FromMinutes(2));
            AllTermbases = (await service.ListTermbasesAsync(cancel.Token)).OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            Termbases.Show(null);
            Choose(AllTermbases.FirstOrDefault(t => t.Id == keep));
            AllTemplates = (await service.ListTemplatesAsync(cancel.Token)).OrderBy(t => !t.IsSystem).ThenBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            Templates.Show(null);
        }
        catch (CloudException ex)
        {
            Termbases.Show(CloudText.Describe(ex.Failure));
            Templates.Show(null);
        }
        catch (OperationCanceledException)
        {
            Termbases.Show(Strings.Opt_CloudTimedOut);
        }
    }

    /// <summary>A termbase chosen: the details show it, and its fields are read and its entries counted.</summary>
    public void Choose(CloudTermbase? termbase)
    {
        Current = termbase;
        Termbases.ShowChosen();
        Details.Show();
        if (termbase is not null && (termbase.Entries is null || !termbase.FieldsRead) && Service is { } service) _ = CompleteAsync(service, termbase);
    }

    /// <summary>A listed termbase read on its own for its fields, and its entries counted.</summary>
    private async Task CompleteAsync(CloudTermbaseService service, CloudTermbase termbase)
    {
        try
        {
            using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            var full = termbase.FieldsRead ? termbase : await service.GetTermbaseAsync(termbase.Id, cancel.Token);
            Replace(termbase, full with { Entries = termbase.Entries ?? await service.CountEntriesAsync(termbase.Id, cancel.Token) });
        }
        catch (Exception ex) when (ex is CloudException or OperationCanceledException)
        {
            // The count is a nicety; the details say they couldn't count.
        }
    }

    /// <summary>A termbase's newer copy in the lists (counted, or after an import).</summary>
    private void Replace(CloudTermbase old, CloudTermbase updated)
    {
        AllTermbases = AllTermbases.Select(t => t.Id == old.Id ? updated : t).ToList();
        if (Current?.Id == old.Id) Current = updated;
        Termbases.Show(null);
        Details.Show();
    }

    /// <summary>The account's folders, read once per account; the service user's own folder is the default.</summary>
    public async Task<(IReadOnlyList<CloudFolder> Folders, string Home)> FoldersAsync(CancellationToken cancel)
    {
        if (Sample) return (CloudSamples.Folders, CloudSamples.Folders[0].Id);
        if (_folders is { } known) return known;
        var service = Service ?? throw new InvalidOperationException("No account.");
        _folders = await service.ListFoldersAsync(cancel);
        return _folders.Value;
    }

    // ---- Work, one task at a time ----

    /// <summary>
    /// Runs work with the service: the details panel shows its progress and Stop, a refusal or failure is shown there
    /// as a sentence, and Stop ends it.  Returns false when it didn't finish.
    /// </summary>
    public async Task<bool> RunAsync(Func<CloudTermbaseService, IProgress<TransferProgress>, CancellationToken, Task<string>> work)
    {
        if (IsBusy || Service is not { } service) return false;
        _cancel = new CancellationTokenSource();
        BusyChanged?.Invoke();
        var progress = new Progress<TransferProgress>(p => { var text = Describe(p); Details.ShowProgress(text, p.Total > 0 ? (double)p.Done / p.Total : null); _status(text); });
        try
        {
            var done = await work(service, progress, _cancel.Token);
            Details.ShowResult(done, problem: false);
            _status(done);
            return true;
        }
        catch (CloudException ex)
        {
            Details.ShowResult(CloudText.Describe(ex.Failure), problem: true);
            Core.Log.Warn("Trados Cloud: " + ex.Message);
            return false;
        }
        catch (OperationCanceledException)
        {
            Details.ShowResult(Strings.Cl_Stopped, problem: false);
            _status(Strings.Cl_Stopped);
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Xml.XmlException or Terminology.Storage.TermbaseException)
        {
            var text = ex is Terminology.Storage.TermbaseException tb ? LibraryText.Describe(tb) : ex.Message;
            Details.ShowResult(string.Format(Strings.Cl_Failed, LanguageManager.Data(text)), problem: true);
            Core.Log.Warn("Trados Cloud: " + ex);
            return false;
        }
        finally
        {
            _cancel.Dispose();
            _cancel = null;
            BusyChanged?.Invoke();
        }
    }

    public void Stop() => _cancel?.Cancel();

    /// <summary>A transfer's stage in the interface language; job statuses are the service's words, named here.</summary>
    public static string Describe(TransferProgress p)
    {
        var job = p.JobStatus switch { "queued" => Strings.Cl_JobQueued, "processing" => Strings.Cl_JobProcessing, "done" => Strings.Cl_JobDone, var s => LanguageManager.Data(s) };
        return p.Stage switch
        {
            TransferStage.Exporting => string.Format(Strings.Cl_StageExporting, job),
            TransferStage.Reading => Strings.Cl_StageReading,
            TransferStage.Writing => string.Format(CultureInfo.CurrentCulture, Strings.Cl_StageWriting, p.Done, p.Total),
            TransferStage.Preparing => string.Format(CultureInfo.CurrentCulture, Strings.Cl_StagePreparing, p.Done, p.Total),
            TransferStage.Creating => Strings.Cl_StageCreating,
            TransferStage.Importing => string.Format(Strings.Cl_StageImporting, job),
            TransferStage.Saving => string.Format(CultureInfo.CurrentCulture, Strings.Cl_StageSaving, p.Done, p.Total),
            _ => Strings.Cl_StageCounting,
        };
    }

    // ---- Actions ----

    /// <summary>
    /// Open: the termbase's working copy in the Termbases workspace, read from Trados Cloud now, or the copy kept from
    /// before when there is one.
    /// </summary>
    public async Task OpenAsync(CloudTermbase termbase)
    {
        if (IsBusy || Sample || Account is not { } account) return;
        OpenTermbase? open = null;
        if (await RunAsync(async (service, progress, cancel) =>
            {
                open = await OpenTermbases.OpenCloudAsync(service, account.Id, termbase.Id, progress, cancel);
                return string.Format(CultureInfo.CurrentCulture, Strings.Cl_Opened, LanguageManager.Data(termbase.Name), open.Summary.EntryCount);
            }) && open is not null)
            _showTermbase(open);
    }

    /// <summary>Download as .ttb: a new .ttb where the person says, then offered to open.</summary>
    public async Task DownloadAsync(CloudTermbase termbase)
    {
        if (IsBusy || Sample) return;
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = Strings.Cl_DownloadTitle,
            Filter = Strings.Cl_TtbFilter + "|*.ttb",
            FileName = FileName(termbase.Name) + ".ttb",
            DefaultExt = ".ttb",
            AddExtension = true,
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        var path = dialog.FileName;
        if (OpenTermbases.Items.Any(t => string.Equals(Path.GetFullPath(t.Path), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase)))
        {
            MessageDialog.Show(Window.GetWindow(this), Strings.Cl_DownloadOpen, Strings.Ws_Cloud, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        DownloadResult? result = null;
        var ok = await RunAsync(async (service, progress, cancel) =>
        {
            // The save dialog asked before replacing a file; the new one is written in its place.
            if (File.Exists(path)) File.Delete(path);
            result = await CloudTransfers.DownloadAsync(service, termbase, path, Settings.UserName, progress, cancel);
            var text = string.Format(CultureInfo.CurrentCulture, Strings.Cl_Downloaded, result.Entries, LanguageManager.Data(Path.GetFileName(path)));
            if (result.NumbersAsText.Count > 0) text += " " + string.Format(Strings.Cl_DownloadNumbersAsText, LanguageManager.Data(string.Join(", ", result.NumbersAsText)));
            if (result.Renamed.Count > 0) text += " " + string.Format(Strings.Cl_DownloadRenamed, LanguageManager.Data(string.Join(", ", result.Renamed)));
            return text;
        });
        if (ok && result is not null
            && MessageDialog.Show(Window.GetWindow(this), string.Format(Strings.Cl_DownloadOpenAsk, LanguageManager.Data(Path.GetFileName(path))), Strings.Ws_Cloud,
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.Yes) == MessageBoxResult.Yes)
            await _openTermbase(path);
    }

    /// <summary>Export: MultiTerm XML or TBX, chosen by the file type in the save dialog.</summary>
    public async Task ExportAsync(CloudTermbase termbase)
    {
        if (IsBusy || Sample) return;
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = Strings.Cl_ExportTitle,
            Filter = $"{Strings.Cl_XmlFilter}|*.xml|{Strings.Cl_TbxFilter}|*.tbx",
            FileName = FileName(termbase.Name),
            AddExtension = true,
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        var path = dialog.FileName;
        var format = dialog.FilterIndex == 2 || string.Equals(Path.GetExtension(path), ".tbx", StringComparison.OrdinalIgnoreCase) ? CloudFileFormat.Tbx : CloudFileFormat.Xml;
        await RunAsync(async (service, progress, cancel) =>
        {
            await service.ExportAsync(termbase.Id, format, path, new Progress<string>(s => progress.Report(new(TransferStage.Exporting, JobStatus: s))), cancel);
            return string.Format(Strings.Cl_Exported, LanguageManager.Data(Path.GetFileName(path)));
        });
    }

    /// <summary>Import file: the file chosen, checked, and imported with what is done about duplicates.</summary>
    public async Task ImportAsync(CloudTermbase termbase)
    {
        if (IsBusy || Sample) return;
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = Strings.Cl_ImportTitle,
            Filter = $"{Strings.Cl_ImportFilter}|*.xml;*.tbx|{Strings.Cl_AllFilter}|*.*",
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        var file = dialog.FileName;
        ImportCheck? check = null;
        if (!await RunAsync(async (service, progress, cancel) =>
            {
                // The structure as it is now, fields included, to check the file against.
                termbase = await service.GetTermbaseAsync(termbase.Id, cancel);
                progress.Report(new(TransferStage.Reading));
                check = await CloudTransfers.CheckImportAsync(termbase, file, cancel);
                return Strings.Cl_ImportChecked;
            }))
            return;
        var window = new CloudImportWindow(termbase, file, check) { Owner = Window.GetWindow(this) };
        if (window.ShowDialog() != true) return;
        var duplicates = window.Duplicates;
        await RunAsync(async (service, progress, cancel) =>
        {
            var (before, after) = await CloudTransfers.ImportAsync(service, termbase, file, duplicates, progress, cancel);
            Replace(termbase, termbase with { Entries = after });
            return string.Format(CultureInfo.CurrentCulture, Strings.Cl_Imported, LanguageManager.Data(Path.GetFileName(file)), before, after);
        });
    }

    /// <summary>Upload a termbase: the Upload window, which runs the upload through this workspace.</summary>
    public async Task UploadAsync(OpenTermbase? termbase = null)
    {
        if (IsBusy) return;
        if (Sample || Accounts.Count == 0)
        {
            if (Accounts.Count == 0 && MessageDialog.Show(Window.GetWindow(this), Strings.Cl_NoAccountAsk, Strings.Ws_Cloud, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.Yes) == MessageBoxResult.Yes)
                _openSettings();
            return;
        }
        var window = new CloudUploadWindow(this, termbase) { Owner = Window.GetWindow(this) };
        window.ShowDialog();
        if (window.Uploaded is { } made)
        {
            if (made.Account == Account) await ReloadAsync();
            Choose(AllTermbases.FirstOrDefault(t => t.Id == made.Termbase.Id));
        }
    }

    /// <summary>A termbase uploaded by the Assistant (#17): the account's list read again when it is the one shown.</summary>
    public async Task ShowUploadedAsync(CloudAccount account, CloudTermbase termbase)
    {
        if (account != Account) return;
        await ReloadAsync();
        Choose(AllTermbases.FirstOrDefault(t => t.Id == termbase.Id));
    }

    /// <summary>Convert an .xdt: its structure from the service, then saved as a template from the Template window.</summary>
    public async Task ConvertXdtAsync()
    {
        if (IsBusy || Sample) return;
        var dialog = new Microsoft.Win32.OpenFileDialog { Title = Strings.Cl_XdtTitle, Filter = $"{Strings.Cl_XdtFilter}|*.xdt" };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        CloudStructure? structure = null;
        if (!await RunAsync(async (service, _, cancel) =>
            {
                structure = await service.ConvertXdtAsync(dialog.FileName, cancel);
                return string.Format(Strings.Cl_XdtConverted, LanguageManager.Data(Path.GetFileName(dialog.FileName)));
            }) || structure is null)
            return;
        var window = new CloudTemplateWindow(this, Path.GetFileNameWithoutExtension(dialog.FileName), structure) { Owner = Window.GetWindow(this) };
        if (window.ShowDialog() == true && window.Made is { } template)
        {
            AllTemplates = AllTemplates.Append(template).OrderBy(t => !t.IsSystem).ThenBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            Templates.Show(template);
            Bring(_templatesPanel);
        }
    }

    private static string FileName(string name) => string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)).Trim();

    // ---- Panels ----

    private void Bring(FoldPanel panel)
    {
        Layout.SetShown(panel, true, focus: false);
        if (panel.IsFolded) panel.SetFolded(false, byPerson: true);
    }

    public void ShowDetailsPanel() => Bring(_detailsPanel);

    /// <summary>Menu › Panels: shows a panel (open, with the focus in it) or removes it.</summary>
    public void SetPanelShown(FoldPanel panel, bool shown)
    {
        if (!shown)
        {
            Layout.SetShown(panel, false);
            return;
        }
        Bring(panel);
        Dispatcher.BeginInvoke(panel.FocusInside, System.Windows.Threading.DispatcherPriority.Input);
    }
}

/// <summary>A termbase uploaded: the account it went to and the termbase as the service made it.</summary>
public sealed record CloudUploaded(CloudAccount Account, CloudTermbase Termbase);
