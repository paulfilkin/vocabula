using System.Globalization;
using System.Text.Json.Nodes;

namespace Vocabula.Terminology.Extraction;

/// <summary>
/// The part of a saved extraction (#49) the library holds: the segments read, the candidates and their pairings, as
/// JSON, rebuilt exactly as they were.  What is worked out against a termbase (known terms, translations differing from
/// it) is not kept; it is worked out again against the termbase as it is when the extraction is opened.  The
/// application keeps the rest (sources, languages, review) around it.
/// </summary>
public static class ExtractionFile
{
    /// <summary>The segments, the candidates, and each candidate's pairing (or null) in the same order.</summary>
    public static JsonObject Write(IReadOnlyList<SourceSegment> segments, IReadOnlyList<TermCandidate> candidates, IReadOnlyList<CandidatePairing?> pairings)
    {
        if (pairings.Count != candidates.Count) throw new ArgumentException("A pairing, or null, for each candidate.", nameof(pairings));
        var segmentArray = new JsonArray();
        foreach (var s in segments)
        {
            var o = new JsonObject { ["d"] = s.Document, ["l"] = s.Location, ["s"] = s.Source };
            if (s.Target is not null) o["t"] = s.Target;
            if (s.Status != SegmentStatus.NoStatus) o["st"] = s.Status.ToString();
            if (s.Locked) o["lk"] = true;
            segmentArray.Add(o);
        }
        var candidateArray = new JsonArray();
        for (var i = 0; i < candidates.Count; i++)
        {
            var c = candidates[i];
            var o = new JsonObject
            {
                ["key"] = c.Key,
                ["text"] = c.Text,
                ["words"] = c.Words,
                ["forms"] = Forms(c.Forms),
                ["at"] = new JsonArray(c.Occurrences.Select(x => (JsonNode)new JsonArray(x.Segment, x.Start, x.Length)).ToArray()),
                ["segments"] = c.Segments,
                ["documents"] = c.Documents,
                ["cvalue"] = c.CValue,
                ["methods"] = (int)c.Methods,
            };
            if (c.BaseForm is not null) o["base"] = c.BaseForm;
            if (c.Definition is { } d)
            {
                o["definition"] = new JsonObject { ["text"] = d.Text, ["from"] = d.From.ToString() };
                if (d.Segment is { } at) o["definition"]!["segment"] = at;
            }
            if (pairings[i] is { } p) o["pairing"] = Pairing(p);
            candidateArray.Add(o);
        }
        return new JsonObject { ["segments"] = segmentArray, ["candidates"] = candidateArray };
    }

    private static JsonArray Forms(IEnumerable<(string Form, int Count)> forms) =>
        new(forms.Select(f => (JsonNode)new JsonArray(f.Form, f.Count)).ToArray());

    private static JsonObject Pairing(CandidatePairing p) => new()
    {
        ["paired"] = new JsonArray(p.PairedSegments.Select(s => (JsonNode)s).ToArray()),
        ["minVariant"] = p.MinVariant,
        ["suggestions"] = new JsonArray(p.Suggestions.Select(s =>
        {
            var o = new JsonObject
            {
                ["forms"] = Forms(s.Forms),
                ["cooccurrences"] = s.Cooccurrences,
                ["targetSegments"] = s.TargetSegments,
                ["methods"] = (int)s.Methods,
                ["taken"] = new JsonArray(s.Segments.Select(x => (JsonNode)x).ToArray()),
            };
            if (s.Dice is { } dice) o["dice"] = dice;
            if (s.BaseForm is not null) o["base"] = s.BaseForm;
            return (JsonNode)o;
        }).ToArray()),
    };

    /// <summary>Rebuilds what <see cref="Write"/> wrote; a part that can't be read is <see cref="FormatException"/>.</summary>
    public static (List<SourceSegment> Segments, List<TermCandidate> Candidates, List<CandidatePairing?> Pairings) Read(JsonObject json)
    {
        try
        {
            var segments = (json["segments"] as JsonArray ?? []).OfType<JsonObject>().Select(o => new SourceSegment(
                Str(o["d"]), Str(o["l"]), Str(o["s"]), o["t"]?.GetValue<string>(),
                o["st"]?.GetValue<string>() is { } st ? Enum.Parse<SegmentStatus>(st) : SegmentStatus.NoStatus,
                o["lk"]?.GetValue<bool>() == true)).ToList();
            var candidates = new List<TermCandidate>();
            var pairings = new List<CandidatePairing?>();
            foreach (var o in (json["candidates"] as JsonArray ?? []).OfType<JsonObject>())
            {
                var occurrences = (o["at"] as JsonArray ?? []).OfType<JsonArray>()
                    .Select(a => new CandidateOccurrence(a[0]!.GetValue<int>(), a[1]!.GetValue<int>(), a[2]!.GetValue<int>())).ToList();
                if (occurrences.Any(x => x.Segment < 0 || x.Segment >= segments.Count)) throw new FormatException("An occurrence outside the segments.");
                var c = new TermCandidate(Str(o["key"]), Str(o["text"]), o["words"]!.GetValue<int>(), FormsOf(o["forms"]), occurrences,
                    o["segments"]!.GetValue<int>(), o["documents"]!.GetValue<int>())
                {
                    CValue = o["cvalue"]!.GetValue<double>(),
                    Methods = (CandidateMethods)o["methods"]!.GetValue<int>(),
                    BaseForm = o["base"]?.GetValue<string>(),
                };
                if (o["definition"] is JsonObject d)
                    c.Definition = new DraftDefinition(Str(d["text"]), Enum.Parse<DefinitionSource>(Str(d["from"])), d["segment"]?.GetValue<int>());
                candidates.Add(c);
                pairings.Add(o["pairing"] is JsonObject p ? PairingOf(c, p) : null);
            }
            return (segments, candidates, pairings);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or NullReferenceException or IndexOutOfRangeException or System.Text.Json.JsonException)
        {
            throw new FormatException("The extraction can't be read.", ex);
        }
    }

    private static CandidatePairing PairingOf(TermCandidate candidate, JsonObject p)
    {
        var suggestions = new List<TargetSuggestion>();
        foreach (var s in (p["suggestions"] as JsonArray ?? []).OfType<JsonObject>())
        {
            var suggestion = new TargetSuggestion(FormsOf(s["forms"]), s["cooccurrences"]!.GetValue<int>(), s["targetSegments"]!.GetValue<int>(),
                s["dice"]?.GetValue<double>(), (CandidateMethods)s["methods"]!.GetValue<int>())
            {
                BaseForm = s["base"]?.GetValue<string>(),
            };
            suggestion.SegmentList.AddRange((s["taken"] as JsonArray ?? []).Select(x => x!.GetValue<int>()));
            suggestions.Add(suggestion);
        }
        var paired = (p["paired"] as JsonArray ?? []).Select(x => x!.GetValue<int>()).ToList();
        return new CandidatePairing(candidate, paired, suggestions, p["minVariant"]?.GetValue<int>() ?? 1);
    }

    private static List<(string Form, int Count)> FormsOf(JsonNode? node) =>
        (node as JsonArray ?? []).OfType<JsonArray>().Select(a => (Str(a[0]), a[1]!.GetValue<int>())).ToList();

    private static string Str(JsonNode? node) => node?.GetValue<string>() ?? throw new FormatException("A value is missing.");

    /// <summary>A file's size and last change, to notice a source changed since an extraction was saved.</summary>
    public static string Stamp(string path)
    {
        var info = new FileInfo(path);
        return info.Exists ? string.Create(CultureInfo.InvariantCulture, $"{info.Length}:{info.LastWriteTimeUtc.Ticks}") : "";
    }
}
