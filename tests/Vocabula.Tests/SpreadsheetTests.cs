using System.IO.Compression;
using System.Text;
using Microsoft.Data.Sqlite;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Exchange;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Storage;

namespace Vocabula.Tests;

/// <summary>
/// Spreadsheets (#82): Excel, CSV and tab-separated text written from a termbase read back as the same entries (a row
/// per entry or per synonym); columns are recognised by tag, by language code or name and by field; delimited text
/// and OpenDocument are read; rows with the same entry number become one entry.
/// </summary>
public sealed class SpreadsheetTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "VocabulaTests", Guid.NewGuid().ToString("N"));

    public SpreadsheetTests() => Directory.CreateDirectory(_folder);

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    /// <summary>
    /// English and German; Subject (entry, once), Keyword (entry, repeats), Reviewed (entry, date), Approved (entry,
    /// yes/no), Definition (language), Status (term, once).
    /// </summary>
    private static TermbaseDefinition Definition()
    {
        var def = new TermbaseDefinition { Name = "Sheets" };
        def.Languages.Add(new IndexDefinition("English", "EN-GB"));
        def.Languages.Add(new IndexDefinition("German", "DE-DE"));
        def.Fields.Add(new FieldDefinition { Name = "Subject" });
        def.Fields.Add(new FieldDefinition { Name = "Keyword" });
        def.Fields.Add(new FieldDefinition { Name = "Reviewed", Type = FieldType.Date });
        def.Fields.Add(new FieldDefinition { Name = "Approved", Type = FieldType.Boolean });
        def.Fields.Add(new FieldDefinition { Name = "Definition" });
        def.Fields.Add(new FieldDefinition { Name = "Status", Type = FieldType.Picklist, Picklist = { "Preferred", "Admitted" } });
        def.Structure.Children.Insert(0, new StructureNode { Name = "Subject", Level = StructureLevel.Field, Multiple = false });
        def.Structure.Children.Insert(1, new StructureNode { Name = "Keyword", Level = StructureLevel.Field });
        def.Structure.Children.Insert(2, new StructureNode { Name = "Reviewed", Level = StructureLevel.Field, Multiple = false });
        def.Structure.Children.Insert(3, new StructureNode { Name = "Approved", Level = StructureLevel.Field, Multiple = false });
        def.IndexLevel!.Children.Insert(0, new StructureNode { Name = "Definition", Level = StructureLevel.Field, Multiple = false });
        def.TermLevel!.Children.Add(new StructureNode { Name = "Status", Level = StructureLevel.Field, Multiple = false });
        return def;
    }

    private TtbTermbase Filled(string name)
    {
        var tb = TtbTermbase.Create(Path.Combine(_folder, name + ".ttb"), Definition());
        var a = Entry.New();
        a.AddField("Subject", "Legal");
        a.AddField("Keyword", "court");
        a.AddField("Keyword", "police");
        a.AddField("Reviewed", "2026-01-05-10:30:00");
        a.AddField("Approved", FieldValues.BooleanTrue);
        var en = a.AddLanguage("English", "EN-GB");
        en.AddField("Definition", "To take by force, as \"the law\" allows; also, to grasp.");
        en.AddTerm("seize").AddField("Status", "Preferred");
        en.AddTerm("impound");
        en.AddTerm("confiscate").AddField("Status", "Admitted");
        a.AddLanguage("German", "DE-DE").AddTerm("beschlagnahmen");
        tb.AddEntry(a, "ann");
        var b = Entry.New();
        b.AddLanguage("English", "EN-GB").AddTerm("capture").AddField("Status", "Admitted");
        tb.AddEntry(b, "ann");
        return tb;
    }

    private static ImportComparison ReadBack(TtbTermbase tb, string path)
    {
        var table = SheetTable.Read(path, Cancel);
        var columns = Spreadsheet.Guess(table.Headers, tb.Definition);
        var concepts = Spreadsheet.ToConcepts(table, columns, tb.Definition, cancel: Cancel);
        return TermbaseImport.Compare(tb, concepts, path, new ImportOptions(ImportMatch.EntryNumber), cancel: Cancel);
    }

    [Theory]
    [InlineData("sheet.xlsx", false)]
    [InlineData("sheet.csv", false)]
    [InlineData("sheet.txt", false)]
    [InlineData("rows.xlsx", true)]
    [InlineData("rows.csv", true)]
    public void A_written_spreadsheet_reads_back_as_the_same_entries(string file, bool rowPerSynonym)
    {
        using var tb = Filled(Path.GetFileNameWithoutExtension(file) + Path.GetExtension(file).TrimStart('.'));
        var path = Path.Combine(_folder, file);
        var options = new SheetWriteOptions { RowPerSynonym = rowPerSynonym, History = true, GroupFields = true };
        Assert.Equal(2, Spreadsheet.Write(tb, path, options, cancel: Cancel));

        if (path.EndsWith(".xlsx", StringComparison.Ordinal))
        {
            // Excel would refuse a file the Open XML schema doesn't allow.
            using var doc = DocumentFormat.OpenXml.Packaging.SpreadsheetDocument.Open(path, false);
            Assert.Empty(new DocumentFormat.OpenXml.Validation.OpenXmlValidator().Validate(doc, Cancel).Select(e => e.Description));
        }

        var comparison = ReadBack(tb, path);
        Assert.Equal(2, comparison.Read);
        foreach (var c in comparison.Changes.Where(c => c.Kind == ImportChangeKind.Changed))
            Assert.Equal(TermbaseImport.Content(Entry.FromStored(c.TargetStored!).Xml), TermbaseImport.Content(c.Incoming.Xml));
        Assert.Equal(2, comparison.Count(ImportChangeKind.Unchanged));
        Assert.Empty(comparison.LeftOutFields);
        Assert.Empty(comparison.LeftOutLanguages);
        // The history columns give the entry its history back.
        Assert.Equal("ann", comparison.Changes[0].Incoming.Transactions.First(t => t.Type == "origination").User);
    }

    [Fact]
    public void An_edited_spreadsheet_compares_as_the_changes_made()
    {
        using var tb = Filled("Edited");
        var path = Path.Combine(_folder, "edited.csv");
        Spreadsheet.Write(tb, path, new SheetWriteOptions(), cancel: Cancel);
        var lines = File.ReadAllLines(path, Encoding.UTF8).ToList();
        // A synonym added to the second entry, and a new row with no number.
        lines[2] = lines[2].Replace("capture", "capture|catch");
        // entry number, Subject, Keyword, Reviewed, Approved, English terms, Definition, Status, German terms, Definition, Status.
        lines.Add(",,,,,new term,,,,,");
        File.WriteAllLines(path, lines, new UTF8Encoding(true));

        var comparison = ReadBack(tb, path);
        Assert.Equal([ImportChangeKind.Unchanged, ImportChangeKind.Changed, ImportChangeKind.New], comparison.Changes.Select(c => c.Kind));
        tb.ApplyImport(comparison, ImportMatchAction.Merge, ImportNewAction.Add, "bob", cancel: Cancel);
        Assert.Equal(["capture", "catch"], tb.GetEntry(comparison.Changes[1].TargetId)!.Language("English")!.Terms.Select(t => t.Text));
        Assert.Equal(3, tb.EntryCount);
    }

    [Fact]
    public void Columns_are_recognised_by_tag_language_and_field()
    {
        var def = Definition();
        Assert.Equal(("Subject", 'E'), Spreadsheet.ParseHeader("Subject>>E<<"));
        Assert.Equal(("Status", 'T'), Spreadsheet.ParseHeader(">>T<<Status"));
        Assert.Equal(("Notes", 'X'), Spreadsheet.ParseHeader("Notes >>X2<<"));
        Assert.Equal(("Plain", (char?)null), Spreadsheet.ParseHeader("Plain"));

        // Untagged, as a glossary usually comes: codes and names for languages, the fields where the termbase places them.
        var columns = Spreadsheet.Guess(["Entry Number", "Subject", "en-GB", "Status", "Definition", "Deutsch", "Status", "French", "Note"], def);
        Assert.Equal(new SheetColumn(ColumnKind.EntryNumber), columns[0]);
        Assert.Equal(new SheetColumn(ColumnKind.EntryField, null, "Subject"), columns[1]);
        Assert.Equal(new SheetColumn(ColumnKind.Term, "English"), columns[2]);
        Assert.Equal(new SheetColumn(ColumnKind.TermField, "English", "Status"), columns[3]);
        Assert.Equal(new SheetColumn(ColumnKind.LanguageField, "English", "Definition"), columns[4]);
        Assert.Equal(new SheetColumn(ColumnKind.Term, "German"), columns[5]);
        Assert.Equal(new SheetColumn(ColumnKind.TermField, "German", "Status"), columns[6]);
        // A language the termbase doesn't have is still a language (left out when compared); an unknown field after it is a term field.
        Assert.Equal(new SheetColumn(ColumnKind.Term, "French"), columns[7]);
        Assert.Equal(new SheetColumn(ColumnKind.TermField, "French", "Note"), columns[8]);
    }

    [Fact]
    public void Delimited_text_finds_its_separator_and_keeps_quoted_values()
    {
        var rows = SheetTable.Delimited("en;de;Note\r\n\"a; b\";x;\"say \"\"hi\"\"\nthere\"\r\nc;d;\r\n", Cancel);
        Assert.Equal(3, rows.Count);
        Assert.Equal(["a; b", "x", "say \"hi\"\nthere"], rows[1]);
        Assert.Equal(["c", "d", ""], rows[2]);
        Assert.Equal('\t', SheetTable.Separator("a\tb,c\nd\te"));
    }

    [Fact]
    public void An_OpenDocument_spreadsheet_is_read()
    {
        var path = Path.Combine(_folder, "glossary.ods");
        const string content = """
            <?xml version="1.0" encoding="UTF-8"?>
            <office:document-content xmlns:office="urn:oasis:names:tc:opendocument:xmlns:office:1.0" xmlns:table="urn:oasis:names:tc:opendocument:xmlns:table:1.0" xmlns:text="urn:oasis:names:tc:opendocument:xmlns:text:1.0">
              <office:body><office:spreadsheet><table:table table:name="Sheet1">
                <table:table-row><table:table-cell office:value-type="string"><text:p>en-GB</text:p></table:table-cell><table:table-cell office:value-type="string"><text:p>Reviewed&gt;&gt;E&lt;&lt;</text:p></table:table-cell><table:table-cell table:number-columns-repeated="1000"/></table:table-row>
                <table:table-row><table:table-cell office:value-type="string"><text:p>seize<text:s text:c="2"/>it</text:p></table:table-cell><table:table-cell office:value-type="date" office:date-value="2026-01-05"><text:p>05/01/26</text:p></table:table-cell></table:table-row>
                <table:table-row table:number-rows-repeated="1048000"><table:table-cell table:number-columns-repeated="1024"/></table:table-row>
              </table:table></office:spreadsheet></office:body>
            </office:document-content>
            """;
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            using var writer = new StreamWriter(zip.CreateEntry("content.xml").Open(), new UTF8Encoding(false));
            writer.Write(content);
        }
        var table = SheetTable.Read(path, Cancel);
        Assert.Equal(["en-GB", "Reviewed>>E<<"], table.Headers);
        Assert.Equal(["seize  it", "2026-01-05"], Assert.Single(table.Rows));
    }

    [Fact]
    public void A_glossary_spreadsheet_imports_into_a_termbase_made_from_its_definition()
    {
        Assert.SkipWhen(TestData.Folder is null, "VOCABULA_TESTDATA is not set.");
        var xdt = Path.Combine(TestData.Folder!, "field_types_from_multiterm.xdt");
        var xlsx = Path.Combine(TestData.Folder!, "Field types - import_(en-US).xlsx");
        Assert.SkipWhen(!File.Exists(xdt) || !File.Exists(xlsx), "The field-types files aren't in the test data folder.");

        using var tb = TtbTermbase.Create(Path.Combine(_folder, "FieldTypes.ttb"), Xdt.Read(xdt));
        var table = SheetTable.Read(xlsx, Cancel);
        var columns = Spreadsheet.Guess(table.Headers, tb.Definition);
        Assert.DoesNotContain(columns, c => c.Kind == ColumnKind.Ignore);
        var comparison = TermbaseImport.Compare(tb, Spreadsheet.ToConcepts(table, columns, tb.Definition, cancel: Cancel), xlsx, new ImportOptions(ImportMatch.AddAsNew), cancel: Cancel);
        Assert.Equal(table.Rows.Count, comparison.Read);
        Assert.Equal(0, comparison.Empty);
        Assert.Empty(comparison.LeftOutLanguages);
        Assert.Empty(comparison.LeftOutFields);
        tb.ApplyImport(comparison, ImportMatchAction.Merge, ImportNewAction.Add, "bob", cancel: Cancel);
        Assert.Equal(table.Rows.Count, tb.EntryCount);
    }
}
