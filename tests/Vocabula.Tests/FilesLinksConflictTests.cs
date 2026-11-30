using Microsoft.Data.Sqlite;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Storage;

namespace Vocabula.Tests;

public sealed class FilesLinksConflictTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "VocabulaTests", Guid.NewGuid().ToString("N"));
    private readonly TtbTermbase _tb;

    public FilesLinksConflictTests()
    {
        Directory.CreateDirectory(_folder);
        var def = new TermbaseDefinition { Name = "Files" };
        def.Languages.Add(new IndexDefinition("English", "EN-GB"));
        def.Fields.Add(new FieldDefinition { Name = "Image", Type = FieldType.Multimedia });
        def.Fields.Add(new FieldDefinition { Name = "Note" });
        def.Structure.Children.Insert(0, new StructureNode { Name = "Image", Level = StructureLevel.Field });
        def.Structure.Children.Insert(0, new StructureNode { Name = "Note", Level = StructureLevel.Field });
        _tb = TtbTermbase.Create(Path.Combine(_folder, "Files.ttb"), def);
    }

    public void Dispose()
    {
        _tb.Dispose();
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3];
    private static readonly byte[] Jpg = [0xFF, 0xD8, 0xFF, 4, 5, 6];

    private Entry WithImage(byte[] data, string name)
    {
        var e = Entry.New();
        e.AddField("Image", "").AttachFile(new StoredFile(Path.GetExtension(name).TrimStart('.'), data), name);
        e.AddLanguage("English", "EN-GB").AddTerm("printer");
        return e;
    }

    private long BlobCount() => long.Parse(Rows("SELECT COUNT(*) FROM mtBlobs WHERE ObjectId > 0")[0]);

    private List<string> Rows(string sql)
    {
        using var c = new SqliteConnection($"Data Source={_tb.FilePath};Mode=ReadOnly;Pooling=False");
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        using var r = cmd.ExecuteReader();
        var rows = new List<string>();
        while (r.Read()) rows.Add(r.GetValue(0).ToString()!);
        return rows;
    }

    [Fact]
    public void An_attached_file_is_stored_and_read_back()
    {
        var id = _tb.AddEntry(WithImage(Png, "printer.png"), "ann");
        var field = _tb.GetEntry(id)!.Fields.Single(f => f.Type == "Image");
        Assert.Equal("printer.png", field.Value);
        var file = _tb.GetFile(field.MultimediaId!.Value)!;
        Assert.Equal("png", file.Extension);
        Assert.Equal(Png, file.Data);
        Assert.Equal([id.ToString()], Rows($"SELECT ConceptId FROM mtBlobs WHERE ObjectId = {field.MultimediaId}"));
    }

    [Fact]
    public void Replacing_or_removing_a_file_leaves_no_orphan()
    {
        var id = _tb.AddEntry(WithImage(Png, "a.png"), "ann");
        var e = _tb.GetEntry(id)!;
        e.Fields.Single(f => f.Type == "Image").AttachFile(new StoredFile("jpg", Jpg), "b.jpg");
        _tb.UpdateEntry(e, "ann");
        Assert.Equal(1, BlobCount());
        Assert.Equal(Jpg, _tb.GetFile(_tb.GetEntry(id)!.Fields.Single(f => f.Type == "Image").MultimediaId!.Value)!.Data);

        e = _tb.GetEntry(id)!;
        e.Fields.Single(f => f.Type == "Image").Remove();
        _tb.UpdateEntry(e, "ann");
        Assert.Equal(0, BlobCount());
    }

    [Fact]
    public void A_duplicate_gets_its_own_copy_of_the_file()
    {
        var first = _tb.AddEntry(WithImage(Png, "a.png"), "ann");
        var copy = _tb.AddEntry(_tb.GetEntry(first)!.Duplicate(), "ann");
        var a = _tb.GetEntry(first)!.Fields.Single(f => f.Type == "Image").MultimediaId;
        var b = _tb.GetEntry(copy)!.Fields.Single(f => f.Type == "Image").MultimediaId;
        Assert.NotEqual(a, b);
        Assert.Equal(2, BlobCount());
        _tb.DeleteEntry(first, "Tester");
        Assert.Equal(Png, _tb.GetFile(b!.Value)!.Data);
    }

    [Fact]
    public void Links_are_placed_on_their_text_and_read_back()
    {
        var e = Entry.New();
        var note = e.AddField("Note", "");
        var unplaced = note.SetValue("See the printer and the manual.",
        [
            new FieldLink("printer", "Tlink", "English:printer"),
            new FieldLink("manual", "Ulink", "https://example.com/manual"),
            new FieldLink("toner", "Tlink", "English:toner"),
        ]);
        Assert.Equal("See the printer and the manual.", note.Value);
        Assert.Equal(["printer", "manual"], note.Links.Select(l => l.Text));
        Assert.Equal("toner", unplaced.Single().Text);
        Assert.Contains("<xref Tlink=\"English:printer\">printer</xref>", note.Xml.ToString());
    }

    [Fact]
    public void A_change_by_another_program_is_detected()
    {
        var id = _tb.AddEntry(WithImage(Png, "a.png"), "ann");
        var startedWith = _tb.GetStoredText(id)!;
        var mine = _tb.GetEntry(id)!;

        // Another program saves the entry meanwhile.
        var theirs = _tb.GetEntry(id)!;
        theirs.Language("English")!.Terms.Single().Text = "printing device";
        _tb.UpdateEntry(theirs, "bob");

        mine.Language("English")!.Terms.Single().Text = "laser printer";
        var ex = Assert.Throws<EntryChangedException>(() => _tb.UpdateEntry(mine, "ann", expectedStored: startedWith));
        Assert.False(ex.Deleted);
        Assert.Equal("printing device", _tb.GetEntry(id)!.Language("English")!.Terms.Single().Text);

        _tb.DeleteEntry(id, "Tester");
        Assert.True(Assert.Throws<EntryChangedException>(() => _tb.UpdateEntry(mine, "ann", expectedStored: startedWith)).Deleted);
    }
}
