namespace Vocabula.Terminology.Extraction;

/// <summary>
/// Checks an AI model's answers against the text in code (#16), so nothing the model makes up reaches the termbase: a
/// term or translation must be in its segment, and a base form must be one of the forms the text uses.
/// </summary>
public static class ModelChecks
{
    /// <summary>
    /// The text's own spelling of what the model gave, when it is in the text: exactly, or else ignoring case (the
    /// text's spelling is kept).  The model's white space is made single first, as the text's is.  Null otherwise.
    /// </summary>
    public static string? FindIn(string text, string given)
    {
        var wanted = SourceFiles.Clean(given);
        if (wanted.Length == 0) return null;
        if (text.Contains(wanted, StringComparison.Ordinal)) return wanted;
        var at = text.IndexOf(wanted, StringComparison.OrdinalIgnoreCase);
        return at < 0 ? null : text.Substring(at, wanted.Length);
    }

    /// <summary>The form among <paramref name="forms"/> that the model's form is, exactly or ignoring case; or null.</summary>
    public static string? FormAmong(string given, IEnumerable<string> forms)
    {
        var wanted = SourceFiles.Clean(given);
        var list = forms.ToList();
        return list.FirstOrDefault(f => f == wanted) ?? list.FirstOrDefault(f => string.Equals(f, wanted, StringComparison.OrdinalIgnoreCase));
    }
}

/// <summary>Choosing segments for the model so that a limited number covers the source evenly (#16).</summary>
public static class ModelSample
{
    /// <summary>At most <paramref name="max"/> of the items, evenly spaced through them, in their order.</summary>
    public static List<int> Spread(IReadOnlyList<int> items, int max)
    {
        if (max <= 0) return [];
        if (items.Count <= max) return [.. items];
        var chosen = new List<int>(max);
        for (var i = 0; i < max; i++) chosen.Add(items[(int)((long)i * items.Count / max)]);
        return chosen;
    }

    /// <summary>
    /// The segments the model reads for candidates: each source text once (its first segment), at most
    /// <paramref name="max"/> of them, evenly spaced through the source.
    /// </summary>
    public static List<int> ForCandidates(IReadOnlyList<SourceSegment> segments, int max)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var distinct = new List<int>();
        for (var i = 0; i < segments.Count; i++)
            if (seen.Add(segments[i].Source)) distinct.Add(i);
        return Spread(distinct, max);
    }
}

/// <summary>Where a draft definition came from.</summary>
public enum DefinitionSource
{
    /// <summary>A segment of the source defines the term, and the draft is based on it.</summary>
    Source,
    /// <summary>The model's own knowledge.</summary>
    Model,
}

/// <summary>A definition the model drafted (#16), always a draft: its text, where it came from, and the segment it is based on.</summary>
public sealed record DraftDefinition(string Text, DefinitionSource From, int? Segment);

/// <summary>What joining the model's terms with the statistical candidates did.</summary>
/// <param name="Matched">Model terms that were statistical candidates already.</param>
/// <param name="Added">Model terms that were new candidates.</param>
/// <param name="Dropped">Model terms not in the segment they were given for.</param>
public sealed record ModelTermsResult(int Matched, int Added, int Dropped);
