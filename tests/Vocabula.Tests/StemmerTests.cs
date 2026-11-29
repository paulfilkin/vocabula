using System.Globalization;
using Vocabula.Terminology.Search.Stemming;

namespace Vocabula.Tests;

/// <summary>
/// The stemmers (#64) against Snowball's own sample vocabularies: a sample of each language's words and their stems
/// in <c>Stemming/&lt;language&gt;.txt</c> (word, tab, stem), and with <c>VOCABULA_SNOWBALL</c> naming a copy of the
/// snowball-data repository, every word of each language's <c>voc.txt</c> against its <c>output.txt</c>.
/// </summary>
public sealed class StemmerTests
{
    public static TheoryData<string, string> Languages() => new()
    {
        { "en", "english" }, { "de", "german" }, { "fr", "french" }, { "es", "spanish" }, { "it", "italian" },
        { "pt", "portuguese" }, { "nl", "dutch" }, { "sv", "swedish" }, { "da", "danish" }, { "nb", "norwegian" },
        { "fi", "finnish" }, { "ru", "russian" },
    };

    [Theory]
    [MemberData(nameof(Languages))]
    public void Each_stemmer_gives_the_published_stems_of_its_sample(string code, string language)
    {
        var stemmer = Stemmers.For(code);
        Assert.NotNull(stemmer);
        var file = Path.Combine(AppContext.BaseDirectory, "Stemming", language + ".txt");
        var pairs = File.ReadAllLines(file).Where(l => l.Length > 0).Select(l => l.Split('\t')).ToList();
        Assert.True(pairs.Count >= 100, $"{language}: {pairs.Count} sample words.");
        Assert.All(pairs, p => Assert.Equal(p[1], stemmer!.Stem(p[0])));
    }

    [Theory]
    [MemberData(nameof(Languages))]
    public void Each_stemmer_gives_the_published_stems_of_the_whole_vocabulary(string code, string language)
    {
        var folder = Environment.GetEnvironmentVariable("VOCABULA_SNOWBALL");
        Assert.SkipWhen(folder is not { Length: > 0 } || !Directory.Exists(Path.Combine(folder, language)), "VOCABULA_SNOWBALL is not set.");
        var stemmer = Stemmers.For(code)!;
        var words = File.ReadAllLines(Path.Combine(folder!, language, "voc.txt"));
        var stems = File.ReadAllLines(Path.Combine(folder!, language, "output.txt"));
        Assert.Equal(words.Length, stems.Length);
        var wrong = Enumerable.Range(0, words.Length).Where(i => stemmer.Stem(words[i]) != stems[i]).ToList();
        Assert.True(wrong.Count == 0,
            $"{language}: {wrong.Count} of {words.Length} wrong, such as " +
            string.Join(", ", wrong.Take(10).Select(i => $"{words[i]} → {stemmer.Stem(words[i])} (not {stems[i]})")));
    }

    [Fact]
    public void Norwegian_and_cultures_find_their_stemmer()
    {
        Assert.Same(Stemmers.For("nb"), Stemmers.For(CultureInfo.GetCultureInfo("nn-NO")));
        Assert.NotNull(Stemmers.For(CultureInfo.GetCultureInfo("en-GB")));
        Assert.Null(Stemmers.For(CultureInfo.GetCultureInfo("ja-JP")));
    }
}
