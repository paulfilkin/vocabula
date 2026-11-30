using System.Globalization;
using Vocabula.Terminology.Model;

namespace Vocabula.Terminology.Storage;

/// <summary>
/// The change history (#20): every add, change and delete Vocabula makes, recorded in a table of Vocabula's own
/// (<c>vocabulaHistory</c>) in the same transaction as the change, when <see cref="RecordHistory"/> is on.  A row holds
/// the entry's text before the change (none for an add) and a fingerprint of its text after; the text after a change is
/// the text before the next one, or the entry as it is now.
/// </summary>
public sealed partial class TtbTermbase
{
    private const string HistoryTable = "vocabulaHistory";

    private static readonly string[] HistorySchema =
    [
        """
        CREATE TABLE IF NOT EXISTS "vocabulaHistory" (
            "Id" INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
            "EntryId" INTEGER NOT NULL,
            "Kind" INTEGER NOT NULL,
            "Source" INTEGER NOT NULL,
            "User" TEXT NOT NULL,
            "Time" TEXT NOT NULL,
            "Term" TEXT NOT NULL,
            "Languages" TEXT NOT NULL,
            "Fields" TEXT NOT NULL,
            "Before" TEXT NULL,
            "AfterPrint" INTEGER NULL,
            "Outside" INTEGER NOT NULL DEFAULT 0
        )
        """,
        """CREATE INDEX IF NOT EXISTS "vocabulaHistoryEntry" ON "vocabulaHistory" ("EntryId", "Id")""",
        """CREATE INDEX IF NOT EXISTS "vocabulaHistoryTime" ON "vocabulaHistory" ("Time")""",
    ];

    /// <summary>
    /// Whether changes are recorded (#20).  Off unless turned on: the application turns it on for the .ttb files people
    /// open, not for working copies or the termbases conversions make.
    /// </summary>
    public bool RecordHistory { get; set; }

    /// <summary>How long the history is kept; applied as changes are recorded and by <see cref="PruneHistory"/>.</summary>
    public HistoryKeeping HistoryKeeping { get; set; } = HistoryKeeping.All;

    private bool _historyTable;

    /// <summary>The change being written: who, when and where from; set by each write method inside the lock.</summary>
    private Change? _change;

    private sealed class Change(TtbTermbase owner, Change? was, string user, DateTime when, ChangeSource source) : IDisposable
    {
        public string User { get; } = user;
        public DateTime When { get; } = when;
        public ChangeSource Source { get; } = source;
        public bool Pruned { get; set; }

        public void Dispose() => owner._change = was;
    }

    /// <summary>
    /// Starts a change for the history: by <paramref name="user"/> at <paramref name="when"/>, from the source the
    /// caller set with <see cref="TermbaseHistory.From"/>, or else <paramref name="source"/>.  Inside the lock.
    /// </summary>
    private Change Recording(ChangeSource source, string? user, DateTime when) =>
        _change = new Change(this, _change, user ?? "", when, TermbaseHistory.Source ?? source);

    private void EnsureHistoryTable()
    {
        if (_historyTable) return;
        foreach (var sql in HistorySchema) Execute(_connection, sql);
        AddOutsideColumn();
        _historyTable = true;
    }

    private bool HasHistoryTable()
    {
        if (_historyTable) return true;
        if (Scalar<long>(_connection, "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = $n", ("$n", HistoryTable)) == 0) return false;
        if (!ReadOnly) AddOutsideColumn();
        return _historyTable = true;
    }

    /// <summary>A table made before changes by other programs were marked has no <c>Outside</c> column; it gets one.</summary>
    private void AddOutsideColumn()
    {
        if (Scalar<long>(_connection, "SELECT COUNT(*) FROM pragma_table_info('vocabulaHistory') WHERE name = 'Outside'") == 0)
            Execute(_connection, "ALTER TABLE vocabulaHistory ADD COLUMN \"Outside\" INTEGER NOT NULL DEFAULT 0");
    }

    private static string Joined(IEnumerable<string> names)
    {
        var list = names.ToList();
        return list.Count == 0 ? "" : "\t" + string.Join("\t", list) + "\t";
    }

    private static IReadOnlyList<string> Split(string joined) => joined.Split('\t', StringSplitOptions.RemoveEmptyEntries);

    private static Entry? Parse(string? text)
    {
        if (text is null) return null;
        try { return Entry.FromStored(text); }
        catch (System.Xml.XmlException) { return null; }
    }

    /// <summary>
    /// Records a change inside the write transaction.  A save that changed nothing but the entry's own history is not
    /// listed; the last change's fingerprint is moved on instead, so the next change isn't taken for another program's.
    /// </summary>
    private void Record(long entryId, HistoryKind kind, string? before, string? after)
    {
        if (!RecordHistory || _change is not { } change) return;
        var was = Parse(before);
        var now = Parse(after);
        var differences = Exchange.EntryDiff.Between(kind == HistoryKind.Added ? Entry.New() : was ?? Entry.New(),
            kind == HistoryKind.Deleted ? Entry.New() : now ?? Entry.New());
        EnsureHistoryTable();
        // The entry differs from what Vocabula's last change left: another program changed it in between.
        if (before is not null)
        {
            var last = Query(_connection, "SELECT Id, AfterPrint FROM vocabulaHistory WHERE EntryId = $e ORDER BY Id DESC LIMIT 1",
                r => (Id: r.GetInt64(0), Print: r.IsDBNull(1) ? (long?)null : r.GetInt64(1)), ("$e", entryId)).FirstOrDefault();
            if (last.Print is { } print && print != TermbaseHistory.Fingerprint(before))
                Execute(_connection, "UPDATE vocabulaHistory SET Outside = 1 WHERE Id = $i", ("$i", last.Id));
        }
        if (kind == HistoryKind.Changed && differences.Count == 0)
        {
            Execute(_connection,
                "UPDATE vocabulaHistory SET AfterPrint = $p WHERE Id = (SELECT MAX(Id) FROM vocabulaHistory WHERE EntryId = $e)",
                ("$p", after is null ? null : TermbaseHistory.Fingerprint(after)), ("$e", entryId));
            return;
        }
        var languages = differences.Select(d => d.Language).OfType<string>().Distinct(StringComparer.Ordinal);
        var fields = differences.Select(d => d.Field).OfType<string>().Distinct(StringComparer.Ordinal);
        var named = kind == HistoryKind.Deleted ? was : now ?? was;
        var term = named?.Languages.SelectMany(l => l.Terms).Select(t => t.Text).FirstOrDefault(t => t.Length > 0) ?? "";
        Execute(_connection,
            "INSERT INTO vocabulaHistory (EntryId, Kind, Source, User, Time, Term, Languages, Fields, Before, AfterPrint) VALUES ($e, $k, $s, $u, $t, $term, $l, $f, $b, $a)",
            ("$e", entryId), ("$k", (int)kind), ("$s", (int)change.Source), ("$u", change.User),
            ("$t", change.When.ToString(Transaction.DateFormat, CultureInfo.InvariantCulture)), ("$term", term),
            ("$l", Joined(languages)), ("$f", Joined(fields)),
            ("$b", kind == HistoryKind.Added ? null : before), ("$a", after is null ? null : TermbaseHistory.Fingerprint(after)));
        Keep(entryId, change);
    }

    /// <summary>Applies <see cref="HistoryKeeping"/> after a change: the entry's oldest changes past the number kept, or changes older than the days kept (once per write).</summary>
    private void Keep(long entryId, Change change)
    {
        switch (HistoryKeeping.Kind)
        {
            case HistoryKeepKind.Versions:
                Execute(_connection,
                    "DELETE FROM vocabulaHistory WHERE EntryId = $e AND Id NOT IN (SELECT Id FROM vocabulaHistory WHERE EntryId = $e ORDER BY Id DESC LIMIT $n)",
                    ("$e", entryId), ("$n", Math.Max(1, HistoryKeeping.Count)));
                break;
            case HistoryKeepKind.Days when !change.Pruned:
                change.Pruned = true;
                Execute(_connection, "DELETE FROM vocabulaHistory WHERE Time < $t", ("$t", Cutoff(change.When)));
                break;
        }
    }

    private string Cutoff(DateTime now) =>
        now.Date.AddDays(-Math.Max(1, HistoryKeeping.Count) + 1).ToString(Transaction.DateFormat, CultureInfo.InvariantCulture);

    /// <summary>
    /// Applies <see cref="HistoryKeeping"/> to the whole history (when a termbase opens, or the setting changes); returns
    /// how many changes went.  Does nothing to a termbase without history or open read-only.
    /// </summary>
    public int PruneHistory()
    {
        if (ReadOnly || HistoryKeeping.Kind == HistoryKeepKind.All) return 0;
        lock (_gate)
        {
            if (!HasHistoryTable()) return 0;
            using var tx = _connection.BeginTransaction();
            var before = Scalar<long>(_connection, "SELECT COUNT(*) FROM vocabulaHistory");
            if (HistoryKeeping.Kind == HistoryKeepKind.Days)
                Execute(_connection, "DELETE FROM vocabulaHistory WHERE Time < $t", ("$t", Cutoff(DateTime.Now)));
            else
                Execute(_connection,
                    "DELETE FROM vocabulaHistory WHERE Id IN (SELECT Id FROM (SELECT Id, ROW_NUMBER() OVER (PARTITION BY EntryId ORDER BY Id DESC) AS n FROM vocabulaHistory) WHERE n > $n)",
                    ("$n", Math.Max(1, HistoryKeeping.Count)));
            var gone = before - Scalar<long>(_connection, "SELECT COUNT(*) FROM vocabulaHistory");
            tx.Commit();
            return (int)gone;
        }
    }

    // ---- reading ----

    /// <summary>Whether the termbase has any recorded change.</summary>
    public bool HasHistory
    {
        get
        {
            lock (_gate) return HasHistoryTable() && Scalar<long>(_connection, "SELECT COUNT(*) FROM vocabulaHistory LIMIT 1") > 0;
        }
    }

    /// <summary>
    /// The recorded changes a query asks for, newest first.  Each says when another program changed the entry after it
    /// (<see cref="HistoryRecord.Outside"/>): marked when Vocabula's next change found the entry different, or, for an
    /// entry's newest change, found now by comparing the entry as stored.
    /// </summary>
    public IReadOnlyList<HistoryRecord> History(HistoryQuery query)
    {
        var where = new List<string>();
        var parameters = new List<(string, object?)>();
        if (query.EntryId is { } id) { where.Add("EntryId = $e"); parameters.Add(("$e", id)); }
        if (query.From is { } from) { where.Add("Time >= $from"); parameters.Add(("$from", from.Date.ToString(Transaction.DateFormat, CultureInfo.InvariantCulture))); }
        if (query.To is { } to) { where.Add("Time < $to"); parameters.Add(("$to", to.Date.AddDays(1).ToString(Transaction.DateFormat, CultureInfo.InvariantCulture))); }
        if (!string.IsNullOrEmpty(query.User)) { where.Add("User = $u"); parameters.Add(("$u", query.User)); }
        if (!string.IsNullOrEmpty(query.Language)) { where.Add("instr(Languages, $l) > 0"); parameters.Add(("$l", "\t" + query.Language + "\t")); }
        if (!string.IsNullOrEmpty(query.Field)) { where.Add("instr(Fields, $f) > 0"); parameters.Add(("$f", "\t" + query.Field + "\t")); }
        // Only changes another program followed: those marked, and each entry's newest, checked below.
        if (query.OutsideOnly) where.Add("(Outside = 1 OR Id IN (SELECT MAX(Id) FROM vocabulaHistory GROUP BY EntryId))");
        var limit = Math.Max(1, query.Limit);
        parameters.Add(("$n", query.OutsideOnly ? -1 : limit));
        var sql = "SELECT Id, EntryId, Kind, Source, User, Time, Term, Languages, Fields, Outside, AfterPrint FROM vocabulaHistory"
            + (where.Count > 0 ? " WHERE " + string.Join(" AND ", where) : "") + " ORDER BY Id DESC LIMIT $n";
        lock (_gate)
        {
            if (!HasHistoryTable()) return [];
            var rows = Query(_connection, sql, r => (Record: ReadRecord(r), Marked: r.GetInt64(9) != 0, Print: r.IsDBNull(10) ? (long?)null : r.GetInt64(10)), [.. parameters]);
            var newest = NewestChanges(rows.Select(r => r.Record.EntryId).Distinct());
            var list = new List<HistoryRecord>();
            foreach (var (record, marked, print) in rows)
            {
                var outside = Outside(record, marked, print, newest);
                if (query.OutsideOnly && outside is null) continue;
                list.Add(outside is null ? record : record with { Outside = outside });
                if (list.Count == limit) break;
            }
            return list;
        }
    }

    /// <summary>Each entry's newest recorded change, for the entries given.</summary>
    private Dictionary<int, long> NewestChanges(IEnumerable<int> entries)
    {
        var map = new Dictionary<int, long>();
        foreach (var chunk in entries.Chunk(500))
        {
            var list = string.Join(",", chunk.Select(i => i.ToString(CultureInfo.InvariantCulture)));
            foreach (var (entry, newest) in Query(_connection, $"SELECT EntryId, MAX(Id) FROM vocabulaHistory WHERE EntryId IN ({list}) GROUP BY EntryId",
                r => (r.GetInt32(0), r.GetInt64(1))))
                map[entry] = newest;
        }
        return map;
    }

    /// <summary>
    /// Whether another program changed the entry after this change, and who and when as that program wrote it into the
    /// entry; null when none did.  A marked change compares with the entry's next recorded change, the newest with the
    /// entry as stored now (gone, when another program deleted it).
    /// </summary>
    private HistoryOutside? Outside(HistoryRecord record, bool marked, long? print, Dictionary<int, long> newest)
    {
        if (record.Kind == HistoryKind.Deleted || print is null) return null;
        string? after;
        if (marked)
            after = Scalar<string>(_connection, "SELECT Before FROM vocabulaHistory WHERE EntryId = $e AND Id > $i ORDER BY Id LIMIT 1",
                ("$e", record.EntryId), ("$i", record.Id));
        else if (newest.TryGetValue(record.EntryId, out var last) && last == record.Id)
        {
            after = Scalar<string>(_connection, "SELECT Text FROM mtConcepts WHERE ConceptId = $e", ("$e", record.EntryId));
            if (after is not null && TermbaseHistory.Fingerprint(after) == print) return null;
        }
        else return null;
        // Who and when: the entry-level modification the other program wrote, unless it is still this change's own.
        var modified = Parse(after)?.Transactions.LastOrDefault(t => t.Type == "modification");
        return modified?.Date is { } date && (modified.User != record.User || date != record.Time)
            ? new HistoryOutside(modified.User, date, after is null)
            : new HistoryOutside("", null, after is null);
    }

    private static HistoryRecord ReadRecord(Microsoft.Data.Sqlite.SqliteDataReader r) =>
        new(r.GetInt64(0), r.GetInt32(1), (HistoryKind)r.GetInt32(2), (ChangeSource)r.GetInt32(3), r.GetString(4),
            DateTime.TryParseExact(r.GetString(5), Transaction.DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? t : DateTime.MinValue,
            r.GetString(6), Split(r.GetString(7)), Split(r.GetString(8)));

    /// <summary>The people who made the recorded changes, in order.</summary>
    public IReadOnlyList<string> HistoryUsers()
    {
        lock (_gate)
        {
            if (!HasHistoryTable()) return [];
            return Query(_connection, "SELECT DISTINCT User FROM vocabulaHistory WHERE User <> '' ORDER BY User", r => r.GetString(0)).ToList();
        }
    }

    /// <summary>
    /// A recorded change's versions of the entry: the text before it, and after it (the text before the entry's next
    /// recorded change, or the entry as it is now).  Null when there is no such change.
    /// </summary>
    public HistoryVersions? GetHistoryVersions(long id)
    {
        lock (_gate)
        {
            if (!HasHistoryTable()) return null;
            var row = Query(_connection,
                "SELECT Id, EntryId, Kind, Source, User, Time, Term, Languages, Fields, Before, AfterPrint FROM vocabulaHistory WHERE Id = $i",
                r => (Record: ReadRecord(r), Before: r.IsDBNull(9) ? null : r.GetString(9), Print: r.IsDBNull(10) ? (long?)null : r.GetInt64(10)),
                ("$i", id)).FirstOrDefault();
            if (row.Record is null) return null;
            if (row.Record.Kind == HistoryKind.Deleted) return new HistoryVersions(row.Record, row.Before, null, false);
            var next = Query(_connection, "SELECT Kind, Before FROM vocabulaHistory WHERE EntryId = $e AND Id > $i ORDER BY Id LIMIT 1",
                r => (Kind: (HistoryKind)r.GetInt32(0), Before: r.IsDBNull(1) ? null : r.GetString(1)), ("$e", row.Record.EntryId), ("$i", id)).ToList();
            string? after;
            if (next.Count > 0) after = next[0].Kind == HistoryKind.Added ? null : next[0].Before;
            else after = Scalar<string>(_connection, "SELECT Text FROM mtConcepts WHERE ConceptId = $e", ("$e", row.Record.EntryId));
            var outside = after is null ? row.Print is not null : row.Print != TermbaseHistory.Fingerprint(after);
            return new HistoryVersions(row.Record, row.Before, after, outside);
        }
    }

    // ---- restoring ----

    /// <summary>
    /// Puts an entry back as it was (#20), from an earlier version's stored text: the entry is saved with that content and
    /// a modification by <paramref name="user"/>, or, when it has been deleted since, added again under its number.
    /// Recorded as a restore.  Refused when another program has the entry locked.  Files the version pointed at that
    /// have since gone are not brought back.
    /// </summary>
    public void RestoreEntry(int id, string text, string user)
    {
        EnsureWritable();
        var now = DateTime.Now;
        var entry = Entry.FromStored(text);
        entry.Id = id;
        lock (_gate)
        {
            try
            {
                using var tx = _connection.BeginTransaction();
                using var change = Recording(ChangeSource.Restore, user, now);
                if (Scalar<long>(_connection, "SELECT COUNT(*) FROM mtLocks WHERE ConceptId = $id", ("$id", id)) > 0)
                    throw new TermbaseException(TermbaseError.EntryLocked, id.ToString(CultureInfo.InvariantCulture));
                var exists = Scalar<long>(_connection, "SELECT COUNT(*) FROM mtConcepts WHERE ConceptId = $id", ("$id", id)) > 0;
                if (!exists) Execute(_connection, "INSERT INTO mtConcepts (ConceptId, Text, Incomplete) VALUES ($id, '', 0)", ("$id", id));
                StampModified(entry.Xml, user, now);
                WriteEntry(entry, insert: !exists);
                tx.Commit();
            }
            finally
            {
                TermsChanged();
            }
        }
    }
}
