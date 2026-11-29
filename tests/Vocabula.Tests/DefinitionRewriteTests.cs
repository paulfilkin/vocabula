using Microsoft.Data.Sqlite;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Search;
using Vocabula.Terminology.Storage;

namespace Vocabula.Tests;

/// <summary>
/// Renaming and removing languages, fields and picklist values that entries use (#57, TDD 9.4): the entries, their term
/// table, field index and full-text rows, the language and field tables, the preview, and a refusal leaving everything
/// as it was.
/// </summary>
public sealed class DefinitionRewriteTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "VocabulaTests", Guid.NewGuid().ToString("N"));

    public DefinitionRewriteTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    /// <summary>
    /// English, German and French; Subject at entry level, Note at language level, Status (picklist) at term level and
    /// (unused) at entry level.  Entry 1: printer / Drucker, with Subject, a German Note linking to "German:Drucker" and
    /// Status on both terms.  Entry 2: paper / Papier.  Entry 3: only French.
    /// </summary>
    private TtbTermbase Termbase()
    {
        var def = new TermbaseDefinition { Name = "Rewrite" };
        def.Languages.Add(new IndexDefinition("English", "EN-GB"));
        def.Languages.Add(new IndexDefinition("German", "DE-DE"));
        def.Languages.Add(new IndexDefinition("French", "FR-FR"));
        def.Fields.Add(new FieldDefinition { Name = "Subject" });
        def.Fields.Add(new FieldDefinition { Name = "Note" });
        def.Fields.Add(new FieldDefinition { Name = "Status", Type = FieldType.Picklist, Picklist = { "Approved", "Forbidden", "Draft" } });
        def.Structure.Children.Insert(0, new StructureNode { Name = "Subject", Level = StructureLevel.Field });
        def.Structure.Children.Insert(1, new StructureNode { Name = "Status", Level = StructureLevel.Field });
        def.IndexLevel!.Children.Insert(0, new StructureNode { Name = "Note", Level = StructureLevel.Field });
        def.TermLevel!.Children.Add(new StructureNode { Name = "Status", Level = StructureLevel.Field });
        var tb = TtbTermbase.Create(Path.Combine(_folder, "Rewrite.ttb"), def);

        var e = Entry.New();
        e.AddField("Subject", "Printing");
        e.AddLanguage("English", "EN-GB").AddTerm("printer").AddField("Status", "Approved");
        var de = e.AddLanguage("German", "DE-DE");
        de.AddField("Note", "").SetValue("See Drucker", [new FieldLink("Drucker", "Tlink", "German:Drucker")]);
        de.AddTerm("Drucker").AddField("Status", "Forbidden");
        tb.AddEntry(e, "Maker");

        e = Entry.New();
        e.AddField("Subject", "Office");
        e.AddLanguage("English", "EN-GB").AddTerm("paper");
        e.AddLanguage("German", "DE-DE").AddTerm("Papier");
        tb.AddEntry(e, "Maker");

        e = Entry.New();
        e.AddLanguage("French", "FR-FR").AddTerm("imprimante");
        tb.AddEntry(e, "Maker");
        return tb;
    }

    private static SqliteConnection Read(TtbTermbase tb)
    {
        var c = new SqliteConnection($"Data Source={tb.FilePath};Mode=ReadOnly;Pooling=False");
        c.Open();
        return c;
    }

    private static string Scalar(SqliteConnection c, string sql)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        return Convert.ToString(cmd.ExecuteScalar()) ?? "";
    }

    private static Entry First(TtbTermbase tb) => tb.GetEntry(tb.EntryIds()[0])!;

    [Fact]
    public void Renaming_a_language_rewrites_its_entries_terms_and_links()
    {
        using var tb = Termbase();
        var germanId = tb.Indexes.Single(i => i.Name == "German").Id;
        var def = tb.Definition.Clone();
        def.Languages[1] = new IndexDefinition("Deutsch", "DE-AT");
        var changes = new DefinitionChanges();
        changes.LanguageRenames.Add(new LanguageRename("German", "DE-DE", "Deutsch", "DE-AT"));

        var preview = tb.PreviewDefinition(changes);
        Assert.Equal(new DefinitionEffect(EffectKind.RenameLanguage, "German", 2, To: "Deutsch"), Assert.Single(preview));

        tb.UpdateDefinition(def, changes, "Renamer");

        var index = tb.Indexes.Single(i => i.Name == "Deutsch");
        Assert.Equal(germanId, index.Id);
        Assert.Equal("DE-AT", index.Locale);
        Assert.DoesNotContain(tb.Indexes, i => i.Name == "German");
        var entry = First(tb);
        var lg = entry.Language("Deutsch")!;
        Assert.Equal("DE-AT", lg.Locale);
        Assert.Equal("Deutsch:Drucker", lg.Fields.Single().Links.Single().Target);
        Assert.Equal("Renamer", entry.Transactions.Last(t => t.Type == "modification").User);
        // The French entry wasn't touched.
        Assert.DoesNotContain(tb.GetEntry(tb.EntryIds()[2])!.Transactions, t => t.User == "Renamer");

        Assert.Equal(["Drucker"], tb.Search(new SearchQuery("Druck", index.Id)).Select(h => h.Term));
        Assert.Single(tb.Search(new SearchQuery("Papier", index.Id) { Mode = SearchMode.FullText }));
        Assert.DoesNotContain(EntryValidator.Check(entry, tb.Definition), p => p.IsError);
    }

    [Fact]
    public void Removing_a_language_removes_its_terms_and_entries_left_with_none()
    {
        using var tb = Termbase();
        var def = tb.Definition.Clone();
        def.Languages.RemoveAll(l => l.Name == "French");
        var changes = new DefinitionChanges();
        changes.RemovedLanguages.Add("French");

        var preview = tb.PreviewDefinition(changes);
        Assert.Contains(new DefinitionEffect(EffectKind.RemoveLanguage, "French", 1), preview);
        Assert.Contains(new DefinitionEffect(EffectKind.EntriesDeleted, "", 1), preview);

        tb.UpdateDefinition(def, changes, "Remover");

        Assert.Equal(["English", "German"], tb.Indexes.Select(i => i.Name));
        Assert.Equal(2, tb.EntryCount);
        using var c = Read(tb);
        Assert.Equal("0", Scalar(c, "SELECT COUNT(*) FROM mtTerms WHERE TermText = 'imprimante'"));
        Assert.Equal("0", Scalar(c, "SELECT COUNT(*) FROM terms_fts WHERE terms_fts MATCH 'imprimante'"));
        Assert.Equal("4", Scalar(c, "SELECT COUNT(*) FROM mtTerms"));
    }

    [Fact]
    public void Renaming_a_field_rewrites_entries_and_the_field_index()
    {
        using var tb = Termbase();
        var def = tb.Definition.Clone();
        def.Field("Note")!.Name = "Comment";
        def.IndexLevel!.Children.Single(n => n.Name == "Note").Name = "Comment";
        var changes = new DefinitionChanges();
        changes.FieldRenames["Note"] = "Comment";

        Assert.Equal(new DefinitionEffect(EffectKind.RenameField, "Note", 1, To: "Comment"), Assert.Single(tb.PreviewDefinition(changes)));
        tb.UpdateDefinition(def, changes, "Renamer");

        Assert.Equal("Comment", First(tb).Language("German")!.Fields.Single().Type);
        Assert.Equal(1, tb.Usage().EntriesUsing("Comment"));
        Assert.Equal(0, tb.Usage().EntriesUsing("Note"));
        using var c = Read(tb);
        Assert.Equal("Comment,Status,Subject", Scalar(c, "SELECT group_concat(Name) FROM (SELECT Name FROM mtFields ORDER BY Name)"));
        Assert.Equal("0", Scalar(c, "SELECT COUNT(*) FROM mtFieldsValues WHERE Path LIKE '%''Note''%'"));
    }

    [Fact]
    public void Two_fields_can_swap_names()
    {
        using var tb = Termbase();
        var def = tb.Definition.Clone();
        def.Field("Note")!.Name = "Swap";
        def.Field("Subject")!.Name = "Note";
        def.Field("Swap")!.Name = "Subject";
        foreach (var n in def.Structure.Descendants().Where(n => n.Level == StructureLevel.Field))
            n.Name = n.Name switch { "Note" => "Subject", "Subject" => "Note", var other => other };
        var changes = new DefinitionChanges();
        changes.FieldRenames["Note"] = "Subject";
        changes.FieldRenames["Subject"] = "Note";

        tb.UpdateDefinition(def, changes, "Swapper");

        var entry = First(tb);
        Assert.Equal("Printing", entry.Fields.Single(f => f.Type == "Note").Value);
        Assert.Equal("Subject", entry.Language("German")!.Fields.Single().Type);
    }

    [Fact]
    public void Removing_a_field_removes_it_from_every_entry()
    {
        using var tb = Termbase();
        var def = tb.Definition.Clone();
        def.Fields.RemoveAll(f => f.Name == "Subject");
        def.Structure.Children.RemoveAll(n => n.Name == "Subject");
        var changes = new DefinitionChanges();
        changes.RemovedFields.Add("Subject");

        Assert.Equal(new DefinitionEffect(EffectKind.RemoveField, "Subject", 2), Assert.Single(tb.PreviewDefinition(changes)));
        tb.UpdateDefinition(def, changes, "Remover");

        Assert.All(tb.EntryIds().Select(id => tb.GetEntry(id)!), e => Assert.Empty(e.Fields));
        using var c = Read(tb);
        Assert.Equal("0", Scalar(c, "SELECT COUNT(*) FROM mtFields WHERE Name = 'Subject'"));
        Assert.Equal("0", Scalar(c, "SELECT COUNT(*) FROM mtFieldsValues WHERE Path LIKE '%''Subject''%'"));
    }

    [Fact]
    public void Removing_a_field_from_one_place_keeps_it_elsewhere()
    {
        using var tb = Termbase();
        var def = tb.Definition.Clone();
        def.TermLevel!.Children.RemoveAll(n => n.Name == "Status");
        var changes = new DefinitionChanges();
        changes.RemovedPlaces.Add(("Status", DefinitionUsage.Place.Term));

        Assert.Equal(new DefinitionEffect(EffectKind.RemoveFieldAt, "Status", 1, Place: DefinitionUsage.Place.Term), Assert.Single(tb.PreviewDefinition(changes)));
        tb.UpdateDefinition(def, changes, "Remover");

        Assert.NotNull(tb.Definition.Field("Status"));
        Assert.Empty(First(tb).Languages.SelectMany(l => l.Terms).SelectMany(t => t.Fields));
        Assert.Equal(0, tb.Usage().EntriesUsing("Status"));
    }

    [Fact]
    public void Picklist_values_can_be_renamed_replaced_and_cleared()
    {
        using var tb = Termbase();
        var def = tb.Definition.Clone();
        var status = def.Field("Status")!;
        status.Picklist.Clear();
        status.Picklist.AddRange(["Preferred", "Draft"]);
        var changes = new DefinitionChanges();
        changes.Values.Add(new ValueChange("Status", "Approved", "Preferred"));
        changes.Values.Add(new ValueChange("Status", "Forbidden", null));

        var preview = tb.PreviewDefinition(changes);
        Assert.Contains(new DefinitionEffect(EffectKind.ChangeValue, "Approved", 1, To: "Preferred", Field: "Status"), preview);
        Assert.Contains(new DefinitionEffect(EffectKind.ClearValue, "Forbidden", 1, Field: "Status"), preview);

        tb.UpdateDefinition(def, changes, "Changer");

        var entry = First(tb);
        Assert.Equal("Preferred", entry.Language("English")!.Terms.Single().Fields.Single().Value);
        Assert.Empty(entry.Language("German")!.Terms.Single().Fields);
        Assert.Equal(["Preferred"], tb.Usage().PicklistValues["Status"]);
        Assert.DoesNotContain(EntryValidator.Check(entry, tb.Definition), p => p.IsError);
    }

    [Fact]
    public void A_value_replaced_by_another_in_the_list()
    {
        using var tb = Termbase();
        var def = tb.Definition.Clone();
        def.Field("Status")!.Picklist.Remove("Forbidden");
        var changes = new DefinitionChanges();
        changes.Values.Add(new ValueChange("Status", "Forbidden", "Draft"));

        tb.UpdateDefinition(def, changes, "Changer");

        Assert.Equal("Draft", First(tb).Language("German")!.Terms.Single().Fields.Single().Value);
    }

    [Fact]
    public void A_refusal_leaves_everything_as_it_was()
    {
        using var tb = Termbase();
        var before = tb.EntryIds().Select(id => tb.GetStoredText(id)).ToList();
        var def = tb.Definition.Clone();
        def.Languages[1] = new IndexDefinition("Deutsch", "DE-AT");
        def.Field("Note")!.Name = "Comment";
        def.IndexLevel!.Children.Single(n => n.Name == "Note").Name = "Comment";
        def.Fields.RemoveAll(f => f.Name == "Subject");
        def.Structure.Children.RemoveAll(n => n.Name == "Subject");
        var changes = new DefinitionChanges();
        changes.LanguageRenames.Add(new LanguageRename("German", "DE-DE", "Deutsch", "DE-AT"));
        changes.FieldRenames["Note"] = "Comment";
        // Subject is left out of the definition but its removal isn't asked for.

        var ex = Assert.Throws<TermbaseException>(() => tb.UpdateDefinition(def, changes, "Nobody"));
        Assert.Equal(TermbaseError.FieldInUse, ex.Error);

        Assert.Equal(["English", "German", "French"], tb.Indexes.Select(i => i.Name));
        Assert.NotNull(tb.Definition.Field("Note"));
        Assert.Equal(before, tb.EntryIds().Select(id => tb.GetStoredText(id)));
        using var c = Read(tb);
        Assert.Equal("Note,Status,Subject", Scalar(c, "SELECT group_concat(Name) FROM (SELECT Name FROM mtFields ORDER BY Name)"));
    }

    [Fact]
    public void The_entry_rewrite_alone()
    {
        var entry = Entry.New();
        entry.AddField("Note", "top");
        var en = entry.AddLanguage("English", "EN");
        en.AddField("Note", "language");
        var term = en.AddTerm("word");
        term.AddField("Status", "Old").AddSubField("Note", "inside");
        var changes = new DefinitionChanges();
        changes.RemovedPlaces.Add(("Note", DefinitionUsage.Place.SubField));
        changes.Values.Add(new ValueChange("Status", "Old", "New"));
        changes.FieldRenames["Note"] = "Remark";

        Assert.True(EntryRewrite.Apply(entry, changes));

        Assert.Equal("Remark", entry.Fields.Single().Type);
        Assert.Equal("Remark", entry.Language("English")!.Fields.Single().Type);
        var status = entry.Language("English")!.Terms.Single().Fields.Single();
        Assert.Equal("New", status.Value);
        Assert.Empty(status.SubFields);
        Assert.False(EntryRewrite.Apply(entry, new DefinitionChanges()));
    }
}
