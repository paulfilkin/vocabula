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
}
