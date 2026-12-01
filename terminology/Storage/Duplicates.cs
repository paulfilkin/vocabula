using System.Globalization;
using System.Xml.Linq;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Model;

namespace Vocabula.Terminology.Storage;

/// <summary>How terms count as the same when looking for duplicates (#52).</summary>
public enum DuplicateMatch
{
    Exactly,
    IgnoringCase,
    IgnoringCaseAndAccents,
}

/// <summary>Entries that share a term in a language: the language, the term as one of them has it, and the entries.</summary>
public sealed record DuplicateGroup(string Language, string Term, IReadOnlyList<int> Entries)
{
    /// <summary>
    /// This group as a later search found it (#93): the group in the same language with the same term (ignoring case and
    /// accents) and at least one of the same entries, or null when it is gone (merged, deleted, or the term changed).
    /// </summary>
    public DuplicateGroup? FoundIn(IEnumerable<DuplicateGroup> later) => later.FirstOrDefault(g =>
        string.Equals(g.Language, Language, StringComparison.OrdinalIgnoreCase)
        && string.Compare(g.Term, Term, CultureInfo.InvariantCulture, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) == 0
        && g.Entries.Intersect(Entries).Any());
}

/// <summary>
/// A field that occurs once where entries being merged have different values: where it is (a key the choices use, the
/// field, the language and term), and the values with the entry each came from.  <see cref="Chosen"/> is the one used.
/// </summary>
public sealed record MergeConflict(string Key, string Field, string? Language, string? Term, IReadOnlyList<(int EntryId, string Value)> Options, int Chosen);

/// <summary>A merged entry and the differences it had to choose between.</summary>
public sealed record MergeResult(Entry Merged, IReadOnlyList<MergeConflict> Conflicts);

/// <summary>
/// Merges entries into one (#52), as a pure function on their XML: the first entry is kept and the others' languages,
/// terms and fields are added to it.  Identical terms in a language become one, with their fields combined; fields
/// that can repeat keep every distinct value; a field that occurs once and has different values is a conflict, settled
/// by <paramref name="choices"/> (conflict key to option index; the first value otherwise).  History stays with the
/// level it belongs to.
/// </summary>
public static class DuplicateMerge
{
    public static MergeResult Build(IReadOnlyList<Entry> entries, TermbaseDefinition definition, IReadOnlyDictionary<string, int>? choices = null)
    {
        if (entries.Count == 0) throw new ArgumentException("There are no entries to merge.", nameof(entries));
        var merged = entries[0].Clone();
        var keptId = entries[0].Id;
        // For each once-only field with differing values: its key, where it is, and each value's descripGrp.
        var conflicts = new Dictionary<string, (string Field, string? Language, string? Term, XElement Target, List<(int Entry, XElement Group)> Options)>(StringComparer.Ordinal);

        void MergeFields(XElement target, XElement source, StructureNode? level, string key, int sourceId, string? language, string? term)
        {
            foreach (var group in Field.In(source).Select(f => f.Xml).ToList())
            {
                var name = (string?)group.Element("descrip")?.Attribute("type") ?? "";
                var existing = Field.In(target).Where(f => f.Type == name).Select(f => f.Xml).ToList();
                if (existing.Any(e => Same(e, group))) continue;
                var once = level?.Children.FirstOrDefault(c => c.Level == StructureLevel.Field && c.Name == name) is { Multiple: false };
                if (!once || existing.Count == 0)
                {
                    // Beside the field's other values when it has some, otherwise after the level's fields.
                    if (existing.Count > 0) existing[^1].AddAfterSelf(new XElement(group));
                    else AddField(target, new XElement(group));
                    continue;
                }
                var k = $"{key}|{name}";
                if (!conflicts.TryGetValue(k, out var c))
                    conflicts[k] = c = (name, language, term, existing[0], [(keptId, new XElement(existing[0]))]);
                if (!c.Options.Any(o => Same(o.Group, group))) c.Options.Add((sourceId, new XElement(group)));
            }
        }
        foreach (var other in entries.Skip(1))
        {
            MergeFields(merged.Xml, other.Xml, definition.Structure, "E", other.Id, null, null);
            foreach (var lg in other.Languages)
            {
                var into = merged.Language(lg.IndexName);
                if (into is null)
                {
                    var copy = new XElement(lg.Xml);
                    var last = merged.Xml.Elements("languageGrp").LastOrDefault();
                    if (last is not null) last.AddAfterSelf(copy); else merged.Xml.Add(copy);
                    continue;
                }
                MergeFields(into.Xml, lg.Xml, definition.IndexLevel, "L|" + lg.IndexName, other.Id, lg.IndexName, null);
                foreach (var tg in lg.Terms)
                {
                    var same = into.Terms.FirstOrDefault(t => string.Equals(t.Text, tg.Text, StringComparison.Ordinal));
                    if (same is null)
                    {
                        var copy = new XElement(tg.Xml);
                        var lastTerm = into.Xml.Elements("termGrp").LastOrDefault();
                        if (lastTerm is not null) lastTerm.AddAfterSelf(copy); else into.Xml.Add(copy);
                        continue;
                    }
                    MergeFields(same.Xml, tg.Xml, definition.TermLevel, $"T|{lg.IndexName}|{tg.Text}", other.Id, lg.IndexName, tg.Text);
                }
            }
        }

        var list = new List<MergeConflict>();
        foreach (var (key, c) in conflicts)
        {
            var chosen = choices is not null && choices.TryGetValue(key, out var i) && i >= 0 && i < c.Options.Count ? i : 0;
            if (chosen != 0) c.Target.ReplaceWith(new XElement(c.Options[chosen].Group));
            list.Add(new MergeConflict(key, c.Field, c.Language, c.Term,
                c.Options.Select(o => (o.Entry, new Field(o.Group).Value)).ToList(), chosen));
        }
        return new MergeResult(merged, list);
    }

    /// <summary>Two fields are the same when their values (cross-references included) are; history doesn't count.</summary>
    private static bool Same(XElement a, XElement b) =>
        a.Element("descrip")?.ToString(SaveOptions.DisableFormatting) == b.Element("descrip")?.ToString(SaveOptions.DisableFormatting)
        && string.Join("", Field.In(a).Select(f => f.Xml.ToString(SaveOptions.DisableFormatting))) == string.Join("", Field.In(b).Select(f => f.Xml.ToString(SaveOptions.DisableFormatting)));

    /// <summary>Adds a field after the level's other fields, as the model does (before languages or terms).</summary>
    private static void AddField(XElement level, XElement group)
    {
        var last = level.Elements("descripGrp").LastOrDefault();
        if (last is not null) { last.AddAfterSelf(group); return; }
        var before = level.Elements().FirstOrDefault(e => e.Name.LocalName is "languageGrp" or "termGrp");
        if (before is not null) before.AddBeforeSelf(group); else level.Add(group);
    }
}

/// <summary>A termbase file's size and how much of it is free space that compacting would give back.</summary>
public sealed record CompactInfo(long Size, long Free);

public sealed partial class TtbTermbase
{
    /// <summary>
    /// Entries that share a term (#52), in one language or each, compared exactly, ignoring case, or ignoring case and
    /// accents, by the language's own rules.  Groups are in alphabetical order of their term within each language.
    /// With <paramref name="among"/>, only those entries are compared (a filter's, #53).
    /// </summary>
    public List<DuplicateGroup> FindDuplicates(string? language, DuplicateMatch match, IProgress<double>? progress = null, CancellationToken cancel = default, IReadOnlySet<int>? among = null)
    {
        var indexes = _indexes.Where(i => language is null || string.Equals(i.Name, language, StringComparison.OrdinalIgnoreCase)).ToList();
        var groups = new List<DuplicateGroup>();
        var done = 0;
        foreach (var index in indexes)
        {
            cancel.ThrowIfCancellationRequested();
            List<(string Text, int Entry)> terms;
            lock (_gate)
                terms = Query(_connection, "SELECT TermText, ConceptId FROM mtTerms WHERE IndexId = $i", r => (r.GetString(0), r.GetInt32(1)), ("$i", index.Id)).ToList();
            var culture = Languages.MultiTermLocales.ToCulture(index.Locale) ?? CultureInfo.InvariantCulture;
            var options = match switch
            {
                DuplicateMatch.IgnoringCase => CompareOptions.IgnoreCase | CompareOptions.IgnoreWidth | CompareOptions.IgnoreKanaType,
                DuplicateMatch.IgnoringCaseAndAccents => CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace | CompareOptions.IgnoreWidth | CompareOptions.IgnoreKanaType,
                _ => CompareOptions.None,
            };
            string Key(string text) => match == DuplicateMatch.Exactly
                ? text.Trim()
                // Width variants (half-width katakana, full-width Latin) are the same term: folded first (NFKC),
                // as the language's own rules may keep them apart.
                : Convert.ToBase64String(culture.CompareInfo.GetSortKey(text.Trim().Normalize(System.Text.NormalizationForm.FormKC), options).KeyData);
            var found = terms.Where(t => t.Text.Trim().Length > 0 && (among is null || among.Contains(t.Entry)))
                .GroupBy(t => Key(t.Text), StringComparer.Ordinal)
                .Select(g => (Term: g.GroupBy(t => t.Text).OrderByDescending(x => x.Count()).ThenBy(x => x.Key, StringComparer.Ordinal).First().Key,
                    Entries: g.Select(t => t.Entry).Distinct().Order().ToList()))
                .Where(g => g.Entries.Count > 1)
                .OrderBy(g => g.Term, culture.CompareInfo.GetStringComparer(CompareOptions.IgnoreCase));
            foreach (var (term, entries) in found) groups.Add(new DuplicateGroup(index.Name, term, entries));
            progress?.Report(++done / (double)Math.Max(1, indexes.Count));
        }
        return groups;
    }

    /// <summary>
    /// Saves a merge in one transaction (#52): <paramref name="merged"/> takes the place of entry <paramref name="keep"/>
    /// (with a modification by <paramref name="user"/>; its terms and fields keep their history, as an edit does), the
    /// other entries are deleted after their files are copied to it, and cross-references to their numbers anywhere in
    /// the termbase point to it instead.  Returns what puts it all back (<see cref="UndoBatch"/>).
    /// </summary>
    public BatchUndo MergeEntries(int keep, Entry merged, IReadOnlyList<int> others, string user)
    {
        EnsureWritable();
        var undo = new BatchUndo();
        var now = DateTime.Now;
        List<(long Id, string Blob, string Name)> Files(int id) =>
            Query(_connection, "SELECT ObjectId, Blob, Name FROM mtBlobs WHERE ConceptId = $id AND ObjectId > 0", r => (r.GetInt64(0), r.GetString(1), r.GetString(2)), ("$id", id)).ToList();
        lock (_gate)
        {
            try
            {
                using var tx = _connection.BeginTransaction();
                using var recording = Recording(ChangeSource.Duplicates, user, now);
                var storedText = Scalar<string>(_connection, "SELECT Text FROM mtConcepts WHERE ConceptId = $id", ("$id", keep))
                    ?? throw new EntryChangedException(keep, deleted: true);
                var keepFiles = Files(keep);
                var gone = new List<(int Id, string Text, List<(long, string, string)> Files)>();
                foreach (var id in others.Where(o => o != keep).Distinct())
                {
                    var text = Scalar<string>(_connection, "SELECT Text FROM mtConcepts WHERE ConceptId = $id", ("$id", id))
                        ?? throw new EntryChangedException(id, deleted: true);
                    if (Scalar<long>(_connection, "SELECT COUNT(*) FROM mtLocks WHERE ConceptId = $id", ("$id", id)) > 0)
                        throw new TermbaseException(TermbaseError.EntryLocked, id.ToString(CultureInfo.InvariantCulture));
                    gone.Add((id, text, Files(id)));
                }

                // The merged entry first, while the others' files are still there to copy.
                var stored = Entry.FromStored(storedText);
                merged.Id = keep;
                StampChangedTerms(merged, stored, user, now);
                StampChangedFields(merged, stored, user, now);
                StampModified(merged.Xml, user, now);
                WriteEntry(merged, insert: false);
                undo.Changed.Add((keep, storedText, merged.ToStored(), keepFiles));
                foreach (var (id, text, files) in gone)
                {
                    DeleteRows(id);
                    undo.Deleted.Add((id, text, files));
                }

                // Links to the merged-away numbers now lead to the merged entry.
                var numbers = gone.Select(g => g.Id.ToString(CultureInfo.InvariantCulture)).ToHashSet(StringComparer.Ordinal);
                var linking = Query(_connection, "SELECT ConceptId, Text FROM mtConcepts WHERE Text LIKE '%Clink%'", r => (r.GetInt32(0), r.GetString(1))).ToList();
                foreach (var (id, text) in linking)
                {
                    var entry = id == keep ? merged : Entry.FromStored(text);
                    var changed = false;
                    foreach (var link in entry.Xml.Descendants("xref").Select(x => x.Attribute("Clink")).OfType<XAttribute>())
                        if (numbers.Contains(link.Value.Trim())) { link.Value = keep.ToString(CultureInfo.InvariantCulture); changed = true; }
                    if (!changed) continue;
                    if (id == keep)
                    {
                        WriteEntry(merged, insert: false);
                        undo.Changed[0] = (keep, storedText, merged.ToStored(), keepFiles);
                        continue;
                    }
                    entry.Id = id;
                    StampModified(entry.Xml, user, now);
                    WriteEntry(entry, insert: false);
                    undo.Changed.Add((id, text, entry.ToStored(), Files(id)));
                }
                tx.Commit();
            }
            finally
            {
                TermsChanged();
            }
        }
        return undo;
    }

    /// <summary>The file's size (with its write-ahead log) and the free space in it, from SQLite's free pages.</summary>
    public CompactInfo CompactInfo()
    {
        lock (_gate)
        {
            var pageSize = Scalar<long>(_connection, "PRAGMA page_size");
            var free = Scalar<long>(_connection, "PRAGMA freelist_count") * pageSize;
            return new CompactInfo(FileSize(), free);
        }
    }

    private long FileSize()
    {
        long Size(string p) => File.Exists(p) ? new FileInfo(p).Length : 0;
        return Size(FilePath) + Size(FilePath + "-wal");
    }

    /// <summary>
    /// Compacts the file (#52): the write-ahead log is moved in, then SQLite's VACUUM rebuilds the file without its free
    /// space.  Entries and their numbers stay as they are.  Refused with <see cref="TermbaseError.CompactBusy"/>, and
    /// nothing changed, while another program is using the file.  Returns the size before and after.
    /// </summary>
    public (long Before, long After) Compact()
    {
        EnsureWritable();
        lock (_gate)
        {
            var before = FileSize();
            try
            {
                Execute(_connection, "PRAGMA wal_checkpoint(TRUNCATE)");
                Execute(_connection, "VACUUM");
                Execute(_connection, "PRAGMA wal_checkpoint(TRUNCATE)");
            }
            catch (Microsoft.Data.Sqlite.SqliteException ex) when (ex.SqliteErrorCode is 5 or 6)
            {
                throw new TermbaseException(TermbaseError.CompactBusy, [Path.GetFileName(FilePath)], ex);
            }
            // The browse lists are kept: entries and their terms are as they were.
            return (before, FileSize());
        }
    }
}
