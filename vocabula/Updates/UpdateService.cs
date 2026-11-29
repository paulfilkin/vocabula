using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using Vocabula.Resources;
using Vocabula.Ui;

namespace Vocabula.Updates;

/// <summary>The values from the plugin's "For the application" box (multifarious Updates › Products › Vocabula).</summary>
public static class UpdateConfig
{
    public const string Endpoint = "https://multifarious.filkin.com/wp-json/multifarious-updates/v1/products/vocabula/latest";

    /// <summary>Exactly the slug in the plugin: it is part of the signed message, so a mismatch makes every signature fail.</summary>
    public const string ProductSlug = "vocabula";

    /// <summary>The name in the user agent, the temporary folder and the installer's file name.</summary>
    public const string ProductName = "Vocabula";

    /// <summary>
    /// Public keys by key id (ECDSA P-256, PEM).  A new key ships here before the plugin switches to it (key rotation).
    /// A release signed with a key not listed here is refused with the unknown-key message, and nothing is installed.
    /// ms-2026-1 (the id the publisher gave Vocabula's key in the plugin): created with New-UpdateKey on 27 November
    /// 2026; its private key is on the publisher's computer only and is never committed or uploaded.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> PublicKeys = new Dictionary<string, string>
    {
        ["ms-2026-1"] =
            "-----BEGIN PUBLIC KEY-----\n" +
            "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEO6a9DSR/IO966jHK4jJIXKXdRHQB\n" +
            "CdVxPx5r40og5lEhwCoZvIUAoUqeFFBAQlXxVN27kzU5yOIi0gKfuArm4w==\n" +
            "-----END PUBLIC KEY-----",
    };
}

/// <summary>Options › Updates, kept in settings.json (TDD 10).</summary>
public sealed class UpdateSettings
{
    /// <summary>stable or beta.</summary>
    public string Channel { get; set; } = "stable";

    /// <summary>Check silently at start-up (the default); off means only when asked.</summary>
    public bool AutomaticCheck { get; set; } = true;

    /// <summary>When the update server was last asked.</summary>
    public DateTime? LastCheckUtc { get; set; }

    /// <summary>A newer version found and not yet installed, shown as the update notice; empty when none.</summary>
    public string AvailableVersion { get; set; } = string.Empty;

    /// <summary>The version found is required (ours is below its minimumVersion).</summary>
    public bool AvailableRequired { get; set; }
}

/// <summary>What the update flow needs from the main window.</summary>
public interface IUpdateHost
{
    AppSettings Settings { get; }

    /// <summary>Shows the top bar's update notice for a version, or hides it (null).</summary>
    void ShowUpdateNotice(string? version, bool required);

    /// <summary>A line in the status bar.</summary>
    void ShowStatus(string text);

    /// <summary>Closes the window as closing does (an entry with unsaved changes is asked about); false when kept open.</summary>
    bool CloseForUpdate();
}

/// <summary>
/// Software updates from multifarious.filkin.com (the multifariousUpdates plugin): the start-up and manual checks, the
/// offer, and handing over to the installer.  UpdateClient does the asking, downloading and verifying; nothing is
/// installed unless size, SHA-256 and the ECDSA signature all match.  Ported from Mycelia's Updates/UpdateService.cs
/// (TDD 10).
/// </summary>
public static class UpdateService
{
    private static UpdateClient? _client;

    public static UpdateClient Client => _client ??= new UpdateClient(UpdateConfig.Endpoint, UpdateConfig.ProductSlug, UpdateConfig.PublicKeys,
        SemanticVersion.Current, UpdateConfig.ProductName);

    /// <summary>Where installers are downloaded; emptied at the next start (a running installer can't delete itself).</summary>
    public static string TempFolder => Path.Combine(Path.GetTempPath(), UpdateConfig.ProductName, "Updates");

    /// <summary>The verified installer to start once the program has closed (App.OnExit).</summary>
    public static string? PendingInstaller { get; private set; }

    /// <summary>--noautoupdate on the command line: start without the automatic check.</summary>
    public static bool NoAutoUpdate { get; set; }

    /// <summary>
    /// Start-up, silent: a newer version shows the update notice in the top bar, which the person clicks to download
    /// and install it.  A version found earlier and not yet installed shows the notice straight away and no check is
    /// made: the notice already offers it, and clicking it checks again.  Nothing in screenshot mode, with
    /// --noautoupdate, or when Options › Updates is set to check only when asked.
    /// </summary>
    public static async Task CheckAtStartupAsync(IUpdateHost host)
    {
        var settings = host.Settings;
        if (settings.ReadOnly)
            return;
        CleanTempFolder();
        if (NoAutoUpdate || !settings.Updates.AutomaticCheck)
        {
            ShowRemembered(host);
            return;
        }
        // An update found earlier and not yet acted on is already offered by the notice; otherwise ask at every start.
        if (ShowRemembered(host))
            return;

        var result = await Client.CheckAsync(ChannelOf(settings.Updates.Channel));
        // A failed check is tried again at the next start and leaves the notice as it was.
        if (result.Outcome != UpdateOutcome.Failed)
            Remember(host, result);
        else
            Core.Log.Warn("The update check failed: " + result.Error);
    }

    /// <summary>The notice for a version found by an earlier check, while it is still newer than this one; true when shown.</summary>
    private static bool ShowRemembered(IUpdateHost host)
    {
        var u = host.Settings.Updates;
        if (SemanticVersion.TryParse(u.AvailableVersion, out var found) && found! > Client.Current)
        {
            host.ShowUpdateNotice(u.AvailableVersion, u.AvailableRequired);
            return true;
        }
        host.ShowUpdateNotice(null, false);
        return false;
    }

    /// <summary>Keeps a check's answer: when it ran, and the newer version (shown as the notice) or none.</summary>
    private static void Remember(IUpdateHost host, UpdateCheckResult result)
    {
        var u = host.Settings.Updates;
        u.LastCheckUtc = DateTime.UtcNow;
        bool newer = result.Outcome is UpdateOutcome.Available or UpdateOutcome.Required;
        u.AvailableVersion = newer ? result.Info!.Version : string.Empty;
        u.AvailableRequired = result.Outcome == UpdateOutcome.Required;
        host.Settings.Save();
        ShowRemembered(host);
    }

    /// <summary>
    /// Menu › Check for updates…, the update notice and Options › Updates › Check now: always checks and reports every
    /// outcome.  A newer version is offered at once; Later leaves the notice showing.
    /// </summary>
    public static async Task CheckManuallyAsync(Window owner, IUpdateHost host, string? channel = null)
    {
        var settings = host.Settings;
        channel = ChannelOf(channel ?? settings.Updates.Channel);
        host.ShowStatus(Strings.Upd_Checking);
        var cursor = owner.Cursor;
        owner.Cursor = Cursors.AppStarting;
        UpdateCheckResult result;
        try
        {
            result = await Client.CheckAsync(channel);
        }
        finally
        {
            owner.Cursor = cursor;
        }
        // Remembered only for the saved channel: Check now on another channel (not yet saved with OK) leaves the notice alone.
        if (result.Outcome != UpdateOutcome.Failed && channel == ChannelOf(settings.Updates.Channel))
            Remember(host, result);
        else if (result.Outcome != UpdateOutcome.Failed)
        {
            settings.Updates.LastCheckUtc = DateTime.UtcNow;
            settings.Save();
        }
        host.ShowStatus(Strings.Status_Ready);

        switch (result.Outcome)
        {
            case UpdateOutcome.Available:
            case UpdateOutcome.Required:
                Offer(owner, host, result);
                break;
            case UpdateOutcome.UpToDate:
            case UpdateOutcome.NoRelease:
                MessageDialog.Show(owner, string.Format(Strings.Upd_UpToDate, LanguageManager.Data(Client.Current.ToString())), Strings.Upd_Title,
                    MessageBoxButton.OK, MessageBoxImage.Information, MessageBoxResult.OK);
                break;
            case UpdateOutcome.Failed:
                Core.Log.Warn("The update check failed: " + result.Error);
                MessageDialog.Show(owner, string.Format(Strings.Upd_CheckFailed, Describe(result.Error)), Strings.Upd_Title,
                    MessageBoxButton.OK, MessageBoxImage.Warning, MessageBoxResult.OK);
                break;
        }
    }

    /// <summary>
    /// The offer: download and verify in the update window, then close the main window as closing does (an entry with
    /// unsaved changes is asked about, and keeping it stops the update with nothing changed) and let App.OnExit start
    /// the installer.
    /// </summary>
    public static void Offer(Window owner, IUpdateHost host, UpdateCheckResult result)
    {
        var window = new UpdateWindow(Client, result.Info!, result.Outcome == UpdateOutcome.Required, TempFolder, UpdateConfig.ProductName + "Setup") { Owner = owner };
        if (window.ShowDialog() != true || window.InstallerPath is not { } installer)
            return;

        PendingInstaller = installer;
        host.ShowStatus(Strings.Upd_Installing);
        if (!host.CloseForUpdate())
        {
            PendingInstaller = null;
            host.ShowStatus(Strings.Upd_Cancelled);
        }
    }

    /// <summary>App.OnExit: starts the verified installer silently; it closes anything left and starts the program again.</summary>
    public static void StartPendingInstaller()
    {
        if (PendingInstaller is not { } path || !File.Exists(path))
            return;
        try
        {
            Core.Log.Info("Starting the update installer " + Path.GetFileName(path) + ".");
            Process.Start(new ProcessStartInfo
            {
                FileName = path,
                Arguments = "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS",
                UseShellExecute = true,
            });
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            Core.Log.Warn("The update installer could not be started: " + ex.Message);
        }
    }

    /// <summary>beta, or stable for anything else (the endpoint knows only those two).</summary>
    public static string ChannelOf(string? channel) => channel == "beta" ? "beta" : "stable";

    /// <summary>
    /// A problem as a sentence in the interface language.  Byte counts take the interface's digit grouping; other
    /// values (key ids, the system's own messages) are inserted as they are, left to right.
    /// </summary>
    public static string Describe(UpdateFailure? failure)
    {
        if (failure is null)
            return string.Empty;
        var text = Strings.ResourceManager.GetString("Upd_Err" + failure.Problem, Strings.Culture) ?? failure.ToString();
        var values = failure.Values
            .Select(v => (object)(v is long n ? n.ToString("N0", CultureInfo.CurrentCulture) : LanguageManager.Data(Convert.ToString(v, CultureInfo.InvariantCulture))))
            .ToArray();
        return string.Format(CultureInfo.CurrentCulture, text, values).Trim();
    }

    /// <summary>Installers from earlier updates.</summary>
    private static void CleanTempFolder()
    {
        try
        {
            if (Directory.Exists(TempFolder))
                foreach (var file in Directory.EnumerateFiles(TempFolder))
                    File.Delete(file);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
