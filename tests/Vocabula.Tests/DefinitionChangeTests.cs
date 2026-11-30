using Microsoft.Data.Sqlite;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Languages;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Storage;

namespace Vocabula.Tests;

/// <summary>Checking a definition, what entries use of it, and saving a changed definition (#50, TDD 9.2).</summary>
public sealed class DefinitionChangeTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "VocabulaTests", Guid.NewGuid().ToString("N"));

    public DefinitionChangeTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    /// <summary>English and German; Subject at entry level, Note at language level, Status (picklist) at term level.</summary>
    private static TermbaseDefinition Definition()
    {
        var def = new TermbaseDefinition { Name = "Changes", Description = "Before" };
        def.Languages.Add(new IndexDefinition("English", "EN-GB"));
        def.Languages.Add(new IndexDefinition("German", "DE-DE"));
        def.Fields.Add(new FieldDefinition { Name = "Subject" });
        def.Fields.Add(new FieldDefinition { Name = "Note" });
        def.Fields.Add(new FieldDefinition { Name = "Status", Type = FieldType.Picklist, Picklist = { "Approved", "Forbidden" } });
        def.Structure.Children.Insert(0, new StructureNode { Name = "Subject", Level = StructureLevel.Field });
        def.IndexLevel!.Children.Insert(0, new StructureNode { Name = "Note", Level = StructureLevel.Field });
        def.TermLevel!.Children.Add(new StructureNode { Name = "Status", Level = StructureLevel.Field });
        return def;
    }

    /// <summary>A termbase with one entry: Subject, an English term with Status Approved, no German.</summary>
    private TtbTermbase WithEntry()
    {
        var tb = TtbTermbase.Create(Path.Combine(_folder, "Changes.ttb"), Definition());
        var e = Entry.New();
        e.AddField("Subject", "Printing");
        e.AddLanguage("English", "EN-GB").AddTerm("printer").AddField("Status", "Approved");
        tb.AddEntry(e, "Test");
        return tb;
    }

    [Fact]
    public void A_good_definition_has_no_problems() => Assert.Empty(DefinitionCheck.Check(Definition()));

    [Fact]
    public void The_check_finds_missing_and_repeated_names()
    {
        var def = Definition();
        def.Name = " ";
        def.Languages.Add(new IndexDefinition("english", "EN-US"));
        def.Fields.Add(new FieldDefinition { Name = "Note" });
        def.Fields.Add(new FieldDefinition { Name = "Usage", Type = FieldType.Picklist });
        def.Fields.Add(new FieldDefinition { Name = "Bad|name" });
        def.TermLevel!.Children.Add(new StructureNode { Name = "Status", Level = StructureLevel.Field });
        def.TermLevel.Children.Add(new StructureNode { Name = "Missing", Level = StructureLevel.Field });
        var kinds = DefinitionCheck.Check(def).Select(p => p.Kind).ToList();
        Assert.Equal(
            [DefinitionProblemKind.NoName, DefinitionProblemKind.LanguageTwice, DefinitionProblemKind.FieldTwice,
             DefinitionProblemKind.PicklistEmpty, DefinitionProblemKind.NameCharacter, DefinitionProblemKind.PlacedTwice,
             DefinitionProblemKind.PlacedNotDefined],
            kinds);
    }

    [Fact]
    public void A_clone_shares_nothing()
    {
        var def = Definition();
        var copy = def.Clone();
        copy.Fields[2].Picklist.Add("Draft");
        copy.TermLevel!.Children.Clear();
        Assert.Equal(2, def.Fields[2].Picklist.Count);
        Assert.Single(def.TermLevel!.Children);
        Assert.Equal(def.ToXml().ToString(), Definition().ToXml().ToString());
    }

    [Fact]
    public void Usage_counts_terms_fields_places_and_values()
    {
        using var tb = WithEntry();
        var usage = tb.Usage();
        Assert.Equal(1, usage.Entries);
        Assert.Equal(1, usage.TermsIn("English"));
        Assert.Equal(0, usage.TermsIn("German"));
        Assert.Equal(1, usage.EntriesUsing("Subject"));
        Assert.Equal(1, usage.EntriesUsing("Status"));
        Assert.Equal(0, usage.EntriesUsing("Note"));
        Assert.Equal(1, usage.Places[("Status", DefinitionUsage.Place.Term)]);
        Assert.True(usage.ValueInUse("Status", "Approved"));
        Assert.False(usage.ValueInUse("Status", "Forbidden"));
    }

    [Fact]
    public void Adding_languages_and_fields_and_removing_unused_ones_is_saved()
    {
        string path;
        using (var tb = WithEntry())
        {
            path = tb.FilePath;
            var def = tb.Definition.Clone();
            def.Name = "Changed";
            def.Description = "After";
            def.Languages.RemoveAll(l => l.Name == "German");
            def.Languages.Add(new IndexDefinition("French", "FR-FR"));
            def.Fields.RemoveAll(f => f.Name == "Note");
            def.IndexLevel!.Children.RemoveAll(n => n.Name == "Note");
            def.Fields.Add(new FieldDefinition { Name = "Checked", Type = FieldType.Date });
            def.TermLevel!.Children.Add(new StructureNode { Name = "Checked", Level = StructureLevel.Field, Multiple = false });
            def.Fields.Single(f => f.Name == "Status").Picklist.Remove("Forbidden");
            def.Fields.Single(f => f.Name == "Status").Picklist.Add("Draft");
            tb.UpdateDefinition(def);

            // The open termbase reads its definition again.
            Assert.Equal("Changed", tb.Name);
            Assert.Equal(["English", "French"], tb.Indexes.Select(i => i.Name));
            Assert.Null(tb.Definition.Field("Note"));
        }

        using var again = TtbTermbase.Open(path);
        Assert.Equal("Changed", again.Name);
        Assert.Equal("After", again.Definition.Description);
        Assert.Empty(again.Warnings);
        Assert.Equal(["English", "French"], again.Indexes.Select(i => i.Name));
        Assert.Equal(["Approved", "Draft"], again.Definition.Field("Status")!.Picklist);
        Assert.Equal(FieldType.Date, again.Definition.Field("Checked")!.Type);
        Assert.Contains(again.Definition.TermLevel!.Children, n => n.Name == "Checked" && !n.Multiple);

        // The tables follow the definition, and so do the schema and the input model.
        using var c = new SqliteConnection($"Data Source={path};Mode=ReadOnly;Pooling=False");
        c.Open();
        string Scalar(string sql) { using var cmd = c.CreateCommand(); cmd.CommandText = sql; return Convert.ToString(cmd.ExecuteScalar()) ?? ""; }
        Assert.Equal("Checked,Status,Subject", Scalar("SELECT group_concat(Name) FROM (SELECT Name FROM mtFields ORDER BY Name)"));
        Assert.Contains("Checked", Scalar("SELECT Value FROM mtSystem WHERE Name = 'definition'"));
        Assert.Contains("French", Scalar("SELECT o.Description FROM mtCatalogObjects o JOIN mtCatalog k ON k.ObjectId = o.ObjectId WHERE k.Name = 'Default input model'"));
        Assert.Equal("Changed", Scalar("SELECT Blob FROM mtBlobs WHERE ObjectId = -5"));

        // Entries are as they were and still check.
        var entry = again.GetEntry(again.EntryIds()[0])!;
        Assert.Equal("printer", entry.Language("English")!.Terms.Single().Text);
        Assert.DoesNotContain(EntryValidator.Check(entry, again.Definition), p => p.IsError);
    }

    [Fact]
    public void What_entries_use_cannot_be_removed()
    {
        using var tb = WithEntry();
        void Refused(TermbaseError error, Action<TermbaseDefinition> change)
        {
            var def = tb.Definition.Clone();
            change(def);
            var ex = Assert.Throws<TermbaseException>(() => tb.UpdateDefinition(def));
            Assert.Equal(error, ex.Error);
            Assert.Equal(["English", "German"], tb.Indexes.Select(i => i.Name));
        }

        Refused(TermbaseError.LanguageInUse, d => d.Languages.RemoveAll(l => l.Name == "English"));
        Refused(TermbaseError.LanguageInUse, d => d.Languages[0] = d.Languages[0] with { Locale = "EN-US" });
        Refused(TermbaseError.FieldInUse, d => { d.Fields.RemoveAll(f => f.Name == "Subject"); d.Structure.Children.RemoveAll(n => n.Name == "Subject"); });
        Refused(TermbaseError.FieldTypeInUse, d => d.Fields.Single(f => f.Name == "Subject").Type = FieldType.Number);
        Refused(TermbaseError.PicklistValueInUse, d => d.Fields.Single(f => f.Name == "Status").Picklist.Remove("Approved"));
        Refused(TermbaseError.FieldPlaceInUse, d =>
        {
            d.TermLevel!.Children.RemoveAll(n => n.Name == "Status");
            d.Structure.Children.Add(new StructureNode { Name = "Status", Level = StructureLevel.Field });
        });
        Refused(TermbaseError.DefinitionInvalid, d => d.Name = "");
    }

    [Fact]
    public void Sub_fields_are_in_the_schema()
    {
        var def = Definition();
        def.Fields.Add(new FieldDefinition { Name = "Source" });
        def.Structure.Children[0].Children.Add(new StructureNode { Name = "Source", Level = StructureLevel.Field });
        var schema = SchemaBuilder.Build(def);
        var subject = schema.Descendants("ElementType").First(e => (string?)e.Attribute("name") == "descripGrp");
        var inner = subject.Elements("ElementType").Where(e => (string?)e.Attribute("name") == "descripGrp").ToList();
        Assert.Single(inner);
        Assert.Contains(inner[0].Descendants("AttributeType"), a => (string?)a.Attribute("values") == "Source");
    }

    [Fact]
    public void Every_language_has_a_code_that_reads_back()
    {
        var all = MultiTermLocales.All();
        Assert.True(all.Count > 200);
        Assert.Contains(all, x => x.Code == "EN-GB");
        Assert.Contains(all, x => x.Code == "DE");
        Assert.Contains(all, x => x.Code == "NO-NO");
        Assert.Equal(all.Count, all.Select(x => x.Code).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(all, x => Assert.Equal(x.Culture.Name, MultiTermLocales.ToCulture(x.Code)!.Name));
    }

    [Fact]
    public void A_write_protected_file_opens_read_only_and_is_not_changed()
    {
        string path;
        using (var tb = WithEntry()) path = tb.FilePath;
        var before = File.ReadAllBytes(path);
        File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.ReadOnly);
        try
        {
            using var tb = TtbTermbase.Open(path);
            Assert.True(tb.ReadOnly);
            Assert.True(tb.WriteProtected);
            var def = tb.Definition.Clone();
            def.Fields.Add(new FieldDefinition { Name = "Usage" });
            Assert.Throws<InvalidOperationException>(() => tb.UpdateDefinition(def));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            File.SetAttributes(path, File.GetAttributes(path) & ~FileAttributes.ReadOnly);
        }
        Assert.Equal(before, File.ReadAllBytes(path));

        // Asked for read-only, a writable file is read-only but not write-protected.
        using var asked = TtbTermbase.Open(path, readOnly: true);
        Assert.True(asked.ReadOnly);
        Assert.False(asked.WriteProtected);
    }
}
