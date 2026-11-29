using System.Security.Cryptography;

namespace Vocabula.Terminology.Storage;

/// <summary>
/// What a file was like at one moment: its size, when it was last written and its SHA-256.  Taken when an .sdltb is
/// opened, to tell before saving over it whether another program has changed it since.
/// </summary>
public sealed record FileFingerprint(long Length, DateTime LastWriteUtc, string Sha256)
{
    public static FileFingerprint Of(string path)
    {
        var info = new FileInfo(path);
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16);
        var hash = Convert.ToHexStringLower(SHA256.HashData(stream));
        return new FileFingerprint(info.Length, info.LastWriteTimeUtc, hash);
    }

    /// <summary>True when the file is still as it was (the same content; its time alone may differ).</summary>
    public bool Matches(string path)
    {
        if (!File.Exists(path)) return false;
        if (new FileInfo(path).Length != Length) return false;
        return Of(path).Sha256 == Sha256;
    }
}
