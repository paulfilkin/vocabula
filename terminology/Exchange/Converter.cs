using System.Globalization;
using System.Xml.Linq;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Storage;

namespace Vocabula.Terminology.Exchange;

/// <summary>The formats the Convert workspace writes (#19).</summary>
public enum ConvertFormat
{
    Ttb,
    Sdltb,
    MultiTermXml,
    Excel,
    Csv,
    Txt,
    Tbx3Basic,
    Tbx3Min,
    Tbx3Core,
    Tbx2Basic,
    Tbx2,
    Tbx2002,
    Utx,
    Tmx,
}

/// <summary>What to do with an output file that is already there.</summary>
public enum ExistingFiles
{
    Replace,
    /// <summary>A new name: <c>name (2).ext</c>, <c>name (3).ext</c>…</summary>
    Number,
    Skip,
}

/// <summary>A conversion's choices (#19).</summary>
public sealed record ConvertOptions
{
    public ConvertFormat Format { get; init; } = ConvertFormat.Excel;

    /// <summary>The folder outputs go in; null for beside each input.</summary>
    public string? OutputFolder { get; init; }

    public ExistingFiles Existing { get; init; } = ExistingFiles.Replace;

    /// <summary>
    /// Forced bilingual output: each entry with the first term of <see cref="Source"/> and of the target, one file per
    /// pair.  UTX is always bilingual.
    /// </summary>
    public bool Bilingual { get; init; }

    /// <summary>The source language by code or name; null or empty for the file's first language.</summary>
    public string? Source { get; init; }

    /// <summary>The target language by code or name; null, empty or <c>*</c> for each other language in turn.</summary>
    public string? Target { get; init; }

    /// <summary>The termbase's name, description and copyright on output (a .ttb, .sdltb or .xdt); empty to keep the input's.</summary>
    public string Name { get; init; } = "";
    public string Description { get; init; } = "";
    public string Copyright { get; init; } = "";

    /// <summary>The definition (.xdt) beside a MultiTerm XML output.</summary>
    public bool WriteDefinition { get; init; } = true;

    /// <summary>The user the entries are added as when they have no history of their own.</summary>
    public string User { get; init; } = "";

    /// <summary>The entries kept (#57); null keeps them all.</summary>
    public ContentFilter? Filter { get; init; }

    /// <summary>How spreadsheets (Excel, CSV, text) are written (#81).</summary>
    public SheetOptions Sheet { get; init; } = new();

    /// <summary>The field list (#83): what each language and field is, read and written by it; null or empty for as found.</summary>
    public FieldList? Fields { get; init; }

    /// <summary>
    /// Pictures in a folder beside a spreadsheet or TBX output, named in its cells or notes (#81).  MultiTerm XML always
    /// has its folder, and a termbase holds its pictures itself.
    /// </summary>
    public bool Pictures { get; init; } = true;
}

/// <summary>
/// How a conversion writes spreadsheets (#81): the entry's history in four columns, a row for each synonym, the field
/// columns grouped (Excel), Glossary Converter's tags in the headings, and what goes between synonyms and repeated values.
/// </summary>
public sealed record SheetOptions(bool History = false, bool RowPerSynonym = false, bool GroupFields = false, bool Tags = true, string Separator = "|")
{
    internal SheetWriteOptions ToWrite() => new()
    {
        History = History,
        RowPerSynonym = RowPerSynonym,
        GroupFields = GroupFields,
        Tags = Tags,
        Separator = Separator.Length > 0 ? Separator : Spreadsheet.DefaultSeparator,
    };
}

/// <summary>How merged files' entries come together (#57).</summary>
public enum MergeMode
{
    /// <summary>Every entry as it is, one file's after another's.</summary>
    Append,
    /// <summary>Entries sharing a term in <see cref="MergeOptions.Language"/> become one.</summary>
    Term,
    /// <summary>Entries with the same value of the entry field <see cref="MergeOptions.Field"/> become one.</summary>
    Field,
}

/// <summary>Merging several files into one output, or into a master termbase (#57).</summary>
public sealed record MergeOptions
{
    public MergeMode Mode { get; init; } = MergeMode.Append;

    /// <summary>The language whose terms entries are combined by, by name or code.</summary>
    public string Language { get; init; } = "";

    /// <summary>The entry field whose value entries are combined by.</summary>
    public string Field { get; init; } = "";

    /// <summary>A language's regional varieties as one (en-GB and en-US as English).</summary>
    public bool SubLanguages { get; init; }

    /// <summary>A .ttb or .sdltb the entries go into instead of a new file; null for none.</summary>
    public string? Master { get; init; }
}

/// <summary>
/// One input converted (#19): the outputs written (or skipped because they were there), the entries read, those left
/// out (no term, or not in both languages of a bilingual output), those that failed (refused by the termbase), and those
/// written; or the error that stopped it.
/// </summary>
/// <remarks>
/// <c>Filtered</c> counts the entries the content filter left out, <c>Combined</c> those merged into others (#57).
/// <c>Pictures</c> the pictures written beside an output, <c>PicturesLeftOut</c> those the format couldn't hold (or that
/// weren't wanted), and <c>FieldsLeftOut</c> the fields the format has no place for (#81).
/// </remarks>
public sealed record ConvertedFile(string Input, IReadOnlyList<string> Outputs, IReadOnlyList<string> Skipped, int Read, int LeftOut, int Failed, int Written,
    Exception? Error = null, int Filtered = 0, int Combined = 0, int Pictures = 0, int PicturesLeftOut = 0, IReadOnlyList<string>? FieldsLeftOut = null);

/// <summary>
/// Converts glossary and termbase files between the formats vocabula reads and writes (#19, TDD 9.19): each input is
/// read into a termbase (a <c>.ttb</c> as it is, an <c>.sdltb</c> through the Jet helper, a file of entries or a
/// spreadsheet into a temporary <c>.ttb</c> whose languages and fields are those the file has), and written in the
/// format chosen by the writers import and export use.  Forced bilingual output keeps the first term of two languages.
/// </summary>
public static class Converter
{
    public static string Extension(ConvertFormat format) => format switch
    {
        ConvertFormat.Ttb => ".ttb",
        ConvertFormat.Sdltb => ".sdltb",
        ConvertFormat.MultiTermXml => ".xml",
        ConvertFormat.Excel => ".xlsx",
        ConvertFormat.Csv => ".csv",
        ConvertFormat.Txt => ".txt",
        ConvertFormat.Utx => ".utx",
        ConvertFormat.Tmx => ".tmx",
        _ => ".tbx",
    };

    private static readonly HashSet<string> Inputs = new(StringComparer.OrdinalIgnoreCase)
        { ".ttb", ".sdltb", ".xml", ".mtf", ".xlsx", ".xlsm", ".csv", ".txt", ".tsv", ".tab", ".ods", ".tbx", ".utx", ".tmx" };

    /// <summary>Whether vocabula can convert a file, by its extension.</summary>
    public static bool CanRead(string path) => Inputs.Contains(Path.GetExtension(path));

    /// <summary>The files in a folder vocabula can convert, its subfolders included, in name order.</summary>
    public static IReadOnlyList<string> FilesIn(string folder) =>
        Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Where(CanRead)
            .Where(f => !f.EndsWith(".part", StringComparison.OrdinalIgnoreCase))
            .Order(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>
    /// Converts one file.  Nothing throws for the file's own faults: they come back as <see cref="ConvertedFile.Error"/>
    /// (a <see cref="TermbaseException"/> to word, or an <see cref="IOException"/>).  Stopping throws.
    /// </summary>
    /// <param name="work">A folder for the temporary termbase; emptied of it afterwards.</param>
    public static ConvertedFile Convert(string input, ConvertOptions options, string work, IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        Directory.CreateDirectory(work);
        var temp = Path.Combine(work, Guid.NewGuid().ToString("N") + ".ttb");
        int read = 0, leftOut = 0, failed = 0, filtered = 0;
        try
        {
            TtbTermbase source;
            var extension = Path.GetExtension(input).ToLowerInvariant();
            var termbaseInput = extension is ".ttb" or ".sdltb";
            if (extension == ".ttb")
            {
                // A copy, so the input is never touched, nor left with SQLite's side files.
                // Its write-ahead log too, when the termbase is open elsewhere and changes are still in it.
                CopyTermbase(input, temp);
                source = TtbTermbase.Open(temp);
            }
            else if (extension == ".sdltb")
            {
                TtbTermbase.ImportSdltb(input, temp, null, cancel);
                source = TtbTermbase.Open(temp);
            }
            else
            {
                var entries = ReadEntries(input, options, cancel);
                read = entries.Count;
                var kept = entries.Where(HasTerm).ToList();
                leftOut = read - kept.Count;
                if (options.Filter is { } filter)
                {
                    var passing = kept.Where(filter.Matches).ToList();
                    filtered = kept.Count - passing.Count;
                    kept = passing;
                }
                // The field list (#83): ignored ones left out, fields moved to their levels, languages given their codes.
                var list = options.Fields is { IsEmpty: false } l ? l : null;
                if (list is not null) foreach (var e in kept) list.Apply(e);
                // Pictures in the folder beside the file go into the fields that name them, or that the list says are Media (#81).
                var folder = Pictures.Folder(input);
                var media = new HashSet<string>(Pictures.FieldsWithFiles(kept, folder), StringComparer.Ordinal);
                if (list is not null) media.UnionWith(list.MediaFields);
                Pictures.Attach(kept, folder, media);
                var definition = DefinitionOf(kept, Path.GetFileNameWithoutExtension(input), Pictures.FieldsAttached(kept));
                list?.ApplyTypes(definition, kept);
                source = TtbTermbase.Create(temp, definition);
                failed = Add(source, kept, options.User, cancel);
            }
            // A termbase with a field list (#83): its entries, with their pictures, filtered and put through the list into a
            // new working copy whose definition is made from them, keeping the termbase's own types for fields the list
            // doesn't name, and its description and copyright.
            if (termbaseInput && options.Fields is { IsEmpty: false } map)
            {
                var original = source.Definition;
                List<Entry> entries;
                using (source) entries = source.EntryIds().Select(source.GetEntry).OfType<Entry>().Select(e => Pictures.Carry(source, e)).ToList();
                read = entries.Count;
                if (options.Filter is { } filter)
                {
                    var passing = entries.Where(filter.Matches).ToList();
                    filtered = entries.Count - passing.Count;
                    entries = passing;
                }
                foreach (var e in entries) map.Apply(e);
                var definition = DefinitionOf(entries, original.Name, Pictures.FieldsAttached(entries));
                // Languages keep the termbase's codes unless the list gives one.
                for (var i = 0; i < definition.Languages.Count; i++)
                    if (original.Index(definition.Languages[i].Name) is { } own && map.LanguageRow(own.Name)?.Language is not { Length: > 0 })
                        definition.Languages[i] = definition.Languages[i] with { Locale = own.Locale };
                definition.Description = original.Description;
                definition.Copyright = original.Copyright;
                map.ApplyTypes(definition, entries, original);
                RemoveTemp(temp);
                source = TtbTermbase.Create(temp, definition);
                failed = Add(source, entries, options.User, cancel);
            }
            using (source)
            {
                if (read == 0)
                {
                    read = source.EntryCount;
                    // A termbase's entries the filter leaves out go from its copy.
                    if (options.Filter is { } filter)
                    {
                        var drop = source.EntryIds().Where(id => source.GetEntry(id) is { } e && !filter.Matches(e)).ToList();
                        if (drop.Count > 0) source.DeleteEntries(drop, "", null, cancel);
                        filtered = drop.Count;
                    }
                }
                progress?.Report(0.5);
                var w = Write(source, input, options, work, cancel);
                progress?.Report(1);
                return new ConvertedFile(input, w.Outputs, w.Skipped, read, leftOut + w.Missing, failed, w.Written, null, filtered,
                    Pictures: w.Pictures, PicturesLeftOut: w.PicturesLeftOut, FieldsLeftOut: w.FieldsLeftOut);
            }
        }
        catch (Exception ex) when (ex is TermbaseException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return new ConvertedFile(input, [], [], read, leftOut, failed, 0, ex, filtered);
        }
        finally
        {
            RemoveTemp(temp);
        }
    }

    /// <summary>
    /// Copies a termbase to work on, with its write-ahead log when it is open elsewhere and changes are still in it.  The
    /// copy is made writable: a copy of a read-only file is read-only too, which SQLite can't write and Windows won't
    /// delete (#76).
    /// </summary>
    private static void CopyTermbase(string input, string temp)
    {
        File.Copy(input, temp);
        File.SetAttributes(temp, FileAttributes.Normal);
        if (!File.Exists(input + "-wal")) return;
        File.Copy(input + "-wal", temp + "-wal");
        File.SetAttributes(temp + "-wal", FileAttributes.Normal);
    }

    /// <summary>
    /// Removes a temporary termbase and its side files.  One that can't be removed is left to Windows' clean-up of the
    /// temporary folder; it never stops a run (#76).
    /// </summary>
    private static void RemoveTemp(string path)
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        foreach (var f in new[] { path, path + "-wal", path + "-shm" })
        {
            try
            {
                if (!File.Exists(f)) continue;
                File.SetAttributes(f, FileAttributes.Normal);
                File.Delete(f);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private static bool HasTerm(Entry e) => e.Languages.Any(l => l.Terms.Any(t => t.Text.Trim().Length > 0));

    /// <summary>The most entries of a termbase surveyed; a larger one's survey is of these (<see cref="ConvertSurvey.Partial"/>).</summary>
    public const int SurveyLimit = 20000;

    /// <summary>
    /// What the files hold, to fill the field list (#83): each file read as Convert reads it (a termbase from a copy, its
    /// first <see cref="SurveyLimit"/> entries), surveyed, and the surveys combined.  A file that can't be read is passed
    /// over; converting says why.
    /// </summary>
    public static ConvertSurvey Survey(IReadOnlyList<string> inputs, string work, CancellationToken cancel = default, ConvertOptions? options = null)
    {
        Directory.CreateDirectory(work);
        var surveys = new List<ConvertSurvey>();
        foreach (var input in inputs)
        {
            cancel.ThrowIfCancellationRequested();
            try
            {
                var extension = Path.GetExtension(input).ToLowerInvariant();
                if (extension is ".ttb" or ".sdltb")
                {
                    var temp = Path.Combine(work, Guid.NewGuid().ToString("N") + ".ttb");
                    try
                    {
                        if (extension == ".ttb") CopyTermbase(input, temp);
                        else TtbTermbase.ImportSdltb(input, temp, null, cancel);
                        using var tb = TtbTermbase.Open(temp, readOnly: true);
                        var entries = tb.EntryIds(0, SurveyLimit).Select(tb.GetEntry).OfType<Entry>();
                        surveys.Add(FieldList.Survey(entries, tb.Definition) with { Partial = tb.EntryCount > SurveyLimit });
                    }
                    finally
                    {
                        RemoveTemp(temp);
                    }
                }
                else
                {
                    var entries = ReadEntries(input, options ?? new ConvertOptions(), cancel);
                    surveys.Add(FieldList.Survey(entries, null, Pictures.FieldsWithFiles(entries, Pictures.Folder(input))));
                }
            }
            catch (Exception ex) when (ex is TermbaseException or IOException or UnauthorizedAccessException or InvalidOperationException or System.Xml.XmlException) { }
        }
        return FieldList.Combine(surveys);
    }

    // ---- merging (#57) ----

    /// <summary>
    /// Merges files into one output, or into a master termbase: each file's entries read (a termbase's from a copy),
    /// those without a term and those the filter leaves out dropped, regional varieties made one language when asked,
    /// entries combined by a shared term or field value (<see cref="DuplicateMerge"/>), and written as one file named
    /// after the first with <c>_merged</c>; or, with a master, imported into it, matching by term when combining by term.
    /// Returns the merged output's counts and each file's (with its error when it couldn't be read; the others go on).
    /// </summary>
    public static (ConvertedFile Total, IReadOnlyList<ConvertedFile> Files) Merge(IReadOnlyList<string> inputs, ConvertOptions options, MergeOptions merge,
        string work, IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        Directory.CreateDirectory(work);
        var files = new List<ConvertedFile>();
        var all = new List<Entry>();
        // The inputs' pictures, kept apart until the combined entries go into the merged termbase (#81).
        var pictures = new Pictures.Store();
        for (var i = 0; i < inputs.Count; i++)
        {
            cancel.ThrowIfCancellationRequested();
            var input = inputs[i];
            try
            {
                var entries = LoadEntries(input, work, pictures, options, cancel);
                var kept = entries.Where(HasTerm).ToList();
                var left = entries.Count - kept.Count;
                var filtered = 0;
                if (options.Filter is { } filter)
                {
                    var passing = kept.Where(filter.Matches).ToList();
                    filtered = kept.Count - passing.Count;
                    kept = passing;
                }
                all.AddRange(kept);
                files.Add(new ConvertedFile(input, [], [], entries.Count, left, 0, 0, null, filtered));
            }
            catch (Exception ex) when (ex is TermbaseException or IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                files.Add(new ConvertedFile(input, [], [], 0, 0, 0, 0, ex));
            }
            progress?.Report(0.5 * (i + 1) / inputs.Count);
        }
        // The field list (#83) before entries are combined.
        if (options.Fields is { IsEmpty: false } fieldList)
            foreach (var e in all) fieldList.Apply(e);
        if (merge.SubLanguages) foreach (var e in all) CombineSubLanguages(e);
        var first = inputs.Count > 0 ? inputs[0] : "merged";
        var name = Path.GetFileNameWithoutExtension(first) + "_merged";
        int read = files.Sum(f => f.Read), leftOut = files.Sum(f => f.LeftOut), filteredAll = files.Sum(f => f.Filtered);
        var combinedEntries = Combine(all, merge, DefinitionOf(all, name, pictures.Fields), out var combined);
        try
        {
            if (merge.Master is { Length: > 0 } master)
            {
                var (written, merged, ambiguous) = IntoMaster(master, combinedEntries, merge, options.User, work, cancel);
                progress?.Report(1);
                return (new ConvertedFile(master, [master], [], read, leftOut + ambiguous, 0, written, null, filteredAll, combined + merged), files);
            }
            var temp = Path.Combine(work, Guid.NewGuid().ToString("N") + ".ttb");
            try
            {
                var definition = DefinitionOf(combinedEntries, name, pictures.Fields);
                if (options.Fields is { IsEmpty: false } typed) typed.ApplyTypes(definition, combinedEntries);
                using var source = TtbTermbase.Create(temp, definition);
                pictures.Attach(combinedEntries);
                var failed = Add(source, combinedEntries, options.User, cancel);
                // Named after the first file, with _merged, where the first file is.
                var named = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(first)) ?? "", name + ".merged");
                var w = Write(source, named, options, work, cancel);
                progress?.Report(1);
                return (new ConvertedFile(named, w.Outputs, w.Skipped, read, leftOut + w.Missing, failed, w.Written, null, filteredAll, combined,
                    w.Pictures, w.PicturesLeftOut, w.FieldsLeftOut), files);
            }
            finally
            {
                RemoveTemp(temp);
            }
        }
        catch (Exception ex) when (ex is TermbaseException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return (new ConvertedFile(merge.Master ?? first, [], [], read, leftOut, 0, 0, ex, filteredAll, combined), files);
        }
    }

    /// <summary>
    /// A file's entries, a termbase's read from a copy (or, for .sdltb, through the Jet helper), their pictures kept in
    /// <paramref name="pictures"/>: a termbase's stored ones, or a file's from the folder beside it (#81).
    /// </summary>
    private static List<Entry> LoadEntries(string input, string work, Pictures.Store pictures, ConvertOptions options, CancellationToken cancel)
    {
        var extension = Path.GetExtension(input).ToLowerInvariant();
        if (extension is not (".ttb" or ".sdltb"))
        {
            var read = ReadEntries(input, options, cancel);
            pictures.KeepFrom(Pictures.Folder(input), read);
            return read;
        }
        var temp = Path.Combine(work, Guid.NewGuid().ToString("N") + ".ttb");
        try
        {
            if (extension == ".ttb")
            {
                CopyTermbase(input, temp);
            }
            else TtbTermbase.ImportSdltb(input, temp, null, cancel);
            using var tb = TtbTermbase.Open(temp, readOnly: true);
            var entries = tb.EntryIds().Select(id => tb.GetEntry(id)).OfType<Entry>().ToList();
            pictures.KeepFrom(tb, entries);
            return entries;
        }
        finally
        {
            RemoveTemp(temp);
        }
    }

    /// <summary>
    /// A language's regional varieties as the language (#57): en-GB and en-US become English (EN), their terms and fields
    /// together in one language group.
    /// </summary>
    public static void CombineSubLanguages(Entry entry)
    {
        foreach (var language in entry.Languages.ToList())
        {
            if (Languages.MultiTermLocales.ToCulture(language.Locale) is not { } culture) continue;
            var neutral = culture.IsNeutralCulture ? culture : culture.Parent;
            if (neutral.Equals(CultureInfo.InvariantCulture)) continue;
            var name = neutral.EnglishName;
            var existing = entry.Language(name);
            if (existing is not null && existing.Xml != language.Xml)
            {
                foreach (var child in language.Xml.Elements().Where(e => e.Name != "language").ToList())
                {
                    child.Remove();
                    existing.Xml.Add(child);
                }
                language.Remove();
            }
            else if (language.Xml.Element("language") is { } head)
            {
                head.SetAttributeValue("type", name);
                head.SetAttributeValue("lang", Languages.MultiTermLocales.ToCode(neutral));
            }
        }
    }

    /// <summary>Entries combined by a shared term in a language or a shared field value; <paramref name="combined"/> the entries merged into others.</summary>
    public static List<Entry> Combine(List<Entry> entries, MergeOptions merge, TermbaseDefinition definition, out int combined)
    {
        combined = 0;
        if (merge.Mode == MergeMode.Append || entries.Count < 2) return entries;
        var parent = Enumerable.Range(0, entries.Count).ToArray();
        int Find(int i) { while (parent[i] != i) i = parent[i] = parent[parent[i]]; return i; }
        var byKey = new Dictionary<string, int>(StringComparer.CurrentCultureIgnoreCase);
        for (var i = 0; i < entries.Count; i++)
        {
            var keys = merge.Mode == MergeMode.Term
                ? entries[i].Languages.Where(l => ContentFilter.IsLanguage(l, merge.Language)).SelectMany(l => l.Terms).Select(t => t.Text.Trim())
                : entries[i].Fields.Where(f => string.Equals(f.Type, merge.Field, StringComparison.OrdinalIgnoreCase)).Select(f => f.Value.Trim());
            foreach (var key in keys.Where(k => k.Length > 0))
            {
                if (byKey.TryGetValue(key, out var other)) parent[Find(i)] = Find(other);
                else byKey[key] = i;
            }
        }
        var groups = Enumerable.Range(0, entries.Count).GroupBy(Find).OrderBy(g => g.Min()).Select(g => g.Order().Select(i => entries[i]).ToList()).ToList();
        combined = entries.Count - groups.Count;
        return groups.Select(g => g.Count == 1 ? g[0] : DuplicateMerge.Build(g, definition).Merged).ToList();
    }

    /// <summary>
    /// Entries into a master termbase through import: matched by term in the language when combining by term (merged),
    /// otherwise added.  An .sdltb is worked on as a copy and written again.  Returns the entries added and merged, the
    /// entries merged into the master's, and those left out as matching more than one entry.
    /// </summary>
    private static (int Written, int Merged, int Ambiguous) IntoMaster(string master, List<Entry> entries, MergeOptions merge, string user, string work, CancellationToken cancel)
    {
        var sdltb = master.EndsWith(".sdltb", StringComparison.OrdinalIgnoreCase);
        var temp = Path.Combine(work, Guid.NewGuid().ToString("N") + ".ttb");
        try
        {
            if (sdltb) TtbTermbase.ImportSdltb(master, temp, null, cancel);
            using var tb = TtbTermbase.Open(sdltb ? temp : master);
            // A master .ttb is the person's own file, so the merge goes into its change history (#20).
            tb.RecordHistory = !sdltb;
            var language = merge.Mode == MergeMode.Term ? Spreadsheet.LanguageOf(merge.Language, tb.Definition) : null;
            var importOptions = language is not null ? new ImportOptions(ImportMatch.Term, language) : new ImportOptions(ImportMatch.AddAsNew);
            foreach (var e in entries) e.Id = 0;
            var comparison = TermbaseImport.Compare(tb, entries.Select(e => e.Xml), master, importOptions, null, cancel);
            var result = tb.ApplyImport(comparison, ImportMatchAction.Merge, ImportNewAction.Add, user, null, cancel);
            if (sdltb) tb.ExportSdltb(master, null, cancel);
            return (result.Added + result.Merged, result.Merged, result.Ambiguous);
        }
        finally
        {
            RemoveTemp(temp);
        }
    }

    /// <summary>
    /// A file's entries: a spreadsheet's rows by its columns, or the entries of MultiTerm XML, TBX, UTX or TMX.  The field
    /// list (#83), as a definition, says what each column is (a heading named in it as a language is that language's
    /// terms, a field its level and type), and the spreadsheet separator chosen splits the cells.
    /// </summary>
    private static List<Entry> ReadEntries(string path, ConvertOptions options, CancellationToken cancel)
    {
        var definition = options.Fields is { IsEmpty: false } list ? list.Definition() : new TermbaseDefinition();
        if (ExchangeFormats.Of(path) is { } format && ExchangeFormats.IsTable(format))
        {
            var table = SheetTable.Read(path, cancel);
            var columns = Spreadsheet.Guess(table.Headers, definition);
            if (!columns.Any(c => c.Kind == ColumnKind.Term))
                throw new TermbaseException(TermbaseError.ImportNoLanguageColumns, Path.GetFileName(path));
            var separator = options.Sheet.Separator.Length > 0 ? options.Sheet.Separator : Spreadsheet.DefaultSeparator;
            return Spreadsheet.ToConcepts(table, columns, definition, separator, cancel).Select(x => new Entry(x)).ToList();
        }
        return ExchangeFormats.ReadEntries(path, definition).Select(x => new Entry(x)).ToList();
    }

    /// <summary>
    /// A definition for entries read from a file: their languages in the order met, and each field at the levels it
    /// was met at (sub-fields under their field), all text that may occur more than once, except the fields named in
    /// <paramref name="pictures"/>, which hold pictures (#81).
    /// </summary>
    public static TermbaseDefinition DefinitionOf(IReadOnlyList<Entry> entries, string name, IReadOnlySet<string>? pictures = null)
    {
        FieldDefinition Make(string type) =>
            new() { Name = type, Type = pictures?.Contains(type) == true ? FieldType.Multimedia : FieldType.Text };
        var definition = new TermbaseDefinition { Name = name };
        var entryFields = new List<(string, List<string>)>();
        var languageFields = new List<(string, List<string>)>();
        var termFields = new List<(string, List<string>)>();
        void Note(IEnumerable<Field> fields, List<(string Name, List<string> Subs)> level)
        {
            foreach (var field in fields)
            {
                var at = level.FindIndex(f => f.Name == field.Type);
                if (at < 0) { level.Add((field.Type, [])); at = level.Count - 1; }
                foreach (var sub in field.SubFields.Select(s => s.Type))
                    if (!level[at].Subs.Contains(sub)) level[at].Subs.Add(sub);
                if (definition.Field(field.Type) is null) definition.Fields.Add(Make(field.Type));
                foreach (var sub in field.SubFields)
                    if (definition.Field(sub.Type) is null) definition.Fields.Add(Make(sub.Type));
            }
        }
        foreach (var entry in entries)
        {
            Note(entry.Fields, entryFields);
            foreach (var language in entry.Languages)
            {
                if (definition.Index(language.IndexName) is null) definition.Languages.Add(new IndexDefinition(language.IndexName, language.Locale));
                Note(language.Fields, languageFields);
                foreach (var term in language.Terms) Note(term.Fields, termFields);
            }
        }
        static StructureNode Node(string name, List<string> subs)
        {
            var node = new StructureNode { Name = name, Level = StructureLevel.Field, Multiple = true };
            foreach (var sub in subs) node.Children.Add(new StructureNode { Name = sub, Level = StructureLevel.Field, Multiple = true });
            return node;
        }
        var index = definition.Structure.Children.IndexOf(definition.IndexLevel!);
        foreach (var (field, subs) in entryFields) definition.Structure.Children.Insert(Math.Max(0, index++), Node(field, subs));
        var termAt = definition.IndexLevel!.Children.IndexOf(definition.TermLevel!);
        foreach (var (field, subs) in languageFields) definition.IndexLevel!.Children.Insert(Math.Max(0, termAt++), Node(field, subs));
        foreach (var (field, subs) in termFields) definition.TermLevel!.Children.Add(Node(field, subs));
        return definition;
    }

    /// <summary>Adds entries in batches; a batch the termbase refuses is added one by one, and each refused entry counted.</summary>
    private static int Add(TtbTermbase termbase, IReadOnlyList<Entry> entries, string user, CancellationToken cancel)
    {
        var failed = 0;
        foreach (var batch in entries.Chunk(500))
        {
            cancel.ThrowIfCancellationRequested();
            foreach (var e in batch) e.Id = 0;
            try
            {
                termbase.AddEntries(batch, user);
            }
            catch (TermbaseException)
            {
                foreach (var e in batch)
                {
                    try { termbase.AddEntries([e], user); }
                    catch (TermbaseException) { failed++; }
                }
            }
        }
        return failed;
    }

    /// <summary>The outputs for a termbase: one file, or for bilingual output one per pair of languages.</summary>
    private static (List<string> Outputs, List<string> Skipped, int Written, int Missing, int Pictures, int PicturesLeftOut, IReadOnlyList<string>? FieldsLeftOut)
        Write(TtbTermbase source, string input, ConvertOptions options, string work, CancellationToken cancel)
    {
        var outputs = new List<string>();
        var skipped = new List<string>();
        var written = 0;
        var missing = 0;
        var definition = source.Definition;
        // Pictures (#81): named for the files beside a glossary output; a termbase output stores them itself.
        var termbaseOut = options.Format is ConvertFormat.Ttb or ConvertFormat.Sdltb;
        var namesPictures = options.Format is ConvertFormat.Excel or ConvertFormat.Csv or ConvertFormat.Txt or ConvertFormat.Tbx3Basic
            or ConvertFormat.Tbx3Min or ConvertFormat.Tbx2Basic or ConvertFormat.Tbx2 or ConvertFormat.Tbx2002;
        var pictureCount = termbaseOut ? 0 : global::Vocabula.Terminology.Exchange.Pictures.Name(source, cancel);
        var picturesWritten = 0;
        void PicturesBeside(TtbTermbase from, string path)
        {
            if (pictureCount == 0) return;
            if (options.Format == ConvertFormat.MultiTermXml) picturesWritten = pictureCount;
            else if (namesPictures && options.Pictures)
                picturesWritten = global::Vocabula.Terminology.Exchange.Pictures.Write(from, global::Vocabula.Terminology.Exchange.Pictures.Folder(path), cancel);
        }
        var bilingual = options.Bilingual || options.Format == ConvertFormat.Utx;
        var pairs = new List<(IndexDefinition? Source, IndexDefinition? Target)>();
        if (bilingual)
        {
            var from = Named(options.Source, definition) ?? definition.Languages.FirstOrDefault()
                ?? throw new TermbaseException(TermbaseError.ConvertNoLanguage, [Path.GetFileName(input), options.Source ?? ""]);
            if (options.Target is { Length: > 0 } t && t != "*")
                pairs.Add((from, Named(t, definition) ?? throw new TermbaseException(TermbaseError.ConvertNoLanguage, [Path.GetFileName(input), t])));
            else pairs.AddRange(definition.Languages.Where(l => l.Name != from.Name).Select(l => ((IndexDefinition?)from, (IndexDefinition?)l)));
            if (pairs.Count == 0) throw new TermbaseException(TermbaseError.ConvertNoLanguage, [Path.GetFileName(input), options.Target ?? "*"]);
        }
        else pairs.Add((null, null));

        foreach (var (from, to) in pairs)
        {
            cancel.ThrowIfCancellationRequested();
            var suffix = from is null ? "" : $"_{DataCategories.CodeOf(from.Locale)}_{DataCategories.CodeOf(to!.Locale)}";
            var path = OutputPath(input, options, suffix);
            if (path is null)
            {
                skipped.Add(OutputPath(input, options with { Existing = ExistingFiles.Replace }, suffix)!);
                continue;
            }
            if (from is null)
            {
                written += WriteOne(source, path, options, cancel);
                PicturesBeside(source, path);
            }
            else
            {
                // Forced bilingual: each entry with the first term of the two languages, in a termbase of its own.
                var pairPath = Path.Combine(work, Guid.NewGuid().ToString("N") + ".ttb");
                try
                {
                    var pairDefinition = TermbaseDefinition.Load(definition.ToXml());
                    pairDefinition.Languages.RemoveAll(l => l.Name != from.Name && l.Name != to!.Name);
                    using var pair = TtbTermbase.Create(pairPath, pairDefinition);
                    var entries = new List<Entry>();
                    foreach (var id in source.EntryIds())
                    {
                        if (source.GetEntry(id) is not { } entry) continue;
                        var a = entry.Language(from.Name)?.Terms.FirstOrDefault();
                        var b = entry.Language(to!.Name)?.Terms.FirstOrDefault();
                        if (a is null || b is null) { missing++; continue; }
                        foreach (var language in entry.Languages.ToList())
                        {
                            if (language.IndexName != from.Name && language.IndexName != to.Name) language.Remove();
                            else foreach (var other in language.Terms.Skip(1).ToList()) other.Remove();
                        }
                        entries.Add(global::Vocabula.Terminology.Exchange.Pictures.Carry(source, entry));
                    }
                    Add(pair, entries, options.User, cancel);
                    written += WriteOne(pair, path, options, cancel, from.Name, to!.Name);
                    PicturesBeside(pair, path);
                }
                finally
                {
                    RemoveTemp(pairPath);
                }
            }
            outputs.Add(path);
        }
        // What the format can't hold: UTX and TMX have no fields, TBX-Core keeps only terms (#81).
        var noFields = options.Format is ConvertFormat.Utx or ConvertFormat.Tmx or ConvertFormat.Tbx3Core;
        var picturesLeftOut = pictureCount > 0 && (noFields || (namesPictures && !options.Pictures)) ? pictureCount : 0;
        IReadOnlyList<string>? fieldsLeftOut = noFields && definition.Fields.Count > 0 ? definition.Fields.Select(f => f.Name).ToList() : null;
        // Each pair counted its own left-out entries; the file's are those of its first pair.
        return (outputs, skipped, pairs.Count > 0 ? written / pairs.Count : written, pairs.Count > 0 ? missing / pairs.Count : missing,
            outputs.Count > 0 ? picturesWritten : 0, outputs.Count > 0 ? picturesLeftOut : 0, outputs.Count > 0 ? fieldsLeftOut : null);
    }

    private static IndexDefinition? Named(string? text, TermbaseDefinition definition) =>
        text is { Length: > 0 } && Spreadsheet.LanguageOf(text, definition) is { } name ? definition.Index(name) : null;

    /// <summary>
    /// Where an output goes: the output folder or the input's, named after the input with the suffix and the format's
    /// extension (<c>name.output.ext</c> when that is the input itself).  An existing file is replaced, numbered past,
    /// or skipped (null).
    /// </summary>
    public static string? OutputPath(string input, ConvertOptions options, string suffix = "")
    {
        var folder = options.OutputFolder is { Length: > 0 } f ? f : Path.GetDirectoryName(Path.GetFullPath(input))!;
        var stem = Path.GetFileNameWithoutExtension(input) + suffix;
        var extension = Extension(options.Format);
        var path = Path.Combine(folder, stem + extension);
        if (string.Equals(Path.GetFullPath(path), Path.GetFullPath(input), StringComparison.OrdinalIgnoreCase))
            path = Path.Combine(folder, stem + ".output" + extension);
        if (!File.Exists(path)) return path;
        switch (options.Existing)
        {
            case ExistingFiles.Skip:
                return null;
            case ExistingFiles.Number:
                var bare = Path.GetFileNameWithoutExtension(path);
                for (var n = 2; ; n++)
                {
                    var numbered = Path.Combine(folder, string.Create(CultureInfo.InvariantCulture, $"{bare} ({n}){extension}"));
                    if (!File.Exists(numbered)) return numbered;
                }
            default:
                return path;
        }
    }

    /// <summary>One termbase written in the format; the entries written.</summary>
    private static int WriteOne(TtbTermbase termbase, string path, ConvertOptions options, CancellationToken cancel, string? source = null, string? target = null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        if (options.Name.Length > 0 || options.Description.Length > 0 || options.Copyright.Length > 0)
        {
            var properties = termbase.Definition;
            if (options.Name.Length > 0) properties.Name = options.Name;
            if (options.Description.Length > 0) properties.Description = options.Description;
            if (options.Copyright.Length > 0) properties.Copyright = options.Copyright;
        }
        switch (options.Format)
        {
            case ConvertFormat.Ttb or ConvertFormat.Sdltb:
            {
                // A copy of the termbase with the properties chosen: the output itself, or for .sdltb the copy it is made from.
                var definition = TermbaseDefinition.Load(termbase.Definition.ToXml());
                // A new termbase's name ends in .ttb, so its part file does too.
                var part = path + ".part.ttb";
                try
                {
                    using (var copy = TtbTermbase.Create(part, definition))
                    {
                        // With their pictures, which the new termbase stores itself (#81).
                        Add(copy, termbase.EntryIds().Select(id => termbase.GetEntry(id)).OfType<Entry>().Select(e => Pictures.Carry(termbase, e)).ToList(), options.User, cancel);
                        if (options.Format == ConvertFormat.Sdltb) copy.ExportSdltb(path, null, cancel);
                    }
                    Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
                    if (options.Format == ConvertFormat.Ttb) File.Move(part, path, overwrite: true);
                }
                finally
                {
                    RemoveTemp(part);
                }
                return termbase.EntryCount;
            }
            case ConvertFormat.MultiTermXml:
            {
                var (entries, _) = MultiTermXml.Write(termbase, path, null, null, cancel);
                if (options.WriteDefinition) Xdt.Write(termbase.Definition, Path.ChangeExtension(path, ".xdt"));
                return entries;
            }
            case ConvertFormat.Excel or ConvertFormat.Csv or ConvertFormat.Txt:
            {
                // The field list's order for the columns (#83), languages and fields alike.
                var sheet = options.Sheet.ToWrite();
                if (options.Fields is { IsEmpty: false } list)
                {
                    sheet.Order = list.ColumnOrder();
                    sheet.Languages.AddRange(list.LanguageOrder.Where(n => termbase.Definition.Index(n) is not null));
                    sheet.Languages.AddRange(termbase.Definition.Languages.Select(l => l.Name).Where(n => !sheet.Languages.Contains(n)));
                }
                return Spreadsheet.Write(termbase, path, sheet, null, null, cancel);
            }
            case ConvertFormat.Utx:
                return Utx.Write(termbase, path, source ?? termbase.Definition.Languages[0].Name, target ?? termbase.Definition.Languages[1].Name, null, null, cancel);
            case ConvertFormat.Tmx:
                return TmxGlossary.Write(termbase, path, null, null, null, cancel);
            default:
                return Tbx.Write(termbase, path, options.Format switch
                {
                    ConvertFormat.Tbx3Min => TbxDialect.V3Min,
                    ConvertFormat.Tbx3Core => TbxDialect.V3Core,
                    ConvertFormat.Tbx2Basic => TbxDialect.V2Basic,
                    ConvertFormat.Tbx2 => TbxDialect.V2Default,
                    ConvertFormat.Tbx2002 => TbxDialect.Tbx2002,
                    _ => TbxDialect.V3Basic,
                }, null, null, cancel);
        }
    }
}
