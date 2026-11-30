using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Vocabula.Terminology.Extraction;

namespace Vocabula.Ai.Extraction;

/// <summary>What opening an extraction found: the termbase it used, and the sources it couldn't open or that changed.</summary>
public sealed record ProjectOpened(string? TermbasePath, IReadOnlyList<string> Missing, IReadOnlyList<string> Changed);

/// <summary>Why an extraction file can't be opened (#49); the interface words each.</summary>
public enum ProjectError
{
    /// <summary>Not an extraction file, or one that can't be read.</summary>
    Unreadable,
    /// <summary>Made by a later vocabula.</summary>
    Newer,
}

public sealed class ProjectException(ProjectError error, Exception? inner = null) : Exception(error.ToString(), inner)
{
    public ProjectError Error { get; } = error;
}

/// <summary>
/// An extraction kept in a file (#49): vocabula's own JSON, <c>.vextract</c>.  Around the library's segments,
/// candidates and pairings (<see cref="ExtractionFile"/>) it keeps the sources (with each file's size and date), the
/// languages, the termbase's path, the review (states, edits, merged rows, numbers) and what the AI model has cost.
/// An extraction not saved to a file of its own is kept in <see cref="AutosavePath"/>.  No WPF and no interface text.
/// </summary>
public static class ExtractionProject
{
    public const string Extension = ".vextract";
    private const int Version = 1;

    /// <summary>Where an extraction not saved to a file of its own is kept as it changes.</summary>
    public static string AutosavePath { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Vocabula", "Extract", "autosave" + Extension);

    /// <summary>
    /// The extraction as it stands, taken on the thread that owns the session; writing it can go elsewhere.
    /// <paramref name="termbasePath"/> is the termbase's file as the person opened it (an <c>.sdltb</c>, not its copy).
    /// </summary>
    public static JsonObject ToJson(ExtractionSession session, string? termbasePath)
    {
        // Every row, the merged ones after the list's, so each has a place the others can name.
        var rows = session.Rows.ToList();
        foreach (var row in session.Rows) rows.AddRange(row.Merged);
        var index = rows.Select((r, i) => (r, i)).ToDictionary(p => p.r, p => p.i);
        var reviews = new JsonArray();
        foreach (var row in rows)
        {
            var o = new JsonObject { ["number"] = row.Number };
            if (row.State != ReviewState.None) o["state"] = row.State.ToString();
            if (row.EditedTerm is not null) o["term"] = row.EditedTerm;
            if (row.EditedTarget is not null) o["target"] = row.EditedTarget;
            if (row.Merged.Count > 0) o["merged"] = new JsonArray(row.Merged.Select(m => (JsonNode)index[m]).ToArray());
            reviews.Add(o);
        }
        var (usage, cost) = session.SpentInAll;
        return new JsonObject
        {
            ["vocabula"] = "extraction",
            ["version"] = Version,
            ["sourceLanguage"] = session.SourceLanguage,
            ["targetLanguage"] = session.TargetLanguage,
            ["termbase"] = termbasePath,
            ["sources"] = new JsonArray(session.Sources.Select(s => (JsonNode)new JsonObject
            {
                ["path"] = s.Path,
                ["kind"] = s.Kind.ToString(),
                ["name"] = s.Name,
                ["stamp"] = s.Kind == SourceKind.CloudProject ? "" : ExtractionFile.Stamp(s.Path),
            }).ToArray()),
            ["listed"] = session.Rows.Count,
            ["rows"] = reviews,
            ["spent"] = new JsonObject
            {
                ["input"] = usage.Input, ["cacheRead"] = usage.CacheRead, ["cacheWrite"] = usage.CacheWrite, ["output"] = usage.Output,
                ["cost"] = cost,
            },
            ["data"] = ExtractionFile.Write(session.Segments, rows.Select(r => r.Candidate).ToList(), rows.Select(r => r.Pairing).ToList()),
        };
    }

    /// <summary>Writes an extraction to a file, by way of <c>.part</c> so a failed write leaves the last one whole.</summary>
    public static void Write(JsonObject json, string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var part = path + ".part";
        File.WriteAllText(part, json.ToJsonString(), new UTF8Encoding(false));
        File.Move(part, path, overwrite: true);
    }

    /// <summary>
    /// Opens an extraction into the session, replacing what it had: the sources that can still be opened (the others
    /// are reported missing), the languages, the segments as read, the candidates with their review, and what it had
    /// cost.  The session's file becomes <paramref name="path"/> unless it is the autosave.  The caller chooses the
    /// termbase from the path reported and then calls <see cref="ExtractionSession.Recompare"/>.
    /// </summary>
    public static ProjectOpened Open(ExtractionSession session, string path)
    {
        JsonObject json;
        try
        {
            json = JsonNode.Parse(File.ReadAllText(path)) as JsonObject ?? throw new ProjectException(ProjectError.Unreadable);
        }
        catch (JsonException ex)
        {
            throw new ProjectException(ProjectError.Unreadable, ex);
        }
        if (json["vocabula"]?.GetValue<string>() != "extraction") throw new ProjectException(ProjectError.Unreadable);
        if ((json["version"]?.GetValue<int>() ?? 0) > Version) throw new ProjectException(ProjectError.Newer);

        List<SourceSegment> segments;
        List<TermCandidate> candidates;
        List<CandidatePairing?> pairings;
        try
        {
            (segments, candidates, pairings) = ExtractionFile.Read(json["data"] as JsonObject ?? throw new FormatException());
        }
        catch (FormatException ex)
        {
            throw new ProjectException(ProjectError.Unreadable, ex);
        }

        var missing = new List<string>();
        var changed = new List<string>();
        var sources = new List<ExtractionSource>();
        foreach (var s in (json["sources"] as JsonArray ?? []).OfType<JsonObject>())
        {
            var sourcePath = s["path"]?.GetValue<string>() ?? "";
            var name = s["name"]?.GetValue<string>() ?? Path.GetFileName(sourcePath);
            // A Trados Cloud project's copy is added from the account again; its segments are kept here.
            if (s["kind"]?.GetValue<string>() == nameof(SourceKind.CloudProject) || !File.Exists(sourcePath))
            {
                missing.Add(name);
                continue;
            }
            try
            {
                sources.Add(ExtractionSource.Open(sourcePath));
                if (ExtractionFile.Stamp(sourcePath) != (s["stamp"]?.GetValue<string>() ?? "")) changed.Add(name);
            }
            catch (SourceException)
            {
                missing.Add(name);
            }
        }

        var rows = new List<CandidateRow>();
        var reviews = (json["rows"] as JsonArray ?? []).OfType<JsonObject>().ToList();
        if (reviews.Count != candidates.Count) throw new ProjectException(ProjectError.Unreadable);
        for (var i = 0; i < candidates.Count; i++)
        {
            var r = reviews[i];
            rows.Add(new CandidateRow(candidates[i], pairings[i])
            {
                Number = r["number"]?.GetValue<int>() ?? i + 1,
                State = r["state"]?.GetValue<string>() is { } state && Enum.TryParse<ReviewState>(state, out var st) ? st : ReviewState.None,
                EditedTerm = r["term"]?.GetValue<string>(),
                EditedTarget = r["target"]?.GetValue<string>(),
            });
        }
        for (var i = 0; i < rows.Count; i++)
            foreach (var m in (reviews[i]["merged"] as JsonArray ?? []).Select(x => x!.GetValue<int>()).Where(m => m >= 0 && m < rows.Count))
                rows[i].Merged.Add(rows[m]);
        var listed = Math.Clamp(json["listed"]?.GetValue<int>() ?? rows.Count, 0, rows.Count);

        var spent = json["spent"] as JsonObject;
        long Long(string name) => spent?[name]?.GetValue<long>() ?? 0;
        var usage = new TokenUsage(Long("input"), Long("cacheRead"), Long("cacheWrite"), Long("output"));
        var cost = spent?["cost"]?.GetValue<decimal>() ?? 0;

        session.Clear();
        session.Sources.AddRange(sources);
        session.SourceLanguage = json["sourceLanguage"]?.GetValue<string>();
        session.TargetLanguage = json["targetLanguage"]?.GetValue<string>();
        session.Restore(segments, rows.Take(listed), usage, cost, changed);
        session.FilePath = string.Equals(Path.GetFullPath(path), Path.GetFullPath(AutosavePath), StringComparison.OrdinalIgnoreCase) ? null : path;
        return new ProjectOpened(json["termbase"]?.GetValue<string>(), missing, changed);
    }
}
