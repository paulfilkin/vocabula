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
}

/// <summary>
/// One input converted (#19): the outputs written (or skipped because they were there), the entries read, those left
/// out (no term, or not in both languages of a bilingual output), those that failed (refused by the termbase), and those
/// written; or the error that stopped it.
/// </summary>
public sealed record ConvertedFile(string Input, IReadOnlyList<string> Outputs, IReadOnlyList<string> Skipped, int Read, int LeftOut, int Failed, int Written, Exception? Error = null);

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
        int read = 0, leftOut = 0, failed = 0;
        try
        {
            TtbTermbase source;
            var extension = Path.GetExtension(input).ToLowerInvariant();
            if (extension == ".ttb")
            {
                // A copy, so the input is never touched, nor left with SQLite's side files.
                // Its write-ahead log too, when the termbase is open elsewhere and changes are still in it.
                File.Copy(input, temp);
                if (File.Exists(input + "-wal")) File.Copy(input + "-wal", temp + "-wal");
                source = TtbTermbase.Open(temp);
            }
            else if (extension == ".sdltb")
            {
                TtbTermbase.ImportSdltb(input, temp, null, cancel);
                source = TtbTermbase.Open(temp);
            }
            else
            {
                var entries = ReadEntries(input, cancel);
                read = entries.Count;
                var kept = entries.Where(e => e.Languages.Any(l => l.Terms.Any(t => t.Text.Trim().Length > 0))).ToList();
                leftOut = read - kept.Count;
                source = TtbTermbase.Create(temp, DefinitionOf(kept, Path.GetFileNameWithoutExtension(input)));
                failed = Add(source, kept, options.User, cancel);
            }
            using (source)
            {
                if (read == 0) read = source.EntryCount;
                progress?.Report(0.5);
                var (outputs, skipped, written, missing) = Write(source, input, options, work, cancel);
                progress?.Report(1);
                return new ConvertedFile(input, outputs, skipped, read, leftOut + missing, failed, written);
            }
        }
        catch (Exception ex) when (ex is TermbaseException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return new ConvertedFile(input, [], [], read, leftOut, failed, 0, ex);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            foreach (var f in new[] { temp, temp + "-wal", temp + "-shm" })
                try { if (File.Exists(f)) File.Delete(f); } catch (IOException) { }
        }
    }

    /// <summary>A file's entries: a spreadsheet's rows by its columns as recognised, or the entries of MultiTerm XML, TBX, UTX or TMX.</summary>
    private static List<Entry> ReadEntries(string path, CancellationToken cancel)
    {
        var none = new TermbaseDefinition();
        if (ExchangeFormats.Of(path) is { } format && ExchangeFormats.IsTable(format))
        {
            var table = SheetTable.Read(path, cancel);
            var columns = Spreadsheet.Guess(table.Headers, none);
            if (!columns.Any(c => c.Kind == ColumnKind.Term))
                throw new TermbaseException(TermbaseError.ImportNoLanguageColumns, Path.GetFileName(path));
            return Spreadsheet.ToConcepts(table, columns, none, Spreadsheet.DefaultSeparator, cancel).Select(x => new Entry(x)).ToList();
        }
        return ExchangeFormats.ReadEntries(path, none).Select(x => new Entry(x)).ToList();
    }

    /// <summary>
    /// A definition for entries read from a file: their languages in the order met, and each field at the levels it
    /// was met at (sub-fields under their field), all text that may occur more than once.
    /// </summary>
    public static TermbaseDefinition DefinitionOf(IReadOnlyList<Entry> entries, string name)
    {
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
                if (definition.Field(field.Type) is null) definition.Fields.Add(new FieldDefinition { Name = field.Type });
                foreach (var sub in field.SubFields)
                    if (definition.Field(sub.Type) is null) definition.Fields.Add(new FieldDefinition { Name = sub.Type });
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
    private static (List<string> Outputs, List<string> Skipped, int Written, int Missing) Write(TtbTermbase source, string input, ConvertOptions options, string work, CancellationToken cancel)
    {
        var outputs = new List<string>();
        var skipped = new List<string>();
        var written = 0;
        var missing = 0;
        var definition = source.Definition;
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
                        entries.Add(entry);
                    }
                    Add(pair, entries, options.User, cancel);
                    written += WriteOne(pair, path, options, cancel, from.Name, to!.Name);
                }
                finally
                {
                    Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
                    foreach (var f in new[] { pairPath, pairPath + "-wal", pairPath + "-shm" })
                        try { if (File.Exists(f)) File.Delete(f); } catch (IOException) { }
                }
            }
            outputs.Add(path);
        }
        // Each pair counted its own left-out entries; the file's are those of its first pair.
        return (outputs, skipped, pairs.Count > 0 ? written / pairs.Count : written, pairs.Count > 0 ? missing / pairs.Count : missing);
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
                        Add(copy, termbase.EntryIds().Select(id => termbase.GetEntry(id)).OfType<Entry>().ToList(), options.User, cancel);
                        if (options.Format == ConvertFormat.Sdltb) copy.ExportSdltb(path, null, cancel);
                    }
                    Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
                    if (options.Format == ConvertFormat.Ttb) File.Move(part, path, overwrite: true);
                }
                finally
                {
                    Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
                    foreach (var f in new[] { part, part + "-wal", part + "-shm" }) if (File.Exists(f)) File.Delete(f);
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
                return Spreadsheet.Write(termbase, path, new SheetWriteOptions(), null, null, cancel);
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
