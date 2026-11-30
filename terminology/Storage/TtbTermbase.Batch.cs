using System.Globalization;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Model;

namespace Vocabula.Terminology.Storage;

/// <summary>An entry a batch would change, with its first term (to name it) and its edits, or a problem that keeps it as it is.</summary>
public sealed record BatchSample(int EntryId, string FirstTerm, IReadOnlyList<BatchEdit> Edits, bool Delete);

/// <summary>An entry a batch leaves as it is because the change would bring in an error (or a pattern ran too long).</summary>
public sealed record BatchSkip(int EntryId, string FirstTerm, EntryProblem? Problem, bool TimedOut);

/// <summary>What a batch change would do: how many entries change, the first of them, and those it leaves out.</summary>
public sealed class BatchPreview
{
    public int Entries { get; set; }
    public int Changes { get; set; }
    public int Unchanged { get; set; }
    public List<BatchSample> Samples { get; } = [];
    public int Skipped { get; set; }
    public List<BatchSkip> Skips { get; } = [];
}

/// <summary>
/// What a batch run did, enough to put it back (#51): each changed entry's text before and after, each deleted entry
/// in full (its text and its stored files), and each entry added (its number and text, the Assistant's AddEntries, #18).
/// </summary>
public sealed class BatchUndo
{
    internal List<(int Id, string Before, string After, List<(long Id, string Blob, string Name)> Files)> Changed { get; } = [];
    internal List<(int Id, string Text, List<(long Id, string Blob, string Name)> Files)> Deleted { get; } = [];
    internal List<(int Id, string Text)> Added { get; } = [];

    public int ChangedCount => Changed.Count;
    public int DeletedCount => Deleted.Count;
    public int AddedCount => Added.Count;
}

/// <summary>What a batch run did: entries changed and deleted, those left out, and how to put it back.</summary>
public sealed record BatchResult(int Changed, int Deleted, int Skipped, BatchUndo Undo);

public sealed partial class TtbTermbase
{
    /// <summary>The most samples and skips a preview lists; its counts cover every entry.</summary>
    public const int BatchSampleLimit = 200;

    private const int BatchRead = 500;

    /// <summary>The entry numbers a scope covers, in order.</summary>
    private List<int> ScopeIds(BatchScope scope)
    {
        if (scope.Entries is { } ids) return ids.Order().ToList();
        if (scope.Query is { } query) return Search(query).Select(h => h.EntryId).Distinct().Order().ToList();
        lock (_gate) return Query(_connection, "SELECT ConceptId FROM mtConcepts ORDER BY ConceptId", r => r.GetInt32(0)).ToList();
    }

    /// <summary>The stored text of entries, a batch at a time.</summary>
    private Dictionary<int, string> Texts(IReadOnlyList<int> ids)
    {
        var list = string.Join(",", ids.Select(i => i.ToString(CultureInfo.InvariantCulture)));
        return Query(_connection, $"SELECT ConceptId, Text FROM mtConcepts WHERE ConceptId IN ({list})", r => (r.GetInt32(0), r.GetString(1)))
            .ToDictionary(x => x.Item1, x => x.Item2);
    }

    private static string FirstTerm(Entry e) => e.Languages.SelectMany(l => l.Terms).Select(t => t.Text).FirstOrDefault(t => t.Length > 0) ?? "";

    /// <summary>
    /// What a batch change would do, without writing (#51): every entry in scope is read and changed in memory.  Counts
    /// cover them all; samples and skips are the first <see cref="BatchSampleLimit"/>.  Progress is 0 to 1.
    /// </summary>
    public BatchPreview PreviewBatch(BatchScope scope, BatchChange change, IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        var ids = ScopeIds(scope);
        var preview = new BatchPreview { Entries = ids.Count };
        for (var at = 0; at < ids.Count; at += BatchRead)
        {
            cancel.ThrowIfCancellationRequested();
            var chunk = ids.Skip(at).Take(BatchRead).ToList();
            Dictionary<int, string> texts;
            lock (_gate) texts = Texts(chunk);
            foreach (var id in chunk)
            {
                if (!texts.TryGetValue(id, out var text)) continue;
                Entry entry;
                try { entry = Entry.FromStored(text); }
                catch (System.Xml.XmlException) { continue; }
                var name = FirstTerm(entry);
                var result = BatchRewrite.Apply(entry, change, Definition);
                if (result.TimedOut || result.Problems.Count > 0)
                {
                    preview.Skipped++;
                    if (preview.Skips.Count < BatchSampleLimit)
                        preview.Skips.Add(new BatchSkip(id, name, result.Problems.FirstOrDefault(), result.TimedOut));
                }
                else if (result.Changes)
                {
                    preview.Changes++;
                    if (preview.Samples.Count < BatchSampleLimit) preview.Samples.Add(new BatchSample(id, name, result.Edits, result.Delete));
                }
                else preview.Unchanged++;
            }
            progress?.Report(Math.Min(1, (at + chunk.Count) / (double)Math.Max(1, ids.Count)));
        }
        return preview;
    }

    /// <summary>
    /// Runs a batch change in one transaction (#51): each entry it changes is saved with its term, field index and
    /// full-text rows and a modification by <paramref name="user"/> (terms whose text changed and fields that keep their
    /// history too); entries it deletes go with their rows and files.  Entries the change would make invalid are left
    /// as they are.  Cancelling, or any failure, leaves the termbase as it was.  An entry another program has locked
    /// stops a delete.  Returns what was done and what puts it back.
    /// </summary>
    public BatchResult RunBatch(BatchScope scope, BatchChange change, string user, IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        EnsureWritable();
        var ids = ScopeIds(scope);
        var undo = new BatchUndo();
        var skipped = 0;
        var now = DateTime.Now;
        lock (_gate)
        {
            try
            {
                using var tx = _connection.BeginTransaction();
                using var recording = Recording(ChangeSource.Batch, user, now);
                for (var at = 0; at < ids.Count; at += BatchRead)
                {
                    cancel.ThrowIfCancellationRequested();
                    var chunk = ids.Skip(at).Take(BatchRead).ToList();
                    var texts = Texts(chunk);
                    foreach (var id in chunk)
                    {
                        if (!texts.TryGetValue(id, out var text)) continue;
                        Entry entry;
                        try { entry = Entry.FromStored(text); }
                        catch (System.Xml.XmlException) { continue; }
                        var result = BatchRewrite.Apply(entry, change, Definition);
                        if (result.TimedOut || result.Problems.Count > 0) { skipped++; continue; }
                        if (!result.Changes) continue;
                        var files = Query(_connection, "SELECT ObjectId, Blob, Name FROM mtBlobs WHERE ConceptId = $id AND ObjectId > 0",
                            r => (r.GetInt64(0), r.GetString(1), r.GetString(2)), ("$id", id)).ToList();
                        if (result.Delete)
                        {
                            if (Scalar<long>(_connection, "SELECT COUNT(*) FROM mtLocks WHERE ConceptId = $id", ("$id", id)) > 0)
                                throw new TermbaseException(TermbaseError.EntryLocked, id.ToString(CultureInfo.InvariantCulture));
                            DeleteRows(id);
                            undo.Deleted.Add((id, text, files));
                            continue;
                        }
                        var stored = Entry.FromStored(text);
                        entry.Id = id;
                        StampChangedTerms(entry, stored, user, now);
                        StampChangedFields(entry, stored, user, now);
                        StampModified(entry.Xml, user, now);
                        WriteEntry(entry, insert: false);
                        undo.Changed.Add((id, text, entry.ToStored(), files));
                    }
                    progress?.Report(Math.Min(1, (at + chunk.Count) / (double)Math.Max(1, ids.Count)));
                }
                cancel.ThrowIfCancellationRequested();
                tx.Commit();
            }
            finally
            {
                TermsChanged();
            }
        }
        return new BatchResult(undo.ChangedCount, undo.DeletedCount, skipped, undo);
    }

    /// <summary>Deletes entries in one transaction, as a batch Delete of these entries does; <paramref name="user"/> for the change history (#20).</summary>
    public BatchResult DeleteEntries(IEnumerable<int> ids, string user, IProgress<double>? progress = null, CancellationToken cancel = default) =>
        RunBatch(BatchScope.Of(ids), new BatchChange(BatchVerb.Delete, null, BatchMatch.Any), user, progress, cancel);

    /// <summary>Deletes an entry's rows and files, inside a transaction, and records the delete (#20).</summary>
    private void DeleteRows(long id)
    {
        if (RecordHistory)
            Record(id, HistoryKind.Deleted, Scalar<string>(_connection, "SELECT Text FROM mtConcepts WHERE ConceptId = $id", ("$id", id)), null);
        Execute(_connection, "DELETE FROM mtTerms WHERE ConceptId = $id", ("$id", id));
        Execute(_connection, "DELETE FROM mtBlobs WHERE ConceptId = $id AND ObjectId > 0", ("$id", id));
        Execute(_connection, "DELETE FROM mtFieldsValues WHERE EntryId = $id", ("$id", id));
        Execute(_connection, "DELETE FROM mtConcepts WHERE ConceptId = $id", ("$id", id));
    }

    /// <summary>
    /// Puts a batch back, in one transaction (#51): changed entries get their text, rows and files as they were, deleted
    /// entries come back with their numbers and files, and added entries go (#18).  Refused with
    /// <see cref="TermbaseError.BatchChangedSince"/>, and nothing done, if any changed or added entry is no longer as the
    /// batch left it or a deleted number is in use again.  Recorded in the change history as by <paramref name="user"/> (#20).
    /// </summary>
    public void UndoBatch(BatchUndo undo, string user)
    {
        EnsureWritable();
        lock (_gate)
        {
            try
            {
                using var tx = _connection.BeginTransaction();
                using var recording = Recording(ChangeSource.Undo, user, DateTime.Now);
                foreach (var (id, _, after, _) in undo.Changed)
                    if (Scalar<string>(_connection, "SELECT Text FROM mtConcepts WHERE ConceptId = $id", ("$id", id)) != after)
                        throw new TermbaseException(TermbaseError.BatchChangedSince, id.ToString(CultureInfo.InvariantCulture));
                foreach (var (id, _, _) in undo.Deleted)
                    if (Scalar<long>(_connection, "SELECT COUNT(*) FROM mtConcepts WHERE ConceptId = $id", ("$id", id)) > 0)
                        throw new TermbaseException(TermbaseError.BatchChangedSince, id.ToString(CultureInfo.InvariantCulture));
                foreach (var (id, text) in undo.Added)
                    if (Scalar<string>(_connection, "SELECT Text FROM mtConcepts WHERE ConceptId = $id", ("$id", id)) != text)
                        throw new TermbaseException(TermbaseError.BatchChangedSince, id.ToString(CultureInfo.InvariantCulture));
                foreach (var (id, _) in undo.Added) DeleteRows(id);

                void RestoreFiles(int id, List<(long Id, string Blob, string Name)> files)
                {
                    Execute(_connection, "DELETE FROM mtBlobs WHERE ConceptId = $id AND ObjectId > 0", ("$id", id));
                    foreach (var (objectId, blob, name) in files)
                        Execute(_connection, "INSERT INTO mtBlobs (ObjectId, ConceptId, Blob, Name) VALUES ($o, $c, $b, $n)",
                            ("$o", objectId), ("$c", id), ("$b", blob), ("$n", name));
                }
                foreach (var (id, before, after, files) in undo.Changed)
                {
                    RestoreFiles(id, files);
                    var entry = Entry.FromStored(before);
                    entry.Id = id;
                    WriteEntry(entry, insert: false, record: false);
                    // Written back exactly as it was stored.
                    Execute(_connection, "UPDATE mtConcepts SET Text = $t WHERE ConceptId = $id", ("$t", before), ("$id", id));
                    Record(id, HistoryKind.Changed, after, before);
                }
                foreach (var (id, text, files) in undo.Deleted)
                {
                    Execute(_connection, "INSERT INTO mtConcepts (ConceptId, Text, Incomplete) VALUES ($id, '', 0)", ("$id", id));
                    RestoreFiles(id, files);
                    var entry = Entry.FromStored(text);
                    entry.Id = id;
                    WriteEntry(entry, insert: true, record: false);
                    Execute(_connection, "UPDATE mtConcepts SET Text = $t WHERE ConceptId = $id", ("$t", text), ("$id", id));
                    Record(id, HistoryKind.Added, null, text);
                }
                tx.Commit();
            }
            finally
            {
                TermsChanged();
            }
        }
    }
}
