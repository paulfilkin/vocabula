using System.Globalization;
using System.Xml.Linq;
using Microsoft.Data.Sqlite;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Model;

namespace Vocabula.Terminology.Storage;

/// <summary>A language index of an open termbase: its row id, name and language code.</summary>
public sealed record TermIndex(long Id, string Name, string Locale);

// TermbaseException, EntryChangedException and the warnings are in TermbaseErrors.cs.

/// <summary>
/// A .ttb termbase: SQLite with the MultiTerm tables, a term table and a full-text index.  One connection stays open
/// while the termbase is; every write is one short transaction, so another program (such as Trados Studio) can use the
/// same file between them.  Calls are serialised; use the object from one thread at a time or let it lock.
/// Research: Docs/Research/TTB_Format_Findings.md 2 and 7.
/// </summary>
public sealed partial class TtbTermbase : IDisposable
{
    /// <summary>How long a write waits for another program's transaction to finish, in seconds.</summary>
    private const int BusyTimeoutSeconds = 30;

    private readonly SqliteConnection _connection;
    private readonly object _gate = new();
    private List<TermIndex> _indexes = [];

    private TtbTermbase(string path, SqliteConnection connection, bool readOnly)
    {
        FilePath = path;
        _connection = connection;
        ReadOnly = readOnly;
    }

    public string FilePath { get; }
    public bool ReadOnly { get; }

    /// <summary>True when the termbase was asked to open for writing but its file can't be written, so it is read-only.</summary>
    public bool WriteProtected { get; private init; }

    /// <summary>The termbase definition, read when the termbase was opened.</summary>
    public TermbaseDefinition Definition { get; private set; } = new();

    /// <summary>The termbase's name (its friendly name), or the file name when it has none.</summary>
    public string Name { get; private set; } = "";

    /// <summary>Things that are wrong with the file but don't stop it being used.</summary>
    public IReadOnlyList<TermbaseWarning> Warnings { get; private set; } = [];

    public IReadOnlyList<TermIndex> Indexes => _indexes;

    // ---- creating and opening ----

    /// <summary>
    /// Creates a new, empty .ttb termbase from a definition.  The file must not exist.  The definition's languages
    /// become the indexes, its fields the field list, and it is stored with its schema and template entries, and with
    /// the <paramref name="filters"/> given (#53).
    /// </summary>
    public static TtbTermbase Create(string path, TermbaseDefinition definition, IEnumerable<StarterFilter>? filters = null)
    {
        if (!path.EndsWith(".ttb", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("A termbase file name must end in .ttb.", nameof(path));
        if (File.Exists(path))
            throw new TermbaseException(TermbaseError.AlreadyExists, Path.GetFileName(path));
        if (string.IsNullOrWhiteSpace(definition.Name))
            throw new ArgumentException("The termbase needs a name.", nameof(definition));
        if (definition.Languages.Count == 0)
            throw new ArgumentException("The termbase needs at least one language.", nameof(definition));

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var connection = Connect(path, SqliteOpenMode.ReadWriteCreate);
        try
        {
            foreach (var sql in TtbSchema.Tables) Execute(connection, sql);
            foreach (var sql in TtbSchema.CreationPragmas) Execute(connection, sql);
            foreach (var sql in TtbSchema.Indexes) Execute(connection, sql);
            foreach (var sql in TtbSchema.FullText) Execute(connection, sql);

            var xml = definition.ToXml();
            var schema = xml.Element("Schema")!.Element("Schema")!;
            using (var tx = connection.BeginTransaction())
            {
                foreach (var name in new[] { "concept", "language", "term", "blob", "catalog" })
                    Execute(connection, "INSERT INTO UniqueIDs (TheName, TheId) VALUES ($n, 1)", ("$n", name));
                Execute(connection, "INSERT INTO mtSystem (Name, Value) VALUES ('definition', $v)", ("$v", schema.ToString(SaveOptions.DisableFormatting)));
                foreach (var lang in definition.Languages)
                    Execute(connection, "INSERT INTO mtIndexes (Name, Locale) VALUES ($n, $l)", ("$n", lang.Name), ("$l", lang.Locale));
                foreach (var field in definition.Fields)
                    Execute(connection, "INSERT INTO mtFields (Name, Type) VALUES ($n, $t)", ("$n", field.Name), ("$t", (int)field.Type));
                foreach (var (id, value) in new[] { (1, "1"), (2, "1"), (4, "910"), (5, "1") })
                    Execute(connection, "INSERT INTO mtTermbaseProps (PropId, Value) VALUES ($i, $v)", ("$i", id), ("$v", value));
                AddBlob(connection, TtbSchema.BlobFriendlyName, definition.Name, "FriendlyName");
                AddBlob(connection, TtbSchema.BlobDescription, definition.Description, "Description");
                AddBlob(connection, TtbSchema.BlobCopyright, definition.Copyright, "txt");

                var definitionText = xml.ToString(SaveOptions.DisableFormatting);
                Execute(connection,
                    "INSERT INTO mtCatalog (Name, UserId, RoleId, ObjectType, SystemObject, Description, Version) VALUES ($n, -1, -1, $t, 1, $d, $v)",
                    ("$n", "Default input model"), ("$t", TtbSchema.CatalogInputModel),
                    ("$d", "Contains all fields and structure defined by the termbase definition."), ("$v", TtbSchema.CatalogVersion));
                Execute(connection, "INSERT INTO mtCatalogObjects (ObjectId, Description) VALUES (last_insert_rowid(), $d)", ("$d", definitionText));
                Execute(connection, "INSERT INTO mtCatalogObjects (ObjectId, Description) VALUES ($i, $d)", ("$i", TtbSchema.DefinitionObjectId), ("$d", definitionText));
                AddLayout(connection);
                foreach (var f in filters ?? [])
                    AddFilter(connection, f.Name, f.Description, FilterXml.Write(f.Conditions, definition), system: true);
                tx.Commit();
            }
            connection.Dispose();
        }
        catch
        {
            connection.Dispose();
            SqliteConnection.ClearAllPools();
            foreach (var f in new[] { path, path + "-wal", path + "-shm" })
                try { File.Delete(f); } catch (IOException) { }
            throw;
        }
        return Open(path);
    }

    /// <summary>Adds Vocabula's layout to the catalogue, so other programs' viewers can show entries.</summary>
    private static void AddLayout(SqliteConnection c)
    {
        Execute(c,
            "INSERT INTO mtCatalog (Name, UserId, RoleId, ObjectType, SystemObject, Description, Version) VALUES ($n, -1, -1, $t, 1, $d, $v)",
            ("$n", VocabulaLayout.Name), ("$t", TtbSchema.CatalogStyleSheet), ("$d", VocabulaLayout.Description), ("$v", TtbSchema.CatalogVersion));
        Execute(c, "INSERT INTO mtCatalogObjects (ObjectId, Description) VALUES (last_insert_rowid(), $d)", ("$d", VocabulaLayout.Body));
    }

    /// <summary>
    /// A termbase with no layout at all (such as one made by an earlier Vocabula) shows no entries in other programs'
    /// viewers; opened for writing, it gets Vocabula's layout.  Termbases that have layouts are left as they are.
    /// </summary>
    private void AddLayoutIfNone()
    {
        if (ReadOnly) return;
        if (Scalar<long>(_connection, "SELECT COUNT(*) FROM mtCatalog WHERE ObjectType = $t", ("$t", TtbSchema.CatalogStyleSheet)) > 0) return;
        using var tx = _connection.BeginTransaction();
        AddLayout(_connection);
        tx.Commit();
        AddedLayout = true;
    }

    /// <summary>True when opening added Vocabula's layout to a termbase that had none.</summary>
    public bool AddedLayout { get; private set; }

    private static void AddBlob(SqliteConnection c, int id, string value, string name)
    {
        if (string.IsNullOrEmpty(value)) return;
        Execute(c, "INSERT INTO mtBlobs (ObjectId, ConceptId, Blob, Name) VALUES ($i, $i, $b, $n)", ("$i", id), ("$b", value), ("$n", name));
    }

    /// <summary>
    /// Opens a .ttb termbase, checking it has what termbases need.  A file that can't be written (read-only attribute,
    /// permissions, read-only media) is opened read-only even when <paramref name="readOnly"/> is false.
    /// </summary>
    public static TtbTermbase Open(string path, bool readOnly = false)
    {
        if (!File.Exists(path)) throw new TermbaseException(TermbaseError.NotFound, Path.GetFileName(path));
        SqliteConnection connection;
        var writeProtected = false;
        try
        {
            connection = Connect(path, readOnly ? SqliteOpenMode.ReadOnly : SqliteOpenMode.ReadWrite);
            // SQLite opens a write-protected file read-only without saying so; ask it which it did.
            writeProtected = !readOnly && SQLitePCL.raw.sqlite3_db_readonly(connection.Handle, "main") == 1;
        }
        catch (SqliteException ex)
        {
            throw new TermbaseException(TermbaseError.NotATermbase, [Path.GetFileName(path), ex.Message], ex);
        }
        var tb = new TtbTermbase(path, connection, readOnly || writeProtected) { WriteProtected = writeProtected };
        try
        {
            tb.Load();
        }
        catch
        {
            connection.Dispose();
            throw;
        }
        return tb;
    }

    private static SqliteConnection Connect(string path, SqliteOpenMode mode)
    {
        var c = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = mode,
            Pooling = false,
            DefaultTimeout = BusyTimeoutSeconds,
        }.ToString());
        c.Open();
        if (mode != SqliteOpenMode.ReadOnly) Execute(c, "PRAGMA synchronous=NORMAL");
        Execute(c, $"PRAGMA busy_timeout={BusyTimeoutSeconds * 1000}");
        return c;
    }

    private void Load()
    {
        var name = Path.GetFileName(FilePath);
        string[] tables;
        try
        {
            tables = Query(_connection, "SELECT name FROM sqlite_master WHERE type IN ('table')", r => r.GetString(0)).ToArray();
        }
        catch (SqliteException ex)
        {
            throw new TermbaseException(TermbaseError.NotATermbase, [name, ex.Message], ex);
        }
        var missing = TtbSchema.RequiredTables.Where(t => !tables.Contains(t, StringComparer.OrdinalIgnoreCase)).ToList();
        if (missing.Count > 0)
            throw new TermbaseException(TermbaseError.MissingTables, name, string.Join(", ", missing));

        var definitionText = Scalar<string>(_connection, "SELECT Description FROM mtCatalogObjects WHERE ObjectId = $i", ("$i", TtbSchema.DefinitionObjectId));
        if (string.IsNullOrWhiteSpace(definitionText))
            throw new TermbaseException(TermbaseError.NoDefinition, name);
        XElement definitionXml;
        try
        {
            definitionXml = XElement.Parse(definitionText);
            Definition = TermbaseDefinition.Load(definitionXml);
        }
        catch (System.Xml.XmlException ex)
        {
            throw new TermbaseException(TermbaseError.DefinitionUnreadable, [name, ex.Message], ex);
        }
        catch (DefinitionFormatException ex)
        {
            throw new TermbaseException(TermbaseError.DefinitionIncomplete, [name, ex.Element], ex);
        }
        catch (FormatException ex)
        {
            // A value in the definition that can't be read: the reader's reason, as for XML that isn't well formed.
            throw new TermbaseException(TermbaseError.DefinitionUnreadable, [name, ex.Message], ex);
        }

        var warnings = new List<TermbaseWarning>();
        if (definitionXml.Element("Schema")?.Element("Schema") is null)
            warnings.Add(new(TermbaseWarningKind.NoSchema));

        _indexes = Query(_connection, "SELECT Id, Name, Locale FROM mtIndexes ORDER BY Id", r => new TermIndex(r.GetInt64(0), r.GetString(1), r.GetString(2))).ToList();
        foreach (var lang in Definition.Languages.Where(l => FindIndex(l.Name, l.Locale) is null))
            warnings.Add(new(TermbaseWarningKind.LanguageWithoutIndex, lang.Name, lang.Locale));

        var friendly = Scalar<string>(_connection, "SELECT Blob FROM mtBlobs WHERE ObjectId = $i", ("$i", TtbSchema.BlobFriendlyName));
        if (string.IsNullOrWhiteSpace(friendly))
            warnings.Add(new(TermbaseWarningKind.NoName));
        Name = !string.IsNullOrWhiteSpace(friendly) ? friendly : Path.GetFileNameWithoutExtension(FilePath);
        Warnings = warnings;
        AddLayoutIfNone();
    }

    // ---- reading ----

    public int EntryCount
    {
        get { lock (_gate) return (int)Scalar<long>(_connection, "SELECT COUNT(*) FROM mtConcepts"); }
    }

    /// <summary>The number of terms in each index, by index id.</summary>
    public Dictionary<long, int> TermCounts()
    {
        lock (_gate)
            return Query(_connection, "SELECT IndexId, COUNT(*) FROM mtTerms GROUP BY IndexId", r => (r.GetInt64(0), r.GetInt32(1)))
                .ToDictionary(x => x.Item1, x => x.Item2);
    }

    /// <summary>An entry by number, or null.</summary>
    public Entry? GetEntry(int id)
    {
        lock (_gate)
        {
            var text = Scalar<string>(_connection, "SELECT Text FROM mtConcepts WHERE ConceptId = $id", ("$id", id));
            return text is null ? null : Entry.FromStored(text);
        }
    }

    /// <summary>The entry's text exactly as stored, to tell later whether another program has changed it.</summary>
    public string? GetStoredText(int id)
    {
        lock (_gate) return Scalar<string>(_connection, "SELECT Text FROM mtConcepts WHERE ConceptId = $id", ("$id", id));
    }

    /// <summary>Entry numbers in order, from <paramref name="after"/>, at most <paramref name="count"/>.</summary>
    public List<int> EntryIds(int after = 0, int count = int.MaxValue)
    {
        lock (_gate)
            return Query(_connection, "SELECT ConceptId FROM mtConcepts WHERE ConceptId > $a ORDER BY ConceptId LIMIT $n",
                r => r.GetInt32(0), ("$a", after), ("$n", count)).ToList();
    }

    /// <summary>
    /// A file stored for a multimedia field (the field's <c>multimedia</c> id), or null.  Termbases keep it as base64 in a
    /// small XML wrapper (<c>&lt;root&gt;&lt;file1 dt:dt="bin.base64"&gt;…</c>), with its extension as the name.
    /// </summary>
    public StoredFile? GetFile(int id)
    {
        if (id <= 0) return null;
        (string Blob, string Name)? row;
        lock (_gate)
            row = Query(_connection, "SELECT Blob, Name FROM mtBlobs WHERE ObjectId = $i", r => (r.GetString(0), r.GetString(1)), ("$i", id))
                .Select(r => ((string, string)?)r).FirstOrDefault();
        if (row is null) return null;
        try
        {
            var data = XElement.Parse(row.Value.Blob).Elements().FirstOrDefault()?.Value ?? "";
            return new StoredFile(row.Value.Name.TrimStart('.'), Convert.FromBase64String(data));
        }
        catch (Exception ex) when (ex is System.Xml.XmlException or FormatException)
        {
            return null;
        }
    }

    /// <summary>The index for a language group: by name and code, then by name alone.  Null when there is none.</summary>
    public TermIndex? FindIndex(string name, string locale) =>
        _indexes.FirstOrDefault(i => string.Equals(i.Name, name, StringComparison.OrdinalIgnoreCase) && string.Equals(i.Locale, locale, StringComparison.OrdinalIgnoreCase))
        ?? _indexes.FirstOrDefault(i => string.Equals(i.Name, name, StringComparison.OrdinalIgnoreCase));

    // ---- writing ----

    /// <summary>
    /// Adds a new entry and gives it its number.  It gets origination and modification history at entry and term
    /// level, by <paramref name="user"/> at <paramref name="when"/> (local time).  Returns the number.
    /// </summary>
    public int AddEntry(Entry entry, string user, DateTime? when = null)
    {
        EnsureWritable();
        StampAdded(entry, user, when ?? DateTime.Now);

        lock (_gate)
        {
            using var tx = _connection.BeginTransaction();
            using var change = Recording(ChangeSource.Editing, user, when ?? DateTime.Now);
            Execute(_connection, "INSERT INTO mtConcepts (Text, Incomplete) VALUES ('', 0)");
            var id = (int)Scalar<long>(_connection, "SELECT last_insert_rowid()");
            entry.Id = id;
            WriteEntry(entry, insert: true);
            tx.Commit();
            TermsChanged();
            return id;
        }
    }

    /// <summary>Origination and modification history for a new entry, its terms and its fields that keep history.</summary>
    private void StampAdded(Entry entry, string user, DateTime now)
    {
        StampNew(entry.Xml, user, now);
        foreach (var lg in entry.Languages)
            foreach (var tg in lg.Terms)
                StampNew(tg.Xml, user, now);
        foreach (var field in HistoryFields(entry))
            StampNew(field, user, now);
    }

    /// <summary>
    /// Saves a changed entry.  Its entry-level modification history becomes <paramref name="user"/> at
    /// <paramref name="when"/>.  Terms, the field index and the text are rewritten in one transaction.
    /// </summary>
    /// <remarks>
    /// With <paramref name="expectedStored"/> (the stored text when editing began, from <see cref="GetStoredText"/>),
    /// the save is refused with <see cref="EntryChangedException"/> if another program has changed the entry since.
    /// </remarks>
    public void UpdateEntry(Entry entry, string user, DateTime? when = null, string? expectedStored = null)
    {
        EnsureWritable();
        if (entry.Id <= 0) throw new ArgumentException("The entry has no number; add it instead.", nameof(entry));
        var now = when ?? DateTime.Now;
        lock (_gate)
        {
            using var tx = _connection.BeginTransaction();
            using var change = Recording(ChangeSource.Editing, user, now);
            var storedText = Scalar<string>(_connection, "SELECT Text FROM mtConcepts WHERE ConceptId = $id", ("$id", entry.Id))
                ?? throw new EntryChangedException(entry.Id, deleted: true);
            if (expectedStored is not null && storedText != expectedStored)
                throw new EntryChangedException(entry.Id, deleted: false);
            var stored = Entry.FromStored(storedText);
            StampChangedTerms(entry, stored, user, now);
            StampChangedFields(entry, stored, user, now);
            StampModified(entry.Xml, user, now);
            WriteEntry(entry, insert: false);
            tx.Commit();
            TermsChanged();
        }
    }

    /// <summary>Deletes an entry with its terms, field index rows and stored files; <paramref name="user"/> for the change history (#20).</summary>
    public void DeleteEntry(int id, string user)
    {
        EnsureWritable();
        lock (_gate)
        {
            using var tx = _connection.BeginTransaction();
            using var change = Recording(ChangeSource.Editing, user, DateTime.Now);
            if (Scalar<long>(_connection, "SELECT COUNT(*) FROM mtLocks WHERE ConceptId = $id", ("$id", id)) > 0)
                throw new TermbaseException(TermbaseError.EntryLocked, id.ToString(CultureInfo.InvariantCulture));
            DeleteRows(id);
            tx.Commit();
            TermsChanged();
        }
    }

    /// <summary>
    /// Writes the entry's text, terms and field index rows; inside a transaction.  The change goes into the history
    /// (#20) unless <paramref name="record"/> is false, for a caller that records it itself.
    /// </summary>
    private void WriteEntry(Entry entry, bool insert, bool record = true)
    {
        var before = record && RecordHistory && !insert
            ? Scalar<string>(_connection, "SELECT Text FROM mtConcepts WHERE ConceptId = $id", ("$id", entry.Id))
            : null;
        var terms = EntryRows.Terms(entry).ToList();
        var indexIds = new List<long>();
        foreach (var t in terms)
        {
            var index = FindIndex(t.IndexName, t.Locale)
                ?? throw new TermbaseException(TermbaseError.NoIndex, t.IndexName, t.Locale);
            indexIds.Add(index.Id);
        }

        WriteFiles(entry);
        var text = entry.ToStored();
        Execute(_connection, "UPDATE mtConcepts SET Text = $t, Incomplete = 0 WHERE ConceptId = $id", ("$t", text), ("$id", entry.Id));
        if (record) Record(entry.Id, insert ? HistoryKind.Added : HistoryKind.Changed, before, text);
        if (!insert)
        {
            Execute(_connection, "DELETE FROM mtTerms WHERE ConceptId = $id", ("$id", entry.Id));
            Execute(_connection, "DELETE FROM mtFieldsValues WHERE EntryId = $id", ("$id", entry.Id));
        }
        for (var i = 0; i < terms.Count; i++)
        {
            if (terms[i].Text.Length == 0) continue;
            Execute(_connection, "INSERT INTO mtTerms (TermText, IndexId, ConceptId) VALUES ($t, $i, $c)",
                ("$t", terms[i].Text), ("$i", indexIds[i]), ("$c", entry.Id));
        }
        foreach (var f in EntryRows.FieldValues(entry))
        {
            Execute(_connection,
                "INSERT INTO mtFieldsValues (\"Index\", Level, Path, EntryId, Value, CompleteValue) VALUES ($x, $l, $p, $e, $v, $c)",
                ("$x", f.Index), ("$l", f.Level), ("$p", f.Path), ("$e", entry.Id), ("$v", f.Value), ("$c", f.CompleteValue));
        }
    }

    /// <summary>
    /// Stored files for the entry's multimedia fields, inside the write transaction.  A file attached in the editor
    /// (<see cref="Field.AttachFile"/>) is stored and the field pointed at it; a field pointing at another entry's file
    /// (after Duplicate) gets its own copy; files of this entry that no field points at any more are removed.
    /// </summary>
    private void WriteFiles(Entry entry)
    {
        var used = new List<long>();
        foreach (var group in entry.Xml.Descendants("descripGrp"))
        {
            if (group.Annotation<StoredFile>() is { } file)
            {
                Execute(_connection, "INSERT INTO mtBlobs (ConceptId, Blob, Name) VALUES ($c, $b, $n)",
                    ("$c", entry.Id), ("$b", FileBlob(file.Data)), ("$n", file.Extension));
                var id = Scalar<long>(_connection, "SELECT last_insert_rowid()");
                group.SetAttributeValue("multimedia", id);
                group.RemoveAnnotations<StoredFile>();
                used.Add(id);
            }
            else if (long.TryParse((string?)group.Attribute("multimedia"), out var existing) && existing > 0)
            {
                var owner = Scalar<long?>(_connection, "SELECT ConceptId FROM mtBlobs WHERE ObjectId = $i", ("$i", existing));
                if (owner is null) continue;
                if (owner != entry.Id)
                {
                    Execute(_connection, "INSERT INTO mtBlobs (ConceptId, Blob, Name) SELECT $c, Blob, Name FROM mtBlobs WHERE ObjectId = $i",
                        ("$c", entry.Id), ("$i", existing));
                    existing = Scalar<long>(_connection, "SELECT last_insert_rowid()");
                    group.SetAttributeValue("multimedia", existing);
                }
                used.Add(existing);
            }
        }
        var stored = Query(_connection, "SELECT ObjectId FROM mtBlobs WHERE ConceptId = $c AND ObjectId > 0", r => r.GetInt64(0), ("$c", entry.Id));
        foreach (var orphan in stored.Except(used))
            Execute(_connection, "DELETE FROM mtBlobs WHERE ObjectId = $i", ("$i", orphan));
    }

    /// <summary>A file as termbases store it: base64 in lines of 76, inside a small XML wrapper.</summary>
    private static string FileBlob(byte[] data) =>
        "<?xml version=\"1.0\"?>\r\n<root xmlns:dt=\"urn:schemas-microsoft-com:datatypes\"><file1 dt:dt=\"bin.base64\">"
        + Convert.ToBase64String(data, Base64FormattingOptions.InsertLineBreaks)
        + "</file1></root>\r\n";

    /// <summary>
    /// Term history on update, as MultiTerm keeps it (#12): a term with no history is new and gets origination and
    /// modification; a term whose text differs from every term the stored entry had in that language gets a new
    /// modification.  A change to a term's fields alone leaves its history as it was.
    /// </summary>
    private static void StampChangedTerms(Entry entry, Entry stored, string user, DateTime when)
    {
        foreach (var lg in entry.Languages)
        {
            var before = stored.Language(lg.IndexName)?.Terms.Select(t => t.Text).ToHashSet(StringComparer.Ordinal) ?? [];
            foreach (var tg in lg.Terms)
            {
                if (!tg.Xml.Elements("transacGrp").Any()) StampNew(tg.Xml, user, when);
                else if (!before.Contains(tg.Text)) StampModified(tg.Xml, user, when);
            }
        }
    }

    /// <summary>
    /// The fields of an entry whose definition keeps their history (#12): their <c>descripGrp</c>s, which hold their
    /// history after the <c>descrip</c>, as MultiTerm writes it.
    /// </summary>
    private IEnumerable<XElement> HistoryFields(Entry entry)
    {
        var kept = Definition.Fields.Where(f => f.History).Select(f => f.Name).ToHashSet(StringComparer.Ordinal);
        return kept.Count == 0
            ? []
            : entry.Xml.Descendants("descripGrp").Where(g => (string?)g.Element("descrip")?.Attribute("type") is { } t && kept.Contains(t)).ToList();
    }

    /// <summary>
    /// History of fields that keep it, on update: a field with none is new and gets origination and modification; a
    /// field whose value differs from every value the stored entry had for that field gets a new modification.
    /// </summary>
    private void StampChangedFields(Entry entry, Entry stored, string user, DateTime when)
    {
        static string Value(XElement group) => group.Element("descrip")!.ToString(SaveOptions.DisableFormatting);
        var before = HistoryFields(stored).Select(Value).ToHashSet(StringComparer.Ordinal);
        foreach (var group in HistoryFields(entry))
        {
            if (!group.Elements("transacGrp").Any()) StampNew(group, user, when);
            else if (!before.Contains(Value(group))) StampModified(group, user, when);
        }
    }

    /// <summary>Gives a level origination and modification history if it has none.</summary>
    private static void StampNew(XElement level, string user, DateTime when)
    {
        var history = level.Elements("transacGrp").ToList();
        if (history.Count > 0) return;
        AddHistory(level, "origination", user, when);
        AddHistory(level, "modification", user, when);
    }

    /// <summary>Replaces a level's modification history (keeping one), or adds it.</summary>
    private static void StampModified(XElement level, string user, DateTime when)
    {
        level.Elements("transacGrp").Where(t => (string?)t.Element("transac")?.Attribute("type") == "modification").Remove();
        AddHistory(level, "modification", user, when);
    }

    private static void AddHistory(XElement level, string type, string user, DateTime when)
    {
        var tg = new XElement("transacGrp",
            new XElement("transac", new XAttribute("type", type), user),
            new XElement("date", when.ToString(Transaction.DateFormat, CultureInfo.InvariantCulture)));
        // History goes after the term (or concept and system, or a field's value) and before fields and languages.
        var anchor = level.Elements("transacGrp").LastOrDefault()
            ?? level.Elements().LastOrDefault(e => e.Name.LocalName is "concept" or "system" or "term" or "descrip");
        if (anchor is not null) anchor.AddAfterSelf(tg);
        else level.AddFirst(tg);
    }

    private void EnsureWritable()
    {
        if (ReadOnly) throw new InvalidOperationException("The termbase is open read-only.");
    }

    // ---- maintenance ----

    /// <summary>Moves the write-ahead log into the main file, so the .ttb can be copied on its own.</summary>
    public void Checkpoint()
    {
        lock (_gate) Execute(_connection, "PRAGMA wal_checkpoint(TRUNCATE)");
    }

    public void Dispose()
    {
        lock (_gate) _connection.Dispose();
    }

    // ---- SQL helpers ----

    private static void Execute(SqliteConnection c, string sql, params (string Name, object? Value)[] parameters)
    {
        using var cmd = Command(c, sql, parameters);
        cmd.ExecuteNonQuery();
    }

    private static T? Scalar<T>(SqliteConnection c, string sql, params (string Name, object? Value)[] parameters)
    {
        using var cmd = Command(c, sql, parameters);
        var value = cmd.ExecuteScalar();
        return value is null or DBNull ? default : (T)Convert.ChangeType(value, Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T), CultureInfo.InvariantCulture);
    }

    private static IEnumerable<T> Query<T>(SqliteConnection c, string sql, Func<SqliteDataReader, T> read, params (string Name, object? Value)[] parameters)
    {
        using var cmd = Command(c, sql, parameters);
        using var r = cmd.ExecuteReader();
        var list = new List<T>();
        while (r.Read()) list.Add(read(r));
        return list;
    }

    private static SqliteCommand Command(SqliteConnection c, string sql, (string Name, object? Value)[] parameters)
    {
        var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in parameters) cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return cmd;
    }
}
