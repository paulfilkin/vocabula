using Microsoft.Data.Sqlite;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Storage;

namespace Vocabula.Tests;

public sealed class EditingTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "VocabulaTests", Guid.NewGuid().ToString("N"));

    public EditingTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    /// <summary>English and German; a mandatory Subject at entry level, a Note that may occur once at language level,
    /// and Status (picklist), Uses (number) and Checked (date) at term level.</summary>
    private static TermbaseDefinition Definition()
    {
        var def = new TermbaseDefinition { Name = "Editing" };
        def.Languages.Add(new IndexDefinition("English", "EN-GB"));
        def.Languages.Add(new IndexDefinition("German", "DE-DE"));
        def.Fields.Add(new FieldDefinition { Name = "Subject" });
        def.Fields.Add(new FieldDefinition { Name = "Note" });
        def.Fields.Add(new FieldDefinition { Name = "Status", Type = FieldType.Picklist, Picklist = { "Approved", "Forbidden" } });
        def.Fields.Add(new FieldDefinition { Name = "Uses", Type = FieldType.Number });
        def.Fields.Add(new FieldDefinition { Name = "Checked", Type = FieldType.Date });
        def.Structure.Children.Insert(0, new StructureNode { Name = "Subject", Level = StructureLevel.Field, Mandatory = true });
        var index = def.Structure.Children[1];
        index.Children.Insert(0, new StructureNode { Name = "Note", Level = StructureLevel.Field, Multiple = false });
        var term = index.Children[1];
        foreach (var name in new[] { "Status", "Uses", "Checked" }) term.Children.Add(new StructureNode { Name = name, Level = StructureLevel.Field });
        return def;
    }

    private static Entry Valid()
    {
        var e = Entry.New();
        e.AddField("Subject", "Printing");
        var en = e.AddLanguage("English", "EN-GB");
        en.AddField("Note", "Office equipment");
        var t = en.AddTerm("printer");
        t.AddField("Status", "Approved");
        t.AddField("Uses", "12");
        t.AddField("Checked", "2026-11-27");
        e.AddLanguage("German", "DE-DE").AddTerm("Drucker");
        return e;
    }

    private static List<ProblemKind> Errors(Entry e) => EntryValidator.Check(e, Definition()).Where(p => p.IsError).Select(p => p.Kind).ToList();

    [Fact]
    public void A_valid_entry_has_no_problems() => Assert.Empty(EntryValidator.Check(Valid(), Definition()));

    [Fact]
    public void Missing_mandatory_and_repeated_fields_are_errors()
    {
        var e = Valid();
        e.Fields.Single().Remove();
        e.Language("English")!.AddField("Note", "Second note");
        Assert.Equal([ProblemKind.MissingField, ProblemKind.RepeatedField], Errors(e));
    }

    [Fact]
    public void Values_are_checked_by_field_type()
    {
        var e = Valid();
        var fields = e.Language("English")!.Terms.Single().Fields.ToList();
        fields[0].Value = "Draft";
        fields[1].Value = "a dozen";
        fields[2].Value = "next week";
        Assert.Equal([ProblemKind.NotInPicklist, ProblemKind.NotANumber, ProblemKind.NotADate], Errors(e));
    }

    [Fact]
    public void Empty_terms_unknown_languages_and_no_terms_are_errors()
    {
        var e = Valid();
        e.Language("German")!.Terms.Single().Text = " ";
        e.AddLanguage("Welsh", "CY-GB").AddTerm("argraffydd");
        // Problems come in entry order: the German term first, then the Welsh language.
        Assert.Equal([ProblemKind.EmptyTerm, ProblemKind.UnknownLanguage], Errors(e));

        var empty = Entry.New();
        empty.AddField("Subject", "Printing");
        Assert.Equal([ProblemKind.NoTerms], Errors(empty));
    }

    [Fact]
    public void A_field_not_in_the_structure_is_only_a_warning()
    {
        var e = Valid();
        e.Language("German")!.Terms.Single().AddField("Note", "Not placed here");
        var problems = EntryValidator.Check(e, Definition());
        Assert.Single(problems);
        Assert.False(problems[0].IsError);
        Assert.Equal(ProblemKind.FieldNotInStructure, problems[0].Kind);
    }

    [Fact]
    public void Removing_and_setting_change_the_xml()
    {
        var e = Valid();
        e.Language("German")!.Remove();
        e.Language("English")!.Terms.Single().Fields.First().Value = "Forbidden";
        Assert.Null(e.Language("German"));
        Assert.Contains("<descrip type=\"Status\">Forbidden</descrip>", e.Xml.ToString());
    }

    [Fact]
    public void A_duplicate_has_no_number_and_no_history()
    {
        var e = Valid();
        e.Id = 5;
        e.AddTransaction("origination", "ann", DateTime.Now);
        var copy = e.Duplicate();
        Assert.Equal(0, copy.Id);
        Assert.Empty(copy.Xml.Descendants("transacGrp"));
        Assert.Equal(5, e.Id);
    }

    [Fact]
    public void Saving_stamps_only_new_and_changed_terms()
    {
        using var tb = TtbTermbase.Create(Path.Combine(_folder, "Editing.ttb"), Definition());
        var id = tb.AddEntry(Valid(), "ann", new DateTime(2026, 1, 1));

        var e = tb.GetEntry(id)!;
        e.Language("German")!.AddTerm("Druckgerät");                       // new
        e.Language("English")!.Terms.Single().Fields.First().Value = "Forbidden"; // a field changed: the term isn't (#12)
        tb.UpdateEntry(e, "bob", new DateTime(2026, 2, 2));
        e = tb.GetEntry(id)!;
        e.Language("English")!.Terms.Single().Text = "printing device";   // the text changed
        tb.UpdateEntry(e, "cy", new DateTime(2026, 3, 3));

        var saved = tb.GetEntry(id)!;
        string Modified(TermGroup t) => t.Transactions.Single(x => x.Type == "modification").User;
        Assert.Equal("cy", Modified(saved.Language("English")!.Terms.Single()));
        Assert.Equal("ann", Modified(saved.Language("German")!.Terms.First()));   // unchanged "Drucker"
        Assert.Equal("bob", Modified(saved.Language("German")!.Terms.Last()));
        Assert.Equal(["origination", "modification"], saved.Language("German")!.Terms.Last().Transactions.Select(t => t.Type));
        Assert.Equal("cy", saved.Transactions.Single(x => x.Type == "modification").User);
        Assert.Equal("ann", saved.Transactions.Single(x => x.Type == "origination").User);
    }

    [Fact]
    public void Typed_values_are_written_in_one_form()
    {
        // As MultiTerm's editor writes them (#12): the day with the time it was set, and "√" alone for yes.
        Assert.Equal("2026-11-27-21:52:47", FieldValues.FormatDate(new DateTime(2026, 11, 27), new DateTime(2000, 1, 1, 21, 52, 47)));
        Assert.True(FieldValues.TryParseDate("2026-03-03-21:52:47", out var m) && m == new DateTime(2026, 3, 3, 21, 52, 47));
        Assert.True(FieldValues.TryParseDate("2026-01-05", out var plain) && plain == new DateTime(2026, 1, 5));
        Assert.True(FieldValues.TryParseDate("27.11.2026", out var d) && d == new DateTime(2026, 11, 27));
        Assert.True(FieldValues.IsTrue(FieldValues.BooleanTrue));
        Assert.False(FieldValues.IsTrue(""));
        Assert.False(FieldValues.IsTrue("Yes"));
    }
}
