using System.Xml.Linq;
using Microsoft.Data.Sqlite;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Exchange;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Storage;

namespace Vocabula.Tests;

/// <summary>
/// Convert's format settings and pictures (#81): pictures written beside spreadsheet and TBX outputs and read back from
/// there into picture fields, kept from termbase to termbase and through a merge, names made unique, what UTX leaves out
/// said, and the spreadsheet settings.
/// </summary>
public sealed class ConvertPicturesTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "VocabulaTests", Guid.NewGuid().ToString("N"));
    private string Work => Path.Combine(_folder, "work");

    public ConvertPicturesTests() => Directory.CreateDirectory(_folder);

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private static readonly byte[] Red = [0x89, 0x50, 0x4E, 0x47, 1, 2, 3];
    private static readonly byte[] Blue = [0x89, 0x50, 0x4E, 0x47, 4, 5, 6];

    /// <summary>English and German, a Note (text) and a Photo (picture) at entry level.</summary>
    private string Termbase(string name, params (string English, string German, string? Photo, byte[]? Data)[] entries)
    {
        var def = new TermbaseDefinition { Name = name };
        def.Languages.Add(new IndexDefinition("English", "EN-GB"));
        def.Languages.Add(new IndexDefinition("German", "DE-DE"));
        def.Fields.Add(new FieldDefinition { Name = "Note" });
        def.Fields.Add(new FieldDefinition { Name = "Photo", Type = FieldType.Multimedia });
        def.Structure.Children.Insert(0, new StructureNode { Name = "Note", Level = StructureLevel.Field });
        def.Structure.Children.Insert(1, new StructureNode { Name = "Photo", Level = StructureLevel.Field });
        var path = Path.Combine(_folder, name + ".ttb");
        using var tb = TtbTermbase.Create(path, def);
        foreach (var (english, german, photo, data) in entries)
        {
            var e = Entry.New();
            e.AddField("Note", "A note");
            if (photo is not null) e.AddField("Photo", "x").AttachFile(new StoredFile("png", data!), photo);
            e.AddLanguage("English", "EN-GB").AddTerm(english);
            e.AddLanguage("German", "DE-DE").AddTerm(german);
            tb.AddEntry(e, "test");
        }
        return path;
    }

    /// <summary>Each entry's English term with its photo's file name and bytes.</summary>
    private static List<(string Term, string? Name, byte[]? Data)> Photos(string ttb)
    {
        using var tb = TtbTermbase.Open(ttb, readOnly: true);
        Assert.Equal(FieldType.Multimedia, tb.Definition.Field("Photo")!.Type);
        return tb.EntryIds().Select(id => tb.GetEntry(id)!).Select(e =>
        {
            var photo = e.Fields.FirstOrDefault(f => f.Type == "Photo");
            return (e.Languages.First().Terms.First().Text, photo?.Value, photo?.MultimediaId is { } m ? tb.GetFile(m)?.Data : null);
        }).OrderBy(p => p.Text).ToList();
    }

    [Theory]
    [InlineData(ConvertFormat.Excel)]
    [InlineData(ConvertFormat.Csv)]
    [InlineData(ConvertFormat.Tbx3Basic)]
    [InlineData(ConvertFormat.Tbx2)]
    [InlineData(ConvertFormat.MultiTermXml)]
    public void Pictures_go_beside_the_output_and_come_back_into_a_termbase(ConvertFormat format)
    {
        var ttb = Termbase("Printers", ("printer", "Drucker", "printer.png", Red), ("toner", "Toner", null, null));
        var result = Converter.Convert(ttb, new ConvertOptions { Format = format, OutputFolder = Path.Combine(_folder, "out") }, Work, cancel: Cancel);
        Assert.Null(result.Error);
        var output = Assert.Single(result.Outputs);
        Assert.Equal(1, result.Pictures);
        Assert.Equal(0, result.PicturesLeftOut);
        Assert.Equal(Red, File.ReadAllBytes(Path.Combine(Pictures.Folder(output), "printer.png")));

        var back = Converter.Convert(output, new ConvertOptions { Format = ConvertFormat.Ttb, OutputFolder = Path.Combine(_folder, "back") }, Work, cancel: Cancel);
        Assert.Null(back.Error);
        var photos = Photos(Assert.Single(back.Outputs));
        Assert.Equal(("printer", "printer.png"), (photos[0].Term, photos[0].Name));
        Assert.Equal(Red, photos[0].Data);
        Assert.Null(photos[1].Name);
    }

    [Fact]
    public void A_termbase_converted_to_a_termbase_keeps_its_pictures()
    {
        var ttb = Termbase("Keep", ("printer", "Drucker", "printer.png", Red));
        var result = Converter.Convert(ttb, new ConvertOptions { Format = ConvertFormat.Ttb, OutputFolder = Path.Combine(_folder, "out") }, Work, cancel: Cancel);
        Assert.Equal(Red, Photos(Assert.Single(result.Outputs)).Single().Data);
    }

    [Fact]
    public void Two_pictures_with_one_name_get_names_of_their_own()
    {
        var ttb = Termbase("Same", ("printer", "Drucker", "photo.png", Red), ("scanner", "Scanner", "photo.png", Blue));
        var result = Converter.Convert(ttb, new ConvertOptions { Format = ConvertFormat.Excel, OutputFolder = Path.Combine(_folder, "out") }, Work, cancel: Cancel);
        var folder = Pictures.Folder(result.Outputs[0]);
        Assert.Equal(2, result.Pictures);
        Assert.Equal(["photo (2).png", "photo.png"], Directory.GetFiles(folder).Select(Path.GetFileName).Order().ToArray());

        var back = Converter.Convert(result.Outputs[0], new ConvertOptions { Format = ConvertFormat.Ttb, OutputFolder = Path.Combine(_folder, "back") }, Work, cancel: Cancel);
        var photos = Photos(back.Outputs[0]);
        Assert.Equal(Red, photos.Single(p => p.Term == "printer").Data);
        Assert.Equal(Blue, photos.Single(p => p.Term == "scanner").Data);
        // The termbase converted from is untouched.
        using var original = TtbTermbase.Open(ttb, readOnly: true);
        Assert.All(original.EntryIds(), id => Assert.Equal("photo.png", original.GetEntry(id)!.Fields.Single(f => f.Type == "Photo").Value));
    }

    [Fact]
    public void Pictures_not_wanted_and_formats_without_fields_are_said()
    {
        var ttb = Termbase("Bare", ("printer", "Drucker", "printer.png", Red));
        var none = Converter.Convert(ttb, new ConvertOptions { Format = ConvertFormat.Excel, Pictures = false, OutputFolder = Path.Combine(_folder, "none") }, Work, cancel: Cancel);
        Assert.Equal((0, 1), (none.Pictures, none.PicturesLeftOut));
        Assert.False(Directory.Exists(Pictures.Folder(none.Outputs[0])));

        var utx = Converter.Convert(ttb, new ConvertOptions { Format = ConvertFormat.Utx, OutputFolder = Path.Combine(_folder, "utx") }, Work, cancel: Cancel);
        Assert.Null(utx.Error);
        Assert.Equal(1, utx.PicturesLeftOut);
        Assert.Equal(["Note", "Photo"], utx.FieldsLeftOut!.Order().ToArray());
    }

    [Fact]
    public void Merged_files_keep_their_own_pictures()
    {
        var a = Converter.Convert(Termbase("A", ("printer", "Drucker", "photo.png", Red)), new ConvertOptions { Format = ConvertFormat.Excel, OutputFolder = Path.Combine(_folder, "a") }, Work, cancel: Cancel).Outputs[0];
        var b = Converter.Convert(Termbase("B", ("scanner", "Scanner", "photo.png", Blue)), new ConvertOptions { Format = ConvertFormat.Excel, OutputFolder = Path.Combine(_folder, "b") }, Work, cancel: Cancel).Outputs[0];
        var (total, _) = Converter.Merge([a, b], new ConvertOptions { Format = ConvertFormat.Ttb, OutputFolder = Path.Combine(_folder, "m") }, new MergeOptions(), Work, cancel: Cancel);
        Assert.Null(total.Error);
        var photos = Photos(total.Outputs[0]);
        Assert.Equal(Red, photos.Single(p => p.Term == "printer").Data);
        Assert.Equal(Blue, photos.Single(p => p.Term == "scanner").Data);
    }

    [Fact]
    public void A_spreadsheet_keeps_the_order_the_entries_hold_their_fields_in()
    {
        // The definition says Note, Photo; the entry holds Photo first, as some termbases' entries do.
        var ttb = Termbase("Order", ("printer", "Drucker", "printer.png", Red));
        using (var tb = TtbTermbase.Open(ttb))
        {
            var entry = tb.GetEntry(1)!;
            entry.Id = 1;
            var note = entry.Xml.Elements("descripGrp").First();
            note.Remove();
            entry.Xml.Elements("descripGrp").Last().AddAfterSelf(note);
            tb.UpdateEntry(entry, "test");
            Assert.Equal(["Photo", "Note"], tb.GetEntry(1)!.Fields.Select(f => f.Type));
        }
        var xlsx = Converter.Convert(ttb, new ConvertOptions { Format = ConvertFormat.Excel, OutputFolder = Path.Combine(_folder, "out") }, Work, cancel: Cancel).Outputs[0];
        var back = Converter.Convert(xlsx, new ConvertOptions { Format = ConvertFormat.Ttb, OutputFolder = Path.Combine(_folder, "back") }, Work, cancel: Cancel).Outputs[0];
        using var again = TtbTermbase.Open(back, readOnly: true);
        Assert.Equal(["Photo", "Note"], again.GetEntry(again.EntryIds()[0])!.Fields.Select(f => f.Type));
    }

    [Fact]
    public void Spreadsheet_settings_reach_the_file()
    {
        var ttb = Termbase("Sheet", ("printer", "Drucker", null, null));
        var options = new ConvertOptions
        {
            Format = ConvertFormat.Csv,
            OutputFolder = Path.Combine(_folder, "csv"),
            Sheet = new SheetOptions(History: true, Tags: false, Separator: ";"),
        };
        var result = Converter.Convert(ttb, options, Work, cancel: Cancel);
        var header = File.ReadLines(result.Outputs[0]).First();
        Assert.Contains("_H_CN", header, StringComparison.Ordinal);
        Assert.DoesNotContain(">>", header, StringComparison.Ordinal);
        Assert.Contains("English", header, StringComparison.Ordinal);

        // Untagged headings read back by their names.
        var back = Converter.Convert(result.Outputs[0], new ConvertOptions { Format = ConvertFormat.Ttb, OutputFolder = Path.Combine(_folder, "back") }, Work, cancel: Cancel);
        Assert.Null(back.Error);
        using var tb = TtbTermbase.Open(back.Outputs[0], readOnly: true);
        Assert.Equal(["English", "German"], tb.Definition.Languages.Select(l => l.Name));
    }
}
