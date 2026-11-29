using System.Security.Cryptography;
using System.Text;
using Vocabula.Terminology.Storage;

namespace Vocabula.Ai.Tools;

/// <summary>
/// An open termbase as the tools see it: the file (or a Trados Cloud termbase's address), its name, whether it is an
/// .sdltb's or a Trados Cloud termbase's working copy, and whether that copy has changes not yet saved.
/// </summary>
public sealed record HostTermbase(TtbTermbase Termbase, string Path, bool IsSdltb, bool IsCloud = false, bool Unsaved = false)
{
    /// <summary>The short id the model is given for it (<see cref="TermIds"/>), never the path.</summary>
    public string Id => TermIds.Of(Path);

    public string Name => Termbase.Name.Length > 0 ? Termbase.Name : System.IO.Path.GetFileNameWithoutExtension(Path);
}

/// <summary>What the terminology tools need from the application.  Implemented by the main window; by a stand-in in tests.</summary>
public interface ITermHost
{
    /// <summary>The termbases open now, in the order of the Termbases panel.</summary>
    IReadOnlyList<HostTermbase> Termbases { get; }

    /// <summary>The termbase chosen in the Terms panel, or null for none or "All open termbases".</summary>
    HostTermbase? Chosen { get; }

    /// <summary>The source and target languages chosen in the Terms panel, by name, or null.</summary>
    string? SourceLanguage { get; }
    string? TargetLanguage { get; }

    /// <summary>The name written into the history of entries (Settings › General).</summary>
    string UserName { get; }

    /// <summary>Shows an entry in the Terms panel; false when it can't be shown now (an entry is being edited).</summary>
    bool ShowEntry(HostTermbase termbase, int entry);

    /// <summary>A tool wrote to the termbase: the panels draw it again.</summary>
    void AfterWrite(HostTermbase termbase);

    /// <summary>The help: with no page, the contents as "file: title" lines; with a page, its Markdown; null for no such page.</summary>
    string? ReadHelp(string? page);
}

/// <summary>
/// Short ids for termbases, as HoboLibris gives books ("t-1a2b3c4d"): a letter for the kind and eight characters of a
/// hash of the full path.  Paths hold the Windows user name, so they never leave the computer; the same termbase gets
/// the same id in a conversation kept between sessions; and a tool can tell an id from something else.
/// </summary>
public static class TermIds
{
    public static string Of(string path)
    {
        // A Trados Cloud termbase's working copy is known by its address, which isn't a path (#17).
        var key = Cloud.CloudCopies.IsAddress(path) ? path : System.IO.Path.GetFullPath(path);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(key.ToUpperInvariant()));
        return "t-" + Convert.ToHexString(hash, 0, 4).ToLowerInvariant();
    }
}
