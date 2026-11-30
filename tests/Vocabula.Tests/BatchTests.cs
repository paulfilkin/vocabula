using System.Diagnostics;
using System.Globalization;
using Microsoft.Data.Sqlite;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Search;
using Vocabula.Terminology.Storage;

namespace Vocabula.Tests;

/// <summary>
/// Batch changes (#51): matching (contains, exactly, starts with, wildcards, patterns, case), each verb on fields and
/// terms, the preview, a run in one transaction with its rows, cancelling, and putting a run back.
/// </summary>
public sealed class BatchTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "VocabulaTests", Guid.NewGuid().ToString("N"));

    public BatchTests() => Directory.CreateDirectory(_folder);

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    /// <summary>English and German; Subject at entry level, Note at language level, Status (picklist, once) at term level.</summary>
    private static TermbaseDefinition Definition()
    {
        var def = new TermbaseDefinition { Name = "Batch" };
        def.Languages.Add(new IndexDefinition("English", "EN-GB"));
        def.Languages.Add(new IndexDefinition("German", "DE-DE"));
        def.Fields.Add(new FieldDefinition { Name = "Subject" });
        def.Fields.Add(new FieldDefinition { Name = "Note" });
        def.Fields.Add(new FieldDefinition { Name = "Status", Type = FieldType.Picklist, Picklist = { "Approved", "Forbidden", "Preferred" } });
        def.Structure.Children.Insert(0, new StructureNode { Name = "Subject", Level = StructureLevel.Field });
        def.IndexLevel!.Children.Insert(0, new StructureNode { Name = "Note", Level = StructureLevel.Field });
        def.TermLevel!.Children.Add(new StructureNode { Name = "Status", Level = StructureLevel.Field, Multiple = false });
        return def;
    }

    /// <summary>
    /// Entry 1: colour printer / Farbdrucker, Status Approved, Subject Printing, a German Note "12mm".  Entry 2: the
    /// colour / die Farbe, Status Forbidden.  Entry 3: paper / Papier, no Status.
    /// </summary>
    private TtbTermbase Termbase()
    {
        var tb = TtbTermbase.Create(Path.Combine(_folder, "Batch.ttb"), Definition());
        var e = Entry.New();
        e.AddField("Subject", "Printing");
        e.AddLanguage("English", "EN-GB").AddTerm("colour printer").AddField("Status", "Approved");
        var de = e.AddLanguage("German", "DE-DE");
        de.AddField("Note", "Width 12mm");
        de.AddTerm("Farbdrucker").AddField("Status", "Approved");
        tb.AddEntry(e, "ann");

        e = Entry.New();
        e.AddLanguage("English", "EN-GB").AddTerm("the colour").AddField("Status", "Forbidden");
        e.AddLanguage("German", "DE-DE").AddTerm("die Farbe");
        tb.AddEntry(e, "ann");

        e = Entry.New();
        e.AddLanguage("English", "EN-GB").AddTerm("paper");
        e.AddLanguage("German", "DE-DE").AddTerm("Papier");
        tb.AddEntry(e, "ann");
        return tb;
    }

    private static Entry E(TtbTermbase tb, int id) => tb.GetEntry(id)!;

    [Theory]
    [InlineData(MatchMode.Contains, "LOUR", false, "colour printer", true)]
    [InlineData(MatchMode.Contains, "LOUR", true, "colour printer", false)]
    [InlineData(MatchMode.Exactly, "Paper", false, "paper", true)]
    [InlineData(MatchMode.StartsWith, "the ", false, "The colour", true)]
    [InlineData(MatchMode.Wildcard, "colo*r", false, "colour", true)]
    [InlineData(MatchMode.Wildcard, "colo?r", false, "color", false)]
    [InlineData(MatchMode.Wildcard, "colo*", false, "the colour", false)]
    [InlineData(MatchMode.Pattern, @"\d+ ?mm", false, "Width 12mm", true)]
    [InlineData(MatchMode.Any, "", false, "anything", true)]
    public void Values_match_by_mode_and_case(MatchMode mode, string text, bool matchCase, string value, bool expected) =>
        Assert.Equal(expected, new BatchMatcher(new BatchMatch(mode, text, matchCase)).IsMatch(value, CultureInfo.GetCultureInfo("en-GB")));

    [Theory]
    [InlineData(MatchMode.Contains, "colour", "color", "colour and Colour", "color and color")]
    [InlineData(MatchMode.StartsWith, "the ", "", "The colour", "colour")]
    [InlineData(MatchMode.Pattern, @"(\d+) ?mm", "$1 mm", "Width 12mm", "Width 12 mm")]
    [InlineData(MatchMode.Pattern, @"(?<n>\d+)mm", "${n} millimetres", "12mm", "12 millimetres")]
    [InlineData(MatchMode.Wildcard, "colo*r", "hue", "colour", "hue")]
    public void Matches_are_replaced(MatchMode mode, string text, string replacement, string value, string expected) =>
        Assert.Equal(expected, new BatchMatcher(new BatchMatch(mode, text)).Replace(value, replacement, CultureInfo.GetCultureInfo("en-GB")));

    [Fact]
    public void An_invalid_pattern_says_where()
    {
        Assert.NotNull(new BatchMatch(MatchMode.Pattern, "(abc").PatternError());
        Assert.Null(new BatchMatch(MatchMode.Pattern, "(abc)").PatternError());
        Assert.False(new BatchMatch(MatchMode.Pattern, "a[b").IsComplete);
        Assert.True(new BatchMatch(MatchMode.Pattern, "a[b]").IsComplete);
        Assert.False(new BatchMatch(MatchMode.Contains, "").IsComplete);
    }

    [Fact]
    public void Changing_a_picklist_value_previews_then_runs_in_one_go()
    {
        using var tb = Termbase();
        var change = new BatchChange(BatchVerb.Change, "Status", new BatchMatch(MatchMode.Exactly, "Approved"), "Preferred");

        var preview = tb.PreviewBatch(BatchScope.All, change, cancel: Cancel);
        Assert.Equal(3, preview.Entries);
        Assert.Equal(1, preview.Changes);
        Assert.Equal(2, preview.Unchanged);
        var sample = Assert.Single(preview.Samples);
        Assert.Equal(2, sample.Edits.Count);
        Assert.All(sample.Edits, e => Assert.Equal(("Approved", "Preferred"), (e.Before, e.After)));
        Assert.Equal("Approved", E(tb, 1).Language("English")!.Terms.Single().Fields.Single().Value);

        var result = tb.RunBatch(BatchScope.All, change, "bob", cancel: Cancel);
        Assert.Equal((1, 0, 0), (result.Changed, result.Deleted, result.Skipped));
        var entry = E(tb, 1);
        Assert.Equal("Preferred", entry.Language("German")!.Terms.Single().Fields.Single().Value);
        Assert.Equal("bob", entry.Transactions.Last(t => t.Type == "modification").User);
        // A term whose fields alone changed keeps its history (#12).
        Assert.Equal("ann", entry.Language("English")!.Terms.Single().Transactions.Last().User);
        Assert.Equal(["Forbidden", "Preferred"], tb.Usage().PicklistValues["Status"].Order());
    }

    [Fact]
    public void A_value_not_in_the_picklist_leaves_entries_as_they_are_and_says_why()
    {
        using var tb = Termbase();
        var change = new BatchChange(BatchVerb.Change, "Status", new BatchMatch(MatchMode.Exactly, "Approved"), "Maybe");
        var preview = tb.PreviewBatch(BatchScope.All, change, cancel: Cancel);
        Assert.Equal(0, preview.Changes);
        Assert.Equal(1, preview.Skipped);
        Assert.Equal(ProblemKind.NotInPicklist, preview.Skips.Single().Problem!.Kind);
        Assert.Equal((0, 0, 1), (tb.RunBatch(BatchScope.All, change, "bob", cancel: Cancel) is var r ? (r.Changed, r.Deleted, r.Skipped) : default));
    }

    [Fact]
    public void Terms_change_with_their_rows_and_history()
    {
        using var tb = Termbase();
        var change = new BatchChange(BatchVerb.Change, null, new BatchMatch(MatchMode.Contains, "colour"), "color") { Language = "English" };
        var result = tb.RunBatch(BatchScope.All, change, "bob", cancel: Cancel);
        Assert.Equal(2, result.Changed);

        var english = tb.Indexes.Single(i => i.Name == "English").Id;
        Assert.Equal(["color printer"], tb.Search(new SearchQuery("color p", english)).Select(h => h.Term));
        Assert.Empty(tb.Search(new SearchQuery("colour", english)));
        Assert.Single(tb.Search(new SearchQuery("color", english) { Mode = SearchMode.FullText }), h => h.EntryId == 2);
        Assert.Equal("bob", E(tb, 2).Language("English")!.Terms.Single().Transactions.Last().User);
        // German wasn't asked for.
        Assert.Equal("Farbdrucker", E(tb, 1).Language("German")!.Terms.Single().Text);
    }

    [Fact]
    public void Removing_a_leading_article_with_a_pattern()
    {
        using var tb = Termbase();
        var change = new BatchChange(BatchVerb.Change, null, new BatchMatch(MatchMode.Pattern, "^(the|die) "), "");
        tb.RunBatch(BatchScope.All, change, "bob", cancel: Cancel);
        Assert.Equal("colour", E(tb, 2).Language("English")!.Terms.Single().Text);
        Assert.Equal("Farbe", E(tb, 2).Language("German")!.Terms.Single().Text);
    }

    [Fact]
    public void Removing_every_term_of_an_entry_is_left_out()
    {
        using var tb = Termbase();
        var preview = tb.PreviewBatch(BatchScope.Of([3]), new BatchChange(BatchVerb.Remove, null, BatchMatch.Any), cancel: Cancel);
        Assert.Equal(1, preview.Skipped);
        Assert.Equal(ProblemKind.NoTerms, preview.Skips.Single().Problem!.Kind);
    }

    [Fact]
    public void Set_adds_where_missing_and_Add_respects_once_only()
    {
        using var tb = Termbase();
        var set = tb.RunBatch(BatchScope.All, new BatchChange(BatchVerb.Set, "Status", BatchMatch.Any, "Preferred") { Language = "German" }, "bob", cancel: Cancel);
        Assert.Equal(3, set.Changed);
        Assert.All(tb.EntryIds().Select(id => E(tb, id).Language("German")!.Terms.Single()),
            t => Assert.Equal("Preferred", t.Fields.Single(f => f.Type == "Status").Value));

        var add = tb.PreviewBatch(BatchScope.All, new BatchChange(BatchVerb.Add, "Status", BatchMatch.Any, "Approved") { Language = "German" }, cancel: Cancel);
        Assert.Equal(0, add.Changes);

        var note = tb.RunBatch(BatchScope.All, new BatchChange(BatchVerb.Add, "Note", BatchMatch.Any, "Checked") { Language = "English" }, "bob", cancel: Cancel);
        Assert.Equal(3, note.Changed);
        Assert.Equal("Checked", E(tb, 3).Language("English")!.Fields.Single().Value);
    }

    [Fact]
    public void Remove_takes_out_matching_fields_only()
    {
        using var tb = Termbase();
        tb.RunBatch(BatchScope.All, new BatchChange(BatchVerb.Remove, "Status", new BatchMatch(MatchMode.Exactly, "Forbidden")), "bob", cancel: Cancel);
        Assert.Empty(E(tb, 2).Language("English")!.Terms.Single().Fields);
        Assert.Single(E(tb, 1).Language("English")!.Terms.Single().Fields);
        Assert.Equal(1, tb.Usage().Places.GetValueOrDefault(("Status", DefinitionUsage.Place.Term)));
    }

    [Fact]
    public void Delete_where_and_undo()
    {
        using var tb = Termbase();
        var change = new BatchChange(BatchVerb.Delete, "Status", new BatchMatch(MatchMode.Exactly, "Forbidden"));
        Assert.Equal(1, tb.PreviewBatch(BatchScope.All, change, cancel: Cancel).Changes);
        var result = tb.RunBatch(BatchScope.All, change, "bob", cancel: Cancel);
        Assert.Equal(1, result.Deleted);
        Assert.Null(tb.GetEntry(2));
        var english = tb.Indexes.Single(i => i.Name == "English").Id;
        Assert.Empty(tb.Search(new SearchQuery("the colour", english)));

        tb.UndoBatch(result.Undo, "Tester");
        Assert.Equal("the colour", E(tb, 2).Language("English")!.Terms.Single().Text);
        Assert.Single(tb.Search(new SearchQuery("the colour", english)));
        Assert.Equal(3, tb.EntryCount);
    }

    [Fact]
    public void Undo_puts_changed_entries_back_exactly()
    {
        using var tb = Termbase();
        var before = tb.EntryIds().Select(id => tb.GetStoredText(id)).ToList();
        var result = tb.RunBatch(BatchScope.All, new BatchChange(BatchVerb.Change, null, new BatchMatch(MatchMode.Contains, "colour"), "color"), "bob", cancel: Cancel);
        tb.UndoBatch(result.Undo, "Tester");
        Assert.Equal(before, tb.EntryIds().Select(id => tb.GetStoredText(id)));
        var english = tb.Indexes.Single(i => i.Name == "English").Id;
        Assert.Equal(["colour printer"], tb.Search(new SearchQuery("colour p", english)).Select(h => h.Term));
    }

    [Fact]
    public void Undo_is_refused_once_an_entry_has_changed_since()
    {
        using var tb = Termbase();
        var result = tb.RunBatch(BatchScope.All, new BatchChange(BatchVerb.Change, null, new BatchMatch(MatchMode.Contains, "colour"), "color"), "bob", cancel: Cancel);
        var e = E(tb, 1);
        e.AddField("Subject", "More");
        tb.UpdateEntry(e, "cy");
        var ex = Assert.Throws<TermbaseException>(() => tb.UndoBatch(result.Undo, "Tester"));
        Assert.Equal(TermbaseError.BatchChangedSince, ex.Error);
        Assert.Equal("color printer", E(tb, 1).Language("English")!.Terms.Single().Text);
    }

    [Fact]
    public void A_cancelled_run_changes_nothing()
    {
        using var tb = Termbase();
        var before = tb.EntryIds().Select(id => tb.GetStoredText(id)).ToList();
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() =>
            tb.RunBatch(BatchScope.All, new BatchChange(BatchVerb.Delete, null, BatchMatch.Any), "bob", null, cancel.Token));
        Assert.Equal(before, tb.EntryIds().Select(id => tb.GetStoredText(id)));
    }

    [Fact]
    public void A_failed_run_changes_nothing()
    {
        using var tb = Termbase();
        var before = tb.EntryIds().Select(id => tb.GetStoredText(id)).ToList();
        // Another program has entry 3 locked: deleting all stops there, and the first two come back.
        using (var c = new SqliteConnection($"Data Source={tb.FilePath};Pooling=False"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "INSERT INTO mtLocks (ConceptId, Lock, SessionId) VALUES (3, 'other', 'other')";
            cmd.ExecuteNonQuery();
        }
        var ex = Assert.Throws<TermbaseException>(() => tb.RunBatch(BatchScope.All, new BatchChange(BatchVerb.Delete, null, BatchMatch.Any), "bob", cancel: Cancel));
        Assert.Equal(TermbaseError.EntryLocked, ex.Error);
        Assert.Equal(before, tb.EntryIds().Select(id => tb.GetStoredText(id)));
    }

    [Fact]
    public void Search_hits_cover_more_than_the_list_shows()
    {
        using var tb = Termbase();
        for (var i = 0; i < 250; i++)
        {
            var e = Entry.New();
            e.AddLanguage("English", "EN-GB").AddTerm($"item {i:000}");
            tb.AddEntry(e, "ann");
        }
        var english = tb.Indexes.Single(i => i.Name == "English").Id;
        var scope = BatchScope.Hits(new SearchQuery("item", english) { MaxHits = 200 });
        var preview = tb.PreviewBatch(scope, new BatchChange(BatchVerb.Set, "Note", BatchMatch.Any, "Bulk") { Language = "English" }, cancel: Cancel);
        Assert.Equal(250, preview.Entries);
        Assert.Equal(250, preview.Changes);
        Assert.Equal(TtbTermbase.BatchSampleLimit, preview.Samples.Count);
    }

    [Fact]
    public void IATE_previews_and_runs_in_reasonable_time()
    {
        Assert.SkipWhen(TestData.Folder is null, "VOCABULA_TESTDATA is not set.");
        var source = Directory.GetFiles(TestData.Folder!, "IATE*.ttb", SearchOption.AllDirectories).FirstOrDefault();
        Assert.SkipWhen(source is null, "No IATE .ttb in the test data.");
        var copy = Path.Combine(_folder, "IATE.ttb");
        using (var src = TestData.OpenReadOnly(source!))
        using (var dst = new SqliteConnection($"Data Source={copy};Pooling=False"))
        {
            dst.Open();
            src.BackupDatabase(dst);
        }
        using var tb = TtbTermbase.Open(copy);
        var change = new BatchChange(BatchVerb.Change, null, new BatchMatch(MatchMode.Pattern, "^"), "~") { Language = tb.Indexes.First().Name };
        var watch = Stopwatch.StartNew();
        var preview = tb.PreviewBatch(BatchScope.All, change, cancel: Cancel);
        var previewTime = watch.Elapsed;
        watch.Restart();
        var result = tb.RunBatch(BatchScope.All, change, "timing", cancel: Cancel);
        var runTime = watch.Elapsed;
        watch.Restart();
        tb.UndoBatch(result.Undo, "Tester");
        var undoTime = watch.Elapsed;
        Assert.Equal(preview.Changes, result.Changed);
        if (Environment.GetEnvironmentVariable("VOCABULA_TESTOUT") is { Length: > 0 } outDir)
            File.WriteAllText(Path.Combine(outDir, "batch-timing.txt"),
                $"IATE {preview.Entries} entries, {preview.Changes} changed: preview {previewTime.TotalSeconds:F1} s, run {runTime.TotalSeconds:F1} s, undo {undoTime.TotalSeconds:F1} s");
        Assert.True(previewTime < TimeSpan.FromMinutes(2) && runTime < TimeSpan.FromMinutes(3), $"preview {previewTime}, run {runTime}");
    }
}
