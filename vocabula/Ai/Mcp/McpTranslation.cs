using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Vocabula.Terminology.Exchange;
using Vocabula.Terminology.Languages;

namespace Vocabula.Ai.Mcp;

/// <summary>How a language goes to a translation tool: <c>de-DE</c> or <c>de</c>.</summary>
public enum LanguageCodeForm
{
    Full,
    LanguageOnly,
}

/// <summary>
/// Which of a tool's parameters take the text, the source language and the target language (null when it has none),
/// and how languages are written.
/// </summary>
public sealed record TranslationArguments(string Text, string? Source, string? Target, LanguageCodeForm Form);

/// <summary>
/// Calling another MCP server's translation tool for a translation check (#63): which tools take a text, which
/// parameters are which (guessed from the tool's schema, for the person to correct), the arguments of a call, and the
/// translation read back from the answer.  No interface text.
/// </summary>
public static class McpTranslation
{
    /// <summary>A tool's string (or string array) parameters, by name, with their schemas.</summary>
    public static List<(string Name, JsonObject Schema)> TextParameters(McpToolInfo tool)
    {
        var list = new List<(string, JsonObject)>();
        if (tool.InputSchema["properties"] is not JsonObject properties) return list;
        foreach (var (name, node) in properties)
        {
            if (node is not JsonObject schema) continue;
            var type = TypeOf(schema);
            if (type == "string" || (type == "array" && schema["items"] is JsonObject items && TypeOf(items) == "string")) list.Add((name, schema));
        }
        return list;
    }

    private static string? TypeOf(JsonObject schema) => schema["type"] switch
    {
        JsonValue v when v.TryGetValue<string>(out var s) => s,
        JsonArray a => a.Select(x => x?.GetValue<string>()).FirstOrDefault(x => x is not null and not "null"),
        _ => null,
    };

    /// <summary>Whether a tool takes a text, so it can be offered for a translation check.</summary>
    public static bool TakesText(McpToolInfo tool) => TextParameters(tool).Count > 0;

    /// <summary>How likely a tool is to translate: by "translat" in its name, then its description.  Higher first.</summary>
    public static int Rank(McpToolInfo tool) =>
        (tool.Name.Contains("translat", StringComparison.OrdinalIgnoreCase) ? 2 : 0)
        + (tool.Description.Contains("translat", StringComparison.OrdinalIgnoreCase) ? 1 : 0)
        - (tool.Name.Contains("file", StringComparison.OrdinalIgnoreCase) || tool.Name.Contains("document", StringComparison.OrdinalIgnoreCase) ? 2 : 0);

    /// <summary>The parameters guessed from a tool's schema: by their names, then their descriptions.</summary>
    public static TranslationArguments Guess(McpToolInfo tool)
    {
        var parameters = TextParameters(tool);
        var names = parameters.Select(p => p.Name).ToList();
        static string Key(string name) => string.Concat(name.Where(char.IsLetterOrDigit)).ToLowerInvariant();
        string? Named(params string[] keys) => keys.Select(k => names.FirstOrDefault(n => Key(n) == k)).FirstOrDefault(n => n is not null);
        bool IsLanguage(string n) => Key(n) is var k && (k.Contains("lang") || k.Contains("locale") || k is "from" or "to" or "source" or "target");
        var source = Named("sourcelanguage", "sourcelang", "sourcelocale", "from", "fromlanguage", "src", "srclang", "source")
            ?? names.FirstOrDefault(n => Key(n).Contains("source") && IsLanguage(n));
        var target = Named("targetlanguage", "targetlang", "targetlocale", "to", "tolanguage", "tgt", "tgtlang", "target")
            ?? names.FirstOrDefault(n => Key(n).Contains("target") && IsLanguage(n))
            ?? names.FirstOrDefault(n => n != source && IsLanguage(n));
        var text = Named("text", "content", "sourcetext", "input", "texts", "segments", "q", "query")
            ?? names.FirstOrDefault(n => Key(n).Contains("text") && n != source && n != target)
            ?? names.FirstOrDefault(n => n != source && n != target && !IsLanguage(n))
            ?? names.FirstOrDefault() ?? "text";
        // A language parameter whose allowed values or description show two-letter codes.
        var form = LanguageCodeForm.Full;
        foreach (var n in new[] { source, target }.OfType<string>())
        {
            var schema = parameters.First(p => p.Name == n).Schema;
            var values = Allowed(schema);
            if (values.Count > 0 && values.All(v => v.Length <= 3)) form = LanguageCodeForm.LanguageOnly;
        }
        return new TranslationArguments(text, source, target, form);
    }

    /// <summary>A parameter's allowed values (enum), or none.</summary>
    public static List<string> Allowed(JsonObject schema) =>
        schema["enum"] is JsonArray values ? values.Select(v => v is JsonValue j && j.TryGetValue<string>(out var s) ? s : null).OfType<string>().ToList() : [];

    /// <summary>
    /// A language as the tool takes it: the culture's name or its language, matched to the parameter's allowed values
    /// when it lists them (en-GB, then en, then a value starting en-).
    /// </summary>
    public static string Code(CultureInfo culture, LanguageCodeForm form, JsonObject? schema)
    {
        var full = culture.Name;
        var language = culture.TwoLetterISOLanguageName;
        var allowed = schema is null ? [] : Allowed(schema);
        if (allowed.Count > 0)
        {
            var match = allowed.FirstOrDefault(v => string.Equals(v, form == LanguageCodeForm.Full ? full : language, StringComparison.OrdinalIgnoreCase))
                ?? allowed.FirstOrDefault(v => string.Equals(v, full, StringComparison.OrdinalIgnoreCase))
                ?? allowed.FirstOrDefault(v => string.Equals(v, language, StringComparison.OrdinalIgnoreCase))
                ?? allowed.FirstOrDefault(v => v.StartsWith(language + "-", StringComparison.OrdinalIgnoreCase) || v.StartsWith(language + "_", StringComparison.OrdinalIgnoreCase));
            if (match is not null) return match;
        }
        return form == LanguageCodeForm.Full && full.Length > 0 ? full : language;
    }

    /// <summary>A call's arguments: the text (as a one-item list where the parameter takes a list) and the languages.</summary>
    public static JsonObject Arguments(McpToolInfo tool, TranslationArguments arguments, string text, CultureInfo source, CultureInfo target)
    {
        var parameters = TextParameters(tool).ToDictionary(p => p.Name, p => p.Schema, StringComparer.Ordinal);
        var json = new JsonObject();
        json[arguments.Text] = parameters.TryGetValue(arguments.Text, out var t) && TypeOf(t) == "array" ? new JsonArray(text) : text;
        if (arguments.Source is { } s) json[s] = Code(source, arguments.Form, parameters.GetValueOrDefault(s));
        if (arguments.Target is { } g) json[g] = Code(target, arguments.Form, parameters.GetValueOrDefault(g));
        return json;
    }

    /// <summary>
    /// Sends the test text to the tool for one target language and reads the result (#63).  A tool's error is an
    /// <see cref="McpException"/> with its text.  Returns the results and the translation as read.
    /// </summary>
    public static async Task<(List<TranslationResult> Results, string Translation)> CheckAsync(McpHub hub, string serverId, McpToolInfo tool,
        TranslationArguments arguments, IReadOnlyList<TranslationTestItem> items, string sourceLocale, string targetLocale, CancellationToken cancel)
    {
        var source = MultiTermLocales.ToCulture(sourceLocale) ?? CultureInfo.InvariantCulture;
        var target = MultiTermLocales.ToCulture(targetLocale) ?? CultureInfo.InvariantCulture;
        var call = Arguments(tool, arguments, TranslationCheck.Text(items), source, target);
        var result = await hub.CallAsync(serverId, tool.Name, call, cancel);
        if (result.IsError) throw new McpException(result.Text);
        var translation = ReadTranslation(result.Text);
        return (TranslationCheck.Evaluate(items, translation, targetLocale), translation);
    }

    private static readonly string[] TranslationKeys =
        ["translation", "translatedtext", "translations", "translated", "targettext", "target", "output", "result", "text", "content"];

    /// <summary>
    /// The translation in a tool's answer: from JSON, the value of the first field named like a translation (strings
    /// in a list joined by lines), searched breadth first; otherwise the answer as it is.
    /// </summary>
    public static string ReadTranslation(string answer)
    {
        var trimmed = answer.Trim();
        if (trimmed.Length == 0 || trimmed[0] is not ('{' or '[')) return trimmed;
        JsonNode? node;
        try { node = JsonNode.Parse(trimmed); }
        catch (JsonException) { return trimmed; }
        return Translation(node) ?? trimmed;
    }

    private static string? Translation(JsonNode? root)
    {
        static string Key(string name) => string.Concat(name.Where(char.IsLetterOrDigit)).ToLowerInvariant();
        static string? Strings(JsonNode? node) => node switch
        {
            JsonValue v when v.TryGetValue<string>(out var s) => s,
            JsonArray a when a.Count > 0 => a.Select(Strings).All(x => x is not null) ? string.Join("\n", a.Select(Strings)) : null,
            _ => null,
        };
        if (Strings(root) is { } direct) return direct;
        var level = new List<JsonNode?> { root };
        while (level.Count > 0)
        {
            var objects = level.SelectMany(n => n is JsonArray a ? a.ToList() : [n]).OfType<JsonObject>().ToList();
            foreach (var key in TranslationKeys)
                foreach (var o in objects)
                    foreach (var (name, value) in o)
                        if (Key(name) == key && Strings(value) is { } found) return found;
            level = objects.SelectMany(o => o.Select(p => p.Value)).Where(v => v is JsonObject or JsonArray).ToList();
        }
        return null;
    }
}
