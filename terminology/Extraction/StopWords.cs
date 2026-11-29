using System.Collections.Concurrent;
using System.Globalization;

namespace Vocabula.Terminology.Extraction;

/// <summary>
/// Snowball's stop word lists (snowballstem.org, 3.2.0, BSD licence; in <c>StopWords/</c>, embedded), for the
/// languages with a Snowball stemmer: a candidate term neither starts nor ends with one (#16).  Words are compared in
/// lower case by the language's rules.  Other languages have none.
/// </summary>
public static class StopWords
{
    private static readonly Dictionary<string, string> Lists = new(StringComparer.OrdinalIgnoreCase)
    {
        ["en"] = "english", ["de"] = "german", ["fr"] = "french", ["es"] = "spanish", ["it"] = "italian",
        ["pt"] = "portuguese", ["nl"] = "dutch", ["sv"] = "swedish", ["da"] = "danish", ["nb"] = "norwegian",
        ["nn"] = "norwegian", ["no"] = "norwegian", ["fi"] = "finnish", ["ru"] = "russian",
    };

    private static readonly ConcurrentDictionary<string, IReadOnlySet<string>> Loaded = new(StringComparer.Ordinal);

    /// <summary>The two-letter codes of the languages with a list.</summary>
    public static IReadOnlyCollection<string> Languages => Lists.Keys;

    /// <summary>The stop words of a culture's language, in lower case; empty where there is no list.</summary>
    public static IReadOnlySet<string> For(CultureInfo culture) =>
        Lists.TryGetValue(culture.TwoLetterISOLanguageName, out var name) ? Loaded.GetOrAdd(name, Load) : new HashSet<string>();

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
