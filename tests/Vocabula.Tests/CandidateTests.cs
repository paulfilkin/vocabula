using System.Globalization;
using Vocabula.Terminology.Extraction;
using Vocabula.Terminology.Search;

namespace Vocabula.Tests;

/// <summary>
/// Statistical candidate extraction (#16): word sequences within punctuation, stop words at the ends, forms grouped
/// by stem, C-value, Japanese and Chinese, and known terms.
/// </summary>
public sealed class CandidateTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-GB");

    private static List<SourceSegment> Segments(params string[] texts) =>
        texts.Select((t, i) => new SourceSegment("a.docx", (i + 1).ToString(CultureInfo.InvariantCulture), t, null, SegmentStatus.NoStatus, false)).ToList();

    private static readonly List<SourceSegment> Printer = Segments(
        "Insert the new ink cartridge.",
        "Remove the old ink cartridges and close the cover of the printer.",
        "Ink cartridge: open the cover of the printer first.",
        "Load paper into the paper tray.",
        "Each ink cartridge prints about 300 pages; 300 pages is a lot.",
        "Close the paper tray before printing on paper.",
        "Check the paper. Tray A is empty.");

    [Fact]
    public void Candidates_are_word_sequences_within_punctuation_without_stop_words_at_their_ends()
    {
        var candidates = CandidateExtractor.Extract(Printer, English, cancel: Cancel);
        var texts = candidates.Select(c => c.Text).ToList();

        var cartridge = Assert.Single(candidates, c => c.Text == "ink cartridge");
        Assert.Equal(4, cartridge.Frequency);
        Assert.Equal(2, cartridge.Words);
        Assert.Equal([("ink cartridge", 2), ("ink cartridges", 1), ("Ink cartridge", 1)], cartridge.Forms);
        Assert.Equal(CandidateMethods.Statistics, cartridge.Methods);
        Assert.Equal(1, cartridge.Documents);
        Assert.Equal(4, cartridge.Segments);

        Assert.Contains("paper tray", texts);
        Assert.Contains("cover of the printer", texts);
        Assert.Contains("paper", texts);
        Assert.DoesNotContain("the printer", texts);
        Assert.DoesNotContain("300 pages", texts.Where(t => t.StartsWith("300", StringComparison.Ordinal)));
        Assert.Contains("pages", texts);
        // Never across a full stop: "paper. Tray" is not a sequence.
        Assert.Equal(2, Assert.Single(candidates, c => c.Text == "paper tray").Frequency);
        // "ink" occurs only in "ink cartridge", so its C-value is 0 and it is left out.
        Assert.DoesNotContain("ink", texts);
        Assert.DoesNotContain("A", texts);

        // Each occurrence is the form's place in its segment's source.
        foreach (var o in cartridge.Occurrences)
            Assert.Contains(Printer[o.Segment].Source.Substring(o.Start, o.Length), cartridge.Forms.Select(f => f.Form));
    }

    [Fact]
    public void Candidates_are_ranked_by_c_value()
    {
        var candidates = CandidateExtractor.Extract(Printer, English, cancel: Cancel);
        var tray = Assert.Single(candidates, c => c.Text == "paper tray");
        Assert.Equal(Math.Log2(3) * 2, tray.CValue, 6);
        // "paper" occurs 5 times, 2 of them in "paper tray": log2(2) × (5 − 2).
        Assert.Equal(3, Assert.Single(candidates, c => c.Text == "paper").CValue, 6);
        Assert.Equal(candidates.OrderByDescending(c => c.CValue).Select(c => c.CValue), candidates.Select(c => c.CValue));

        // With one occurrence enough there are more, and a phrase found once only inside a longer one has a C-value of 0.
        var once = CandidateExtractor.Extract(Printer, English, new CandidateOptions { MinFrequency = 1 }, Cancel);
        Assert.True(once.Count > candidates.Count);
        Assert.DoesNotContain(once, c => c.Text == "old ink cartridges");
        Assert.DoesNotContain(CandidateExtractor.Extract(Printer, English, new CandidateOptions { MaxWords = 2 }, cancel: Cancel), c => c.Words > 2);
    }

    [Fact]
    public void Forms_are_grouped_by_stem_and_documents_counted()
    {
        var segments = new List<SourceSegment>
        {
            new("a.docx", "1", "Der Drucker ist bereit.", null, SegmentStatus.NoStatus, false),
            new("b.docx", "1", "Die Abdeckung des Druckers öffnen.", null, SegmentStatus.NoStatus, false),
            new("b.docx", "2", "Den Drucker einschalten.", null, SegmentStatus.NoStatus, false),
        };
        var drucker = Assert.Single(CandidateExtractor.Extract(segments, CultureInfo.GetCultureInfo("de-DE"), cancel: Cancel), c => c.Text == "Drucker");
        Assert.Equal(3, drucker.Frequency);
        Assert.Equal(2, drucker.Documents);
        Assert.Equal(2, drucker.Forms.Count);
    }

    [Fact]
    public void Japanese_is_split_where_the_script_changes()
    {
        var segments = Segments("インクカートリッジを交換します。", "インクカートリッジの残量を確認します。", "交換の手順");
        var texts = CandidateExtractor.Extract(segments, CultureInfo.GetCultureInfo("ja-JP"), cancel: Cancel).Select(c => c.Text).ToList();
        Assert.Contains("インクカートリッジ", texts);
        Assert.Contains("交換", texts);
        Assert.DoesNotContain(texts, t => t.EndsWith('を') || t.EndsWith('の') || t.StartsWith('し'));
    }

    [Fact]
    public void Chinese_candidates_are_character_sequences()
    {
        var segments = Segments("更换打印机墨盒。", "打印机墨盒已用完。", "请检查打印机。");
        var candidates = CandidateExtractor.Extract(segments, CultureInfo.GetCultureInfo("zh-CN"), cancel: Cancel);
        Assert.Contains(candidates, c => c.Text == "打印机墨盒");
        Assert.Contains(candidates, c => c.Text == "打印机");
        Assert.All(candidates, c => Assert.InRange(c.Text.Length, 2, 6));
    }

    [Fact]
    public void Known_terms_are_marked_by_folding_and_word_forms_in_order()
    {
        var candidates = CandidateExtractor.Extract(Printer, English, cancel: Cancel);
        var list = new TermList([new ListedTerm("Ink Cartridges", 10, 1), new ListedTerm("tray paper", 11, 2)], English);
        CandidateExtractor.MarkKnown(candidates, list.SearchIndex(matchAccents: false));

        Assert.Equal(1, Assert.Single(candidates, c => c.Text == "ink cartridge").Known?.EntryId);
        // The same words in another order are another term.
        Assert.Null(Assert.Single(candidates, c => c.Text == "paper tray").Known);

        var index = list.SearchIndex(false);
        Assert.Equal(10, index.FindSame("ink-cartridges")?.TermId);
        Assert.Equal(10, index.FindSame("ink cartridge")?.TermId);
        Assert.Null(index.FindSame("cartridge"));
    }

    [Theory]
    [InlineData("en", "the")]
    [InlineData("de", "der")]
    [InlineData("fr", "le")]
    [InlineData("es", "el")]
    [InlineData("it", "il")]
    [InlineData("pt", "não")]
    [InlineData("nl", "het")]
    [InlineData("sv", "och")]
    [InlineData("da", "og")]
    [InlineData("nb", "og")]
    [InlineData("fi", "sinulle")]
    [InlineData("ru", "и")]
    public void Each_snowball_language_has_its_stop_words(string language, string word)
    {
        Assert.Contains(word, StopWords.For(CultureInfo.GetCultureInfo(language)));
        Assert.Empty(StopWords.For(CultureInfo.GetCultureInfo("ja")));
    }
}
