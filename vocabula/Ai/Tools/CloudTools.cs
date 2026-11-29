using System.Globalization;
using System.Text.Json.Nodes;
using Vocabula.Cloud;
using Vocabula.Resources;

namespace Vocabula.Ai.Tools;

/// <summary>What the Trados Cloud tools need from the application: the accounts, and the working copies of open termbases.</summary>
public interface ICloudHost
{
    /// <summary>The accounts set up in Settings › Trados Cloud that can be used, and the default one.</summary>
    IReadOnlyList<CloudAccount> CloudAccounts { get; }
    CloudAccount? DefaultCloudAccount { get; }

    CloudTermbaseService ServiceFor(CloudAccount account);

    /// <summary>Whether vocabula is already working with Trados Cloud (a download, a save, an upload).</summary>
    bool CloudBusy { get; }

    /// <summary>The account and cloud termbase an open termbase is a working copy of, or null.</summary>
    (string AccountId, string TermbaseId)? CloudOf(HostTermbase termbase);

    /// <summary>The open working copy of a cloud termbase, or null.</summary>
    HostTermbase? OpenCopy(string accountId, string termbaseId);

    /// <summary>A copy's entries added, changed and deleted and not yet saved.</summary>
    (int Added, int Changed, int Deleted) PendingChanges(HostTermbase termbase);

    /// <summary>Opens a cloud termbase's working copy (as Open does in the Cloud workspace) and shows it.</summary>
    Task<HostTermbase> OpenCloudAsync(CloudAccount account, string termbaseId, CancellationToken cancel);

    Task<CloudSaveResult> SaveToCloudAsync(HostTermbase termbase, bool overwrite, CancellationToken cancel);

    Task<CloudRefreshResult> RefreshFromCloudAsync(HostTermbase termbase, CancellationToken cancel);

    /// <summary>A termbase uploaded: the Cloud workspace shows it.</summary>
    void Uploaded(CloudAccount account, CloudTermbase termbase);
}

/// <summary>
/// The Assistant's tools for Trados Cloud (TDD 12.3, 13.4, #17): an account's termbases, one's structure, the cloud's
/// own search, opening one as a working copy (which the terminology tools then read and change by its id), saving and
/// refreshing that copy, and uploading an open termbase.  Saving and uploading change a termbase other people use and
/// can't be reverted, so they always ask.  Accounts are named by the person's name for them; account and client ids
/// never reach the model.  Descriptions are for the model, in English; titles and approval sentences are interface
/// strings.
/// </summary>
public sealed class CloudTools(ITermHost terms, ICloudHost host)
{
    /// <summary>The most hits search_cloud_termbase gives, and the most entries it reads for them.</summary>
    public const int MaxHits = 30, MaxEntries = 10;

    public IReadOnlyList<AssistantTool> All() =>
        [ListTermbases(), GetTermbase(), Search(), Open(), Save(), Refresh(), Upload()];

    private static ToolOutcome Error(string text) => new(text, true);

    private static string Json(JsonNode node) => node.ToJsonString();

    private static readonly JsonObject AccountArg = Schema.String("Trados Cloud account name, as list_cloud_termbases gives them. Leave out for the default account.");
    private static readonly JsonObject CloudTermbaseArg = Schema.String("Trados Cloud termbase id or name from list_cloud_termbases");
    private static readonly JsonObject CopyArg = Schema.String("Termbase id from list_termbases of an open Trados Cloud termbase (or its name)");

    // ---- Accounts and termbases ----

    private (CloudAccount? Account, string? Problem) FindAccount(JsonObject args)
    {
        var accounts = host.CloudAccounts;
        if (accounts.Count == 0) return (null, "No Trados Cloud account is set up. The person adds one in Settings › Trados Cloud.");
        var given = args.Str("account");
        if (given is null) return (host.DefaultCloudAccount ?? accounts[0], null);
        var match = accounts.FirstOrDefault(a => string.Equals(a.Name.Trim(), given, StringComparison.CurrentCultureIgnoreCase));
        return match is null ? (null, $"There is no Trados Cloud account {given}. The accounts: {Names()}.") : (match, null);
    }

    private string Names() => string.Join(", ", host.CloudAccounts.Select(Name));

    private static string Name(CloudAccount a) => a.Name.Trim().Length > 0 ? a.Name.Trim() : "(unnamed)";

    /// <summary>A cloud termbase by id or name in an account; the list is read to find a name.</summary>
    private static async Task<(CloudTermbase? Termbase, string? Problem)> FindTermbase(CloudTermbaseService service, string? given, CancellationToken cancel)
    {
        if (given is null) return (null, "Give termbase, an id or name from list_cloud_termbases.");
        var list = await service.ListTermbasesAsync(cancel);
        var match = list.FirstOrDefault(t => t.Id == given)
            ?? list.SingleOrDefaultOrNull(t => string.Equals(t.Name, given, StringComparison.CurrentCultureIgnoreCase));
        return match is null ? (null, $"There is no Trados Cloud termbase {given} in this account. Use list_cloud_termbases.") : (match, null);
    }

    /// <summary>An open termbase that is a working copy of a cloud termbase, by its id or name.</summary>
    private (HostTermbase? Copy, string? Problem) FindCopy(JsonObject args)
    {
        var copies = terms.Termbases.Where(t => host.CloudOf(t) is not null).ToList();
        var given = args.Str("termbase");
        if (copies.Count == 0) return (null, "No Trados Cloud termbase is open. Open one with open_cloud_termbase.");
        if (given is null)
            return copies.Count == 1 ? (copies[0], null) : (null, "Several Trados Cloud termbases are open: give termbase, an id from list_termbases.");
        var match = copies.FirstOrDefault(t => string.Equals(t.Id, given, StringComparison.OrdinalIgnoreCase))
            ?? copies.SingleOrDefaultOrNull(t => string.Equals(t.Name, given, StringComparison.CurrentCultureIgnoreCase));
        if (match is not null) return (match, null);
        return terms.Termbases.Any(t => string.Equals(t.Id, given, StringComparison.OrdinalIgnoreCase))
            ? (null, $"{given} isn't a Trados Cloud termbase. To make it one, use upload_to_cloud.")
            : (null, $"There is no open Trados Cloud termbase {given}. Use list_termbases.");
    }

    private ToolOutcome? Busy() => host.CloudBusy ? Error("vocabula is already working with Trados Cloud. Try again when that is done.") : null;

    /// <summary>Runs a call against the service; its refusals and failures go back to the model as sentences.</summary>
    private static async Task<ToolOutcome> Guard(Func<Task<ToolOutcome>> work)
    {
        try
        {
            return await work();
        }
        catch (CloudException ex)
        {
            return Error(ex.Message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Terminology.Storage.TermbaseException)
        {
            return Error(AssistantText.Describe(ex));
        }
    }

    private JsonObject OpenState(string accountId, CloudTermbase termbase)
    {
        var json = new JsonObject();
        if (host.OpenCopy(accountId, termbase.Id) is { } copy)
        {
            json["open_as"] = copy.Id;
            var (a, c, d) = host.PendingChanges(copy);
            if (a + c + d > 0) json["unsaved"] = new JsonObject { ["added"] = a, ["changed"] = c, ["deleted"] = d };
        }
        return json;
    }

    // ---- list_cloud_termbases ----

    private AssistantTool ListTermbases() => new()
    {
        Name = "list_cloud_termbases",
        Title = () => Strings.Asst_Tool_ListCloudTermbases,
        Description = "The termbases in a Trados Cloud account: id, name, language codes, folder, and open_as (its id in list_termbases) when it is open in vocabula, with unsaved changes. Also gives the accounts set up, by name.",
        Schema = Schema.Object(("account", AccountArg, false)),
        Group = ToolGroups.Cloud,
        Run = (args, cancel) => Guard(async () =>
        {
            var (account, problem) = FindAccount(args);
            if (account is null) return Error(problem!);
            var list = await host.ServiceFor(account).ListTermbasesAsync(cancel);
            var items = list.OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase).Select(t =>
            {
                var item = new JsonObject
                {
                    ["id"] = t.Id,
                    ["name"] = t.Name,
                    ["languages"] = new JsonArray(t.Languages.Select(l => (JsonNode)l.Code).ToArray()),
                    ["folder"] = t.FolderName == t.FolderId ? "root" : t.FolderName,
                };
                foreach (var (k, v) in OpenState(account.Id, t)) item[k] = v?.DeepClone();
                return (JsonNode)item;
            }).ToArray();
            return new ToolOutcome(Json(new JsonObject
            {
                ["account"] = Name(account),
                ["accounts"] = new JsonArray(host.CloudAccounts.Select(a => (JsonNode)Name(a)).ToArray()),
                ["termbases"] = new JsonArray(items),
            }), Summary: string.Format(CultureInfo.CurrentCulture, Strings.Asst_CloudTermbasesFound, items.Length, AssistantText.Data(Name(account))));
        }),
    };

    // ---- get_cloud_termbase ----

    private AssistantTool GetTermbase() => new()
    {
        Name = "get_cloud_termbase",
        Title = () => Strings.Asst_Tool_GetCloudTermbase,
        Description = "One Trados Cloud termbase: its languages (code and name), fields (level entry, language or term; type text, picklist, boolean, date or double; picklist values; whether repeated), entry count, folder, description, and open_as when it is open in vocabula.",
        Schema = Schema.Object(("termbase", CloudTermbaseArg, true), ("account", AccountArg, false)),
        Group = ToolGroups.Cloud,
        Run = (args, cancel) => Guard(async () =>
        {
            var (account, problem) = FindAccount(args);
            if (account is null) return Error(problem!);
            var service = host.ServiceFor(account);
            var (found, missing) = await FindTermbase(service, args.Str("termbase"), cancel);
            if (found is null) return Error(missing!);
            var t = await service.GetTermbaseAsync(found.Id, cancel);
            var json = new JsonObject
            {
                ["id"] = t.Id,
                ["name"] = t.Name,
                ["description"] = t.Description,
                ["folder"] = t.FolderName == t.FolderId ? "root" : t.FolderName,
                ["entries"] = await service.CountEntriesAsync(t.Id, cancel),
                ["languages"] = new JsonArray(t.Languages.Select(l => (JsonNode)new JsonObject { ["code"] = l.Code, ["name"] = l.EnglishName }).ToArray()),
                ["fields"] = new JsonArray(t.Fields.Select(f =>
                {
                    var field = new JsonObject { ["name"] = f.Name, ["level"] = f.Level, ["type"] = f.DataType, ["repeats"] = f.AllowMultiple };
                    if (f.Picklist.Count > 0) field["values"] = new JsonArray(f.Picklist.Select(v => (JsonNode)v).ToArray());
                    return (JsonNode)field;
                }).ToArray()),
            };
            foreach (var (k, v) in OpenState(account.Id, t)) json[k] = v?.DeepClone();
            return new ToolOutcome(Json(json), Summary: AssistantText.Data(t.Name));
        }),
    };

    // ---- search_cloud_termbase ----

    private AssistantTool Search() => new()
    {
        Name = "search_cloud_termbase",
        Title = () => Strings.Asst_Tool_SearchCloudTermbase,
        Description = $"Search a Trados Cloud termbase with Trados Cloud's own search, without opening it: terms in one language matching text (normal, linguistic or fuzzy), optionally only those translated into target_language. Gives up to {MaxHits} terms, with the terms of the first {MaxEntries} entries in every language. To read whole entries or change them, open the termbase with open_cloud_termbase.",
        Schema = Schema.Object(
            ("termbase", CloudTermbaseArg, true),
            ("text", Schema.String("What to look for, at most 100 characters"), true),
            ("language", Schema.String("Language code or name of the terms searched, as get_cloud_termbase lists them"), true),
            ("target_language", Schema.String(null), false),
            ("search_type", Schema.String(null, "normal", "linguistic", "fuzzy"), false),
            ("account", AccountArg, false)),
        Group = ToolGroups.Cloud,
        Run = (args, cancel) => Guard(async () =>
        {
            var (account, problem) = FindAccount(args);
            if (account is null) return Error(problem!);
            var service = host.ServiceFor(account);
            var (found, missing) = await FindTermbase(service, args.Str("termbase"), cancel);
            if (found is null) return Error(missing!);
            string? Code(string? given) => given is null ? null
                : found.Languages.FirstOrDefault(l => string.Equals(l.Code, given, StringComparison.OrdinalIgnoreCase) || string.Equals(l.EnglishName, given, StringComparison.CurrentCultureIgnoreCase))?.Code
                  ?? found.Languages.FirstOrDefault(l => l.Code.Split('-')[0].Equals(given, StringComparison.OrdinalIgnoreCase) || l.EnglishName.StartsWith(given, StringComparison.CurrentCultureIgnoreCase))?.Code;
            var language = Code(args.Str("language"));
            if (language is null) return Error($"{found.Name} has no language {args.Str("language")}. Its languages: {string.Join(", ", found.Languages.Select(l => $"{l.EnglishName} ({l.Code})"))}.");
            var target = args.Str("target_language") is { } t ? Code(t) : null;
            if (args.Str("target_language") is { } wanted && target is null) return Error($"{found.Name} has no language {wanted}.");
            var type = args.Str("search_type") is "linguistic" or "fuzzy" ? args.Str("search_type")! : "normal";
            var text = args.Str("text") ?? "";
            var hits = await service.SearchTermsAsync(found.Id, language, text, type, target, MaxHits, cancel);
            var entries = new JsonArray();
            foreach (var entryId in hits.Select(h => h.EntryId).Distinct().Take(MaxEntries))
            {
                if (await service.GetEntryAsync(found.Id, entryId, cancel) is not { } entry) continue;
                var byLanguage = new JsonObject();
                foreach (var l in entry["languages"]?.AsArray() ?? [])
                {
                    var code = l?["language"]?["languageCode"]?.GetValue<string>() ?? "";
                    if (code.Length == 0 || byLanguage.ContainsKey(code)) continue;
                    byLanguage[code] = new JsonArray((l?["terms"]?.AsArray() ?? []).Select(t => (JsonNode)(t?["text"]?.GetValue<string>() ?? "")).ToArray());
                }
                entries.Add(new JsonObject { ["entry_id"] = entryId, ["terms"] = byLanguage });
            }
            return new ToolOutcome(Json(new JsonObject
            {
                ["hits"] = new JsonArray(hits.Select(h => (JsonNode)new JsonObject { ["term"] = h.Text, ["entry_id"] = h.EntryId }).ToArray()),
                ["entries"] = entries,
            }), Summary: string.Format(CultureInfo.CurrentCulture, Strings.Asst_CloudHits, hits.Count, AssistantText.Data(found.Name)));
        }),
    };

    // ---- open_cloud_termbase ----

    private AssistantTool Open() => new()
    {
        Name = "open_cloud_termbase",
        Title = () => Strings.Asst_Tool_OpenCloudTermbase,
        Description = "Open a Trados Cloud termbase in vocabula as a working copy, shown in the Termbases workspace. Then read, search and change it with the termbase tools by the id this gives (as list_termbases lists it). Changes stay in the copy until save_to_cloud. A copy kept from before is opened as it is; refresh_from_cloud brings in changes made in Trados Cloud.",
        Schema = Schema.Object(("termbase", CloudTermbaseArg, true), ("account", AccountArg, false)),
        Group = ToolGroups.Cloud,
        Check = _ => Busy(),
        Run = (args, cancel) => Guard(async () =>
        {
            if (Busy() is { } busy) return busy;
            var (account, problem) = FindAccount(args);
            if (account is null) return Error(problem!);
            var (found, missing) = await FindTermbase(host.ServiceFor(account), args.Str("termbase"), cancel);
            if (found is null) return Error(missing!);
            var copy = await host.OpenCloudAsync(account, found.Id, cancel);
            return new ToolOutcome(Json(new JsonObject
            {
                ["id"] = copy.Id,
                ["name"] = copy.Name,
                ["entries"] = copy.Termbase.EntryCount,
                ["note"] = "Use the termbase tools with this id. Changes stay in vocabula until save_to_cloud, which the person approves.",
            }), Summary: string.Format(CultureInfo.CurrentCulture, Strings.Asst_CloudOpened, AssistantText.Data(copy.Name), copy.Termbase.EntryCount));
        }),
    };

    // ---- save_to_cloud ----

    private AssistantTool Save() => new()
    {
        Name = "save_to_cloud",
        Title = () => Strings.Asst_Tool_SaveToCloud,
        Description = "Send an open Trados Cloud termbase's unsaved changes (entries added, changed and deleted in vocabula) to Trados Cloud. Entries someone changed or deleted in Trados Cloud since are held back and listed by entry number; call again with overwrite true only if the person wants theirs written over them. Entries Trados Cloud refuses (a duplicate term, say) are listed with its reason and stay unsaved; the rest are still sent. Can't be reverted; always asks the person.",
        Schema = Schema.Object(("termbase", CopyArg, false), ("overwrite", Schema.Boolean("Write over entries changed or deleted in Trados Cloud since they were read"), false)),
        Changes = true,
        AlwaysAsks = true,
        Group = ToolGroups.Cloud,
        Check = args => Busy() ?? SaveProblem(args),
        Describe = args =>
        {
            var (copy, _) = FindCopy(args);
            var (a, c, d) = host.PendingChanges(copy!);
            var text = string.Format(CultureInfo.CurrentCulture, Strings.Asst_Desc_SaveToCloud, AssistantText.Data(copy!.Name), a, c, d);
            return args.Bool("overwrite", false) ? text + " " + Strings.Asst_Desc_SaveToCloudOverwrite : text;
        },
        Run = (args, cancel) => Guard(async () =>
        {
            if ((Busy() ?? SaveProblem(args)) is { } problem) return problem;
            var (copy, _) = FindCopy(args);
            var result = await host.SaveToCloudAsync(copy!, args.Bool("overwrite", false), cancel);
            var line = string.Format(CultureInfo.CurrentCulture, Strings.Asst_Chg_SavedToCloud, AssistantText.Data(copy!.Name), result.Added, result.Changed, result.Deleted);
            if (result.Refused.Count > 0) line += " " + string.Format(CultureInfo.CurrentCulture, Strings.Asst_Chg_SavedToCloudRefused, result.Refused.Count);
            var json = new JsonObject { ["added"] = result.Added, ["changed"] = result.Changed, ["deleted"] = result.Deleted };
            if (result.Conflicts.Count > 0) json["changed_in_cloud_since"] = new JsonArray(result.Conflicts.Select(i => (JsonNode)i).ToArray());
            if (result.GoneInCloud.Count > 0) json["deleted_in_cloud_since"] = new JsonArray(result.GoneInCloud.Select(i => (JsonNode)i).ToArray());
            if (result.Conflicts.Count + result.GoneInCloud.Count > 0) json["held_back"] = "These entries were not sent. Tell the person; save again with overwrite true only if they want theirs written over Trados Cloud's.";
            if (result.LeftOutValues > 0) json["left_out_values"] = result.LeftOutValues;
            if (result.Refused.Count > 0)
            {
                json["refused"] = new JsonArray(result.Refused.Select(r => (JsonNode)new JsonObject
                {
                    ["entry"] = r.EntryId,
                    ["status"] = r.Failure.Status,
                    ["reason"] = r.Failure.Values.Length > 1 ? Convert.ToString(r.Failure.Values[1], CultureInfo.InvariantCulture) : r.Failure.ToString(),
                }).ToArray());
                json["refused_note"] = "Trados Cloud refused these entries; they were not sent and stay unsaved. Tell the person which and why; they need correcting before saving again.";
            }
            return new ToolOutcome(Json(json), Summary: line) { Changed = line };
        }),
    };

    private ToolOutcome? SaveProblem(JsonObject args)
    {
        var (copy, problem) = FindCopy(args);
        if (copy is null) return Error(problem!);
        if (copy.Termbase.ReadOnly) return Error($"{copy.Name} is open read-only.");
        var (a, c, d) = host.PendingChanges(copy);
        return a + c + d == 0 ? Error($"{copy.Name} has no changes to save.") : null;
    }

    // ---- refresh_from_cloud ----

    private AssistantTool Refresh() => new()
    {
        Name = "refresh_from_cloud",
        Title = () => Strings.Asst_Tool_RefreshFromCloud,
        Description = "Bring changes made in Trados Cloud into an open Trados Cloud termbase: entries added, changed and deleted there. An entry changed both in vocabula and in Trados Cloud stays as it is in vocabula and is listed.",
        Schema = Schema.Object(("termbase", CopyArg, false)),
        Changes = true,
        Group = ToolGroups.Cloud,
        Check = args => Busy() ?? (FindCopy(args) is (null, { } p) ? Error(p) : null),
        Describe = args => string.Format(CultureInfo.CurrentCulture, Strings.Asst_Desc_RefreshFromCloud, AssistantText.Data(FindCopy(args).Copy?.Name)),
        Run = (args, cancel) => Guard(async () =>
        {
            if (Busy() is { } busy) return busy;
            var (copy, problem) = FindCopy(args);
            if (copy is null) return Error(problem!);
            var result = await host.RefreshFromCloudAsync(copy, cancel);
            terms.AfterWrite(copy);
            var line = string.Format(CultureInfo.CurrentCulture, Strings.Asst_Chg_RefreshedFromCloud, AssistantText.Data(copy.Name), result.Added, result.Updated, result.Deleted);
            var json = new JsonObject { ["added"] = result.Added, ["changed"] = result.Updated, ["deleted"] = result.Deleted };
            if (result.Conflicts.Count > 0) json["changed_on_both_sides"] = new JsonArray(result.Conflicts.Select(i => (JsonNode)i).ToArray());
            return new ToolOutcome(Json(json), Summary: line) { Changed = line };
        }),
    };

    // ---- upload_to_cloud ----

    private AssistantTool Upload() => new()
    {
        Name = "upload_to_cloud",
        Title = () => Strings.Asst_Tool_UploadToCloud,
        Description = "Upload an open termbase (not a Trados Cloud one) as a new termbase in a Trados Cloud account, with its languages, fields and entries. name defaults to the termbase's name; folder is a folder name in the account (left out: the account's own folder). Fields inside fields become fields of their own; multimedia fields and links are left out. Always asks the person.",
        Schema = Schema.Object(
            ("termbase", Schema.String("Termbase id from list_termbases"), true),
            ("name", Schema.String(null), false),
            ("folder", Schema.String(null), false),
            ("account", AccountArg, false)),
        Changes = true,
        AlwaysAsks = true,
        Group = ToolGroups.Cloud,
        Check = args => Busy() ?? UploadProblem(args).Problem,
        Describe = args =>
        {
            var (t, account, _) = UploadProblem(args);
            var upload = CloudMapping.ForUpload(t!.Termbase.Definition);
            var text = string.Format(CultureInfo.CurrentCulture, Strings.Asst_Desc_UploadToCloud, AssistantText.Data(t.Name),
                AssistantText.Data(args.Str("name") ?? t.Name), AssistantText.Data(Name(account!)), t.Termbase.EntryCount);
            if (upload.Flattened.Count + upload.LeftOut.Count + upload.UnknownLanguages.Count > 0) text += " " + Strings.Asst_Desc_UploadToCloudLoses;
            return text;
        },
        Run = (args, cancel) => Guard(async () =>
        {
            if (Busy() is { } busy) return busy;
            var (t, account, problem) = UploadProblem(args);
            if (problem is not null) return problem;
            var service = host.ServiceFor(account!);
            var (folders, home) = await service.ListFoldersAsync(cancel);
            var folder = home;
            if (args.Str("folder") is { } wanted)
            {
                var match = folders.FirstOrDefault(f => string.Equals(f.Name, wanted, StringComparison.CurrentCultureIgnoreCase) || string.Equals(f.Path, wanted, StringComparison.CurrentCultureIgnoreCase));
                if (match is null) return Error($"There is no folder {wanted}. The folders: {string.Join(", ", folders.Where(f => !f.IsRoot).Select(f => f.Path))}.");
                folder = match.Id;
            }
            var plan = await CloudTransfers.PrepareUploadAsync(t!.Termbase, null, cancel);
            var made = await CloudTransfers.UploadAsync(service, plan, args.Str("name") ?? t.Name, t.Termbase.Definition.Description, t.Termbase.Definition.Copyright, folder, null, cancel);
            host.Uploaded(account!, made);
            var line = string.Format(CultureInfo.CurrentCulture, Strings.Asst_Chg_UploadedToCloud, AssistantText.Data(made.Name), made.Entries ?? 0, AssistantText.Data(Name(account!)));
            var json = new JsonObject { ["id"] = made.Id, ["name"] = made.Name, ["entries_in_cloud"] = made.Entries ?? 0, ["entries_sent"] = plan.Counts.Entries };
            if (plan.Upload.Flattened.Count > 0) json["fields_made_flat"] = new JsonArray(plan.Upload.Flattened.Select(f => (JsonNode)f.Name).Distinct().ToArray());
            if (plan.Upload.LeftOut.Count > 0) json["fields_left_out"] = new JsonArray(plan.Upload.LeftOut.Select(f => (JsonNode)f).ToArray());
            if (plan.Counts.LinksLeftOut > 0) json["links_left_out"] = plan.Counts.LinksLeftOut;
            if (plan.Upload.UnknownLanguages.Count > 0) json["languages_left_out"] = new JsonArray(plan.Upload.UnknownLanguages.Select(l => (JsonNode)l.Name).ToArray());
            return new ToolOutcome(Json(json), Summary: line) { Changed = line };
        }),
    };

    private (HostTermbase? Termbase, CloudAccount? Account, ToolOutcome? Problem) UploadProblem(JsonObject args)
    {
        var (account, accountProblem) = FindAccount(args);
        if (account is null) return (null, null, Error(accountProblem!));
        var given = args.Str("termbase");
        var t = terms.Termbases.FirstOrDefault(x => string.Equals(x.Id, given, StringComparison.OrdinalIgnoreCase))
            ?? terms.Termbases.SingleOrDefaultOrNull(x => string.Equals(x.Name, given, StringComparison.CurrentCultureIgnoreCase));
        if (t is null) return (null, account, Error($"There is no open termbase {given}. Use list_termbases."));
        if (host.CloudOf(t) is not null) return (t, account, Error($"{t.Name} is a Trados Cloud termbase already: save its changes with save_to_cloud."));
        if (CloudMapping.ForUpload(t.Termbase.Definition).Languages.Count == 0) return (t, account, Error($"None of {t.Name}'s languages can be given to Trados Cloud."));
        return (t, account, null);
    }
}
