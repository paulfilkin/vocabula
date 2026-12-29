using System.Globalization;
using Vocabula.Terminology.Search;

namespace Vocabula.Terminology.Extraction;

/// <summary>Which segments of a bilingual source count for pairing (#16).  TMX segments, which have no status, always do.</summary>
public enum PairingSegments
{
    /// <summary>Translated, translation approved and signed off, and locked segments whatever their status.</summary>
    TranslatedOrLocked,
    /// <summary>Translation approved and signed off only.</summary>
    ApprovedOnly,
}

/// <summary>Choices for statistical pairing.</summary>
public sealed record PairingOptions
{
    public PairingSegments Segments { get; init; } = PairingSegments.TranslatedOrLocked;

    /// <summary>The most target suggestions for a source term.</summary>
    public int MaxSuggestions { get; init; } = 3;

    /// <summary>The fewest segments a source term and a target suggestion must share.</summary>
    public int MinCooccurrences { get; init; } = 2;

    /// <summary>The most words in a target suggestion; Chinese has 2 to 6 characters whatever this is.</summary>
    public int MaxWords { get; init; } = 5;
}

/// <summary>
/// A target suggestion for a source term: its shown form (most frequent where they occur together) and forms with
/// counts, the segments the two share, the segments the target occurs in, Dice and logDice (none for a target only the
/// model found), the methods that found it, and the segments where it is taken as the translation (see
/// <see cref="CandidatePairing"/>).
/// </summary>
public sealed class TargetSuggestion
{
    private readonly List<(string Form, int Count)> _forms;

    internal TargetSuggestion(IEnumerable<(string Form, int Count)> forms, int cooccurrences, int targetSegments, double? dice,
        CandidateMethods methods)
    {
        _forms = forms.ToList();
        Cooccurrences = cooccurrences;
        TargetSegments = targetSegments;
        Dice = dice;
        Methods = methods;
    }

    /// <summary>The most frequent form.</summary>
    public string Text => _forms[0].Form;

    public IReadOnlyList<(string Form, int Count)> Forms => _forms;
    public int Cooccurrences { get; }
    public int TargetSegments { get; }
    public double? Dice { get; }
    public double? LogDice => Dice is { } d ? 14 + Math.Log2(d) : null;
    public CandidateMethods Methods { get; internal set; }

    /// <summary>The dictionary form for the termbase, from the model and checked to be one of <see cref="Forms"/>; or null.</summary>
    public string? BaseForm { get; internal set; }

    /// <summary>What goes into the termbase: the base form, or without one the most frequent form.</summary>
    public string Entry => BaseForm ?? Text;

    /// <summary>The segments in which this is the translation.</summary>
    public IReadOnlyList<int> Segments => SegmentList;

    internal List<int> SegmentList { get; } = [];

    /// <summary>Takes a base form the model gave if it is one of the forms in the text (ignoring case); returns whether it was.</summary>
    public bool UseBaseForm(string form)
    {
        if (ModelChecks.FormAmong(form, _forms.Select(f => f.Form)) is not { } found) return false;
        BaseForm = found;
        return true;
    }

    /// <summary>One more segment with this form (a target the model gave).</summary>
    internal void AddForm(string form)
    {
        var i = _forms.FindIndex(f => f.Form == form);
        if (i < 0) _forms.Add((form, 1));
        else _forms[i] = (form, _forms[i].Count + 1);
        _forms.Sort((x, y) => y.Count != x.Count ? y.Count.CompareTo(x.Count) : string.CompareOrdinal(x.Form, y.Form));
    }
}

/// <summary>
/// A source term's pairing (#16): the segments that count, up to three target suggestions by logDice, and across the
/// segments the preferred translation (the suggestion taken in the most segments), its variants (the others taken in
/// at least as many segments as pairing needs), and the segments where none occurs.  The model's targets
/// (<see cref="TermPairing.ApplyModelTargets"/>) replace the statistical choice in the segments it was sent.  With the
/// termbase compared, the termbase's target terms for a known source term and whether the text translates it
/// differently.
/// </summary>
public sealed class CandidatePairing
{
    private readonly List<TargetSuggestion> _suggestions;
    private readonly int _minVariant;

    /// <summary>The fewest segments a variant needs, kept with an extraction (#49).</summary>
    internal int MinVariant => _minVariant;

    internal CandidatePairing(TermCandidate candidate, IReadOnlyList<int> pairedSegments, IReadOnlyList<TargetSuggestion> suggestions, int minVariant)
    {
        Candidate = candidate;
        PairedSegments = pairedSegments;
        _suggestions = suggestions.ToList();
        _minVariant = minVariant;
        Recount();
    }

    /// <summary>Preferred, variants and unmatched segments from the suggestions' segments.</summary>
    internal void Recount()
    {
        var taken = _suggestions.Where(s => s.Segments.Count > 0).OrderByDescending(s => s.Segments.Count).ToList();
        Preferred = taken.FirstOrDefault();
        Variants = taken.Skip(1).Where(s => s.Segments.Count >= _minVariant).ToList();
        var matched = _suggestions.SelectMany(s => s.Segments).ToHashSet();
        Unmatched = PairedSegments.Where(s => !matched.Contains(s)).ToList();
    }

    internal List<TargetSuggestion> SuggestionList => _suggestions;

    public TermCandidate Candidate { get; }

    /// <summary>The segments the source term occurs in that count for pairing.</summary>
    public IReadOnlyList<int> PairedSegments { get; }

    /// <summary>Statistical suggestions best first (logDice, then segments shared, then more words), then the model's own.</summary>
    public IReadOnlyList<TargetSuggestion> Suggestions => _suggestions;

    public TargetSuggestion? Preferred { get; private set; }
    public IReadOnlyList<TargetSuggestion> Variants { get; private set; } = [];

    /// <summary>Segments where none of the suggestions occurs, or where the model said the term isn't translated.</summary>
    public IReadOnlyList<int> Unmatched { get; private set; } = [];

    /// <summary>The text translates the term in more than one way.</summary>
    public bool DifferentTranslations => Variants.Count > 0;

    /// <summary>For a known source term, its entry's terms in the target language (after <see cref="TermPairing.CompareWithTermbase"/>).</summary>
    public IReadOnlyList<ListedTerm> KnownTargets { get; internal set; } = [];

    /// <summary>The term is known with target terms, and the preferred translation is none of them: "different translation?".</summary>
    public bool DifferentFromTermbase { get; internal set; }
}

/// <summary>
/// Pairs source terms with target terms by statistics over aligned segments (#16): the target side's word sequences
/// are counted as candidates are (<see cref="GramCounter"/>, by segment, at least <see cref="PairingOptions.MinCooccurrences"/>
/// segments), and each source term is scored against the target sequences in its segments by Dice (2 × shared
/// segments / (source segments + target segments)) and logDice (14 + log2 Dice; 14 at most).  Each segment is taken
/// to translate the term with the best-scored suggestion that occurs in it, which gives the preferred translation and
/// its variants.  A suggestion inside a longer one that occurs in most of the same segments gives way to it.  Rare terms
/// get few or weak suggestions; the model's step (#16, slice 4) checks and adds to them.
/// </summary>
public static class TermPairing
{
    /// <summary>The share of a shorter suggestion's segments a longer one holding it must have to replace it.</summary>
    internal const double Covered = 0.8;

    /// <summary>Whether a segment counts for pairing: it has a target and a status that counts, or is locked.</summary>
    public static bool Counts(SourceSegment segment, PairingSegments which) =>
        segment.Target is not null && (segment.Status switch
        {
            SegmentStatus.NoStatus or SegmentStatus.TranslationApproved or SegmentStatus.SignedOff => true,
            SegmentStatus.Translated => which == PairingSegments.TranslatedOrLocked,
            _ => false,
        } || which == PairingSegments.TranslatedOrLocked && segment.Locked);

    /// <summary>
    /// Pairs the candidates, found in <paramref name="segments"/> (their occurrences index that list), with target
    /// suggestions, in the order given.  <paramref name="alsoIn"/> gives a candidate's other segments, such as its
    /// translation memory matches (#64).
    /// </summary>
    public static List<CandidatePairing> Pair(IReadOnlyList<SourceSegment> segments, IReadOnlyList<TermCandidate> candidates,
        CultureInfo target, PairingOptions? options = null, CancellationToken cancel = default, Func<TermCandidate, IEnumerable<int>>? alsoIn = null)
    {
        options ??= new PairingOptions();
        var minShared = Math.Max(1, options.MinCooccurrences);
        var counts = segments.Select(s => Counts(s, options.Segments)).ToArray();
        var texts = segments.Select((s, i) => counts[i] ? s.Target! : "").ToList();
        var counter = GramCounter.Count(texts, target, options.MaxWords, minShared, perSegment: true, cancel);
        var side = new TargetSide(counter, segments.Count, cancel);

        var preferLonger = StopWords.For(target).Count > 0;
        var result = new CandidatePairing[candidates.Count];
        Parallel.For(0, candidates.Count, new ParallelOptions { CancellationToken = cancel }, c =>
        {
            var candidate = candidates[c];
            var paired = candidate.Occurrences.Select(o => o.Segment).Concat(alsoIn?.Invoke(candidate) ?? [])
                .Where(s => s >= 0 && s < counts.Length && counts[s]).Distinct().Order().ToList();
            result[c] = new CandidatePairing(candidate, paired,
                paired.Count < minShared ? [] : Suggest(paired, side, texts, options.MaxSuggestions, minShared, preferLonger), minShared);
        });
        return [.. result];
    }

    /// <summary>
    /// The target side's sequences: each numbered, with the number of segments it occurs in, and each segment's
    /// sequences as (number, start, length) triples in one array, which keeps large files small in memory.
    /// </summary>
    private sealed class TargetSide
    {
        public readonly NGram[] Grams;
        public readonly int[] Frequency;
        public readonly int[]?[] InSegment;
        public readonly Vocabulary Vocabulary;

        public TargetSide(GramCounter counter, int segmentCount, CancellationToken cancel)
        {
            Vocabulary = counter.Vocabulary;
            Grams = new NGram[counter.Candidates.Count];
            Frequency = new int[Grams.Length];
            var ids = new Dictionary<NGram, int>(Grams.Length);
            foreach (var (gram, count) in counter.Candidates)
            {
                Frequency[ids.Count] = count;
                Grams[ids.Count] = gram;
                ids[gram] = ids.Count;
            }
            var lists = new List<int>?[segmentCount];
            foreach (var (gram, segment, start, length) in counter.Occurrences(cancel))
            {
                var list = lists[segment] ??= [];
                list.Add(ids[gram]);
                list.Add(start);
                list.Add(length);
            }
            counter.ReleaseChunks();
            InSegment = lists.Select(l => l?.ToArray()).ToArray();
        }
    }

    private static List<TargetSuggestion> Suggest(List<int> paired, TargetSide side, List<string> texts, int max, int minShared,
        bool preferLonger)
    {
        var shared = new Dictionary<int, int>();
        var seen = new HashSet<int>();
        foreach (var s in paired)
        {
            if (side.InSegment[s] is not { } here) continue;
            seen.Clear();
            for (var i = 0; i < here.Length; i += 3)
                if (seen.Add(here[i])) shared[here[i]] = shared.GetValueOrDefault(here[i]) + 1;
        }

        var best = shared.Where(p => p.Value >= minShared)
            .Select(p => (Id: p.Key, Gram: side.Grams[p.Key], Shared: p.Value, Dice: 2.0 * p.Value / (paired.Count + side.Frequency[p.Key])))
            .OrderByDescending(x => x.Dice).ThenByDescending(x => x.Shared).ThenByDescending(x => x.Gram.Length)
            .ThenBy(x => side.Vocabulary.Key(x.Gram), StringComparer.Ordinal)
            .Take(Math.Max(1, max) * 4).ToList();

        // Dice scores a part of a translation about as well as the whole (Cue for Version Cue): a suggestion inside a
        // longer one is dropped where at least this share of the segments it shares with the term hold the longer one.
        best = best.Where(x => !best.Any(longer => longer.Gram.Length > x.Gram.Length && longer.Gram.Contains(x.Gram)
                && longer.Shared >= Covered * x.Shared))
            .Take(Math.Max(1, max)).ToList();

        // Each segment's translation: the best-scored suggestion in it, or, in a language with stop words, a longer
        // suggestion in it that holds that one (Mac OS rather than OS).  Without stop words the longer one may only add
        // a function word (של Version Cue, "of Version Cue").  Forms from every segment the two share.
        var taken = best.Select(_ => new List<int>()).ToList();
        var forms = best.Select(_ => new Dictionary<string, int>(StringComparer.Ordinal)).ToList();
        var present = new bool[best.Count];
        foreach (var s in paired)
        {
            var here = side.InSegment[s] ?? [];
            for (var b = 0; b < best.Count; b++)
            {
                present[b] = false;
                for (var i = 0; i < here.Length; i += 3)
                {
                    if (here[i] != best[b].Id) continue;
                    var form = texts[s].Substring(here[i + 1], here[i + 2]);
                    forms[b][form] = forms[b].GetValueOrDefault(form) + 1;
                    present[b] = true;
                }
            }
            var first = Array.IndexOf(present, true);
            if (first < 0) continue;
            for (var b = 0; b < best.Count && preferLonger; b++)
                if (present[b] && best[b].Gram.Length > best[first].Gram.Length && best[b].Gram.Contains(best[first].Gram))
                    first = b;
            taken[first].Add(s);
        }

        var suggestions = new List<TargetSuggestion>();
        for (var b = 0; b < best.Count; b++)
        {
            var ordered = forms[b].OrderByDescending(f => f.Value).ThenBy(f => f.Key.Count(char.IsUpper)).ThenBy(f => f.Key, StringComparer.Ordinal)
                .Select(f => (f.Key, f.Value)).ToList();
            var suggestion = new TargetSuggestion(ordered, best[b].Shared, side.Frequency[best[b].Id], best[b].Dice, CandidateMethods.Statistics);
            suggestion.SegmentList.AddRange(taken[b]);
            suggestions.Add(suggestion);
        }
        return suggestions;
    }

    /// <summary>
    /// The segments of a term to send the model for its targets, at most <paramref name="max"/>: those where no
    /// suggestion occurs first, then the variants', then the rest, each group spread through the source.
    /// </summary>
    public static List<int> SegmentsForModel(CandidatePairing pairing, int max)
    {
        var chosen = new List<int>();
        var variants = pairing.Variants.SelectMany(v => v.Segments).ToHashSet();
        var unmatched = pairing.Unmatched.ToHashSet();
        foreach (var group in new[]
                 {
                     pairing.PairedSegments.Where(unmatched.Contains).ToList(),
                     pairing.PairedSegments.Where(variants.Contains).ToList(),
                     pairing.PairedSegments.Where(s => !unmatched.Contains(s) && !variants.Contains(s)).ToList(),
                 })
        {
            if (chosen.Count >= max) break;
            chosen.AddRange(ModelSample.Spread(group, max - chosen.Count));
        }
        return chosen;
    }

    /// <summary>
    /// The model's targets for a term (#16): for each segment it was sent, the exact text in the target that translates
    /// the term, or null where the target doesn't.  A text that isn't in that segment's target (<see cref="ModelChecks.FindIn"/>)
    /// is dropped and the statistical choice stays.  A text that is a form of a suggestion confirms it; another becomes
    /// a suggestion of the model's own.  The segment then goes to that suggestion, or to none for null, and the
    /// preferred translation and variants are worked out again.  Returns how many were dropped.
    /// </summary>
    public static int ApplyModelTargets(CandidatePairing pairing, IReadOnlyList<SourceSegment> segments, CultureInfo target,
        IEnumerable<(int Segment, string? Target)> answers)
    {
        var dropped = 0;
        var paired = pairing.PairedSegments.ToHashSet();
        string Key(string text) => TermKey.Fold(text, target, matchAccents: true, compact: false).Text;
        foreach (var (segment, text) in answers)
        {
            if (!paired.Contains(segment)) { dropped++; continue; }
            TargetSuggestion? chosen = null;
            if (text is not null)
            {
                if (ModelChecks.FindIn(segments[segment].Target ?? "", text) is not { } found) { dropped++; continue; }
                var key = Key(found);
                chosen = pairing.SuggestionList.FirstOrDefault(s => s.Forms.Any(f => Key(f.Form) == key));
                if (chosen is null)
                {
                    chosen = new TargetSuggestion([(found, 0)], 0, 0, null, CandidateMethods.Model);
                    pairing.SuggestionList.Add(chosen);
                }
                chosen.Methods |= CandidateMethods.Model;
                if (chosen.Methods == CandidateMethods.Model) chosen.AddForm(found);
            }
            foreach (var s in pairing.SuggestionList) s.SegmentList.Remove(segment);
            chosen?.SegmentList.Add(segment);
        }
        foreach (var s in pairing.SuggestionList) s.SegmentList.Sort();
        pairing.Recount();
        return dropped;
    }

    /// <summary>
    /// For each known source term (<see cref="TermCandidate.Known"/>), finds its entry's terms in the target language
    /// and whether the preferred translation is one of them (<see cref="SearchIndex.FindSame"/> on the target terms).
    /// </summary>
    public static void CompareWithTermbase(IEnumerable<CandidatePairing> pairings, TermList targetTerms)
    {
        var byEntry = targetTerms.All.GroupBy(t => t.EntryId).ToDictionary(g => g.Key, g => (IReadOnlyList<ListedTerm>)g.ToList());
        var index = targetTerms.SearchIndex(matchAccents: false);
        foreach (var pairing in pairings)
        {
            if (pairing.Candidate.Known is not { } known || !byEntry.TryGetValue(known.EntryId, out var targets))
            {
                pairing.KnownTargets = [];
                pairing.DifferentFromTermbase = false;
                continue;
            }
            pairing.KnownTargets = targets;
            pairing.DifferentFromTermbase = pairing.Preferred is { } preferred
                && !index.FormsLike(preferred.Text, preferred.Forms).Any(f => index.FindSame(f) is { } same && same.EntryId == known.EntryId);
        }
    }
}
