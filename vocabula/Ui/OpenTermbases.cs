using System.Collections.ObjectModel;
using Vocabula.Cloud;
using Vocabula.Core;
using Vocabula.Resources;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Storage;

namespace Vocabula.Ui;

/// <summary>What the Termbases workspace shows about an open termbase, gathered when it is opened.</summary>
public sealed record TermbaseSummary(
    string Name,
    string Description,
    int EntryCount,
    IReadOnlyList<(TermIndex Index, int Terms)> Languages,
    IReadOnlyList<FieldDefinition> Fields,
    IReadOnlyList<TermbaseWarning> Warnings);

/// <summary>
/// A cloud termbase's working copy (TDD 13.3): its folder and state, the account's name for showing, and whether a Save
/// or Refresh is writing to it (which isn't a change of the person's).
/// </summary>
public sealed class CloudSource
{
    public required string Folder { get; init; }
    public required CloudCopyState State { get; init; }
    public string AccountName { get; set; } = "";
    public bool Syncing { get; set; }
    public string Address => CloudCopies.AddressOf(State.AccountId, State.TermbaseId);
}

/// <summary>
/// An open termbase and its summary.  For an .sdltb, <see cref="Termbase"/> is its working copy and
/// <see cref="Source"/> says where it came from; for a Trados Cloud termbase, <see cref="Cloud"/> does.
/// </summary>
public sealed class OpenTermbase
{
    public OpenTermbase(TtbTermbase termbase, TermbaseSummary summary, string? workingFolder = null, SdltbSource? source = null, CloudSource? cloud = null)
    {
        Termbase = termbase;
        Summary = summary;
        WorkingFolder = workingFolder;
        Source = source;
        Cloud = cloud;
    }

    public TtbTermbase Termbase { get; }
    public TermbaseSummary Summary { get; private set; }

    /// <summary>The file Vocabula works on; for an .sdltb, its working copy.  Workspaces use it to tell termbases apart.</summary>
    public string FilePath => Termbase.FilePath;

    /// <summary>The file the person opened: the .sdltb itself, or the .ttb; for a cloud termbase, its address.</summary>
    public string Path => Cloud?.Address ?? Source?.OriginalPath ?? FilePath;

    /// <summary>Where the termbase is, as people read it: the file, or the account and termbase in Trados Cloud.</summary>
    public string Place => Cloud is { } c ? string.Format(Strings.Tb_CloudPlace, c.AccountName, c.State.Name) : Path;

    /// <summary>The working copy's folder, for an .sdltb.</summary>
    public string? WorkingFolder { get; }

    /// <summary>Where an .sdltb's working copy came from; null for a .ttb.</summary>
    public SdltbSource? Source { get; }

    public bool IsSdltb => Source is not null;

    /// <summary>Where a Trados Cloud termbase's working copy came from; null otherwise.</summary>
    public CloudSource? Cloud { get; }

    public bool IsCloud => Cloud is not null;

    /// <summary>True when a working copy (.sdltb or Trados Cloud) has changes not yet saved.</summary>
    public bool Unsaved => Source?.Changed == true || Cloud?.State.Changed == true;

    /// <summary>Gathers the summary again, after the termbase's definition has changed.</summary>
    public void Refresh() => Summary = Summarise(Termbase);

    /// <summary>Takes a summary gathered elsewhere (in the background, after entries were written, #27).</summary>
    internal void UseSummary(TermbaseSummary summary) => Summary = summary;

    public static TermbaseSummary Summarise(TtbTermbase tb)
    {
        var counts = tb.TermCounts();
        return new TermbaseSummary(
            tb.Name,
            tb.Definition.Description,
            tb.EntryCount,
            tb.Indexes.Select(i => (i, counts.GetValueOrDefault(i.Id))).ToList(),
            tb.Definition.Fields.ToList(),
            tb.Warnings);
    }
}

/// <summary>
/// A termbase being opened (#30): its file, where opening has got to, and Cancel.  The Termbases panel shows it as a
/// row with a bar once opening has taken a moment.
/// </summary>
public sealed class OpeningTermbase(string path)
{
    private readonly CancellationTokenSource _cancel = new();

    /// <summary>The file chosen.</summary>
    public string Path { get; } = path;

    /// <summary>The file's name without its extension, as the row shows it until the termbase's own name is known.</summary>
    public string Name { get; } = System.IO.Path.GetFileNameWithoutExtension(path);

    /// <summary>The stage and how far it has got.</summary>
    public OpenProgress Progress { get; private set; } = new(OpenStage.Opening, 0, 0);

    /// <summary>Opening has taken long enough for its row to be shown.</summary>
    public bool Shown { get; private set; }

    /// <summary>The progress moved, or the row is to be shown; raised on the interface thread.</summary>
    public event Action? Changed;

    public CancellationToken Token => _cancel.Token;

    /// <summary>Stops opening; the half-made working copy is removed.</summary>
    public void Cancel()
    {
        try
        {
            _cancel.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Opening had already ended.
        }
    }

    internal void Report(OpenProgress progress)
    {
        Progress = progress;
        Changed?.Invoke();
    }

    internal void Show()
    {
        Shown = true;
        Changed?.Invoke();
    }

    internal void Done() => _cancel.Dispose();
}

/// <summary>
/// The termbases open in Vocabula, and the recently opened ones.  Opening reads the file on a background thread.
/// Which termbases were open is remembered, and they are opened again at start-up.  An .sdltb is converted into a
/// working copy, kept until it is saved as .ttb or .sdltb or closed (TDD 3).
/// </summary>
public sealed class OpenTermbases(AppSettings settings) : IDisposable
{
    private const int RecentLimit = 10;

    private readonly WorkingCopies _working = new(temporary: settings.ReadOnly);

    public ObservableCollection<OpenTermbase> Items { get; } = [];

    /// <summary>The termbases being opened, in the order they were chosen (#30).</summary>
    public ObservableCollection<OpeningTermbase> Opening { get; } = [];

    /// <summary>How long opening takes before its row is shown, so quick opens don't flicker.</summary>
    private static readonly TimeSpan ShowOpeningAfter = TimeSpan.FromMilliseconds(300);

    // The openings under way, by file, so a second Open of the same file waits for the first.
    private readonly Dictionary<string, Task<OpenTermbase>> _openings = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<string> Recent => settings.RecentTermbases;

    public event Action? RecentChanged;

    /// <summary>An open .sdltb's working copy has changed (has unsaved changes) or been saved.</summary>
    public event Action<OpenTermbase>? SavedStateChanged;

    /// <summary>An open termbase's summary was gathered again after its entries changed: its entry and term counts (#27).</summary>
    public event Action<OpenTermbase>? SummaryChanged;

    // The interface thread, where the counts are taken up; the termbase says it was written on the thread that wrote.
    private readonly SynchronizationContext? _ui = SynchronizationContext.Current;

    // A count waiting or under way for each termbase, cancelled by the next write so that a burst of writes counts once.
    private readonly Dictionary<OpenTermbase, CancellationTokenSource> _counting = [];

    /// <summary>How long after the last write the counts are taken again.</summary>
    private static readonly TimeSpan CountDelay = TimeSpan.FromMilliseconds(400);

    public static bool IsSdltb(string path) => path.EndsWith(".sdltb", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Opens a termbase, or returns it if it is already open (or waits for the opening under way).  Throws
    /// <see cref="TermbaseException"/>, or <see cref="OperationCanceledException"/> when its row's Cancel was chosen.
    /// While it opens it is in <see cref="Opening"/>, and <paramref name="progress"/> follows each stage (#30); when an
    /// .sdltb's working copy has unsaved changes and the file has changed since, <paramref name="keepChanges"/> decides
    /// which to keep (the working copy when not given).
    /// </summary>
    public async Task<OpenTermbase> OpenAsync(string path, IProgress<OpenProgress>? progress = null, Func<bool>? keepChanges = null)
    {
        // A cloud termbase open last time: its working copy, as it was.
        if (CloudCopies.ParseAddress(path) is { } address)
            return await OpenCloudAsync(null, address.AccountId, address.TermbaseId, null, CancellationToken.None);
        var full = System.IO.Path.GetFullPath(path);
        var existing = Items.FirstOrDefault(t => string.Equals(t.Path, full, StringComparison.OrdinalIgnoreCase));
        if (existing is not null) return existing;
        if (_openings.TryGetValue(full, out var under)) return await under;

        var task = OpenNewAsync(new OpeningTermbase(full), progress, keepChanges);
        _openings[full] = task;
        try
        {
            return await task;
        }
        finally
        {
            _openings.Remove(full);
        }
    }

    private async Task<OpenTermbase> OpenNewAsync(OpeningTermbase opening, IProgress<OpenProgress>? progress, Func<bool>? keepChanges)
    {
        var full = opening.Path;
        Opening.Add(opening);
        // Each stage goes to the row and to the caller; made here, so reports arrive on the interface thread.
        var report = new Progress<OpenProgress>(p =>
        {
            opening.Report(p);
            progress?.Report(p);
        });
        _ = ShowLaterAsync(opening);
        try
        {
            var open = IsSdltb(full) ? await OpenSdltbAsync(full, report, keepChanges, opening.Token) : await OpenTtbAsync(full, settings.HistoryKeeping, report, opening.Token);
            Log.Info($"Opened termbase {System.IO.Path.GetFileName(full)}: {open.Summary.EntryCount} entries, {open.Summary.Languages.Count} languages.");
            Add(open);
            AddRecent(full);
            Remember();
            return open;
        }
        catch (OperationCanceledException)
        {
            Log.Info($"Opening {System.IO.Path.GetFileName(full)} was stopped.");
            throw;
        }
        finally
        {
            Opening.Remove(opening);
            opening.Done();
        }
    }

    private async Task ShowLaterAsync(OpeningTermbase opening)
    {
        await Task.Delay(ShowOpeningAfter);
        if (Opening.Contains(opening)) opening.Show();
    }

    /// <summary>
    /// Opens a .ttb the person chose.  Its changes go into its change history (#20), kept as the settings say; working
    /// copies of .sdltb and Trados Cloud termbases have none.
    /// </summary>
    private static async Task<OpenTermbase> OpenTtbAsync(string full, HistoryKeeping keeping, IProgress<OpenProgress> progress, CancellationToken cancel)
    {
        progress.Report(new OpenProgress(OpenStage.Opening, 0, 0));
        cancel.ThrowIfCancellationRequested();
        var (tb, summary) = await Task.Run(() =>
        {
            var opened = OpenAndSummarise(full);
            opened.Item1.RecordHistory = true;
            KeepHistory(opened.Item1, keeping);
            return opened;
        });
        if (cancel.IsCancellationRequested)
        {
            tb.Dispose();
            cancel.ThrowIfCancellationRequested();
        }
        return new OpenTermbase(tb, summary);
    }

    /// <summary>Applies the keeping chosen to a termbase's change history (#20); a termbase another program is busy with is left for next time.</summary>
    private static void KeepHistory(TtbTermbase tb, HistoryKeeping keeping)
    {
        tb.HistoryKeeping = keeping;
        try
        {
            if (tb.PruneHistory() is > 0 and var gone) Log.Info($"Removed {gone} changes from the history of {System.IO.Path.GetFileName(tb.FilePath)}, as kept.");
        }
        catch (Microsoft.Data.Sqlite.SqliteException ex)
        {
            Log.Warn($"The change history of {System.IO.Path.GetFileName(tb.FilePath)} was not trimmed: {ex.Message}");
        }
    }

    /// <summary>The keeping chosen in Settings, applied to the open termbases that record their changes (#20).</summary>
    public Task ApplyHistoryKeepingAsync()
    {
        var keeping = settings.HistoryKeeping;
        var termbases = Items.Select(i => i.Termbase).Where(t => t.RecordHistory).ToList();
        return Task.Run(() => { foreach (var tb in termbases) KeepHistory(tb, keeping); });
    }

    private static (TtbTermbase, TermbaseSummary) OpenAndSummarise(string ttb)
    {
        var tb = TtbTermbase.Open(ttb);
        if (tb.WriteProtected) Log.Info($"Opened {System.IO.Path.GetFileName(ttb)} read-only: the file can't be written.");
        try
        {
            return (tb, OpenTermbase.Summarise(tb));
        }
        catch
        {
            tb.Dispose();
            throw;
        }
    }

    private async Task<OpenTermbase> OpenSdltbAsync(string full, IProgress<OpenProgress> progress, Func<bool>? keepChanges, CancellationToken cancel)
    {
        if (!File.Exists(full)) throw new TermbaseException(TermbaseError.NotFound, System.IO.Path.GetFileName(full));
        var found = _working.Find(full);
        if (found is { } copy)
        {
            // The working copy is used again when the file hasn't changed, or when it holds changes the person keeps.
            var same = await Task.Run(() => copy.Source.Fingerprint?.Matches(full, progress, cancel) == true, cancel);
            if (same || (copy.Source.Changed && (keepChanges?.Invoke() ?? true)))
            {
                try
                {
                    progress.Report(new OpenProgress(OpenStage.Opening, 0, 0));
                    var (tb, summary) = await Task.Run(() => OpenAndSummarise(copy.Ttb));
                    return new OpenTermbase(tb, summary, copy.Folder, copy.Source);
                }
                catch (TermbaseException ex)
                {
                    Log.Warn($"The working copy of {System.IO.Path.GetFileName(full)} could not be opened and is made again: {ex.Message}");
                }
            }
            WorkingCopies.Delete(copy.Folder);
        }

        var (folder, ttbPath) = _working.New(full);
        try
        {
            var (fingerprint, report) = await Task.Run(() =>
            {
                var before = FileFingerprint.Of(full, progress, cancel);
                var r = TtbTermbase.ImportSdltb(full, ttbPath, progress, cancel);
                return (before, r);
            }, cancel);
            if (report.UnreadableEntries > 0)
                Log.Warn($"{System.IO.Path.GetFileName(full)}: {report.UnreadableEntries} of {report.Entries} entries could not be read; they are kept as they are, without terms.");
            var source = new SdltbSource { OriginalPath = full, Fingerprint = fingerprint };
            _working.Save(folder, source);
            progress.Report(new OpenProgress(OpenStage.Opening, 0, 0));
            var (tb, summary) = await Task.Run(() => OpenAndSummarise(ttbPath));
            return new OpenTermbase(tb, summary, folder, source);
        }
        catch
        {
            WorkingCopies.Delete(folder);
            throw;
        }
    }

    // ---- Trados Cloud termbases (TDD 13.3) ----

    /// <summary>
    /// Opens a cloud termbase's working copy: the one kept from before, as it is (Refresh brings the cloud's changes), or
    /// a new one read from the cloud with <paramref name="service"/>.  Without a service and without a copy, the termbase
    /// can't be opened (<see cref="TermbaseError.NotFound"/>).
    /// </summary>
    public async Task<OpenTermbase> OpenCloudAsync(CloudTermbaseService? service, string accountId, string termbaseId, IProgress<TransferProgress>? progress, CancellationToken cancel)
    {
        var address = CloudCopies.AddressOf(accountId, termbaseId);
        var existing = Items.FirstOrDefault(t => t.Path == address);
        if (existing is not null) return existing;
        var folder = CloudCopies.FolderOf(accountId, termbaseId);
        var state = CloudCopies.Load(folder);
        if (state is null)
        {
            if (service is null) throw new TermbaseException(TermbaseError.NotFound, termbaseId);
            state = await CloudCopies.ReadAsync(service, accountId, termbaseId, folder, settings.UserName, progress, cancel);
        }
        var (tb, summary) = await Task.Run(() => OpenAndSummarise(CloudCopies.TtbOf(folder)), cancel);
        var account = settings.TradosCloud.Accounts.FirstOrDefault(a => a.Id == accountId);
        var open = new OpenTermbase(tb, summary, cloud: new CloudSource { Folder = folder, State = state, AccountName = account is null ? accountId : CloudText.NameOf(account) });
        Log.Info($"Opened Trados Cloud termbase {termbaseId}: {summary.EntryCount} entries.");
        Add(open);
        Remember();
        return open;
    }

    /// <summary>The service for a cloud termbase's account, or a problem when the account is no longer set up.</summary>
    public CloudTermbaseService ServiceFor(OpenTermbase item)
    {
        var account = settings.TradosCloud.Accounts.FirstOrDefault(a => a.Id == item.Cloud!.State.AccountId && a.IsConfigured)
            ?? throw new CloudException(new CloudFailure(CloudProblem.NotSetUp));
        return new CloudTermbaseService(new TradosCloudClient(account, settings.Save));
    }

    /// <summary>Sends a cloud termbase's changes (<see cref="CloudCopies.SaveAsync"/>); the copy's own writes aren't changes.</summary>
    public async Task<CloudSaveResult> SaveToCloudAsync(OpenTermbase item, bool overwrite, IProgress<TransferProgress>? progress, CancellationToken cancel)
    {
        var cloud = item.Cloud ?? throw new InvalidOperationException("Not a Trados Cloud termbase.");
        var service = ServiceFor(item);
        cloud.Syncing = true;
        try
        {
            var result = await CloudCopies.SaveAsync(service, cloud.Folder, cloud.State, item.Termbase, overwrite, progress, cancel);
            Log.Info($"Saved Trados Cloud termbase {cloud.State.TermbaseId}: {result.Added} added, {result.Changed} changed, {result.Deleted} deleted, {result.Conflicts.Count + result.GoneInCloud.Count} held back, {result.Refused.Count} refused.");
            return result;
        }
        finally
        {
            cloud.Syncing = false;
            cloud.State.Changed = await Task.Run(() => CloudCopies.HasLocalChanges(cloud.State, item.Termbase));
            CloudCopies.Save(cloud.Folder, cloud.State);
            SavedStateChanged?.Invoke(item);
        }
    }

    /// <summary>Takes the cloud's changes into a cloud termbase's copy (<see cref="CloudCopies.RefreshAsync"/>).</summary>
    public async Task<CloudRefreshResult> RefreshFromCloudAsync(OpenTermbase item, IProgress<TransferProgress>? progress, CancellationToken cancel)
    {
        var cloud = item.Cloud ?? throw new InvalidOperationException("Not a Trados Cloud termbase.");
        var service = ServiceFor(item);
        cloud.Syncing = true;
        try
        {
            var result = await CloudCopies.RefreshAsync(service, cloud.Folder, cloud.State, item.Termbase, settings.UserName, progress, cancel);
            Log.Info($"Refreshed Trados Cloud termbase {cloud.State.TermbaseId}: {result.Added} added, {result.Updated} changed, {result.Deleted} deleted, {result.Conflicts.Count} kept.");
            return result;
        }
        finally
        {
            cloud.Syncing = false;
            item.Refresh();
            SavedStateChanged?.Invoke(item);
        }
    }

    private void MarkCloudChanged(OpenTermbase open)
    {
        if (open.Cloud is not { Syncing: false } cloud || cloud.State.Changed) return;
        cloud.State.Changed = true;
        CloudCopies.Save(cloud.Folder, cloud.State);
        SavedStateChanged?.Invoke(open);
    }

    private void Add(OpenTermbase open, int at = -1)
    {
        if (open.IsSdltb) open.Termbase.Written += () => MarkChanged(open);
        if (open.IsCloud) open.Termbase.Written += () => MarkCloudChanged(open);
        // Whatever wrote (the editor, a batch change, import, duplicates, Extract, the Assistant), the counts follow (#27).
        open.Termbase.Written += () =>
        {
            if (_ui is null) _ = CountAgainAsync(open);
            else _ui.Post(_ => _ = CountAgainAsync(open), null);
        };
        if (at < 0) Items.Add(open);
        else Items.Insert(at, open);
    }

    /// <summary>
    /// The termbase's summary gathered again in the background, a moment after the last write, then taken up here and
    /// announced (<see cref="SummaryChanged"/>).  A later write starts it again; a closed termbase is left alone.
    /// </summary>
    private async Task CountAgainAsync(OpenTermbase open)
    {
        if (_counting.Remove(open, out var earlier)) earlier.Cancel();
        using var cancel = new CancellationTokenSource();
        _counting[open] = cancel;
        try
        {
            await Task.Delay(CountDelay, cancel.Token);
            var summary = await Task.Run(() => OpenTermbase.Summarise(open.Termbase), cancel.Token);
            if (cancel.IsCancellationRequested || !Items.Contains(open)) return;
            open.UseSummary(summary);
            SummaryChanged?.Invoke(open);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex) when (ex is ObjectDisposedException or TermbaseException or Microsoft.Data.Sqlite.SqliteException or InvalidOperationException)
        {
            // Closed or busy while counting: the counts stay as they were until the next write.
            Log.Warn($"The counts of {System.IO.Path.GetFileName(open.Path)} could not be taken again: {ex.Message}");
        }
        finally
        {
            if (_counting.TryGetValue(open, out var current) && current == cancel) _counting.Remove(open);
        }
    }

    private void MarkChanged(OpenTermbase open)
    {
        if (open.Source is not { Changed: false } source || open.WorkingFolder is null) return;
        source.Changed = true;
        _working.Save(open.WorkingFolder, source);
        SavedStateChanged?.Invoke(open);
    }

    /// <summary>
    /// Saves an .sdltb's working copy as a .ttb, which then takes its place in the list; the working copy is removed.
    /// The file must not be open in Vocabula as another termbase.  Throws <see cref="IOException"/> or
    /// <see cref="TermbaseException"/>.
    /// </summary>
    public async Task<OpenTermbase> SaveAsTtbAsync(OpenTermbase item, string target)
    {
        var full = System.IO.Path.GetFullPath(target);
        var at = Items.IndexOf(item);
        await Task.Run(() =>
        {
            item.Termbase.Checkpoint();
            File.Copy(item.FilePath, full, overwrite: true);
            foreach (var f in new[] { full + "-wal", full + "-shm" })
                if (File.Exists(f)) File.Delete(f);
        });
        var (tb, summary) = await Task.Run(() => OpenAndSummarise(full));
        var saved = new OpenTermbase(tb, summary);
        Items.Remove(item);
        item.Termbase.Dispose();
        if (item.WorkingFolder is not null) WorkingCopies.Delete(item.WorkingFolder);
        Add(saved, Math.Min(at, Items.Count));
        Log.Info($"Saved {System.IO.Path.GetFileName(item.Path)} as {System.IO.Path.GetFileName(full)}.");
        AddRecent(full);
        Remember();
        return saved;
    }

    /// <summary>
    /// Saves an .sdltb's working copy as an .sdltb.  The working copy then belongs to that file and has no unsaved
    /// changes.  Throws <see cref="TermbaseException"/>.
    /// </summary>
    public async Task SaveAsSdltbAsync(OpenTermbase item, string target, IProgress<double>? progress = null)
    {
        if (item.Source is not { } source || item.WorkingFolder is null)
            throw new InvalidOperationException("Only an .sdltb's working copy is saved as .sdltb.");
        var full = System.IO.Path.GetFullPath(target);
        var fingerprint = await Task.Run(() =>
        {
            item.Termbase.ExportSdltb(full, progress);
            return FileFingerprint.Of(full);
        });
        source.OriginalPath = full;
        source.Fingerprint = fingerprint;
        source.Changed = false;
        _working.Save(item.WorkingFolder, source);
        Log.Info($"Saved {System.IO.Path.GetFileName(full)}.");
        AddRecent(full);
        Remember();
        SavedStateChanged?.Invoke(item);
    }

    /// <summary>
    /// Creates a new .ttb termbase from a definition and opens it (TDD 9.2), with vocabula's starter filters (#53).
    /// Throws <see cref="TermbaseException"/>, or <see cref="IOException"/> when the file can't be written.
    /// </summary>
    public async Task<OpenTermbase> CreateAsync(string path, TermbaseDefinition definition)
    {
        var full = System.IO.Path.GetFullPath(path);
        await Task.Run(() => TtbTermbase.Create(full, definition, StarterFilters).Dispose());
        Log.Info($"Created termbase {System.IO.Path.GetFileName(full)}: {definition.Languages.Count} languages, {definition.Fields.Count} fields.");
        return await OpenAsync(full);
    }

    /// <summary>The filters a new termbase starts with (#53), named in the interface's language.</summary>
    public static IReadOnlyList<TtbTermbase.StarterFilter> StarterFilters =>
    [
        new(Strings.Filter_StarterSynonyms, Strings.Filter_StarterSynonymsText, [FilterCondition.Term(FilterCondition.Source, FilterOperator.HasSynonyms)]),
        new(Strings.Filter_StarterNoTarget, Strings.Filter_StarterNoTargetText, [FilterCondition.Term(FilterCondition.Target, FilterOperator.IsMissing)]),
    ];

    /// <summary>
    /// Saves a changed definition to an open termbase (for an .sdltb, to its working copy, which then has unsaved
    /// changes) and gathers its summary again.  <paramref name="changes"/> renames and removes what entries use (#57);
    /// the entries changed get a modification in the person's name.  Throws <see cref="TermbaseException"/>; nothing
    /// changes then.
    /// </summary>
    public async Task UpdateDefinitionAsync(OpenTermbase item, TermbaseDefinition definition, DefinitionChanges? changes = null)
    {
        var user = settings.UserName;
        await Task.Run(() => item.Termbase.UpdateDefinition(definition, changes, user));
        item.Refresh();
        Log.Info($"Changed the definition of {System.IO.Path.GetFileName(item.Path)}: {definition.Languages.Count} languages, {definition.Fields.Count} fields"
            + (changes is null ? "." : $"; {changes.LanguageRenames.Count + changes.FieldRenames.Count + changes.Values.Count} renamed or replaced, {changes.RemovedLanguages.Count + changes.RemovedFields.Count + changes.RemovedPlaces.Count} removed from the entries."));
        DefinitionChanged?.Invoke(item);
    }

    /// <summary>An open termbase's definition has changed: its languages, fields or name.</summary>
    public event Action<OpenTermbase>? DefinitionChanged;

    /// <summary>True when the .sdltb an open working copy came from has been changed by another program since.</summary>
    public static Task<bool> SourceChangedAsync(OpenTermbase item) =>
        Task.Run(() => item.Source?.Fingerprint is { } f && File.Exists(item.Path) && !f.Matches(item.Path));

    /// <summary>Closes a termbase.  An .sdltb's or cloud termbase's working copy goes with it, changes and all.</summary>
    public void Close(OpenTermbase item)
    {
        if (!Items.Remove(item)) return;
        if (_counting.Remove(item, out var counting)) counting.Cancel();
        item.Termbase.Dispose();
        if (item.WorkingFolder is not null) WorkingCopies.Delete(item.WorkingFolder);
        if (item.Cloud is not null) CloudCopies.Delete(item.Cloud.Folder);
        Log.Info($"Closed termbase {System.IO.Path.GetFileName(item.Path)}.");
        Remember();
    }

    public void ForgetRecent(string path)
    {
        settings.RecentTermbases.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
        settings.Save();
        RecentChanged?.Invoke();
    }

    private void AddRecent(string path)
    {
        settings.RecentTermbases.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
        settings.RecentTermbases.Insert(0, path);
        if (settings.RecentTermbases.Count > RecentLimit) settings.RecentTermbases.RemoveRange(RecentLimit, settings.RecentTermbases.Count - RecentLimit);
        RecentChanged?.Invoke();
    }

    private void Remember()
    {
        settings.OpenTermbases = Items.Select(t => t.Path).ToList();
        settings.Save();
    }

    /// <summary>Closes every termbase.  Working copies stay, so .sdltb termbases open again with their changes.</summary>
    public void Dispose()
    {
        foreach (var counting in _counting.Values) counting.Cancel();
        foreach (var t in Items) t.Termbase.Dispose();
        _working.Dispose();
    }
}
