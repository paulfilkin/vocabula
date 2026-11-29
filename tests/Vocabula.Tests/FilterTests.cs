using System.Diagnostics;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Xsl;
using Microsoft.Data.Sqlite;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Search;
using Vocabula.Terminology.Storage;

namespace Vocabula.Tests;

/// <summary>
/// Filters (#53): reading and writing the stored form Trados Studio and MultiTerm use, the entries conditions select
/// (terms, field types, history, and and or), saving and deleting, starter filters, and filtered lists, searches,
/// batches and duplicates.  The stylesheet written for MultiTerm is run here as MultiTerm runs it.
/// </summary>
public sealed class FilterTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "VocabulaTests", Guid.NewGuid().ToString("N"));

    public FilterTests() => Directory.CreateDirectory(_folder);

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    /// <summary>English and German; Subject (entry text), Note (language text), Status (term picklist), Pages (entry number), Checked (entry date), Reviewed (entry yes/no).</summary>
    private static TermbaseDefinition Definition()
    {
        var def = new TermbaseDefinition { Name = "Filters" };
        def.Languages.Add(new IndexDefinition("English", "EN-GB"));
        def.Languages.Add(new IndexDefinition("German", "DE-DE"));
        def.Fields.Add(new FieldDefinition { Name = "Subject" });
        def.Fields.Add(new FieldDefinition { Name = "Note" });
        def.Fields.Add(new FieldDefinition { Name = "Status", Type = FieldType.Picklist, Picklist = { "Approved", "Draft" } });
        def.Fields.Add(new FieldDefinition { Name = "Pages", Type = FieldType.Number });
        def.Fields.Add(new FieldDefinition { Name = "Checked", Type = FieldType.Date });
        def.Fields.Add(new FieldDefinition { Name = "Reviewed", Type = FieldType.Boolean });
        foreach (var name in new[] { "Subject", "Pages", "Checked", "Reviewed" })
            def.Structure.Children.Insert(0, new StructureNode { Name = name, Level = StructureLevel.Field, Multiple = false });
        def.IndexLevel!.Children.Insert(0, new StructureNode { Name = "Note", Level = StructureLevel.Field });
        def.TermLevel!.Children.Add(new StructureNode { Name = "Status", Level = StructureLevel.Field, Multiple = false });
        return def;
    }

    /// <summary>
    /// 1 printer (Drucker, Draft; Subject Office; 12 pages; checked 2026-03-01; reviewed);
    /// 2 paper, sheet (Papier; Approved; Subject Printing; 3.5 pages);
    /// 3 toner (no German; Approved; checked 2026-06-15);
    /// 4 Ink (Tinte, Tintenpatrone; a note "see ink cartridge").
    /// </summary>
    private TtbTermbase Termbase()
    {
        var tb = TtbTermbase.Create(Path.Combine(_folder, "Filters.ttb"), Definition());
        var e1 = Entry.New();
        e1.AddField("Subject", "Office");
        e1.AddField("Pages", "12");
        e1.AddField("Checked", "2026-03-01-10:00:00");
        e1.AddField("Reviewed", "√");
        e1.AddLanguage("English", "EN-GB").AddTerm("printer").AddField("Status", "Draft");
        e1.AddLanguage("German", "DE-DE").AddTerm("Drucker");
        tb.AddEntry(e1, "ann");
        var e2 = Entry.New();
        e2.AddField("Subject", "Printing");
        e2.AddField("Pages", "3.5");
        var en2 = e2.AddLanguage("English", "EN-GB");
        en2.AddTerm("paper").AddField("Status", "Approved");
        en2.AddTerm("sheet");
        e2.AddLanguage("German", "DE-DE").AddTerm("Papier");
        tb.AddEntry(e2, "bob");
        var e3 = Entry.New();
        e3.AddField("Checked", "2026-06-15-09:30:00");
        e3.AddLanguage("English", "EN-GB").AddTerm("toner").AddField("Status", "Approved");
        tb.AddEntry(e3, "ann");
        var e4 = Entry.New();
        var en4 = e4.AddLanguage("English", "EN-GB");
        en4.AddTerm("Ink");
        en4.AddField("Note", "see ink cartridge");
        var de4 = e4.AddLanguage("German", "DE-DE");
        de4.AddTerm("Tinte");
        de4.AddTerm("Tintenpatrone");
        tb.AddEntry(e4, "ann");
        return tb;
    }

    private static int[] Ids(HashSet<int> set) => set.Order().ToArray();

    [Fact]
    public void Conditions_on_terms_select_entries()
    {
        using var tb = Termbase();
        int[] Run(params FilterCondition[] c) => Ids(tb.FilterEntries(c, "English", "German", Cancel));

        Assert.Equal([1, 2, 3, 4], Run());
        Assert.Equal([4], Run(FilterCondition.Term("English", FilterOperator.Equals, "ink")));
        Assert.Equal([1, 2, 3], Run(FilterCondition.Term("English", FilterOperator.NotEqual, "INK")));
        Assert.Equal([2], Run(FilterCondition.Term(FilterCondition.Source, FilterOperator.HasSynonyms)));
        Assert.Equal([4], Run(FilterCondition.Term(FilterCondition.AnyIndex, FilterOperator.HasSynonyms) with { Index = FilterCondition.Target }));
        Assert.Equal([3], Run(FilterCondition.Term(FilterCondition.Target, FilterOperator.IsMissing)));
        Assert.Equal([1, 2], Run(FilterCondition.Term(FilterCondition.AnyIndex, FilterOperator.Contains, "er"),
            FilterCondition.Term("German", FilterOperator.IsNotMissing)));
        Assert.Equal([2, 4], Run(FilterCondition.Term(FilterCondition.AnyIndex, FilterOperator.BeginsWith, "tint"), FilterCondition.Term("English", FilterOperator.EndsWith, "eet") with { And = false }));
        Assert.Equal([1, 3, 4], Run(FilterCondition.Term(FilterCondition.AnyIndex, FilterOperator.NoSynonyms) with { Index = FilterCondition.Source }));
        // The first term only.
        Assert.Empty(Run(FilterCondition.Term("English", FilterOperator.Equals, "sheet") with { Terms = FilterTerms.First }));
        // Without a target language, Target matches no language.
        Assert.Equal([1, 2, 3, 4], Ids(tb.FilterEntries([FilterCondition.Term(FilterCondition.Target, FilterOperator.IsMissing)], "English", null, Cancel)));
    }

    [Fact]
    public void Conditions_on_fields_follow_their_types()
    {
        using var tb = Termbase();
        int[] Run(params FilterCondition[] c) => Ids(tb.FilterEntries(c, "English", "German", Cancel));

        Assert.Equal([2, 3], Run(FilterCondition.OnField("Status", FilterLevel.Term, "English", FilterOperator.Equals, "approved")));
        Assert.Equal([1, 4], Run(FilterCondition.OnField("Status", FilterLevel.Term, "English", FilterOperator.NotEqual, "Approved")));
        Assert.Equal([4], Run(FilterCondition.OnField("Status", FilterLevel.Term, FilterCondition.Source, FilterOperator.IsMissing)));
        Assert.Equal([4], Run(FilterCondition.OnField("Note", FilterLevel.Language, FilterCondition.AnyIndex, FilterOperator.Contains, "INK")));
        Assert.Equal([1, 2], Run(FilterCondition.OnField("Subject", FilterLevel.Entry, "", FilterOperator.IsNotMissing)));
        Assert.Equal([1], Run(FilterCondition.OnField("Pages", FilterLevel.Entry, "", FilterOperator.Greater, "4")));
        Assert.Equal([2], Run(FilterCondition.OnField("Pages", FilterLevel.Entry, "", FilterOperator.Between, "3", "3.9")));
        // MultiTerm's padded numbers read as numbers.
        Assert.Equal([2], Run(FilterCondition.OnField("Pages", FilterLevel.Entry, "", FilterOperator.Equals, "000000000000000003.50000")));
        Assert.Equal([3], Run(FilterCondition.OnField("Checked", FilterLevel.Entry, "", FilterOperator.Greater, "2026-03-01")));
        Assert.Equal([1], Run(FilterCondition.OnField("Checked", FilterLevel.Entry, "", FilterOperator.Equals, "2026-03-01T23:59:00")));
        Assert.Equal([1], Run(FilterCondition.OnField("Reviewed", FilterLevel.Entry, "", FilterOperator.Equals, "√")));
        Assert.Equal([2, 3, 4], Run(FilterCondition.OnField("Reviewed", FilterLevel.Entry, "", FilterOperator.NotEqual, "√")));
        Assert.Equal([2], Run(new FilterCondition(FilterCondition.EntryLevel, FilterCondition.HistoryPath(created: true, date: false), FilterLevel.Entry, FilterOperator.Equals, "BOB")));
        var today = DateTime.Now.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal([1, 2, 3, 4], Run(new FilterCondition(FilterCondition.EntryLevel, FilterCondition.HistoryPath(created: true, date: true), FilterLevel.Entry, FilterOperator.Equals, today)));
        Assert.Equal([2, 3], Run(new FilterCondition(FilterCondition.EntryLevel, FilterCondition.EntryNumberPath, FilterLevel.Entry, FilterOperator.Between, "2", "3")));
    }

    [Fact]
    public void And_is_taken_before_or()
    {
        using var tb = Termbase();
        // Approved and German missing, or a German term starting "Tint": (3) or (4).
        var conditions = new[]
        {
            FilterCondition.OnField("Status", FilterLevel.Term, "English", FilterOperator.Equals, "Approved"),
            FilterCondition.Term("German", FilterOperator.IsMissing),
            FilterCondition.Term("German", FilterOperator.BeginsWith, "Tint") with { And = false },
        };
        Assert.Equal([3, 4], Ids(tb.FilterEntries(conditions, cancel: Cancel)));
    }

    [Fact]
    public void A_filter_made_elsewhere_is_read_from_its_conditions()
    {
        // The form Trados Studio and MultiTerm save (research 8.2), with invented values.
        const string body = """
            <Output><Object><Paths simple="1"><cond id="10" opType="1" display="0" selection="0" selOp="8" val1="" val2="" CondPath="Source-&gt;Term" parent="Source/Term" prevOp="1" applyOn="0"/></Paths><conds><cond index="Source" relPath="tG/t" level="1" operator="14" val1="" val2="" prevConditionAnd="1" applyOn="0"/>
            <cond index="German" relPath="dG[d/@type='Note']/d" level="1" operator="7" val1="a &amp; b" val2="" prevConditionAnd="0" applyOn="0"/>
            </conds></Object><Filter><xsl:stylesheet version="1.0" xmlns:xsl="http://www.w3.org/1999/XSL/Transform"><xsl:output method="text"/></xsl:stylesheet></Filter></Output>
            """;
        var conditions = FilterXml.Read(body)!;
        Assert.Equal(2, conditions.Count);
        Assert.Equal((FilterCondition.Source, FilterSubject.Term, FilterLevel.Language, FilterOperator.HasSynonyms, true),
            (conditions[0].Index, conditions[0].Subject, conditions[0].Level, conditions[0].Operator, conditions[0].And));
        Assert.Equal(("Note", "a & b", false), (conditions[1].Field, conditions[1].Value1, conditions[1].And));
        // Only MultiTerm's stylesheet: nothing to read.
        Assert.Null(FilterXml.Read("<Output><Object><Paths/></Object><Filter/></Output>"));
        Assert.Null(FilterXml.Read("not xml"));
    }

    [Fact]
    public void A_saved_filter_reads_back_and_has_all_three_parts()
    {
        using var tb = Termbase();
        var conditions = new[]
        {
            FilterCondition.OnField("Status", FilterLevel.Term, "English", FilterOperator.Equals, "Approved"),
            FilterCondition.Term(FilterCondition.Target, FilterOperator.IsMissing) with { And = false },
        };
        var id = tb.SaveFilter(null, "Approved or no German", "Approved terms", conditions);
        var saved = Assert.Single(tb.Filters());
        Assert.Equal((id, "Approved or no German", "Approved terms", true), (saved.Id, saved.Name, saved.Description, saved.CanRun));
        Assert.Equal(conditions, saved.Conditions);

        var body = XDocument.Parse(FilterXml.Write(conditions, tb.Definition));
        Assert.Equal(2, body.Root!.Element("Object")!.Element("Paths")!.Elements("cond").Count());
        Assert.Equal(["1", "0"], body.Root.Element("Object")!.Element("Paths")!.Elements("cond").Select(c => (string)c.Attribute("prevOp")!));
        // MultiTerm reads the stylesheet as the first child of Filter.
        Assert.Equal("stylesheet", ((XElement)body.Root.Element("Filter")!.FirstNode!).Name.LocalName);

        Assert.Equal(TermbaseError.FilterNameTaken,
            Assert.Throws<TermbaseException>(() => tb.SaveFilter(null, "approved OR no german", "", conditions)).Error);
        tb.SaveFilter(id, "Renamed", "", [conditions[0]]);
        Assert.Equal(("Renamed", 1), (tb.Filters().Single().Name, tb.Filters().Single().Conditions.Count));
        tb.DeleteFilter(id);
        Assert.Empty(tb.Filters());
    }

    /// <summary>
    /// The stylesheet MultiTerm runs, run here on each entry's stored text as MultiTerm runs it (research 8.2: Source
    /// and Target replaced, one digit per condition, folded with prevOp): it selects the same entries as vocabula for
    /// conditions both read the same way.
    /// </summary>
    [Fact]
    public void The_stylesheet_for_MultiTerm_selects_the_same_entries()
    {
        using var tb = Termbase();
        var cases = new FilterCondition[][]
        {
            [FilterCondition.Term(FilterCondition.Source, FilterOperator.HasSynonyms)],
            [FilterCondition.Term(FilterCondition.Target, FilterOperator.IsMissing)],
            [FilterCondition.Term("German", FilterOperator.BeginsWith, "Tint")],
            [FilterCondition.Term("English", FilterOperator.EndsWith, "er")],
            [FilterCondition.OnField("Status", FilterLevel.Term, "English", FilterOperator.Equals, "Approved")],
            [FilterCondition.OnField("Note", FilterLevel.Language, "English", FilterOperator.Contains, "ink")],
            [FilterCondition.OnField("Pages", FilterLevel.Entry, "", FilterOperator.Greater, "4")],
            [FilterCondition.OnField("Checked", FilterLevel.Entry, "", FilterOperator.Between, "2026-01-01", "2026-04-01")],
            [FilterCondition.OnField("Reviewed", FilterLevel.Entry, "", FilterOperator.NotEqual, "√")],
            [FilterCondition.OnField("Subject", FilterLevel.Entry, "", FilterOperator.DoesntContain, "Print")],
            [FilterCondition.OnField("Status", FilterLevel.Term, "English", FilterOperator.Equals, "Approved"),
             FilterCondition.Term("German", FilterOperator.IsMissing),
             FilterCondition.Term("German", FilterOperator.BeginsWith, "Tint") with { And = false }],
        };
        foreach (var conditions in cases)
        {
            var expected = Ids(tb.FilterEntries(conditions, "English", "German", Cancel));
            var body = XDocument.Parse(FilterXml.Write(conditions, tb.Definition));
            var stylesheet = body.Root!.Element("Filter")!.Elements().First().ToString(SaveOptions.DisableFormatting)
                .Replace("l/@type='Source' and l/@lang='Source'", "l/@type='English' and l/@lang='EN-GB'")
                .Replace("l/@type='Target' and l/@lang='Target'", "l/@type='German' and l/@lang='DE-DE'");
            var ops = body.Root.Element("Object")!.Element("Paths")!.Elements("cond").Select(c => (string)c.Attribute("prevOp")! == "1").ToArray();
            var xslt = new XslCompiledTransform();
            using (var reader = XmlReader.Create(new StringReader(stylesheet))) xslt.Load(reader);
            var actual = tb.EntryIds().Where(id =>
            {
                var sb = new StringBuilder();
                using (var reader = XmlReader.Create(new StringReader(tb.GetStoredText(id)!)))
                using (var writer = new StringWriter(sb)) xslt.Transform(reader, null, writer);
                return Fold(sb.ToString(), ops);
            }).Order().ToArray();
            Assert.True(expected.SequenceEqual(actual), $"{string.Join(", ", conditions.Select(c => c.Path + " " + c.Operator))}: [{string.Join(",", expected)}] against [{string.Join(",", actual)}]");
        }
    }

    /// <summary>The digits folded as MultiTerm does: and before or.</summary>
    private static bool Fold(string digits, bool[] and)
    {
        var any = false;
        var group = digits[0] == '1';
        for (var i = 1; i < digits.Length; i++)
        {
            if (and[i]) group &= digits[i] == '1';
            else { any |= group; group = digits[i] == '1'; }
        }
        return any || group;
    }

    [Fact]
    public void A_new_termbase_gets_the_starter_filters()
    {
        var starters = new[]
        {
            new TtbTermbase.StarterFilter("Source has synonyms", "", [FilterCondition.Term(FilterCondition.Source, FilterOperator.HasSynonyms)]),
            new TtbTermbase.StarterFilter("No target term", "", [FilterCondition.Term(FilterCondition.Target, FilterOperator.IsMissing)]),
        };
        using var tb = TtbTermbase.Create(Path.Combine(_folder, "Starters.ttb"), Definition(), starters);
        Assert.Equal(["No target term", "Source has synonyms"], tb.Filters().Select(f => f.Name));
        Assert.All(tb.Filters(), f => Assert.True(f.CanRun));
    }

    [Fact]
    public void A_filter_narrows_the_list_searches_batches_and_duplicates()
    {
        using var tb = Termbase();
        var english = tb.Indexes.Single(i => i.Name == "English").Id;
        var approved = tb.FilterEntries([FilterCondition.OnField("Status", FilterLevel.Term, "English", FilterOperator.Equals, "Approved")], cancel: Cancel);

        Assert.Equal(["paper", "sheet", "toner"], tb.TermList(english).Only(approved).All.Select(t => t.Text));
        Assert.Equal([2], tb.Search(new SearchQuery("p", english) { Entries = approved }).Select(h => h.EntryId));
        Assert.Equal(2, tb.PreviewBatch(BatchScope.Hits(new SearchQuery("*", english) { Entries = approved }), new BatchChange(BatchVerb.Delete, null, BatchMatch.Any), cancel: Cancel).Changes);

        tb.AddEntry(MakeTerm("Toner"), "ann");
        tb.AddEntry(MakeTerm("ink"), "ann");
        Assert.Equal(2, tb.FindDuplicates("English", DuplicateMatch.IgnoringCase, cancel: Cancel).Count);
        var among = tb.FilterEntries([FilterCondition.Term("English", FilterOperator.BeginsWith, "t")], cancel: Cancel);
        Assert.Equal("toner", Assert.Single(tb.FindDuplicates("English", DuplicateMatch.IgnoringCase, cancel: Cancel, among: among)).Term.ToLowerInvariant());
    }

    private static Entry MakeTerm(string term)
    {
        var e = Entry.New();
        e.AddLanguage("English", "EN-GB").AddTerm(term);
        return e;
    }

    [Fact]
    public void Filters_in_the_test_data_read_and_run()
    {
        var found = 0;
        foreach (var file in TestData.SmallTtbFiles())
        {
            using var tb = TtbTermbase.Open(file, readOnly: true);
            var source = tb.Indexes.FirstOrDefault()?.Name;
            foreach (var filter in tb.Filters().Where(f => f.CanRun))
            {
                found++;
                var entries = tb.FilterEntries(filter.Conditions, source, null, Cancel);
                Assert.True(entries.Count <= tb.EntryCount, $"{Path.GetFileName(file)}: {filter.Name}");
            }
        }
        Assert.SkipWhen(found == 0, "No filters in the test data.");
    }

    [Fact]
    public void Filters_on_IATE_in_reasonable_time()
    {
        Assert.SkipWhen(TestData.Folder is null, "VOCABULA_TESTDATA is not set.");
        var file = Directory.GetFiles(TestData.Folder!, "IATE*.ttb", SearchOption.AllDirectories).FirstOrDefault();
        Assert.SkipWhen(file is null, "No IATE .ttb in the test data.");
        using var tb = TtbTermbase.Open(file!, readOnly: true);
        var source = tb.Indexes[0].Name;
        var target = tb.Indexes[1].Name;
        var watch = Stopwatch.StartNew();
        var synonyms = tb.FilterEntries([FilterCondition.Term(FilterCondition.Source, FilterOperator.HasSynonyms)], source, target, Cancel);
        var noTarget = tb.FilterEntries([FilterCondition.Term(FilterCondition.Target, FilterOperator.IsMissing),
            FilterCondition.Term(FilterCondition.Source, FilterOperator.Contains, "ion")], source, target, Cancel);
        var time = watch.Elapsed;
        if (Environment.GetEnvironmentVariable("VOCABULA_TESTOUT") is { Length: > 0 } outDir)
            File.WriteAllText(Path.Combine(outDir, "filters-timing.txt"), $"IATE {tb.EntryCount} entries: {synonyms.Count} with synonyms, {noTarget.Count} without a target term containing 'ion', in {time.TotalSeconds:F1} s");
        Assert.True(time < TimeSpan.FromSeconds(20), time.ToString());
    }
}
