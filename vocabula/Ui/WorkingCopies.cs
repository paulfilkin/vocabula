using System.Text.Json;
using Vocabula.Core;
using Vocabula.Terminology.Storage;

namespace Vocabula.Ui;

/// <summary>
/// Where an open .sdltb's working copy came from: the file, what it was like when it was opened or last saved, and
/// whether the working copy has changes not yet saved to a file.
/// </summary>
public sealed class SdltbSource
{
    public string OriginalPath { get; set; } = "";
    public FileFingerprint? Fingerprint { get; set; }
    public bool Changed { get; set; }
}

/// <summary>
/// The working copies of .sdltb termbases (TDD 3): Vocabula converts an .sdltb into a .ttb of its own and works on that
/// until the person saves.  Each is a folder under %LocalAppData%\Vocabula\Working holding the .ttb and source.json
/// (<see cref="SdltbSource"/>).  A copy with changes is kept when Vocabula closes, so it opens again with them.
/// </summary>
public sealed class WorkingCopies
{
    private const string SourceFile = "source.json";
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    /// <param name="temporary">Screenshot mode: copies go in a temporary folder, removed with <see cref="Dispose"/>.</param>
    public WorkingCopies(bool temporary)
    {
        _temporary = temporary;
        Root = temporary
            ? Path.Combine(Path.GetTempPath(), "Vocabula", "Working-" + Guid.NewGuid().ToString("N"))
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Vocabula", "Working");
    }

    private readonly bool _temporary;

    public string Root { get; }

    /// <summary>The working copy of an .sdltb, if there is one: its folder, its .ttb and where it came from.</summary>
    public (string Folder, string Ttb, SdltbSource Source)? Find(string sdltbPath)
    {
        if (!Directory.Exists(Root)) return null;
        foreach (var folder in Directory.GetDirectories(Root))
        {
            var source = Read(folder);
            if (source is null || !string.Equals(source.OriginalPath, sdltbPath, StringComparison.OrdinalIgnoreCase)) continue;
            var ttb = Directory.GetFiles(folder, "*.ttb").FirstOrDefault();
            if (ttb is not null) return (folder, ttb, source);
        }
        return null;
    }

    /// <summary>A new, empty folder for a working copy, and the .ttb path in it.</summary>
    public (string Folder, string Ttb) New(string sdltbPath)
    {
        var folder = Path.Combine(Root, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        return (folder, Path.Combine(folder, Path.GetFileNameWithoutExtension(sdltbPath) + ".ttb"));
    }

    public void Save(string folder, SdltbSource source)
    {
        try
        {
            File.WriteAllText(Path.Combine(folder, SourceFile), JsonSerializer.Serialize(source, Options));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn("A working copy's source could not be saved: " + ex.Message);
        }
    }

    /// <summary>Removes a working copy.  Its termbase must be closed.</summary>
    public static void Delete(string folder)
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(folder, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn("A working copy could not be removed: " + ex.Message);
        }
    }

    private static SdltbSource? Read(string folder)
    {
        try
        {
            var file = Path.Combine(folder, SourceFile);
            return File.Exists(file) ? JsonSerializer.Deserialize<SdltbSource>(File.ReadAllText(file)) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    public void Dispose()
    {
        if (_temporary && Directory.Exists(Root)) Delete(Root);
    }
}
