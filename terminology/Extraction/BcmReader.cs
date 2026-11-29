using System.Text;
using System.Text.Json;

namespace Vocabula.Terminology.Extraction;

/// <summary>
/// Reads the segments of a BCM document (#72): the JSON Trados Cloud keeps a project file in, as its file versions of
/// type "bcm" download.  Read-only, with vocabula's own reader (no RWS library).  A document holds files, a file
/// paragraph units, a unit a source and a target paragraph of segments, matched by segment number; units that are
/// only structure are skipped.  Inside a segment, text is kept; tag pairs, locked content, comments, terminology marks
/// and inserted revisions or feedback keep their text; placeholder and structure tags become a space; deleted revisions
/// and feedback are left out.  The status comes from the target segment's confirmationLevel (none: not translated),
/// the lock from the segment or its unit.  The shapes are in Docs/Research/Trados_Cloud_API.md.
/// </summary>
public static class BcmReader
{
    /// <summary>The document's source and target languages (the target null where it has none).</summary>
    public static (string Source, string? Target) Languages(string path)
    {
        SourceFiles.MustExist(path);
        using var document = Parse(path);
        var root = document.RootElement;
        return (Str(root, "sourceLanguageCode"), Str(root, "targetLanguageCode") is { Length: > 0 } t ? t : null);
    }

    /// <summary>The document's segments, in order.  <paramref name="document"/> names the document in each segment (its file's original name when null).</summary>
    public static IEnumerable<SourceSegment> Read(string path, string? document = null)
    {
        SourceFiles.MustExist(path);
        return ReadParsed(path, document);
    }

    private static IEnumerable<SourceSegment> ReadParsed(string path, string? document)
    {
        using var json = Parse(path);
        var root = json.RootElement;
        if (!root.TryGetProperty("files", out var files) || files.ValueKind != JsonValueKind.Array) yield break;
        foreach (var file in files.EnumerateArray())
        {
            var name = document ?? (Str(file, "originalFileName") is { Length: > 0 } original ? original : Str(root, "name"));
            if (!file.TryGetProperty("paragraphUnits", out var units) || units.ValueKind != JsonValueKind.Array) continue;
            foreach (var unit in units.EnumerateArray())
                foreach (var segment in Segments(unit, name))
                    yield return segment;
        }
    }

    private static JsonDocument Parse(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            return JsonDocument.Parse(stream, new JsonDocumentOptions { AllowTrailingCommas = true, MaxDepth = 256 });
        }
        catch (JsonException e) { throw new SourceException(SourceError.Unreadable, [path, e.Message], e); }
    }

    private static IEnumerable<SourceSegment> Segments(JsonElement unit, string document)
    {
        if (Bool(unit, "isStructure") || !unit.TryGetProperty("source", out var source)) yield break;
        var unitLocked = Bool(unit, "isLocked");
        var targets = new Dictionary<string, JsonElement>();
        if (unit.TryGetProperty("target", out var target) && target.ValueKind == JsonValueKind.Object)
            foreach (var t in SegmentsIn(target))
                targets.TryAdd(Str(t, "segmentNumber"), t);
        foreach (var s in SegmentsIn(source))
        {
            var text = Text(s);
            if (text.Length == 0) continue;
            var number = Str(s, "segmentNumber");
            targets.TryGetValue(number, out var t);
            var hasTarget = t.ValueKind == JsonValueKind.Object;
            var targetText = hasTarget ? Text(t) : "";
            yield return new SourceSegment(document, number, text, targetText.Length > 0 ? targetText : null,
                hasTarget ? StatusOf(Str(t, "confirmationLevel")) : SegmentStatus.NotTranslated,
                unitLocked || Bool(s, "isLocked") || (hasTarget && Bool(t, "isLocked")));
        }
    }

    /// <summary>The segments in a paragraph, which tag pairs at paragraph level may wrap; never inside a segment.</summary>
    private static IEnumerable<JsonElement> SegmentsIn(JsonElement container)
    {
        foreach (var child in Children(container))
        {
            if (Str(child, "type") == "segment") yield return child;
            else foreach (var inner in SegmentsIn(child)) yield return inner;
        }
    }

    private static IEnumerable<JsonElement> Children(JsonElement node) =>
        node.ValueKind == JsonValueKind.Object && node.TryGetProperty("children", out var children) && children.ValueKind == JsonValueKind.Array
            ? children.EnumerateArray()
            : [];

    private static SegmentStatus StatusOf(string level) => level switch
    {
        "Draft" => SegmentStatus.Draft,
        "Translated" => SegmentStatus.Translated,
        "RejectedTranslation" => SegmentStatus.TranslationRejected,
        "ApprovedTranslation" => SegmentStatus.TranslationApproved,
        "RejectedSignOff" => SegmentStatus.SignOffRejected,
        "ApprovedSignOff" => SegmentStatus.SignedOff,
        _ => SegmentStatus.NotTranslated,
    };

    /// <summary>A segment's text, cleaned (see <see cref="SourceFiles.Clean"/>).</summary>
    private static string Text(JsonElement segment)
    {
        var sb = new StringBuilder();
        Append(segment, sb);
        return SourceFiles.Clean(sb.ToString());
    }

    private static void Append(JsonElement node, StringBuilder sb)
    {
        foreach (var child in Children(node))
        {
            switch (Str(child, "type"))
            {
                case "text":
                    sb.Append(Str(child, "text"));
                    break;
                case "placeholderTag" or "structureTag":
                    // A placeholder stands between words more often than inside one.
                    sb.Append(' ');
                    break;
                case "revision" when Deleted(Str(child, "revisionType")):
                case "feedback" when Deleted(Str(child, "feedbackType")):
                    break;
                default:
                    // Tag pairs, locked content, comments, terminology marks, insertions: their text.
                    Append(child, sb);
                    break;
            }
        }
    }

    private static bool Deleted(string type) => type.Equals("Deleted", StringComparison.OrdinalIgnoreCase) || type == "2";

    private static string Str(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value)
            ? value.ValueKind switch { JsonValueKind.String => value.GetString() ?? "", JsonValueKind.Number => value.GetRawText(), _ => "" }
            : "";

    private static bool Bool(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;
}
