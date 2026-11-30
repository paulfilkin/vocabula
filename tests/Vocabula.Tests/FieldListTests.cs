using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Exchange;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Storage;

namespace Vocabula.Tests;

/// <summary>
/// Convert's field list (#83): what a survey finds and the types it guesses; a list filled from it; headings read as the
/// list says (a heading as a language, a field's level and type, ignored ones left out); one list used for a round trip
/// both ways; the columns in the list's order; and the list kept as JSON.
/// </summary>
public sealed class FieldListTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "VocabulaTests", Guid.NewGuid().ToString("N"));
    private string Work => Path.Combine(_folder, "work");

    public FieldListTests() => Directory.CreateDirectory(_folder);

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    /// <summary>A CSV with plain headings: Term (English terms), de-de (German terms), Domain, Status, Note.</summary>
    private string Csv(string name = "glossary.csv")
    {
        var path = Path.Combine(_folder, name);
        File.WriteAllText(path, string.Join("\r\n",
            "Term,de-de,Domain,Status,Note",
            "printer,Drucker,Office,approved,a",
            "toner,Toner,Office,approved,b",
            "paper,Papier,Office,approved,c",
            "ink,Tinte,Print,forbidden,d"), new UTF8Encoding(true));
        return path;
    }

    private static FieldList List() => new()
    {
        Rows =
        {
            new FieldListRow { Name = "Term", Kind = FieldKind.Language, Language = "en" },
            new FieldListRow { Name = "de-de", Kind = FieldKind.Language, Language = "de-DE" },
            new FieldListRow { Name = "Domain", Kind = FieldKind.EntryField, Content = FieldType.Picklist, Picklist = ["Office", "Print", "Legal"] },
            new FieldListRow { Name = "Status", Kind = FieldKind.TermField, Content = FieldType.Picklist },
            new FieldListRow { Name = "Note", Kind = FieldKind.EntryField, Ignore = true },
        },
    };

    private static List<Entry> Entries(string ttb, out TermbaseDefinition definition)
    {
        using var tb = TtbTermbase.Open(ttb, readOnly: true);
        definition = tb.Definition;
        return tb.EntryIds().Select(id => tb.GetEntry(id)!).ToList();
    }

    [Fact]
    public void A_survey_fills_the_list_and_keeps_what_is_there()
    {
        var tagged = Path.Combine(_folder, "tagged.csv");
        File.WriteAllText(tagged, "Domain>>E<<,English>>I<<,Status>>T<<\r\nOffice,printer,approved\r\nOffice,toner,approved\r\nPrint,ink,forbidden\r\nPrint,paper,forbidden\r\n", new UTF8Encoding(true));
        var survey = Converter.Survey([tagged], Work, Cancel);
        Assert.Equal(["English"], survey.Languages.Select(l => l.Name));
        var status = Assert.Single(survey.Fields, f => f.Name == "Status");
        Assert.Equal((FieldKind.TermField, FieldType.Picklist), (status.Kind, status.Type));
        Assert.Equal(["approved", "forbidden"], status.Values.Order());

        var list = new FieldList { Rows = { new FieldListRow { Name = "Status", Kind = FieldKind.TermField, Content = FieldType.Text } } };
        Assert.Equal(2, list.AddFound(survey));
        Assert.Equal(FieldType.Text, list.FieldRow("Status")!.Content);
        Assert.Equal((FieldKind.EntryField, FieldType.Picklist), (list.FieldRow("Domain")!.Kind, list.FieldRow("Domain")!.Content));
        Assert.Equal(FieldKind.Language, list.LanguageRow("english")!.Kind);

        Assert.Equal(FieldType.Number, FieldList.Guess(["1", "2.5", "-3"], 3));
        Assert.Equal(FieldType.Date, FieldList.Guess(["2026-11-30", "2025-01-02"], 2));
        Assert.Equal(FieldType.Boolean, FieldList.Guess(["Yes", "No"], 9));
        Assert.Equal(FieldType.Text, FieldList.Guess(["a long free text", "another"], 2));
    }

    [Fact]
    public void Headings_are_read_as_the_list_says()
    {
        var result = Converter.Convert(Csv(), new ConvertOptions { Format = ConvertFormat.Ttb, OutputFolder = Path.Combine(_folder, "out"), Fields = List() }, Work, cancel: Cancel);
        Assert.Null(result.Error);
        var entries = Entries(result.Outputs[0], out var definition);
        Assert.Equal([("Term", "en"), ("de-de", "de-DE")], definition.Languages.Select(l => (l.Name, l.Locale)));
        Assert.Equal(FieldType.Picklist, definition.Field("Domain")!.Type);
        Assert.Equal(["Legal", "Office", "Print"], definition.Field("Domain")!.Picklist.Order());
        Assert.Equal(["approved", "forbidden"], definition.Field("Status")!.Picklist.Order());
        Assert.Null(definition.Field("Note"));
        var printer = entries.Single(e => e.Language("Term")!.Terms.Single().Text == "printer");
        Assert.Equal(["Domain"], printer.Fields.Select(f => f.Type));
        // One Status column: one status, on one language's term.
        Assert.Equal(["approved"], printer.Languages.SelectMany(l => l.Terms).SelectMany(t => t.Fields).Select(f => f.Value));
    }

    [Fact]
    public void One_list_goes_there_and_back()
    {
        var list = List();
        list.Rows.Single(r => r.Name == "Note").Ignore = false;
        var options = new ConvertOptions { Fields = list, Sheet = new SheetOptions(Tags: false) };
        var ttb = Converter.Convert(Csv(), options with { Format = ConvertFormat.Ttb, OutputFolder = Path.Combine(_folder, "ttb") }, Work, cancel: Cancel).Outputs[0];
        var xlsx = Converter.Convert(ttb, options with { Format = ConvertFormat.Excel, OutputFolder = Path.Combine(_folder, "xlsx") }, Work, cancel: Cancel).Outputs[0];
        var back = Converter.Convert(xlsx, options with { Format = ConvertFormat.Ttb, OutputFolder = Path.Combine(_folder, "back") }, Work, cancel: Cancel);
        Assert.Null(back.Error);

        var before = Entries(ttb, out var first);
        var after = Entries(back.Outputs[0], out var second);
        Assert.Equal(first.Languages.Select(l => (l.Name, l.Locale)), second.Languages.Select(l => (l.Name, l.Locale)));
        Assert.Equal(first.Fields.Select(f => (f.Name, f.Type)).Order(), second.Fields.Select(f => (f.Name, f.Type)).Order());
        Assert.Equal(first.Field("Domain")!.Picklist.Order(), second.Field("Domain")!.Picklist.Order());
        static string Content(Entry e) => string.Join(";", e.Fields.Select(f => f.Type + "=" + f.Value))
            + "|" + string.Join(";", e.Languages.Select(l => l.IndexName + ":" + string.Join(",", l.Terms.Select(t => t.Text + "/" + string.Join(",", t.Fields.Select(f => f.Value))))));
        Assert.Equal(before.Select(Content).Order(), after.Select(Content).Order());
    }

    [Fact]
    public void Spreadsheet_columns_follow_the_list()
    {
        var list = List();
        list.Rows.Single(r => r.Name == "Note").Ignore = false;
        var ttb = Converter.Convert(Csv(), new ConvertOptions { Format = ConvertFormat.Ttb, OutputFolder = Path.Combine(_folder, "ttb"), Fields = list }, Work, cancel: Cancel).Outputs[0];
        // Note before Domain, German before English.
        var note = list.Rows.Single(r => r.Name == "Note");
        list.Rows.Remove(note);
        list.Rows.Insert(0, note);
        var german = list.Rows.Single(r => r.Name == "de-de");
        list.Rows.Remove(german);
        list.Rows.Insert(0, german);
        var csv = Converter.Convert(ttb, new ConvertOptions { Format = ConvertFormat.Csv, OutputFolder = Path.Combine(_folder, "csv"), Fields = list, Sheet = new SheetOptions(Tags: false) }, Work, cancel: Cancel).Outputs[0];
        var header = File.ReadLines(csv).First().Split(',');
        Assert.Equal(["entry number", "Note", "Domain", "de-de", "Status", "Term", "Status"], header);
    }

    [Fact]
    public void A_field_moved_by_the_list_goes_to_its_level()
    {
        var e = Entry.New();
        e.AddField("Domain", "Office");
        e.AddLanguage("English", "EN-GB").AddTerm("printer");
        e.AddLanguage("German", "DE-DE").AddTerm("Drucker");
        var list = new FieldList { Rows = { new FieldListRow { Name = "Domain", Kind = FieldKind.TermField } } };
        Assert.True(list.Apply(e));
        Assert.Empty(e.Fields);
        Assert.All(e.Languages.SelectMany(l => l.Terms), t => Assert.Equal(["Office"], t.Fields.Select(f => f.Value)));
    }

    [Fact]
    public void A_list_keeps_as_json()
    {
        var list = List();
        var again = JsonSerializer.Deserialize<FieldList>(JsonSerializer.Serialize(list))!;
        Assert.Equal(list.Rows.Select(r => (r.Name, r.Kind, r.Content, r.Language, r.Ignore)), again.Rows.Select(r => (r.Name, r.Kind, r.Content, r.Language, r.Ignore)));
        Assert.Equal(["Office", "Print", "Legal"], again.FieldRow("Domain")!.Picklist);
    }
}
