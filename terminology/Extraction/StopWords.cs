using System.Collections.Concurrent;
using System.Globalization;
using System.Text;

namespace Vocabula.Terminology.Extraction;

/// <summary>
/// Snowball's stop word lists (snowballstem.org, 3.2.0, BSD licence; in <c>StopWords/</c>, embedded), for the
/// languages with a Snowball stemmer, and vocabula's own Welsh list (#47): a candidate term neither starts nor ends
/// with one (#16).  Words are compared in lower case by the language's rules.  A language with no list uses the short
/// words found in many of its segments (<see cref="Frequent"/>), and the person's own words are added to either, and
/// words taken out of it (<see cref="Apply"/>).
/// </summary>
public static class StopWords
{
    private static readonly Dictionary<string, string> Lists = new(StringComparer.OrdinalIgnoreCase)
    {
        ["en"] = "english", ["de"] = "german", ["fr"] = "french", ["es"] = "spanish", ["it"] = "italian",
        ["pt"] = "portuguese", ["nl"] = "dutch", ["sv"] = "swedish", ["da"] = "danish", ["nb"] = "norwegian",
        ["nn"] = "norwegian", ["no"] = "norwegian", ["fi"] = "finnish", ["ru"] = "russian", ["cy"] = "welsh",
    };

    private static readonly ConcurrentDictionary<string, IReadOnlySet<string>> Loaded = new(StringComparer.Ordinal);

    /// <summary>The fewest segments for <see cref="Frequent"/> to find anything.</summary>
    public const int FrequentMinSegments = 40;

    /// <summary>The longest word <see cref="Frequent"/> takes, in letters.</summary>
    public const int FrequentMaxLetters = 4;

    /// <summary>The share of segments a word must occur in for <see cref="Frequent"/>.</summary>
    public const double FrequentShare = 0.05;

    /// <summary>The two-letter codes of the languages with a list.</summary>
    public static IReadOnlyCollection<string> Languages => Lists.Keys;

    /// <summary>Whether the culture's language has a list of its own.</summary>
    public static bool HasList(CultureInfo culture) => Lists.ContainsKey(culture.TwoLetterISOLanguageName);

    /// <summary>The stop words of a culture's language, in lower case; empty where there is no list.</summary>
    public static IReadOnlySet<string> For(CultureInfo culture) =>
        Lists.TryGetValue(culture.TwoLetterISOLanguageName, out var name) ? Loaded.GetOrAdd(name, Load) : new HashSet<string>();

    /// <summary>
    /// For a language with no list: the words of at most <see cref="FrequentMaxLetters"/> letters that occur in at
    /// least <see cref="FrequentShare"/> of the texts, which in most languages are its grammar words.  Nothing for fewer
    /// than <see cref="FrequentMinSegments"/> texts, where a share says too little.
    /// </summary>
    public static IReadOnlySet<string> Frequent(IReadOnlyList<string> texts, CultureInfo culture)
    {
        var words = new HashSet<string>(StringComparer.Ordinal);
        if (texts.Count < FrequentMinSegments) return words;
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var text in texts)
        {
            if (string.IsNullOrEmpty(text)) continue;
            seen.Clear();
            foreach (var chunk in Tokens.Chunks(text, culture))
            foreach (var token in chunk)
            {
                if (token.Kind != TokenKind.Word) continue;
                var word = Normalise(text[token.Start..token.End], culture);
                if (word.Count(char.IsLetter) is 0 or > FrequentMaxLetters) continue;
                if (seen.Add(word)) counts[word] = counts.GetValueOrDefault(word) + 1;
            }
        }
        var least = Math.Ceiling(texts.Count * FrequentShare);
        foreach (var (word, count) in counts)
            if (count >= least) words.Add(word);
        return words;
    }

    /// <summary>
    /// The list a run uses: the language's own (or, without one, <paramref name="frequent"/>), with the person's words
    /// added and the words they took out removed.  All in lower case by the language's rules.
    /// </summary>
    public static IReadOnlySet<string> Apply(IReadOnlySet<string> baseline, IEnumerable<string> added, IEnumerable<string> removed, CultureInfo culture)
    {
        var words = new HashSet<string>(baseline, StringComparer.Ordinal);
        foreach (var word in removed) words.Remove(Normalise(word, culture));
        foreach (var word in added)
            if (Normalise(word, culture) is { Length: > 0 } w) words.Add(w);
        return words;
    }

    /// <summary>A word as lists hold it: trimmed, in compatibility form, in lower case by the language's rules.</summary>
    public static string Normalise(string word, CultureInfo culture) =>
        culture.TextInfo.ToLower(word.Trim().Normalize(NormalizationForm.FormKC));

    /// <summary>The words of a term, as lists hold them.</summary>
    public static IReadOnlyList<string> WordsOf(string term, CultureInfo culture) =>
        Tokens.Chunks(term, culture).SelectMany(c => c).Where(t => t.Kind == TokenKind.Word)
            .Select(t => Normalise(term[t.Start..t.End], culture)).ToList();

    /// <summary>Whether a term starts or ends with one of the words (a run would not have found it with these).</summary>
    public static bool StartsOrEnds(string term, IReadOnlySet<string> words, CultureInfo culture)
    {
        var tokens = Tokens.Chunks(term, culture).SelectMany(c => c).ToList();
        if (tokens.Count == 0) return false;
        bool Stop(Token t) => t.Kind == TokenKind.Word && words.Contains(Normalise(term[t.Start..t.End], culture));
        return Stop(tokens[0]) || Stop(tokens[^1]);
    }

    // The format: words at the start of a line, several on some of Finnish's lines; a vertical bar starts a comment.
    private static IReadOnlySet<string> Load(string name)
    {
        using var stream = typeof(StopWords).Assembly.GetManifestResourceStream($"StopWords.{name}.txt")
            ?? throw new InvalidOperationException($"The {name} stop word list is not in the library.");
        using var reader = new StreamReader(stream);
        var words = new HashSet<string>(StringComparer.Ordinal);
        while (reader.ReadLine() is { } line)
        {
            var bar = line.IndexOf('|');
            foreach (var word in (bar < 0 ? line : line[..bar]).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
                words.Add(word);
        }
        return words;
    }
}
