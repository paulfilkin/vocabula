using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Vocabula.Terminology.Extraction;

namespace Vocabula.Ai.Mcp;

/// <summary>What a translation memory lookup is to send: each candidate's segments, the different texts, and the calls.</summary>
public sealed record MemoryPlan(IReadOnlyList<(TermCandidate Candidate, IReadOnlyList<int> Segments)> Candidates,
    IReadOnlyList<string> Texts, IReadOnlyDictionary<int, string> TextOf, int PerCall)
{
    public int Calls => Texts.Count == 0 ? 0 : (Texts.Count + PerCall - 1) / PerCall;
    public int Characters => Texts.Sum(t => t.Length);
}

/// <summary>A lookup's result: the matches accepted for each candidate, the matches read, the answers that couldn't be read, and the calls that failed.</summary>
public sealed record MemoryOutcome(IReadOnlyList<(TermCandidate Candidate, MemoryMatch Match)> Accepted, int MatchesRead, int Unread, IReadOnlyList<string> Failed);

/// <summary>
/// Looking candidates up in another MCP server's translation memory (#64): which tools look things up, the arguments
/// of a call (the text and languages as for a translation, <see cref="McpTranslation"/>, with fixed other settings),
/// the matches read from the answer, and the lookup itself.  No interface text.
/// </summary>
public static class McpMemory
{
    /// <summary>How likely a tool is to look a text up in a translation memory: by its name, then its description.  Higher first.</summary>
    public static int Rank(McpToolInfo tool)
    {
        static int Score(string text) =>
            (text.Contains("memory", StringComparison.OrdinalIgnoreCase) || text.Contains("_tm", StringComparison.OrdinalIgnoreCase) ? 2 : 0)
            + (text.Contains("lookup", StringComparison.OrdinalIgnoreCase) || text.Contains("look up", StringComparison.OrdinalIgnoreCase)
               || text.Contains("concordance", StringComparison.OrdinalIgnoreCase) || text.Contains("fuzzy", StringComparison.OrdinalIgnoreCase) ? 1 : 0);
        return 2 * Score(tool.Name) + Score(tool.Description);
    }

    /// <summary>The tool's required parameters that the text and languages don't fill, for the other settings.</summary>
    public static List<string> Unfilled(McpToolInfo tool, TranslationArguments arguments) =>
        (tool.InputSchema["required"] as JsonArray ?? []).Select(n => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null).OfType<string>()
            .Where(n => n != arguments.Text && n != arguments.Source && n != arguments.Target).ToList();

    /// <summary>How many texts go in one call: 50 where the text parameter takes a list, otherwise one.</summary>
    public static int PerCall(McpToolInfo tool, TranslationArguments arguments) =>
        McpTranslation.TextParameters(tool).FirstOrDefault(p => p.Name == arguments.Text).Schema?["type"]?.ToString() == "array" ? 50 : 1;

    /// <summary>
    /// The other settings typed as JSON: an object, or null when empty.  Throws <see cref="JsonException"/> for text that
    /// isn't a JSON object.
    /// </summary>
    public static JsonObject? Other(string text) =>
        text.Trim().Length == 0 ? null : JsonNode.Parse(text) as JsonObject ?? throw new JsonException("Not an object.");

    /// <summary>A call's arguments: the other settings, then the text (or texts, for a list) and the languages.</summary>
    public static JsonObject Arguments(McpToolInfo tool, TranslationArguments arguments, IReadOnlyList<string> texts, CultureInfo source, CultureInfo target, JsonObject? other)
    {
        var json = McpTranslation.Arguments(tool, arguments, texts.Count == 1 ? texts[0] : "", source, target);
        if (json[arguments.Text] is JsonArray) json[arguments.Text] = new JsonArray(texts.Select(t => (JsonNode)t).ToArray());
        var result = new JsonObject();
        foreach (var (k, v) in other ?? []) result[k] = v?.DeepClone();
        foreach (var (k, v) in json) result[k] = v?.DeepClone();
        return result;
    }

    /// <summary>What a lookup sends: up to <paramref name="perCandidate"/> segments of each candidate, each different text once.</summary>
    public static MemoryPlan Plan(IReadOnlyList<TermCandidate> candidates, IReadOnlyList<SourceSegment> segments, int perCall, int perCandidate = 3)
    {
        var chosen = candidates.Select(c => (c, (IReadOnlyList<int>)MemoryLookup.SegmentsToSend(c, segments, perCandidate))).Where(x => x.Item2.Count > 0).ToList();
        var texts = new List<string>();
        var textOf = new Dictionary<int, string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (_, list) in chosen)
            foreach (var s in list)
            {
                var text = segments[s].Source.Trim();
                textOf[s] = text;
                if (seen.Add(text)) texts.Add(text);
            }
        return new MemoryPlan(chosen, texts, textOf, Math.Max(1, perCall));
    }

    private static readonly string[] SourceKeys = ["source", "sourcetext", "sourcesegment", "src", "sourcecontent", "sourcesentence"];
    private static readonly string[] TargetKeys = ["target", "targettext", "targetsegment", "tgt", "translation", "targetcontent", "targetsentence", "translatedtext"];
    private static readonly string[] ScoreKeys = ["score", "matchscore", "matchpercent", "matchpercentage", "match", "similarity", "percent", "percentage", "fuzzy", "quality"];

    /// <summary>
    /// The matches in a tool's answer: every JSON object, at any depth, with a source and a target (strings, a list of
    /// strings, or an object with a text) under the usual names, and a score (a number, or text such as "92%"; a
    /// fraction up to 1 is taken as a share).  Null when the answer isn't JSON.
    /// </summary>
    public static List<MemoryMatch>? ReadMatches(string answer)
    {
        var trimmed = answer.Trim();
        if (trimmed.Length == 0 || trimmed[0] is not ('{' or '[')) return null;
        JsonNode? root;
        try { root = JsonNode.Parse(trimmed); }
        catch (JsonException) { return null; }
        var matches = new List<MemoryMatch>();
        Walk(root, matches);
        return matches;
    }

    private static string Key(string name) => string.Concat(name.Where(char.IsLetterOrDigit)).ToLowerInvariant();

    private static void Walk(JsonNode? node, List<MemoryMatch> matches)
    {
        if (node is JsonArray array) { foreach (var item in array) Walk(item, matches); return; }
        if (node is not JsonObject o) return;
        string? Find(string[] keys) => keys.Select(k => o.FirstOrDefault(p => Key(p.Key) == k).Value).Select(Text).FirstOrDefault(t => t is not null);
        var source = Find(SourceKeys);
        var target = Find(TargetKeys);
        if (source is not null && target is not null)
        {
            matches.Add(new MemoryMatch(source, target, Score(o)));
            return;
        }
        foreach (var (_, value) in o) Walk(value, matches);
    }

    private static string? Text(JsonNode? node) => node switch
    {
        JsonValue v when v.TryGetValue<string>(out var s) => s,
        JsonArray a when a.Count > 0 && a.All(x => x is JsonValue j && j.TryGetValue<string>(out _)) => string.Join(" ", a.Select(x => x!.GetValue<string>())),
        JsonObject o => new[] { "text", "value", "plaintext", "content" }.Select(k => o.FirstOrDefault(p => Key(p.Key) == k).Value).Select(Text).FirstOrDefault(t => t is not null),
        _ => null,
    };

    private static double? Score(JsonObject o)
    {
        foreach (var key in ScoreKeys)
        {
            var value = o.FirstOrDefault(p => Key(p.Key) == key).Value;
            double? n = value switch
            {
                JsonValue v when v.TryGetValue<double>(out var d) => d,
                JsonValue v when v.TryGetValue<string>(out var s) && double.TryParse(s.Trim().TrimEnd('%'), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) => d,
                _ => null,
            };
            if (n is { } x) return x is > 0 and <= 1 ? x * 100 : x;
        }
        return null;
    }

    /// <summary>
    /// Looks the plan's texts up, <see cref="MemoryPlan.PerCall"/> at a time, and accepts for each candidate the matches
    /// from the calls its segments went in (<see cref="MemoryLookup.Accept"/>).  A failed call is noted and the others go on.
    /// </summary>
    public static async Task<MemoryOutcome> LookupAsync(McpHub hub, string serverId, McpToolInfo tool, TranslationArguments arguments, JsonObject? other,
        MemoryPlan plan, CultureInfo source, CultureInfo target, double minScore, IProgress<(int Done, int Total)>? progress, CancellationToken cancel)
    {
        var byText = new Dictionary<string, List<MemoryMatch>>(StringComparer.Ordinal);
        var read = 0;
        var unread = 0;
        var failed = new List<string>();
        var calls = plan.Texts.Chunk(plan.PerCall).ToList();
        for (var i = 0; i < calls.Count; i++)
        {
            cancel.ThrowIfCancellationRequested();
            var texts = calls[i].ToList();
            try
            {
                var result = await hub.CallAsync(serverId, tool.Name, Arguments(tool, arguments, texts, source, target, other), cancel);
                if (result.IsError) throw new McpException(result.Text);
                var matches = ReadMatches(result.Text);
                if (matches is null) unread++;
                else
                {
                    read += matches.Count;
                    foreach (var t in texts) byText[t] = matches;
                }
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) when (ex is McpException or JsonException or System.Net.Http.HttpRequestException or TimeoutException or IOException)
            {
                failed.Add(ex.Message);
            }
            progress?.Report((i + 1, calls.Count));
        }

        var accepted = new List<(TermCandidate, MemoryMatch)>();
        foreach (var (candidate, list) in plan.Candidates)
        {
            var seen = new HashSet<(string, string)>();
            foreach (var s in list)
            {
                var text = plan.TextOf.TryGetValue(s, out var t) ? t : null;
                if (text is null || !byText.TryGetValue(text, out var matches)) continue;
                foreach (var m in matches)
                    if (seen.Add((m.Source, m.Target)) && MemoryLookup.Accept(candidate, m, source, minScore)) accepted.Add((candidate, m));
            }
        }
        return new MemoryOutcome(accepted, read, unread, failed);
    }
}
