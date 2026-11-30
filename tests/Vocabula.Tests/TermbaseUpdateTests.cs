using System.Text;
using Microsoft.Data.Sqlite;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Exchange;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Storage;

namespace Vocabula.Tests;

/// <summary>
/// Updating a termbase from a changed file (#15): a spreadsheet with some of the columns changes only those parts of
/// each entry, an unedited one shows no changes, entries match by number and then by term, each difference is listed,
/// only the accepted changes and the chosen deletions are written, in one go with Undo, and an entry changed since the
/// comparison stops the update.
/// </summary>
public sealed class TermbaseUpdateTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "VocabulaTests", Guid.NewGuid().ToString("N"));

    public TermbaseUpdateTests() => Directory.CreateDirectory(_folder);

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    /// <summary>English and German; Subject and Keyword on the entry, Status on terms.</summary>
    private TtbTermbase Filled()
    {
        var def = new TermbaseDefinition { Name = "Update" };
        def.Languages.Add(new IndexDefinition("English", "EN-GB"));
        def.Languages.Add(new IndexDefinition("German", "DE-DE"));
        def.Fields.Add(new FieldDefinition { Name = "Subject" });
        def.Fields.Add(new FieldDefinition { Name = "Keyword" });
        def.Fields.Add(new FieldDefinition { Name = "Status", Type = FieldType.Picklist, Picklist = { "Preferred", "Admitted" } });
        def.Structure.Children.Insert(0, new StructureNode { Name = "Subject", Level = StructureLevel.Field, Multiple = false });
        def.Structure.Children.Insert(1, new StructureNode { Name = "Keyword", Level = StructureLevel.Field });
        def.TermLevel!.Children.Add(new StructureNode { Name = "Status", Level = StructureLevel.Field, Multiple = false });
        var tb = TtbTermbase.Create(Path.Combine(_folder, "Update.ttb"), def);

        var a = Entry.New();
        a.AddField("Subject", "Legal");
        a.AddField("Keyword", "court");
        var en = a.AddLanguage("English", "EN-GB");
        en.AddTerm("seize").AddField("Status", "Preferred");
        en.AddTerm("impound");
        a.AddLanguage("German", "DE-DE").AddTerm("beschlagnahmen");
        tb.AddEntry(a, "ann");
        var b = Entry.New();
        b.AddLanguage("English", "EN-GB").AddTerm("capture");
        tb.AddEntry(b, "ann");
        var c = Entry.New();
        c.AddLanguage("English", "EN-GB").AddTerm("old term");
        tb.AddEntry(c, "ann");
        return tb;
    }

    /// <summary>A CSV with these lines, read with its columns guessed, compared as an update.</summary>
    private ImportComparison Compare(TtbTermbase tb, params string[] lines)
    {
        var path = Path.Combine(_folder, "update.csv");
        File.WriteAllLines(path, lines, new UTF8Encoding(true));
        var table = SheetTable.Read(path, Cancel);
        var columns = Spreadsheet.Guess(table.Headers, tb.Definition);
        var concepts = Spreadsheet.ToConcepts(table, columns, tb.Definition, cancel: Cancel);
        return TermbaseImport.Compare(tb, concepts, path, new ImportOptions(ImportMatch.NumberThenTerm, "English"), cancel: Cancel, coverage: FileCoverage.Of(columns));
    }

    [Fact]
    public void A_spreadsheet_with_some_columns_shows_no_changes_until_edited()
    {
        using var tb = Filled();
        var comparison = Compare(tb, "Entry Number,Subject,en-GB", "1,Legal,seize|impound", "2,,capture", "3,,old term");
        Assert.Equal([ImportChangeKind.Unchanged, ImportChangeKind.Unchanged, ImportChangeKind.Unchanged], comparison.Changes.Select(c => c.Kind));
        Assert.Empty(comparison.OnlyInTermbase);
    }

    [Fact]
    public void An_edited_spreadsheet_changes_only_its_columns_and_lists_each_difference()
    {
        using var tb = Filled();
        // Entry 1: Subject changed, impound removed, a synonym added; entry 3 left out; a new row with no number.
        var comparison = Compare(tb, "Entry Number,Subject,en-GB", "1,Criminal law,seize|take", "2,,capture", ",,arrest");
        Assert.Equal([ImportChangeKind.Changed, ImportChangeKind.Unchanged, ImportChangeKind.New], comparison.Changes.Select(c => c.Kind));
        Assert.Equal([3], comparison.OnlyInTermbase);

        var change = comparison.Changes[0];
        var after = change.Incoming;
        // What the file doesn't cover stays: the keyword, German, and seize's status.
        Assert.Equal("court", after.Fields.Single(f => f.Type == "Keyword").Value);
        Assert.Equal("beschlagnahmen", after.Language("German")!.Terms.Single().Text);
        Assert.Equal("Preferred", after.Language("English")!.Terms.First(t => t.Text == "seize").Fields.Single().Value);

        var differences = EntryDiff.Between(Entry.FromStored(change.TargetStored!), after);
        Assert.Equal(
        [
            new EntryDifference(EntryDifferenceKind.FieldChanged, null, null, "Subject", "Legal", "Criminal law"),
            new EntryDifference(EntryDifferenceKind.TermRemoved, "English", "impound", null, "impound", null),
            new EntryDifference(EntryDifferenceKind.TermAdded, "English", "take", null, null, "take"),
        ], differences);
    }

    [Fact]
    public void Only_accepted_changes_and_chosen_deletions_are_written_and_undo_puts_them_back()
    {
        using var tb = Filled();
        var before = tb.EntryIds().ToDictionary(id => id, id => tb.GetStoredText(id)!);
        var comparison = Compare(tb, "Entry Number,Subject,en-GB", "1,Criminal law,seize", "2,,capture|catch", ",,arrest");

        // The first change and the deletion of entry 3 accepted; the second change and the new entry not.
        var result = tb.ApplyUpdate(comparison, [comparison.Changes[0]], new Dictionary<int, string> { [3] = before[3] }, "bob", cancel: Cancel);
        Assert.Equal((0, 1, 1), (result.Added, result.Updated, result.Deleted));
        Assert.Equal("Criminal law", tb.GetEntry(1)!.Fields.Single(f => f.Type == "Subject").Value);
        Assert.Equal(["seize"], tb.GetEntry(1)!.Language("English")!.Terms.Select(t => t.Text));
        Assert.Equal(["capture"], tb.GetEntry(2)!.Language("English")!.Terms.Select(t => t.Text));
        Assert.Null(tb.GetStoredText(3));
        Assert.Equal(2, tb.EntryCount);

        tb.UndoBatch(result.Undo, "Tester");
        Assert.Equal(before, tb.EntryIds().ToDictionary(id => id, id => tb.GetStoredText(id)!));
    }

    [Fact]
    public void An_entry_without_a_number_the_termbase_has_is_matched_by_its_term()
    {
        using var tb = Filled();
        var comparison = Compare(tb, "Entry Number,Subject,en-GB", "99,Customs,capture", ",,old term");
        Assert.Equal([(ImportChangeKind.Changed, 2), (ImportChangeKind.Unchanged, 3)], comparison.Changes.Select(c => (c.Kind, c.TargetId)));
    }

    [Fact]
    public void An_entry_changed_since_the_comparison_stops_the_update()
    {
        using var tb = Filled();
        var comparison = Compare(tb, "Entry Number,Subject,en-GB", "1,Criminal law,seize|impound", "2,,capture");
        var entry = tb.GetEntry(1)!;
        entry.AddField("Keyword", "police");
        tb.UpdateEntry(entry, "carol");

        Assert.Throws<EntryChangedException>(() => tb.ApplyUpdate(comparison, [comparison.Changes[0]], new Dictionary<int, string>(), "bob", cancel: Cancel));
        Assert.Equal("Legal", tb.GetEntry(1)!.Fields.Single(f => f.Type == "Subject").Value);
    }

    [Fact]
    public void A_whole_entry_file_replaces_the_entry()
    {
        using var tb = Filled();
        var existing = tb.GetEntry(1)!;
        var incoming = Entry.New();
        incoming.AddLanguage("English", "EN-GB").AddTerm("seize");
        var covered = FileCoverage.Everything.Cover(existing, incoming, tb.Definition);
        Assert.Equal(1, covered.Id);
        Assert.Empty(covered.Fields);
        Assert.Null(covered.Language("German"));
    }
}
