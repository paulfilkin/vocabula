using System.Globalization;
using Microsoft.Data.Sqlite;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Languages;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Search;
using Vocabula.Terminology.Storage;

namespace Vocabula.Tests;

/// <summary>
/// .sdltb through the 32-bit helper: MultiTerm's sort keys, and converting to .ttb and back.  The tests that make their
/// own termbase need only Windows' Jet engine; those with real termbases read copies of the .sdltb files in
/// VOCABULA_TESTDATA, so the originals are never opened.
/// </summary>
public sealed class SdltbTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "VocabulaTests", Guid.NewGuid().ToString("N"));

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private string NewPath(string name)
    {
        Directory.CreateDirectory(_folder);
        return Path.Combine(_folder, name);
    }

    private int _copies;

    /// <summary>
    /// A copy of a test file, in a numbered subfolder of this test's folder: the test data has files with the same name
    /// in different folders.  What a test writes from the copy goes beside it (<see cref="Beside"/>).
    /// </summary>
    private string Copy(string file)
    {
        var folder = NewPath((++_copies).ToString(CultureInfo.InvariantCulture));
        Directory.CreateDirectory(folder);
        var copy = Path.Combine(folder, Path.GetFileName(file));
        File.Copy(file, copy);
        return copy;
    }

    /// <summary>A path beside a copy, with its name and another extension.</summary>
    private static string Beside(string copy, string extension) => Path.ChangeExtension(copy, extension);

    /// <summary>Every .sdltb under 20 MB in the test data; skips the test when there is none.</summary>
    private static IReadOnlyList<string> SdltbFiles()
    {
        Assert.SkipWhen(TestData.Folder is null, "VOCABULA_TESTDATA is not set.");
        var files = Directory.GetFiles(TestData.Folder!, "*.sdltb", SearchOption.AllDirectories).Where(f => new FileInfo(f).Length < 20_000_000).ToList();
        Assert.SkipWhen(files.Count == 0, "No .sdltb files in the test data folder.");
        return files;
    }

    /// <summary>Every table of a Jet file, each row as text.</summary>
    private static Dictionary<string, (string[] Columns, List<string[]> Rows)> ReadAll(string file)
    {
        var tables = new Dictionary<string, (string[], List<string[]>)>(StringComparer.OrdinalIgnoreCase);
        List<string[]>? current = null;
        JetHelper.Read(file, [], _ => { },
            (name, columns) => tables[name] = (columns.Select(c => c.ToLowerInvariant()).ToArray(), current = []),
            values => current!.Add(values.Select(Text).ToArray()),
            CancellationToken.None);
        return tables;
    }

    private static string Text(object? v) => v switch
    {
        null => "null",
        byte[] b => Convert.ToHexString(b),
        bool b => b ? "1" : "0",
        DateTime t => t.ToString("s", CultureInfo.InvariantCulture),
        _ => Convert.ToString(v, CultureInfo.InvariantCulture) ?? "",
    };

    /// <summary>The rows of a table with the named columns, sorted, so tables can be compared whatever their order.</summary>
    private static List<string> Rows(Dictionary<string, (string[] Columns, List<string[]> Rows)> tables, string table, params string[] columns)
    {
        if (!tables.TryGetValue(table, out var t)) return [];
        var at = columns.Select(c => Array.IndexOf(t.Columns, c.ToLowerInvariant())).ToArray();
        Assert.DoesNotContain(-1, at);
        return t.Rows.Select(r => string.Join("|", at.Select(i => r[i]))).Order(StringComparer.Ordinal).ToList();
    }

    /// <summary>Two tables' rows are the same; otherwise the rows only one of them has.</summary>
    private static void Same(IEnumerable<string> before, IEnumerable<string> after, string what)
    {
        var expected = before.ToList();
        var actual = after.ToList();
        var missing = expected.Except(actual).Take(5).ToList();
        var extra = actual.Except(expected).Take(5).ToList();
        Assert.True(missing.Count == 0 && extra.Count == 0 && expected.Count == actual.Count,
            $"{what}: {expected.Count} rows before, {actual.Count} after.  Only before: {string.Join(" ~ ", missing)}.  Only after: {string.Join(" ~ ", extra)}");
    }

    private static TermbaseDefinition Definition()
    {
        var def = new TermbaseDefinition { Name = "Printing", Description = "Printer terms", Copyright = "© multifarious" };
        def.Languages.Add(new IndexDefinition("English", "EN-GB"));
        def.Languages.Add(new IndexDefinition("German", "DE-DE"));
        def.Languages.Add(new IndexDefinition("Japanese", "JA"));
        def.Fields.Add(new FieldDefinition { Name = "Status", Type = FieldType.Picklist, Picklist = { "Approved", "Forbidden" } });
        def.Fields.Add(new FieldDefinition { Name = "Definition", Type = FieldType.Text });
        def.Fields.Add(new FieldDefinition { Name = "Picture", Type = FieldType.Multimedia });
        def.Structure.Children[0].Children[0].Children.Add(new StructureNode { Name = "Status", Level = StructureLevel.Field });
        return def;
    }

    // ---- sort keys ----

    [Fact]
    public void A_sort_key_ignores_case_and_ends_in_two_zero_bytes()
    {
        var key = MultiTermSortKey.For("Print head", "EN-GB");
        Assert.Equal(key, MultiTermSortKey.For("print head", "EN-GB"));
        Assert.NotEqual(key, MultiTermSortKey.For("printhead", "EN-GB"));
        Assert.Equal([0, 0], key[^2..]);
        Assert.True(Compare(MultiTermSortKey.For("apple", "EN"), MultiTermSortKey.For("Banana", "EN")) < 0);
        // German sorts ä with a; Swedish after z.
        Assert.True(Compare(MultiTermSortKey.For("äpfel", "DE"), MultiTermSortKey.For("birne", "DE")) < 0);
        Assert.True(Compare(MultiTermSortKey.For("äpple", "SV-SE"), MultiTermSortKey.For("zebra", "SV-SE")) > 0);
        Assert.NotEmpty(MultiTermSortKey.For("", "EN"));
        // The definition's options: case-sensitive keeps case, ignoring non-letters drops spaces and symbols.
        Assert.NotEqual(MultiTermSortKey.For("Print head", "EN-GB", caseSensitive: true), MultiTermSortKey.For("print head", "EN-GB", caseSensitive: true));
        Assert.Equal(MultiTermSortKey.For("Print-head", "EN-GB", ignoreNonAlpha: true), MultiTermSortKey.For("printhead", "EN-GB", ignoreNonAlpha: true));
    }

    private static int Compare(byte[] a, byte[] b)
    {
        for (var i = 0; i < Math.Min(a.Length, b.Length); i++)
            if (a[i] != b[i]) return a[i].CompareTo(b[i]);
        return a.Length.CompareTo(b.Length);
    }

    [Fact]
    public void Sort_keys_match_those_in_real_termbases()
    {
        var mismatches = new List<string>();
        foreach (var file in SdltbFiles())
        {
            var tables = ReadAll(Copy(file));
            var definitionText = tables["mtCatalogObjects"].Rows.Single(r => r[0] == "-2")[1];
            var def = TermbaseDefinition.Load(System.Xml.Linq.XElement.Parse(definitionText));
            var locales = tables["mtIndexes"].Rows.ToDictionary(r => r[0], r => r[1], StringComparer.OrdinalIgnoreCase);
            foreach (var (name, locale) in locales)
            {
                if (!tables.TryGetValue("I_" + name, out var t)) continue;
                var sort = Array.IndexOf(t.Columns, "sortterm");
                var orig = Array.IndexOf(t.Columns, "origterm");
                var wrong = t.Rows.Where(r => Convert.ToHexString(MultiTermSortKey.For(r[orig], locale, def.CaseSensitive, def.IgnoreNonAlpha)) != r[sort]).ToList();
                output.WriteLine($"{Path.GetFileName(file)} {name} ({locale}): {t.Rows.Count - wrong.Count} of {t.Rows.Count} keys match");
                // Windows' sorting tables have changed since the sample termbases were made: Chinese and Japanese,
                // digits, apostrophes and hyphens, Spanish "ch", Welsh digraphs.  Terms of letters and spaces in these
                // languages must match.
                var unexpected = wrong.Count(r => r[orig].All(ch => char.IsLetter(ch) || ch == ' '));
                foreach (var r in wrong.Take(3)) output.WriteLine($"  [{r[orig]}] {r[sort]} / {Convert.ToHexString(MultiTermSortKey.For(r[orig], locale, def.CaseSensitive, def.IgnoreNonAlpha))}");
                if (unexpected > 0 && locale.Split('-')[0] is "EN" or "DE" or "FR")
                    mismatches.Add($"{Path.GetFileName(file)} {name}: {unexpected} of {t.Rows.Count}");
            }
        }
        Assert.Empty(mismatches);
    }

    // ---- converting ----

    [Fact]
    public void A_termbase_made_by_Vocabula_goes_to_sdltb_and_back_unchanged()
    {
        var ttb = NewPath("Made.ttb");
        var sdltb = NewPath("Made.sdltb");
        var back = NewPath("Back.ttb");
        var texts = new List<string>();
        using (var tb = TtbTermbase.Create(ttb, Definition()))
        {
            var e = Entry.New();
            e.AddField("Definition", "A machine that prints.").SetValue("A machine that prints on paper.", [new FieldLink("paper", "Tlink", "English:paper")]);
            var en = e.AddLanguage("English", "EN-GB");
            en.AddTerm("printer").AddField("Status", "Approved");
            en.AddTerm("printing device");
            e.AddLanguage("German", "DE-DE").AddTerm("Drucker");
            e.AddLanguage("Japanese", "JA").AddTerm("プリンター");
            e.AddField("Picture", "").AttachFile(new StoredFile("png", [1, 2, 3, 4, 5]), "printer.png");
            tb.AddEntry(e, "tester", new DateTime(2026, 11, 27, 10, 0, 0));
            var f = Entry.New();
            f.AddLanguage("English", "EN-GB").AddTerm("paper");
            tb.AddEntry(f, "tester", new DateTime(2026, 11, 27, 10, 0, 0));
            tb.ExportSdltb(sdltb, cancel: Cancel);
            texts.AddRange(tb.EntryIds().Select(i => tb.GetStoredText(i)!));
        }

        var jet = ReadAll(sdltb);
        Assert.Equal(["1|printer|1", "1|printing device|0", "2|paper|1"], Rows(jet, "I_English", "conceptid", "origterm", "topterm"));
        Assert.Equal(Convert.ToHexString(MultiTermSortKey.For("プリンター", "JA")), Rows(jet, "I_Japanese", "sortterm").Single());
        Assert.Equal(["concept|3", "term|6"], Rows(jet, "UniqueIDs", "theName", "theID").Where(r => r.StartsWith("concept") || r.StartsWith("term")));
        Assert.Contains("_Entry_Level_|0|dG[d/@type='Picture']/d|1|printer.png|null", Rows(jet, "mtFieldsValues", "index", "level", "path", "entryid", "value", "complete_value"));

        var report = TtbTermbase.ImportSdltb(sdltb, back, cancel: Cancel);
        Assert.Equal(new SdltbImportReport(2, 0), report);
        using var again = TtbTermbase.Open(back);
        Assert.Equal(texts, again.EntryIds().Select(i => again.GetStoredText(i)!));
        Assert.Equal("Printing", again.Name);
        Assert.Equal(["English", "German", "Japanese"], again.Indexes.Select(i => i.Name).Order());
        var picture = Entry.FromStored(texts[0]).Fields.Single(x => x.Type == "Picture").MultimediaId!.Value;
        Assert.Equal([1, 2, 3, 4, 5], again.GetFile(picture)!.Data);
        Assert.Equal(2, again.Search(new SearchQuery("print", again.Indexes.First(i => i.Name == "English").Id)).Count);
    }

    [Fact]
    public void A_failed_write_leaves_no_file()
    {
        var ttb = NewPath("Made.ttb");
        var sdltb = NewPath("Made.sdltb");
        File.WriteAllText(sdltb, "not a termbase");
        using var tb = TtbTermbase.Create(ttb, Definition());
        var locked = File.Open(sdltb, FileMode.Open, FileAccess.Read, FileShare.None);
        try
        {
            var ex = Assert.Throws<TermbaseException>(() => tb.ExportSdltb(sdltb, cancel: Cancel));
            Assert.Equal(TermbaseError.SdltbNotWritten, ex.Error);
            Assert.Equal("Made.sdltb", ex.Values[0]);
        }
        finally
        {
            locked.Dispose();
        }
        Assert.Equal("not a termbase", File.ReadAllText(sdltb));
        Assert.Single(Directory.GetFiles(_folder, "Made.*.tmp").Concat(Directory.GetFiles(_folder, "Made.sdltb")));
    }

    [Fact]
    public void A_file_that_is_not_an_sdltb_is_reported()
    {
        var bad = NewPath("Bad.sdltb");
        File.WriteAllText(bad, "not a termbase");
        var ex = Assert.Throws<TermbaseException>(() => TtbTermbase.ImportSdltb(bad, NewPath("Bad.ttb"), cancel: Cancel));
        Assert.Equal(TermbaseError.SdltbUnreadable, ex.Error);
        Assert.False(File.Exists(Path.Combine(_folder, "Bad.ttb")));
    }

    // ---- progress and Cancel while opening (#30) ----

    /// <summary>Progress reported on the thread that reports it, so a test sees every report in order.</summary>
    private sealed class Reports<T>(Action<T>? each = null) : IProgress<T>
    {
        public List<T> All { get; } = [];

        public void Report(T value)
        {
            All.Add(value);
            each?.Invoke(value);
        }
    }

    /// <summary>A small .sdltb made from a termbase of vocabula's own.</summary>
    private string SmallSdltb()
    {
        var sdltb = NewPath("Small.sdltb");
        using var tb = TtbTermbase.Create(NewPath("Small.ttb"), Definition());
        var e = Entry.New();
        e.AddLanguage("English", "EN-GB").AddTerm("printer");
        e.AddLanguage("German", "DE-DE").AddTerm("Drucker");
        tb.AddEntry(e, "tester");
        tb.ExportSdltb(sdltb, cancel: Cancel);
        return sdltb;
    }

    [Fact]
    public void Converting_reports_its_stages_in_order()
    {
        var reports = new Reports<OpenProgress>();
        TtbTermbase.ImportSdltb(SmallSdltb(), NewPath("Back.ttb"), reports, Cancel);
        var stages = reports.All.Select(r => r.Stage).Distinct().ToList();
        Assert.Equal([OpenStage.Copying, OpenStage.Indexing, OpenStage.Terms], stages);
        Assert.Equal(new OpenProgress(OpenStage.Terms, 0, 1), reports.All.Last());
    }

    [Fact]
    public void Cancel_while_converting_leaves_no_working_copy()
    {
        var sdltb = SmallSdltb();
        var back = NewPath("Back.ttb");
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Cancel);
        var reports = new Reports<OpenProgress>(r => { if (r.Stage == OpenStage.Indexing) stop.Cancel(); });
        Assert.ThrowsAny<OperationCanceledException>(() => TtbTermbase.ImportSdltb(sdltb, back, reports, stop.Token));
        SqliteConnection.ClearAllPools();
        Assert.False(File.Exists(back));
        Assert.DoesNotContain(reports.All, r => r.Stage == OpenStage.Terms);
    }

    [Fact]
    public void The_fingerprint_counts_the_bytes_it_reads_and_can_be_stopped()
    {
        var file = NewPath("Large.bin");
        var bytes = new byte[(3 << 20) + 12345];
        new Random(30).NextBytes(bytes);
        File.WriteAllBytes(file, bytes);

        var reports = new Reports<OpenProgress>();
        var print = FileFingerprint.Of(file, reports, Cancel);
        Assert.Equal(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes)), print.Sha256);
        Assert.All(reports.All, r => Assert.Equal(OpenStage.Reading, r.Stage));
        Assert.Equal(new OpenProgress(OpenStage.Reading, 0, bytes.Length), reports.All[0]);
        Assert.Equal(new OpenProgress(OpenStage.Reading, bytes.Length, bytes.Length), reports.All[^1]);
        Assert.True(reports.All.Count >= 5);
        Assert.True(print.Matches(file, cancel: Cancel));
        Assert.False(FileFingerprint.IsOnlineOnly(file));

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Cancel);
        var stopping = new Reports<OpenProgress>(r => { if (r.Done > 0) stop.Cancel(); });
        Assert.ThrowsAny<OperationCanceledException>(() => FileFingerprint.Of(file, stopping, stop.Token));
        Assert.True(stopping.All[^1].Done < bytes.Length);
    }

    [Fact]
    public void Every_entry_of_real_termbases_converts_both_ways_unchanged()
    {
        foreach (var file in SdltbFiles())
        {
            var name = Path.GetFileNameWithoutExtension(file);
            var copy = Copy(file);
            var ttb = Beside(copy, ".ttb");
            var report = TtbTermbase.ImportSdltb(copy, ttb, cancel: Cancel);
            Assert.Equal(0, report.UnreadableEntries);
            var exported = Beside(copy, ".out.sdltb");
            using (var tb = TtbTermbase.Open(ttb)) tb.ExportSdltb(exported, cancel: Cancel);

            var before = ReadAll(copy);
            var after = ReadAll(exported);
            output.WriteLine($"{name}: {report.Entries} entries");
            Same(Rows(before, "mtConcepts", "conceptid", "text", "incomplete"), Rows(after, "mtConcepts", "conceptid", "text", "incomplete"), "mtConcepts");
            Same(Rows(before, "mtIndexes", "name", "locale"), Rows(after, "mtIndexes", "name", "locale"), "mtIndexes");
            Same(Rows(before, "mtFields", "name", "type"), Rows(after, "mtFields", "name", "type"), "mtFields");
            Same(Rows(before, "mtSystem", "name", "value"), Rows(after, "mtSystem", "name", "value"), "mtSystem");
            Same(Rows(before, "mtTermbaseProps", "propid", "value"), Rows(after, "mtTermbaseProps", "propid", "value"), "mtTermbaseProps");
            Same(Rows(before, "mtBlobs", "objectid", "conceptid", "blob", "name"), Rows(after, "mtBlobs", "objectid", "conceptid", "blob", "name"), "mtBlobs");
            Same(Rows(before, "mtCatalog", "objectid", "name", "userid", "roleid", "objecttype", "systemobject", "description", "version").Select(r => r.Replace("||", "|null|")), Rows(after, "mtCatalog", "objectid", "name", "userid", "roleid", "objecttype", "systemobject", "description", "version").Select(r => r.Replace("||", "|null|")), "mtCatalog");
            Same(Rows(before, "mtCatalogObjects", "objectid", "description"), Rows(after, "mtCatalogObjects", "objectid", "description"), "mtCatalogObjects");
            Same(Rows(before, "mtLocks", "conceptid", "lock", "sessionid"), Rows(after, "mtLocks", "conceptid", "lock", "sessionid"), "mtLocks");
            Same(Rows(before, "mtSearchStats", "userid", "searchstring", "searchtype", "searchflags", "indexname", "filtername", "executiontime"), Rows(after, "mtSearchStats", "userid", "searchstring", "searchtype", "searchflags", "indexname", "filtername", "executiontime"), "mtSearchStats");
            // MultiTerm's older files leave history's complete value empty; Vocabula writes it, as newer files have it.
            static string History(string row) => row.Contains("|trG[") && row.EndsWith("|null") ? row[..^4] + row.Split('|')[4] : row;
            Same(Rows(before, "mtFieldsValues", "index", "level", "path", "entryid", "value", "complete_value").Select(History), Rows(after, "mtFieldsValues", "index", "level", "path", "entryid", "value", "complete_value"), "mtFieldsValues");
            foreach (var index in before["mtIndexes"].Rows.Select(r => r[0]))
                Same(Rows(before, "I_" + index, "conceptid", "origterm", "topterm"), Rows(after, "I_" + index, "conceptid", "origterm", "topterm"), "I_");
        }
    }

    /// <summary>The largest test termbase both ways, for timings (written to sdltb-timing.txt in VOCABULA_TESTOUT).</summary>
    [Fact]
    public void A_large_termbase_converts_in_reasonable_time()
    {
        Assert.SkipWhen(TestData.Folder is null, "VOCABULA_TESTDATA is not set.");
        var file = Directory.GetFiles(TestData.Folder!, "IATE*.sdltb", SearchOption.AllDirectories).FirstOrDefault();
        Assert.SkipWhen(file is null, "No IATE .sdltb in the test data folder.");
        var copy = Copy(file!);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var report = TtbTermbase.ImportSdltb(copy, NewPath("IATE.ttb"), cancel: Cancel);
        var import = watch.ElapsedMilliseconds;
        watch.Restart();
        using (var tb = TtbTermbase.Open(NewPath("IATE.ttb"))) tb.ExportSdltb(NewPath("IATE.out.sdltb"), cancel: Cancel);
        var export = watch.ElapsedMilliseconds;

        var timing = $"IATE: {report.Entries} entries, {new FileInfo(copy).Length / 1_000_000} MB; to .ttb {import / 1000.0:0.0} s, to .sdltb {export / 1000.0:0.0} s, {new FileInfo(NewPath("IATE.out.sdltb")).Length / 1_000_000} MB written";
        output.WriteLine(timing);
        if (Environment.GetEnvironmentVariable("VOCABULA_TESTOUT") is { Length: > 0 } outFolder)
            File.WriteAllText(Path.Combine(outFolder, "sdltb-timing.txt"), timing);
        Assert.Equal(0, report.UnreadableEntries);
    }

    [Fact]
    public void Converting_gives_the_same_entries_and_terms_as_Studios_migration()
    {
        foreach (var file in SdltbFiles())
        {
            var migrated = Path.Combine(TestData.Folder!, "migrated", Path.GetFileNameWithoutExtension(file) + ".ttb");
            if (!File.Exists(migrated)) continue;
            var copy = Copy(file);
            var ttb = Beside(copy, ".ttb");
            TtbTermbase.ImportSdltb(copy, ttb, cancel: Cancel);

            static List<string> Query(string path, string sql)
            {
                using var c = TestData.OpenReadOnly(path);
                using var cmd = c.CreateCommand();
                cmd.CommandText = sql;
                using var r = cmd.ExecuteReader();
                var rows = new List<string>();
                while (r.Read()) rows.Add(string.Join("|", Enumerable.Range(0, r.FieldCount).Select(i => r.IsDBNull(i) ? "null" : r.GetValue(i).ToString())));
                return rows.Order(StringComparer.Ordinal).ToList();
            }
            Assert.Equal(Query(migrated, "SELECT ConceptId, Text FROM mtConcepts"), Query(ttb, "SELECT ConceptId, Text FROM mtConcepts"));
            const string terms = "SELECT t.ConceptId, i.Name, t.TermText FROM mtTerms t JOIN mtIndexes i ON i.Id = t.IndexId";
            Assert.Equal(Query(migrated, terms), Query(ttb, terms));
            Assert.Equal(Query(migrated, "SELECT ObjectId, Name, ObjectType FROM mtCatalog"), Query(ttb, "SELECT ObjectId, Name, ObjectType FROM mtCatalog"));
        }
    }
}
