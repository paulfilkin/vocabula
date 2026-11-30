using System.Globalization;
using Vocabula.Terminology.Search;
using Vocabula.Terminology.Search.Stemming;

namespace Vocabula.Terminology.Extraction;

/// <summary>A translation memory match (#64): its source, its target and its score (0 to 100), when the service gives one.</summary>
public sealed record MemoryMatch(string Source, string Target, double? Score);

/// <summary>
/// Target terms from translation memory matches (#64).  Candidates without a translation have a few of their segments
/// looked up in a translation memory; a match that scores enough and holds the candidate becomes a segment of its own,
/// its source and target, at the end of the extraction's segments, marked by <see cref="Document"/>.  Pairing then
/// runs on those segments as on a bilingual file's (<see cref="TermPairing.Pair"/> with the candidate's match
/// segments), and the model's targets step can follow.  No interface text.
/// </summary>
public static class MemoryLookup
{
    /// <summary>The <see cref="SourceSegment.Document"/> of a match segment; the interface shows it in words.</summary>
    public const string Document = "\u0001memory";

    /// <summary>Whether a segment is a translation memory match.</summary>
    public static bool IsMatch(SourceSegment segment) => segment.Document == Document;

    /// <summary>The segments of a candidate to look up: at most <paramref name="max"/>, spread through its occurrences, shorter ones first among equals.</summary>
    public static List<int> SegmentsToSend(TermCandidate candidate, IReadOnlyList<SourceSegment> segments, int max = 3)
    {
        var own = candidate.Occurrences.Select(o => o.Segment).Distinct()
            .Where(s => s < segments.Count && !IsMatch(segments[s]) && segments[s].Source.Trim().Length > 0)
            .ToList();
        // Distinct texts only: the same sentence twice gives the same match.
        var distinct = own.GroupBy(s => segments[s].Source.Trim(), StringComparer.Ordinal).Select(g => g.First()).ToList();
        return ModelSample.Spread(distinct, max);
    }

    /// <summary>
    /// Whether a match is good enough for a candidate: a score of at least <paramref name="minScore"/> (a match without
    /// a score counts), a target, and the candidate in its source, as one of its forms or, with a stemmer, word by word
    /// by their stems.
    /// </summary>
    public static bool Accept(TermCandidate candidate, MemoryMatch match, CultureInfo source, double minScore)
    {
        if (match.Score is { } score && score < minScore) return false;
        if (match.Target.Trim().Length == 0 || match.Source.Trim().Length == 0) return false;
        var text = TermKey.Fold(match.Source, source, matchAccents: false, compact: false).Text;
        var stemmer = Stemmers.For(source);
        foreach (var (form, _) in candidate.Forms)
        {
            var key = TermKey.Fold(form, source, matchAccents: false, compact: false).Text.Trim();
            if (key.Length == 0) continue;
            if (TermKey.HasUnspacedScript(key) ? text.Contains(key, StringComparison.Ordinal) : HasWords(text, key, null)) return true;
            if (stemmer is not null && HasWords(text, key, stemmer)) return true;
        }
        return false;
    }

    private static bool HasWords(string text, string key, Stemmer? stemmer)
    {
        string Word(string t, TextSpan w) => stemmer is null ? t.Substring(w.Start, w.Length) : stemmer.Stem(t.Substring(w.Start, w.Length));
        var wanted = TermKey.Words(key).Select(w => Word(key, w)).ToList();
        if (wanted.Count == 0) return false;
        var words = TermKey.Words(text).Select(w => Word(text, w)).ToList();
        for (var i = 0; i + wanted.Count <= words.Count; i++)
            if (wanted.Select((w, k) => w == words[i + k]).All(x => x)) return true;
        return false;
    }

    /// <summary>
    /// Adds the accepted matches to the segments, one segment for each different source and target (its
    /// <see cref="SourceSegment.Location"/> the score, when there is one), and returns each candidate's match segments.
    /// </summary>
    public static Dictionary<TermCandidate, List<int>> AddMatches(List<SourceSegment> segments, IEnumerable<(TermCandidate Candidate, MemoryMatch Match)> accepted)
    {
        var byText = new Dictionary<(string, string), int>();
        for (var i = 0; i < segments.Count; i++)
            if (IsMatch(segments[i])) byText.TryAdd((segments[i].Source, segments[i].Target ?? ""), i);
        var result = new Dictionary<TermCandidate, List<int>>();
        foreach (var (candidate, match) in accepted)
        {
            var src = OneLine(match.Source);
            var tgt = OneLine(match.Target);
            if (!byText.TryGetValue((src, tgt), out var index))
            {
                index = segments.Count;
                var location = match.Score is { } s ? s.ToString("0.#", CultureInfo.InvariantCulture) + "%" : "";
                segments.Add(new SourceSegment(Document, location, src, tgt, SegmentStatus.NoStatus, false));
                byText[(src, tgt)] = index;
            }
            var list = result.TryGetValue(candidate, out var l) ? l : result[candidate] = [];
            if (!list.Contains(index)) list.Add(index);
        }
        return result;
    }

    private static string OneLine(string text) => string.Join(" ", text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>
    /// Pairs the candidates on their match segments (and any translated segments of their own), over all the segments'
    /// targets, and marks the suggestions found as from the translation memory.
    /// </summary>
    public static List<CandidatePairing> Pair(IReadOnlyList<SourceSegment> segments, IReadOnlyList<TermCandidate> candidates,
        IReadOnlyDictionary<TermCandidate, List<int>> matches, CultureInfo target, PairingOptions? options = null, CancellationToken cancel = default)
    {
        var pairings = TermPairing.Pair(segments, candidates, target, options, cancel,
            c => matches.TryGetValue(c, out var list) ? list : []);
        Mark(pairings, segments);
        return pairings;
    }

    /// <summary>Marks the suggestions taken in a match segment as from the translation memory (after the model's step too).</summary>
    public static void Mark(IEnumerable<CandidatePairing> pairings, IReadOnlyList<SourceSegment> segments)
    {
        foreach (var p in pairings)
            foreach (var s in p.Suggestions.Where(s => s.Segments.Any(x => x < segments.Count && IsMatch(segments[x]))))
                s.Methods |= CandidateMethods.Memory;
    }
}
