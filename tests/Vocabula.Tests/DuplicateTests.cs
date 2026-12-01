using System.Diagnostics;
using Microsoft.Data.Sqlite;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Search;
using Vocabula.Terminology.Storage;

namespace Vocabula.Tests;

/// <summary>
/// Duplicate entries (#52): finding them by language and comparison, merging (terms and fields combined, differences
/// chosen, files copied, links repointed, history) with Undo, and compacting.
/// </summary>
public sealed class DuplicateTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "VocabulaTests", Guid.NewGuid().ToString("N"));

    public DuplicateTests() => Directory.CreateDirectory(_folder);

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    /// <summary>English, German and Japanese; Subject (entry, once), Note (each language), Status (picklist, term, once), Image.</summary>
    private static TermbaseDefinition Definition()
    {
        var def = new TermbaseDefinition { Name = "Duplicates" };
        def.Languages.Add(new IndexDefinition("English", "EN-GB"));
        def.Languages.Add(new IndexDefinition("German", "DE-DE"));
        def.Languages.Add(new IndexDefinition("Japanese", "JA"));
        def.Fields.Add(new FieldDefinition { Name = "Subject" });
        def.Fields.Add(new FieldDefinition { Name = "Note" });
        def.Fields.Add(new FieldDefinition { Name = "Status", Type = FieldType.Picklist, Picklist = { "Approved", "Forbidden" } });
        def.Fields.Add(new FieldDefinition { Name = "Image", Type = FieldType.Multimedia });
        def.Structure.Children.Insert(0, new StructureNode { Name = "Subject", Level = StructureLevel.Field, Multiple = false });
        def.Structure.Children.Insert(1, new StructureNode { Name = "Image", Level = StructureLevel.Field });
        def.IndexLevel!.Children.Insert(0, new StructureNode { Name = "Note", Level = StructureLevel.Field });
        def.TermLevel!.Children.Add(new StructureNode { Name = "Status", Level = StructureLevel.Field, Multiple = false });
        return def;
    }

    private TtbTermbase Termbase() => TtbTermbase.Create(Path.Combine(_folder, "Dup.ttb"), Definition());

    private static Entry Make(string? subject, params (string Language, string Locale, string Term, string? Status)[] terms)
    {
        var e = Entry.New();
        if (subject is not null) e.AddField("Subject", subject);
        foreach (var (language, locale, term, status) in terms)
        {
            var lg = e.Language(language) ?? e.AddLanguage(language, locale);
            var tg = lg.AddTerm(term);
            if (status is not null) tg.AddField("Status", status);
        }
        return e;
    }

    [Fact]
    public void Duplicates_are_found_by_language_and_comparison()
    {
        using var tb = Termbase();
        tb.AddEntry(Make(null, ("English", "EN-GB", "printer", null), ("German", "DE-DE", "Drucker", null)), "ann");
        tb.AddEntry(Make(null, ("English", "EN-GB", "Printer", null)), "ann");
        tb.AddEntry(Make(null, ("German", "DE-DE", "drucker", null)), "ann");
        tb.AddEntry(Make(null, ("English", "EN-GB", "café", null)), "ann");
        tb.AddEntry(Make(null, ("English", "EN-GB", "cafe", null)), "ann");
        tb.AddEntry(Make(null, ("Japanese", "JA", "プリンター", null)), "ann");
        tb.AddEntry(Make(null, ("Japanese", "JA", "ﾌﾟﾘﾝﾀｰ", null)), "ann");

        Assert.Empty(tb.FindDuplicates(null, DuplicateMatch.Exactly, cancel: Cancel));

        var byCase = tb.FindDuplicates(null, DuplicateMatch.IgnoringCase, cancel: Cancel);
        Assert.Contains(byCase, g => g.Language == "English" && g.Entries.SequenceEqual([1, 2]));
        Assert.Contains(byCase, g => g.Language == "German" && g.Entries.SequenceEqual([1, 3]));
        Assert.Contains(byCase, g => g.Language == "Japanese" && g.Entries.SequenceEqual([6, 7]));
        Assert.DoesNotContain(byCase, g => g.Entries.Contains(4));

        var accents = tb.FindDuplicates("English", DuplicateMatch.IgnoringCaseAndAccents, cancel: Cancel);
        Assert.Equal(2, accents.Count);
        Assert.All(accents, g => Assert.Equal("English", g.Language));
        Assert.Contains(accents, g => g.Entries.SequenceEqual([4, 5]));
    }

    [Fact]
    public void A_search_again_tells_which_groups_are_gone()
    {
        using var tb = Termbase();
        tb.AddEntry(Make(null, ("English", "EN-GB", "printer", null)), "ann");
        tb.AddEntry(Make(null, ("English", "EN-GB", "Printer", null)), "ann");
        tb.AddEntry(Make(null, ("English", "EN-GB", "printer", null)), "ann");
        tb.AddEntry(Make(null, ("English", "EN-GB", "toner", null)), "ann");
        tb.AddEntry(Make(null, ("English", "EN-GB", "toner", null)), "ann");
        var before = tb.FindDuplicates(null, DuplicateMatch.IgnoringCase, cancel: Cancel);
        var printer = before.Single(g => g.Entries.Contains(1));
        var toner = before.Single(g => g.Entries.Contains(4));

        // One printer goes: the group is still there, with two entries.  A toner's term changes: that group is gone.
        tb.DeleteEntries([3], "ann", cancel: Cancel);
        var e = tb.GetEntry(5)!;
        e.Language("English")!.Terms.First().Text = "toner cartridge";
        tb.UpdateEntry(e, "ann");

        var later = tb.FindDuplicates(null, DuplicateMatch.IgnoringCase, cancel: Cancel);
        Assert.Equal([1, 2], printer.FoundIn(later)!.Entries);
        Assert.Null(toner.FoundIn(later));
    }

    [Fact]
    public void A_merge_combines_terms_and_fields_and_lists_differences()
    {
        var a = Make("Printing", ("English", "EN-GB", "printer", "Approved"), ("German", "DE-DE", "Drucker", null));
        a.Id = 1;
        var b = Make("Office", ("English", "EN-GB", "printer", "Forbidden"), ("English", "EN-GB", "printing device", null), ("Japanese", "JA", "プリンター", null));
        b.Id = 2;
        b.Language("English")!.AddField("Note", "From the second source");

        var result = DuplicateMerge.Build([a, b], Definition());
        var merged = result.Merged;
        Assert.Equal(["printer", "printing device"], merged.Language("English")!.Terms.Select(t => t.Text));
        Assert.Equal("プリンター", merged.Language("Japanese")!.Terms.Single().Text);
        Assert.Equal("From the second source", merged.Language("English")!.Fields.Single().Value);
        Assert.Equal(2, result.Conflicts.Count);
        var subject = result.Conflicts.Single(c => c.Field == "Subject");
        Assert.Equal([(1, "Printing"), (2, "Office")], subject.Options);
        Assert.Equal("Printing", merged.Fields.Single(f => f.Type == "Subject").Value);
        var status = result.Conflicts.Single(c => c.Field == "Status");
        Assert.Equal(("English", "printer"), (status.Language, status.Term));

        var chosen = DuplicateMerge.Build([a, b], Definition(), new Dictionary<string, int> { [subject.Key] = 1, [status.Key] = 1 }).Merged;
        Assert.Equal("Office", chosen.Fields.Single(f => f.Type == "Subject").Value);
        Assert.Equal("Forbidden", chosen.Language("English")!.Terms.First().Fields.Single().Value);
        Assert.DoesNotContain(EntryValidator.Check(chosen, Definition()), p => p.IsError);
    }

    [Fact]
    public void Saving_a_merge_deletes_the_others_copies_files_repoints_links_and_undoes()
    {
        using var tb = Termbase();
        tb.AddEntry(Make("Printing", ("English", "EN-GB", "printer", "Approved")), "ann");
        var second = Make(null, ("English", "EN-GB", "printer", null), ("German", "DE-DE", "Drucker", null));
        second.AddField("Image", "").AttachFile(new StoredFile("png", [1, 2, 3]), "printer.png");
        tb.AddEntry(second, "ann");
        var third = Make(null, ("English", "EN-GB", "paper", null));
        third.Language("English")!.AddField("Note", "").SetValue("See the printer", [new FieldLink("printer", "Clink", "2")]);
        tb.AddEntry(third, "ann");
        var before = tb.EntryIds().Select(id => tb.GetStoredText(id)).ToList();

        var merge = DuplicateMerge.Build([tb.GetEntry(1)!, tb.GetEntry(2)!], tb.Definition);
        var undo = tb.MergeEntries(1, merge.Merged, [2], "bob");

        Assert.Null(tb.GetEntry(2));
        var kept = tb.GetEntry(1)!;
        Assert.Equal("Drucker", kept.Language("German")!.Terms.Single().Text);
        Assert.Equal("bob", kept.Transactions.Last(t => t.Type == "modification").User);
        var image = kept.Fields.Single(f => f.Type == "Image");
        Assert.Equal([1, 2, 3], tb.GetFile(image.MultimediaId!.Value)!.Data);
        Assert.Equal("1", tb.GetEntry(3)!.Language("English")!.Fields.Single().Links.Single().Target);
        var german = tb.Indexes.Single(i => i.Name == "German").Id;
        Assert.Equal([1], tb.Search(new SearchQuery("Drucker", german)).Select(h => h.EntryId));

        tb.UndoBatch(undo, "Tester");
        Assert.Equal(before, tb.EntryIds().Select(id => tb.GetStoredText(id)));
        Assert.Equal([2], tb.Search(new SearchQuery("Drucker", german)).Select(h => h.EntryId));
        Assert.Equal([1, 2, 3], tb.GetFile(tb.GetEntry(2)!.Fields.Single(f => f.Type == "Image").MultimediaId!.Value)!.Data);
    }

    [Fact]
    public void A_merge_with_a_locked_entry_changes_nothing()
    {
        using var tb = Termbase();
        tb.AddEntry(Make(null, ("English", "EN-GB", "printer", null)), "ann");
        tb.AddEntry(Make(null, ("English", "EN-GB", "printer", null)), "ann");
        var before = tb.EntryIds().Select(id => tb.GetStoredText(id)).ToList();
        using (var c = new SqliteConnection($"Data Source={tb.FilePath};Pooling=False"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "INSERT INTO mtLocks (ConceptId, Lock, SessionId) VALUES (2, 'other', 'other')";
            cmd.ExecuteNonQuery();
        }
        var merge = DuplicateMerge.Build([tb.GetEntry(1)!, tb.GetEntry(2)!], tb.Definition);
        Assert.Equal(TermbaseError.EntryLocked, Assert.Throws<TermbaseException>(() => tb.MergeEntries(1, merge.Merged, [2], "bob")).Error);
        Assert.Equal(before, tb.EntryIds().Select(id => tb.GetStoredText(id)));
    }

    [Fact]
    public void Compacting_gives_back_free_space_and_keeps_the_entries()
    {
        using var tb = Termbase();
        for (var i = 0; i < 400; i++)
        {
            var e = Make(new string('x', 200), ("English", "EN-GB", $"term {i:000}", null));
            tb.AddEntry(e, "ann");
        }
        tb.DeleteEntries(Enumerable.Range(1, 380), "Tester", cancel: Cancel);
        tb.Checkpoint();
        var info = tb.CompactInfo();
        Assert.True(info.Free > 0, $"free {info.Free}");
        var remaining = tb.EntryIds().Select(id => tb.GetStoredText(id)).ToList();

        var (before, after) = tb.Compact();
        Assert.True(after < before, $"{before} to {after}");
        Assert.Equal(0, tb.CompactInfo().Free);
        Assert.Equal(remaining, tb.EntryIds().Select(id => tb.GetStoredText(id)));
        var english = tb.Indexes.Single(i => i.Name == "English").Id;
        Assert.Single(tb.Search(new SearchQuery("term 390", english)));
    }

    [Fact]
    public void Duplicates_on_IATE_in_reasonable_time()
    {
        Assert.SkipWhen(TestData.Folder is null, "VOCABULA_TESTDATA is not set.");
        var file = Directory.GetFiles(TestData.Folder!, "IATE*.ttb", SearchOption.AllDirectories).FirstOrDefault();
        Assert.SkipWhen(file is null, "No IATE .ttb in the test data.");
        using var tb = TtbTermbase.Open(file!, readOnly: true);
        var watch = Stopwatch.StartNew();
        var groups = tb.FindDuplicates(null, DuplicateMatch.IgnoringCaseAndAccents, cancel: Cancel);
        var time = watch.Elapsed;
        if (Environment.GetEnvironmentVariable("VOCABULA_TESTOUT") is { Length: > 0 } outDir)
            File.WriteAllText(Path.Combine(outDir, "duplicates-timing.txt"), $"IATE {tb.EntryCount} entries, {tb.Indexes.Count} languages: {groups.Count} groups in {time.TotalSeconds:F1} s");
        Assert.True(time < TimeSpan.FromMinutes(1), time.ToString());
    }
}
