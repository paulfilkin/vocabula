using System.Globalization;
using System.Xml.Linq;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Languages;

namespace Vocabula.Tests;

public class DefinitionTests
{
    private static TermbaseDefinition Sample()
    {
        var def = new TermbaseDefinition { Name = "Printing", Description = "Printer terms", Copyright = "© multifarious" };
        def.Languages.Add(new IndexDefinition("English", "EN-GB"));
        def.Languages.Add(new IndexDefinition("German", "DE-DE"));
        def.Fields.Add(new FieldDefinition { Name = "Definition", Type = FieldType.Text });
        var status = new FieldDefinition { Name = "Status", Type = FieldType.Picklist };
        status.Picklist.AddRange(["Approved", "Forbidden"]);
        def.Fields.Add(status);
        var index = def.Structure.Children[0];
        index.Children.Insert(0, new StructureNode { Name = "Definition", Level = StructureLevel.Field });
        index.Children[1].Children.Add(new StructureNode { Name = "Status", Level = StructureLevel.Field, Multiple = false });
        return def;
    }

    [Fact]
    public void A_written_definition_reads_back_the_same()
    {
        var def = Sample();
        var again = TermbaseDefinition.Load(def.ToXml());
        AssertSame(def, again);
    }

    [Fact]
    public void The_schema_lists_languages_fields_and_picklists()
    {
        var schema = SchemaBuilder.Build(Sample());
        var language = schema.Descendants("ElementType").Single(e => (string?)e.Attribute("name") == "language");
        Assert.Equal("English|German", language.Elements("AttributeType").First().Attribute("values")!.Value);
        var status = schema.Descendants("AttributeType").Single(a => (string?)a.Attribute("values") == "Status");
        Assert.Equal("Approved|Forbidden", status.Parent!.Attribute("values")!.Value);
        Assert.Equal("1", status.Element("Occurences")!.Elements().Last().Attribute("maxOccurs")!.Value);
        Assert.Equal(Enumerable.Range(1, schema.Descendants("ElementType").Count()), schema.Descendants("ElementType").Select(e => (int)e.Attribute("ID")!));
    }

    [Fact]
    public void Templates_place_fields_by_level()
    {
        var full = EntryTemplates.Full(Sample());
        Assert.Equal(2, full.Elements("languageGrp").Count());
        var english = full.Elements("languageGrp").First();
        Assert.Equal("Definition", english.Element("descripGrp")!.Element("descrip")!.Attribute("type")!.Value);
        Assert.Equal("Status", english.Element("termGrp")!.Element("descripGrp")!.Element("descrip")!.Attribute("type")!.Value);
        Assert.Empty(EntryTemplates.Empty(Sample()).Descendants("descripGrp"));
    }

    [Theory]
    [InlineData("EN", "en")]
    [InlineData("EN-GB", "en-GB")]
    [InlineData("DE-DE", "de-DE")]
    [InlineData("ES-EM", "es-ES")]
    [InlineData("NO-NY", "nn-NO")]
    [InlineData("ZH-TW", "zh-TW")]
    public void Language_codes_map_to_cultures(string code, string culture)
    {
        Assert.Equal(culture, MultiTermLocales.ToCulture(code)!.Name);
    }

    [Fact]
    public void Unknown_language_codes_are_not_guessed()
    {
        Assert.Null(MultiTermLocales.ToCulture("XX-QQ"));
        Assert.Equal("EN-GB", MultiTermLocales.ToCode(CultureInfo.GetCultureInfo("en-GB")));
        Assert.Equal("ES-ES", MultiTermLocales.ToCode(CultureInfo.GetCultureInfo("es-ES")));
    }

    // ---- against real termbases ----

    [Fact]
    public void Every_stored_definition_reads_and_writes_back_the_same()
    {
        foreach (var file in TestData.TtbFiles())
        {
            var def = TermbaseDefinition.Parse(StoredDefinition(file));
            Assert.True(def.Languages.Count > 0, Path.GetFileName(file));
            AssertSame(def, TermbaseDefinition.Load(def.ToXml()), Path.GetFileName(file));
        }
    }

    [Fact]
    public void Generated_schemas_match_the_stored_ones()
    {
        foreach (var file in TestData.TtbFiles())
        {
            var stored = XElement.Parse(StoredDefinition(file)).Element("Schema")!.Element("Schema")!;
            var built = SchemaBuilder.Build(TermbaseDefinition.Parse(StoredDefinition(file)));
            // Termbases from older MultiTerm versions have no Clink (concept link) in their cross-references.
            if (!stored.Descendants("AttributeType").Any(a => (string?)a.Attribute("name") == "Clink"))
                built.Descendants("AttributeType").Where(a => (string?)a.Attribute("name") == "Clink").Remove();
            var difference = FirstDifference(Canonical(stored), Canonical(built));
            Assert.True(difference is null, $"{Path.GetFileName(file)}: {difference}");
        }
    }

    private static string StoredDefinition(string file)
    {
        using var c = TestData.OpenReadOnly(file);
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT Description FROM mtCatalogObjects WHERE ObjectId = -2";
        return (string)cmd.ExecuteScalar()!;
    }

    private static void AssertSame(TermbaseDefinition a, TermbaseDefinition b, string context = "")
    {
        Assert.True(a.Name == b.Name && a.Description == b.Description && a.Copyright == b.Copyright, context + " name, description or copyright");
        Assert.Equal(a.Languages, b.Languages);
        Assert.Equal(a.Fields.Select(f => (f.Name, f.Type, f.History, string.Join("|", f.Picklist))), b.Fields.Select(f => (f.Name, f.Type, f.History, string.Join("|", f.Picklist))));
        Assert.Equal(Flatten(a.Structure), Flatten(b.Structure));
        Assert.True(a.CaseSensitive == b.CaseSensitive && a.IgnoreNonAlpha == b.IgnoreNonAlpha, context + " options");
    }

    private static IEnumerable<string> Flatten(StructureNode n) =>
        n.Descendants().Prepend(n).Select(x => $"{x.Name}|{x.Level}|{x.Mandatory}|{x.Multiple}|{x.ReadOnly}|{x.Children.Count}");

    /// <summary>The schema without whitespace-only text, comments, or attribute order.</summary>
    private static XElement Canonical(XElement e) =>
        new(e.Name,
            e.Attributes().OrderBy(a => a.Name.ToString()).Select(a => new XAttribute(a)),
            e.Elements().Select(Canonical),
            e.Nodes().OfType<XText>().Any(t => t.Value.Trim().Length > 0) ? e.Value.Trim() : null);

    private static string? FirstDifference(XElement a, XElement b, string path = "")
    {
        var here = $"{path}/{a.Name}[{(string?)a.Attribute("name") ?? (string?)a.Attribute("ID")}]";
        if (a.Name != b.Name) return $"{here}: element {a.Name} vs {b.Name}";
        var aa = string.Join(" ", a.Attributes().Select(x => $"{x.Name}={x.Value}"));
        var ba = string.Join(" ", b.Attributes().Select(x => $"{x.Name}={x.Value}"));
        if (aa != ba) return $"{here}: stored [{aa}] built [{ba}]";
        var ac = a.Elements().ToList();
        var bc = b.Elements().ToList();
        for (var i = 0; i < Math.Min(ac.Count, bc.Count); i++)
            if (FirstDifference(ac[i], bc[i], here) is { } d) return d;
        return ac.Count == bc.Count ? null : $"{here}: {ac.Count} children stored, {bc.Count} built";
    }
}
