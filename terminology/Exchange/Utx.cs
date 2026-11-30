using System.Globalization;
using System.Text;
using System.Xml.Linq;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Storage;

namespace Vocabula.Terminology.Exchange;

/// <summary>
/// UTX 1.11, the AAMT's simple bilingual glossary (#17, TDD 9.17): tab-separated text whose first line is
/// <c>#UTX 1.11; src/tgt; date</c> and second the columns (<c>#src</c>, <c>tgt</c>, <c>src:pos</c>, <c>term status</c>,
/// <c>src:comment</c>, <c>concept ID</c>).  A row is a source term and its translation; rows with the same concept ID are
/// one entry.  Part of speech and status are the TBX data categories' (<see cref="DataCategories"/>), status in UTX's
/// words (approved, provisional, forbidden, non-standard).
/// </summary>
public static class Utx
{
    private static readonly (string Utx, string Tbx)[] Statuses =
    [
        ("approved", "preferredTerm-admn-sts"), ("provisional", "admittedTerm-admn-sts"),
        ("forbidden", "deprecatedTerm-admn-sts"), ("non-standard", "supersededTerm-admn-sts"),
    ];

    private static readonly HashSet<string> PartsOfSpeech = new(StringComparer.Ordinal) { "noun", "properNoun", "verb", "adjective", "adverb" };

    /// <summary>Whether a text file is UTX: its first line starts <c>#UTX</c>.</summary>
    public static bool Is(string path)
    {
        try
        {
            using var reader = new StreamReader(path, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            return reader.ReadLine()?.TrimStart('﻿').StartsWith("#UTX", StringComparison.OrdinalIgnoreCase) == true;
        }
        catch (IOException)
        {
            return false;
        }
    }

    /// <summary>The entries of a UTX file.  Not UTX is <see cref="TermbaseError.ImportWrongFormat"/>.</summary>
    public static IEnumerable<XElement> ReadConcepts(string path, TermbaseDefinition definition)
    {
        var name = Path.GetFileName(path);
        string[] lines;
        try
        {
            lines = File.ReadAllLines(path, Encoding.UTF8);
        }
        catch (IOException ex)
        {
            throw new TermbaseException(TermbaseError.ImportUnreadable, [name, ex.Message], ex);
        }
        if (lines.Length == 0 || !lines[0].TrimStart('﻿').StartsWith("#UTX", StringComparison.OrdinalIgnoreCase))
            throw new TermbaseException(TermbaseError.ImportWrongFormat, [name, "UTX"]);

        // "#UTX 1.11; en-US/ja-JP; date; …": the languages are the second part.
        var parts = lines[0].Split(';').Select(p => p.Trim()).ToArray();
        var languages = parts.Length > 1 ? parts[1].Split('/').Select(l => l.Trim()).Where(l => l.Length > 0).ToArray() : [];
        var source = languages.ElementAtOrDefault(0) ?? "";
        var target = languages.ElementAtOrDefault(1);
        var columns = lines.Skip(1).FirstOrDefault(l => l.StartsWith('#'))?.TrimStart('#').Split('\t').Select(c => c.Trim()).ToArray() ?? ["src", "tgt"];

        var byConcept = new Dictionary<string, Entry>(StringComparer.Ordinal);
        var order = new List<Entry>();
        foreach (var line in lines.Skip(1))
        {
            if (line.StartsWith('#') || line.Trim().Length == 0) continue;
            var cells = line.Split('\t');
            string Cell(string column) => Array.FindIndex(columns, c => string.Equals(c, column, StringComparison.OrdinalIgnoreCase)) is var i and >= 0 && i < cells.Length ? cells[i].Trim() : "";
            var conceptId = Cell("concept ID");
            if (conceptId.Length == 0 || !byConcept.TryGetValue(conceptId, out var entry))
            {
                entry = Entry.New();
                if (int.TryParse(conceptId, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) && id > 0) entry.Id = id;
                if (conceptId.Length > 0) byConcept[conceptId] = entry;
                order.Add(entry);
            }
            var src = Term(entry, source, Cell("src"), definition);
            var tgt = target is null ? null : Term(entry, target, Cell("tgt"), definition);
            for (var c = 0; c < columns.Length && c < cells.Length; c++)
            {
                var column = columns[c];
                var value = cells[c].Trim();
                if (value.Length == 0) continue;
                switch (column.ToLowerInvariant())
                {
                    case "src" or "tgt" or "concept id":
                        break;
                    case "src:pos":
                        Category(src, DataCategories.PartOfSpeech, value, definition);
                        break;
                    case "tgt:pos":
                        Category(tgt, DataCategories.PartOfSpeech, value, definition);
                        break;
                    case "term status":
                        var status = Statuses.FirstOrDefault(s => string.Equals(s.Utx, value, StringComparison.OrdinalIgnoreCase)).Tbx ?? value;
                        Category(tgt ?? src, DataCategories.AdministrativeStatus, status, definition);
                        break;
                    case "src:comment":
                        Category(src, DataCategories.Note, value, definition);
                        break;
                    case "tgt:comment":
                        Category(tgt, DataCategories.Note, value, definition);
                        break;
                    case "comment":
                        if (!entry.Fields.Any(f => f.Value == value)) entry.AddField(DataCategories.FieldFor(DataCategories.Note, definition), value);
                        break;
                    default:
                        if (column.StartsWith("src:", StringComparison.OrdinalIgnoreCase)) src?.AddField(column[4..], value);
                        else if (column.StartsWith("tgt:", StringComparison.OrdinalIgnoreCase)) tgt?.AddField(column[4..], value);
                        else if (!entry.Fields.Any(f => f.Type == column && f.Value == value)) entry.AddField(column, value);
                        break;
                }
            }
        }
        return order.Select(e => e.Xml);
    }

    /// <summary>A term of the entry in a language: the one already there with this text, or a new one.</summary>
    private static TermGroup? Term(Entry entry, string code, string text, TermbaseDefinition definition)
    {
        if (text.Length == 0 || code.Length == 0) return null;
        var language = DataCategories.LanguageFor(entry, code, definition);
        return language.Terms.FirstOrDefault(t => t.Text == text) ?? language.AddTerm(text);
    }

    private static void Category(TermGroup? term, DataCategory category, string value, TermbaseDefinition definition)
    {
        if (term is null) return;
        var field = DataCategories.FieldFor(category, definition);
        var text = DataCategories.FromPicklist(category, value, definition, field);
        if (!term.Fields.Any(f => f.Type == field && f.Value == text)) term.AddField(field, text);
    }

    /// <summary>
    /// Writes a source and a target language as UTX 1.11, UTF-8 with a byte order mark: a row per pair of terms (each
    /// source term with its translation, extra translations with the first source term), the concept ID the entry's
    /// number.  Entries without a term in both languages are left out.  Returns the entries written.
    /// </summary>
    public static int Write(TtbTermbase termbase, string path, string sourceLanguage, string targetLanguage, IReadOnlyList<int>? ids = null,
        IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        var definition = termbase.Definition;
        var src = definition.Index(sourceLanguage) ?? throw new ArgumentException("No such language.", nameof(sourceLanguage));
        var tgt = definition.Index(targetLanguage) ?? throw new ArgumentException("No such language.", nameof(targetLanguage));
        var list = ids ?? termbase.EntryIds();
        var full = Path.GetFullPath(path);
        var temp = full + ".part";
        var written = 0;
        try
        {
            using (var writer = new StreamWriter(temp, false, new UTF8Encoding(true)))
            {
                writer.Write(string.Create(CultureInfo.InvariantCulture,
                    $"#UTX 1.11; {DataCategories.CodeOf(src.Locale)}/{DataCategories.CodeOf(tgt.Locale)}; {DateTime.UtcNow:yyyy-MM-dd'T'HH:mm:ss'Z'}; dictionary name: {Clean(termbase.Name)}\r\n"));
                writer.Write("#src\ttgt\tsrc:pos\tterm status\tsrc:comment\tconcept ID\r\n");
                var done = 0;
                foreach (var id in list)
                {
                    cancel.ThrowIfCancellationRequested();
                    done++;
                    if (termbase.GetEntry(id) is not { } entry) continue;
                    var sources = entry.Language(src.Name)?.Terms.ToList() ?? [];
                    var targets = entry.Language(tgt.Name)?.Terms.ToList() ?? [];
                    if (sources.Count == 0 || targets.Count == 0) continue;
                    for (var i = 0; i < Math.Max(sources.Count, targets.Count); i++)
                    {
                        var s = i < sources.Count ? sources[i] : sources[0];
                        var t = i < targets.Count ? targets[i] : targets[0];
                        writer.Write(string.Join('\t', Clean(s.Text), Clean(t.Text), Pos(s), Status(t), Clean(Value(s, DataCategories.Note)), entry.Id.ToString(CultureInfo.InvariantCulture)));
                        writer.Write("\r\n");
                    }
                    written++;
                    progress?.Report((double)done / Math.Max(1, list.Count));
                }
            }
            File.Move(temp, full, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
        return written;
    }

    private static string Value(TermGroup term, DataCategory category) =>
        term.Fields.FirstOrDefault(f => DataCategories.OfField(f.Type) == category)?.Value ?? "";

    private static string Pos(TermGroup term) =>
        DataCategories.ToPicklist(DataCategories.PartOfSpeech, Value(term, DataCategories.PartOfSpeech)) is { } pos && PartsOfSpeech.Contains(pos) ? pos : "";

    private static string Status(TermGroup term) =>
        DataCategories.ToPicklist(DataCategories.AdministrativeStatus, Value(term, DataCategories.AdministrativeStatus)) is { } status
            ? Statuses.First(s => s.Tbx == status).Utx
            : "";

    private static string Clean(string text) => text.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ').Trim();
}
