using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace Vocabula.Ui;

/// <summary>
/// Termbase files in Windows (TDD 4, #55): which program opens <c>.ttb</c> and <c>.sdltb</c>, and making it vocabula.
/// Everything is per user (<c>HKCU\Software\Classes</c>), so it needs no administrator rights and takes precedence over
/// a registration made for all users (Trados Studio's).  The installer writes the same keys (Vocabula.iss); this is for
/// Settings, and for a vocabula run without installing.  A choice the person made in Windows ("Always use this app")
/// is protected by Windows, so for that the Default apps page is opened instead.
/// </summary>
public static class FileTypes
{
    /// <summary>The extensions vocabula opens, with its file type for each.</summary>
    public static readonly (string Extension, string ProgId)[] Types =
    [
        (".ttb", "Vocabula.Termbase.ttb"),
        (".sdltb", "Vocabula.Termbase.sdltb"),
    ];

    /// <summary>vocabula's entry in Windows' list of registered applications (Default apps).</summary>
    public const string AppName = "vocabula";
    private const string CapabilitiesKey = @"Software\multifarious\vocabula\Capabilities";

    /// <summary>The name of the program that opens <paramref name="extension"/> now, as Windows shows it; null for none.</summary>
    public static string? Handler(string extension)
    {
        var size = 512u;
        var text = new StringBuilder((int)size);
        // ASSOCF_INIT_IGNOREUNKNOWN | ASSOCF_NOTRUNCATE; ASSOCSTR_FRIENDLYAPPNAME
        var hr = AssocQueryString(0x400 | 0x20, 4, extension, null, text, ref size);
        return hr == 0 && text.Length > 0 ? text.ToString() : null;
    }

    /// <summary>
    /// The name the file type is registered under ("Trados Termbase"); null for none.  A type can be registered (with
    /// its name and icon) and still have no program to open it, as Trados Studio registers .ttb.
    /// </summary>
    public static string? TypeName(string extension)
    {
        var size = 512u;
        var text = new StringBuilder((int)size);
        // ASSOCSTR_FRIENDLYDOCNAME
        var hr = AssocQueryString(0x400 | 0x20, 3, extension, null, text, ref size);
        return hr == 0 && text.Length > 0 ? text.ToString() : null;
    }

    /// <summary>True when vocabula opens <paramref name="extension"/> now.</summary>
    public static bool IsVocabula(string extension)
    {
        var size = 1024u;
        var text = new StringBuilder((int)size);
        // ASSOCSTR_EXECUTABLE
        var hr = AssocQueryString(0x400 | 0x20, 2, extension, null, text, ref size);
        return hr == 0 && Environment.ProcessPath is { } exe
            && string.Equals(Path.GetFullPath(text.ToString()), Path.GetFullPath(exe), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Registers vocabula's file types for this user (icon, open command, Open with), vocabula as a registered
    /// application for them, and makes it the default for <paramref name="extension"/>.  True when that now works;
    /// false when the person's own choice in Windows still points elsewhere, which only Windows' settings can change.
    /// </summary>
    public static bool MakeDefault(string extension, string typeName)
    {
        if (Environment.ProcessPath is not { } exe) return false;
        Register(exe, typeName);
        var progId = Types.First(t => t.Extension == extension).ProgId;
        using (var ext = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{extension}"))
            ext.SetValue("", progId);
        SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);
        return IsVocabula(extension);
    }

    /// <summary>The file types, Open with and the registered application, without changing any default.</summary>
    private static void Register(string exe, string typeName)
    {
        var classes = Registry.CurrentUser.CreateSubKey(@"Software\Classes");
        foreach (var (extension, progId) in Types)
        {
            using (var type = classes.CreateSubKey(progId))
            {
                type.SetValue("", typeName);
                using (var icon = type.CreateSubKey("DefaultIcon")) icon.SetValue("", $"\"{exe}\",0");
                using (var command = type.CreateSubKey(@"shell\open\command")) command.SetValue("", $"\"{exe}\" \"%1\"");
            }
            using (var openWith = classes.CreateSubKey($@"{extension}\OpenWithProgids"))
                openWith.SetValue(progId, Array.Empty<byte>(), RegistryValueKind.None);
        }
        using (var caps = Registry.CurrentUser.CreateSubKey(CapabilitiesKey))
        {
            caps.SetValue("ApplicationName", AppName);
            caps.SetValue("ApplicationDescription", typeName);
            using var assoc = caps.CreateSubKey("FileAssociations");
            foreach (var (extension, progId) in Types) assoc.SetValue(extension, progId);
        }
        using (var apps = Registry.CurrentUser.CreateSubKey(@"Software\RegisteredApplications"))
            apps.SetValue(AppName, CapabilitiesKey);
        classes.Dispose();
    }

    /// <summary>Windows' Default apps page, at vocabula where Windows allows it.</summary>
    public static void OpenDefaultApps()
    {
        try
        {
            Process.Start(new ProcessStartInfo($"ms-settings:defaultapps?registeredAppUser={AppName}") { UseShellExecute = true });
        }
        catch (System.ComponentModel.Win32Exception)
        {
            Process.Start(new ProcessStartInfo("ms-settings:defaultapps") { UseShellExecute = true });
        }
    }

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    private static extern int AssocQueryString(uint flags, uint str, string assoc, string? extra, StringBuilder? output, ref uint size);

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(int eventId, uint flags, IntPtr item1, IntPtr item2);
}
