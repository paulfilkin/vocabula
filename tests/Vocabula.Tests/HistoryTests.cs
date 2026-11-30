using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using System.Xml.Linq;
using Microsoft.Data.Sqlite;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Exchange;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Search;
using Vocabula.Terminology.Storage;

namespace Vocabula.Tests;

/// <summary>
/// The change history (#20): what each write records and from where, nothing for a failed write or with recording off,
/// the versions before and after a change, another program's change in between, restoring, keeping, the filters, and the
/// export as HTML, CSV and Excel.
/// </summary>
public sealed class HistoryTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "VocabulaTests", Guid.NewGuid().ToString("N"));

    public HistoryTests() => Directory.CreateDirectory(_folder);

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private static TermbaseDefinition Definition()
    {
        var def = new TermbaseDefinition { Name = "History" };
        def.Languages.Add(new IndexDefinition("English", "EN-GB"));
        def.Languages.Add(new IndexDefinition("German", "DE-DE"));
        def.Fields.Add(new FieldDefinition { Name = "Subject" });
        def.Fields.Add(new FieldDefinition { Name = "Note" });
        def.Structure.Children.Insert(0, new StructureNode { Name = "Subject", Level = StructureLevel.Field });
        def.TermLevel!.Children.Add(new StructureNode { Name = "Note", Level = StructureLevel.Field });
        return def;
    }

    private TtbTermbase Termbase(bool record = true)
    {
        var tb = TtbTermbase.Create(Path.Combine(_folder, Guid.NewGuid().ToString("N") + ".ttb"), Definition());
        tb.RecordHistory = record;
        return tb;
    }

    private static Entry Printer(string english = "printer")
    {
        var e = Entry.New();
        e.AddField("Subject", "Office");
        e.AddLanguage("English", "EN-GB").AddTerm(english);
        e.AddLanguage("German", "DE-DE").AddTerm("Drucker");
        return e;
    }

    private static bool HasTable(TtbTermbase tb)
    {
        using var c = new SqliteConnection($"Data Source={tb.FilePath};Pooling=False");
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE name = 'vocabulaHistory'";
        return (long)cmd.ExecuteScalar()! > 0;
    }

    [Fact]
    public void Nothing_is_recorded_unless_recording_is_on()
    {
        using var tb = Termbase(record: false);
        var id = tb.AddEntry(Printer(), "ann");
        tb.DeleteEntry(id, "ann");
        Assert.False(tb.HasHistory);
        Assert.False(HasTable(tb));
        Assert.Empty(tb.History(new HistoryQuery()));
    }

    [Fact]
    public void Add_change_and_delete_are_recorded_with_their_versions()
    {
        using var tb = Termbase();
        var id = tb.AddEntry(Printer(), "ann");
        var added = tb.GetStoredText(id)!;
        var entry = tb.GetEntry(id)!;
        entry.Id = id;
        entry.Language("English")!.Terms.First().Text = "laser printer";
        entry.Language("English")!.Terms.First().AddField("Note", "Office use");
        tb.UpdateEntry(entry, "bob");
        var changed = tb.GetStoredText(id)!;
        tb.DeleteEntry(id, "cy");

        var records = tb.History(new HistoryQuery { EntryId = id });
        Assert.Equal([HistoryKind.Deleted, HistoryKind.Changed, HistoryKind.Added], records.Select(r => r.Kind));
        Assert.Equal(["cy", "bob", "ann"], records.Select(r => r.User));
        Assert.All(records, r => Assert.Equal(ChangeSource.Editing, r.Source));
        Assert.Equal("laser printer", records[0].Term);
        Assert.Equal("laser printer", records[1].Term);
        Assert.Equal(["English"], records[1].Languages);
        Assert.Equal(["Note"], records[1].Fields);
        Assert.Equal(["Subject"], records[2].Fields);
        Assert.Contains("German", records[2].Languages);

        var add = tb.GetHistoryVersions(records[2].Id)!;
        Assert.Null(add.Before);
        Assert.Equal(added, add.After);
        Assert.False(add.ChangedOutside);
        var change = tb.GetHistoryVersions(records[1].Id)!;
        Assert.Equal(added, change.Before);
        Assert.Equal(changed, change.After);
        var delete = tb.GetHistoryVersions(records[0].Id)!;
        Assert.Equal(changed, delete.Before);
        Assert.Null(delete.After);

        var differences = EntryDiff.Between(Entry.FromStored(change.Before!), Entry.FromStored(change.After!));
        Assert.Contains(differences, d => d.Kind == EntryDifferenceKind.TermAdded && d.After == "laser printer");
        Assert.Contains(differences, d => d.Kind == EntryDifferenceKind.TermRemoved && d.Before == "printer");
    }

    [Fact]
    public void A_failed_write_records_nothing()
    {
        using var tb = Termbase();
        var id = tb.AddEntry(Printer(), "ann");
        var entry = tb.GetEntry(id)!;
        entry.Id = id;
        entry.Fields.First().Value = "Home";
        Assert.Throws<EntryChangedException>(() => tb.UpdateEntry(entry, "bob", expectedStored: "not as stored"));

        var stray = Entry.New();
        stray.AddLanguage("French", "FR-FR").AddTerm("imprimante");
        Assert.Throws<TermbaseException>(() => tb.AddEntries([Printer("copier"), stray], "bob"));

        Assert.Single(tb.History(new HistoryQuery()));
    }

    [Fact]
    public void A_save_that_changes_nothing_is_not_listed_and_is_not_taken_for_another_program()
    {
        using var tb = Termbase();
        var id = tb.AddEntry(Printer(), "ann");
        var entry = tb.GetEntry(id)!;
        entry.Id = id;
        tb.UpdateEntry(entry, "bob", DateTime.Now.AddMinutes(1));
        var records = tb.History(new HistoryQuery());
        Assert.Single(records);
        Assert.False(tb.GetHistoryVersions(records[0].Id)!.ChangedOutside);
    }

    [Fact]
    public void Another_programs_change_in_between_is_noticed()
    {
        using var tb = Termbase();
        var id = tb.AddEntry(Printer(), "ann");
        var text = tb.GetStoredText(id)!.Replace("Office", "Factory", StringComparison.Ordinal);
        using (var c = new SqliteConnection($"Data Source={tb.FilePath};Pooling=False"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "UPDATE mtConcepts SET Text = $t WHERE ConceptId = $id";
            cmd.Parameters.AddWithValue("$t", text);
            cmd.Parameters.AddWithValue("$id", id);
            cmd.ExecuteNonQuery();
        }
        var first = tb.History(new HistoryQuery())[0];
        var versions = tb.GetHistoryVersions(first.Id)!;
        Assert.True(versions.ChangedOutside);
        Assert.Equal(text, versions.After);
    }

    /// <summary>Writes an entry as another program would: straight into the table, its modification by <paramref name="user"/> at <paramref name="when"/>.</summary>
    private static void ChangeOutside(TtbTermbase tb, int id, string user, DateTime when, Action<Entry> edit)
    {
        var entry = tb.GetEntry(id)!;
        edit(entry);
        entry.Xml.Elements("transacGrp").Where(t => (string?)t.Element("transac")?.Attribute("type") == "modification").Remove();
        entry.AddTransaction("modification", user, when);
        using var c = new SqliteConnection($"Data Source={tb.FilePath};Pooling=False");
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "UPDATE mtConcepts SET Text = $t WHERE ConceptId = $id";
        cmd.Parameters.AddWithValue("$t", entry.ToStored());
        cmd.Parameters.AddWithValue("$id", id);
        cmd.ExecuteNonQuery();
    }

    [Fact]
    public void Changes_another_program_followed_are_flagged_with_who_and_when()
    {
        using var tb = Termbase();
        var first = tb.AddEntry(Printer(), "ann");
        var second = tb.AddEntry(Printer("scanner"), "ann");
        var studio = new DateTime(2026, 11, 30, 19, 33, 0);

        // Changed outside after its newest change: found by comparing the entry as stored.
        ChangeOutside(tb, first, "studio", studio, e => e.Fields.First().Value = "Factory");
        var flagged = tb.History(new HistoryQuery { EntryId = first }).Single();
        Assert.Equal(new HistoryOutside("studio", studio, false), flagged.Outside);
        Assert.Null(tb.History(new HistoryQuery { EntryId = second }).Single().Outside);

        // Vocabula changes it again: the earlier change stays flagged (marked in the table), the new one isn't.
        var entry = tb.GetEntry(first)!;
        entry.Id = first;
        entry.Fields.First().Value = "Works";
        tb.UpdateEntry(entry, "bob");
        var records = tb.History(new HistoryQuery { EntryId = first });
        Assert.Null(records[0].Outside);
        Assert.Equal(new HistoryOutside("studio", studio, false), records[1].Outside);

        // Deleted outside.
        using (var c = new SqliteConnection($"Data Source={tb.FilePath};Pooling=False"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = $"DELETE FROM mtConcepts WHERE ConceptId = {second}";
            cmd.ExecuteNonQuery();
        }
        Assert.True(tb.History(new HistoryQuery { EntryId = second }).Single().Outside!.Deleted);

        // Only those another program followed.
        var outside = tb.History(new HistoryQuery { OutsideOnly = true });
        Assert.Equal([second, first], outside.Select(r => r.EntryId));
        Assert.Single(tb.History(new HistoryQuery { OutsideOnly = true, Limit = 1 }));
    }

    [Fact]
    public void Changes_fall_into_days_weeks_months_and_years()
    {
        var sunday = new DateTime(2026, 11, 29, 18, 5, 0);
        Assert.Equal(new DateTime(2026, 11, 29), HistoryGroups.Start(sunday, HistoryGrouping.Day, DayOfWeek.Monday));
        Assert.Equal(new DateTime(2026, 11, 23), HistoryGroups.Start(sunday, HistoryGrouping.Week, DayOfWeek.Monday));
        Assert.Equal(new DateTime(2026, 11, 29), HistoryGroups.Start(sunday, HistoryGrouping.Week, DayOfWeek.Sunday));
        Assert.Equal(new DateTime(2026, 11, 22), HistoryGroups.Start(sunday.AddDays(-1), HistoryGrouping.Week, DayOfWeek.Sunday));
        Assert.Equal(new DateTime(2026, 11, 30), HistoryGroups.Start(sunday.AddDays(1), HistoryGrouping.Week, DayOfWeek.Monday));
        Assert.Equal(new DateTime(2026, 11, 1), HistoryGroups.Start(sunday, HistoryGrouping.Month, DayOfWeek.Monday));
        Assert.Equal(new DateTime(2026, 1, 1), HistoryGroups.Start(sunday, HistoryGrouping.Year, DayOfWeek.Monday));
    }

    [Fact]
    public void A_history_table_from_before_the_flag_gets_its_column()
    {
        using var tb = Termbase();
        tb.AddEntry(Printer(), "ann");
        var path = tb.FilePath;
        tb.Dispose();
        using (var c = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "ALTER TABLE vocabulaHistory DROP COLUMN Outside";
            cmd.ExecuteNonQuery();
        }
        using var again = TtbTermbase.Open(path);
        again.RecordHistory = true;
        Assert.Single(again.History(new HistoryQuery()));
        again.AddEntry(Printer("copier"), "bob");
        Assert.Equal(2, again.History(new HistoryQuery()).Count);
    }

    [Fact]
    public void Batch_undo_assistant_and_definition_changes_say_where_they_came_from()
    {
        using var tb = Termbase();
        tb.AddEntry(Printer(), "ann");
        var result = tb.RunBatch(BatchScope.All, new BatchChange(BatchVerb.Change, "Subject", new BatchMatch(MatchMode.Exactly, "Office"), "Work"), "bob", cancel: Cancel);
        tb.UndoBatch(result.Undo, "cy");
        using (TermbaseHistory.From(ChangeSource.Assistant))
            tb.AddEntries([Printer("scanner")], "dee");

        var records = tb.History(new HistoryQuery());
        Assert.Equal([ChangeSource.Assistant, ChangeSource.Undo, ChangeSource.Batch, ChangeSource.Editing], records.Select(r => r.Source));
        Assert.Equal("dee", records[0].User);
        var undo = tb.GetHistoryVersions(records[1].Id)!;
        Assert.Contains("Work", undo.Before, StringComparison.Ordinal);
        Assert.Contains("Office", undo.After, StringComparison.Ordinal);
        Assert.False(tb.GetHistoryVersions(records[2].Id)!.ChangedOutside);

        // A field renamed by the definition: each entry using it is recorded as a definition change.
        var def = tb.Definition.Clone();
        def.Fields.Single(f => f.Name == "Subject").Name = "Domain";
        def.Structure.Children.Single(n => n.Name == "Subject").Name = "Domain";
        var changes = new DefinitionChanges();
        changes.FieldRenames["Subject"] = "Domain";
        tb.UpdateDefinition(def, changes, "eve");
        var definition = tb.History(new HistoryQuery()).Where(r => r.Source == ChangeSource.Definition).ToList();
        Assert.Equal(2, definition.Count);
        Assert.All(definition, r => Assert.Equal("eve", r.User));
    }

    [Fact]
    public void Restore_puts_an_entry_back_as_it_was_even_after_a_delete()
    {
        using var tb = Termbase();
        var id = tb.AddEntry(Printer(), "ann");
        var entry = tb.GetEntry(id)!;
        entry.Id = id;
        entry.Fields.First().Value = "Home";
        tb.UpdateEntry(entry, "bob");
        var change = tb.History(new HistoryQuery())[0];
        var before = tb.GetHistoryVersions(change.Id)!.Before!;

        tb.RestoreEntry(id, before, "cy");
        Assert.Equal("Office", tb.GetEntry(id)!.Fields.First().Value);
        var restore = tb.History(new HistoryQuery())[0];
        Assert.Equal((ChangeSource.Restore, HistoryKind.Changed, "cy"), (restore.Source, restore.Kind, restore.User));

        tb.DeleteEntry(id, "cy");
        var deleted = tb.History(new HistoryQuery())[0];
        tb.RestoreEntry(id, tb.GetHistoryVersions(deleted.Id)!.Before!, "dee");
        Assert.Equal("printer", tb.GetEntry(id)!.Language("English")!.Terms.First().Text);
        Assert.Single(tb.Search(new SearchQuery("printer", tb.Indexes.Single(i => i.Name == "English").Id)));
        Assert.Equal(HistoryKind.Added, tb.History(new HistoryQuery())[0].Kind);
    }

    [Fact]
    public void Keeping_trims_by_changes_per_entry_and_by_days()
    {
        using var tb = Termbase();
        tb.HistoryKeeping = new HistoryKeeping(HistoryKeepKind.Versions, 2);
        var id = tb.AddEntry(Printer(), "ann");
        foreach (var value in new[] { "A", "B", "C" })
        {
            var entry = tb.GetEntry(id)!;
            entry.Id = id;
            entry.Fields.First().Value = value;
            tb.UpdateEntry(entry, "bob");
        }
        Assert.Equal(2, tb.History(new HistoryQuery { EntryId = id }).Count);

        using var old = Termbase();
        old.AddEntry(Printer("old"), "ann", DateTime.Now.AddDays(-10));
        old.AddEntry(Printer("new"), "ann");
        Assert.Equal(2, old.History(new HistoryQuery()).Count);
        old.HistoryKeeping = new HistoryKeeping(HistoryKeepKind.Days, 5);
        Assert.Equal(1, old.PruneHistory());
        Assert.Equal("new", Assert.Single(old.History(new HistoryQuery())).Term);
    }

    [Fact]
    public void The_filters_choose_by_dates_person_language_and_field()
    {
        using var tb = Termbase();
        var id = tb.AddEntry(Printer(), "ann", DateTime.Now.AddDays(-3));
        var entry = tb.GetEntry(id)!;
        entry.Id = id;
        entry.Language("German")!.Terms.First().AddField("Note", "Büro");
        tb.UpdateEntry(entry, "bob");

        Assert.Equal(["bob"], tb.History(new HistoryQuery { From = DateTime.Today }).Select(r => r.User));
        Assert.Equal(["ann"], tb.History(new HistoryQuery { To = DateTime.Today.AddDays(-1) }).Select(r => r.User));
        Assert.Equal(["ann"], tb.History(new HistoryQuery { User = "ann" }).Select(r => r.User));
        Assert.Equal(["ann"], tb.History(new HistoryQuery { Language = "English" }).Select(r => r.User));
        Assert.Equal(2, tb.History(new HistoryQuery { Language = "German" }).Count);
        Assert.Equal(["bob"], tb.History(new HistoryQuery { Field = "Note" }).Select(r => r.User));
        Assert.Equal(["ann", "bob"], tb.HistoryUsers());
    }

    [Fact]
    public void A_table_exports_as_html_csv_and_a_valid_workbook()
    {
        string[] headers = ["When", "Person", "Before", "After"];
        List<string[]> rows = [["2026-11-30 10:00:00", "ann", "<old>", "new, \"quoted\""], ["2026-11-30 11:00:00", "bob", "", "line\nbreak"]];
        var html = Path.Combine(_folder, "h.html");
        TableExport.Write(html, "Changes & more", headers, rows, "de");
        var page = File.ReadAllText(html);
        Assert.Contains("<html lang=\"de\">", page, StringComparison.Ordinal);
        Assert.Contains("<title>Changes &amp; more</title>", page, StringComparison.Ordinal);
        Assert.Contains("<td>&lt;old&gt;</td>", page, StringComparison.Ordinal);
        Assert.Contains("line<br>break", page, StringComparison.Ordinal);

        var csv = Path.Combine(_folder, "h.csv");
        TableExport.Write(csv, "Changes", headers, rows);
        Assert.Contains("\"new, \"\"quoted\"\"\"", File.ReadAllText(csv), StringComparison.Ordinal);

        var xlsx = Path.Combine(_folder, "h.xlsx");
        TableExport.Write(xlsx, "Changes: [all]", headers, rows);
        using var doc = SpreadsheetDocument.Open(xlsx, false);
        Assert.Empty(new OpenXmlValidator().Validate(doc, Cancel));
        Assert.Equal("Changes all", doc.WorkbookPart!.Workbook.Sheets!.Elements<DocumentFormat.OpenXml.Spreadsheet.Sheet>().Single().Name!.Value);
        Assert.False(File.Exists(xlsx + ".part"));
    }
}
