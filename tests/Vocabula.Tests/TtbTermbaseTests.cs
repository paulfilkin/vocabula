using Microsoft.Data.Sqlite;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Storage;

namespace Vocabula.Tests;

public sealed class TtbTermbaseTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "VocabulaTests", Guid.NewGuid().ToString("N"));

    public TtbTermbaseTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private string NewPath(string name = "Test.ttb") => Path.Combine(_folder, name);

    private static TermbaseDefinition Definition()
    {
        var def = new TermbaseDefinition { Name = "Printing", Description = "Printer terms", Copyright = "© multifarious" };
        def.Languages.Add(new IndexDefinition("English", "EN-GB"));
        def.Languages.Add(new IndexDefinition("German", "DE-DE"));
        def.Fields.Add(new FieldDefinition { Name = "Status", Type = FieldType.Picklist, Picklist = { "Approved", "Forbidden" } });
        def.Structure.Children[0].Children[0].Children.Add(new StructureNode { Name = "Status", Level = StructureLevel.Field });
        return def;
    }

    private static Entry PrinterEntry()
    {
        var e = Entry.New();
        var en = e.AddLanguage("English", "EN-GB");
        en.AddTerm("printer").AddField("Status", "Approved");
        en.AddTerm("printing device");
        e.AddLanguage("German", "DE-DE").AddTerm("Drucker");
        return e;
    }

    private static List<string> Rows(string path, string sql)
    {
        using var c = TestData.OpenReadOnly(path);
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        using var r = cmd.ExecuteReader();
        var rows = new List<string>();
        while (r.Read()) rows.Add(string.Join("|", Enumerable.Range(0, r.FieldCount).Select(i => r.IsDBNull(i) ? "null" : r.GetValue(i).ToString())));
        return rows;
    }

    [Fact]
    public void A_new_termbase_has_the_termbase_tables_and_settings()
    {
        var path = NewPath();
        using (var tb = TtbTermbase.Create(path, Definition()))
        {
            Assert.Equal("Printing", tb.Name);
            Assert.Empty(tb.Warnings);
            Assert.Equal(["English", "German"], tb.Indexes.Select(i => i.Name));
            Assert.Equal(0, tb.EntryCount);
        }
        var tables = Rows(path, "SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite%' AND name NOT LIKE 'terms_fts_%' ORDER BY name COLLATE NOCASE");
        Assert.Equal(["mtBlobs", "mtCatalog", "mtCatalogObjects", "mtConcepts", "mtFields", "mtFieldsValues", "mtIndexes", "mtLocks", "mtSearchStats", "mtSystem", "mtTermbaseProps", "mtTerms", "terms_fts", "UniqueIDs"], tables);
        Assert.Equal(["wal"], Rows(path, "PRAGMA journal_mode"));
        Assert.Equal(["-6|Printer terms|Description", "-5|Printing|FriendlyName", "-4|© multifarious|txt"], Rows(path, "SELECT ObjectId, Blob, Name FROM mtBlobs ORDER BY ObjectId"));
        Assert.Equal(["Status|1"], Rows(path, "SELECT Name, Type FROM mtFields"));
        Assert.Single(Rows(path, "SELECT 1 FROM mtCatalogObjects WHERE ObjectId = -2"));
        Assert.Equal(7, Rows(path, "SELECT name FROM sqlite_master WHERE type = 'index' AND name LIKE 'idx_%'").Count);
        Assert.Equal(3, Rows(path, "SELECT name FROM sqlite_master WHERE type = 'trigger'").Count);
    }

    [Fact]
    public void A_new_termbase_has_the_same_columns_as_existing_ones()
    {
        var path = NewPath();
        TtbTermbase.Create(path, Definition()).Dispose();
        var existing = TestData.TtbFiles().First(f => Path.GetFileName(f) == "Software.ttb");
        foreach (var table in new[] { "mtBlobs", "mtCatalog", "mtCatalogObjects", "mtConcepts", "mtFields", "mtFieldsValues", "mtIndexes", "mtSystem", "mtTerms" })
        {
            // The converted test files come from Studio's converter, which makes CompleteValue NOT NULL; Studio's own
            // table definition (TTB_Schema.sql), which Vocabula follows, allows null.
            var sql = $"SELECT name, type, CASE WHEN name = 'CompleteValue' THEN 'either' ELSE \"notnull\" END, pk FROM pragma_table_info('{table}') ORDER BY cid";
            Assert.Equal(Rows(existing, sql), Rows(path, sql));
        }
    }

    [Fact]
    public void An_added_entry_gets_a_number_history_terms_and_field_rows()
    {
        var path = NewPath();
        using var tb = TtbTermbase.Create(path, Definition());
        var id = tb.AddEntry(PrinterEntry(), "ann", new DateTime(2026, 11, 27, 9, 0, 0));
        Assert.Equal(1, id);

        var stored = tb.GetEntry(id)!;
        Assert.Equal(id, stored.Id);
        Assert.Equal(["origination|ann|2026-11-27T09:00:00", "modification|ann|2026-11-27T09:00:00"], stored.Transactions.Select(t => $"{t.Type}|{t.User}|{t.DateText}"));
        Assert.All(stored.Languages.SelectMany(l => l.Terms), t => Assert.Equal(2, t.Transactions.Count()));
        Assert.Equal(["Drucker|2", "printer|1", "printing device|1"], Rows(path, "SELECT TermText, IndexId FROM mtTerms ORDER BY TermText"));
        Assert.Equal(EntryRows.FieldValues(stored).Count, Rows(path, "SELECT 1 FROM mtFieldsValues WHERE EntryId = 1").Count);
        Assert.Equal(["printer"], Rows(path, "SELECT TermText FROM mtTerms WHERE TermId IN (SELECT rowid FROM terms_fts WHERE terms_fts MATCH 'print*') AND TermText = 'printer'"));
    }

    [Fact]
    public void An_update_rewrites_terms_and_field_rows_in_full()
    {
        var path = NewPath();
        using var tb = TtbTermbase.Create(path, Definition());
        var id = tb.AddEntry(PrinterEntry(), "ann");
        var entry = tb.GetEntry(id)!;
        // Removing a term without any marker must remove it from the term table too.
        entry.Language("English")!.Terms.Last().Xml.Remove();
        entry.Language("German")!.Terms.First().Text = "Druckgerät";
        tb.UpdateEntry(entry, "bob", new DateTime(2026, 11, 28));

        Assert.Equal(["Druckgerät", "printer"], Rows(path, "SELECT TermText FROM mtTerms ORDER BY TermText"));
        Assert.Empty(Rows(path, "SELECT 1 FROM terms_fts WHERE terms_fts MATCH 'device'"));
        var again = tb.GetEntry(id)!;
        Assert.Equal(["origination", "modification"], again.Transactions.Select(t => t.Type));
        Assert.Equal("bob", again.Transactions.Last().User);
        Assert.Equal(EntryRows.FieldValues(again).Count, Rows(path, "SELECT 1 FROM mtFieldsValues WHERE EntryId = 1").Count);
    }

    [Fact]
    public void A_failed_write_changes_nothing()
    {
        var path = NewPath();
        using var tb = TtbTermbase.Create(path, Definition());
        var id = tb.AddEntry(PrinterEntry(), "ann");
        var entry = tb.GetEntry(id)!;
        entry.AddLanguage("Welsh", "CY-GB").AddTerm("argraffydd");
        Assert.Throws<TermbaseException>(() => tb.UpdateEntry(entry, "ann"));
        Assert.Equal(3, Rows(path, "SELECT 1 FROM mtTerms").Count);
        Assert.Null(tb.GetEntry(id)!.Language("Welsh"));

        var bad = Entry.New();
        bad.AddLanguage("Welsh", "CY-GB").AddTerm("argraffydd");
        Assert.Throws<TermbaseException>(() => tb.AddEntry(bad, "ann"));
        Assert.Equal(1, tb.EntryCount);
    }

    [Fact]
    public void A_deleted_entry_leaves_nothing_behind()
    {
        var path = NewPath();
        using var tb = TtbTermbase.Create(path, Definition());
        var keep = tb.AddEntry(PrinterEntry(), "ann");
        var gone = tb.AddEntry(PrinterEntry(), "ann");
        tb.DeleteEntry(gone, "Tester");
        Assert.Equal([keep], tb.EntryIds());
        Assert.Empty(Rows(path, $"SELECT 1 FROM mtTerms WHERE ConceptId = {gone}"));
        Assert.Empty(Rows(path, $"SELECT 1 FROM mtFieldsValues WHERE EntryId = {gone}"));
        // Numbers are not reused.
        Assert.Equal(gone + 1, tb.AddEntry(PrinterEntry(), "ann"));
    }

    [Fact]
    public void Another_connection_can_read_while_entries_are_written()
    {
        var path = NewPath();
        using var tb = TtbTermbase.Create(path, Definition());
        tb.AddEntry(PrinterEntry(), "ann");

        // A second program with an open read transaction, as Trados Studio might have.
        using var other = new SqliteConnection($"Data Source={path};Pooling=False");
        other.Open();
        using var read = other.BeginTransaction(deferred: true);
        using (var cmd = other.CreateCommand())
        {
            cmd.Transaction = read;
            cmd.CommandText = "SELECT COUNT(*) FROM mtConcepts";
            Assert.Equal(1L, cmd.ExecuteScalar());
        }
        tb.AddEntry(PrinterEntry(), "ann");
        using (var cmd = other.CreateCommand())
        {
            cmd.Transaction = read;
            cmd.CommandText = "SELECT COUNT(*) FROM mtConcepts";
            Assert.Equal(1L, cmd.ExecuteScalar());   // its snapshot is unchanged
        }
        read.Commit();
        Assert.Equal(2, tb.EntryCount);
    }

    [Fact]
    public void Opening_something_that_is_not_a_termbase_says_so()
    {
        var path = NewPath("NotATermbase.ttb");
        File.WriteAllText(path, "hello");
        var notTermbase = Assert.Throws<TermbaseException>(() => TtbTermbase.Open(path).Dispose());
        Assert.Equal(TermbaseError.NotATermbase, notTermbase.Error);
        Assert.Equal("NotATermbase.ttb", notTermbase.Values[0]);
        Assert.Equal(2, notTermbase.Values.Count);

        var missing = Assert.Throws<TermbaseException>(() => TtbTermbase.Open(NewPath("Missing.ttb")).Dispose());
        Assert.Equal(TermbaseError.NotFound, missing.Error);
        Assert.Equal(["Missing.ttb"], missing.Values);

        TtbTermbase.Create(NewPath("Exists.ttb"), Definition()).Dispose();
        var exists = Assert.Throws<TermbaseException>(() => TtbTermbase.Create(NewPath("Exists.ttb"), Definition()));
        Assert.Equal(TermbaseError.AlreadyExists, exists.Error);
        Assert.Equal(["Exists.ttb"], exists.Values);
    }

    // ---- what the library reports, as codes the interface words (#9) ----

    /// <summary>A new termbase changed with SQL, as another program or damage might leave it.</summary>
    private string Damaged(string name, params string[] sql)
    {
        var path = NewPath(name);
        TtbTermbase.Create(path, Definition()).Dispose();
        using (var c = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            c.Open();
            foreach (var s in sql)
            {
                using var cmd = c.CreateCommand();
                cmd.CommandText = s;
                cmd.ExecuteNonQuery();
            }
        }
        return path;
    }

    private static TermbaseException OpenFails(string path) => Assert.Throws<TermbaseException>(() => TtbTermbase.Open(path).Dispose());

    /// <summary>The stored definition with one element taken out.</summary>
    private static string WithoutElement(string element)
    {
        var xml = Definition().ToXml();
        xml.Descendants(element).First().Remove();
        return xml.ToString(System.Xml.Linq.SaveOptions.DisableFormatting).Replace("'", "''");
    }

    [Fact]
    public void A_file_without_the_termbase_tables_names_them()
    {
        var path = Damaged("NoTables.ttb", "DROP TABLE mtFields", "DROP TABLE mtSystem");
        var ex = OpenFails(path);
        Assert.Equal(TermbaseError.MissingTables, ex.Error);
        Assert.Equal("NoTables.ttb", ex.Values[0]);
        Assert.Contains("mtFields", ex.Values[1]);
        Assert.Contains("mtSystem", ex.Values[1]);
    }

    [Fact]
    public void A_termbase_without_a_definition_says_so()
    {
        var ex = OpenFails(Damaged("NoDefinition.ttb", "DELETE FROM mtCatalogObjects WHERE ObjectId = -2"));
        Assert.Equal(TermbaseError.NoDefinition, ex.Error);
        Assert.Equal(["NoDefinition.ttb"], ex.Values);
    }

    [Fact]
    public void A_definition_that_is_not_xml_gives_the_readers_reason()
    {
        var ex = OpenFails(Damaged("BadXml.ttb", "UPDATE mtCatalogObjects SET Description = '<Output><Object>' WHERE ObjectId = -2"));
        Assert.Equal(TermbaseError.DefinitionUnreadable, ex.Error);
        Assert.Equal("BadXml.ttb", ex.Values[0]);
        Assert.False(string.IsNullOrWhiteSpace(ex.Values[1]));
    }

    [Fact]
    public void A_definition_without_its_tree_names_the_element()
    {
        var ex = OpenFails(Damaged("NoTree.ttb", $"UPDATE mtCatalogObjects SET Description = '{WithoutElement("Tree")}' WHERE ObjectId = -2"));
        Assert.Equal(TermbaseError.DefinitionIncomplete, ex.Error);
        Assert.Equal(["NoTree.ttb", "Tree"], ex.Values);
    }

    [Fact]
    public void A_locked_entry_is_not_deleted_and_says_which()
    {
        var path = NewPath();
        using var tb = TtbTermbase.Create(path, Definition());
        var id = tb.AddEntry(PrinterEntry(), "ann");
        using (var c = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = $"INSERT INTO mtLocks (ConceptId, Lock, SessionId) VALUES ({id}, 'x', 'y')";
            cmd.ExecuteNonQuery();
        }
        var ex = Assert.Throws<TermbaseException>(() => tb.DeleteEntry(id, "Tester"));
        Assert.Equal(TermbaseError.EntryLocked, ex.Error);
        Assert.Equal([id.ToString(System.Globalization.CultureInfo.InvariantCulture)], ex.Values);
        Assert.Equal(1, tb.EntryCount);
    }

    [Fact]
    public void A_term_in_a_language_without_an_index_names_it()
    {
        using var tb = TtbTermbase.Create(NewPath(), Definition());
        var bad = Entry.New();
        bad.AddLanguage("Welsh", "CY-GB").AddTerm("argraffydd");
        var ex = Assert.Throws<TermbaseException>(() => tb.AddEntry(bad, "ann"));
        Assert.Equal(TermbaseError.NoIndex, ex.Error);
        Assert.Equal(["Welsh", "CY-GB"], ex.Values);
    }

    [Fact]
    public void Changed_and_deleted_entries_have_their_own_codes()
    {
        Assert.Equal(TermbaseError.EntryChanged, new EntryChangedException(7, deleted: false).Error);
        Assert.Equal(TermbaseError.EntryDeleted, new EntryChangedException(7, deleted: true).Error);
        Assert.Equal(["7"], new EntryChangedException(7, deleted: true).Values);
    }

    [Fact]
    public void Problems_that_do_not_stop_a_termbase_opening_are_warnings()
    {
        var path = Damaged("Warnings.ttb",
            "DELETE FROM mtBlobs WHERE ObjectId = -5",
            "DELETE FROM mtIndexes WHERE Name = 'German'",
            $"UPDATE mtCatalogObjects SET Description = '{WithoutElement("Schema")}' WHERE ObjectId = -2");
        using var tb = TtbTermbase.Open(path);
        Assert.Equal(
            ["NoSchema", "LanguageWithoutIndex German DE-DE", "NoName"],
            tb.Warnings.Select(w => string.Join(" ", [w.Kind.ToString(), .. w.Values])));
    }

    [Fact]
    public void Existing_termbases_open_with_their_names_and_languages()
    {
        var withEntries = 0;
        foreach (var file in TestData.TtbFiles())
        {
            using var tb = TtbTermbase.Open(file, readOnly: true);
            Assert.False(string.IsNullOrWhiteSpace(tb.Name));
            Assert.NotEmpty(tb.Indexes);
            // A termbase without entries is valid.
            if (tb.EntryCount == 0) continue;
            withEntries++;
            var first = tb.GetEntry(tb.EntryIds(0, 1)[0]);
            Assert.NotNull(first);
        }
        Assert.True(withEntries > 0, "No termbase in the test data has entries.");
    }

    /// <summary>
    /// Writes "Vocabula sample.ttb" into the folder named by VOCABULA_TESTOUT, to open in Trados Studio and check that a
    /// termbase Vocabula makes is accepted.  Skipped when the variable isn't set.
    /// </summary>
    [Fact]
    public void Writes_a_sample_termbase_for_checking_in_other_programs()
    {
        var folder = Environment.GetEnvironmentVariable("VOCABULA_TESTOUT");
        Assert.SkipWhen(string.IsNullOrEmpty(folder), "VOCABULA_TESTOUT is not set.");
        var path = Path.Combine(folder!, "Vocabula sample.ttb");
        foreach (var f in new[] { path, path + "-wal", path + "-shm" }) File.Delete(f);

        var def = new TermbaseDefinition { Name = "Vocabula sample", Description = "Made by Vocabula's tests.", Copyright = "© multifarious" };
        def.Languages.Add(new IndexDefinition("English", "EN-GB"));
        def.Languages.Add(new IndexDefinition("German", "DE-DE"));
        def.Languages.Add(new IndexDefinition("French", "FR-FR"));
        def.Fields.Add(new FieldDefinition { Name = "Definition", Type = FieldType.Text });
        def.Fields.Add(new FieldDefinition { Name = "Status", Type = FieldType.Picklist, Picklist = { "Approved", "Draft", "Forbidden" } });
        def.Fields.Add(new FieldDefinition { Name = "Note", Type = FieldType.Text });
        var index = def.Structure.Children[0];
        def.Structure.Children.Insert(0, new StructureNode { Name = "Note", Level = StructureLevel.Field });
        index.Children.Insert(0, new StructureNode { Name = "Definition", Level = StructureLevel.Field });
        index.Children[1].Children.Add(new StructureNode { Name = "Status", Level = StructureLevel.Field, Multiple = false });

        using var tb = TtbTermbase.Create(path, def);
        (string En, string De, string Fr, string Definition)[] rows =
        [
            ("printer", "Drucker", "imprimante", "A device that puts text or images on paper."),
            ("ink cartridge", "Tintenpatrone", "cartouche d'encre", "A replaceable container of ink."),
            ("paper tray", "Papierfach", "bac à papier", "The part of a printer that holds paper."),
        ];
        foreach (var r in rows)
        {
            var e = Entry.New();
            e.AddField("Note", "Sample entry");
            foreach (var (name, code, term) in new[] { ("English", "EN-GB", r.En), ("German", "DE-DE", r.De), ("French", "FR-FR", r.Fr) })
            {
                var lg = e.AddLanguage(name, code);
                if (name == "English") lg.AddField("Definition", r.Definition);
                lg.AddTerm(term).AddField("Status", "Approved");
            }
            tb.AddEntry(e, "Vocabula");
        }
        tb.Checkpoint();
        Assert.Equal(3, tb.EntryCount);
    }

    [Fact]
    public void Stored_multimedia_files_are_read()
    {
        var file = TestData.TtbFiles().First(f => Path.GetFileName(f) == "Software.ttb");
        using var tb = TtbTermbase.Open(file, readOnly: true);
        var entry = tb.GetEntry(6)!;
        var field = entry.Fields.Single(f => f.MultimediaId is not null);
        var stored = tb.GetFile(field.MultimediaId!.Value)!;
        Assert.Equal("jpg", stored.Extension);
        Assert.True(stored.IsImage);
        Assert.Equal([0xFF, 0xD8], stored.Data.Take(2));   // a JPEG starts FF D8
        Assert.Null(tb.GetFile(9999));
    }

    [Fact]
    public void An_existing_entry_saved_again_keeps_its_rows()
    {
        // Copy a real termbase, save every entry back unchanged, and check the term table is the same.
        var source = TestData.SmallTtbFiles().First(f => Path.GetFileName(f) == "Software.ttb");
        var path = NewPath("Copy.ttb");
        using (var src = new SqliteConnection($"Data Source={source};Mode=ReadOnly;Pooling=False"))
        using (var dst = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            src.Open();
            dst.Open();
            src.BackupDatabase(dst);
        }
        const string terms = "SELECT ConceptId, IndexId, TermText FROM mtTerms ORDER BY ConceptId, IndexId, TermText";
        var before = Rows(path, terms);
        using (var tb = TtbTermbase.Open(path))
            foreach (var id in tb.EntryIds())
                tb.UpdateEntry(tb.GetEntry(id)!, "test");
        Assert.Equal(before, Rows(path, terms));
    }
}
