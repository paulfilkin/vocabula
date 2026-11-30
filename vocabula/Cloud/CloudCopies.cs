using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using Vocabula.Core;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Storage;

namespace Vocabula.Cloud;

/// <summary>An entry of a working copy: its cloud id, what it held in the cloud and in the .ttb when they last agreed.</summary>
public sealed record CloudCopyEntry(string CloudId, string CloudHash, string LocalHash);

/// <summary>
/// A cloud termbase's working copy (TDD 13.3): which account and termbase, when it was read, its structure then (to know
/// when the cloud's changes), whether it has changes not sent, and each entry's ids and fingerprints by its number in
/// the .ttb.  Kept as copy.json beside the .ttb.
/// </summary>
public sealed class CloudCopyState
{
    public string AccountId { get; set; } = "";
    public string TermbaseId { get; set; } = "";
    public string Name { get; set; } = "";
    public DateTime ReadUtc { get; set; }
    public bool Changed { get; set; }

    /// <summary>The structure when read: language codes and field ids, sorted.</summary>
    public string Structure { get; set; } = "";

    public Dictionary<int, CloudCopyEntry> Entries { get; set; } = [];

    public static string StructureOf(CloudTermbase termbase) =>
        string.Join(',', termbase.Languages.Select(l => l.Code.ToLowerInvariant()).Order(StringComparer.Ordinal))
        + ";" + string.Join(',', termbase.Fields.Select(f => f.Id).Order(StringComparer.Ordinal));
}

/// <summary>An entry Trados Cloud refused to make, change or delete: its number in the .ttb and the service's answer.</summary>
public sealed record CloudRefusal(int EntryId, CloudFailure Failure);

/// <summary>
/// What a Save did: entries made, changed and deleted in the cloud, those it held back, and those the service refused.
/// </summary>
public sealed record CloudSaveResult(int Added, int Changed, int Deleted, IReadOnlyList<int> Conflicts, IReadOnlyList<int> GoneInCloud, int LeftOutValues)
{
    public IReadOnlyList<CloudRefusal> Refused { get; init; } = [];
}

/// <summary>What a Refresh did: entries added, changed and deleted in the copy, and those left as they are.</summary>
public sealed record CloudRefreshResult(int Added, int Updated, int Deleted, IReadOnlyList<int> Conflicts);

/// <summary>
/// The working copies of cloud termbases (TDD 13.3): a folder per account and termbase under
/// %LocalAppData%\Vocabula\Cloud\Copies with the .ttb and copy.json.  An open copy is known in the list of open termbases
/// by an address of its own, trados-cloud:account/termbase.  Reading, saving and refreshing are here; no WPF.
/// </summary>
public static class CloudCopies
{
    public const string Scheme = "trados-cloud:";
    private const string StateFile = "copy.json";
    private const string TtbFile = "termbase.ttb";
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public static string Root { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Vocabula", "Cloud", "Copies");

    public static string AddressOf(string accountId, string termbaseId) => $"{Scheme}{accountId}/{termbaseId}";

    public static bool IsAddress(string path) => path.StartsWith(Scheme, StringComparison.OrdinalIgnoreCase);

    public static (string AccountId, string TermbaseId)? ParseAddress(string path)
    {
        if (!IsAddress(path)) return null;
        var parts = path[Scheme.Length..].Split('/', 2);
        return parts.Length == 2 && parts[0].Length > 0 && parts[1].Length > 0 ? (parts[0], parts[1]) : null;
    }

    public static string FolderOf(string accountId, string termbaseId) =>
        Path.Combine(Root, string.Concat($"{accountId}-{termbaseId}".Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)));

    public static string TtbOf(string folder) => Path.Combine(folder, TtbFile);

    public static CloudCopyState? Load(string folder)
    {
        try
        {
            var file = Path.Combine(folder, StateFile);
            return File.Exists(file) && File.Exists(TtbOf(folder)) ? JsonSerializer.Deserialize<CloudCopyState>(File.ReadAllText(file)) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    public static void Save(string folder, CloudCopyState state)
    {
        try
        {
            var temp = Path.Combine(folder, StateFile + ".new");
            File.WriteAllText(temp, JsonSerializer.Serialize(state, Options));
            File.Move(temp, Path.Combine(folder, StateFile), overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn("A cloud termbase's working copy state could not be saved: " + ex.Message);
        }
    }

    /// <summary>Removes a copy.  Its termbase must be closed.</summary>
    public static void Delete(string folder)
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn("A cloud termbase's working copy could not be removed: " + ex.Message);
        }
    }

    /// <summary>The fingerprint of an entry as the .ttb stores it.</summary>
    public static string LocalHash(TtbTermbase ttb, int id) => CloudEntries.Fingerprint(ttb.GetStoredText(id) ?? "");

    /// <summary>Field names by id, for reading entries.</summary>
    private static Dictionary<string, string> FieldNames(CloudTermbase termbase) => termbase.Fields.ToDictionary(f => f.Id, f => f.Name);

    // ---- Reading ----

    /// <summary>
    /// Reads a cloud termbase into a new copy in <paramref name="folder"/> (made empty first): its structure and every
    /// entry as JSON, a .ttb made from them as a download makes one, and each entry's ids and fingerprints.  The copy is
    /// removed again when this fails or is stopped.
    /// </summary>
    public static async Task<CloudCopyState> ReadAsync(CloudTermbaseService service, string accountId, string termbaseId, string folder, string user,
        IProgress<TransferProgress>? progress, CancellationToken cancel)
    {
        Delete(folder);
        Directory.CreateDirectory(folder);
        var lines = Path.Combine(folder, "entries.jsonl");
        try
        {
            progress?.Report(new(TransferStage.Reading));
            var termbase = await service.GetTermbaseAsync(termbaseId, cancel);
            var total = await service.CountEntriesAsync(termbaseId, cancel);
            var read = 0;
            await using (var writer = new StreamWriter(lines, false, new UTF8Encoding(false)))
                await foreach (var entry in service.ListEntriesAsync(termbaseId, cancel))
                {
                    await writer.WriteLineAsync(entry.ToJsonString());
                    if (++read % 100 == 0) progress?.Report(new(TransferStage.Reading, read, Math.Max(total, read)));
                }

            return await Task.Run(() =>
            {
                var names = FieldNames(termbase);
                // Opened only when read: File.ReadLines opens the file when called, and an entry list the mapping doesn't
                // read would hold it open.
                IEnumerable<JsonNode> Entries()
                {
                    foreach (var line in File.ReadLines(lines)) yield return JsonNode.Parse(line)!;
                }
                var plan = CloudMapping.ForDownload(termbase, Entries().Select(e => CloudEntries.ToExportShape(e, names)));
                var state = new CloudCopyState { AccountId = accountId, TermbaseId = termbaseId, Name = termbase.Name, ReadUtc = DateTime.UtcNow, Structure = CloudCopyState.StructureOf(termbase) };
                using var ttb = TtbTermbase.Create(TtbOf(folder), plan.Definition);
                var batch = new List<(Entry Entry, string CloudId, string CloudHash)>();
                var done = 0;
                foreach (var json in Entries())
                {
                    cancel.ThrowIfCancellationRequested();
                    batch.Add((plan.ToEntry(CloudEntries.ToExportShape(json, names)), CloudEntries.IdOf(json), CloudEntries.Hash(json)));
                    if (batch.Count == 500) Flush();
                }
                Flush();

                void Flush()
                {
                    if (batch.Count == 0) return;
                    var (ids, _) = ttb.AddEntries(batch.Select(b => b.Entry).ToList(), user);
                    for (var i = 0; i < ids.Count; i++)
                        state.Entries[ids[i]] = new CloudCopyEntry(batch[i].CloudId, batch[i].CloudHash, LocalHash(ttb, ids[i]));
                    done += batch.Count;
                    batch.Clear();
                    progress?.Report(new(TransferStage.Writing, done, read));
                }

                Save(folder, state);
                return state;
            }, cancel);
        }
        catch
        {
            Delete(folder);
            throw;
        }
        finally
        {
            try { File.Delete(lines); }
            catch (IOException) { }
        }
    }

    // ---- Local changes ----

    /// <summary>The copy's entries added, changed and deleted since they last agreed with the cloud.</summary>
    public static (List<int> Added, List<int> Changed, List<int> Deleted) LocalChanges(CloudCopyState state, TtbTermbase ttb)
    {
        var ids = ttb.EntryIds();
        var present = ids.ToHashSet();
        var added = ids.Where(id => !state.Entries.ContainsKey(id)).ToList();
        var changed = ids.Where(id => state.Entries.TryGetValue(id, out var e) && e.LocalHash != LocalHash(ttb, id)).ToList();
        var deleted = state.Entries.Keys.Where(id => !present.Contains(id)).ToList();
        return (added, changed, deleted);
    }

    public static bool HasLocalChanges(CloudCopyState state, TtbTermbase ttb)
    {
        var (a, c, d) = LocalChanges(state, ttb);
        return a.Count + c.Count + d.Count > 0;
    }

    // ---- Saving ----

    /// <summary>
    /// Sends the copy's changes: new entries made, changed ones replaced, deleted ones deleted.  Each changed or deleted
    /// entry is read from the cloud first; one that changed there since the copy agreed with it is held back as a
    /// conflict (and one deleted there, as gone), unless <paramref name="overwrite"/>, which writes it anyway (making a
    /// gone one again).  An entry the service refuses (a 4xx refusal, such as 409 for the same term twice in a language)
    /// is left as it is in the copy, still a change, and listed; the save goes on with the others.  Any other failure ends
    /// the save, and the entries sent before it stay sent.  The cloud's structure must still be the copy's.
    /// </summary>
    public static async Task<CloudSaveResult> SaveAsync(CloudTermbaseService service, string folder, CloudCopyState state, TtbTermbase ttb, bool overwrite,
        IProgress<TransferProgress>? progress, CancellationToken cancel)
    {
        var termbase = await SameStructureAsync(service, state, cancel);
        var plan = CloudMapping.ForDownload(termbase, []);
        var upload = CloudMapping.ForUpload(ttb.Definition);
        var counts = new UploadCounts();
        var (added, changed, deleted) = await Task.Run(() => LocalChanges(state, ttb), cancel);
        var conflicts = new List<int>();
        var gone = new List<int>();
        var refused = new List<CloudRefusal>();
        int made = 0, replaced = 0, removed = 0, step = 0, steps = added.Count + changed.Count + deleted.Count;
        void Step() => progress?.Report(new(TransferStage.Saving, ++step, steps));

        async Task Agree(int id, string cloudId)
        {
            var now = await service.GetEntryAsync(state.TermbaseId, cloudId, cancel);
            state.Entries[id] = new CloudCopyEntry(cloudId, now is null ? "" : CloudEntries.Hash(now), LocalHash(ttb, id));
        }

        // Sends one entry; a refusal of that entry alone is listed and the save goes on.
        async Task Send(int id, Func<Task> send)
        {
            try
            {
                await send();
            }
            catch (CloudException ex) when (IsEntryRefusal(ex.Failure))
            {
                Log.Warn($"Trados Cloud refused entry {id}: {ex.Message}");
                refused.Add(new CloudRefusal(id, ex.Failure));
            }
        }

        foreach (var id in changed)
        {
            var known = state.Entries[id];
            var now = await service.GetEntryAsync(state.TermbaseId, known.CloudId, cancel);
            if (ttb.GetEntry(id) is not { } entry) { Step(); continue; }
            if (now is null && !overwrite)
            {
                gone.Add(id);
            }
            else if (now is not null && CloudEntries.Hash(now) != known.CloudHash && !overwrite)
            {
                conflicts.Add(id);
            }
            else if (now is null)
            {
                await Send(id, async () =>
                {
                    var newId = await service.CreateEntryAsync(state.TermbaseId, CloudEntries.ToJson(entry, termbase, upload, null, plan.Renamed, counts), cancel);
                    await Agree(id, newId);
                    made++;
                });
            }
            else
            {
                await Send(id, async () =>
                {
                    await service.UpdateEntryAsync(state.TermbaseId, known.CloudId, CloudEntries.ToJson(entry, termbase, upload, CloudEntries.LanguageIds(now), plan.Renamed, counts), cancel);
                    await Agree(id, known.CloudId);
                    replaced++;
                });
            }
            Save(folder, state);
            Step();
        }
        foreach (var id in added)
        {
            if (ttb.GetEntry(id) is not { } entry) { Step(); continue; }
            await Send(id, async () =>
            {
                var newId = await service.CreateEntryAsync(state.TermbaseId, CloudEntries.ToJson(entry, termbase, upload, null, plan.Renamed, counts), cancel);
                await Agree(id, newId);
                made++;
            });
            Save(folder, state);
            Step();
        }
        foreach (var id in deleted)
        {
            var known = state.Entries[id];
            var now = await service.GetEntryAsync(state.TermbaseId, known.CloudId, cancel);
            if (now is not null && CloudEntries.Hash(now) != known.CloudHash && !overwrite)
            {
                conflicts.Add(id);
            }
            else
            {
                await Send(id, async () =>
                {
                    if (now is not null)
                    {
                        await service.DeleteEntryAsync(state.TermbaseId, known.CloudId, cancel);
                        removed++;
                    }
                    state.Entries.Remove(id);
                });
            }
            Save(folder, state);
            Step();
        }
        state.Changed = conflicts.Count + gone.Count + refused.Count > 0;
        Save(folder, state);
        return new CloudSaveResult(made, replaced, removed, conflicts, gone, counts.LeftOutValues + counts.LinksLeftOut) { Refused = refused };
    }

    /// <summary>
    /// A refusal of the entry itself (400, 409, 422 and the like), after which the other entries can still be sent;
    /// sign-in, permissions, the rate limit, a missing entry and the service's own failures (5xx) are not.
    /// </summary>
    public static bool IsEntryRefusal(CloudFailure failure) => failure.Problem == CloudProblem.Refused && failure.Status is >= 400 and < 500;

    /// <summary>The cloud termbase, when its languages and fields are still those the copy was made with.</summary>
    private static async Task<CloudTermbase> SameStructureAsync(CloudTermbaseService service, CloudCopyState state, CancellationToken cancel)
    {
        var termbase = await service.GetTermbaseAsync(state.TermbaseId, cancel);
        if (CloudCopyState.StructureOf(termbase) != state.Structure) throw new CloudException(new CloudFailure(CloudProblem.StructureChanged, termbase.Name));
        return termbase;
    }

    // ---- Refreshing ----

    /// <summary>
    /// Takes the cloud's changes into the copy: entries made there are added, those changed there replace the copy's
    /// when the copy hasn't changed them too, those deleted there are deleted when the copy hasn't changed them.  An
    /// entry changed on both sides is left as the copy has it and listed.  The cloud's structure must still be the copy's.
    /// </summary>
    public static async Task<CloudRefreshResult> RefreshAsync(CloudTermbaseService service, string folder, CloudCopyState state, TtbTermbase ttb, string user,
        IProgress<TransferProgress>? progress, CancellationToken cancel)
    {
        var termbase = await SameStructureAsync(service, state, cancel);
        var names = FieldNames(termbase);
        var plan = CloudMapping.ForDownload(termbase, []);
        // The copy's types, so values convert as when it was read.
        foreach (var f in ttb.Definition.Fields)
            foreach (var key in plan.Types.Keys.Where(k => (plan.Renamed.TryGetValue(k, out var r) ? r : k.Name) == f.Name).ToList())
                plan.Types[key] = f.Type;
        var cloud = new Dictionary<string, JsonNode>();
        var read = 0;
        progress?.Report(new(TransferStage.Reading));
        await foreach (var entry in service.ListEntriesAsync(state.TermbaseId, cancel))
        {
            cloud[CloudEntries.IdOf(entry)] = entry;
            if (++read % 100 == 0) progress?.Report(new(TransferStage.Reading, read, 0));
        }
        return await Task.Run(() =>
        {
            var byCloud = state.Entries.ToDictionary(e => e.Value.CloudId, e => e.Key);
            var conflicts = new List<int>();
            int added = 0, updated = 0, deleted = 0;
            var toAdd = new List<(Entry, string, string)>();
            foreach (var (cloudId, json) in cloud)
            {
                cancel.ThrowIfCancellationRequested();
                var hash = CloudEntries.Hash(json);
                if (!byCloud.TryGetValue(cloudId, out var id))
                {
                    toAdd.Add((plan.ToEntry(CloudEntries.ToExportShape(json, names)), cloudId, hash));
                    continue;
                }
                var known = state.Entries[id];
                if (hash == known.CloudHash) continue;
                var stored = ttb.GetStoredText(id);
                if (stored is null || CloudEntries.Fingerprint(stored) != known.LocalHash)
                {
                    conflicts.Add(id);
                    continue;
                }
                var entry = plan.ToEntry(CloudEntries.ToExportShape(json, names));
                entry.Id = id;
                ttb.UpdateEntries([(entry, stored)], user);
                state.Entries[id] = new CloudCopyEntry(cloudId, hash, LocalHash(ttb, id));
                updated++;
            }
            if (toAdd.Count > 0)
            {
                var (ids, _) = ttb.AddEntries(toAdd.Select(a => a.Item1).ToList(), user);
                for (var i = 0; i < ids.Count; i++)
                    state.Entries[ids[i]] = new CloudCopyEntry(toAdd[i].Item2, toAdd[i].Item3, LocalHash(ttb, ids[i]));
                added = ids.Count;
            }
            foreach (var (id, known) in state.Entries.Where(e => !cloud.ContainsKey(e.Value.CloudId)).ToList())
            {
                var stored = ttb.GetStoredText(id);
                if (stored is not null && CloudEntries.Fingerprint(stored) != known.LocalHash)
                {
                    conflicts.Add(id);
                    continue;
                }
                if (stored is not null)
                {
                    ttb.DeleteEntry(id, user);
                    deleted++;
                }
                state.Entries.Remove(id);
            }
            state.ReadUtc = DateTime.UtcNow;
            state.Changed = HasLocalChanges(state, ttb);
            Save(folder, state);
            return new CloudRefreshResult(added, updated, deleted, conflicts);
        }, cancel);
    }
}
