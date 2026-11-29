using System.Xml;
using Microsoft.Data.Sqlite;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Storage;

namespace Vocabula.Tests;

/// <summary>Input models (#65): saved in the form Trados Studio reads, read back, kept with the definition and the file.</summary>
public sealed class InputModelTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "VocabulaTests", Guid.NewGuid().ToString("N"));
    private static readonly CancellationToken Cancel = CancellationToken.None;

    public InputModelTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private static TermbaseDefinition Definition()
    {
        var def = new TermbaseDefinition { Name = "Input models" };
        def.Languages.Add(new IndexDefinition("English", "EN-GB"));
        def.Languages.Add(new IndexDefinition("German", "DE-DE"));
        def.Fields.Add(new FieldDefinition { Name = "Subject", Type = FieldType.Picklist, Picklist = { "Legal", "Medical" } });
        def.Fields.Add(new FieldDefinition { Name = "Note" });
        def.Fields.Add(new FieldDefinition { Name = "Definition" });
        def.Fields.Add(new FieldDefinition { Name = "Status", Type = FieldType.Picklist, Picklist = { "Approved", "Draft" } });
        def.Fields.Add(new FieldDefinition { Name = "Source" });
        def.Structure.Children.Insert(0, new StructureNode { Name = "Subject", Level = StructureLevel.Field, Multiple = false });
        def.Structure.Children.Insert(1, new StructureNode { Name = "Note", Level = StructureLevel.Field });
        def.IndexLevel!.Children.Insert(0, new StructureNode { Name = "Definition", Level = StructureLevel.Field });
        var status = new StructureNode { Name = "Status", Level = StructureLevel.Field, Multiple = false };
        status.Children.Add(new StructureNode { Name = "Source", Level = StructureLevel.Field });
        def.TermLevel!.Children.Add(status);
        return def;
    }

    private static readonly InputModelField[] Fields =
    [
        new("Subject", DefinitionUsage.Place.Entry, "Legal", Required: true),
        new("Definition", DefinitionUsage.Place.Language, ""),
        new("Status", DefinitionUsage.Place.Term, "Draft", ReadOnly: true),
    ];

    private TtbTermbase NewTermbase() => TtbTermbase.Create(Path.Combine(_folder, "Models.ttb"), Definition());

    [Fact]
    public void A_model_is_saved_and_read_back_and_the_default_one_is_passed_over()
    {
        using var tb = NewTermbase();
        Assert.Empty(tb.InputModels());
        var id = tb.SaveInputModel(null, "Terminologist", "Every new term", Fields);
        var model = Assert.Single(tb.InputModels());
        Assert.Equal((id, "Terminologist", "Every new term"), (model.Id, model.Name, model.Description));
        Assert.Equal(Fields, model.Fields);

        // Saved again over itself, renamed, with a field fewer; a field the definition doesn't place there is left out.
        tb.SaveInputModel(id, "Translator", "", [Fields[0], new InputModelField("Note", DefinitionUsage.Place.Term, "x")]);
        model = Assert.Single(tb.InputModels());
        Assert.Equal("Translator", model.Name);
        Assert.Equal([Fields[0]], model.Fields);
    }

    [Fact]
    public void Names_in_use_are_refused_and_models_can_be_deleted()
    {
        using var tb = NewTermbase();
        var id = tb.SaveInputModel(null, "Translator", "", Fields);
        Assert.Equal(TermbaseError.InputModelNameTaken, Assert.Throws<TermbaseException>(() => tb.SaveInputModel(null, "TRANSLATOR", "", Fields)).Error);
        Assert.Equal(TermbaseError.InputModelNameTaken, Assert.Throws<TermbaseException>(() => tb.SaveInputModel(null, InputModelXml.DefaultName, "", Fields)).Error);
        tb.DeleteInputModel(id);
        Assert.Empty(tb.InputModels());

        // The default input model can't be deleted this way.
        using var c = new SqliteConnection($"Data Source={tb.FilePath};Pooling=False");
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT ObjectId FROM mtCatalog WHERE ObjectType = 3";
        var defaultId = (long)cmd.ExecuteScalar()!;
        tb.DeleteInputModel(defaultId);
        cmd.CommandText = "SELECT COUNT(*) FROM mtCatalog WHERE ObjectType = 3";
        Assert.Equal(1L, (long)cmd.ExecuteScalar()!);
    }

    /// <summary>
    /// Walks the stored schema the way Trados Studio's termbase viewer reads an input model (research 8.8): for each
    /// field group, its third child is the field's element, which must have <c>default</c> and <c>readOnly</c>; that
    /// element's third child names the field; the last occurrence level of that gives mandatory and repeating.
    /// </summary>
    [Fact]
    public void The_stored_model_reads_as_Studio_reads_it()
    {
        using var tb = NewTermbase();
        tb.SaveInputModel(null, "Translator", "", Fields);
        string body;
        using (var c = new SqliteConnection($"Data Source={tb.FilePath};Pooling=False"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT o.Description FROM mtCatalog m JOIN mtCatalogObjects o ON o.ObjectId = m.ObjectId WHERE m.Name = 'Translator'";
            body = (string)cmd.ExecuteScalar()!;
        }
        var doc = new XmlDocument();
        doc.LoadXml(body);
        Assert.NotNull(doc.SelectSingleNode("Output/EmptyEntry"));
        Assert.NotNull(doc.SelectSingleNode("Output/DummyEntry"));
        var schema = doc.SelectSingleNode("//Schema/Schema")!;

        var found = new List<(string Name, string Default, string ReadOnly, string Min)>();
        void Group(XmlNode group)
        {
            var descrip = group.ChildNodes[2]!;
            Assert.Equal("descrip", descrip.Attributes!["name"]!.Value);
            var type = descrip.ChildNodes[2]!;
            found.Add((type.Attributes!["values"]!.Value, descrip.Attributes["default"]!.Value, descrip.Attributes["readOnly"]!.Value,
                type.ChildNodes[1]!.LastChild!.Attributes!["minOccurs"]!.Value));
            Assert.NotNull(type.ChildNodes[1]!.LastChild!.Attributes!["maxOccurs"]);
            for (var next = descrip.NextSibling; next is not null; next = next.NextSibling)
                if (next.Attributes?["name"]?.Value == "descripGrp") Group(next);
        }
        foreach (XmlNode group in schema.SelectNodes("//ElementType[@name='descripGrp']")!)
            if (group.ParentNode!.Attributes!["name"]!.Value is "conceptGrp" or "languageGrp" or "termGrp") Group(group);

        // Only the model's fields, each with its value; the sub-field of Status comes with it, with no value.
        Assert.Equal([("Subject", "Legal", "no", "1"), ("Definition", "", "no", "0"), ("Status", "Draft", "yes", "0"), ("Source", "", "no", "0")], found);
        Assert.Empty(schema.SelectNodes("//ElementType[@name='descrip'][not(@default)]")!);
        Assert.NotEmpty(schema.SelectNodes("//AttributeType[@type='languages']")!);
    }

    [Fact]
    public void A_models_required_fields_are_checked_on_save()
    {
        using var tb = NewTermbase();
        tb.SaveInputModel(null, "Translator", "", Fields);
        var model = tb.InputModels()[0];
        var e = Entry.New();
        e.AddLanguage("English", "EN-GB").AddTerm("court");
        Assert.DoesNotContain(EntryValidator.Check(e, tb.Definition), p => p.IsError);
        Assert.Contains(EntryValidator.Check(e, model.Require(tb.Definition)), p => p.Kind == ProblemKind.MissingField && p.Values[0] == "Subject");
        // Requiring is about checking: the definition's other fields stay.
        Assert.NotNull(model.Require(tb.Definition).Structure.Children.FirstOrDefault(n => n.Name == "Note"));
    }

    [Fact]
    public void Models_follow_definition_changes()
    {
        using var tb = NewTermbase();
        tb.SaveInputModel(null, "Translator", "", Fields);
        var def = tb.Definition.Clone();
        def.Field("Subject")!.Name = "Domain";
        def.Structure.Children.First(n => n.Name == "Subject").Name = "Domain";
        def.Field("Domain")!.Picklist[0] = "Law";
        def.IndexLevel!.Children.RemoveAll(n => n.Name == "Definition");
        var changes = new DefinitionChanges();
        changes.FieldRenames["Subject"] = "Domain";
        changes.Values.Add(new ValueChange("Subject", "Legal", "Law"));
        changes.RemovedPlaces.Add(("Definition", DefinitionUsage.Place.Language));
        tb.UpdateDefinition(def, changes, "test");

        var model = Assert.Single(tb.InputModels());
        Assert.Equal([new InputModelField("Domain", DefinitionUsage.Place.Entry, "Law", Required: true), Fields[2]], model.Fields);
    }

    [Fact]
    public void A_model_survives_saving_as_sdltb_and_back()
    {
        var sdltb = Path.Combine(_folder, "Models.sdltb");
        using (var tb = NewTermbase())
        {
            tb.SaveInputModel(null, "Translator", "Every new term", Fields);
            tb.ExportSdltb(sdltb, cancel: Cancel);
        }
        var back = Path.Combine(_folder, "Back.ttb");
        TtbTermbase.ImportSdltb(sdltb, back, cancel: Cancel);
        using var again = TtbTermbase.Open(back);
        var model = Assert.Single(again.InputModels());
        Assert.Equal(("Translator", "Every new term"), (model.Name, model.Description));
        Assert.Equal(Fields, model.Fields);
    }
}
