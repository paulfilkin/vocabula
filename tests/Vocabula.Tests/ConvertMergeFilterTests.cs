using System.Text;
using Microsoft.Data.Sqlite;
using Vocabula.Terminology.Exchange;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Storage;

namespace Vocabula.Tests;

/// <summary>
/// The Convert workspace's content filter and merging (#57): the filter's syntax, operators, paths and mistakes;
/// files merged as they are, by a shared term, by a field value, with regional varieties as one, and into a master
/// termbase; and the filter in a conversion.
/// </summary>
public sealed class ConvertMergeFilterTests : IDisposable
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "VocabulaTests", Guid.NewGuid().ToString("N"));
    private string Work => Path.Combine(_folder, "work");

    public ConvertMergeFilterTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    /// <summary>An entry: English and German terms, a Status entry field, a Note on the English term, and history.</summary>
    private static Entry E(string english, string german, string status = "", string note = "", string user = "ann", int year = 2025)
    {
        var e = Entry.New();
        if (status.Length > 0) e.AddField("Status", status);
        var en = e.AddLanguage("English", "EN-GB").AddTerm(english);
        if (note.Length > 0) en.AddField("Note", note);
        if (german.Length > 0) e.AddLanguage("German", "DE-DE").AddTerm(german);
        e.AddTransaction("origination", user, new DateTime(year, 3, 1));
        return e;
    }

    private static bool Passes(string filter, Entry e) => ContentFilter.Parse(filter).Matches(e);

    [Fact]
    public void Conditions_match_whole_values_by_path()
    {
        var ink = E("ink cartridge", "Tintenpatrone", "Approved", "Say cartridge.");
        Assert.True(Passes("Status = approved", ink));
        Assert.False(Passes("Status == approved", ink));
        Assert.True(Passes("Status == Approved", ink));
        Assert.False(Passes("Status = Appr", ink));
        Assert.True(Passes("Status = Appr.*", ink));
        Assert.True(Passes("English.Term = \"ink cartridge\"", ink));
        Assert.True(Passes("en.Term = ink.*", ink));
        Assert.True(Passes("de-DE.Term = Tinten.*", ink));
        Assert.True(Passes("English.Term.Note = *any*", ink));
        Assert.True(Passes("German.Term.Note = *none*", ink));
        Assert.True(Passes("Status != Forbidden", ink));
        Assert.False(Passes("Status !== Approved", ink));
        Assert.True(Passes("French.Term = *none*", ink));
        Assert.True(Passes("CreatedBy = ann", ink));
        Assert.True(Passes("CreationDate < 2026-01-01", ink));
        Assert.False(Passes("CreationDate > 2026-01-01", ink));
    }

    [Fact]
    public void NOT_binds_before_AND_before_OR_and_brackets_change_that()
    {
        var ink = E("ink cartridge", "Tintenpatrone", "Approved");
        // OR of (false) and (true): passes.
        Assert.True(Passes("Status = Forbidden AND German.Term = *none* OR English.Term = ink.*", ink));
        // With brackets: false AND (…): fails.
        Assert.False(Passes("Status = Forbidden AND (German.Term = *none* OR English.Term = ink.*)", ink));
        Assert.True(Passes("NOT Status = Forbidden AND NOT German.Term = *none*", ink));
        Assert.False(Passes("NOT (Status = Approved OR Status = Forbidden)", ink));
        Assert.True(Passes("not status = forbidden and english.term = *any*", ink));
    }

    [Theory]
    [InlineData("", 1)]
    [InlineData("Status Approved", 8)]
    [InlineData("Status = ", 10)]
    [InlineData("Status = [", 10)]
    [InlineData("(Status = Approved", 19)]
    [InlineData("Status = Approved AND", 22)]
    [InlineData("a.b.c.d = x", 8)]
    public void A_mistake_says_where(string filter, int place)
    {
        var error = Assert.Throws<TermbaseException>(() => ContentFilter.Parse(filter));
        Assert.Equal(TermbaseError.ConvertFilterInvalid, error.Error);
        Assert.Equal(place.ToString(System.Globalization.CultureInfo.InvariantCulture), error.Values[0]);
        Assert.NotNull(ContentFilter.Check(filter));
        Assert.Null(ContentFilter.Check("Status = Approved"));
    }

    [Fact]
    public void A_read_only_termbase_converts_and_leaves_nothing_behind()
    {
        var ttb = Converter.Convert(Csv("locked.csv", "1,printer,Drucker", "2,toner,Toner"), new ConvertOptions { Format = ConvertFormat.Ttb }, Work, cancel: Cancel).Outputs[0];
        File.SetAttributes(ttb, FileAttributes.ReadOnly);
        try
        {
            var result = Converter.Convert(ttb, new ConvertOptions { Format = ConvertFormat.Excel }, Work, cancel: Cancel);
            Assert.Null(result.Error);
            Assert.True(File.Exists(Assert.Single(result.Outputs)));
            Assert.Equal(2, result.Written);

            var merged = Converter.Merge([ttb], new ConvertOptions { Format = ConvertFormat.Csv, OutputFolder = Path.Combine(_folder, "m") }, new MergeOptions(), Work, cancel: Cancel);
            Assert.Null(merged.Total.Error);

            Assert.True(File.GetAttributes(ttb).HasFlag(FileAttributes.ReadOnly));
            Assert.Empty(Directory.EnumerateFiles(Work));
        }
        finally
        {
            File.SetAttributes(ttb, FileAttributes.Normal);
        }
    }

    private string Csv(string name, params string[] rows)
    {
        var path = Path.Combine(_folder, name);
        File.WriteAllText(path, string.Join("\r\n", rows.Prepend("Ref,English,German")), new UTF8Encoding(true));
        return path;
    }

    private static List<Entry> Entries(string ttb)
    {
        using var tb = TtbTermbase.Open(ttb, readOnly: true);
        return tb.EntryIds().Select(id => tb.GetEntry(id)!).ToList();
    }

    [Fact]
    public void Files_merge_as_they_are_by_a_shared_term_or_by_a_field()
    {
        var a = Csv("a.csv", "1,ink cartridge,Tintenpatrone", "2,paper tray,Papierfach");
        var b = Csv("b.csv", "1,Ink Cartridge|ink tank,Druckerpatrone", "3,power cable,Netzkabel");
        var ttb = new ConvertOptions { Format = ConvertFormat.Ttb };

        var appended = Converter.Merge([a, b], ttb, new MergeOptions(), Work, cancel: Cancel);
        Assert.Null(appended.Total.Error);
        Assert.Equal("a_merged.ttb", Path.GetFileName(Assert.Single(appended.Total.Outputs)));
        Assert.Equal((4, 4, 0), (appended.Total.Read, appended.Total.Written, appended.Total.Combined));
        Assert.Equal([2, 2], appended.Files.Select(f => f.Read));

        var byTerm = Converter.Merge([a, b], ttb with { Existing = ExistingFiles.Replace }, new MergeOptions { Mode = MergeMode.Term, Language = "en" }, Work, cancel: Cancel);
        Assert.Equal((3, 1), (byTerm.Total.Written, byTerm.Total.Combined));
        var ink = Entries(byTerm.Total.Outputs[0]).First();
        Assert.Equal(["ink cartridge", "ink tank"], ink.Languages.First().Terms.Select(t => t.Text).Where(t => t != "Ink Cartridge"));
        Assert.Equal(["Tintenpatrone", "Druckerpatrone"], ink.Languages.ElementAt(1).Terms.Select(t => t.Text));

        var byField = Converter.Merge([a, b], ttb with { Existing = ExistingFiles.Replace }, new MergeOptions { Mode = MergeMode.Field, Field = "Ref" }, Work, cancel: Cancel);
        Assert.Equal((3, 1), (byField.Total.Written, byField.Total.Combined));
    }

    [Fact]
    public void Regional_varieties_become_one_language()
    {
        var gb = Path.Combine(_folder, "gb.csv");
        File.WriteAllText(gb, "en-GB,de-DE\r\ncolour,Farbe\r\n", new UTF8Encoding(true));
        var us = Path.Combine(_folder, "us.csv");
        File.WriteAllText(us, "en-US,de-AT\r\ncolor,Farbe\r\n", new UTF8Encoding(true));
        var result = Converter.Merge([gb, us], new ConvertOptions { Format = ConvertFormat.Ttb },
            new MergeOptions { Mode = MergeMode.Term, Language = "German", SubLanguages = true }, Work, cancel: Cancel);
        Assert.Null(result.Total.Error);
        var entry = Assert.Single(Entries(result.Total.Outputs[0]));
        Assert.Equal(["English", "German"], entry.Languages.Select(l => l.IndexName));
        Assert.Equal(["colour", "color"], entry.Language("English")!.Terms.Select(t => t.Text));
    }

    [Fact]
    public void Entries_go_into_a_master_termbase_matched_by_term()
    {
        var master = Converter.Convert(Csv("master.csv", "1,ink cartridge,Tintenpatrone"), new ConvertOptions { Format = ConvertFormat.Ttb }, Work, cancel: Cancel).Outputs[0];
        var more = Csv("more.csv", "9,ink cartridge,Druckerpatrone", "8,paper tray,Papierfach");
        var result = Converter.Merge([more], new ConvertOptions(), new MergeOptions { Mode = MergeMode.Term, Language = "English", Master = master }, Work, cancel: Cancel);
        Assert.Null(result.Total.Error);
        Assert.Equal([master], result.Total.Outputs);
        Assert.Equal((2, 1), (result.Total.Written, result.Total.Combined));
        var entries = Entries(master);
        Assert.Equal(2, entries.Count);
        Assert.Equal(["Tintenpatrone", "Druckerpatrone"], entries[0].Language("German")!.Terms.Select(t => t.Text));
    }

    [Fact]
    public void A_filter_leaves_entries_out_of_a_conversion_and_a_merge()
    {
        var a = Csv("a.csv", "1,ink cartridge,Tintenpatrone", "2,paper tray,", "3,power cable,Netzkabel");
        var filter = ContentFilter.Parse("German.Term = *any* AND NOT English.Term = power.*");
        var converted = Converter.Convert(a, new ConvertOptions { Format = ConvertFormat.Ttb, Filter = filter }, Work, cancel: Cancel);
        Assert.Equal((3, 2, 1), (converted.Read, converted.Filtered, converted.Written));
        Assert.Equal("ink cartridge", Assert.Single(Entries(converted.Outputs[0])).Languages.First().Terms.Single().Text);

        // A termbase converted with the filter: its copy loses the entries, the termbase itself keeps them.
        var again = Converter.Convert(converted.Outputs[0], new ConvertOptions { Format = ConvertFormat.Tmx, Filter = ContentFilter.Parse("English.Term = paper.*") }, Work, cancel: Cancel);
        Assert.Equal((1, 1, 0), (again.Read, again.Filtered, again.Written));
        Assert.Single(Entries(converted.Outputs[0]));

        var merged = Converter.Merge([a], new ConvertOptions { Format = ConvertFormat.Ttb, Filter = filter, OutputFolder = Path.Combine(_folder, "m") }, new MergeOptions(), Work, cancel: Cancel);
        Assert.Equal((2, 1), (merged.Total.Filtered, merged.Total.Written));
    }
}
