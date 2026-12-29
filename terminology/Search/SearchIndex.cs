using System.Globalization;
using Vocabula.Terminology.Search.Stemming;

namespace Vocabula.Terminology.Search;

/// <summary>A term matched by a search of a <see cref="SearchIndex"/>: its place in the list and how it matched.</summary>
public readonly record struct IndexMatch(int Position, MatchKind Kind, int Score, IReadOnlyList<TextSpan> Highlights);

/// <summary>
/// The terms of a <see cref="TermList"/> worked out once for matching (#64): each term folded and compact
/// (<see cref="TermKey"/>), and its words folded and stemmed by the language's stemmer, with a table from each word to
/// the terms that have it.  Built when the list is first searched and kept with the list.
/// </summary>
public sealed class SearchIndex
{
    private readonly record struct Word(string Folded, string Stem, TextSpan Span);

    private readonly record struct Term(FoldedText Compact, Word[] Words);

    /// <summary>A term that has a word, and which of its words.</summary>
    private readonly record struct Posting(int Position, int Word);

    private readonly TermList _list;
    private readonly Term[] _terms;
    private readonly Dictionary<string, List<Posting>> _words = new(StringComparer.Ordinal);
    private Dictionary<long, int>? _byTermId;

    internal SearchIndex(TermList list, bool matchAccents)
    {
        _list = list;
        MatchAccents = matchAccents;
        Stemmer = Stemmers.For(list.Culture);
        _terms = new Term[list.Count];
        for (var p = 0; p < list.Count; p++)
        {
            var text = list[p].Text;
            var words = WordsOf(text);
            _terms[p] = new Term(TermKey.Fold(text, list.Culture, matchAccents, compact: true), words);
            for (var w = 0; w < words.Length; w++)
            {
                if (!_words.TryGetValue(words[w].Folded, out var postings)) _words[words[w].Folded] = postings = [];
                postings.Add(new Posting(p, w));
            }
        }
    }

    public bool MatchAccents { get; }

    /// <summary>The language's stemmer, or null.</summary>
    public Stemmer? Stemmer { get; }

    private Word[] WordsOf(string text)
    {
        var spans = TermKey.Words(text);
        var words = new Word[spans.Count];
        for (var i = 0; i < spans.Count; i++)
        {
            var original = text.Substring(spans[i].Start, spans[i].Length);
            var folded = TermKey.Fold(original, _list.Culture, MatchAccents, compact: false).Text;
            var stem = folded;
            if (Stemmer is not null)
            {
                // Stemmers work on the word in lower case with its accents; the stem is then folded like the word.
                var lower = _list.Culture.TextInfo.ToLower(original.Normalize(System.Text.NormalizationForm.FormKC));
                stem = TermKey.Fold(Stemmer.Stem(lower), _list.Culture, MatchAccents, compact: false).Text;
            }
            words[i] = new Word(folded, stem, spans[i]);
        }
        return words;
    }

    private Dictionary<string, List<int>>? _byCompact, _byStems;

    /// <summary>
    /// The term that is the text, folded (<see cref="MatchKind.Exact"/>), or has the same words in another form in the
    /// same order (stricter than <see cref="MatchKind.WordForm"/>, which takes any order), or null.  A term in capitals
    /// (AIDS) isn't a word with the same letters or stem (aid), nor the other way round (<see cref="Capitals"/>, #153).
    /// For leaving out candidate terms that are already known (#16); a lookup, not a search through every term.
    /// </summary>
    public ListedTerm? FindSame(string text)
    {
        if (_byCompact is null)
        {
            var byCompact = new Dictionary<string, List<int>>(StringComparer.Ordinal);
            var byStems = new Dictionary<string, List<int>>(StringComparer.Ordinal);
            for (var p = 0; p < _terms.Length; p++)
            {
                Add(byCompact, _terms[p].Compact.Text, p);
                if (_terms[p].Words.Length > 0) Add(byStems, StemKey(_terms[p].Words), p);
            }
            _byStems = byStems;
            _byCompact = byCompact;
        }
        var compact = TermKey.Fold(text, _list.Culture, MatchAccents, compact: true).Text;
        if (compact.Length == 0) return null;
        if (_byCompact.TryGetValue(compact, out var positions)
            && First(positions, term => Capitals.CompareFolded(term, text, _list.Culture, MatchAccents)) is { } same) return same;
        var words = WordsOf(text);
        return words.Length > 0 && _byStems!.TryGetValue(StemKey(words), out positions)
            ? First(positions, term => Capitals.CompareStemmed(term, text, _list.Culture, MatchAccents)) : null;

        static void Add(Dictionary<string, List<int>> table, string key, int position)
        {
            if (!table.TryGetValue(key, out var at)) table[key] = at = [];
            at.Add(position);
        }
    }

    /// <summary>The first of these terms whose capitals go with the text's, one in the same capitals before the others.</summary>
    private ListedTerm? First(List<int> positions, Func<string, CapitalsMatch> compare)
    {
        ListedTerm? plain = null;
        foreach (var position in positions)
        {
            var match = compare(_list[position].Text);
            if (match == CapitalsMatch.InCapitals) return _list[position];
            if (match == CapitalsMatch.Plain) plain ??= _list[position];
        }
        return plain;
    }

    /// <summary>
    /// A candidate's forms to look up, given the one it is shown in: a text's "aid" and "AIDS" are forms of one
    /// candidate, and the form shown decides which of the two it is (#153).
    /// </summary>
    internal IEnumerable<string> FormsLike(string shown, IEnumerable<(string Form, int Count)> forms) =>
        forms.Select(f => f.Form).Where(f => f == shown || Capitals.CompareStemmed(shown, f, _list.Culture, MatchAccents) != CapitalsMatch.Different);

    private static string StemKey(Word[] words) => string.Join(' ', words.Select(w => w.Stem));

    /// <summary>The searched text worked out as a term is.</summary>
    private sealed class Query
    {
        public required string Compact { get; init; }
        public required string[] Words { get; init; }
        public required string[] Stems { get; init; }
        public required int ContainsFrom { get; init; }
    }

    private Query Prepare(string text)
    {
        var words = WordsOf(text);
        return new Query
        {
            Compact = TermKey.Fold(text, _list.Culture, MatchAccents, compact: true).Text,
            Words = words.Select(w => w.Folded).Distinct().ToArray(),
            Stems = words.Select(w => w.Stem).Distinct().ToArray(),
            // Inside a term only from three letters, so short words don't match everywhere; any length in scripts
            // written without spaces.
            ContainsFrom = TermKey.HasUnspacedScript(text) ? 1 : 3,
        };
    }

    /// <summary>
    /// Best match: every term in its best tier (exact, same words in another form, starts with, has the words,
    /// contains the text, has a form of the words, similar), similar terms scoring at least <paramref name="minimum"/>.
    /// </summary>
    public List<IndexMatch> BestMatch(string text, int minimum)
    {
        var q = Prepare(text);
        if (q.Compact.Length == 0) return [];
        var hits = new List<IndexMatch>();
        var tiered = new HashSet<int>();
        for (var p = 0; p < _terms.Length; p++)
        {
            var m = Tier(p, q);
            if (m is null) continue;
            hits.Add(m.Value);
            tiered.Add(p);
        }
        hits.AddRange(Similar(q, minimum, tiered));
        return hits;
    }

    private IndexMatch? Tier(int p, Query q)
    {
        var t = _terms[p];
        var compact = t.Compact.Text;
        if (compact == q.Compact) return new IndexMatch(p, MatchKind.Exact, 100, [t.Compact.Whole]);
        var forms = q.Words.Length > 0 && Stemmer is not null && AllIn(q.Stems, t.Words, stems: true);
        // The same words in another order are "has the words", below; another form of them ranks next to exact.
        var same = q.Words.Length > 0 && AllIn(q.Words, t.Words, stems: false);
        if (forms && !same && t.Words.Length == q.Words.Length)
            return new IndexMatch(p, MatchKind.WordForm, 100, Spans(t.Words, q.Stems, stems: true));
        if (compact.StartsWith(q.Compact, StringComparison.Ordinal))
            return new IndexMatch(p, MatchKind.StartsWith, 100, [t.Compact.Original(0, q.Compact.Length)]);
        if (same)
            return new IndexMatch(p, MatchKind.Words, 100, Spans(t.Words, q.Words, stems: false));
        if (q.Compact.Length >= q.ContainsFrom && compact.IndexOf(q.Compact, StringComparison.Ordinal) is var at and >= 0)
            return new IndexMatch(p, MatchKind.Contains, 100, [t.Compact.Original(at, q.Compact.Length)]);
        if (forms) return new IndexMatch(p, MatchKind.WordFormWithin, 100, Spans(t.Words, q.Stems, stems: true));
        return null;
    }

    /// <summary>
    /// Linguistic: terms with every word of the text in some form (by stem; by the word itself where the language has
    /// no stemmer).
    /// </summary>
    public List<IndexMatch> Linguistic(string text)
    {
        var q = Prepare(text);
        var hits = new List<IndexMatch>();
        if (q.Words.Length == 0) return hits;
        var useStems = Stemmer is not null;
        var keys = useStems ? q.Stems : q.Words;
        for (var p = 0; p < _terms.Length; p++)
        {
            var t = _terms[p];
            if (!AllIn(keys, t.Words, useStems)) continue;
            var same = AllIn(q.Words, t.Words, stems: false);
            var kind = same
                ? t.Words.Length == q.Words.Length ? MatchKind.Exact : MatchKind.Words
                : t.Words.Length == q.Words.Length ? MatchKind.WordForm : MatchKind.WordFormWithin;
            hits.Add(new IndexMatch(p, kind, 100, Spans(t.Words, keys, useStems)));
        }
        return hits;
    }

    /// <summary>Fuzzy: every term scored word by word against the text, those at <paramref name="minimum"/> or more.</summary>
    public List<IndexMatch> Fuzzy(string text, int minimum)
    {
        var q = Prepare(text);
        return q.Compact.Length == 0 ? [] : Similar(q, minimum, null);
    }

    /// <summary>
    /// Terms spelt like the text, word by word so word order doesn't matter: each word of the text takes the best score
    /// of the term's words (<see cref="Search.Fuzzy.Score"/>), the term's score is their average, less 2 for each word
    /// the term has beyond the text's.  100 only for a term that is the text, folded.
    /// </summary>
    private List<IndexMatch> Similar(Query q, int minimum, HashSet<int>? skip)
    {
        // A text without words (only punctuation) is scored whole.
        var words = q.Words.Length > 0 ? q.Words : [q.Compact];
        var best = new Dictionary<int, (int Score, int Word)[]>();
        foreach (var (word, postings) in _words)
        {
            for (var qi = 0; qi < words.Length; qi++)
            {
                var score = WordScore(words[qi], word);
                if (score < 50) continue;
                foreach (var posting in postings)
                {
                    if (skip is not null && skip.Contains(posting.Position)) continue;
                    if (!best.TryGetValue(posting.Position, out var scores)) best[posting.Position] = scores = new (int, int)[words.Length];
                    if (score > scores[qi].Score) scores[qi] = (score, posting.Word);
                }
            }
        }

        var hits = new List<IndexMatch>();
        foreach (var (p, scores) in best)
        {
            var t = _terms[p];
            int score;
            if (t.Compact.Text == q.Compact) score = 100;
            else
            {
                var average = scores.Average(s => s.Score);
                var extra = Math.Max(0, t.Words.Length - words.Length);
                score = Math.Clamp((int)Math.Round(average) - 2 * extra, 0, 99);
            }
            if (score < minimum) continue;
            var spans = scores.Where(s => s.Score > 0).Select(s => t.Words[s.Word].Span).Distinct().OrderBy(s => s.Start).ToList();
            hits.Add(new IndexMatch(p, score == 100 ? MatchKind.Exact : MatchKind.Similar, score, spans));
        }
        return hits;
    }

    /// <summary><see cref="Search.Fuzzy.Score"/>, skipping words too far apart in length to score.</summary>
    private static int WordScore(string a, string b)
    {
        if (a == b) return 100;
        var shorter = Math.Min(a.Length, b.Length);
        var longer = Math.Max(a.Length, b.Length);
        return shorter * 2 < longer ? 0 : Search.Fuzzy.Score(a, b);
    }

    private static bool AllIn(string[] keys, Word[] words, bool stems)
    {
        foreach (var k in keys)
        {
            var found = false;
            foreach (var w in words)
                if ((stems ? w.Stem : w.Folded) == k) { found = true; break; }
            if (!found) return false;
        }
        return true;
    }

    private static List<TextSpan> Spans(Word[] words, string[] keys, bool stems) =>
        words.Where(w => keys.Contains(stems ? w.Stem : w.Folded)).Select(w => w.Span).ToList();

    /// <summary>The term's words that are words of the text, folded: highlights for full-text hits.</summary>
    public IReadOnlyList<TextSpan> WordHighlights(long termId, string text)
    {
        var byId = LazyInitializer.EnsureInitialized(ref _byTermId, () =>
        {
            var d = new Dictionary<long, int>(_terms.Length);
            for (var p = 0; p < _terms.Length; p++) d[_list[p].TermId] = p;
            return d;
        });
        if (!byId.TryGetValue(termId, out var position)) return [];
        var q = Prepare(text);
        return Spans(_terms[position].Words, q.Words, stems: false);
    }
}
