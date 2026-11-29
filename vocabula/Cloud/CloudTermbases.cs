using System.Net.Http;
using System.Text.Json.Nodes;

namespace Vocabula.Cloud;

/// <summary>A language of a cloud termbase or template: its code as the service keeps it (en-GB, fr) and English name.</summary>
public sealed record CloudLanguage(string Code, string EnglishName);

/// <summary>
/// A descriptive field of a cloud termbase or template.  <see cref="Level"/> is entry, language or term;
/// <see cref="DataType"/> is text, picklist, boolean, date or double.  Values are flat: no field holds fields.
/// </summary>
public sealed record CloudField(string Id, string Name, string Level, string DataType, IReadOnlyList<string> Picklist,
    bool AllowMultiple, bool IsMandatory, bool AllowCustomValues = false);

/// <summary>
/// A termbase in Trados Cloud with its structure; <see cref="Entries"/> is null until counted.  The list of termbases
/// gives languages but never fields, whatever is asked: <see cref="FieldsRead"/> is false until the termbase is read on
/// its own (<see cref="CloudTermbaseService.GetTermbaseAsync"/>).
/// </summary>
public sealed record CloudTermbase(string Id, string Name, string Description, string Copyright, string FolderId, string FolderName,
    IReadOnlyList<CloudLanguage> Languages, IReadOnlyList<CloudField> Fields)
{
    public int? Entries { get; init; }
    public bool FieldsRead { get; init; } = true;
}

/// <summary>A termbase template: system (the service's own) or userDefined.</summary>
public sealed record CloudTemplate(string Id, string Name, string Description, string Type, IReadOnlyList<CloudLanguage> Languages, IReadOnlyList<CloudField> Fields)
{
    public bool IsSystem => Type == "system";
}

/// <summary>
/// A folder (location) of the account: where termbases and templates are kept.  <see cref="Path"/> is the folders above
/// it from the top, the root left out, and its own name last; the root folder is named with the account ID, so the
/// interface names it instead (<see cref="IsRoot"/>).
/// </summary>
public sealed record CloudFolder(string Id, string Name, string Path, bool IsRoot);

/// <summary>A languages-and-fields structure, as an .xdt converts to or a new termbase or template is made with.</summary>
public sealed record CloudStructure(IReadOnlyList<CloudLanguage> Languages, IReadOnlyList<CloudField> Fields);

/// <summary>What an export or import job is: its file format, and what an import does with an entry already there.</summary>
public enum CloudFileFormat { Xml, Tbx }

public enum CloudDuplicates { Overwrite, Ignore, Merge }

/// <summary>
/// The termbase calls of the Trados Cloud Public API (TDD 13.2; their answers are in Docs/Research/Trados_Cloud_API.md):
/// termbases with their structure, entry counts, templates, folders, the export and import jobs, converting an .xdt and
/// making termbases and templates.  No WPF and no interface text.
/// </summary>
public sealed class CloudTermbaseService(TradosCloudClient client)
{
    /// <summary>How often a job is asked about, and how long it may take before vocabula gives up on it.</summary>
    public static TimeSpan PollEvery { get; set; } = TimeSpan.FromSeconds(1);
    public static readonly TimeSpan LongestJob = TimeSpan.FromMinutes(30);

    private const string FieldParts = "fields.id,fields.name,fields.level,fields.dataType,fields.pickListValues,fields.allowCustomValues,fields.allowMultiple,fields.isMandatory";
    private static readonly string TermbaseParts = "id,name,description,copyright,location,termbaseStructure.languages,"
        + string.Join(',', FieldParts.Split(',').Select(p => "termbaseStructure." + p));

    public TradosCloudClient Client { get; } = client;

    private static string E(string value) => Uri.EscapeDataString(value);

    // ---- Termbases ----

    /// <summary>
    /// Every termbase the service user can see, a hundred a request, with its languages.  The list doesn't give fields;
    /// each comes back with <see cref="CloudTermbase.FieldsRead"/> false.
    /// </summary>
    public async Task<IReadOnlyList<CloudTermbase>> ListTermbasesAsync(CancellationToken cancel)
    {
        var all = new List<CloudTermbase>();
        await foreach (var item in PagesAsync("termbases?fields=id,name,description,copyright,location,termbaseStructure.languages", cancel))
            all.Add(ReadTermbase(item) with { FieldsRead = false });
        return all;
    }

    public async Task<CloudTermbase> GetTermbaseAsync(string id, CancellationToken cancel) =>
        ReadTermbase(await Client.GetAsync($"termbases/{E(id)}?fields={TermbaseParts}", cancel));

    /// <summary>How many entries a termbase has: the termbase itself doesn't say, a list of one does.</summary>
    public async Task<int> CountEntriesAsync(string id, CancellationToken cancel) =>
        TradosCloudClient.Count(await Client.GetAsync($"termbases/{E(id)}/entries?top=1&fields=id", cancel));

    /// <summary>Makes a termbase with the structure given, in the folder given, and returns it as the service made it.</summary>
    public async Task<CloudTermbase> CreateTermbaseAsync(string name, string description, string copyright, string folderId, CloudStructure structure, CancellationToken cancel)
    {
        var body = new JsonObject
        {
            ["name"] = name,
            ["description"] = description,
            ["copyright"] = copyright,
            ["location"] = folderId,
            ["termbaseStructure"] = new JsonObject
            {
                ["languages"] = new JsonArray(structure.Languages.Select(l => (JsonNode)new JsonObject { ["languageCode"] = l.Code }).ToArray()),
                ["fields"] = FieldsJson(structure.Fields),
            },
        };
        return ReadTermbase(await Client.SendJsonAsync(HttpMethod.Post, $"termbases?fields={TermbaseParts}", body, cancel));
    }

    private static JsonArray FieldsJson(IEnumerable<CloudField> fields) => new(fields.Select(f =>
    {
        var json = new JsonObject
        {
            ["name"] = f.Name,
            ["level"] = f.Level,
            ["dataType"] = f.DataType,
            ["allowCustomValues"] = f.AllowCustomValues,
            ["allowMultiple"] = f.AllowMultiple,
            ["isMandatory"] = f.IsMandatory,
        };
        if (f.DataType == "picklist") json["pickListValues"] = new JsonArray(f.Picklist.Select(v => (JsonNode)JsonValue.Create(v)!).ToArray());
        return (JsonNode)json;
    }).ToArray());

    // ---- Entries (a working copy, TDD 13.3) ----

    /// <summary>Every part of an entry the copy needs: ids, history at entry level, values, languages and terms.</summary>
    public const string EntryParts = "id,humanReadableId,createdAt,createdBy,lastModifiedAt,lastModifiedBy,termbaseFieldValues,languages,"
        + "languages.termbaseFieldValues,languages.terms,languages.terms.id,languages.terms.text,languages.terms.systemStatus,languages.terms.termbaseFieldValues";

    /// <summary>Every entry of a termbase, whole, a hundred a request.</summary>
    public IAsyncEnumerable<JsonNode> ListEntriesAsync(string termbaseId, CancellationToken cancel) =>
        PagesAsync($"termbases/{E(termbaseId)}/entries?fields={EntryParts}", cancel);

    /// <summary>One entry, whole, or null when it is no longer there.</summary>
    public async Task<JsonNode?> GetEntryAsync(string termbaseId, string entryId, CancellationToken cancel)
    {
        try
        {
            return await Client.GetAsync($"termbases/{E(termbaseId)}/entries/{E(entryId)}?fields={EntryParts}", cancel);
        }
        catch (CloudException ex) when (ex.Failure.Problem == CloudProblem.NotFound)
        {
            return null;
        }
    }

    /// <summary>
    /// The cloud's own term search in one language (at most 100 characters): normal, linguistic or fuzzy, optionally
    /// only terms with a translation in <paramref name="target"/>.  Hits are terms with their entry's id.
    /// </summary>
    public async Task<IReadOnlyList<(string EntryId, string Text)>> SearchTermsAsync(string termbaseId, string language, string text, string type, string? target, int top, CancellationToken cancel)
    {
        var query = $"termbases/{E(termbaseId)}/terms/{E(language)}?search={E(text.Length > 100 ? text[..100] : text)}&searchType={E(type)}&top={Math.Clamp(top, 1, 100)}";
        if (target is { Length: > 0 }) query += $"&targetLanguageCode={E(target)}";
        var list = await Client.GetAsync(query, cancel);
        return (list?["items"] as JsonArray)?.Select(i => (Text(i?["entryId"]), Text(i?["text"]))).Where(h => h.Item1.Length > 0).ToList() ?? [];
    }

    /// <summary>Makes an entry and returns its id.</summary>
    public async Task<string> CreateEntryAsync(string termbaseId, JsonObject entry, CancellationToken cancel) =>
        Text((await Client.SendJsonAsync(HttpMethod.Post, $"termbases/{E(termbaseId)}/entries", entry, cancel))?["id"]);

    /// <summary>Replaces an entry: languages it has keep their ids, anything left out is deleted.</summary>
    public Task UpdateEntryAsync(string termbaseId, string entryId, JsonObject entry, CancellationToken cancel) =>
        Client.SendJsonAsync(HttpMethod.Put, $"termbases/{E(termbaseId)}/entries/{E(entryId)}", entry, cancel);

    /// <summary>Deletes an entry; one already gone is no problem.</summary>
    public async Task DeleteEntryAsync(string termbaseId, string entryId, CancellationToken cancel)
    {
        try
        {
            await Client.SendJsonAsync(HttpMethod.Delete, $"termbases/{E(termbaseId)}/entries/{E(entryId)}", null, cancel);
        }
        catch (CloudException ex) when (ex.Failure.Problem == CloudProblem.NotFound)
        {
        }
    }

    // ---- Templates and folders ----

    public async Task<IReadOnlyList<CloudTemplate>> ListTemplatesAsync(CancellationToken cancel)
    {
        var all = new List<CloudTemplate>();
        await foreach (var item in PagesAsync($"termbase-templates?fields=id,name,description,type,languages,{FieldParts}", cancel))
            all.Add(new CloudTemplate(Text(item["id"]), Text(item["name"]), Text(item["description"]), Text(item["type"]), Languages(item["languages"]), Fields(item["fields"])));
        return all;
    }

    /// <summary>The structure an .xdt (a MultiTerm termbase definition) converts to; nothing is saved.</summary>
    public async Task<CloudStructure> ConvertXdtAsync(string path, CancellationToken cancel)
    {
        var json = await Client.UploadAsync($"termbase-templates/convert-xdt?fields=languages.languageCode,{FieldParts}", null, path, cancel);
        return new CloudStructure(Languages(json?["languages"]), Fields(json?["fields"]));
    }

    public async Task<CloudTemplate> CreateTemplateAsync(string name, string description, string folderId, CloudStructure structure, CancellationToken cancel)
    {
        var body = new JsonObject
        {
            ["name"] = name,
            ["description"] = description,
            ["location"] = folderId,
            ["languages"] = new JsonArray(structure.Languages.Select(l => (JsonNode)new JsonObject { ["languageCode"] = l.Code }).ToArray()),
            ["fields"] = FieldsJson(structure.Fields),
        };
        var item = await Client.SendJsonAsync(HttpMethod.Post, $"termbase-templates?fields=id,name,description,type,languages,{FieldParts}", body, cancel);
        return new CloudTemplate(Text(item?["id"]), Text(item?["name"]), Text(item?["description"]), Text(item?["type"]), Languages(item?["languages"]), Fields(item?["fields"]));
    }

    /// <summary>The account's folders, and which is the service user's own (where new things go unless chosen).</summary>
    public async Task<(IReadOnlyList<CloudFolder> Folders, string Home)> ListFoldersAsync(CancellationToken cancel)
    {
        var folders = new List<CloudFolder>();
        await foreach (var item in PagesAsync("folders?fields=id,name,path", cancel))
            folders.Add(ReadFolder(item));
        var me = await Client.GetAsync("users/me?fields=location", cancel);
        var home = Text(me?["location"]?["id"]);
        if (home.Length > 0 && folders.All(f => f.Id != home))
            folders.Insert(0, new CloudFolder(home, Text(me?["location"]?["name"]), Text(me?["location"]?["name"]), false));
        return (folders.OrderBy(f => !f.IsRoot).ThenBy(f => f.Path, StringComparer.CurrentCultureIgnoreCase).ToList(), home);
    }

    /// <summary>
    /// A folder from the list: <c>path</c> holds the folders above it, the nearest first and the root (no parent) last.
    /// </summary>
    public static CloudFolder ReadFolder(JsonNode item)
    {
        var above = (item["path"] as JsonArray)?.Where(p => p?["hasParent"] is JsonValue v && v.TryGetValue<bool>(out var has) && has)
            .Select(p => Text(p?["name"])).Reverse().ToList() ?? [];
        var name = Text(item["name"]);
        var isRoot = item["path"] is JsonArray { Count: 0 };
        return new CloudFolder(Text(item["id"]), name, string.Join(" › ", above.Append(name)), isRoot);
    }

    // ---- Jobs ----

    /// <summary>
    /// Exports a termbase into <paramref name="path"/> (overwritten when the job is done): starts the job, asks about it
    /// until it is done, and downloads it at once, as a finished job doesn't last.  <paramref name="progress"/> gets the
    /// job's status as the service words it (queued, processing).
    /// </summary>
    public async Task ExportAsync(string termbaseId, CloudFileFormat format, string path, IProgress<string>? progress, CancellationToken cancel)
    {
        var body = new JsonObject { ["format"] = format == CloudFileFormat.Tbx ? "tbx" : "xml", ["properties"] = new JsonObject { ["downloadCompressed"] = false } };
        var job = await Client.SendJsonAsync(HttpMethod.Post, $"termbases/{E(termbaseId)}/exports", body, cancel);
        var jobPath = $"termbases/{E(termbaseId)}/exports/{E(Text(job?["id"]))}";
        await WaitAsync(jobPath, Text(job?["status"]), progress, cancel);
        var folder = Path.GetDirectoryName(Path.GetFullPath(path))!;
        var (temp, _) = await Client.DownloadAsync(jobPath + "/download", folder, Path.GetFileName(path), cancel);
        File.Move(temp, path, overwrite: true);
    }

    /// <summary>
    /// Imports a MultiTerm XML or TBX file into a termbase and waits until the job is done.  The service reports nothing
    /// more than that: what it left out is for the caller to check before and count after.
    /// </summary>
    public async Task ImportAsync(string termbaseId, string file, CloudDuplicates duplicates, IProgress<string>? progress, CancellationToken cancel)
    {
        var strategy = duplicates switch { CloudDuplicates.Ignore => "ignore", CloudDuplicates.Merge => "merge", _ => "overwrite" };
        var job = await Client.UploadAsync($"termbases/{E(termbaseId)}/imports?strictImport=false&duplicateEntriesStrategy={strategy}", null, file, cancel);
        await WaitAsync($"termbases/{E(termbaseId)}/imports/{E(Text(job?["id"]))}", Text(job?["status"]), progress, cancel);
    }

    /// <summary>Asks about a job until it is done; a status other than queued, processing and done is a failure.</summary>
    private async Task WaitAsync(string jobPath, string status, IProgress<string>? progress, CancellationToken cancel)
    {
        var until = DateTime.UtcNow + LongestJob;
        while (true)
        {
            progress?.Report(status);
            switch (status)
            {
                case "done":
                    return;
                case "queued" or "processing" or "":
                    break;
                default:
                    throw new CloudException(new CloudFailure(CloudProblem.JobFailed, status));
            }
            if (DateTime.UtcNow > until) throw new CloudException(new CloudFailure(CloudProblem.JobTooLong, (int)LongestJob.TotalMinutes));
            await Task.Delay(PollEvery, cancel);
            var job = await Client.GetAsync(jobPath, cancel);
            status = Text(job?["status"]);
            if (Text(job?["errorMessage"]) is { Length: > 0 } error && status != "done")
                throw new CloudException(new CloudFailure(CloudProblem.JobFailed, $"{status}: {error}"));
        }
    }

    // ---- Reading answers ----

    /// <summary>The items of every page of a list, a hundred at a time, until the service has given them all.</summary>
    private async IAsyncEnumerable<JsonNode> PagesAsync(string path, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancel)
    {
        const int page = 100;
        for (var skip = 0; ; skip += page)
        {
            var list = await Client.GetAsync($"{path}{(path.Contains('?') ? '&' : '?')}top={page}&skip={skip}", cancel);
            var items = (list?["items"] as JsonArray)?.Where(i => i is not null).Select(i => i!).ToList() ?? [];
            foreach (var item in items) yield return item;
            if (items.Count < page || skip + items.Count >= TradosCloudClient.Count(list)) yield break;
        }
    }

    public static CloudTermbase ReadTermbase(JsonNode? item) => new(
        Text(item?["id"]), Text(item?["name"]), Text(item?["description"]), Text(item?["copyright"]),
        Text(item?["location"]?["id"]), Text(item?["location"]?["name"]),
        Languages(item?["termbaseStructure"]?["languages"]), Fields(item?["termbaseStructure"]?["fields"]));

    private static IReadOnlyList<CloudLanguage> Languages(JsonNode? list) =>
        (list as JsonArray)?.Select(l => new CloudLanguage(Text(l?["languageCode"]), Text(l?["englishName"]))).Where(l => l.Code.Length > 0).ToList() ?? [];

    private static IReadOnlyList<CloudField> Fields(JsonNode? list) =>
        (list as JsonArray)?.Select(f => new CloudField(Text(f?["id"]), Text(f?["name"]), Text(f?["level"]), Text(f?["dataType"]),
            (f?["pickListValues"] as JsonArray)?.Select(Text).Where(v => v.Length > 0).ToList() ?? [],
            Bool(f?["allowMultiple"]), Bool(f?["isMandatory"]), Bool(f?["allowCustomValues"]))).Where(f => f.Name.Length > 0).ToList() ?? [];

    private static string Text(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s.Trim() : "";

    private static bool Bool(JsonNode? node) => node is JsonValue v && v.TryGetValue<bool>(out var b) && b;
}
