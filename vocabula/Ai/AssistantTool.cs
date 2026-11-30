using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Vocabula.Ai;

/// <summary>Whether a tool runs by itself, asks first, or isn't offered to the model.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ToolPolicy
{
    Allow,
    Ask,
    Off,
}

/// <summary>What a tool gives back to the model, and a one-line summary for the person.</summary>
public sealed record ToolOutcome(string Content, bool IsError = false, string? Summary = null)
{
    /// <summary>Something to show the person under the step, such as a search's hits, drawn by vocabula.</summary>
    public ChatItem? Show { get; init; }

    /// <summary>What the call changed, one line for the summary at the end of the request; null when it changed nothing.</summary>
    public string? Changed { get; init; }

    /// <summary>
    /// Puts back what the call changed, for Revert at the end of the request; returns null when it was put back, or why
    /// it couldn't be.  Null when the call changed nothing or can't be put back.
    /// </summary>
    public Func<string?>? Undo { get; init; }
}

/// <summary>
/// A tool the Assistant can use, and that other programs can use through the MCP server.  Name is what the model sees
/// (letters, digits, '_' and '-', at most 64, as both Anthropic and OpenAI require); Title is what the person sees.
/// Ported from HoboLibris.
/// </summary>
public sealed class AssistantTool
{
    public required string Name { get; init; }
    public required Func<string> Title { get; init; }

    /// <summary>For the model, in English.</summary>
    public required string Description { get; init; }

    public required JsonObject Schema { get; init; }

    /// <summary>The tool changes something (asked about by default).</summary>
    public bool Changes { get; init; }

    /// <summary>
    /// The tool deletes or overwrites what can't simply be typed again (entries deleted, entries merged): it asks every
    /// time, whatever the settings say, the approval card has no "Always allow", and MCP clients see destructiveHint.
    /// </summary>
    public bool AlwaysAsks { get; init; }

    /// <summary>
    /// The tool's group for a model on this computer (<see cref="ToolGroups"/>), which is sent only some groups; null
    /// for a tool always sent.
    /// </summary>
    public string? Group { get; init; }

    public ToolPolicy Policy { get; set; }

    /// <summary>The policy before the person changes it: Ask for tools that change something, else Allow.</summary>
    public ToolPolicy Default => Changes || AlwaysAsks ? ToolPolicy.Ask : ToolPolicy.Allow;

    /// <summary>
    /// Whether a call costs money (a request to a hosted AI model, #16): such a call asks first whatever the policy and
    /// "Don't ask before tools run" say, and its card says what it is estimated to cost.  Null for tools that never do.
    /// </summary>
    public Func<JsonObject, bool>? Costs { get; init; }

    /// <summary>The call needs the person's answer first.</summary>
    public bool NeedsApproval(bool skipApprovals, JsonObject? arguments = null) =>
        AlwaysAsks || (Policy == ToolPolicy.Ask && !skipApprovals) || (arguments is not null && Costs?.Invoke(arguments) == true);

    public required Func<JsonObject, CancellationToken, Task<ToolOutcome>> Run { get; init; }

    /// <summary>
    /// Looks at a call before the person is asked about it.  An answer means the call can do nothing (an id that
    /// doesn't exist, a termbase opened read-only, nothing to change): the model gets the answer and no card is shown.
    /// Null means go ahead.  Run checks again, as things can change while a card waits.
    /// </summary>
    public Func<JsonObject, ToolOutcome?>? Check { get; init; }

    /// <summary>A plain sentence saying what a call will do, for the approval card, in the interface language.</summary>
    public Func<JsonObject, string>? Describe { get; init; }

    /// <summary>The MCP server a tool comes from (#22): its id; null for vocabula's own tools.</summary>
    public string? ServerId { get; init; }

    /// <summary>The MCP server's name, for searching and for the person; empty for vocabula's own tools.</summary>
    public string Source { get; init; } = string.Empty;

    /// <summary>The tool's own name on its MCP server; empty for vocabula's own tools.</summary>
    public string OriginalName { get; init; } = string.Empty;

    /// <summary>One of vocabula's own tools, not an MCP server's.</summary>
    public bool IsBuiltIn => ServerId is null;

    public ToolSpec ToSpec() => new(Name, Description, Schema);

    /// <summary>The longest name Anthropic and OpenAI accept.</summary>
    public const int MaxNameLength = 64;

    /// <summary>An MCP server's tool as the model sees it: "server__tool", cleaned to the allowed characters and shortened with a hash when too long.</summary>
    public static string ModelName(string serverId, string tool)
    {
        var raw = $"{serverId}__{tool}";
        var clean = new string(raw.Select(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' ? c : '_').ToArray());
        if (clean.Length <= MaxNameLength) return clean;
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw)))[..8].ToLowerInvariant();
        return clean[..(MaxNameLength - 9)] + "_" + hash;
    }
}

/// <summary>Small helpers for writing JSON Schemas and reading arguments.</summary>
public static class Schema
{
    public static JsonObject Object(params (string Name, JsonObject Schema, bool Required)[] properties)
    {
        var props = new JsonObject();
        var required = new JsonArray();
        foreach (var (name, schema, isRequired) in properties)
        {
            // A JSON node can belong to one parent only; shared argument schemas are copied.
            props[name] = schema.DeepClone();
            if (isRequired) required.Add(name);
        }
        var result = new JsonObject { ["type"] = "object", ["properties"] = props };
        if (required.Count > 0) result["required"] = required;
        return result;
    }

    // A null description is left out: the parameter's name says enough, and every tool is sent with every request
    // (LLM_Assistant_Approach 3, tool definitions).
    public static JsonObject String(string? description, params string[] choices)
    {
        var schema = Described(new JsonObject { ["type"] = "string" }, description);
        if (choices.Length > 0) schema["enum"] = new JsonArray(choices.Select(c => (JsonNode)c).ToArray());
        return schema;
    }

    public static JsonObject Integer(string? description) => Described(new JsonObject { ["type"] = "integer" }, description);

    public static JsonObject Boolean(string? description) => Described(new JsonObject { ["type"] = "boolean" }, description);

    public static JsonObject Array(JsonObject items, string? description) =>
        Described(new JsonObject { ["type"] = "array", ["items"] = items.DeepClone() }, description);

    /// <summary>An object schema used as an item or a nested argument (not a tool's top level).</summary>
    public static JsonObject Nested(string? description, params (string Name, JsonObject Schema, bool Required)[] properties) =>
        Described(Object(properties), description);

    private static JsonObject Described(JsonObject schema, string? description)
    {
        if (description != null) schema["description"] = description;
        return schema;
    }

    public static string? Str(this JsonObject args, string name)
    {
        var node = args[name];
        if (node == null) return null;
        var text = node is JsonValue value && value.TryGetValue(out string? s) ? s : node.ToString();
        return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    }

    public static int Int(this JsonObject args, string name, int fallback)
    {
        var node = args[name];
        if (node is JsonValue value)
        {
            if (value.TryGetValue(out int number)) return number;
            if (value.TryGetValue(out double real)) return (int)real;
            if (value.TryGetValue(out string? text) && int.TryParse(text, out number)) return number;
        }
        return fallback;
    }

    public static int? IntOrNull(this JsonObject args, string name)
    {
        var n = args.Int(name, int.MinValue);
        return n == int.MinValue ? null : n;
    }

    public static bool Bool(this JsonObject args, string name, bool fallback)
    {
        var node = args[name];
        if (node is JsonValue value)
        {
            if (value.TryGetValue(out bool flag)) return flag;
            if (value.TryGetValue(out string? text) && bool.TryParse(text, out flag)) return flag;
        }
        return fallback;
    }

    public static List<string> Strings(this JsonObject args, string name)
    {
        var node = args[name];
        if (node is JsonArray array) return array.Select(n => n?.ToString() ?? string.Empty).Where(s => s.Length > 0).ToList();
        if (node != null && node.ToString() is { Length: > 0 } single)
            return single.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        return [];
    }

    /// <summary>Whole numbers from an array (or one number, or a comma-separated text), others passed over.</summary>
    public static List<int> Ints(this JsonObject args, string name)
    {
        var result = new List<int>();
        IEnumerable<JsonNode?> nodes = args[name] is JsonArray array ? array : args[name] is { } one ? [one] : [];
        foreach (var node in nodes)
        {
            if (node is JsonValue v && v.TryGetValue(out int n)) result.Add(n);
            else if (node is JsonValue d && d.TryGetValue(out double real) && real == Math.Floor(real)) result.Add((int)real);
            else if (node?.ToString() is { } text)
                foreach (var part in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    if (int.TryParse(part, out var p)) result.Add(p);
        }
        return result;
    }
}

/// <summary>
/// The Assistant's hooks into the interface's wording that it can't reach itself (the Ai code is compiled into the tests
/// without WPF): values put into a translated sentence go through <see cref="Data"/>, which the application sets to
/// LanguageManager.Data so left-to-right values keep their order in Arabic and Hebrew (TDD 6.2).
/// </summary>
public static class AssistantText
{
    public static Func<string?, string> Data { get; set; } = text => text ?? "";

    /// <summary>A refusal from the terminology library in the interface language (LibraryText.Describe in the application).</summary>
    public static Func<Exception, string> Describe { get; set; } = ex => ex.Message;
}
