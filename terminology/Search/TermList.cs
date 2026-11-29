using System.Globalization;

namespace Vocabula.Terminology.Search;

/// <summary>A term of one index: its text, its row id and the entry it belongs to.</summary>
public readonly record struct ListedTerm(string Text, long TermId, int EntryId);

/// <summary>
/// All terms of one index in alphabetical order for its language, ignoring case: the browse list.  SQLite can only sort
/// by code point with ASCII case folding, so the order comes from Windows' sorting rules for the language instead.
/// Built in memory when first needed (a few hundred milliseconds for a hundred thousand terms).
/// </summary>
public sealed class TermList
{
    private readonly ListedTerm[] _terms;

    private TermList(ListedTerm[] sorted, CultureInfo culture, StringComparer comparer)
    {
        Culture = culture;
        Comparer = comparer;
        _terms = sorted;
    }

    /// <summary>The terms of these entries only, in the same order (a filter's, #53).</summary>
    public TermList Only(IReadOnlySet<int> entries) =>
        new(_terms.Where(t => entries.Contains(t.EntryId)).ToArray(), Culture, Comparer);

    public TermList(IEnumerable<ListedTerm> terms, CultureInfo culture)
    {
        Culture = culture;
        Comparer = culture.CompareInfo.GetStringComparer(CompareOptions.IgnoreCase);
        _terms = terms.ToArray();
        // Ties keep entry order, so the list is the same every time.
        Array.Sort(_terms, (a, b) =>
        {
            var c = Comparer.Compare(a.Text, b.Text);
            return c != 0 ? c : a.EntryId != b.EntryId ? a.EntryId.CompareTo(b.EntryId) : a.TermId.CompareTo(b.TermId);
        });
    }

    public CultureInfo Culture { get; }

    /// <summary>The comparison the list is sorted by.</summary>
    public StringComparer Comparer { get; }

    public int Count => _terms.Length;

    public ListedTerm this[int position] => _terms[position];

    /// <summary>The position of the first term at or after <paramref name="text"/> alphabetically (Count if none).</summary>
    public int Find(string text)
    {
        int lo = 0, hi = _terms.Length;
        while (lo < hi)
        {
            var mid = (lo + hi) >>> 1;
            if (Comparer.Compare(_terms[mid].Text, text) < 0) lo = mid + 1;
            else hi = mid;
        }
        return lo;
    }

    /// <summary>Up to <paramref name="count"/> terms from a position.</summary>
    public IEnumerable<ListedTerm> From(int position, int count) =>
        _terms.Skip(Math.Max(0, position)).Take(count);

    /// <summary>The terms that start with <paramref name="prefix"/>, ignoring case, by the language's rules.</summary>
    public IEnumerable<ListedTerm> StartingWith(string prefix)
    {
        var compare = Culture.CompareInfo;
        for (var i = Find(prefix); i < _terms.Length; i++)
        {
            if (!compare.IsPrefix(_terms[i].Text, prefix, CompareOptions.IgnoreCase)) yield break;
            yield return _terms[i];
        }
    }

    public IEnumerable<ListedTerm> All => _terms;

    private SearchIndex? _folded, _accented;
    private readonly object _indexGate = new();

    /// <summary>The terms worked out for matching (#64), built on first use and kept with the list: one with accents
    /// left out, and one with them counting when that is asked for.</summary>
    public SearchIndex SearchIndex(bool matchAccents)
    {
        lock (_indexGate)
            return matchAccents ? _accented ??= new SearchIndex(this, true) : _folded ??= new SearchIndex(this, false);
    }
}
