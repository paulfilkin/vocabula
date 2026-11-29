using System.Globalization;
using Microsoft.Data.Sqlite;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Search;
using Vocabula.Terminology.Storage;

namespace Vocabula.Tests;

/// <summary>Best match, Linguistic and Pattern searches, the normaliser and searching every language (#64).</summary>
public sealed class BestMatchTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "VocabulaTests", Guid.NewGuid().ToString("N"));
    private readonly TtbTermbase _tb;
    private readonly long _en, _de, _ja;

    public BestMatchTests()
    {
        Directory.CreateDirectory(_folder);
        var def = new TermbaseDefinition { Name = "Best match" };
        def.Languages.Add(new IndexDefinition("English", "EN-GB"));
        def.Languages.Add(new IndexDefinition("German", "DE-DE"));
        def.Languages.Add(new IndexDefinition("Japanese", "JA-JP"));
        _tb = TtbTermbase.Create(Path.Combine(_folder, "Best.ttb"), def);
        _en = _tb.Indexes.Single(i => i.Name == "English").Id;
        _de = _tb.Indexes.Single(i => i.Name == "German").Id;
        _ja = _tb.Indexes.Single(i => i.Name == "Japanese").Id;

        Add(["printer"], ["Drucker"], ["プリンター"]);
        Add(["printer cartridge"], ["Druckerpatrone"], []);
        Add(["laser printer"], ["Laserdrucker"], []);
        Add(["printers"], [], []);
        Add(["Australian Cattle Dog"], [], []);
        Add(["e-mail address"], ["E-Mail-Adresse"], []);
        Add(["street"], ["Straße"], []);
        Add(["éclair"], [], []);
        Add(["studies"], [], []);
        Add(["case studies"], [], []);
        Add(["pointer"], [], []);
        Add(["ink"], ["Tinte"], ["ｲﾝｸ"]);
    }

    private void Add(string[] en, string[] de, string[] ja)
    {
        var e = Entry.New();
        foreach (var (name, code, terms) in new[] { ("English", "EN-GB", en), ("German", "DE-DE", de), ("Japanese", "JA-JP", ja) })
        {
            if (terms.Length == 0) continue;
            var lg = e.AddLanguage(name, code);
            foreach (var t in terms) lg.AddTerm(t);
        }
        _tb.AddEntry(e, "test");
    }

    public void Dispose()
    {
        _tb.Dispose();
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private List<SearchHit> Best(string text, long index, bool accents = false) =>
        _tb.Search(new SearchQuery(text, index) { Mode = SearchMode.BestMatch, MaxHits = 200, MatchAccents = accents });

    private static string Marked(SearchHit h)
    {
        // The term with its highlighted parts in brackets, for readable assertions.
        var s = h.Term;
        foreach (var span in h.Highlights.Reverse()) s = s.Insert(span.End, "]").Insert(span.Start, "[");
        return s;
    }

    [Fact]
    public void Best_match_finds_every_tier_best_first_and_says_how()
    {
        var hits = Best("printer", _en);
        Assert.Equal(
            [("[printer]", MatchKind.Exact), ("[printers]", MatchKind.WordForm), ("[printer] cartridge", MatchKind.StartsWith), ("laser [printer]", MatchKind.Words)],
            hits.Take(4).Select(h => (Marked(h), h.Match)));
        // Similar spellings come last, with their score.
        var pointer = Assert.Single(hits, h => h.Term == "pointer");
        Assert.Equal(MatchKind.Similar, pointer.Match);
        Assert.InRange(pointer.Score, Fuzzy.DefaultMinimum, 99);
        Assert.Equal(pointer, hits[^1]);
    }

    [Fact]
    public void A_word_inside_a_compound_is_found()
    {
        var hits = Best("drucker", _de);
        Assert.Equal(["Drucker", "Druckerpatrone", "Laserdrucker"], hits.Select(h => h.Term));
        Assert.Equal([MatchKind.Exact, MatchKind.StartsWith, MatchKind.Contains], hits.Select(h => h.Match));
        Assert.Equal("Laser[drucker]", Marked(hits[2]));
    }

    [Fact]
    public void Word_order_and_typos_dont_matter()
    {
        var words = Assert.Single(Best("dog cattle australian", _en));
        Assert.Equal((MatchKind.Words, "[Australian] [Cattle] [Dog]"), (words.Match, Marked(words)));

        var typos = Best("dog catle austrailan", _en);
        Assert.Equal("Australian Cattle Dog", typos[0].Term);
        Assert.Equal(MatchKind.Similar, typos[0].Match);
    }

    [Fact]
    public void Other_forms_of_a_word_are_found_by_its_stem()
    {
        Assert.Equal([("[studies]", MatchKind.WordForm), ("case [studies]", MatchKind.WordFormWithin)], Best("study", _en).Select(h => (Marked(h), h.Match)));

        var linguistic = _tb.Search(new SearchQuery("printer", _en) { Mode = SearchMode.Linguistic, MaxHits = 200 });
        Assert.Equal(["printer", "printers", "laser printer", "printer cartridge"], linguistic.Select(h => h.Term));
        Assert.Equal([MatchKind.Exact, MatchKind.WordForm, MatchKind.Words, MatchKind.Words], linguistic.Select(h => h.Match));
    }

    [Fact]
    public void Case_accents_hyphens_spaces_eszett_and_widths_are_folded()
    {
        Assert.Equal("[e-mail] address", Marked(Best("EMAIL", _en)[0]));
        Assert.Equal(MatchKind.Exact, Best("e mail address", _en)[0].Match);
        Assert.Equal(MatchKind.Exact, Best("email-adresse", _de)[0].Match);
        Assert.Equal(("Straße", MatchKind.Exact), (Best("STRASSE", _de)[0].Term, Best("STRASSE", _de)[0].Match));
        Assert.Equal(("printer", MatchKind.Exact), (Best("ＰＲＩＮＴＥＲ", _en)[0].Term, Best("ＰＲＩＮＴＥＲ", _en)[0].Match));
        // Half-width katakana meet full-width, and Japanese matches inside a term from one character.
        Assert.Equal("ｲﾝｸ", Best("インク", _ja)[0].Term);
        Assert.Equal("プ[リ]ンター", Marked(Assert.Single(Best("リ", _ja))));

        // Accents are left out unless asked for.
        Assert.Equal(MatchKind.Exact, Best("eclair", _en)[0].Match);
        Assert.DoesNotContain(Best("eclair", _en, accents: true), h => h.Match == MatchKind.Exact);
        Assert.Equal(MatchKind.Exact, Best("ÉCLAIR", _en, accents: true)[0].Match);
    }

    [Fact]
    public void The_normaliser_maps_folded_text_back_to_the_term()
    {
        var culture = CultureInfo.GetCultureInfo("de-DE");
        var folded = TermKey.Fold("Groß-  Straße", culture, matchAccents: false, compact: false);
        Assert.Equal("gross- strasse", folded.Text);
        Assert.Equal(new TextSpan(3, 1), folded.Original(3, 2)); // "ss" came from "ß"
        Assert.Equal(new TextSpan(7, 6), folded.Original(7, 7)); // "strasse" from "Straße"
        Assert.Equal("grossstrasse", TermKey.Fold("Groß-  Straße", culture, false, compact: true).Text);
        Assert.Equal("oeuvre", TermKey.Fold("Œuvre", CultureInfo.GetCultureInfo("fr-FR"), false, true).Text);
        Assert.Equal("fine", TermKey.Fold("ﬁne", CultureInfo.InvariantCulture, false, true).Text);
        Assert.Equal("йод", TermKey.Fold("Йод", CultureInfo.GetCultureInfo("ru-RU"), false, true).Text);
        Assert.Equal("ежик", TermKey.Fold("Ёжик", CultureInfo.GetCultureInfo("ru-RU"), false, true).Text);
        Assert.Equal("é", TermKey.Fold("É", CultureInfo.InvariantCulture, true, true).Text.Normalize(System.Text.NormalizationForm.FormD));
        Assert.Equal([new TextSpan(0, 7), new TextSpan(8, 6)], TermKey.Words("printer cables"));
    }

    [Fact]
    public void Pattern_search_uses_a_regular_expression()
    {
        var hits = _tb.Search(new SearchQuery("print\\w+s$", _en) { Mode = SearchMode.Pattern });
        Assert.Equal("[printers]", Marked(Assert.Single(hits)));
        Assert.ThrowsAny<ArgumentException>(() => _tb.Search(new SearchQuery("print(", _en) { Mode = SearchMode.Pattern }));
    }

    [Fact]
    public void Every_language_is_searched_at_once_and_each_hit_says_which()
    {
        var hits = _tb.Search(new SearchQuery("drucker", _en) { Mode = SearchMode.BestMatch, IndexIds = [_en, _de, _ja], MaxHits = 200 });
        Assert.Equal(["Drucker", "Druckerpatrone", "Laserdrucker"], hits.Where(h => h.IndexId == _de).Select(h => h.Term));
        Assert.Equal(MatchKind.Exact, hits[0].Match);

        // A batch's "search hits" covers them too.
        var normal = _tb.Search(new SearchQuery("ink", _en) { IndexIds = [_en, _de] });
        Assert.Equal([("ink", _en)], normal.Select(h => (h.Term, h.IndexId)));
    }

    [Fact]
    public void Old_modes_now_say_how_they_matched()
    {
        var starts = _tb.Search(new SearchQuery("PRINT", _en));
        Assert.All(starts, h => Assert.Equal(MatchKind.StartsWith, h.Match));
        Assert.Contains("[print]er cartridge", starts.Select(Marked));
        var exact = Assert.Single(_tb.Search(new SearchQuery("Printer", _en) { Mode = SearchMode.Exact }));
        Assert.Equal("[printer]", Marked(exact));
        var full = _tb.Search(new SearchQuery("printer", _en) { Mode = SearchMode.FullText });
        Assert.Contains("laser [printer]", full.Select(Marked));
    }
}
