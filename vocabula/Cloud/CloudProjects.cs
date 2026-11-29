using System.Text.Json;
using System.Text.Json.Nodes;
using Vocabula.Core;
using Vocabula.Terminology.Extraction;

namespace Vocabula.Cloud;

/// <summary>A Trados Cloud project: its status (created, inProgress, completed, archived…), when it was made, and its languages.</summary>
public sealed record CloudProject(string Id, string Name, string Status, DateTime? Created, string SourceLanguage, IReadOnlyList<string> TargetLanguages);

/// <summary>A project's target file: one file in one target language.</summary>
public sealed record CloudTargetFile(string Id, string Name, string SourceLanguage, string TargetLanguage);

/// <summary>A target file kept on this computer: the BCM of its newest bcm version, and which version that is.</summary>
public sealed record CloudProjectFile(string FileId, string Name, string TargetLanguage, string VersionId, string Path);

/// <summary>
/// A Trados Cloud project ready for term extraction (#72): its name and languages, and each target file's BCM on this
/// computer.  <see cref="Address"/> tells sources apart.
/// </summary>
public sealed record CloudProjectCopy(string AccountId, string ProjectId, string Name, string SourceLanguage, IReadOnlyList<string> TargetLanguages, IReadOnlyList<CloudProjectFile> Files)
{
    public const string Scheme = "trados-cloud-project:";

    public string Address => $"{Scheme}{AccountId}/{ProjectId}";

    /// <summary>
    /// The project's segments: with a target language, that language's files with their translations; with none, the
    /// first target language's files for their source text, as for a Studio project.  Each document is the file's name.
    /// </summary>
    public IEnumerable<SourceSegment> Segments(string? target)
    {
        var language = target is not null && TargetLanguages.Contains(target, StringComparer.OrdinalIgnoreCase)
            ? TargetLanguages.First(t => string.Equals(t, target, StringComparison.OrdinalIgnoreCase))
            : TargetLanguages.FirstOrDefault();
        foreach (var file in Files.Where(f => string.Equals(f.TargetLanguage, language, StringComparison.OrdinalIgnoreCase)))
            foreach (var segment in BcmReader.Read(file.Path, file.Name))
                yield return target is null ? segment with { Target = null } : segment;
    }
}

/// <summary>What a fetch did: files downloaded, and files kept from before because their version hadn't changed.</summary>
public sealed record CloudFetchResult(CloudProjectCopy Project, int Downloaded, int Reused);

/// <summary>
/// Trados Cloud projects as sources for term extraction (#72, TDD 13.5): the account's projects, their target files,
/// and each file's newest BCM version downloaded to %LocalAppData%\Vocabula\Cloud\Projects, kept by version so that
/// adding the project again downloads only what changed.  No WPF and no interface text.
/// </summary>
public static class CloudProjects
{
    public static string Root { get; set; } = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Vocabula", "Cloud", "Projects");

    private const string Manifest = "project.json";

    private static string E(string value) => Uri.EscapeDataString(value);

    private static string Text(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s.Trim() : "";

    /// <summary>Every project the service user can see, newest first.</summary>
    public static async Task<IReadOnlyList<CloudProject>> ListAsync(CloudTermbaseService service, CancellationToken cancel)
    {
        var all = new List<CloudProject>();
        const int page = 100;
        for (var skip = 0; ; skip += page)
        {
            var list = await service.Client.GetAsync($"projects?top={page}&skip={skip}&sort=-createdAt&fields=id,name,status,createdAt,languageDirections", cancel);
            var items = (list?["items"] as JsonArray)?.Where(i => i is not null).Select(i => i!).ToList() ?? [];
            all.AddRange(items.Select(Read));
            if (items.Count < page || skip + items.Count >= TradosCloudClient.Count(list)) break;
        }
        return all.OrderByDescending(p => p.Created ?? DateTime.MinValue).ToList();
    }

    public static CloudProject Read(JsonNode item)
    {
        var directions = (item["languageDirections"] as JsonArray)?.Where(d => d is not null).ToList() ?? [];
        var source = directions.Select(d => Text(d!["sourceLanguage"]?["languageCode"])).FirstOrDefault(c => c.Length > 0) ?? "";
        var targets = directions.Select(d => Text(d!["targetLanguage"]?["languageCode"])).Where(c => c.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        DateTime? created = DateTime.TryParse(Text(item["createdAt"]), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal, out var at) ? at : null;
        return new CloudProject(Text(item["id"]), Text(item["name"]), Text(item["status"]), created, source, targets);
    }

    /// <summary>A project's target files, a hundred a request.</summary>
    public static async Task<IReadOnlyList<CloudTargetFile>> TargetFilesAsync(CloudTermbaseService service, string projectId, CancellationToken cancel)
    {
        var files = new List<CloudTargetFile>();
        const int page = 100;
        for (var skip = 0; ; skip += page)
        {
            var list = await service.Client.GetAsync($"projects/{E(projectId)}/target-files?top={page}&skip={skip}&fields=id,name,languageDirection", cancel);
            var items = (list?["items"] as JsonArray)?.Where(i => i is not null).Select(i => i!).ToList() ?? [];
            files.AddRange(items.Select(i => new CloudTargetFile(Text(i["id"]), Text(i["name"]),
                Text(i["languageDirection"]?["sourceLanguage"]?["languageCode"]), Text(i["languageDirection"]?["targetLanguage"]?["languageCode"]))));
            if (items.Count < page || skip + items.Count >= TradosCloudClient.Count(list)) break;
        }
        return files;
    }

    /// <summary>
    /// A target file's newest version of type bcm, or null when it has none.  The file's latest version can be another
    /// type (a native file made from the translation), so the versions are read, not the latest one.
    /// </summary>
    public static async Task<string?> NewestBcmVersionAsync(CloudTermbaseService service, string projectId, string fileId, CancellationToken cancel)
    {
        var list = await service.Client.GetAsync($"projects/{E(projectId)}/target-files/{E(fileId)}/versions", cancel);
        return (list?["items"] as JsonArray)?.Where(v => Text(v?["type"]) == "bcm")
            .OrderByDescending(v => v?["version"] is JsonValue n && n.TryGetValue<int>(out var number) ? number : 0)
            .Select(v => Text(v?["id"])).FirstOrDefault(id => id.Length > 0);
    }

    public static string FolderOf(string accountId, string projectId) =>
        System.IO.Path.Combine(Root, string.Concat($"{accountId}-{projectId}".Select(c => System.IO.Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)));

    /// <summary>
    /// Gets a project ready for extraction: its target files, and for each the BCM of its newest bcm version, downloaded
    /// unless this computer has that version already.  Older versions of a file are removed.  Files without a bcm version
    /// are passed over.  <paramref name="progress"/> gets the files done of the files to look at.
    /// </summary>
    public static async Task<CloudFetchResult> FetchAsync(CloudTermbaseService service, string accountId, CloudProject project,
        IProgress<(int Done, int Total)>? progress, CancellationToken cancel)
    {
        var folder = FolderOf(accountId, project.Id);
        Directory.CreateDirectory(folder);
        var kept = Load(folder);
        var files = await TargetFilesAsync(service, project.Id, cancel);
        var result = new List<CloudProjectFile>();
        int downloaded = 0, reused = 0, done = 0;
        foreach (var file in files)
        {
            cancel.ThrowIfCancellationRequested();
            progress?.Report((done++, files.Count));
            var version = await NewestBcmVersionAsync(service, project.Id, file.Id, cancel);
            if (version is null) continue;
            var name = $"{Safe(file.TargetLanguage)}-{Safe(file.Id)}-{Safe(version)}.bcm.json";
            var path = System.IO.Path.Combine(folder, name);
            if (!File.Exists(path))
            {
                var (temp, _) = await service.Client.DownloadAsync($"projects/{E(project.Id)}/target-files/{E(file.Id)}/versions/{E(version)}/download", folder, name, cancel);
                File.Move(temp, path, overwrite: true);
                downloaded++;
            }
            else
            {
                reused++;
            }
            result.Add(new CloudProjectFile(file.Id, file.Name, file.TargetLanguage, version, path));
        }
        progress?.Report((files.Count, files.Count));

        // Versions no longer the newest, and files no longer in the project, go.
        foreach (var old in kept.Where(k => result.All(r => r.Path != k.Path)))
            try { File.Delete(old.Path); } catch (IOException) { }
        var copy = new CloudProjectCopy(accountId, project.Id, project.Name, project.SourceLanguage,
            project.TargetLanguages.Where(t => result.Any(f => string.Equals(f.TargetLanguage, t, StringComparison.OrdinalIgnoreCase))).ToList(), result);
        Save(folder, result);
        Log.Info($"Trados Cloud project {project.Id} for extraction: {result.Count} files, {downloaded} downloaded, {reused} kept from before.");
        return new CloudFetchResult(copy, downloaded, reused);
    }

    private static string Safe(string text) => string.Concat(text.Select(c => System.IO.Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));

    private static List<CloudProjectFile> Load(string folder)
    {
        try
        {
            var file = System.IO.Path.Combine(folder, Manifest);
            return File.Exists(file) ? JsonSerializer.Deserialize<List<CloudProjectFile>>(File.ReadAllText(file)) ?? [] : [];
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static void Save(string folder, List<CloudProjectFile> files)
    {
        try
        {
            File.WriteAllText(System.IO.Path.Combine(folder, Manifest), JsonSerializer.Serialize(files));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn("A Trados Cloud project's file list could not be saved: " + ex.Message);
        }
    }
}
