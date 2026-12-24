using System.Globalization;

namespace Vocabula.Terminology.Search.Stemming;

/// <summary>
/// A stemmer for one language: the word reduced to the stem its other forms share (<c>printers</c>, <c>printing</c>
/// and <c>printed</c> to <c>print</c>), for the linguistic tier of a search (#64).  Each is vocabula's own code, written
/// from the published Snowball algorithm for its language (snowballstem.org, 3.2.0).  Stemmers hold no state, so one
/// instance serves every thread.
/// </summary>
public abstract class Stemmer
{
    /// <summary>The stem of a word given in lower case, accents kept.</summary>
    public abstract string Stem(string word);

    /// <summary>
    /// Whether only the last part of a hyphenated compound inflects, so a different ending on an earlier part makes a
    /// different term (Gerät-Handbuch, Geräte-Handbuch).  False where an earlier part can inflect (timbres-poste,
    /// passers-by).  The stems don't depend on it.
    /// </summary>
    public virtual bool OnlyLastPartInflects => false;
}

/// <summary>The stemmer for a language, or none: other languages fall back to matching whole words.</summary>
public static class Stemmers
{
    private static readonly Stemmer Norwegian = new NorwegianStemmer();

    private static readonly Dictionary<string, Stemmer> ByLanguage = new(StringComparer.OrdinalIgnoreCase)
    {
        ["en"] = new EnglishStemmer(),
        ["de"] = new GermanStemmer(),
        ["fr"] = new FrenchStemmer(),
        ["es"] = new SpanishStemmer(),
        ["it"] = new ItalianStemmer(),
        ["pt"] = new PortugueseStemmer(),
        ["nl"] = new DutchStemmer(),
        ["sv"] = new SwedishStemmer(),
        ["da"] = new DanishStemmer(),
        ["nb"] = Norwegian,
        ["nn"] = Norwegian,
        ["no"] = Norwegian,
        ["fi"] = new FinnishStemmer(),
        ["ru"] = new RussianStemmer(),
    };

    /// <summary>The languages with a stemmer, by their two-letter codes.</summary>
    public static IReadOnlyCollection<string> Languages => ByLanguage.Keys;

    /// <summary>The stemmer for a culture's language, or null.</summary>
    public static Stemmer? For(CultureInfo culture) =>
        ByLanguage.GetValueOrDefault(culture.TwoLetterISOLanguageName);

    /// <summary>The stemmer for a two-letter language code, or null.</summary>
    public static Stemmer? For(string language) => ByLanguage.GetValueOrDefault(language);
}
