using System.Globalization;
using Vocabula.Terminology.Model;

namespace Vocabula.Terminology.Storage;

/// <summary>
/// Several entries added or changed in one transaction, with what puts them back (#18, for the Assistant, whose each
/// request can be reverted).  Each entry gets the history an add or an edit gives it; nothing is diffed beyond that.
/// </summary>
public sealed partial class TtbTermbase
{
    /// <summary>
    /// Adds entries in one transaction, each as <see cref="AddEntry"/> does, and returns their numbers in order and a
    /// <see cref="BatchUndo"/> that deletes them again while they are as added.  A term whose language has no index
    /// stops the whole add, and nothing changes.
    /// </summary>
    public (IReadOnlyList<int> Ids, BatchUndo Undo) AddEntries(IReadOnlyList<Entry> entries, string user)
    {
        EnsureWritable();
        var now = DateTime.Now;
        var undo = new BatchUndo();
        var ids = new List<int>();
        lock (_gate)
        {
            try
            {
                using var tx = _connection.BeginTransaction();
                using var recording = Recording(ChangeSource.Editing, user, now);
                foreach (var entry in entries)
                    ids.Add(AddInside(entry, user, now, undo));
                tx.Commit();
            }
            finally
            {
                TermsChanged();
            }
        }
        return (ids, undo);
    }

    /// <summary>
    /// Saves changed entries in one transaction, each as <see cref="UpdateEntry"/> does, and returns a
    /// <see cref="BatchUndo"/> that puts back each one's text and files.  With an expected stored text, an entry another
    /// program changed since it was read is refused with <see cref="EntryChangedException"/>, as one deleted is, and
    /// nothing changes; so is an entry another program has locked.
    /// </summary>
    public BatchUndo UpdateEntries(IReadOnlyList<(Entry Entry, string? ExpectedStored)> entries, string user)
    {
        EnsureWritable();
        var now = DateTime.Now;
        var undo = new BatchUndo();
        lock (_gate)
        {
            try
            {
                using var tx = _connection.BeginTransaction();
                using var recording = Recording(ChangeSource.Editing, user, now);
                foreach (var (entry, expected) in entries)
                {
                    if (entry.Id <= 0) throw new ArgumentException("An entry has no number; add it instead.", nameof(entries));
                    UpdateInside(entry, expected, user, now, undo);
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

    /// <summary>
    /// Rewrites entries exactly as given, with no history stamped and nothing recorded in the change history: for a
    /// working copy only Vocabula reads, such as Convert's, whose pictures get file names (#81).
    /// </summary>
    internal void RewriteAsIs(IEnumerable<Entry> entries)
    {
        EnsureWritable();
        lock (_gate)
        {
            try
            {
                using var tx = _connection.BeginTransaction();
                foreach (var entry in entries) WriteEntry(entry, insert: false, record: false);
                tx.Commit();
            }
            finally
            {
                TermsChanged();
            }
        }
    }

    /// <summary>Adds one entry inside a transaction, as <see cref="AddEntries"/> does, and notes it for Undo; returns its number.</summary>
    private int AddInside(Entry entry, string user, DateTime now, BatchUndo undo)
    {
        StampAdded(entry, user, now);
        Execute(_connection, "INSERT INTO mtConcepts (Text, Incomplete) VALUES ('', 0)");
        var id = (int)Scalar<long>(_connection, "SELECT last_insert_rowid()");
        entry.Id = id;
        WriteEntry(entry, insert: true);
        undo.Added.Add((id, Scalar<string>(_connection, "SELECT Text FROM mtConcepts WHERE ConceptId = $id", ("$id", id)) ?? ""));
        return id;
    }

    /// <summary>
    /// Saves one changed entry inside a transaction, as <see cref="UpdateEntries"/> does, and notes what it was for Undo.
    /// Refused when another program deleted or locked it, or changed it since <paramref name="expected"/>.
    /// </summary>
    private void UpdateInside(Entry entry, string? expected, string user, DateTime now, BatchUndo undo)
    {
        var storedText = Scalar<string>(_connection, "SELECT Text FROM mtConcepts WHERE ConceptId = $id", ("$id", entry.Id))
            ?? throw new EntryChangedException(entry.Id, deleted: true);
        if (expected is not null && storedText != expected) throw new EntryChangedException(entry.Id, deleted: false);
        if (Scalar<long>(_connection, "SELECT COUNT(*) FROM mtLocks WHERE ConceptId = $id", ("$id", entry.Id)) > 0)
            throw new TermbaseException(TermbaseError.EntryLocked, entry.Id.ToString(CultureInfo.InvariantCulture));
        var files = Query(_connection, "SELECT ObjectId, Blob, Name FROM mtBlobs WHERE ConceptId = $id AND ObjectId > 0",
            r => (r.GetInt64(0), r.GetString(1), r.GetString(2)), ("$id", entry.Id)).ToList();
        var stored = Entry.FromStored(storedText);
        StampChangedTerms(entry, stored, user, now);
        StampChangedFields(entry, stored, user, now);
        StampModified(entry.Xml, user, now);
        WriteEntry(entry, insert: false);
        undo.Changed.Add((entry.Id, storedText, Scalar<string>(_connection, "SELECT Text FROM mtConcepts WHERE ConceptId = $id", ("$id", entry.Id)) ?? "", files));
    }
}
