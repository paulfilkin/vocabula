using System.Text;
using Microsoft.Data.Sqlite;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Exchange;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Storage;

namespace Vocabula.Tests;

/// <summary>
/// MultiTerm XML and .xdt (#81): export and import give back the same entries, files included; the comparison matches
/// on entry number or on term, leaves out what the termbase doesn't have and finds ambiguous matches; applying merges,
/// overwrites, adds or leaves as chosen, in one transaction with Undo.
/// </summary>
public sealed class ExchangeTests : IDisposable
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3];
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "VocabulaTests", Guid.NewGuid().ToString("N"));

    public ExchangeTests() => Directory.CreateDirectory(_folder);

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    /// <summary>English and German; Subject (entry, once), Note (term), Image (entry).</summary>
    private static TermbaseDefinition Definition()
    {
        var def = new TermbaseDefinition { Name = "Exchange" };
        def.Languages.Add(new IndexDefinition("English", "EN-GB"));
        def.Languages.Add(new IndexDefinition("German", "DE-DE"));
        def.Fields.Add(new FieldDefinition { Name = "Subject" });
        def.Fields.Add(new FieldDefinition { Name = "Note" });
        def.Fields.Add(new FieldDefinition { Name = "Image", Type = FieldType.Multimedia });
        def.Structure.Children.Insert(0, new StructureNode { Name = "Subject", Level = StructureLevel.Field, Multiple = false });
        def.Structure.Children.Insert(1, new StructureNode { Name = "Image", Level = StructureLevel.Field });
        def.TermLevel!.Children.Add(new StructureNode { Name = "Note", Level = StructureLevel.Field });
        return def;
    }

    private TtbTermbase Termbase(string name) => TtbTermbase.Create(Path.Combine(_folder, name + ".ttb"), Definition());

    private static Entry Make(string? subject, params (string Language, string Locale, string Term)[] terms)
    {
        var e = Entry.New();
        if (subject is not null) e.AddField("Subject", subject);
        foreach (var (language, locale, term) in terms)
            (e.Language(language) ?? e.AddLanguage(language, locale)).AddTerm(term);
        return e;
    }

    private static List<string> Terms(Entry e, string language) => e.Language(language)?.Terms.Select(t => t.Text).ToList() ?? [];

    private string WriteFile(string name, string body)
    {
        var path = Path.Combine(_folder, name);
        File.WriteAllText(path, "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<mtf>\n" + body + "\n</mtf>", new UTF8Encoding(false));
        return path;
    }

    private static string Concept(int number, string? subject, params (string Language, string Locale, string Term)[] terms) =>
        $"<conceptGrp>\n  <concept>{number}</concept>\n"
        + (subject is null ? "" : $"  <descripGrp><descrip type=\"Subject\">{subject}</descrip></descripGrp>\n")
        + string.Concat(terms.Select(t => $"  <languageGrp>\n    <language type=\"{t.Language}\" lang=\"{t.Locale}\"/>\n    <termGrp><term>{t.Term}</term></termGrp>\n  </languageGrp>\n"))
        + "</conceptGrp>";

    [Fact]
    public void Export_and_import_give_back_the_same_entries_with_their_files_and_history()
    {
        using var source = Termbase("Source");
        var a = Make("Legal", ("English", "EN-GB", "seize"), ("German", "DE-DE", "beschlagnahmen"));
        a.AddField("Image", "").AttachFile(new StoredFile("png", Png), "seize.png");
        a.Language("English")!.Terms.Single().AddField("Note", "Also impound.");
        source.AddEntry(a, "ann");
        source.AddEntry(Make(null, ("English", "EN-GB", "capture")), "ann");

        var xml = Path.Combine(_folder, "export.xml");
        var (entries, files) = MultiTermXml.Write(source, xml, cancel: Cancel);
        Assert.Equal((2, 1), (entries, files));
        Assert.Equal(Png, File.ReadAllBytes(Path.Combine(_folder, "media_export", "seize.png")));
        // UTF-16, as Studio writes it, with no multimedia ids.
        var bytes = File.ReadAllBytes(xml);
        Assert.Equal([0xFF, 0xFE], bytes[..2]);
        Assert.DoesNotContain("multimedia=", Encoding.Unicode.GetString(bytes));

        using var target = Termbase("Target");
        var comparison = TermbaseImport.Compare(target, xml, new ImportOptions(ImportMatch.AddAsNew), cancel: Cancel);
        Assert.Equal(2, comparison.Count(ImportChangeKind.New));
        Assert.Equal(0, comparison.MissingFiles);
        var result = target.ApplyImport(comparison, ImportMatchAction.Merge, ImportNewAction.Add, "bob", cancel: Cancel);
        Assert.Equal(2, result.Added);

        foreach (var id in source.EntryIds())
        {
            var before = source.GetEntry(id)!;
            var after = target.GetEntry(target.EntryIds().Single(t => Terms(target.GetEntry(t)!, "English").SequenceEqual(Terms(before, "English"))))!;
            Assert.Equal(TermbaseImport.Content(before.Xml), TermbaseImport.Content(after.Xml));
            // The history the file carries stays: made by ann, not by the person importing.
            Assert.Equal("ann", after.Transactions.First(t => t.Type == "origination").User);
        }
        var image = target.GetEntry(target.EntryIds()[0])!.Fields.Single(f => f.Type == "Image");
        Assert.Equal(Png, target.GetFile(image.MultimediaId!.Value)!.Data);
    }

    [Fact]
    public void A_definition_file_reads_back_as_written_and_makes_a_termbase()
    {
        var path = Path.Combine(_folder, "def.xdt");
        Xdt.Write(Definition(), path);
        var read = Xdt.Read(path);
        Assert.Equal(Definition().ToXml().ToString(), read.ToXml().ToString());
        using var tb = TtbTermbase.Create(Path.Combine(_folder, "FromXdt.ttb"), read);
        Assert.Equal(["English", "German"], tb.Definition.Languages.Select(l => l.Name));

        File.WriteAllText(Path.Combine(_folder, "bad.xdt"), "<Output><Nothing/></Output>");
        Assert.Equal(TermbaseError.DefinitionIncomplete, Assert.Throws<TermbaseException>(() => Xdt.Read(Path.Combine(_folder, "bad.xdt"))).Error);
        File.WriteAllText(Path.Combine(_folder, "broken.xdt"), "<Output>");
        Assert.Equal(TermbaseError.DefinitionUnreadable, Assert.Throws<TermbaseException>(() => Xdt.Read(Path.Combine(_folder, "broken.xdt"))).Error);
    }

    [Fact]
    public void Matching_on_entry_number_merges_overwrites_or_leaves()
    {
        using var tb = Termbase("Numbers");
        var one = tb.AddEntry(Make("Legal", ("English", "EN-GB", "seize")), "ann");
        var two = tb.AddEntry(Make(null, ("English", "EN-GB", "capture")), "ann");
        var file = WriteFile("numbers.xml",
            Concept(one, "Medical", ("English", "EN-GB", "seize"), ("German", "DE-DE", "beschlagnahmen"))
            + Concept(two, null, ("English", "EN-GB", "capture"))
            + Concept(99, null, ("English", "EN-GB", "impound")));

        var comparison = TermbaseImport.Compare(tb, file, new ImportOptions(ImportMatch.EntryNumber), cancel: Cancel);
        Assert.Equal([ImportChangeKind.Changed, ImportChangeKind.Unchanged, ImportChangeKind.New], comparison.Changes.Select(c => c.Kind));
        Assert.Empty(comparison.OnlyInTermbase);

        // Leave: nothing changes, and the new entry is left too.
        var left = tb.ApplyImport(comparison, ImportMatchAction.Leave, ImportNewAction.Leave, "bob", cancel: Cancel);
        Assert.Equal((0, 0, 0, 1, 2), (left.Added, left.Merged, left.Overwritten, left.Unchanged, left.Left));
        Assert.Equal(2, tb.EntryCount);

        // Merge: the German term is added; Subject allows one value, so the termbase's stays.
        var merged = tb.ApplyImport(comparison, ImportMatchAction.Merge, ImportNewAction.Add, "bob", cancel: Cancel);
        Assert.Equal((1, 1, 0, 1), (merged.Added, merged.Merged, merged.Overwritten, merged.Unchanged));
        var entry = tb.GetEntry(one)!;
        Assert.Equal(["beschlagnahmen"], Terms(entry, "German"));
        Assert.Equal("Legal", entry.Fields.Single(f => f.Type == "Subject").Value);
        Assert.Equal(3, tb.EntryCount);

        // Undo takes it all back.
        tb.UndoBatch(merged.Undo, "Tester");
        Assert.Equal(2, tb.EntryCount);
        Assert.Empty(Terms(tb.GetEntry(one)!, "German"));

        // Overwrite: the file's entry replaces the termbase's.
        var again = TermbaseImport.Compare(tb, file, new ImportOptions(ImportMatch.EntryNumber), cancel: Cancel);
        var overwritten = tb.ApplyImport(again, ImportMatchAction.Overwrite, ImportNewAction.Leave, "bob", cancel: Cancel);
        Assert.Equal(1, overwritten.Overwritten);
        Assert.Equal("Medical", tb.GetEntry(one)!.Fields.Single(f => f.Type == "Subject").Value);
    }

    [Fact]
    public void Matching_on_term_finds_the_entry_and_leaves_ambiguous_ones()
    {
        using var tb = Termbase("Terms");
        var seize = tb.AddEntry(Make(null, ("English", "EN-GB", "seize")), "ann");
        var a = tb.AddEntry(Make(null, ("English", "EN-GB", "bank")), "ann");
        var b = tb.AddEntry(Make(null, ("English", "EN-GB", "bank")), "ann");
        var other = tb.AddEntry(Make(null, ("English", "EN-GB", "other")), "ann");
        var file = WriteFile("terms.xml",
            Concept(0, null, ("English", "EN-GB", "seize"), ("German", "DE-DE", "beschlagnahmen"))
            + Concept(0, null, ("English", "EN-GB", "bank"), ("German", "DE-DE", "Bank")));

        var comparison = TermbaseImport.Compare(tb, file, new ImportOptions(ImportMatch.Term, "English"), cancel: Cancel);
        Assert.Equal(seize, comparison.Changes[0].TargetId);
        Assert.Equal(ImportChangeKind.Ambiguous, comparison.Changes[1].Kind);
        Assert.Equal([a, b], comparison.Changes[1].Candidates);
        Assert.Equal([other], comparison.OnlyInTermbase);

        var result = tb.ApplyImport(comparison, ImportMatchAction.Merge, ImportNewAction.Add, "bob", cancel: Cancel);
        Assert.Equal((1, 1, 0), (result.Merged, result.Ambiguous, result.Added));
        Assert.Equal(["beschlagnahmen"], Terms(tb.GetEntry(seize)!, "German"));
        Assert.Empty(Terms(tb.GetEntry(a)!, "German"));
    }

    [Fact]
    public void What_the_termbase_does_not_have_is_left_out_and_counted()
    {
        using var tb = Termbase("LeftOut");
        var file = WriteFile("leftout.xml",
            // English by another name but the same code; French isn't in the termbase; Source isn't a field.
            "<conceptGrp><concept>1</concept><descripGrp><descrip type=\"Source\">ISO</descrip></descripGrp>"
            + "<languageGrp><language type=\"English (UK)\" lang=\"EN-GB\"/><termGrp><term>seize</term></termGrp></languageGrp>"
            + "<languageGrp><language type=\"French\" lang=\"FR-FR\"/><termGrp><term>saisir</term></termGrp></languageGrp></conceptGrp>"
            // Only French: nothing left to import.
            + Concept(2, null, ("French", "FR-FR", "capturer"))
            // An image whose file isn't beside the file.
            + "<conceptGrp><concept>3</concept><descripGrp><descrip type=\"Image\">gone.png</descrip></descripGrp>"
            + "<languageGrp><language type=\"German\" lang=\"DE-DE\"/><termGrp><term>Bild</term></termGrp></languageGrp></conceptGrp>");

        var comparison = TermbaseImport.Compare(tb, file, new ImportOptions(ImportMatch.AddAsNew), cancel: Cancel);
        Assert.Equal(3, comparison.Read);
        Assert.Equal(1, comparison.Empty);
        Assert.Equal(2, comparison.LeftOutLanguages["French"]);
        Assert.Equal(1, comparison.LeftOutFields["Source"]);
        Assert.Equal(1, comparison.MissingFiles);
        var english = comparison.Changes[0].Incoming.Languages.Single();
        Assert.Equal(("English", "EN-GB"), (english.IndexName, english.Locale));

        tb.ApplyImport(comparison, ImportMatchAction.Merge, ImportNewAction.Add, "bob", cancel: Cancel);
        Assert.Equal(2, tb.EntryCount);
    }

    [Fact]
    public void An_entry_changed_since_the_comparison_stops_the_import_and_nothing_is_written()
    {
        using var tb = Termbase("Since");
        var one = tb.AddEntry(Make(null, ("English", "EN-GB", "seize")), "ann");
        var file = WriteFile("since.xml", Concept(one, null, ("English", "EN-GB", "seize"), ("German", "DE-DE", "beschlagnahmen"))
            + Concept(0, null, ("English", "EN-GB", "new")));
        var comparison = TermbaseImport.Compare(tb, file, new ImportOptions(ImportMatch.EntryNumber), cancel: Cancel);

        var entry = tb.GetEntry(one)!;
        entry.Language("English")!.AddTerm("impound");
        tb.UpdateEntry(entry, "ann");

        Assert.Throws<EntryChangedException>(() => tb.ApplyImport(comparison, ImportMatchAction.Merge, ImportNewAction.Add, "bob", cancel: Cancel));
        Assert.Equal(1, tb.EntryCount);
        Assert.Empty(Terms(tb.GetEntry(one)!, "German"));
    }

    [Fact]
    public void A_MultiTerm_export_imports_into_a_termbase_made_from_its_definition()
    {
        Assert.SkipWhen(TestData.Folder is null, "VOCABULA_TESTDATA is not set.");
        var xdt = Path.Combine(TestData.Folder!, "field_types_from_multiterm.xdt");
        var xml = Path.Combine(TestData.Folder!, "field_types_from_multiterm.xml");
        Assert.SkipWhen(!File.Exists(xdt) || !File.Exists(xml), "The MultiTerm export isn't in the test data folder.");

        using var tb = TtbTermbase.Create(Path.Combine(_folder, "FromMultiTerm.ttb"), Xdt.Read(xdt));
        var comparison = TermbaseImport.Compare(tb, xml, new ImportOptions(ImportMatch.AddAsNew), cancel: Cancel);
        Assert.True(comparison.Read > 0);
        Assert.Equal(0, comparison.Empty);
        Assert.Empty(comparison.LeftOutLanguages);
        Assert.Empty(comparison.LeftOutFields);
        var result = tb.ApplyImport(comparison, ImportMatchAction.Merge, ImportNewAction.Add, "bob", cancel: Cancel);
        Assert.Equal(comparison.Read, result.Added);

        // Exported again and compared with the termbase on entry number: nothing has changed.
        var again = Path.Combine(_folder, "again.xml");
        MultiTermXml.Write(tb, again, cancel: Cancel);
        var check = TermbaseImport.Compare(tb, again, new ImportOptions(ImportMatch.EntryNumber), cancel: Cancel);
        Assert.Equal(comparison.Read, check.Count(ImportChangeKind.Unchanged));
    }

    [Fact]
    public void A_file_that_is_not_MultiTerm_XML_is_refused()
    {
        using var tb = Termbase("Refused");
        var other = Path.Combine(_folder, "other.xml");
        File.WriteAllText(other, "<tmx><body/></tmx>");
        Assert.Equal(TermbaseError.ImportNotMultiTermXml,
            Assert.Throws<TermbaseException>(() => TermbaseImport.Compare(tb, other, new ImportOptions(ImportMatch.AddAsNew), cancel: Cancel)).Error);
        var broken = Path.Combine(_folder, "broken.xml");
        File.WriteAllText(broken, "<mtf><conceptGrp><concept>1</concept>");
        Assert.Equal(TermbaseError.ImportUnreadable,
            Assert.Throws<TermbaseException>(() => TermbaseImport.Compare(tb, broken, new ImportOptions(ImportMatch.AddAsNew), cancel: Cancel)).Error);
    }
}
