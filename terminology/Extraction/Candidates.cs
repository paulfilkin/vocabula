using System.Globalization;
using System.Text;
using Vocabula.Terminology.Search;
using Vocabula.Terminology.Search.Stemming;

namespace Vocabula.Terminology.Extraction;

/// <summary>Which methods found a candidate (#16).  Statistics finds more; the AI model is more accurate.</summary>
[Flags]
public enum CandidateMethods
{
    None = 0,
    Statistics = 1,
    Model = 2,
    /// <summary>A target found in translation memory matches (#64).</summary>
    Memory = 4,
}

/// <summary>Where a candidate occurs: the segment's place in the list extracted from, and the span of its source text.</summary>
public readonly record struct CandidateOccurrence(int Segment, int Start, int Length);

/// <summary>
/// A candidate term (#16): the form it is shown in (its most frequent form in the text), the forms it occurs in with
/// their counts, how often and in how many segments and documents it occurs, its C-value, every occurrence, the methods
/// that found it, and the termbase term it matches where it is already known.  Every form occurs in the source text as
/// it is, so a candidate can always be shown in its segments.
/// </summary>
public sealed class TermCandidate
{
    internal TermCandidate(string key, string text, int words, IReadOnlyList<(string Form, int Count)> forms,
        IReadOnlyList<CandidateOccurrence> occurrences, int segments, int documents)
    {
        Key = key;
        Text = text;
        Words = words;
        Forms = forms;
        Occurrences = occurrences;
        Segments = segments;
        Documents = documents;
    }

    /// <summary>
    /// The candidate's words folded and stemmed: forms with the same key are one candidate, so a review can follow a
    /// candidate from one run to the next (#49).
    /// </summary>
    public string Key { get; }

    public string Text { get; }

    /// <summary>The number of words, or of characters in Chinese.</summary>
    public int Words { get; }

    public IReadOnlyList<(string Form, int Count)> Forms { get; }
    public IReadOnlyList<CandidateOccurrence> Occurrences { get; }
    public int Frequency => Occurrences.Count;
    public int Segments { get; }
    public int Documents { get; }

    /// <summary>
    /// C-value: log2(words + 1) times the frequency, less the average frequency of the longer candidates it occurs in
    /// (Frantzi, Ananiadou and Mima, 2000; words + 1 so that single words count).
    /// </summary>
    public double CValue { get; internal set; }

    public CandidateMethods Methods { get; internal set; } = CandidateMethods.Statistics;

    /// <summary>The termbase term this candidate is, folded or in another form, or null.</summary>
    public ListedTerm? Known { get; internal set; }

    /// <summary>The dictionary form for the termbase, from the model and checked to be one of <see cref="Forms"/>; or null.</summary>
    public string? BaseForm { get; internal set; }

    /// <summary>What goes into the termbase: the base form, or without one the most frequent form.</summary>
    public string Entry => BaseForm ?? Text;

    /// <summary>A definition the model drafted on request, or null.</summary>
    public DraftDefinition? Definition { get; internal set; }

    /// <summary>Takes a base form the model gave if it is one of the forms in the text (ignoring case); returns whether it was.</summary>
    public bool UseBaseForm(string form)
    {
        if (ModelChecks.FormAmong(form, Forms.Select(f => f.Form)) is not { } found) return false;
        BaseForm = found;
        return true;
    }

    /// <summary>
    /// Keeps a draft definition.  One the model says comes from a segment counts as from the source only when the term
    /// occurs in that segment and it was among those sent; otherwise it is the model's own.
    /// </summary>
    public void UseDefinition(string text, int? segment, IReadOnlyCollection<int> sent)
    {
        var fromSource = segment is { } s && sent.Contains(s) && Occurrences.Any(o => o.Segment == s);
        Definition = new DraftDefinition(SourceFiles.Clean(text), fromSource ? DefinitionSource.Source : DefinitionSource.Model, fromSource ? segment : null);
    }

    public override string ToString() => Text;
}

/// <summary>Choices for statistical candidate extraction.</summary>
public sealed record CandidateOptions
{
    /// <summary>The most words in a candidate; Chinese candidates have 2 to 6 characters whatever this is.</summary>
    public int MaxWords { get; init; } = 5;

    /// <summary>The fewest occurrences a candidate needs.</summary>
    public int MinFrequency { get; init; } = 2;

    /// <summary>
    /// The stop words a candidate neither starts nor ends with, in lower case (#47): the person's list for the language
    /// (<see cref="Extraction.StopWords.Apply"/>).  Null for the language's own list, or the frequent short words of
    /// the segments for a language without one (<see cref="Extraction.StopWords.Frequent"/>).
    /// </summary>
    public IReadOnlySet<string>? StopWords { get; init; }
}

/// <summary>
/// Finds candidate terms in a language's text by statistics (#16): every sequence of 1 to 5 words that doesn't cross
/// punctuation (<see cref="Tokens"/>), doesn't start or end with a stop word (<see cref="StopWords"/>), a joiner or a
/// number alone, and occurs at least twice.  Forms whose words fold and stem the same (<see cref="TermKey"/>, the
/// language's Snowball stemmer) are one candidate.  Candidates are ranked by C-value, then the number of documents and
/// the frequency; one that never occurs outside longer candidates has a C-value of 0 and is left out.  Sequences are
/// counted a length at a time, each only where its two shorter parts occur often enough, so the counts stay small on
/// large files.
/// </summary>
public static class CandidateExtractor
{
    public static List<TermCandidate> Extract(IReadOnlyList<SourceSegment> segments, CultureInfo culture,
        CandidateOptions? options = null, CancellationToken cancel = default)
    {
        options ??= new CandidateOptions();
        var texts = segments.Select(s => s.Source).ToList();
        var stop = options.StopWords ?? (StopWords.HasList(culture) ? StopWords.For(culture) : StopWords.Frequent(texts, culture));
        var counter = GramCounter.Count(texts, culture, options.MaxWords, options.MinFrequency, perSegment: false, cancel, stop);
        var minLength = counter.MinLength;
        var vocabulary = counter.Vocabulary;

        // The occurrences of each candidate, and the forms it occurs in.
        var found = new Dictionary<NGram, Builder>();
        foreach (var (gram, segment, start, length) in counter.Occurrences(cancel))
        {
            if (!found.TryGetValue(gram, out var b)) found[gram] = b = new Builder();
            b.Occurrences.Add(new CandidateOccurrence(segment, start, length));
            var form = segments[segment].Source.Substring(start, length);
            b.Forms[form] = b.Forms.GetValueOrDefault(form) + 1;
        }

        // C-value: what each candidate's longer candidates take from its frequency.
        var nested = new Dictionary<NGram, (int Sum, int Count)>();
        foreach (var (gram, b) in found)
        {
            for (var n = minLength; n < gram.Length; n++)
            for (var i = 0; i + n <= gram.Length; i++)
            {
                var part = gram.Part(i, n);
                if (!found.ContainsKey(part)) continue;
                var (sum, count) = nested.GetValueOrDefault(part);
                nested[part] = (sum + b.Occurrences.Count, count + 1);
            }
        }

        var result = new List<TermCandidate>();
        foreach (var (gram, b) in found)
        {
            var frequency = b.Occurrences.Count;
            var cValue = Math.Log2(gram.Length + 1) *
                (nested.TryGetValue(gram, out var longer) ? frequency - (double)longer.Sum / longer.Count : frequency);
            if (cValue <= 0) continue;
            var forms = b.Forms.OrderByDescending(f => f.Value).ThenBy(f => Capitals(f.Key)).ThenBy(f => f.Key, StringComparer.Ordinal)
                .Select(f => (f.Key, f.Value)).ToList();
            var candidate = new TermCandidate(vocabulary.Key(gram), forms[0].Key, gram.Length, forms, b.Occurrences,
                b.Occurrences.Select(o => o.Segment).Distinct().Count(),
                b.Occurrences.Select(o => segments[o.Segment].Document).Distinct(StringComparer.Ordinal).Count())
            {
                CValue = cValue,
            };
            result.Add(candidate);
        }
        return result.OrderByDescending(c => c.CValue).ThenByDescending(c => c.Documents).ThenByDescending(c => c.Frequency)
            .ThenBy(c => c.Text, StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// Marks the candidates already in a termbase index: a term that is the candidate folded, or the same words in
    /// another form in the same order (<see cref="SearchIndex.FindSame"/>).  The form shown decides for a candidate with
    /// forms that are in capitals and forms that aren't.
    /// </summary>
    public static void MarkKnown(IEnumerable<TermCandidate> candidates, SearchIndex index)
    {
        foreach (var candidate in candidates)
        {
            var known = index.FormsLike(candidate.Text, candidate.Forms).Select(index.FindSame).FirstOrDefault(k => k is not null);
            candidate.Known = known;
        }
    }

    /// <summary>
    /// Joins the terms an AI model found (#16) with the candidates: each must be in the segment it was given for
    /// (<see cref="ModelChecks.FindIn"/>) or it is dropped.  One whose words fold and stem as a candidate's marks it as
    /// found by the model too; another is a new candidate, its occurrences counted by code in every segment, never by
    /// the model.  The list is ranked again.
    /// </summary>
    public static ModelTermsResult AddModelTerms(List<TermCandidate> candidates, IReadOnlyList<SourceSegment> segments,
        CultureInfo culture, IEnumerable<(int Segment, string Term)> found, CancellationToken cancel = default)
    {
        // A key for a term the tokens can't hold, which no token key starts with.
        const string Plain = "\u0001";
        var vocabulary = new Vocabulary(culture);
        var byKey = candidates.GroupBy(c => c.Key).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        int matched = 0, dropped = 0;
        var wanted = new Dictionary<NGram, string>();
        var plain = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var counted = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (segment, term) in found)
        {
            if (segment < 0 || segment >= segments.Count || ModelChecks.FindIn(segments[segment].Source, term) is not { } text)
            {
                dropped++;
                continue;
            }
            var chunks = Tokens.Chunks(text, culture);
            if (chunks.Count == 1 && chunks[0].Count <= NGram.Capacity)
            {
                var ids = chunks[0].Select(t => vocabulary.Id(text[t.Start..t.End], t.Kind)).ToArray();
                var gram = new NGram(ids);
                var key = vocabulary.Key(gram);
                if (!counted.Add(key)) continue;
                if (byKey.TryGetValue(key, out var existing))
                {
                    existing.Methods |= CandidateMethods.Model;
                    matched++;
                }
                else
                {
                    wanted[gram] = key;
                }
            }
            else if (counted.Add(Plain + text.ToLowerInvariant()))
            {
                // A term the tokens can't hold (punctuation inside, as C++ or R&D): found by its text.
                plain.Add(text);
            }
        }

        var builders = new Dictionary<string, (Builder B, int Words)>(StringComparer.Ordinal);
        if (wanted.Count > 0)
        {
            var lengths = wanted.Keys.Select(g => g.Length).Distinct().ToList();
            for (var s = 0; s < segments.Count; s++)
            {
                cancel.ThrowIfCancellationRequested();
                var source = segments[s].Source;
                foreach (var tokens in Tokens.Chunks(source, culture))
                {
                    var ids = tokens.Select(t => vocabulary.Id(source[t.Start..t.End], t.Kind)).ToArray();
                    foreach (var n in lengths)
                    for (var i = 0; i + n <= ids.Length; i++)
                    {
                        if (!wanted.TryGetValue(new NGram(ids.AsSpan(i, n)), out var key)) continue;
                        if (!builders.TryGetValue(key, out var entry)) builders[key] = entry = (new Builder(), n);
                        var start = tokens[i].Start;
                        entry.B.Add(s, start, tokens[i + n - 1].End - start, source);
                    }
                }
            }
        }
        foreach (var text in plain)
        {
            var entry = (B: new Builder(), Words: text.Split(' ').Length);
            for (var s = 0; s < segments.Count; s++)
            {
                var source = segments[s].Source;
                for (var at = source.IndexOf(text, StringComparison.OrdinalIgnoreCase); at >= 0;
                     at = source.IndexOf(text, at + text.Length, StringComparison.OrdinalIgnoreCase))
                    entry.B.Add(s, at, text.Length, source);
            }
            builders[Plain + text.ToLowerInvariant()] = entry;
        }

        var added = 0;
        foreach (var (key, (b, words)) in builders)
        {
            if (b.Occurrences.Count == 0) continue;
            var forms = b.Forms.OrderByDescending(f => f.Value).ThenBy(f => Capitals(f.Key)).ThenBy(f => f.Key, StringComparer.Ordinal)
                .Select(f => (f.Key, f.Value)).ToList();
            candidates.Add(new TermCandidate(key, forms[0].Key, words, forms, b.Occurrences,
                b.Occurrences.Select(o => o.Segment).Distinct().Count(),
                b.Occurrences.Select(o => segments[o.Segment].Document).Distinct(StringComparer.Ordinal).Count())
            {
                CValue = Math.Log2(words + 1) * b.Occurrences.Count,
                Methods = CandidateMethods.Model,
            });
            added++;
        }
        var ranked = candidates.OrderByDescending(c => c.CValue).ThenByDescending(c => c.Documents).ThenByDescending(c => c.Frequency)
            .ThenBy(c => c.Text, StringComparer.Ordinal).ToList();
        candidates.Clear();
        candidates.AddRange(ranked);
        return new ModelTermsResult(matched, added, dropped);
    }

    private static int Capitals(string s) => s.Count(char.IsUpper);

    private sealed class Builder
    {
        public readonly List<CandidateOccurrence> Occurrences = [];
        public readonly Dictionary<string, int> Forms = new(StringComparer.Ordinal);

        public void Add(int segment, int start, int length, string source)
        {
            Occurrences.Add(new CandidateOccurrence(segment, start, length));
            var form = source.Substring(start, length);
            Forms[form] = Forms.GetValueOrDefault(form) + 1;
        }
    }
}

/// <summary>
/// Counts the word sequences of a list of texts in one language for candidate extraction and pairing (#16): each text
/// split into chunks (<see cref="Tokens"/>), each token given an id by its key, and the sequences of 1 to the most
/// words counted a length at a time, each only where its prefix and suffix one shorter were frequent.  Those
/// occurring often enough whose ends may end a candidate are its candidates.  Counts are occurrences, or with
/// <c>perSegment</c> the number of texts a sequence occurs in.
/// </summary>
internal sealed class GramCounter
{
    /// <summary>The longest candidate in Chinese, in characters.</summary>
    private const int ChineseMax = 6;

    private readonly List<Chunk> _chunks = [];

    private GramCounter(CultureInfo culture, IReadOnlySet<string>? stop) => Vocabulary = new Vocabulary(culture, stop);

    public Vocabulary Vocabulary { get; }
    public int MinLength { get; private set; }
    public int MaxLength { get; private set; }

    /// <summary>The candidates with their counts.</summary>
    public Dictionary<NGram, int> Candidates { get; } = [];

    public static GramCounter Count(IReadOnlyList<string> texts, CultureInfo culture, int maxWords, int minFrequency,
        bool perSegment, CancellationToken cancel, IReadOnlySet<string>? stop = null)
    {
        var counter = new GramCounter(culture, stop);
        var chinese = culture.TwoLetterISOLanguageName == "zh";
        counter.MaxLength = chinese ? ChineseMax : Math.Clamp(maxWords, 1, NGram.Capacity);
        counter.MinLength = chinese ? 2 : 1;
        minFrequency = Math.Max(1, minFrequency);
        var vocabulary = counter.Vocabulary;

        // Every text as chunks of token ids, with each token's place in the text.
        for (var s = 0; s < texts.Count; s++)
        {
            cancel.ThrowIfCancellationRequested();
            var text = texts[s];
            if (string.IsNullOrEmpty(text)) continue;
            foreach (var tokens in Tokens.Chunks(text, culture))
            {
                var ids = new int[tokens.Count];
                for (var t = 0; t < tokens.Count; t++)
                    ids[t] = vocabulary.Id(text.Substring(tokens[t].Start, tokens[t].End - tokens[t].Start), tokens[t].Kind);
                counter._chunks.Add(new Chunk(s, ids, tokens));
            }
        }

        // Sequences counted a length at a time; one is counted only where both its shorter parts were frequent.
        var frequent = new HashSet<NGram>();
        for (var n = 1; n <= counter.MaxLength; n++)
        {
            cancel.ThrowIfCancellationRequested();
            var counts = new Dictionary<NGram, int>();
            var seen = new HashSet<NGram>();
            var lastSegment = -1;
            foreach (var chunk in counter._chunks)
            {
                if (chunk.Segment != lastSegment)
                {
                    seen.Clear();
                    lastSegment = chunk.Segment;
                }
                for (var i = 0; i + n <= chunk.Ids.Length; i++)
                {
                    var gram = new NGram(chunk.Ids.AsSpan(i, n));
                    if (n > 1 && (!frequent.Contains(gram.Prefix) || !frequent.Contains(gram.Suffix))) continue;
                    if (perSegment && !seen.Add(gram)) continue;
                    counts[gram] = counts.GetValueOrDefault(gram) + 1;
                }
            }
            var next = new HashSet<NGram>();
            foreach (var (gram, count) in counts)
            {
                if (count < minFrequency) continue;
                next.Add(gram);
                if (n >= counter.MinLength && vocabulary.CanEnd(gram.First) && vocabulary.CanEnd(gram.Last)
                    && !(n == 1 && vocabulary.TooShort(gram.First)))
                    counter.Candidates[gram] = count;
            }
            if (next.Count == 0) break;
            frequent.UnionWith(next);
        }
        return counter;
    }

    /// <summary>Every occurrence of a candidate: the candidate, the text it is in, and its span of the text.</summary>
    public IEnumerable<(NGram Gram, int Segment, int Start, int Length)> Occurrences(CancellationToken cancel)
    {
        foreach (var chunk in _chunks)
        {
            cancel.ThrowIfCancellationRequested();
            for (var n = MinLength; n <= MaxLength; n++)
            for (var i = 0; i + n <= chunk.Ids.Length; i++)
            {
                var gram = new NGram(chunk.Ids.AsSpan(i, n));
                if (!Candidates.ContainsKey(gram)) continue;
                var start = chunk.Tokens[i].Start;
                yield return (gram, chunk.Segment, start, chunk.Tokens[i + n - 1].End - start);
            }
        }
    }

    /// <summary>Lets the chunks go once their occurrences have been read.</summary>
    public void ReleaseChunks() => _chunks.Clear();

    private sealed record Chunk(int Segment, int[] Ids, List<Token> Tokens);
}

/// <summary>
/// Token ids by their key: a word folded (case, by the language's rules; accents kept) and stemmed by the
/// language's stemmer, so forms of a word share an id.  Remembers which ids a candidate may start or end with: not
/// those of the stop words given, or without them the language's own list.
/// </summary>
internal sealed class Vocabulary(CultureInfo culture, IReadOnlySet<string>? stop = null)
{
    private readonly Dictionary<string, int> _bySurface = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _byKey = new(StringComparer.Ordinal);
    private readonly List<string> _keys = [];
    private readonly List<bool> _canEnd = [];
    private readonly List<bool> _short = [];
    private readonly Stemmer? _stemmer = Stemmers.For(culture);
    private readonly IReadOnlySet<string> _stop = stop ?? StopWords.For(culture);
    private readonly bool _spaced = culture.TwoLetterISOLanguageName is not ("zh" or "ja");

    public int Id(string surface, TokenKind kind)
    {
        if (_bySurface.TryGetValue(surface, out var id)) return id;
        var lower = culture.TextInfo.ToLower(surface.Normalize(NormalizationForm.FormKC));
        var stem = _stemmer is not null && kind == TokenKind.Word ? _stemmer.Stem(lower) : lower;
        var key = TermKey.Fold(stem, culture, matchAccents: true, compact: false).Text;
        if (!_byKey.TryGetValue(key, out id))
        {
            id = _keys.Count;
            _byKey[key] = id;
            _keys.Add(key);
            _canEnd.Add(kind == TokenKind.Word && !_stop.Contains(lower) && Tokens.HasLetter(surface));
            // A single letter of a spaced script is no term on its own (it may end one: Plan B).
            _short.Add(surface.Length < 2 && Tokens.ScriptAt(surface, 0) == Tokens.Script.Other);
        }
        _bySurface[surface] = id;
        return id;
    }

    public bool CanEnd(int id) => _canEnd[id];

    /// <summary>Whether the token is too short to be a candidate on its own.</summary>
    public bool TooShort(int id) => _short[id];

    public string Key(NGram gram)
    {
        var sb = new StringBuilder();
        for (var i = 0; i < gram.Length; i++)
        {
            if (i > 0 && _spaced) sb.Append(' ');
            sb.Append(_keys[gram[i]]);
        }
        return sb.ToString();
    }
}

/// <summary>A sequence of up to six token ids, compared by value.</summary>
internal readonly struct NGram : IEquatable<NGram>
{
    public const int Capacity = 6;
    private readonly int _a, _b, _c, _d, _e, _f;

    public int Length { get; }

    public NGram(ReadOnlySpan<int> ids)
    {
        Length = ids.Length;
        _a = ids.Length > 0 ? ids[0] : 0;
        _b = ids.Length > 1 ? ids[1] : 0;
        _c = ids.Length > 2 ? ids[2] : 0;
        _d = ids.Length > 3 ? ids[3] : 0;
        _e = ids.Length > 4 ? ids[4] : 0;
        _f = ids.Length > 5 ? ids[5] : 0;
    }

    public int this[int i] => i switch { 0 => _a, 1 => _b, 2 => _c, 3 => _d, 4 => _e, _ => _f };

    public int First => _a;
    public int Last => this[Length - 1];

    public NGram Part(int start, int length)
    {
        Span<int> ids = stackalloc int[length];
        for (var i = 0; i < length; i++) ids[i] = this[start + i];
        return new NGram(ids);
    }

    /// <summary>Whether another sequence occurs in this one.</summary>
    public bool Contains(NGram part)
    {
        for (var i = 0; i + part.Length <= Length; i++)
        {
            var all = true;
            for (var j = 0; j < part.Length && all; j++) all = this[i + j] == part[j];
            if (all) return true;
        }
        return false;
    }

    public NGram Prefix => Part(0, Length - 1);
    public NGram Suffix => Part(1, Length - 1);

    public bool Equals(NGram other) => Length == other.Length && _a == other._a && _b == other._b && _c == other._c
        && _d == other._d && _e == other._e && _f == other._f;

    public override bool Equals(object? obj) => obj is NGram g && Equals(g);
    public override int GetHashCode() => HashCode.Combine(Length, _a, _b, _c, _d, _e, _f);
}
