using System.Diagnostics;
using Microsoft.Data.Sqlite;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Search;
using Vocabula.Terminology.Storage;

namespace Vocabula.Tests;

public sealed class SearchTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "VocabulaTests", Guid.NewGuid().ToString("N"));
    private readonly TtbTermbase _tb;
    private readonly long _en, _fr, _ja;

    public SearchTests()
    {
        Directory.CreateDirectory(_folder);
        var def = new TermbaseDefinition { Name = "Search" };
        def.Languages.Add(new IndexDefinition("English", "EN-GB"));
        def.Languages.Add(new IndexDefinition("French", "FR-FR"));
        def.Languages.Add(new IndexDefinition("Japanese", "JA-JP"));
        def.Fields.Add(new FieldDefinition { Name = "Definition" });
        _tb = TtbTermbase.Create(Path.Combine(_folder, "Search.ttb"), def);
        _en = _tb.Indexes.Single(i => i.Name == "English").Id;
        _fr = _tb.Indexes.Single(i => i.Name == "French").Id;
        _ja = _tb.Indexes.Single(i => i.Name == "Japanese").Id;

        Add(["printer"], ["imprimante"], ["プリンター"], "A device that prints on paper.");
        Add(["Printer cable"], ["câble d'imprimante"], [], null);
        Add(["print head", "printhead"], ["tête d'impression"], ["印刷ヘッド"], null);
        Add(["paper tray"], ["bac à papier"], [], "Holds the PAPER for printing.");
        Add(["Zebra printer"], [], [], null);
        Add(["éclair"], ["éclair"], [], null);
        Add(["ink"], ["encre"], ["インク"], "Coloured liquid used for printing.");
    }

    private void Add(string[] en, string[] fr, string[] ja, string? definition)
    {
        var e = Entry.New();
        foreach (var (name, code, terms) in new[] { ("English", "EN-GB", en), ("French", "FR-FR", fr), ("Japanese", "JA-JP", ja) })
        {
            if (terms.Length == 0) continue;
            var lg = e.AddLanguage(name, code);
            if (name == "English" && definition is not null) lg.AddField("Definition", definition);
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

    private List<string> Terms(SearchQuery q) => _tb.Search(q).Select(h => h.Term).ToList();

    [Fact]
    public void The_browse_list_is_alphabetical_ignoring_case_and_accents_last()
    {
        var list = _tb.TermList(_en);
        Assert.Equal(["éclair", "ink", "paper tray", "print head", "printer", "Printer cable", "printhead", "Zebra printer"], list.All.Select(t => t.Text));
        Assert.Equal(3, list.Find("print h"));
        Assert.Equal(list.Count, list.Find("zz"));
    }

    [Fact]
    public void Normal_search_finds_terms_starting_with_the_text()
    {
        Assert.Equal(["print head", "printer", "Printer cable", "printhead"], Terms(new SearchQuery("PRINT", _en)));
        Assert.Equal(["éclair"], Terms(new SearchQuery("Écl", _en)));
        Assert.Equal(["プリンター"], Terms(new SearchQuery("プリ", _ja)));
        Assert.Equal(2, _tb.Search(new SearchQuery("print", _en) { MaxHits = 2 }).Count);
    }

    [Fact]
    public void Wildcards_match_any_letters_or_one()
    {
        Assert.Equal(["printer", "Printer cable", "Zebra printer"], Terms(new SearchQuery("*printer*", _en)));
        // "?" needs one more letter, so "Zebra printer", which ends there, is not a hit.
        Assert.Equal(["Printer cable"], Terms(new SearchQuery("*printer?*", _en)));
        Assert.Equal(["print head", "printhead"], Terms(new SearchQuery("print*head", _en)));
        Assert.Equal(["ink"], Terms(new SearchQuery("i?k", _en)));
    }

    [Fact]
    public void Exact_search_ignores_case_only()
    {
        Assert.Equal(["printer"], Terms(new SearchQuery("PRINTER", _en) { Mode = SearchMode.Exact }));
        Assert.Empty(Terms(new SearchQuery("eclair", _en) { Mode = SearchMode.Exact }));
    }

    [Fact]
    public void Fuzzy_search_finds_misspellings_best_first()
    {
        var hits = _tb.Search(new SearchQuery("pritner", _en) { Mode = SearchMode.Fuzzy });
        Assert.Equal("printer", hits[0].Term);
        Assert.All(hits, h => Assert.InRange(h.Score, Fuzzy.DefaultMinimum, 99));
        Assert.Equal(100, Fuzzy.Score("Printer", "printer"));
        Assert.True(Fuzzy.Score("printer", "printers") > Fuzzy.Score("printer", "pointer"));
        Assert.Equal(0, Fuzzy.Score("ink", "printer cable"));
    }

    [Fact]
    public void Full_text_finds_words_in_terms_and_text_in_fields()
    {
        var hits = _tb.Search(new SearchQuery("printer", _en) { Mode = SearchMode.FullText });
        Assert.Equal(["printer", "Printer cable", "Zebra printer"], hits.Where(h => h.FieldName is null).Select(h => h.Term));

        var fields = _tb.Search(new SearchQuery("paper", _en) { Mode = SearchMode.FullText });
        Assert.Contains(fields, h => h.Term == "printer" && h.FieldName == "Definition");
        Assert.Contains(fields, h => h.Term == "paper tray" && h.FieldName is null);
        Assert.DoesNotContain(fields, h => h.Term == "paper tray" && h.FieldName is not null);
    }

    [Fact]
    public void Target_required_keeps_entries_with_a_term_in_the_target()
    {
        // "printhead" is a synonym in the entry that has a Japanese term; "Printer cable" has none.
        Assert.Equal(["print head", "printer", "printhead"], Terms(new SearchQuery("print", _en) { TargetIndexId = _ja }));
        Assert.Equal(["Zebra printer"], Terms(new SearchQuery("zebra", _en)));
        Assert.Empty(Terms(new SearchQuery("zebra", _en) { TargetIndexId = _fr }));
    }

    [Fact]
    public void The_browse_list_follows_changes()
    {
        Assert.DoesNotContain(_tb.TermList(_en).All, t => t.Text == "toner");
        Add(["toner"], [], [], null);
        Assert.Contains(_tb.TermList(_en).All, t => t.Text == "toner");

        // A change made by another program is picked up too.
        using (var other = new SqliteConnection($"Data Source={_tb.FilePath};Pooling=False"))
        {
            other.Open();
            using var cmd = other.CreateCommand();
            cmd.CommandText = $"UPDATE mtTerms SET TermText = 'toner cartridge' WHERE TermText = 'toner'";
            cmd.ExecuteNonQuery();
        }
        Assert.Contains(_tb.TermList(_en).All, t => t.Text == "toner cartridge");
    }

    [Fact]
    public void Searching_a_large_termbase_is_quick()
    {
        var file = TestData.TtbFiles().FirstOrDefault(f => Path.GetFileName(f).StartsWith("IATE", StringComparison.OrdinalIgnoreCase));
        Assert.SkipWhen(file is null, "No IATE termbase in the test data.");
        using var tb = TtbTermbase.Open(file!, readOnly: true);
        var english = tb.Indexes.First(i => i.Name == "English").Id;

        var watch = Stopwatch.StartNew();
        var list = tb.TermList(english);
        var build = watch.ElapsedMilliseconds;
        watch.Restart();
        tb.Search(new SearchQuery("agri", english));
        var normal = watch.ElapsedMilliseconds;
        watch.Restart();
        var fuzzy = tb.Search(new SearchQuery("agricultre", english) { Mode = SearchMode.Fuzzy });
        var fuzzyTime = watch.ElapsedMilliseconds;
        watch.Restart();
        tb.Search(new SearchQuery("water", english) { Mode = SearchMode.FullText });
        var fullText = watch.ElapsedMilliseconds;
        // Best match (#64): the first search works the terms out for matching; later ones reuse them.
        watch.Restart();
        tb.Search(new SearchQuery("agricultural policy", english) { Mode = SearchMode.BestMatch, MaxHits = 200 });
        var bestFirst = watch.ElapsedMilliseconds;
        watch.Restart();
        var best = tb.Search(new SearchQuery("policy agricultre", english) { Mode = SearchMode.BestMatch, MaxHits = 200 });
        var bestTime = watch.ElapsedMilliseconds;

        var timing = $"IATE English: {list.Count} terms; list {build} ms, normal {normal} ms, fuzzy {fuzzyTime} ms ({fuzzy.Count} hits), full text {fullText} ms, best match {bestFirst} ms first then {bestTime} ms ({best.Count} hits)";
        TestContext.Current.TestOutputHelper?.WriteLine(timing);
        // With VOCABULA_TESTOUT set, the timings are kept beside the sample termbase.
        if (Environment.GetEnvironmentVariable("VOCABULA_TESTOUT") is { Length: > 0 } outFolder)
            File.WriteAllText(Path.Combine(outFolder, "search-timing.txt"), timing);
        Assert.True(build < 3000, $"Building the list took {build} ms.");
        Assert.True(normal < 200 && fuzzyTime < 3000 && fullText < 5000, $"normal {normal} ms, fuzzy {fuzzyTime} ms, full text {fullText} ms");
        Assert.True(bestFirst < 3000 && bestTime < 1000, $"best match {bestFirst} ms first, then {bestTime} ms");
        Assert.NotEmpty(fuzzy);
        Assert.NotEmpty(best);
    }
}
