using System.Xml.Linq;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Storage;

namespace Vocabula.Terminology.Exchange;

/// <summary>How an imported entry finds the entry it updates (#81).</summary>
public enum ImportMatch
{
    /// <summary>Every entry is added as a new one.</summary>
    AddAsNew,
    /// <summary>The entry with the same number.</summary>
    EntryNumber,
    /// <summary>The entry that has one of its terms in a chosen language.</summary>
    Term,
    /// <summary>The entry with the same number; for an entry with no number, or one the termbase hasn't, by term (#15).</summary>
    NumberThenTerm,
}

/// <summary>What happens to an imported entry that matches one in the termbase.</summary>
public enum ImportMatchAction
{
    /// <summary>The file's languages, terms and field values the entry lacks are added; where a field allows one value and
    /// the two differ, the termbase's stays.</summary>
    Merge,
    /// <summary>The file's entry replaces the termbase's.</summary>
    Overwrite,
    /// <summary>The termbase's entry stays as it is.</summary>
    Leave,
}

/// <summary>What happens to an imported entry that matches none.</summary>
public enum ImportNewAction
{
    Add,
    Leave,
}

/// <summary>How an imported entry compares with the termbase.</summary>
public enum ImportChangeKind
{
    /// <summary>It matches no entry.</summary>
    New,
    /// <summary>It matches an entry whose content differs.</summary>
    Changed,
    /// <summary>It matches an entry with the same content (history aside).</summary>
    Unchanged,
    /// <summary>Its terms match more than one entry, so it isn't clear which it updates.</summary>
    Ambiguous,
}

/// <summary>How entries are matched: by number, by term in a language (an index name), or not at all.</summary>
public sealed record ImportOptions(ImportMatch Match, string? TermLanguage = null);

/// <summary>
/// One entry of the file and where it goes: <see cref="Incoming"/> is the entry as it would be written (languages and
/// fields the termbase doesn't have left out, no multimedia ids), <see cref="TargetId"/> the entry it matches and
/// <see cref="TargetStored"/> that entry's text when compared, to tell whether it changed before the import is applied.
/// </summary>
public sealed class ImportChange
{
    public required ImportChangeKind Kind { get; init; }
    public required Entry Incoming { get; init; }

    /// <summary>The entry's number in the file (0 when it has none).</summary>
    public int FileNumber { get; init; }

    public int TargetId { get; init; }
    public string? TargetStored { get; init; }

    /// <summary>The entries an ambiguous one matches.</summary>
    public IReadOnlyList<int> Candidates { get; init; } = [];
}

/// <summary>
/// A file compared with a termbase (#81): each entry of the file and how it compares, the termbase's entries the file
/// doesn't match, entries left out because none of their terms is in the termbase's languages, and the languages and
/// fields the termbase doesn't have (with how many entries use each), which are left out.
/// </summary>
public sealed class ImportComparison
{
    public required string File { get; init; }
    public required ImportOptions Options { get; init; }
    public List<ImportChange> Changes { get; } = [];

    /// <summary>Entries in the termbase the file matches none of, when entries are matched.</summary>
    public List<int> OnlyInTermbase { get; } = [];

    /// <summary>Entries read from the file.</summary>
    public int Read { get; set; }

    /// <summary>Entries with no term left in the termbase's languages, which can't be imported.</summary>
    public int Empty { get; set; }

    public SortedDictionary<string, int> LeftOutLanguages { get; } = new(StringComparer.OrdinalIgnoreCase);
    public SortedDictionary<string, int> LeftOutFields { get; } = new(StringComparer.Ordinal);

    /// <summary>Multimedia fields whose file isn't in the media folder beside the file; their values are kept.</summary>
    public int MissingFiles { get; set; }

    public string MediaFolder => MultiTermXml.MediaFolder(File);

    public int Count(ImportChangeKind kind) => Changes.Count(c => c.Kind == kind);
}

/// <summary>What applying an import did, and how to put it back.</summary>
public sealed record ImportResult(int Added, int Merged, int Overwritten, int Unchanged, int Left, int Ambiguous, BatchUndo Undo);

/// <summary>
/// Importing MultiTerm XML into a termbase in two steps (#81, TDD 9.15): <see cref="Compare"/> reads the file and matches
/// it against the termbase, and <see cref="TtbTermbase.ApplyImport"/> writes the changes chosen, in one transaction.
/// </summary>
public static class TermbaseImport
{
    /// <summary>
    /// Reads a file of entries (MultiTerm XML, TBX, UTX or TMX, #17) and compares each entry with the termbase.  Nothing
    /// is written.  Languages are matched by name, then by language code; fields by name.
    /// </summary>
    public static ImportComparison Compare(TtbTermbase termbase, string path, ImportOptions options,
        IProgress<int>? progress = null, CancellationToken cancel = default) =>
        Compare(termbase, ExchangeFormats.ReadEntries(path, termbase.Definition), path, options, progress, cancel);

    /// <summary>
    /// Compares entries read from a file in any format (MultiTerm XML, or a spreadsheet's rows through
    /// <see cref="Spreadsheet.ToConcepts"/>, #82) with the termbase, as <see cref="Compare(TtbTermbase, string, ImportOptions, IProgress{int}?, CancellationToken)"/> does.
    /// </summary>
    /// <param name="coverage">
    /// What the file holds (#15): with it, a matched entry is compared and updated only in what the file covers, the rest
    /// of the termbase's entry kept (<see cref="FileCoverage.Cover"/>); null compares whole entries, as Import does.
    /// </param>
    public static ImportComparison Compare(TtbTermbase termbase, IEnumerable<XElement> concepts, string path, ImportOptions options,
        IProgress<int>? progress = null, CancellationToken cancel = default, FileCoverage? coverage = null)
    {
        var comparison = new ImportComparison { File = Path.GetFullPath(path), Options = options };
        var definition = termbase.Definition;
        var matched = new HashSet<int>();
        var termIndex = options.Match is ImportMatch.Term or ImportMatch.NumberThenTerm && options.TermLanguage is { } language
            ? termbase.Indexes.FirstOrDefault(i => string.Equals(i.Name, language, StringComparison.OrdinalIgnoreCase))
            : null;

        foreach (var concept in concepts)
        {
            cancel.ThrowIfCancellationRequested();
            comparison.Read++;
            var entry = new Entry(concept);
            var fileNumber = entry.Id;
            if (!Prepare(entry, termbase, comparison))
            {
                comparison.Empty++;
                continue;
            }

            List<int> ByTerm() => termIndex is null ? [] : entry.Language(termIndex.Name)?.Terms
                .Select(t => t.Text).Where(t => t.Length > 0).Distinct(StringComparer.Ordinal)
                .SelectMany(t => termbase.EntriesWithTerm(termIndex.Id, t)).Distinct().Order().ToList() ?? [];
            var byNumber = fileNumber > 0 && termbase.GetStoredText(fileNumber) is not null;
            List<int> targets = options.Match switch
            {
                ImportMatch.EntryNumber when byNumber => [fileNumber],
                ImportMatch.Term => ByTerm(),
                ImportMatch.NumberThenTerm => byNumber ? [fileNumber] : ByTerm(),
                _ => [],
            };

            if (targets.Count > 1)
            {
                comparison.Changes.Add(new ImportChange { Kind = ImportChangeKind.Ambiguous, Incoming = entry, FileNumber = fileNumber, Candidates = targets });
                matched.UnionWith(targets);
            }
            else if (targets.Count == 1)
            {
                var stored = termbase.GetStoredText(targets[0])!;
                var existing = Entry.FromStored(stored);
                // Only what the file covers is the file's; the rest of the entry stays as the termbase has it (#15).
                if (coverage is not null) entry = coverage.Cover(existing, entry, definition);
                var same = Content(existing.Xml) == Content(entry.Xml);
                comparison.Changes.Add(new ImportChange
                {
                    Kind = same ? ImportChangeKind.Unchanged : ImportChangeKind.Changed,
                    Incoming = entry, FileNumber = fileNumber, TargetId = targets[0], TargetStored = stored,
                });
                matched.Add(targets[0]);
            }
            else
            {
                comparison.Changes.Add(new ImportChange { Kind = ImportChangeKind.New, Incoming = entry, FileNumber = fileNumber });
            }
            progress?.Report(comparison.Read);
        }

        if (options.Match != ImportMatch.AddAsNew)
            comparison.OnlyInTermbase.AddRange(termbase.EntryIds().Where(id => !matched.Contains(id)));
        return comparison;
    }

    /// <summary>
    /// Fits an entry to the termbase: no multimedia ids or other ids of the termbase it came from, no whitespace
    /// between elements, languages renamed to the termbase's index or left out, fields the definition doesn't have left
    /// out, empty terms and languages without terms dropped.  False when no term is left.
    /// </summary>
    private static bool Prepare(Entry entry, TtbTermbase termbase, ImportComparison comparison)
    {
        foreach (var e in entry.Xml.DescendantsAndSelf())
        {
            e.Attribute("multimedia")?.Remove();
            e.Attribute("id")?.Remove();
        }
        StripWhitespace(entry.Xml);

        var definition = termbase.Definition;
        var leftOutLanguages = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var lg in entry.Languages.ToList())
        {
            var index = termbase.FindIndex(lg.IndexName, lg.Locale)
                ?? termbase.Indexes.FirstOrDefault(i => lg.Locale.Length > 0 && string.Equals(i.Locale, lg.Locale, StringComparison.OrdinalIgnoreCase));
            if (index is null)
            {
                leftOutLanguages.Add(lg.IndexName.Length > 0 ? lg.IndexName : lg.Locale);
                lg.Remove();
                continue;
            }
            var language = lg.Xml.Element("language")!;
            language.SetAttributeValue("type", index.Name);
            language.SetAttributeValue("lang", index.Locale);
        }
        foreach (var name in leftOutLanguages) comparison.LeftOutLanguages[name] = comparison.LeftOutLanguages.GetValueOrDefault(name) + 1;

        var leftOutFields = new HashSet<string>(StringComparer.Ordinal);
        foreach (var group in entry.Xml.Descendants("descripGrp").ToList())
        {
            if (group.Parent is null) continue;
            var type = (string?)group.Element("descrip")?.Attribute("type") ?? "";
            if (definition.Field(type) is { } field)
            {
                if (field.Type == FieldType.Multimedia && MediaFile(comparison.MediaFolder, group) is null) comparison.MissingFiles++;
                continue;
            }
            leftOutFields.Add(type);
            group.Remove();
        }
        foreach (var name in leftOutFields) comparison.LeftOutFields[name] = comparison.LeftOutFields.GetValueOrDefault(name) + 1;

        foreach (var lg in entry.Languages.ToList())
        {
            foreach (var tg in lg.Terms.Where(t => t.Text.Trim().Length == 0).ToList()) tg.Remove();
            if (!lg.Terms.Any()) lg.Remove();
        }
        return entry.Languages.Any();
    }

    /// <summary>Whitespace-only text between elements, as an indented file has it; a field's own value keeps its spaces.</summary>
    private static void StripWhitespace(XElement root)
    {
        foreach (var text in root.DescendantNodes().OfType<XText>().Where(t => t.Parent is { } p && p.Name.LocalName != "descrip"
                     && p.HasElements && string.IsNullOrWhiteSpace(t.Value)).ToList())
            text.Remove();
    }

    /// <summary>An entry's content for comparing: no number, no history, no multimedia ids, no whitespace between elements.</summary>
    internal static string Content(XElement conceptGrp)
    {
        var copy = new XElement(conceptGrp);
        copy.Element("concept")?.Remove();
        copy.Descendants("transacGrp").Remove();
        foreach (var e in copy.DescendantsAndSelf()) e.Attribute("multimedia")?.Remove();
        StripWhitespace(copy);
        return copy.ToString(SaveOptions.DisableFormatting);
    }

    /// <summary>The file in the media folder a multimedia field names, or null when it isn't there.</summary>
    internal static string? MediaFile(string folder, XElement descripGrp)
    {
        var value = descripGrp.Element("descrip")?.Value.Trim() ?? "";
        var name = value.Length == 0 ? "" : Path.GetFileName(value);
        if (name.Length == 0 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return null;
        var file = Path.Combine(folder, name);
        return File.Exists(file) ? file : null;
    }

    /// <summary>Attaches the media folder's files to the entry's multimedia fields that have none yet.</summary>
    internal static void AttachMedia(Entry entry, TermbaseDefinition definition, string folder)
    {
        foreach (var group in entry.Xml.Descendants("descripGrp").ToList())
        {
            var field = new Field(group);
            if (definition.Field(field.Type) is not { Type: FieldType.Multimedia }) continue;
            if (field.MultimediaId is not null || field.PendingFile is not null) continue;
            if (MediaFile(folder, group) is not { } file) continue;
            field.AttachFile(new StoredFile(Path.GetExtension(file).TrimStart('.'), File.ReadAllBytes(file)), field.Value);
        }
    }
}
