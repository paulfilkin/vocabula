namespace Vocabula.Terminology.Search;

/// <summary>How a search matches.  The values are saved by name in settings, so they are only ever added to.</summary>
public enum SearchMode
{
    /// <summary>Terms that start with the text, ignoring case; <c>*</c> stands for any letters and <c>?</c> for one.
    /// Shown as "Starts with".</summary>
    Normal,

    /// <summary>Terms equal to the text, ignoring case.</summary>
    Exact,

    /// <summary>Terms similar to the text word by word, scored 0 to 100 (<see cref="Fuzzy"/>), best first.</summary>
    Fuzzy,

    /// <summary>Terms containing the words, and entries whose fields contain the text.</summary>
    FullText,

    /// <summary>Every way at once, the hits ranked by how closely they match (<see cref="MatchKind"/>, #64).</summary>
    BestMatch,

    /// <summary>Terms with every word of the text in some form: the same stem by the language's stemmer, or the
    /// same word where the language has none.</summary>
    Linguistic,

    /// <summary>Terms a regular expression matches, ignoring case (as batch changes' patterns, #51).</summary>
    Pattern,
}

/// <summary>How a hit matched, in the order hits are ranked (#64).</summary>
public enum MatchKind
{
    /// <summary>The whole term, folded (case, accents, spaces and hyphens: <see cref="TermKey"/>).</summary>
    Exact,
    /// <summary>The same words in another form (<c>printers</c> for <c>printer</c>).</summary>
    WordForm,
    /// <summary>The term starts with the text.</summary>
    StartsWith,
    /// <summary>The term has every word of the text, in any order.</summary>
    Words,
    /// <summary>The text is inside the term, such as part of a compound (<c>Laserdrucker</c> for <c>Drucker</c>).</summary>
    Contains,
    /// <summary>The term has every word of the text in some form among others.</summary>
    WordFormWithin,
    /// <summary>Spelt nearly the same, with a score.</summary>
    Similar,
    /// <summary>A field of the entry contains the text (full text).</summary>
    Field,
    /// <summary>A regular expression matched.</summary>
    Pattern,
}

/// <summary>A search of one index.</summary>
public sealed record SearchQuery(string Text, long IndexId)
{
    public SearchMode Mode { get; init; } = SearchMode.Normal;

    /// <summary>The most hits returned; 25 by default.</summary>
    public int MaxHits { get; init; } = 25;

    /// <summary>The lowest fuzzy score that counts as a hit.</summary>
    public int MinimumScore { get; init; } = Fuzzy.DefaultMinimum;

    /// <summary>When set, only entries that have a term in this index are hits.</summary>
    public long? TargetIndexId { get; init; }

    /// <summary>When set, only these entries are hits: those of a filter (#53).</summary>
    public IReadOnlySet<int>? Entries { get; init; }

    /// <summary>Whether accents count in Best match, Linguistic and Fuzzy (Exact and Starts with compare by the
    /// language's rules, where accents always count).</summary>
    public bool MatchAccents { get; init; }

    /// <summary>When set, these indexes are searched instead of <see cref="IndexId"/> alone (every language, #64), and
    /// the hits merged; <see cref="IndexId"/>'s language still orders them.</summary>
    public IReadOnlyList<long>? IndexIds { get; init; }
}

/// <summary>
/// One hit: the entry, the term that matched (or, for a field match, the entry's first term in the searched index),
/// the score, and for a field match the field's name and its text.  <see cref="Match"/> says how it matched and
/// <see cref="Highlights"/> which parts of the term (#64).
/// </summary>
public sealed record SearchHit(int EntryId, long TermId, string Term, int Score)
{
    public string? FieldName { get; init; }
    public string? FieldText { get; init; }

    /// <summary>The index searched.</summary>
    public long IndexId { get; init; }

    public MatchKind Match { get; init; } = MatchKind.Exact;

    /// <summary>The parts of <see cref="Term"/> that matched, in order, not overlapping.</summary>
    public IReadOnlyList<TextSpan> Highlights { get; init; } = [];
}

/// <summary>The order of hits, within a termbase and when hits of several indexes or termbases are merged.</summary>
public static class SearchRanking
{
    /// <summary>Whether a mode's hits go best first rather than alphabetically.</summary>
    public static bool IsRanked(SearchMode mode) => mode is SearchMode.BestMatch or SearchMode.Fuzzy or SearchMode.Linguistic;

    /// <summary>
    /// Ranked: by how they matched, then score, then shorter terms first, then alphabetically.  Otherwise
    /// alphabetically, with field hits after term hits.
    /// </summary>
    public static IOrderedEnumerable<T> Order<T>(IEnumerable<T> items, Func<T, SearchHit> hit, SearchMode mode, StringComparer comparer) =>
        IsRanked(mode)
            ? items.OrderBy(i => hit(i).Match).ThenByDescending(i => hit(i).Score).ThenBy(i => hit(i).Term.Length).ThenBy(i => hit(i).Term, comparer)
            : items.OrderBy(i => hit(i).FieldName is not null).ThenBy(i => hit(i).Term, comparer);
}
