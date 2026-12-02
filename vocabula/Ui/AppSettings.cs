using System.Text.Json;
using System.Text.Json.Serialization;
using Vocabula.Core;

namespace Vocabula.Ui;

/// <summary>Preferences, kept in %AppData%\Vocabula\settings.json.  Secrets inside it go through SecretStore.</summary>
public sealed class AppSettings
{
    public static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Vocabula");
    private static readonly string FilePath = Path.Combine(Folder, "settings.json");

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public ThemeChoice Theme { get; set; } = ThemeChoice.System;

    /// <summary>The themes Light and Dark use (TDD 5.3, #21): "Light" and "Dark" for the built-in ones, else the id of
    /// one of the person's own in %AppData%\Vocabula\Themes.</summary>
    public string LightTheme { get; set; } = ThemeStore.Light;
    public string DarkTheme { get; set; } = ThemeStore.Dark;

    /// <summary>The interface language's code (de, ja, ar…), or null to match Windows' display language.</summary>
    public string? Language { get; set; }

    /// <summary>Workspace shown at start-up: the one open when the program last closed.</summary>
    public string Workspace { get; set; } = "Termbases";

    /// <summary>The main window's last position and size, in device-independent units; NaN until first saved.</summary>
    public double WindowLeft { get; set; } = double.NaN;
    public double WindowTop { get; set; } = double.NaN;
    public double WindowWidth { get; set; } = 1440;
    public double WindowHeight { get; set; } = 900;
    public bool WindowMaximised { get; set; }

    /// <summary>Termbases opened recently, most recent first.</summary>
    public List<string> RecentTermbases { get; set; } = [];

    /// <summary>Termbases open when the program last closed; opened again at start-up.</summary>
    public List<string> OpenTermbases { get; set; } = [];

    /// <summary>The name written into the history of entries this person creates and changes.</summary>
    public string UserName { get; set; } = Environment.UserName;

    /// <summary>How long .ttb termbases keep their change history (#20): everything, days or changes per entry.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public Terminology.Storage.HistoryKeepKind HistoryKeep { get; set; } = Terminology.Storage.HistoryKeepKind.All;

    public int HistoryKeepDays { get; set; } = 365;
    public int HistoryKeepVersions { get; set; } = 20;

    /// <summary>How the History window groups changes by date (#20).</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public Terminology.Storage.HistoryGrouping HistoryGroup { get; set; } = Terminology.Storage.HistoryGrouping.Day;

    /// <summary>The keeping chosen, for the termbases.</summary>
    [JsonIgnore]
    public Terminology.Storage.HistoryKeeping HistoryKeeping => HistoryKeep switch
    {
        Terminology.Storage.HistoryKeepKind.Days => new(HistoryKeep, Math.Max(1, HistoryKeepDays)),
        Terminology.Storage.HistoryKeepKind.Versions => new(HistoryKeep, Math.Max(1, HistoryKeepVersions)),
        _ => Terminology.Storage.HistoryKeeping.All,
    };

    // ---- Browse workspace: what was chosen last time ----
    public string? BrowseTermbase { get; set; }
    public string? BrowseSource { get; set; }
    public string? BrowseTarget { get; set; }

    /// <summary>The search type (#64).  Named anew so everyone starts on Best match once; the old
    /// <c>BrowseMode</c> is passed over.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public Terminology.Search.SearchMode SearchMode { get; set; } = Terminology.Search.SearchMode.BestMatch;

    /// <summary>Search every language, not only the source (#64).</summary>
    public bool SearchAllLanguages { get; set; }

    /// <summary>Accents count in Best match, Linguistic and Fuzzy (#64).</summary>
    public bool SearchMatchAccents { get; set; }

    public bool BrowseShowHistory { get; set; }
    public double BrowseListWidth { get; set; } = 340;

    /// <summary>The Terms panel's list folded away, so the entry has the panel's whole width.</summary>
    public bool BrowseListCollapsed { get; set; }

    // ---- the entry view's layout (TDD 4, #31) ----

    /// <summary>How much of an entry the view shows (the View list in the entry toolbar).</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public EntryViewKind EntryView { get; set; } = EntryViewKind.Full;

    /// <summary>Where the entry fields go: above or below the languages, beside them, or off.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public EntryFieldsPlace EntryFieldsPlace { get; set; } = EntryFieldsPlace.Above;

    /// <summary>The source and target languages in two columns, the others stacked below them.</summary>
    public bool EntryLanguagesSideBySide { get; set; }

    /// <summary>Only the source and target languages are shown.</summary>
    public bool EntrySourceTargetOnly { get; set; }

    /// <summary>Less space between the parts of an entry, and smaller terms.</summary>
    public bool EntryCompact { get; set; }

    /// <summary>A flag (or the code, where no flag fits) beside each language (#54).</summary>
    public bool ShowFlags { get; set; } = true;

    /// <summary>Folded sections, by kind and language name, not by entry (<see cref="FoldKeys"/>).</summary>
    public List<string> EntryFolded { get; set; } = [];

    /// <summary>The width of the entry fields' column when they are beside the languages.</summary>
    public double EntryFieldsWidth { get; set; } = 300;

    // ---- folding panels (TDD 4.1), by "Layout.Panel" key ----
    public Dictionary<string, double> PanelWidths { get; set; } = [];
    public List<string> FoldedPanels { get; set; } = [];
    public List<string> HiddenPanels { get; set; } = [];

    public bool AssistantOpen { get; set; }
    public double AssistantWidth { get; set; } = 380;
    public bool AssistantFolded { get; set; }

    /// <summary>Settings › Assistant and Other programs: the AI model, keys (encrypted), limits, tool policies and the MCP
    /// server (TDD 12).</summary>
    public Ai.AssistantSettings Assistant { get; set; } = new();

    /// <summary>The Extract workspace's run options and the fields chosen for adding (#16).</summary>
    public Ai.Extraction.ExtractOptions Extract { get; set; } = new();

    /// <summary>The Convert workspace's choices and presets (#19).</summary>
    public Views.ConvertSettings Convert { get; set; } = new();

    /// <summary>The glossary document's layouts (#18).</summary>
    public GlossarySettings Glossary { get; set; } = new();

    /// <summary>Settings › Trados Cloud: the accounts, their secrets and tokens encrypted (TDD 13, #17).</summary>
    public Vocabula.Cloud.CloudSettings TradosCloud { get; set; } = new();

    /// <summary>The account the Cloud workspace showed last (its id), and whether the workspace has been shown (#17).</summary>
    public string CloudAccount { get; set; } = "";
    public bool CloudSeen { get; set; }

    /// <summary>The zoom of the area below the top bar, as a factor (1.25 for 125 %; TDD 4.3).</summary>
    public double Zoom { get; set; } = Ui.Zoom.Normal;

    /// <summary>Windows' text size multiplies into the zoom (Settings › Accessibility; TDD 6.4).</summary>
    public bool FollowTextSize { get; set; } = true;

    /// <summary>Keyboard shortcuts changed from the defaults, by command id ("" for none; TDD 4.4).</summary>
    public Dictionary<string, string> Shortcuts { get; set; } = [];

    /// <summary>The Settings window's tab used last ("General", "Updates"), which it opens on next time.</summary>
    public string SettingsPage { get; set; } = "General";

    /// <summary>Settings › Updates: when to check, which releases, and what the last check found (TDD 10).</summary>
    public Vocabula.Updates.UpdateSettings Updates { get; set; } = new();

    /// <summary>
    /// Spreadsheet column mappings chosen in the Import window (#82), by the file's headers (lower case, joined by a unit
    /// separator); each column as "Kind|Language|Field".
    /// </summary>
    public Dictionary<string, List<string>> SheetMappings { get; set; } = [];

    /// <summary>The separator between synonyms and values in one spreadsheet cell, for import and export (#82).</summary>
    public string SheetSeparator { get; set; } = Terminology.Exchange.Spreadsheet.DefaultSeparator;

    /// <summary>Screenshot mode: settings are neither read nor written.</summary>
    [JsonIgnore]
    public bool ReadOnly { get; set; }

    /// <summary>
    /// How settings.json is written and read.  A number that isn't finite (a position not yet known is NaN) is written as
    /// a name, "NaN", rather than failing the whole save (#85).
    /// </summary>
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        AllowTrailingCommas = true,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), Options) ?? new AppSettings();
                // A Weava server saved before #110 loses its browser sign-in and headers; its tool policies stay.
                foreach (var server in settings.Assistant.McpServers) Ai.Mcp.McpPresets.Correct(server);
                return settings;
            }
        }
        catch (Exception ex)
        {
            // A damaged settings file is replaced with defaults.
            Log.Warn("Settings could not be read and defaults are used: " + ex.Message);
        }
        return new AppSettings();
    }

    public void Save()
    {
        if (ReadOnly) return;
        try
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, Options));
        }
        catch (Exception ex)
        {
            // Preferences are a convenience; failing to save them must not stop the program.
            Log.Warn("Settings could not be saved: " + ex.Message);
        }
    }
}
