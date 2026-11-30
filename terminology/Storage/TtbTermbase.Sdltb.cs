using System.Globalization;
using System.Xml;
using Microsoft.Data.Sqlite;
using Vocabula.Terminology.Languages;
using Vocabula.Terminology.Model;

namespace Vocabula.Terminology.Storage;

/// <summary>What converting an .sdltb found: how many entries it had, and how many of those Vocabula couldn't read
/// (kept as they are, with no terms in the term table).</summary>
public sealed record SdltbImportReport(int Entries, int UnreadableEntries);

/// <summary>
/// Converting between .sdltb (Jet 4, read and written through the 32-bit helper) and .ttb.  Entries, the definition,
/// catalogue, stored files and the other tables are copied as they are, with entry numbers kept; the term tables and
/// field index are rebuilt from the entries, by each format's own rules.  TDD 9.7.
/// </summary>
public sealed partial class TtbTermbase
{
    /// <summary>Tables copied from an .sdltb as they are.  Term tables and the field index are rebuilt instead.</summary>
    private static readonly string[] CopiedTables =
        ["mtSystem", "mtTermbaseProps", "mtFields", "mtIndexes", "mtCatalog", "mtCatalogObjects", "UniqueIDs", "mtLocks", "mtBlobs", "mtSearchStats", "mtConcepts"];

    /// <summary>The tables an .sdltb must have to be converted.</summary>
    private static readonly string[] SdltbRequired = ["mtConcepts", "mtIndexes", "mtCatalogObjects", "mtSystem"];

    // Column sizes in .sdltb files, which Jet enforces.
    private const int SortKeyBytes = 388, TermChars = 250, NameChars = 50, PathChars = 200;

    // ---- .sdltb to .ttb ----

    /// <summary>
    /// Makes a new .ttb from an .sdltb.  The .ttb must not exist; if anything fails it is not left behind.
    /// <paramref name="progress"/> gets each stage (#30): copying the tables (rows, once Jet has counted them), building
    /// the indexes, and making the terms (entries).  <paramref name="cancel"/> stops it, and nothing is left behind.
    /// </summary>
    public static SdltbImportReport ImportSdltb(string sdltbPath, string ttbPath, IProgress<OpenProgress>? progress = null, CancellationToken cancel = default)
    {
        if (!File.Exists(sdltbPath)) throw new TermbaseException(TermbaseError.NotFound, Path.GetFileName(sdltbPath));
        if (File.Exists(ttbPath)) throw new TermbaseException(TermbaseError.AlreadyExists, Path.GetFileName(ttbPath));
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(ttbPath))!);
        var connection = Connect(ttbPath, SqliteOpenMode.ReadWriteCreate);
        try
        {
            foreach (var sql in TtbSchema.Tables) Execute(connection, sql);
            foreach (var sql in TtbSchema.CreationPragmas) Execute(connection, sql);

            // Copying is most of the time; rebuilding the terms is the rest.
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using (var tx = connection.BeginTransaction())
            {
                long total = 0, done = 0;
                progress?.Report(new OpenProgress(OpenStage.Copying, 0, 0));
                SqliteCommand? insert = null;
                string? table = null;
                try
                {
                    JetHelper.Read(sdltbPath, ["I_*", "mtFieldsValues"], t => total = Math.Max(0, t),
                        (name, columns) =>
                        {
                            insert?.Dispose();
                            insert = null;
                            table = CopiedTables.FirstOrDefault(t => string.Equals(t, name, StringComparison.OrdinalIgnoreCase));
                            if (table is null) return;
                            seen.Add(table);
                            insert = connection.CreateCommand();
                            insert.CommandText = $"INSERT INTO \"{table}\" ({string.Join(", ", columns.Select(c => $"\"{c}\""))}) VALUES ({string.Join(", ", columns.Select((_, i) => $"$p{i}"))})";
                            for (var i = 0; i < columns.Length; i++) insert.Parameters.Add(new SqliteParameter($"$p{i}", null));
                        },
                        values =>
                        {
                            if (++done % 1000 == 0) progress?.Report(new OpenProgress(OpenStage.Copying, Math.Min(done, total), total));
                            if (insert is null) return;
                            if (table == "UniqueIDs" && values[0] is null) return;
                            for (var i = 0; i < values.Length; i++)
                                insert.Parameters[i].Value = ToSqlite(values[i], table == "mtCatalog") ?? DBNull.Value;
                            insert.ExecuteNonQuery();
                        },
                        cancel);
                }
                finally
                {
                    insert?.Dispose();
                }
                var missing = SdltbRequired.Where(t => !seen.Contains(t)).ToList();
                if (missing.Count > 0)
                    throw new TermbaseException(TermbaseError.MissingTables, Path.GetFileName(sdltbPath), string.Join(", ", missing));
                tx.Commit();
            }

            progress?.Report(new OpenProgress(OpenStage.Indexing, 0, 0));
            foreach (var sql in TtbSchema.Indexes)
            {
                cancel.ThrowIfCancellationRequested();
                Execute(connection, sql);
            }
            foreach (var sql in TtbSchema.FullText) Execute(connection, sql);
            var report = RebuildTerms(connection, progress, cancel);
            connection.Dispose();
            return report;
        }
        catch
        {
            connection.Dispose();
            SqliteConnection.ClearAllPools();
            foreach (var f in new[] { ttbPath, ttbPath + "-wal", ttbPath + "-shm" })
                try { File.Delete(f); } catch (IOException) { }
            throw;
        }
    }

    /// <summary>A value from Jet as SQLite stores it.  A catalogue entry with no description gets an empty one.</summary>
    private static object? ToSqlite(object? value, bool catalog) => value switch
    {
        null when catalog => "",
        bool b => b ? 1 : 0,
        short s => (long)s,
        byte b => (long)b,
        DateTime t => t.ToString("s", CultureInfo.InvariantCulture),
        _ => value,
    };

    /// <summary>The term table and field index, from the entries, by .ttb rules (as <see cref="WriteEntry"/> writes them).</summary>
    private static SdltbImportReport RebuildTerms(SqliteConnection c, IProgress<OpenProgress>? progress, CancellationToken cancel)
    {
        var indexes = Query(c, "SELECT Id, Name, Locale FROM mtIndexes ORDER BY Id", r => new TermIndex(r.GetInt64(0), r.GetString(1), r.GetString(2))).ToList();
        var count = (int)Scalar<long>(c, "SELECT COUNT(*) FROM mtConcepts");
        var unreadable = 0;
        progress?.Report(new OpenProgress(OpenStage.Terms, 0, count));
        using var tx = c.BeginTransaction();
        using var term = c.CreateCommand();
        term.CommandText = "INSERT INTO mtTerms (TermText, IndexId, ConceptId) VALUES ($t, $i, $c)";
        term.Parameters.Add(new SqliteParameter("$t", null));
        term.Parameters.Add(new SqliteParameter("$i", null));
        term.Parameters.Add(new SqliteParameter("$c", null));
        using var field = c.CreateCommand();
        field.CommandText = "INSERT INTO mtFieldsValues (\"Index\", Level, Path, EntryId, Value, CompleteValue) VALUES ($x, $l, $p, $e, $v, $c)";
        foreach (var p in new[] { "$x", "$l", "$p", "$e", "$v", "$c" }) field.Parameters.Add(new SqliteParameter(p, null));

        var done = 0;
        foreach (var (id, text) in Query(c, "SELECT ConceptId, Text FROM mtConcepts ORDER BY ConceptId", r => (r.GetInt32(0), r.GetString(1))))
        {
            if (++done % 500 == 0)
            {
                cancel.ThrowIfCancellationRequested();
                progress?.Report(new OpenProgress(OpenStage.Terms, done, count));
            }
            Entry entry;
            try
            {
                entry = Entry.FromStored(text);
            }
            catch (XmlException)
            {
                unreadable++;
                continue;
            }
            foreach (var t in EntryRows.Terms(entry))
            {
                if (t.Text.Length == 0) continue;
                var index = FindIndex(indexes, t.IndexName, t.Locale);
                if (index is null) continue;
                term.Parameters[0].Value = t.Text;
                term.Parameters[1].Value = index.Id;
                term.Parameters[2].Value = id;
                term.ExecuteNonQuery();
            }
            foreach (var f in EntryRows.FieldValues(entry))
            {
                field.Parameters[0].Value = f.Index;
                field.Parameters[1].Value = f.Level;
                field.Parameters[2].Value = f.Path;
                field.Parameters[3].Value = id;
                field.Parameters[4].Value = f.Value;
                field.Parameters[5].Value = (object?)f.CompleteValue ?? DBNull.Value;
                field.ExecuteNonQuery();
            }
        }
        tx.Commit();
        return new SdltbImportReport(count, unreadable);
    }

    private static TermIndex? FindIndex(List<TermIndex> indexes, string name, string locale) =>
        indexes.FirstOrDefault(i => string.Equals(i.Name, name, StringComparison.OrdinalIgnoreCase) && string.Equals(i.Locale, locale, StringComparison.OrdinalIgnoreCase))
        ?? indexes.FirstOrDefault(i => string.Equals(i.Name, name, StringComparison.OrdinalIgnoreCase));

    // ---- .ttb to .sdltb ----

    /// <summary>The tables of a new .sdltb, as MultiTerm makes them (read from existing files).</summary>
    private static readonly string[] SdltbTables =
    [
        "CREATE TABLE [mtBlobs] ([objectid] LONG NOT NULL, [conceptid] LONG NOT NULL, [blob] MEMO NOT NULL, [name] TEXT(50) NOT NULL, CONSTRAINT [blobPK] PRIMARY KEY ([objectid]))",
        "CREATE TABLE [mtCatalog] ([ObjectID] LONG NOT NULL, [Name] TEXT(50) NOT NULL, [UserID] LONG NOT NULL, [RoleID] LONG NOT NULL, [ObjectType] LONG NOT NULL, [SystemObject] BIT NOT NULL, [Description] MEMO NULL, [Version] SMALLINT NOT NULL, CONSTRAINT [CatalogObjectsPK] PRIMARY KEY ([ObjectID]), CONSTRAINT [mtCatalogUnique] UNIQUE ([Name], [ObjectType]))",
        "CREATE TABLE [mtCatalogObjects] ([ObjectID] LONG NOT NULL, [Description] MEMO NOT NULL, CONSTRAINT [CatalogObjectsPK] PRIMARY KEY ([ObjectID]))",
        "CREATE TABLE [mtConcepts] ([conceptid] LONG NOT NULL, [text] MEMO NOT NULL, [incomplete] BIT NOT NULL, CONSTRAINT [ConceptsPK] PRIMARY KEY ([conceptid]))",
        "CREATE TABLE [mtFields] ([name] TEXT(50) NOT NULL, [type] SMALLINT NOT NULL, CONSTRAINT [FieldsPK] PRIMARY KEY ([name]))",
        "CREATE TABLE [mtFieldsValues] ([index] TEXT(50) NOT NULL, [level] BYTE NOT NULL, [path] TEXT(200) NOT NULL, [entryid] LONG NOT NULL, [value] TEXT(50) NOT NULL, [complete_value] MEMO NULL)",
        "CREATE TABLE [mtIndexes] ([name] TEXT(50) NOT NULL, [locale] TEXT(10) NOT NULL, CONSTRAINT [IndexesPK] PRIMARY KEY ([name], [locale]))",
        "CREATE TABLE [mtLocks] ([conceptid] LONG NOT NULL, [lock] TEXT(250) NOT NULL, [sessionid] TEXT(36) NOT NULL, CONSTRAINT [LocksPK] PRIMARY KEY ([conceptid]))",
        "CREATE TABLE [mtSearchStats] ([userId] TEXT(40) NOT NULL, [searchString] TEXT(255) NOT NULL, [searchType] LONG NOT NULL, [searchFlags] LONG NOT NULL, [indexName] TEXT(50) NOT NULL, [filterName] TEXT(50) NULL, [executionTime] DATETIME NOT NULL)",
        "CREATE TABLE [mtSystem] ([name] TEXT(100) NOT NULL, [value] MEMO NOT NULL, CONSTRAINT [SystemPK] PRIMARY KEY ([name]))",
        "CREATE TABLE [mtTermbaseProps] ([propid] LONG NOT NULL, [value] LONG NOT NULL, CONSTRAINT [propsPK] PRIMARY KEY ([propid]))",
        "CREATE TABLE [UniqueIDs] ([theName] TEXT(10) NULL, [theID] LONG NULL)",
    ];

    private static string TermTable(string index) =>
        $"CREATE TABLE [I_{index}] ([sortterm] VARBINARY({SortKeyBytes}) NOT NULL, [origterm] TEXT({TermChars}) NOT NULL, [termid] LONG NOT NULL, [conceptid] LONG NOT NULL, [topterm] SMALLINT NOT NULL)";

    private static IEnumerable<string> TermTableIndexes(string index) =>
    [
        $"CREATE INDEX [origterm_{index}_idx] ON [I_{index}] ([origterm])",
        $"CREATE INDEX [sortterm_{index}_idx] ON [I_{index}] ([sortterm], [conceptid], [origterm])",
        $"CREATE INDEX [termid_{index}_idx] ON [I_{index}] ([termid])",
    ];

    private static readonly string[] FieldIndexes =
    [
        "CREATE INDEX [fields_values_entryid_idx] ON [mtFieldsValues] ([entryid])",
        "CREATE INDEX [fields_values_idx] ON [mtFieldsValues] ([index], [level], [path], [value])",
    ];

    /// <summary>Entries sent to the helper at a time, each table's rows in one block.</summary>
    private const int ExportBatch = 500;

    /// <summary>
    /// Writes the termbase as an .sdltb: entries, definition, catalogue, stored files and the other tables as they
    /// are, and term tables with MultiTerm's sort keys and first terms, and the field index, rebuilt from the
    /// entries.  The file is written beside <paramref name="sdltbPath"/> and only replaces it once complete.
    /// <paramref name="progress"/> gets 0 to 1.
    /// </summary>
    public void ExportSdltb(string sdltbPath, IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        var full = Path.GetFullPath(sdltbPath);
        var folder = Path.GetDirectoryName(full)!;
        var temp = Path.Combine(folder, $"{Path.GetFileNameWithoutExtension(full)}.{Guid.NewGuid():N}.tmp");
        lock (_gate)
        {
            // One read transaction, so the copy is of one moment even if another program writes meanwhile.
            using var tx = _connection.BeginTransaction(deferred: true);
            try
            {
                JetHelper.Write(temp, w => WriteSdltb(w, progress, cancel), cancel);
            }
            catch (TermbaseException ex) when (ex.Error == TermbaseError.SdltbNotWritten)
            {
                // The temporary file's name means nothing to the person; name the file they chose.
                throw new TermbaseException(TermbaseError.SdltbNotWritten, [Path.GetFileName(full), ex.Values.Count > 1 ? ex.Values[1] : ex.Message], ex);
            }
        }
        try
        {
            File.Move(temp, full, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            try { File.Delete(temp); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            throw new TermbaseException(TermbaseError.SdltbNotWritten, [Path.GetFileName(full), ex.Message], ex);
        }
        progress?.Report(1);
    }

    private void WriteSdltb(JetWriter w, IProgress<double>? progress, CancellationToken cancel)
    {
        // Number fields' values go into the field index as MultiTerm sorts them (#12).
        var numberFields = Definition.Fields.Where(f => f.Type == Vocabula.Terminology.Definition.FieldType.Number).Select(f => f.Name).ToHashSet(StringComparer.Ordinal);
        var c = _connection;
        foreach (var sql in SdltbTables) w.Sql(sql);

        w.Table("mtSystem", "name", "value");
        foreach (var r in Query(c, "SELECT Name, Value FROM mtSystem", r => new object?[] { r.GetString(0), r.GetString(1) })) w.Row(r);
        w.End();

        w.Table("mtTermbaseProps", "propid", "value");
        foreach (var (id, value) in Query(c, "SELECT PropId, Value FROM mtTermbaseProps", r => (r.GetInt32(0), r.IsDBNull(1) ? "" : r.GetString(1))))
            if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v)) w.Row(id, v);
        w.End();

        w.Table("mtFields", "name", "type");
        foreach (var r in Query(c, "SELECT Name, Type FROM mtFields", r => new object?[] { r.GetString(0), (short)r.GetInt32(1) })) w.Row(r);
        w.End();

        w.Table("mtIndexes", "name", "locale");
        foreach (var i in _indexes) w.Row(i.Name, i.Locale);
        w.End();

        w.Table("mtCatalog", "ObjectID", "Name", "UserID", "RoleID", "ObjectType", "SystemObject", "Description", "Version");
        foreach (var r in Query(c, "SELECT ObjectId, Name, UserId, RoleId, ObjectType, SystemObject, Description, Version FROM mtCatalog", r => new object?[]
                 {
                     r.GetInt32(0), r.GetString(1), r.GetInt32(2), r.GetInt32(3), r.GetInt32(4), r.GetInt64(5) != 0,
                     r.IsDBNull(6) || r.GetString(6).Length == 0 ? null : r.GetString(6), (short)Math.Clamp(r.GetInt64(7), short.MinValue, short.MaxValue),
                 }))
            w.Row(r);
        w.End();

        w.Table("mtCatalogObjects", "ObjectID", "Description");
        foreach (var r in Query(c, "SELECT ObjectId, Description FROM mtCatalogObjects", r => new object?[] { r.GetInt32(0), r.GetString(1) })) w.Row(r);
        w.End();

        w.Table("mtLocks", "conceptid", "lock", "sessionid");
        foreach (var r in Query(c, "SELECT ConceptId, Lock, SessionId FROM mtLocks", r => new object?[] { r.GetInt32(0), r.GetString(1), r.GetString(2) })) w.Row(r);
        w.End();

        w.Table("mtBlobs", "objectid", "conceptid", "blob", "name");
        foreach (var r in Query(c, "SELECT ObjectId, ConceptId, Blob, Name FROM mtBlobs", r => new object?[] { r.GetInt32(0), r.GetInt32(1), r.GetString(2), Cut(r.GetString(3), NameChars) })) w.Row(r);
        w.End();

        w.Table("mtSearchStats", "userId", "searchString", "searchType", "searchFlags", "indexName", "filterName", "executionTime");
        foreach (var r in Query(c, "SELECT UserId, SearchString, SearchType, SearchFlags, IndexName, FilterName, ExecutionTime FROM mtSearchStats", SearchStat))
            if (r is not null) w.Row(r);
        w.End();

        // Entries, their terms and field index rows, a batch at a time.
        var termTables = _indexes.Select(i => i.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var name in termTables) w.Sql(TermTable(name));
        var count = (int)Scalar<long>(c, "SELECT COUNT(*) FROM mtConcepts");
        var concepts = new List<object?[]>();
        var terms = termTables.ToDictionary(n => n, _ => new List<object?[]>(), StringComparer.OrdinalIgnoreCase);
        var fields = new List<object?[]>();
        int termId = 0, maxConcept = 0, done = 0;

        void Flush()
        {
            w.Table("mtConcepts", "conceptid", "text", "incomplete");
            foreach (var r in concepts) w.Row(r);
            w.End();
            foreach (var (name, rows) in terms.Where(t => t.Value.Count > 0))
            {
                w.Table("I_" + name, "sortterm", "origterm", "termid", "conceptid", "topterm");
                foreach (var r in rows) w.Row(r);
                w.End();
                rows.Clear();
            }
            w.Table("mtFieldsValues", "index", "level", "path", "entryid", "value", "complete_value");
            foreach (var r in fields) w.Row(r);
            w.End();
            concepts.Clear();
            fields.Clear();
            progress?.Report((double)done / Math.Max(1, count));
        }

        foreach (var (id, text, incomplete) in Query(c, "SELECT ConceptId, Text, Incomplete FROM mtConcepts ORDER BY ConceptId", r => (r.GetInt32(0), r.GetString(1), r.GetInt64(2) != 0)))
        {
            done++;
            maxConcept = Math.Max(maxConcept, id);
            concepts.Add([id, text, incomplete]);
            Entry? entry;
            try
            {
                entry = Entry.FromStored(text);
            }
            catch (XmlException)
            {
                entry = null;
            }
            if (entry is not null)
            {
                foreach (var lg in entry.Languages)
                {
                    var index = FindIndex(lg.IndexName, lg.Locale);
                    if (index is null || !terms.TryGetValue(index.Name, out var rows)) continue;
                    var top = true;
                    foreach (var tg in lg.Terms)
                    {
                        var term = Cut(EntryRows.SdltbTerm(tg.Text), TermChars);
                        if (term.Length == 0) continue;
                        var key = MultiTermSortKey.For(term, index.Locale, Definition.CaseSensitive, Definition.IgnoreNonAlpha);
                        if (key.Length > SortKeyBytes) key = key[..SortKeyBytes];
                        rows.Add([key, term, ++termId, id, (short)(top ? 1 : 0)]);
                        top = false;
                    }
                }
                foreach (var f in EntryRows.SdltbFieldValues(entry, numberFields))
                    fields.Add([Cut(f.Index, NameChars), (byte)f.Level, Cut(f.Path, PathChars), id, f.Value, f.CompleteValue]);
            }
            if (concepts.Count >= ExportBatch) Flush();
        }
        Flush();

        // The counters hold the next free number of each kind.
        var stored = Query(c, "SELECT TheName, TheId FROM UniqueIDs", r => (r.GetString(0), r.GetInt64(1)))
            .GroupBy(u => u.Item1, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Max(u => u.Item2), StringComparer.OrdinalIgnoreCase);
        var next = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase)
        {
            ["concept"] = maxConcept + 1L,
            ["language"] = 1,
            ["term"] = termId + 1L,
            ["blob"] = Scalar<long>(c, "SELECT COALESCE(MAX(ObjectId), 0) FROM mtBlobs") + 1,
            ["catalog"] = Scalar<long>(c, "SELECT COALESCE(MAX(ObjectId), 0) FROM mtCatalog") + 1,
        };
        w.Table("UniqueIDs", "theName", "theID");
        foreach (var name in next.Keys.Union(stored.Keys, StringComparer.OrdinalIgnoreCase))
            w.Row(name, (int)Math.Max(next.GetValueOrDefault(name), stored.GetValueOrDefault(name)));
        w.End();

        foreach (var name in termTables)
            foreach (var sql in TermTableIndexes(name)) w.Sql(sql);
        foreach (var sql in FieldIndexes) w.Sql(sql);
    }

    /// <summary>A search statistics row as Jet stores it, or null when a value can't be read back.</summary>
    private static object?[]? SearchStat(SqliteDataReader r)
    {
        var s = Enumerable.Range(0, 7).Select(i => r.IsDBNull(i) ? null : Convert.ToString(r.GetValue(i), CultureInfo.InvariantCulture)).ToArray();
        if (!int.TryParse(s[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var type)
            || !int.TryParse(s[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out var flags)
            || !DateTime.TryParse(s[6], CultureInfo.InvariantCulture, DateTimeStyles.None, out var when))
            return null;
        return [s[0] ?? "", s[1] ?? "", type, flags, s[4] ?? "", s[5], when];
    }

    private static string Cut(string s, int length) => s.Length > length ? s[..length] : s;
}
