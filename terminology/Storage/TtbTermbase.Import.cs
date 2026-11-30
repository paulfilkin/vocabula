using Vocabula.Terminology.Exchange;
using Vocabula.Terminology.Model;

namespace Vocabula.Terminology.Storage;

/// <summary>Applying an import compared with <see cref="TermbaseImport.Compare"/> (#81, TDD 9.15).</summary>
public sealed partial class TtbTermbase
{
    /// <summary>The entries that have a term, exactly as written, in an index.</summary>
    internal List<int> EntriesWithTerm(long indexId, string text)
    {
        lock (_gate)
            return Query(_connection, "SELECT DISTINCT ConceptId FROM mtTerms WHERE IndexId = $i AND TermText = $t ORDER BY ConceptId",
                r => r.GetInt32(0), ("$i", indexId), ("$t", text)).ToList();
    }

    /// <summary>
    /// Writes a compared import in one transaction: new entries added (with the history they carry, or new history
    /// when they have none) or left, matched entries merged, overwritten or left, and unchanged and ambiguous ones left.
    /// Multimedia fields get the media folder's files.  Refused with <see cref="EntryChangedException"/>, and nothing
    /// written, when an entry to update changed or went since the comparison; stopping leaves nothing written either.
    /// </summary>
    public ImportResult ApplyImport(ImportComparison comparison, ImportMatchAction matched, ImportNewAction unmatched, string user,
        IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        EnsureWritable();
        var now = DateTime.Now;
        var undo = new BatchUndo();
        int added = 0, merged = 0, overwritten = 0, unchanged = 0, left = 0, ambiguous = 0, done = 0;
        var touched = new HashSet<int>();
        var folder = comparison.MediaFolder;
        lock (_gate)
        {
            try
            {
                using var tx = _connection.BeginTransaction();
                using var recording = Recording(ChangeSource.Import, user, now);
                foreach (var change in comparison.Changes)
                {
                    cancel.ThrowIfCancellationRequested();
                    switch (change.Kind)
                    {
                        case ImportChangeKind.New when unmatched == ImportNewAction.Add:
                        {
                            var entry = change.Incoming.Clone();
                            entry.Id = 0;
                            TermbaseImport.AttachMedia(entry, Definition, folder);
                            AddInside(entry, user, now, undo);
                            added++;
                            break;
                        }
                        case ImportChangeKind.Changed when matched != ImportMatchAction.Leave:
                        {
                            var id = change.TargetId;
                            var storedText = Scalar<string>(_connection, "SELECT Text FROM mtConcepts WHERE ConceptId = $id", ("$id", id))
                                ?? throw new EntryChangedException(id, deleted: true);
                            // The comparison saw the entry as it was then; a second entry of the file may update it again.
                            if (touched.Add(id) && storedText != change.TargetStored) throw new EntryChangedException(id, deleted: false);
                            Entry entry;
                            if (matched == ImportMatchAction.Overwrite)
                            {
                                entry = change.Incoming.Clone();
                            }
                            else
                            {
                                var existing = Entry.FromStored(storedText);
                                entry = DuplicateMerge.Build([existing, change.Incoming.Clone()], Definition).Merged;
                                if (TermbaseImport.Content(entry.Xml) == TermbaseImport.Content(existing.Xml))
                                {
                                    unchanged++;
                                    break;
                                }
                            }
                            entry.Id = id;
                            TermbaseImport.AttachMedia(entry, Definition, folder);
                            UpdateInside(entry, null, user, now, undo);
                            if (matched == ImportMatchAction.Overwrite) overwritten++; else merged++;
                            break;
                        }
                        case ImportChangeKind.Unchanged:
                            unchanged++;
                            break;
                        case ImportChangeKind.Ambiguous:
                            ambiguous++;
                            break;
                        default:
                            left++;
                            break;
                    }
                    progress?.Report((double)++done / Math.Max(1, comparison.Changes.Count));
                }
                cancel.ThrowIfCancellationRequested();
                tx.Commit();
            }
            finally
            {
                TermsChanged();
            }
        }
        return new ImportResult(added, merged, overwritten, unchanged, left, ambiguous, undo);
    }

    /// <summary>
    /// Updates the termbase from a compared file with only what the person accepted (#15, TDD 9.15): accepted new entries
    /// added, accepted changed entries written as compared (the file's version of what it covers), and the chosen entries
    /// that are only in the termbase deleted.  One transaction, with Undo.  Refused with
    /// <see cref="EntryChangedException"/>, and nothing written, when an entry to update or delete changed or went since the
    /// comparison; stopping leaves nothing written either.
    /// </summary>
    /// <param name="deletions">Entries only in the termbase to delete, each with its text when compared.</param>
    public UpdateResult ApplyUpdate(ImportComparison comparison, IReadOnlyCollection<ImportChange> accepted,
        IReadOnlyDictionary<int, string> deletions, string user, IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        EnsureWritable();
        var now = DateTime.Now;
        var undo = new BatchUndo();
        int added = 0, updated = 0, deleted = 0, done = 0;
        var total = Math.Max(1, accepted.Count + deletions.Count);
        var folder = comparison.MediaFolder;
        var take = accepted.ToHashSet();
        lock (_gate)
        {
            try
            {
                using var tx = _connection.BeginTransaction();
                using var recording = Recording(ChangeSource.Update, user, now);
                foreach (var change in comparison.Changes.Where(take.Contains))
                {
                    cancel.ThrowIfCancellationRequested();
                    if (change.Kind == ImportChangeKind.New)
                    {
                        var entry = change.Incoming.Clone();
                        entry.Id = 0;
                        TermbaseImport.AttachMedia(entry, Definition, folder);
                        AddInside(entry, user, now, undo);
                        added++;
                    }
                    else if (change.Kind == ImportChangeKind.Changed)
                    {
                        var entry = change.Incoming.Clone();
                        entry.Id = change.TargetId;
                        TermbaseImport.AttachMedia(entry, Definition, folder);
                        // Written only if the entry is still as it was compared.
                        UpdateInside(entry, change.TargetStored, user, now, undo);
                        updated++;
                    }
                    progress?.Report((double)++done / total);
                }
                foreach (var (id, compared) in deletions)
                {
                    cancel.ThrowIfCancellationRequested();
                    var text = Scalar<string>(_connection, "SELECT Text FROM mtConcepts WHERE ConceptId = $id", ("$id", id))
                        ?? throw new EntryChangedException(id, deleted: true);
                    if (text != compared) throw new EntryChangedException(id, deleted: false);
                    if (Scalar<long>(_connection, "SELECT COUNT(*) FROM mtLocks WHERE ConceptId = $id", ("$id", id)) > 0)
                        throw new TermbaseException(TermbaseError.EntryLocked, id.ToString(System.Globalization.CultureInfo.InvariantCulture));
                    var files = Query(_connection, "SELECT ObjectId, Blob, Name FROM mtBlobs WHERE ConceptId = $id AND ObjectId > 0",
                        r => (r.GetInt64(0), r.GetString(1), r.GetString(2)), ("$id", id)).ToList();
                    DeleteRows(id);
                    undo.Deleted.Add((id, text, files));
                    deleted++;
                    progress?.Report((double)++done / total);
                }
                cancel.ThrowIfCancellationRequested();
                tx.Commit();
            }
            finally
            {
                TermsChanged();
            }
        }
        return new UpdateResult(added, updated, deleted, undo);
    }
}

/// <summary>What updating a termbase from a file did, and how to put it back (#15).</summary>
public sealed record UpdateResult(int Added, int Updated, int Deleted, BatchUndo Undo);
