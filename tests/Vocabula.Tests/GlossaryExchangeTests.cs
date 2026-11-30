using System.Xml.Linq;
using Microsoft.Data.Sqlite;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Exchange;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Storage;

namespace Vocabula.Tests;

/// <summary>
/// TBX, UTX and TMX glossaries (#17): each format and TBX dialect written and read back with its terms, fields and
/// history; fields a dialect doesn't have as named notes; each dialect's rules for elements, data categories, levels
/// and picklists; and the formats told apart.
/// </summary>
public sealed class GlossaryExchangeTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "VocabulaTests", Guid.NewGuid().ToString("N"));

    public GlossaryExchangeTests() => Directory.CreateDirectory(_folder);

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    /// <summary>
    /// English and German; Definition and Product at entry level; Part of speech (Noun, Verb), Status (Approved,
    /// Forbidden) and Note at term level.  Two entries, one with synonyms, with history.
    /// </summary>
    private TtbTermbase Termbase()
    {
        var def = new TermbaseDefinition { Name = "Printing" };
        def.Languages.Add(new IndexDefinition("English", "EN-GB"));
        def.Languages.Add(new IndexDefinition("German", "DE-DE"));
        def.Fields.Add(new FieldDefinition { Name = "Definition" });
        def.Fields.Add(new FieldDefinition { Name = "Product" });
        def.Fields.Add(new FieldDefinition { Name = "Part of speech", Type = FieldType.Picklist, Picklist = { "Noun", "Verb" } });
        def.Fields.Add(new FieldDefinition { Name = "Status", Type = FieldType.Picklist, Picklist = { "Approved", "Forbidden" } });
        def.Fields.Add(new FieldDefinition { Name = "Note" });
        def.Structure.Children.Insert(0, new StructureNode { Name = "Definition", Level = StructureLevel.Field });
        def.Structure.Children.Insert(1, new StructureNode { Name = "Product", Level = StructureLevel.Field });
        foreach (var name in new[] { "Part of speech", "Status", "Note" })
            def.TermLevel!.Children.Add(new StructureNode { Name = name, Level = StructureLevel.Field });
        var tb = TtbTermbase.Create(Path.Combine(_folder, "Printing.ttb"), def);

        var e = Entry.New();
        e.AddField("Definition", "A container of ink that fits in a printer.");
        e.AddField("Product", "Photo printer");
        var en = e.AddLanguage("English", "EN-GB");
        var ink = en.AddTerm("ink cartridge");
        ink.AddField("Part of speech", "Noun");
        ink.AddField("Status", "Approved");
        ink.AddField("Note", "Say cartridge for short.");
        en.AddTerm("ink tank").AddField("Status", "Forbidden");
        var de = e.AddLanguage("German", "DE-DE");
        de.AddTerm("Tintenpatrone").AddField("Part of speech", "Noun");
        tb.AddEntry(e, "ann");

        var tray = Entry.New();
        tray.AddLanguage("English", "EN-GB").AddTerm("paper tray");
        tray.AddLanguage("German", "DE-DE").AddTerm("Papierfach");
        tb.AddEntry(tray, "bob");
        return tb;
    }

    /// <summary>An entry as a comparable set: each term with its fields, and the entry's fields.</summary>
    private static List<string> Shape(Entry e) =>
        e.Fields.Select(f => $"entry|{f.Type}={f.Value}")
            .Concat(e.Languages.SelectMany(l => l.Terms.SelectMany(t => t.Fields.Select(f => $"{l.IndexName}|{t.Text}|{f.Type}={f.Value}").Prepend($"{l.IndexName}|{t.Text}"))))
            .Order(StringComparer.Ordinal).ToList();

    public static TheoryData<TbxDialect> Dialects => [TbxDialect.Tbx2002, TbxDialect.V2Default, TbxDialect.V2Basic, TbxDialect.V3Core, TbxDialect.V3Min, TbxDialect.V3Basic];

    [Theory]
    [MemberData(nameof(Dialects))]
    public void Every_TBX_dialect_reads_back_its_terms_fields_and_history(TbxDialect dialect)
    {
        using var tb = Termbase();
        var path = Path.Combine(_folder, $"{dialect}.tbx");
        Assert.Equal(2, Tbx.Write(tb, path, dialect, cancel: Cancel));

        var back = Tbx.ReadConcepts(path, tb.Definition).Select(x => new Entry(x)).ToList();
        var stored = tb.EntryIds().Select(id => tb.GetEntry(id)!).ToList();
        Assert.Equal(stored.Select(e => e.Id), back.Select(e => e.Id));
        for (var i = 0; i < stored.Count; i++) Assert.Equal(Shape(stored[i]), Shape(back[i]));
        if (Tbx.HasHistory(dialect))
        {
            var created = back[0].Transactions.Single(t => t.Type == "origination");
            Assert.Equal("ann", created.User);
            Assert.Equal(DateTime.Today, created.Date!.Value.Date);
        }
        else Assert.Empty(back[0].Transactions);
    }

    [Theory]
    [MemberData(nameof(Dialects))]
    public void Every_TBX_dialect_follows_its_rules(TbxDialect dialect)
    {
        using var tb = Termbase();
        var path = Path.Combine(_folder, $"{dialect}.tbx");
        Tbx.Write(tb, path, dialect, cancel: Cancel);
        var root = XDocument.Load(path).Root!;
        var v3 = dialect is TbxDialect.V3Core or TbxDialect.V3Min or TbxDialect.V3Basic;
        XNamespace ns = v3 ? Tbx.V3Namespace : XNamespace.None;

        Assert.Equal(ns + (v3 ? "tbx" : "martif"), root.Name);
        Assert.Equal(dialect switch
        {
            TbxDialect.V3Core => "TBX-Core", TbxDialect.V3Min => "TBX-Min", TbxDialect.V3Basic or TbxDialect.V2Basic => "TBX-Basic", _ => "TBX",
        }, (string?)root.Attribute("type"));
        if (v3) Assert.Equal("dca", (string?)root.Attribute("style"));
        Assert.NotNull(root.Element(ns + (v3 ? "tbxHeader" : "martifHeader")));
        // Every element in the dialect's namespace.
        Assert.All(root.DescendantsAndSelf(), e => Assert.Equal(ns, e.Name.Namespace));

        var concept = v3 ? "conceptEntry" : "termEntry";
        var language = v3 ? "langSec" : "langSet";
        var termHolder = dialect switch { TbxDialect.Tbx2002 => "ntig", TbxDialect.V2Default or TbxDialect.V2Basic => "tig", _ => "termSec" };
        Assert.Equal(2, root.Descendants(ns + concept).Count());
        Assert.All(root.Descendants(ns + language), l => Assert.NotNull(l.Attribute(XNamespace.Xml + "lang")));
        Assert.Equal(5, root.Descendants(ns + termHolder).Count());
        if (dialect == TbxDialect.Tbx2002) Assert.All(root.Descendants(ns + "ntig"), n => Assert.NotNull(n.Element(ns + "termGrp")?.Element(ns + "term")));

        // The data categories a dialect has, at the levels they belong to, with picklist values from its picklists.
        var typed = root.Descendants().Where(e => e.Name.LocalName is "descrip" or "admin" or "termNote").ToList();
        var allowed = Tbx.CategoriesOf(dialect);
        foreach (var e in typed)
        {
            var category = DataCategories.OfType((string)e.Attribute("type")!);
            if (allowed is null) continue;
            Assert.NotNull(category);
            Assert.Contains(category, allowed);
            var level = e.Parent!.Name.LocalName switch
            {
                "termEntry" or "conceptEntry" => TbxLevels.Concept,
                "langSet" or "langSec" => TbxLevels.Language,
                _ => TbxLevels.Term,
            };
            Assert.True(category.Levels.HasFlag(level), $"{category.Name} at {level}");
            if (category.Picklist.Count > 0) Assert.Contains(e.Value, category.Picklist);
        }
        if (dialect == TbxDialect.V3Core) Assert.Empty(typed);
        if (!Tbx.HasHistory(dialect)) Assert.Empty(root.Descendants(ns + "transacGrp"));

        // Status and part of speech as TBX's picklist values; the field TBX-Basic doesn't have as a named note.
        if (dialect is TbxDialect.V2Basic or TbxDialect.V3Basic)
        {
            Assert.Contains(typed, e => (string?)e.Attribute("type") == "administrativeStatus" && e.Value == "preferredTerm-admn-sts");
            Assert.Contains(typed, e => (string?)e.Attribute("type") == "partOfSpeech" && e.Value == "noun");
            Assert.Contains(root.Descendants(ns + "note"), n => n.Value == "Product::Photo printer");
        }
        if (dialect is TbxDialect.V2Default or TbxDialect.Tbx2002)
            Assert.Contains(typed, e => (string?)e.Attribute("type") == "Product" && e.Name.LocalName == "descrip");
    }

    [Fact]
    public void TBX_from_elsewhere_reads_its_data_categories_into_the_termbases_fields()
    {
        using var tb = Termbase();
        var path = Path.Combine(_folder, "other.tbx");
        File.WriteAllText(path, """
            <?xml version="1.0" encoding="UTF-8"?>
            <tbx type="TBX-Basic" style="dct" xml:lang="en" xmlns="urn:iso:std:iso:30042:ed-2" xmlns:basic="http://www.tbxinfo.net/ns/basic">
              <tbxHeader><fileDesc><sourceDesc><p>Elsewhere</p></sourceDesc></fileDesc></tbxHeader>
              <text><body>
                <conceptEntry id="x7">
                  <basic:definition>Where paper waits.</basic:definition>
                  <langSec xml:lang="en-GB"><termSec><term>paper tray</term><basic:partOfSpeech>noun</basic:partOfSpeech><basic:administrativeStatus>deprecatedTerm-admn-sts</basic:administrativeStatus></termSec></langSec>
                  <langSec xml:lang="de"><termSec><term>Papierfach</term><note>Product::Office printer</note></termSec></langSec>
                </conceptEntry>
              </body></text>
            </tbx>
            """);
        var entry = new Entry(Assert.Single(Tbx.ReadConcepts(path, tb.Definition)));
        Assert.Equal(7, entry.Id);
        Assert.Equal("Where paper waits.", entry.Fields.Single(f => f.Type == "Definition").Value);
        var tray = entry.Language("English")!.Terms.Single();
        Assert.Equal("Noun", tray.Fields.Single(f => f.Type == "Part of speech").Value);
        Assert.Equal("Forbidden", tray.Fields.Single(f => f.Type == "Status").Value);
        Assert.Equal("Office printer", entry.Language("German")!.Terms.Single().Fields.Single(f => f.Type == "Product").Value);
    }

    [Fact]
    public void UTX_holds_two_languages_with_part_of_speech_status_and_synonyms_by_concept()
    {
        using var tb = Termbase();
        var path = Path.Combine(_folder, "printing.utx");
        Assert.Equal(2, Utx.Write(tb, path, "English", "German", cancel: Cancel));
        var lines = File.ReadAllLines(path);
        Assert.StartsWith("#UTX 1.11; en-GB/de-DE;", lines[0]);
        Assert.Equal("#src\ttgt\tsrc:pos\tterm status\tsrc:comment\tconcept ID", lines[1]);
        Assert.Contains("ink cartridge\tTintenpatrone\tnoun\t\tSay cartridge for short.\t1", lines);

        var back = Utx.ReadConcepts(path, tb.Definition).Select(x => new Entry(x)).ToList();
        Assert.Equal(2, back.Count);
        var first = back[0];
        Assert.Equal(1, first.Id);
        Assert.Equal(["ink cartridge", "ink tank"], first.Language("English")!.Terms.Select(t => t.Text));
        Assert.Equal("Tintenpatrone", Assert.Single(first.Language("German")!.Terms).Text);
        Assert.Equal("Noun", first.Language("English")!.Terms.First().Fields.Single(f => f.Type == "Part of speech").Value);
        Assert.Equal(ExchangeFormat.Utx, ExchangeFormats.Of(path));

        // A .txt that starts #UTX is UTX; another is text.
        var txt = Path.Combine(_folder, "printing.txt");
        File.Copy(path, txt);
        Assert.Equal(ExchangeFormat.Utx, ExchangeFormats.Of(txt));
        File.WriteAllText(txt, "English\tGerman\r\nink\tTinte\r\n");
        Assert.Equal(ExchangeFormat.Txt, ExchangeFormats.Of(txt));
    }

    [Fact]
    public void A_TMX_glossary_holds_each_languages_first_term_with_fields_and_history()
    {
        using var tb = Termbase();
        var path = Path.Combine(_folder, "printing.tmx");
        Assert.Equal(2, TmxGlossary.Write(tb, path, cancel: Cancel));
        var tmx = XDocument.Load(path).Root!;
        Assert.Equal("1.4", (string?)tmx.Attribute("version"));
        Assert.Equal(2, tmx.Descendants("tu").Count());

        var back = TmxGlossary.ReadConcepts(path, tb.Definition).Select(x => new Entry(x)).ToList();
        var first = back[0];
        Assert.Equal(1, first.Id);
        Assert.Equal("ink cartridge", Assert.Single(first.Language("English")!.Terms).Text);
        Assert.Equal("Photo printer", first.Fields.Single(f => f.Type == "Product").Value);
        Assert.Equal("Approved", first.Language("English")!.Terms.Single().Fields.Single(f => f.Type == "Status").Value);
        Assert.Equal("ann", first.Transactions.Single(t => t.Type == "origination").User);
        Assert.Equal(ExchangeFormat.Tmx, ExchangeFormats.Of(path));
    }

    [Fact]
    public void Files_that_are_not_the_format_named_are_refused()
    {
        using var tb = Termbase();
        var path = Path.Combine(_folder, "not.tbx");
        File.WriteAllText(path, "<mtf/>");
        Assert.Equal(TermbaseError.ImportWrongFormat, Assert.Throws<TermbaseException>(() => Tbx.ReadConcepts(path, tb.Definition).ToList()).Error);
        var tmx = Path.Combine(_folder, "not.tmx");
        File.WriteAllText(tmx, "<martif/>");
        Assert.Equal(TermbaseError.ImportWrongFormat, Assert.Throws<TermbaseException>(() => TmxGlossary.ReadConcepts(tmx, tb.Definition).ToList()).Error);
        var utx = Path.Combine(_folder, "not.utx");
        File.WriteAllText(utx, "src\ttgt\r\n");
        Assert.Equal(TermbaseError.ImportWrongFormat, Assert.Throws<TermbaseException>(() => Utx.ReadConcepts(utx, tb.Definition).ToList()).Error);
    }
}
