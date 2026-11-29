using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using Vocabula.Terminology.Languages;
using Vocabula.Terminology.Search;

namespace Vocabula.Terminology.Storage;

/// <summary>Browsing and searching a .ttb termbase.</summary>
public sealed partial class TtbTermbase
{
    private readonly Dictionary<long, TermList> _lists = [];
    private long _dataVersion = -1;

    /// <summary>
    /// The browse list of an index, sorted for its language.  Built on first use and kept until the termbase changes,
    /// whether through Vocabula or another program.
    /// </summary>
    public TermList TermList(long indexId)
    {
        lock (_gate)
        {
            // data_version changes when another connection commits; our own writes clear the lists themselves.
            var version = Scalar<long>(_connection, "PRAGMA data_version");
            if (version != _dataVersion)
            {
                _lists.Clear();
                _dataVersion = version;
            }
            if (_lists.TryGetValue(indexId, out var list)) return list;

            var index = _indexes.FirstOrDefault(i => i.Id == indexId) ?? throw new ArgumentException($"There is no index {indexId}.", nameof(indexId));
            var culture = MultiTermLocales.ToCulture(index.Locale) ?? System.Globalization.CultureInfo.InvariantCulture;
            var terms = Query(_connection, "SELECT TermText, TermId, ConceptId FROM mtTerms WHERE IndexId = $i",
                r => new ListedTerm(r.GetString(0), r.GetInt64(1), r.GetInt32(2)), ("$i", indexId));
            list = new TermList(terms, culture);
            _lists[indexId] = list;
            return list;
        }
    }

    /// <summary>Forgets the browse lists after a write.</summary>
    private void TermsChanged()
    {
        _lists.Clear();
        Written?.Invoke();
    }

    /// <summary>After an entry is added, saved or deleted through this object, on the thread that did it.</summary>
    public event Action? Written;

    /// <summary>
    /// Searches one index, or with <see cref="SearchQuery.IndexIds"/> several, merged.  Hits are best first for Best
    /// match, Linguistic and Fuzzy (<see cref="SearchRanking"/>), otherwise alphabetical.  A pattern that isn't a valid
    /// regular expression throws <see cref="ArgumentException"/> (<see cref="BatchMatch.PatternError"/> says where).
    /// </summary>
    public List<SearchHit> Search(SearchQuery query)
    {
        if (query.IndexIds is { } ids)
        {
            var merged = ids.SelectMany(id => Search(query with { IndexId = id, IndexIds = null })).ToList();
            return SearchRanking.Order(merged, h => h, query.Mode, TermList(query.IndexId).Comparer).Take(query.MaxHits).ToList();
        }

        var text = query.Text.Trim();
        if (text.Length == 0) return [];
        var list = TermList(query.IndexId);

        IEnumerable<SearchHit> hits = query.Mode switch
        {
            SearchMode.Exact => list.StartingWith(text)
                .Where(t => list.Comparer.Equals(t.Text, text))
                .Select(t => new SearchHit(t.EntryId, t.TermId, t.Text, 100) { Highlights = [new TextSpan(0, t.Text.Length)] }),
            SearchMode.Normal when HasWildcard(text) => Wildcard(list, text),
            SearchMode.Normal => list.StartingWith(text).Select(t => new SearchHit(t.EntryId, t.TermId, t.Text, 100)
            {
                Match = MatchKind.StartsWith,
                Highlights = list.Culture.CompareInfo.IsPrefix(t.Text, text, System.Globalization.CompareOptions.IgnoreCase, out var length) ? [new TextSpan(0, length)] : [],
            }),
            SearchMode.Fuzzy => Indexed(list, list.SearchIndex(query.MatchAccents).Fuzzy(text, query.MinimumScore)),
            SearchMode.BestMatch => Indexed(list, list.SearchIndex(query.MatchAccents).BestMatch(text, query.MinimumScore)),
            SearchMode.Linguistic => Indexed(list, list.SearchIndex(query.MatchAccents).Linguistic(text)),
            SearchMode.FullText => FullText(list, query.IndexId, text),
            SearchMode.Pattern => PatternHits(list, text),
            _ => [],
        };

        if (query.TargetIndexId is long target)
        {
            var withTarget = EntriesWithTerms(target);
            hits = hits.Where(h => withTarget.Contains(h.EntryId));
        }
        if (query.Entries is { } entries) hits = hits.Where(h => entries.Contains(h.EntryId));
        if (SearchRanking.IsRanked(query.Mode)) hits = SearchRanking.Order(hits, h => h, query.Mode, list.Comparer);
        return hits.Take(query.MaxHits).Select(h => h with { IndexId = query.IndexId }).ToList();
    }

    private static IEnumerable<SearchHit> Indexed(TermList list, IEnumerable<IndexMatch> matches) =>
        matches.Select(m =>
        {
            var t = list[m.Position];
            return new SearchHit(t.EntryId, t.TermId, t.Text, m.Score) { Match = m.Kind, Highlights = m.Highlights };
        });

    /// <summary>Terms a regular expression matches, ignoring case, with where it first matched.  A term on which the
    /// pattern runs too long counts as not matched.</summary>
    private static IEnumerable<SearchHit> PatternHits(TermList list, string pattern)
    {
        var matcher = new BatchMatcher(new BatchMatch(MatchMode.Pattern, pattern));
        foreach (var t in list.All)
        {
            TextSpan? found;
            try { found = matcher.Find(t.Text); }
            catch (RegexMatchTimeoutException) { continue; }
            if (found is { } span)
                yield return new SearchHit(t.EntryId, t.TermId, t.Text, 100) { Match = MatchKind.Pattern, Highlights = span.Length > 0 ? [span] : [] };
        }
    }

    private static bool HasWildcard(string text) => text.IndexOfAny(['*', '?']) >= 0;

    /// <summary>
    /// <c>*</c> any letters, <c>?</c> one letter, the whole term matched ignoring case.  A pattern ending in a letter
    /// still means "starts with", as a normal search does.  When the pattern starts with letters, only the terms
    /// starting with them are tried.
    /// </summary>
    private static IEnumerable<SearchHit> Wildcard(TermList list, string pattern)
    {
        var regex = new StringBuilder("^");
        foreach (var ch in pattern)
            regex.Append(ch switch { '*' => ".*", '?' => ".", _ => Regex.Escape(ch.ToString()) });
        if (pattern[^1] is not ('*' or '?')) regex.Append(".*");
        regex.Append('$');
        var re = new Regex(regex.ToString(), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline);

        var lead = pattern[..pattern.IndexOfAny(['*', '?'])];
        var candidates = lead.Length > 0 ? list.StartingWith(lead) : list.All;
        return candidates.Where(t => re.IsMatch(t.Text)).Select(t => new SearchHit(t.EntryId, t.TermId, t.Text, 100) { Match = MatchKind.StartsWith });
    }

    /// <summary>
    /// Terms of the index that contain every word of the text (the full-text index, which ignores case but not
    /// accents), then entries whose fields contain the text (ignoring case in the language's letters).
    /// </summary>
    private IEnumerable<SearchHit> FullText(TermList list, long indexId, string text)
    {
        var hits = new List<SearchHit>();
        var seen = new HashSet<int>();
        var words = Regex.Matches(text, @"[\p{L}\p{N}]+").Select(m => m.Value).ToList();

        lock (_gate)
        {
            if (words.Count > 0)
            {
                var match = string.Join(" AND ", words.Select(w => "\"" + w.Replace("\"", "\"\"") + "\""));
                var termHits = Query(_connection,
                    "SELECT t.TermText, t.TermId, t.ConceptId FROM terms_fts f JOIN mtTerms t ON t.TermId = f.rowid WHERE terms_fts MATCH $m AND t.IndexId = $i",
                    r => new ListedTerm(r.GetString(0), r.GetInt64(1), r.GetInt32(2)), ("$m", match), ("$i", indexId));
                var index = list.SearchIndex(false);
                foreach (var t in termHits.OrderBy(t => t.Text, list.Comparer))
                {
                    hits.Add(new SearchHit(t.EntryId, t.TermId, t.Text, 100) { Match = MatchKind.Words, Highlights = index.WordHighlights(t.TermId, text) });
                    seen.Add(t.EntryId);
                }
            }

            // Fields: SQLite's LIKE only folds ASCII case, so the test is a function that uses the language's rules.
            var compare = list.Culture.CompareInfo;
            _connection.CreateFunction("vocabula_contains", (string? value, string find) =>
                value is not null && compare.IndexOf(value, find, System.Globalization.CompareOptions.IgnoreCase) >= 0);
            var rows = Query(_connection,
                "SELECT EntryId, Path, COALESCE(CompleteValue, Value) FROM mtFieldsValues WHERE Path LIKE 'dG[%' AND vocabula_contains(COALESCE(CompleteValue, Value), $t)",
                r => (Entry: r.GetInt32(0), Path: r.GetString(1), Value: r.GetString(2)), ("$t", text));
            var firstTerms = list.All.GroupBy(t => t.EntryId).ToDictionary(g => g.Key, g => g.First());
            foreach (var row in rows)
            {
                if (seen.Contains(row.Entry) || row.Value.StartsWith("_#_hasXref_#_|", StringComparison.Ordinal)) continue;
                if (!firstTerms.TryGetValue(row.Entry, out var term)) continue;
                seen.Add(row.Entry);
                hits.Add(new SearchHit(row.Entry, term.TermId, term.Text, 100) { Match = MatchKind.Field, FieldName = FieldName(row.Path), FieldText = row.Value });
            }
        }
        return hits;
    }

    /// <summary>The field name in an index path such as <c>dG[d/@type='Definition']/d</c>.</summary>
    private static string FieldName(string path)
    {
        var start = path.IndexOf("'", StringComparison.Ordinal);
        var end = path.LastIndexOf("'", StringComparison.Ordinal);
        return start >= 0 && end > start ? path[(start + 1)..end] : path;
    }

    /// <summary>The entries that have at least one term in an index.</summary>
    private HashSet<int> EntriesWithTerms(long indexId) => TermList(indexId).All.Select(t => t.EntryId).ToHashSet();
}
