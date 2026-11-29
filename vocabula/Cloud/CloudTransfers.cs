using System.Text;
using System.Xml;
using System.Xml.Linq;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Storage;

namespace Vocabula.Cloud;

/// <summary>Where a transfer is: its stage, and how far through it (Done of Total; Total 0 when unknown).</summary>
public enum TransferStage { Exporting, Reading, Writing, Preparing, Creating, Importing, Counting, Saving }

public sealed record TransferProgress(TransferStage Stage, int Done = 0, int Total = 0, string JobStatus = "");

/// <summary>A download: the .ttb made, its entries, and what the mapping changed.</summary>
public sealed record DownloadResult(string Path, int Entries, IReadOnlyList<string> NumbersAsText, IReadOnlyList<string> Renamed);

/// <summary>An upload ready to send: the cloud structure, the MultiTerm XML file written, and what it changed.</summary>
public sealed record UploadPlan(CloudUpload Upload, string File, UploadCounts Counts);

/// <summary>
/// Termbases between Trados Cloud and .ttb files (TDD 13.2): download (export, then a new .ttb), upload (a MultiTerm XML
/// file written from a .ttb, a new cloud termbase, then an import) and importing a file.  Work files go in
/// %LocalAppData%\Vocabula\Cloud and are deleted when done.  No WPF and no interface text.
/// </summary>
public static class CloudTransfers
{
    public static string WorkFolder { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Vocabula", "Cloud");

    private const int Batch = 500;

    private static string WorkFile(string extension)
    {
        Directory.CreateDirectory(WorkFolder);
        return Path.Combine(WorkFolder, $"{Guid.NewGuid():N}{extension}");
    }

    private static void DeleteQuietly(string path)
    {
        try { File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    /// <summary>
    /// A cloud termbase into a new .ttb at <paramref name="ttbPath"/>, which must not exist: the termbase is exported as
    /// MultiTerm XML, its definition made from the structure (and the export, for the double fields), and its entries
    /// added keeping their history.  A .ttb half made when it fails or is stopped is deleted.
    /// </summary>
    public static async Task<DownloadResult> DownloadAsync(CloudTermbaseService service, CloudTermbase termbase, string ttbPath, string user,
        IProgress<TransferProgress>? progress, CancellationToken cancel)
    {
        var export = WorkFile(".xml");
        try
        {
            // The structure as it is now, fields included (a listed termbase has none).
            termbase = await service.GetTermbaseAsync(termbase.Id, cancel);
            await service.ExportAsync(termbase.Id, CloudFileFormat.Xml, export, new Progress<string>(s => progress?.Report(new(TransferStage.Exporting, JobStatus: s))), cancel);
            progress?.Report(new(TransferStage.Reading));
            return await Task.Run(() =>
            {
                var plan = CloudMapping.ForDownload(termbase, CloudMapping.ReadConcepts(export));
                var total = CloudMapping.ReadConcepts(export).Count();
                var done = 0;
                try
                {
                    using var ttb = TtbTermbase.Create(ttbPath, plan.Definition);
                    var batch = new List<Entry>(Batch);
                    foreach (var concept in CloudMapping.ReadConcepts(export))
                    {
                        cancel.ThrowIfCancellationRequested();
                        batch.Add(plan.ToEntry(concept));
                        if (batch.Count == Batch) Flush();
                    }
                    Flush();

                    void Flush()
                    {
                        if (batch.Count == 0) return;
                        ttb.AddEntries(batch, user);
                        done += batch.Count;
                        batch.Clear();
                        progress?.Report(new(TransferStage.Writing, done, total));
                    }
                }
                catch
                {
                    Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
                    DeleteQuietly(ttbPath);
                    throw;
                }
                return new DownloadResult(ttbPath, done, plan.NumbersAsText, plan.Renamed.Where(r => r.Key.Name != CloudMapping.SystemStatus).Select(r => r.Value).ToList());
            }, cancel);
        }
        finally
        {
            DeleteQuietly(export);
        }
    }

    /// <summary>
    /// Writes a .ttb's entries as the MultiTerm XML the cloud's import takes, counting what the mapping changes, before
    /// anything is sent.  The file is the caller's to send with <see cref="UploadAsync"/> or to delete
    /// (<see cref="Discard"/>).
    /// </summary>
    public static Task<UploadPlan> PrepareUploadAsync(TtbTermbase termbase, IProgress<TransferProgress>? progress, CancellationToken cancel) => Task.Run(() =>
    {
        var upload = CloudMapping.ForUpload(termbase.Definition);
        var counts = new UploadCounts();
        var file = WorkFile(".xml");
        try
        {
            var ids = termbase.EntryIds();
            using (var writer = XmlWriter.Create(file, new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = true }))
            {
                writer.WriteStartDocument();
                writer.WriteStartElement("mtf");
                for (var i = 0; i < ids.Count; i++)
                {
                    cancel.ThrowIfCancellationRequested();
                    if (termbase.GetEntry(ids[i]) is not { } entry) continue;
                    CloudMapping.ForImport(entry, upload, counts).WriteTo(writer);
                    if (i % 200 == 0) progress?.Report(new(TransferStage.Preparing, i, ids.Count));
                }
                writer.WriteEndElement();
                writer.WriteEndDocument();
            }
            progress?.Report(new(TransferStage.Preparing, ids.Count, ids.Count));
            return new UploadPlan(upload, file, counts);
        }
        catch
        {
            DeleteQuietly(file);
            throw;
        }
    }, cancel);

    /// <summary>
    /// Sends a prepared upload: a new cloud termbase with the plan's structure, then its entries imported.  Returns the
    /// termbase with the entries the cloud counts afterwards.  The file is deleted either way.
    /// </summary>
    public static async Task<CloudTermbase> UploadAsync(CloudTermbaseService service, UploadPlan plan, string name, string description, string copyright, string folderId,
        IProgress<TransferProgress>? progress, CancellationToken cancel)
    {
        try
        {
            progress?.Report(new(TransferStage.Creating));
            var created = await service.CreateTermbaseAsync(name, description, copyright, folderId, plan.Upload.Structure, cancel);
            if (plan.Counts.Entries > 0)
                await service.ImportAsync(created.Id, plan.File, CloudDuplicates.Overwrite, new Progress<string>(s => progress?.Report(new(TransferStage.Importing, JobStatus: s))), cancel);
            progress?.Report(new(TransferStage.Counting));
            return created with { Entries = await service.CountEntriesAsync(created.Id, cancel) };
        }
        finally
        {
            Discard(plan);
        }
    }

    public static void Discard(UploadPlan plan) => DeleteQuietly(plan.File);

    /// <summary>
    /// What importing a file would leave out: for MultiTerm XML, the languages and fields the termbase doesn't have;
    /// null for TBX, which isn't checked.
    /// </summary>
    public static Task<ImportCheck?> CheckImportAsync(CloudTermbase termbase, string file, CancellationToken cancel) => Task.Run(() =>
        IsTbx(file) ? null : CloudMapping.CheckImport(termbase, CloudMapping.ReadConcepts(file).Select(c => { cancel.ThrowIfCancellationRequested(); return c; })), cancel);

    /// <summary>A TBX file by its extension, or by a root element named martif or tbx.</summary>
    public static bool IsTbx(string file)
    {
        if (string.Equals(Path.GetExtension(file), ".tbx", StringComparison.OrdinalIgnoreCase)) return true;
        try
        {
            using var reader = XmlReader.Create(file, new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore });
            reader.MoveToContent();
            return reader.LocalName is "martif" or "tbx";
        }
        catch (XmlException)
        {
            return false;
        }
    }

    /// <summary>
    /// Imports a file into a cloud termbase and gives the entry count before and after; the service reports nothing else.
    /// </summary>
    public static async Task<(int Before, int After)> ImportAsync(CloudTermbaseService service, CloudTermbase termbase, string file, CloudDuplicates duplicates,
        IProgress<TransferProgress>? progress, CancellationToken cancel)
    {
        progress?.Report(new(TransferStage.Counting));
        var before = await service.CountEntriesAsync(termbase.Id, cancel);
        await service.ImportAsync(termbase.Id, file, duplicates, new Progress<string>(s => progress?.Report(new(TransferStage.Importing, JobStatus: s))), cancel);
        progress?.Report(new(TransferStage.Counting));
        return (before, await service.CountEntriesAsync(termbase.Id, cancel));
    }
}
