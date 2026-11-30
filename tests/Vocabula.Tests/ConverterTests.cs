using System.Text;
using Microsoft.Data.Sqlite;
using Vocabula.Terminology.Exchange;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Storage;

namespace Vocabula.Tests;

/// <summary>
/// The Convert workspace's engine (#19): a file read into a termbase of its own languages and fields and written in
/// each format; outputs named, numbered or skipped; forced bilingual output with a file per pair; termbase properties;
/// and the counts of the run log.
/// </summary>
public sealed class ConverterTests : IDisposable
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "VocabulaTests", Guid.NewGuid().ToString("N"));
    private string Work => Path.Combine(_folder, "work");

    public ConverterTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    /// <summary>A test set: three entries in English, German and French (language names, so en, de, fr), a definition, one entry without French, and an empty row.</summary>
    private string Csv(string name = "glossary.csv")
    {
        var path = Path.Combine(_folder, name);
        File.WriteAllText(path, string.Join("\r\n",
            "Definition,English,German,French",
            "A container of ink.,ink cartridge|ink tank,Tintenpatrone,cartouche d'encre",
            "Where paper waits.,paper tray,Papierfach,bac à papier",
            "A cable for power.,power cable,Netzkabel,",
            ",,,"), new UTF8Encoding(true));
        return path;
    }

    private static List<Entry> Entries(string ttb)
    {
        using var tb = TtbTermbase.Open(ttb, readOnly: true);
        return tb.EntryIds().Select(id => tb.GetEntry(id)!).ToList();
    }

    [Fact]
    public void A_spreadsheet_becomes_a_termbase_with_its_languages_and_fields()
    {
        var result = Converter.Convert(Csv(), new ConvertOptions { Format = ConvertFormat.Ttb, Name = "Printing" }, Work, cancel: Cancel);
        Assert.Null(result.Error);
        // The empty row is dropped as the spreadsheet is read.
        Assert.Equal((3, 0, 0, 3), (result.Read, result.LeftOut, result.Failed, result.Written));
        var output = Assert.Single(result.Outputs);
        Assert.Equal(Path.Combine(_folder, "glossary.ttb"), output);
        using var tb = TtbTermbase.Open(output, readOnly: true);
        Assert.Equal("Printing", tb.Name);
        Assert.Equal(3, tb.Indexes.Count);
        var ink = tb.GetEntry(tb.EntryIds()[0])!;
        Assert.Equal("A container of ink.", ink.Fields.Single(f => f.Type == "Definition").Value);
        Assert.Equal(["ink cartridge", "ink tank"], ink.Languages.First().Terms.Select(t => t.Text));
        Assert.Empty(Directory.GetFiles(Work));
    }

    [Theory]
    [InlineData(ConvertFormat.MultiTermXml)]
    [InlineData(ConvertFormat.Excel)]
    [InlineData(ConvertFormat.Csv)]
    [InlineData(ConvertFormat.Txt)]
    [InlineData(ConvertFormat.Tbx3Basic)]
    [InlineData(ConvertFormat.Tbx2)]
    [InlineData(ConvertFormat.Tbx2002)]
    [InlineData(ConvertFormat.Tmx)]
    public void Each_format_converts_back_to_the_same_terms(ConvertFormat format)
    {
        var first = Converter.Convert(Csv(), new ConvertOptions { Format = format }, Work, cancel: Cancel);
        Assert.Null(first.Error);
        Assert.Equal(3, first.Written);
        var output = Assert.Single(first.Outputs);
        Assert.Equal(Converter.Extension(format), Path.GetExtension(output));

        var back = Converter.Convert(output, new ConvertOptions { Format = ConvertFormat.Ttb, OutputFolder = Path.Combine(_folder, "back") }, Work, cancel: Cancel);
        Assert.Null(back.Error);
        var entries = Entries(Assert.Single(back.Outputs));
        Assert.Equal(3, entries.Count);
        // TMX holds each language's first term; the others all of them.
        var firstTerms = format == ConvertFormat.Tmx ? new[] { "ink cartridge" } : ["ink cartridge", "ink tank"];
        Assert.Equal(firstTerms, entries[0].Languages.First().Terms.Select(t => t.Text));
        Assert.Equal(["Tintenpatrone", "Papierfach", "Netzkabel"], entries.Select(e => e.Languages.ElementAt(1).Terms.First().Text));
    }

    [Fact]
    public void Forced_bilingual_output_writes_a_file_per_pair_with_first_terms()
    {
        var result = Converter.Convert(Csv(), new ConvertOptions { Format = ConvertFormat.Ttb, Bilingual = true, Source = "en", Target = "*" }, Work, cancel: Cancel);
        Assert.Null(result.Error);
        Assert.Equal(["glossary_en_de.ttb", "glossary_en_fr.ttb"], result.Outputs.Select(Path.GetFileName));
        var german = Entries(result.Outputs[0]);
        Assert.Equal(3, german.Count);
        Assert.All(german, e => Assert.Equal(2, e.Languages.Count()));
        Assert.All(german, e => Assert.Single(e.Languages.First().Terms));
        // The power cable has no French: left out of that pair.
        Assert.Equal(2, Entries(result.Outputs[1]).Count);

        var one = Converter.Convert(Csv("one.csv"), new ConvertOptions { Format = ConvertFormat.Utx, Source = "English", Target = "fr" }, Work, cancel: Cancel);
        Assert.Equal("one_en_fr.utx", Path.GetFileName(Assert.Single(one.Outputs)));

        var none = Converter.Convert(Csv("none.csv"), new ConvertOptions { Format = ConvertFormat.Ttb, Bilingual = true, Source = "en", Target = "ja" }, Work, cancel: Cancel);
        Assert.Equal(TermbaseError.ConvertNoLanguage, Assert.IsType<TermbaseException>(none.Error).Error);
    }

    [Fact]
    public void Existing_outputs_are_replaced_numbered_or_skipped_and_an_input_is_never_overwritten()
    {
        var csv = Csv();
        Converter.Convert(csv, new ConvertOptions { Format = ConvertFormat.Tmx }, Work, cancel: Cancel);
        var numbered = Converter.Convert(csv, new ConvertOptions { Format = ConvertFormat.Tmx, Existing = ExistingFiles.Number }, Work, cancel: Cancel);
        Assert.Equal("glossary (2).tmx", Path.GetFileName(Assert.Single(numbered.Outputs)));
        var skipped = Converter.Convert(csv, new ConvertOptions { Format = ConvertFormat.Tmx, Existing = ExistingFiles.Skip }, Work, cancel: Cancel);
        Assert.Empty(skipped.Outputs);
        Assert.Equal("glossary.tmx", Path.GetFileName(Assert.Single(skipped.Skipped)));

        var same = Converter.Convert(csv, new ConvertOptions { Format = ConvertFormat.Csv }, Work, cancel: Cancel);
        Assert.Equal("glossary.output.csv", Path.GetFileName(Assert.Single(same.Outputs)));
    }

    [Fact]
    public void A_folder_of_files_converts_with_a_count_for_each()
    {
        var input = Path.Combine(_folder, "in");
        Directory.CreateDirectory(Path.Combine(input, "sub"));
        File.Move(Csv(), Path.Combine(input, "a.csv"));
        File.Move(Csv("b.csv"), Path.Combine(input, "sub", "b.csv"));
        File.WriteAllText(Path.Combine(input, "notes.docx"), "not a glossary");
        File.WriteAllText(Path.Combine(input, "broken.tbx"), "<mtf/>");

        var files = Converter.FilesIn(input);
        Assert.Equal(["a.csv", "broken.tbx", "b.csv"], files.Select(Path.GetFileName));
        var output = Path.Combine(_folder, "out");
        var results = files.Select(f => Converter.Convert(f, new ConvertOptions { Format = ConvertFormat.Tbx3Basic, OutputFolder = output }, Work, cancel: Cancel)).ToList();
        Assert.Equal(TermbaseError.ImportWrongFormat, Assert.IsType<TermbaseException>(results[1].Error).Error);
        Assert.All(new[] { results[0], results[2] }, r => Assert.Equal(3, r.Written));
        Assert.Equal(["a.tbx", "b.tbx"], Directory.GetFiles(output).Select(Path.GetFileName).Order());
    }

    [Fact]
    public void A_termbase_converts_as_it_is()
    {
        var made = Converter.Convert(Csv(), new ConvertOptions { Format = ConvertFormat.Ttb }, Work, cancel: Cancel);
        var tbx = Converter.Convert(made.Outputs[0], new ConvertOptions { Format = ConvertFormat.Tbx3Basic }, Work, cancel: Cancel);
        Assert.Null(tbx.Error);
        Assert.Equal((3, 3), (tbx.Read, tbx.Written));
        Assert.Contains("Tintenpatrone", File.ReadAllText(tbx.Outputs[0]));
        // The input termbase is left as it was, without SQLite's side files.
        Assert.False(File.Exists(made.Outputs[0] + "-wal"));
        Assert.False(File.Exists(made.Outputs[0] + "-shm"));
    }
}
