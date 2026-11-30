using System.Security.Cryptography;

namespace Vocabula.Terminology.Storage;

/// <summary>
/// What a file was like at one moment: its size, when it was last written and its SHA-256.  Taken when an .sdltb is
/// opened, to tell before saving over it whether another program has changed it since.
/// </summary>
public sealed record FileFingerprint(long Length, DateTime LastWriteUtc, string Sha256)
{
    /// <summary>How much is read at a time, and so how often the progress moves.</summary>
    private const int Chunk = 1 << 20;

    /// <summary>
    /// The file's fingerprint, read in chunks: <paramref name="progress"/> gets the bytes read and the file's size, and
    /// <paramref name="cancel"/> stops between chunks (#30).
    /// </summary>
    public static FileFingerprint Of(string path, IProgress<OpenProgress>? progress = null, CancellationToken cancel = default)
    {
        var info = new FileInfo(path);
        // Reading an online-only file downloads it, so that is what the progress says.
        var stage = IsOnlineOnly(path) ? OpenStage.Downloading : OpenStage.Reading;
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[Chunk];
        long done = 0, total = info.Length;
        progress?.Report(new OpenProgress(stage, 0, total));
        int read;
        while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
        {
            cancel.ThrowIfCancellationRequested();
            hash.AppendData(buffer, 0, read);
            done += read;
            progress?.Report(new OpenProgress(stage, done, total));
        }
        return new FileFingerprint(info.Length, info.LastWriteTimeUtc, Convert.ToHexStringLower(hash.GetHashAndReset()));
    }

    /// <summary>True when the file is still as it was (the same content; its time alone may differ).</summary>
    public bool Matches(string path, IProgress<OpenProgress>? progress = null, CancellationToken cancel = default)
    {
        if (!File.Exists(path)) return false;
        if (new FileInfo(path).Length != Length) return false;
        return Of(path, progress, cancel).Sha256 == Sha256;
    }

    // Windows' cloud-files attributes: the file's content isn't on this computer until it is read (or opened).
    private const FileAttributes RecallOnOpen = (FileAttributes)0x00040000;
    private const FileAttributes RecallOnDataAccess = (FileAttributes)0x00400000;

    /// <summary>
    /// True when the file is a placeholder whose content is elsewhere (OneDrive's "online only", or another cloud-files
    /// provider, or an offline file): reading it downloads it first.
    /// </summary>
    public static bool IsOnlineOnly(string path)
    {
        try
        {
            var attributes = File.GetAttributes(path);
            return (attributes & (RecallOnOpen | RecallOnDataAccess | FileAttributes.Offline)) != 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
