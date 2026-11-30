using System.Globalization;
using System.Windows;
using System.Windows.Input;
using Microsoft.Win32;
using Vocabula.Core;
using Vocabula.Resources;
using Vocabula.Terminology.Storage;

namespace Vocabula.Ui.Views;

/// <summary>
/// Opening, closing and saving termbases, with the dialogs and questions that go with them; used by the Termbases and
/// Termbase details panels and at start-up.  An .sdltb is converted into a working copy, saved as .ttb or .sdltb (TDD 3).
/// </summary>
public sealed class TermbaseActions(OpenTermbases termbases, Action<string> status, Func<Window?> owner)
{
    public OpenTermbases Termbases => termbases;

    /// <summary>The Windows open dialog (where a path can be typed or pasted), several files at once.</summary>
    public async Task BrowseAndOpen()
    {
        var dialog = new OpenFileDialog
        {
            Title = Strings.Tb_OpenTitle,
            Filter = Strings.Tb_Filter,
            Multiselect = true,
            CheckFileExists = true,
        };
        if (dialog.ShowDialog(owner()) != true) return;
        foreach (var file in dialog.FileNames) await Open(file);
    }

    /// <summary>Opens a termbase and reports problems; used by the buttons, the recent list and start-up.</summary>
    public async Task Open(string path, bool quiet = false)
    {
        var name = Path.GetFileName(path);
        if (!Cloud.CloudCopies.IsAddress(path) && !File.Exists(path))
        {
            status(string.Format(Strings.Tb_Missing, LanguageManager.Data(name)));
            if (!quiet) MessageDialog.Show(owner()!, string.Format(Strings.Tb_Missing, LanguageManager.Data(name)), Strings.App_Name, MessageBoxButton.OK, MessageBoxImage.Information, MessageBoxResult.OK);
            return;
        }
        // Another file of the same name already open or opening: asked first, so the same termbase isn't opened twice by
        // mistake (#30).  At start-up both are opened as they were.
        if (!quiet && SameName(path) is { } other
            && !Ask(string.Format(Strings.Tb_SameName, LanguageManager.Data(Path.GetFileNameWithoutExtension(path)), LanguageManager.Data(Path.GetDirectoryName(other)))))
            return;
        status(string.Format(Strings.Tb_Opening, LanguageManager.Data(name)));
        Mouse.OverrideCursor = Cursors.AppStarting;
        try
        {
            // Each stage of opening (an .sdltb is converted into a working copy first, TDD 3) shows in the status bar, as
            // in the termbase's row in the Termbases panel (#30).
            var progress = new Progress<OpenProgress>(p => status(string.Format(CultureInfo.CurrentCulture, Strings.Tb_OpeningStage, LanguageManager.Data(name), LibraryText.Describe(p))));
            var open = await termbases.OpenAsync(path, progress, quiet ? null : () => Ask(string.Format(Strings.Tb_KeepChanges, LanguageManager.Data(name))));
            status(string.Format(Strings.Tb_Opened, LanguageManager.Data(open.Summary.Name)));
        }
        catch (OperationCanceledException)
        {
            status(string.Format(Strings.Tb_OpenStopped, LanguageManager.Data(name)));
        }
        catch (TermbaseException ex)
        {
            Log.Warn($"Could not open {name}: {ex.Message}");
            status(string.Format(Strings.Tb_OpenFailedShort, LanguageManager.Data(name)));
            if (!quiet) MessageDialog.Show(owner()!, string.Format(Strings.Tb_OpenFailed, LanguageManager.Data(name), LibraryText.Describe(ex)), Strings.App_Name, MessageBoxButton.OK, MessageBoxImage.Warning, MessageBoxResult.OK);
        }
        finally
        {
            Mouse.OverrideCursor = null;
        }
    }

    // ---- new termbases and definitions (TDD 9.2, #50) ----

    /// <summary>
    /// New termbase: the definition window, then the termbase is created and opened.  Languages given (codes, from the
    /// Extract workspace's sources) replace the person's own language the window starts with.
    /// </summary>
    public void NewTermbase(IReadOnlyList<string>? languages = null)
    {
        var window = new TermbaseDefinitionWindow(termbases, null, async (definition, path, _) =>
        {
            var name = Path.GetFileName(path!);
            try
            {
                Mouse.OverrideCursor = Cursors.Wait;
                var open = await termbases.CreateAsync(path!, definition);
                status(string.Format(Strings.Def_Created, LanguageManager.Data(open.Summary.Name)));
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or TermbaseException)
            {
                Log.Warn($"Could not create {name}: {ex.Message}");
                Mouse.OverrideCursor = null;
                Warn(string.Format(Strings.Def_CreateFailed, LanguageManager.Data(name), ex is TermbaseException te ? LibraryText.Describe(te) : LanguageManager.Data(ex.Message)));
                return false;
            }
            finally
            {
                Mouse.OverrideCursor = null;
            }
        }) { Owner = owner() };
        if (languages is { Count: > 0 }) window.UseLanguages(languages);
        window.ShowDialog();
    }

    /// <summary>Termbase definition: the same window for an open termbase; Save changes it in one transaction.</summary>
    public void EditDefinition(OpenTermbase t)
    {
        if (t.Termbase.ReadOnly) return;
        // A cloud termbase's languages and fields are the cloud's (TDD 13.3).
        if (t.IsCloud)
        {
            MessageDialog.Show(owner()!, Strings.Tb_CloudDefinition, Strings.App_Name, MessageBoxButton.OK, MessageBoxImage.Information, MessageBoxResult.OK);
            return;
        }
        var window = new TermbaseDefinitionWindow(termbases, t, async (definition, _, changes) =>
        {
            try
            {
                Mouse.OverrideCursor = Cursors.Wait;
                await termbases.UpdateDefinitionAsync(t, definition, changes);
                status(string.Format(Strings.Def_Saved, LanguageManager.Data(t.Summary.Name)));
                return true;
            }
            catch (TermbaseException ex)
            {
                Log.Warn($"Could not change the definition of {Path.GetFileName(t.Path)}: {ex.Message}");
                Mouse.OverrideCursor = null;
                Warn(string.Format(Strings.Def_SaveFailed, LanguageManager.Data(t.Summary.Name), LibraryText.Describe(ex)));
                return false;
            }
            finally
            {
                Mouse.OverrideCursor = null;
            }
        }) { Owner = owner() };
        window.ShowDialog();
    }

    /// <summary>The path of another termbase open or being opened whose file has the same name as this one, if any.</summary>
    private string? SameName(string path)
    {
        if (Cloud.CloudCopies.IsAddress(path)) return null;
        var full = Path.GetFullPath(path);
        var stem = Path.GetFileNameWithoutExtension(full);
        bool Same(string other) => !string.Equals(other, full, StringComparison.OrdinalIgnoreCase)
            && string.Equals(Path.GetFileNameWithoutExtension(other), stem, StringComparison.OrdinalIgnoreCase);
        return termbases.Items.Where(t => !t.IsCloud).Select(t => t.Path).Concat(termbases.Opening.Select(o => o.Path)).FirstOrDefault(Same);
    }

    private bool Ask(string question) =>
        MessageDialog.Show(owner()!, question, Strings.App_Name, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;

    // ---- compacting (#52) ----

    /// <summary>
    /// Compact…: says how big the file is and how much is free space, and on Yes compacts it (SQLite's VACUUM) and says
    /// what it saved.  Refused while another program is using the file.  An .sdltb isn't compacted here: saving it writes
    /// a new, compact file.
    /// </summary>
    public async void Compact(OpenTermbase t)
    {
        if (t.Termbase.ReadOnly || t.IsSdltb) return;
        var name = LanguageManager.Data(t.Summary.Name);
        var info = await Task.Run(() => t.Termbase.CompactInfo());
        if (info.Free == 0)
        {
            MessageDialog.Show(owner()!, string.Format(CultureInfo.CurrentCulture, Strings.Cmp_Nothing, name, Size(info.Size)), Strings.App_Name, MessageBoxButton.OK, MessageBoxImage.Information, MessageBoxResult.OK);
            return;
        }
        if (!Ask(string.Format(CultureInfo.CurrentCulture, Strings.Cmp_Question, name, Size(info.Size), Size(info.Free)))) return;
        try
        {
            Mouse.OverrideCursor = Cursors.Wait;
            var (before, after) = await Task.Run(() => t.Termbase.Compact());
            Log.Info($"Compacted {Path.GetFileName(t.Path)}: {before} to {after} bytes.");
            status(string.Format(CultureInfo.CurrentCulture, Strings.Cmp_Done, name, Size(before), Size(after)));
        }
        catch (TermbaseException ex)
        {
            Log.Warn($"Could not compact {Path.GetFileName(t.Path)}: {ex.Message}");
            Mouse.OverrideCursor = null;
            Warn(LibraryText.Describe(ex));
        }
        finally
        {
            Mouse.OverrideCursor = null;
        }
    }

    /// <summary>A file size in megabytes, one decimal, as the interface language writes it.</summary>
    public static string Size(long bytes) =>
        string.Format(CultureInfo.CurrentCulture, Strings.Cmp_Size, (bytes / 1048576.0).ToString("N1", CultureInfo.CurrentCulture));

    private void Warn(string text) =>
        MessageDialog.Show(owner()!, text, Strings.App_Name, MessageBoxButton.OK, MessageBoxImage.Warning, MessageBoxResult.OK);

    // ---- Trados Cloud termbases (TDD 13.3) ----

    private CancellationTokenSource? _cloudWork;

    /// <summary>A Save or Refresh is under way for a cloud termbase.</summary>
    public bool CloudBusy => _cloudWork is not null;

    public event Action? CloudBusyChanged;

    /// <summary>Stops the Save or Refresh under way.</summary>
    public void StopCloud() => _cloudWork?.Cancel();

    /// <summary>
    /// Save to Trados Cloud: the copy's changes sent.  Entries changed or deleted in Trados Cloud since they were read are
    /// held back first; the person is then asked whether to write theirs over them.  Entries Trados Cloud refuses stay
    /// unsaved here and are listed with its reasons.
    /// </summary>
    public async Task SaveToCloud(OpenTermbase t)
    {
        var name = LanguageManager.Data(t.Summary.Name);
        var result = await CloudWork(t, (progress, cancel) => termbases.SaveToCloudAsync(t, overwrite: false, progress, cancel));
        if (result is null) return;
        var held = result.Conflicts.Count + result.GoneInCloud.Count;
        if (held > 0 && Ask(string.Format(CultureInfo.CurrentCulture, Strings.Tb_CloudConflictsAsk, result.Conflicts.Count, result.GoneInCloud.Count, Numbers(result.Conflicts.Concat(result.GoneInCloud)))))
        {
            var again = await CloudWork(t, (progress, cancel) => termbases.SaveToCloudAsync(t, overwrite: true, progress, cancel));
            if (again is null) return;
            // The second pass sends everything still unsaved, so its refusals are the ones that stand.
            result = new Cloud.CloudSaveResult(result.Added + again.Added, result.Changed + again.Changed, result.Deleted + again.Deleted, again.Conflicts, again.GoneInCloud, result.LeftOutValues + again.LeftOutValues) { Refused = again.Refused };
            held = again.Conflicts.Count + again.GoneInCloud.Count;
        }
        var text = string.Format(CultureInfo.CurrentCulture, Strings.Tb_CloudSaved, name, result.Added, result.Changed, result.Deleted);
        if (held > 0) text += " " + string.Format(CultureInfo.CurrentCulture, Strings.Tb_CloudHeld, held);
        if (result.LeftOutValues > 0) text += " " + string.Format(CultureInfo.CurrentCulture, Strings.Tb_CloudLeftOut, result.LeftOutValues);
        if (result.Refused.Count > 0) text += " " + string.Format(CultureInfo.CurrentCulture, Strings.Tb_CloudRefused, result.Refused.Count);
        status(text);
        if (result.Refused.Count > 0) Warn(Refusals(result.Refused));
    }

    /// <summary>The entries Trados Cloud refused, the first ten with its reasons, for a message.</summary>
    private static string Refusals(IReadOnlyList<Cloud.CloudRefusal> refused)
    {
        var lines = refused.OrderBy(r => r.EntryId).Take(10)
            .Select(r => string.Format(CultureInfo.CurrentCulture, Strings.Tb_CloudRefusedEntry, r.EntryId, CloudText.Describe(r.Failure)));
        var text = Strings.Tb_CloudRefusedList + "\n\n" + string.Join("\n", lines);
        return refused.Count > 10 ? text + "\n…" : text;
    }

    /// <summary>Refresh from Trados Cloud: the cloud's changes taken into the copy; entries changed on both sides stay as they are here.</summary>
    public async Task RefreshFromCloud(OpenTermbase t)
    {
        var result = await CloudWork(t, (progress, cancel) => termbases.RefreshFromCloudAsync(t, progress, cancel));
        if (result is null) return;
        var text = string.Format(CultureInfo.CurrentCulture, Strings.Tb_CloudRefreshed, LanguageManager.Data(t.Summary.Name), result.Added, result.Updated, result.Deleted);
        if (result.Conflicts.Count > 0)
        {
            text += " " + string.Format(CultureInfo.CurrentCulture, Strings.Tb_CloudKept, result.Conflicts.Count, Numbers(result.Conflicts));
            MessageDialog.Show(owner()!, text, Strings.App_Name, MessageBoxButton.OK, MessageBoxImage.Information, MessageBoxResult.OK);
        }
        status(text);
    }

    /// <summary>The first entry numbers of a list, for a sentence.</summary>
    private static string Numbers(IEnumerable<int> ids)
    {
        var list = ids.Order().ToList();
        var shown = string.Join(", ", list.Take(10).Select(i => i.ToString(CultureInfo.CurrentCulture)));
        return list.Count > 10 ? shown + ", …" : shown;
    }

    /// <summary>Work with Trados Cloud for a termbase, one at a time, its progress in the status bar; a problem is shown and null returned.</summary>
    private async Task<T?> CloudWork<T>(OpenTermbase t, Func<IProgress<Cloud.TransferProgress>, CancellationToken, Task<T>> work) where T : class
    {
        if (_cloudWork is not null) return null;
        _cloudWork = new CancellationTokenSource();
        CloudBusyChanged?.Invoke();
        try
        {
            return await work(new Progress<Cloud.TransferProgress>(p => status(CloudWorkspace.Describe(p))), _cloudWork.Token);
        }
        catch (Cloud.CloudException ex)
        {
            Log.Warn($"Trados Cloud, {t.Path}: {ex.Message}");
            status(Strings.Tb_CloudFailedShort);
            Warn(CloudText.Describe(ex.Failure));
        }
        catch (OperationCanceledException)
        {
            status(Strings.Cl_Stopped);
        }
        catch (TermbaseException ex)
        {
            Log.Warn($"Trados Cloud, {t.Path}: {ex.Message}");
            Warn(LibraryText.Describe(ex));
        }
        finally
        {
            _cloudWork.Dispose();
            _cloudWork = null;
            CloudBusyChanged?.Invoke();
        }
        return null;
    }

    // ---- closing and saving ----

    public void Close(OpenTermbase t)
    {
        var name = t.Summary.Name;
        if (t.Unsaved && !Ask(string.Format(Strings.Tb_CloseUnsaved, LanguageManager.Data(name)))) return;
        termbases.Close(t);
        status(string.Format(Strings.Tb_Closed, LanguageManager.Data(name)));
    }

    /// <summary>Saves an .sdltb's working copy as a .ttb, by default beside the .sdltb.</summary>
    public async Task SaveAsTtb(OpenTermbase t)
    {
        var dialog = new SaveFileDialog
        {
            Title = Strings.Tb_SaveTtbTitle,
            Filter = Strings.Tb_TtbFilter,
            DefaultExt = ".ttb",
            InitialDirectory = Path.GetDirectoryName(t.Path),
            FileName = Path.GetFileNameWithoutExtension(t.Path) + ".ttb",
            OverwritePrompt = true,
        };
        if (dialog.ShowDialog(owner()) != true) return;
        var target = Path.GetFullPath(dialog.FileName);
        var name = Path.GetFileName(target);
        if (termbases.Items.Any(o => string.Equals(o.Path, target, StringComparison.OrdinalIgnoreCase)))
        {
            Warn(string.Format(Strings.Tb_SaveTargetOpen, LanguageManager.Data(name)));
            return;
        }
        status(string.Format(Strings.Tb_Saving, LanguageManager.Data(name)));
        Mouse.OverrideCursor = Cursors.Wait;
        try
        {
            await termbases.SaveAsTtbAsync(t, target);
            status(string.Format(Strings.Tb_Saved, LanguageManager.Data(name)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or TermbaseException)
        {
            Log.Warn($"Could not save {name}: {ex.Message}");
            status(string.Format(Strings.Tb_SaveFailedShort, LanguageManager.Data(name)));
            Warn(string.Format(Strings.Tb_SaveFailed, LanguageManager.Data(name), ex is TermbaseException te ? LibraryText.Describe(te) : LanguageManager.Data(ex.Message)));
        }
        finally
        {
            Mouse.OverrideCursor = null;
        }
    }

    /// <summary>
    /// Saves an .sdltb's working copy as an .sdltb, by default over the file it came from, after asking if another
    /// program has changed that file since it was opened.
    /// </summary>
    public async Task SaveAsSdltb(OpenTermbase t)
    {
        var dialog = new SaveFileDialog
        {
            Title = Strings.Tb_SaveSdltbTitle,
            Filter = Strings.Tb_SdltbFilter,
            DefaultExt = ".sdltb",
            InitialDirectory = Path.GetDirectoryName(t.Path),
            FileName = Path.GetFileName(t.Path),
            OverwritePrompt = true,
        };
        if (dialog.ShowDialog(owner()) != true) return;
        var target = Path.GetFullPath(dialog.FileName);
        var name = Path.GetFileName(target);
        if (termbases.Items.Any(o => o != t && string.Equals(o.Path, target, StringComparison.OrdinalIgnoreCase)))
        {
            Warn(string.Format(Strings.Tb_SaveTargetOpen, LanguageManager.Data(name)));
            return;
        }
        Mouse.OverrideCursor = Cursors.Wait;
        try
        {
            if (string.Equals(target, t.Path, StringComparison.OrdinalIgnoreCase) && await OpenTermbases.SourceChangedAsync(t))
            {
                Mouse.OverrideCursor = null;
                if (!Ask(string.Format(Strings.Tb_SourceChanged, LanguageManager.Data(name)))) return;
                Mouse.OverrideCursor = Cursors.Wait;
            }
            var progress = new Progress<double>(p => status(string.Format(CultureInfo.CurrentCulture, Strings.Tb_SavingProgress, LanguageManager.Data(name), p)));
            await termbases.SaveAsSdltbAsync(t, target, progress);
            status(string.Format(Strings.Tb_Saved, LanguageManager.Data(name)));
        }
        catch (TermbaseException ex)
        {
            Log.Warn($"Could not save {name}: {ex.Message}");
            status(string.Format(Strings.Tb_SaveFailedShort, LanguageManager.Data(name)));
            Warn(string.Format(Strings.Tb_SaveFailed, LanguageManager.Data(name), LibraryText.Describe(ex)));
        }
        finally
        {
            Mouse.OverrideCursor = null;
        }
    }
}

/// <summary>What a termbase's row menu and the details panel offer besides opening and closing: its definition, its duplicates and compacting (#50, #52), the readiness check (#62), the translation check (#63), the glossary document (#18), the change history (#20).</summary>
public sealed record TermbaseTools(Action<OpenTermbase> EditDefinition, Action<OpenTermbase> FindDuplicates, Action<OpenTermbase> Compact, Action<OpenTermbase> UploadToCloud,
    Action<OpenTermbase> Import, Action<OpenTermbase> Export, Action<OpenTermbase> UpdateFromFile, Action<OpenTermbase> CheckReadiness,
    Action<OpenTermbase> CheckTranslation, Action<OpenTermbase> Glossary, Action<OpenTermbase> History);
