using System.Xml.Linq;
using Microsoft.Data.Sqlite;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Storage;

namespace Vocabula.Tests;

/// <summary>
/// Number, date, yes/no and mandatory fields, and fields that keep their history, as MultiTerm 19 writes them (#12).
/// The rules were read from a termbase made in MultiTerm with every field type (test data
/// "Made _In_MultiTerm\Made4vocabula.sdltb"); the tests without test data check vocabula follows them.
/// </summary>
public sealed class FieldTypesTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "VocabulaTests", Guid.NewGuid().ToString("N"));

    public FieldTypesTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    /// <summary>The MultiTerm termbase's definition: Reviewed (date, keeps history), Approved (yes/no, once), Status
    /// (picklist, mandatory, once) at entry level; Part of speech (picklist, mandatory), Count (number) and Definition
    /// (text, mandatory) at term level.</summary>
    private static TermbaseDefinition Definition()
    {
        var def = new TermbaseDefinition { Name = "Field types" };
        def.Languages.Add(new IndexDefinition("de-de", "DE-DE"));
        def.Languages.Add(new IndexDefinition("en-us", "EN-US"));
        def.Fields.Add(new FieldDefinition { Name = "Reviewed", Type = FieldType.Date, History = true });
        def.Fields.Add(new FieldDefinition { Name = "Approved", Type = FieldType.Boolean });
        def.Fields.Add(new FieldDefinition { Name = "Status", Type = FieldType.Picklist, Picklist = { "Approved", "Draft" } });
        def.Fields.Add(new FieldDefinition { Name = "Count", Type = FieldType.Number });
        def.Structure.Children.Insert(0, new StructureNode { Name = "Reviewed", Level = StructureLevel.Field });
        def.Structure.Children.Insert(1, new StructureNode { Name = "Approved", Level = StructureLevel.Field, Multiple = false });
        def.Structure.Children.Insert(2, new StructureNode { Name = "Status", Level = StructureLevel.Field, Mandatory = true, Multiple = false });
        def.TermLevel!.Children.Add(new StructureNode { Name = "Count", Level = StructureLevel.Field });
        return def;
    }

    private static XElement Descrip(XElement schema, string field) =>
        schema.Descendants("ElementType").Single(e => (string?)e.Attribute("name") == "descrip"
            && e.Elements("AttributeType").Any(a => (string?)a.Attribute("values") == field));

    [Fact]
    public void The_schema_types_numbers_as_ui4_and_gives_fields_with_history_their_history()
    {
        var schema = SchemaBuilder.Build(Definition());
        Assert.Equal("ui4", (string?)Descrip(schema, "Count").Attribute("type"));
        Assert.Equal("date", (string?)Descrip(schema, "Reviewed").Attribute("type"));
        Assert.Equal("boolean", (string?)Descrip(schema, "Approved").Attribute("type"));

        // A field that keeps its history holds a transacGrp after its descrip; one that doesn't, none.
        var reviewed = Descrip(schema, "Reviewed").Parent!;
        Assert.Equal("T", (string?)reviewed.Attribute("history"));
        Assert.Equal(["descrip", "transacGrp"], reviewed.Elements("ElementType").Select(e => (string)e.Attribute("name")!));
        Assert.Equal(["descrip"], Descrip(schema, "Count").Parent!.Elements("ElementType").Select(e => (string)e.Attribute("name")!));

        // Mandatory and once only: the field's last occurrence level.
        static string Last(XElement descrip)
        {
            var level = descrip.Elements("AttributeType").Single().Element("Occurences")!.Elements("Level").Last();
            return $"{level.Attribute("minOccurs")!.Value}..{level.Attribute("maxOccurs")!.Value}";
        }
        Assert.Equal("1..1", Last(Descrip(schema, "Status")));
        Assert.Equal("0..1", Last(Descrip(schema, "Approved")));
        Assert.Equal("0..*", Last(Descrip(schema, "Count")));
    }

    [Theory]
    [InlineData("9.5", "0000000000000000009.50000")]
    [InlineData("-3.75", "-000000000000000003.75000")]
    [InlineData("1234567.89", "0000000000001234567.89000")]
    [InlineData("0.001", "0000000000000000000.00100")]
    [InlineData("0", "0000000000000000000.00000")]
    [InlineData("42", "0000000000000000042.00000")]
    public void Numbers_go_into_sdltb_field_indexes_as_MultiTerm_sorts_them(string value, string stored) =>
        Assert.Equal(stored, EntryRows.SdltbNumber(value));

    [Fact]
    public void Text_in_a_number_field_stays_as_it_is_in_the_sdltb_field_index()
    {
        Assert.Null(EntryRows.SdltbNumber("many"));
        var e = Entry.New();
        e.AddLanguage("de-de", "DE-DE").AddTerm("Sendung").AddField("Count", "many");
        var rows = EntryRows.SdltbFieldValues(e, new HashSet<string> { "Count" });
        Assert.Contains(rows, r => r.Path == "dG[d/@type='Count']/d" && r.Value == "many");
    }

    [Fact]
    public void A_field_that_keeps_its_history_gets_it_when_added_and_changed()
    {
        using var tb = TtbTermbase.Create(Path.Combine(_folder, "History.ttb"), Definition());
        var e = Entry.New();
        e.AddField("Reviewed", "2026-03-03-21:52:47");
        e.AddField("Status", "Draft");
        e.AddLanguage("en-us", "EN-US").AddTerm("shipment").AddField("Count", "3");
        var id = tb.AddEntry(e, "ann", new DateTime(2026, 1, 1));

        var saved = tb.GetEntry(id)!;
        var reviewed = saved.Fields.Single(f => f.Type == "Reviewed");
        Assert.Equal(["descrip", "transacGrp", "transacGrp"], reviewed.Xml.Elements().Select(x => x.Name.LocalName));
        Assert.Equal(["origination", "modification"], reviewed.Transactions.Select(t => t.Type));
        Assert.Empty(saved.Fields.Single(f => f.Type == "Status").Transactions);
        Assert.Empty(saved.Languages.Single().Terms.Single().Fields.Single().Transactions);

        // Changing it renews its modification; a second value is new; the term keeps its history (only its fields changed).
        saved.Fields.Single(f => f.Type == "Reviewed").Value = "2026-04-01-09:00:00";
        saved.AddField("Reviewed", "2026-05-01-10:00:00");
        saved.Languages.Single().Terms.Single().Fields.Single().Value = "4";
        tb.UpdateEntry(saved, "bob", new DateTime(2026, 2, 2));

        var again = tb.GetEntry(id)!;
        var values = again.Fields.Where(f => f.Type == "Reviewed").ToList();
        Assert.Equal(["ann", "bob"], values[0].Transactions.Select(t => t.User));
        Assert.Equal(["bob", "bob"], values[1].Transactions.Select(t => t.User));
        Assert.Equal("ann", again.Languages.Single().Terms.Single().Transactions.Single(t => t.Type == "modification").User);
        Assert.DoesNotContain(EntryValidator.Check(again, tb.Definition), p => p.IsError);
    }

    private static string MadeInMultiTerm()
    {
        Assert.SkipWhen(TestData.Folder is null, "VOCABULA_TESTDATA is not set.");
        var file = Path.Combine(TestData.Folder!, "Made _In_MultiTerm", "Made4vocabula.sdltb");
        Assert.SkipWhen(!File.Exists(file), "The termbase made in MultiTerm is not in the test data.");
        return file;
    }

    private TtbTermbase Converted()
    {
        var copy = Path.Combine(_folder, "Made4vocabula.sdltb");
        File.Copy(MadeInMultiTerm(), copy);
        var ttb = Path.Combine(_folder, "Made4vocabula.ttb");
        TtbTermbase.ImportSdltb(copy, ttb);
        return TtbTermbase.Open(ttb, readOnly: true);
    }

    [Fact]
    public void The_generated_schema_equals_MultiTerms()
    {
        using var tb = Converted();
        using var c = TestData.OpenReadOnly(tb.FilePath);
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT Value FROM mtSystem WHERE Name = 'definition'";
        var stored = XElement.Parse((string)cmd.ExecuteScalar()!);
        var generated = SchemaBuilder.Build(tb.Definition);
        // "<description></description>" and "<description />" are the same element.
        foreach (var e in stored.DescendantsAndSelf().Concat(generated.DescendantsAndSelf()).Where(e => !e.Nodes().Any())) e.RemoveNodes();
        Assert.Equal(stored.ToString(), generated.ToString());
    }

    [Fact]
    public void Values_MultiTerms_editor_wrote_read_as_valid()
    {
        using var tb = Converted();
        // Entry 2 was edited in MultiTerm's editor: two dates with their times and history, yes ticked, a number.
        var e = tb.GetEntry(2)!;
        var reviewed = e.Fields.Where(f => f.Type == "Reviewed").ToList();
        Assert.Contains(reviewed, f => f.Value == "2026-03-03-21:52:47");
        Assert.All(reviewed, f => Assert.True(FieldValues.TryParseDate(f.Value, out _)));
        Assert.All(reviewed, f => Assert.Equal(["origination", "modification"], f.Transactions.Select(t => t.Type)));
        Assert.True(FieldValues.IsTrue(e.Fields.Single(f => f.Type == "Approved").Value));
        Assert.Equal("9.5", e.Language("de-de")!.Terms.Single().Fields.Single(f => f.Type == "Count").Value);
        Assert.DoesNotContain(EntryValidator.Check(e, tb.Definition), p => p.IsError);

        // Entry 10 has a synonym in each language, after the first term.
        var ten = tb.GetEntry(10)!;
        Assert.Equal(["shipment", "consignment"], ten.Language("en-us")!.Terms.Select(t => t.Text));
        Assert.Equal(["Sendung", "Lieferung"], ten.Language("de-de")!.Terms.Select(t => t.Text));
        // Its "Yes", imported from a converter, isn't ticked: MultiTerm shows it unticked too.
        Assert.False(FieldValues.IsTrue(ten.Fields.Single(f => f.Type == "Approved").Value));
    }
}
