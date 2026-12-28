using System.Globalization;
using System.Text;
using System.Windows;
using Vocabula.Core;
using Vocabula.Resources;
using Vocabula.Ui;

namespace Vocabula;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // --check (TDD 8.1, #156): the published program checks itself without a window, for the release build and CI, which
        // wait for its exit code.  It stands outside the one-vocabula-per-user rule and touches no settings and no log.
        if (e.Args.Contains("--check"))
        {
            Log.Enabled = false;
            using var output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
            Shutdown(SelfCheck.Run(output));
            return;
        }
        Start(e);
    }

    /// <summary>Every start but --check.  A method of its own: .NET loads the DLLs a method uses when it is entered, and
    /// with one missing, --check would end here in a crash instead of reporting it.</summary>
    private void Start(StartupEventArgs e)
    {
        // --mcp-relay (TDD 12): a windowless bridge between an MCP client on standard input and output (Claude Desktop) and
        // the running vocabula's server.  It stands outside the one-vocabula-per-user rule and writes no log.
        if (e.Args.Contains("--mcp-relay"))
        {
            Log.Enabled = false;
            var at = Array.IndexOf(e.Args, "--port");
            int? port = at >= 0 && at + 1 < e.Args.Length && int.TryParse(e.Args[at + 1], out var p) ? p : null;
            var server = AppSettings.Load().Assistant.Server;
            // Off this thread, which waits here: the relay's awaits would otherwise resume on it, and never do (#160).
            Task.Run(() => Ai.Server.McpRelay.RunAsync(server, port)).GetAwaiter().GetResult();
            Shutdown(0);
            return;
        }

        var args = CommandLine.Parse(e.Args);
        // The accessibility report runs like a screenshot, writing its file instead of a picture.
        var output = args.Screenshot ?? args.Report;
        var screenshot = output is not null;

        // One vocabula per user (TDD 4, #55): a termbase double-clicked while vocabula is open goes to that one, which
        // comes to the front.  Check pictures, reports and the help export run on their own.
        if (!screenshot && args.ExportHelp is null)
        {
            var files = args.Files.Select(f => Path.GetFullPath(f)).ToList();
            Instance = SingleInstance.Start(files, beforeSend: () => AllowSetForegroundWindow(-1));
            if (Instance is null)
            {
                Shutdown(0);
                return;
            }
        }

        // Screenshot mode reads and writes nothing: no settings, no log.
        Log.Enabled = !screenshot;
        Log.Prune();
        Log.Info($"Vocabula {Vocabula.MainWindow.Version} starting.");

        DispatcherUnhandledException += (_, ex) =>
        {
            ex.Handled = true;
            if (screenshot)
            {
                // Keep going: one failed redraw must not stop the picture being taken.
                File.WriteAllText(Path.GetFullPath(output!) + ".error.txt", ex.Exception.ToString());
                return;
            }
            Log.Error("Unhandled exception.", ex.Exception);
            var text = string.Format(Strings.Error_Unexpected, ex.Exception.Message);
            try
            {
                MessageDialog.Show(null, text, Strings.App_Name, MessageBoxButton.OK, MessageBoxImage.Warning, MessageBoxResult.OK);
            }
            catch (Exception) when (!screenshot)
            {
                // Too early or too broken for vocabula's own box (no theme yet): Windows' one.
                MessageBox.Show(text, Strings.App_Name, MessageBoxButton.OK, MessageBoxImage.Warning, MessageBoxResult.OK, LanguageManager.MessageOptions);
            }
        };

        try
        {
            var settings = screenshot ? new AppSettings { ReadOnly = true } : AppSettings.Load();
            // The language first: it decides the strings and the direction of every window made after it.
            LanguageManager.Apply(args.Language ?? settings.Language);
            ThemeManager.Apply(args.Theme ?? settings.Theme, settings.LightTheme, settings.DarkTheme);
            // --theme with a theme's name: that theme of the person's own for this run (#21).
            var named = args.ThemeName is { } themeName
                ? ThemeManager.Store.List().FirstOrDefault(t => string.Equals(t.Name, themeName, StringComparison.CurrentCultureIgnoreCase) || t.Id == themeName)
                : null;
            if (named is not null)
                ThemeManager.Apply(named.Base == ThemeBase.Dark ? ThemeChoice.Dark : ThemeChoice.Light,
                    named.Base == ThemeBase.Light ? named.Id : null, named.Base == ThemeBase.Dark ? named.Id : null);

            if (args.Workspace is not null) settings.Workspace = args.Workspace;
            if (args.Assistant) settings.AssistantOpen = true;
            if (args.EntryView is { } entryView) settings.EntryView = entryView;
            if (args.EntryFields is { } entryFields) settings.EntryFieldsPlace = entryFields;
            // The keyboard shortcuts, before any window shows them (TDD 4.4).
            Shortcuts.Load(settings.Shortcuts);
            // Flags beside languages (#54).
            LanguageFlag.Show = settings.ShowFlags;

            // --export-help: the help pages as HTML for the website, then exit (TDD 11).
            if (args.ExportHelp is { } exportFolder)
            {
                HelpExport.Write(Path.GetFullPath(exportFolder));
                Shutdown(0);
                return;
            }

            var window = new MainWindow(settings);
            MainWindow = window;
            if (args.Zoom is { } zoom) window.ShowZoom(zoom);
            if (screenshot)
            {
                window.HideVersion();
                if (args.Assistant) window.ShowAssistantSample();
                // With --definition, the picture or report is of the definition window instead.
                if (args.Definition is null && args.Batch is null && !args.ExtractMemory && !args.Glossary && args.History is null && !args.ConvertFields && args.Filter is not "edit" && args.InputModel is not "edit" && args.Import is null && !args.Export && args.ExtractAdd is null && args.Update is null && !args.ExtractStopWords && !args.ThemeEditor) ScreenshotRunner.Prepare(window, output!, args.Width, args.Height, args.Scale, report: args.Report is not null);
            }
            window.Show();
            var opening = window.OpenAtStartAsync(args.Files, showTermbases: args.Workspace is null, edit: args.Edit, search: args.Search, all: args.All, source: args.Source);
            if (args.Definition is { } which) _ = ShowDefinitionAsync(window, opening, which, args, output);
            if (args.Batch is { } batch) _ = ShowBatchAsync(window, opening, batch, args, output);
            // The checks' pictures are of the main window, taken once the check is done.
            if (args.Duplicates is { } duplicates) ScreenshotRunner.Hold(ShowDuplicatesAsync(window, opening, duplicates));
            if (args.Readiness) ScreenshotRunner.Hold(ShowReadinessAsync(window, opening));
            if (args.Glossary) _ = ShowGlossaryAsync(window, opening, args, output);
            if (args.History is { } history) _ = ShowHistoryAsync(window, opening, history == "entry", args, output);
            if (args.TranslationCheck) ScreenshotRunner.Hold(ShowTranslationCheckAsync(window, opening));
            if (args.Filter is { } filter) _ = ShowFilterAsync(window, opening, filter, args, output);
            if (args.InputModel is { } model) _ = ShowInputModelAsync(window, opening, model, args, output);
            if (args.ExtractOpen is { } extraction) ScreenshotRunner.Hold(ShowExtractOpenAsync(window, opening, extraction));
            if (args.Convert.Count > 0 && args.ConvertFields) _ = ShowConvertFieldsAsync(window, opening, args.Convert, args, output);
            else if (args.Convert.Count > 0) ScreenshotRunner.Hold(ShowConvertAsync(window, opening, args.Convert, args.ConvertMerge, args.ConvertFilter));
            if (args.Extract is { } extract && args.ExtractStopWords) _ = ShowExtractStopWordsAsync(window, opening, extract, args, output);
            if (args.Extract is { } lookup && args.ExtractMemory) _ = ShowExtractMemoryAsync(window, opening, lookup, args, output);
            else if (args.Extract is { } extracting) ScreenshotRunner.Hold(ShowExtractAsync(window, opening, extracting, args.ExtractSelect, args.Source));
            if (args.Import is not null || args.Export) _ = ShowExchangeAsync(window, opening, args, output);
            if (args.Update is { } update) _ = ShowUpdateAsync(window, opening, update, args, output);
            if (args.ExtractAdd is { } tab) _ = ShowExtractAddAsync(window, opening, tab, args, output);
            if (args.ThemeEditor) _ = ShowThemeEditorAsync(window, opening, named, args, output);
            if (Instance is { } instance)
            {
                instance.Problem = Log.Warn;
                instance.Listen(files => Dispatcher.BeginInvoke(() => window.OpenFromAnotherStart(files)));
            }
        }
        catch (Exception ex) when (screenshot)
        {
            File.WriteAllText(Path.GetFullPath(output!) + ".error.txt", ex.ToString());
            Shutdown(1);
        }
    }

    /// <summary>--extract: the Extract workspace with a source run by statistics, once the termbases are open (#16).</summary>
    private static async Task ShowExtractAsync(Vocabula.MainWindow main, Task opening, string path, string? select, string? source)
    {
        await opening;
        await main.ExtractForCheck(path, select, source);
    }

    /// <summary>--convert-fields with --convert: the Fields window on the files' list, for check pictures (#83).</summary>
    private static async Task ShowConvertFieldsAsync(Vocabula.MainWindow main, Task opening, IReadOnlyList<string> files, CommandLine args, string? output)
    {
        await opening;
        var window = await main.ConvertFieldsForCheck(files);
        if (output is not null) ScreenshotRunner.Prepare(window, output, args.Width, args.Height, args.Scale, report: args.Report is not null);
        window.Show();
    }

    /// <summary>--convert: the Convert workspace with the files given converted, for check pictures (#19).</summary>
    private static async Task ShowConvertAsync(Vocabula.MainWindow main, Task opening, IReadOnlyList<string> files, string? merge, string? filter)
    {
        await opening;
        await main.ConvertForCheck(files, merge, filter);
    }

    /// <summary>--extract-open: the Extract workspace with an extraction file opened, for check pictures (#49).</summary>
    private static async Task ShowExtractOpenAsync(Vocabula.MainWindow main, Task opening, string path)
    {
        await opening;
        await main.ExtractOpenForCheck(path);
    }

    /// <summary>--extract with --extract-stop-words: the source run, then the Stop words window on its language, for check pictures (#47).</summary>
    /// <summary>--extract-memory: the translation memory lookup window on the extraction's candidates, for check pictures (#64).</summary>
    private static async Task ShowExtractMemoryAsync(Vocabula.MainWindow main, Task opening, string path, CommandLine args, string? output)
    {
        await opening;
        await main.ExtractForCheck(path, args.ExtractSelect, args.Source);
        if (main.MemoryWindowForCheck() is not { } window) return;
        if (output is not null) ScreenshotRunner.Prepare(window, output, args.Width, args.Height, args.Scale, report: args.Report is not null);
        window.Show();
    }

    private static async Task ShowExtractStopWordsAsync(Vocabula.MainWindow main, Task opening, string path, CommandLine args, string? output)
    {
        await opening;
        await main.ExtractForCheck(path, args.ExtractSelect, args.Source);
        var window = main.StopWordsWindowForCheck();
        if (output is not null) ScreenshotRunner.Prepare(window, output, args.Width, args.Height, args.Scale, report: args.Report is not null);
        window.Show();
    }

    /// <summary>--extract-add: the Extract workspace's Add sources window on a tab, for check pictures (#29).</summary>
    private static async Task ShowExtractAddAsync(Vocabula.MainWindow main, Task opening, string tab, CommandLine args, string? output)
    {
        await opening;
        var window = main.ExtractAddWindowForCheck(tab);
        if (output is not null) ScreenshotRunner.Prepare(window, output, args.Width, args.Height, args.Scale, report: args.Report is not null);
        window.Show();
    }

    /// <summary>--definition: the definition window, once the termbases named are open, for check pictures (#50).</summary>
    private static async Task ShowDefinitionAsync(Vocabula.MainWindow main, Task opening, string which, CommandLine args, string? output)
    {
        await opening;
        var window = main.DefinitionWindowForCheck(which);
        if (output is not null) ScreenshotRunner.Prepare(window, output, args.Width, args.Height, args.Scale, report: args.Report is not null);
        window.Show();
    }

    /// <summary>--batch: the Batch window on the chosen termbase, its preview made, for check pictures (#51).</summary>
    private static async Task ShowBatchAsync(Vocabula.MainWindow main, Task opening, string which, CommandLine args, string? output)
    {
        await opening;
        if (main.BatchWindowForCheck(which) is not { } window) return;
        window.Owner = main;
        await window.PreviewNow();
        if (output is not null) ScreenshotRunner.Prepare(window, output, args.Width, args.Height, args.Scale, report: args.Report is not null);
        window.Show();
    }

    /// <summary>--duplicates: the Duplicates panel on the chosen termbase, its groups found (and the first merged), for check pictures (#52, #93).</summary>
    private static async Task ShowDuplicatesAsync(Vocabula.MainWindow main, Task opening, string which)
    {
        await opening;
        await main.DuplicatesForCheck(which == "merge");
    }

    /// <summary>--translation-check: the Translation check panel on the chosen termbase, for check pictures (#63, #93).</summary>
    private static async Task ShowTranslationCheckAsync(Vocabula.MainWindow main, Task opening)
    {
        await opening;
        main.TranslationCheckForCheck();
    }

    /// <summary>--history termbase|entry: the History window on the chosen termbase or the entry shown, for check pictures (#20).</summary>
    private static async Task ShowHistoryAsync(Vocabula.MainWindow main, Task opening, bool entry, CommandLine args, string? output)
    {
        await opening;
        if (main.HistoryWindowForCheck(entry) is not { } window) return;
        if (output is not null) ScreenshotRunner.Prepare(window, output, args.Width, args.Height, args.Scale, report: args.Report is not null);
        window.Show();
    }

    /// <summary>--glossary: the Glossary document window on the chosen termbase, its preview drawn, for check pictures (#18).</summary>
    private static async Task ShowGlossaryAsync(Vocabula.MainWindow main, Task opening, CommandLine args, string? output)
    {
        await opening;
        if (main.GlossaryWindowForCheck() is not { } window) return;
        await window.DrawPreview();
        if (output is not null) ScreenshotRunner.Prepare(window, output, args.Width, args.Height, args.Scale, report: args.Report is not null);
        window.Show();
    }

    /// <summary>--readiness: the Ready for AI translation panel on the chosen termbase, checked, for check pictures (#62, #91).</summary>
    private static async Task ShowReadinessAsync(Vocabula.MainWindow main, Task opening)
    {
        await opening;
        await main.ReadinessForCheck();
    }

    /// <summary>--import file or --export: the Import window with that file compared, or the Export window, on the chosen termbase (#81).</summary>
    /// <summary>--update file: the Update from file window on the chosen termbase with that file compared, for check pictures (#15).</summary>
    private static async Task ShowUpdateAsync(Vocabula.MainWindow main, Task opening, string file, CommandLine args, string? output)
    {
        await opening;
        if (main.UpdateWindowForCheck(file) is not { } window) return;
        await window.Compare();
        if (output is not null) ScreenshotRunner.Prepare(window, output, args.Width, args.Height, args.Scale, report: args.Report is not null);
        window.Show();
    }

    private static async Task ShowExchangeAsync(Vocabula.MainWindow main, Task opening, CommandLine args, string? output)
    {
        await opening;
        if (main.ExchangeWindowForCheck(args.Import) is not { } window) return;
        if (window is Ui.ImportWindow import) await import.Compare();
        if (window is Ui.ExportWindow export && args.ExportFormat is { } format) export.ChooseFormat(format);
        if (output is not null) ScreenshotRunner.Prepare(window, output, args.Width, args.Height, args.Scale, report: args.Report is not null);
        window.Show();
    }

    /// <summary>--filter: the Filter window with an example filter, or the first filter chosen in the Terms panel, for check pictures (#53).</summary>
    private static async Task ShowFilterAsync(Vocabula.MainWindow main, Task opening, string which, CommandLine args, string? output)
    {
        await opening;
        if (which == "list")
        {
            main.ChooseFirstFilter();
            return;
        }
        if (main.FilterWindowForCheck() is not { } window) return;
        window.Owner = main;
        await window.CountNow();
        if (output is not null) ScreenshotRunner.Prepare(window, output, args.Width, args.Height, args.Scale, report: args.Report is not null);
        window.Show();
    }

    /// <summary>--input-model: the Input model window with an example model, or a new entry started from it in the
    /// editor, for check pictures (#65).</summary>
    private static async Task ShowInputModelAsync(Vocabula.MainWindow main, Task opening, string which, CommandLine args, string? output)
    {
        await opening;
        if (which == "new")
        {
            main.NewEntryWithExampleModel();
            return;
        }
        if (main.InputModelWindowForCheck() is not { } window) return;
        window.Owner = main;
        if (output is not null) ScreenshotRunner.Prepare(window, output, args.Width, args.Height, args.Scale, report: args.Report is not null);
        window.Show();
    }

    /// <summary>
    /// --theme-editor: the theme editor on the theme named with --theme, or on a new dark theme with a few colours set
    /// (one pair below WCAG AA, so the contrast list shows), for check pictures (#21).  Nothing is saved.
    /// </summary>
    private static async Task ShowThemeEditorAsync(Vocabula.MainWindow main, Task opening, CustomTheme? named, CommandLine args, string? output)
    {
        await opening;
        var theme = named ?? new CustomTheme
        {
            Name = Strings.Theme_NewDefaultName,
            Base = ThemeBase.Dark,
            Colours = new(StringComparer.Ordinal) { ["Brand"] = "#3FA7D6", ["BrandHover"] = "#5BB6DE", ["BrandPressed"] = "#2E8FBC", ["Muted"] = "#6E7F86" },
        };
        var window = new ThemeEditorWindow(theme, _ => { }, () => { }) { Owner = main };
        if (output is not null) ScreenshotRunner.Prepare(window, output, args.Width, args.Height, args.Scale, report: args.Report is not null);
        window.Show();
    }

    /// <summary>This vocabula as the one per user, listening for later starts; null in screenshot mode.</summary>
    public static SingleInstance? Instance { get; private set; }

    /// <summary>Lets the vocabula already running take the foreground when this start hands over to it.</summary>
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int processId);

    protected override void OnExit(ExitEventArgs e)
    {
        Instance?.Dispose();
        Log.Info("Vocabula closed.");
        // A verified update, once everything has closed: the installer replaces the program and starts it again.
        Updates.UpdateService.StartPendingInstaller();
        base.OnExit(e);
    }
}

/// <summary>
/// Command-line arguments:
/// <c>--screenshot &lt;png&gt;</c> draws the window behind the others, saves its picture and exits, reading and writing
/// no settings; <c>--size WxH</c> (default 1440x900) and <c>--scale 1.5</c> (the picture's resolution, default the
/// monitor's) go with it.  <c>--workspace &lt;name&gt;</c> starts on a workspace, <c>--theme light|dark|system</c> overrides
/// the theme for this run (or a theme of the person's own, by its name; #21), and <c>--assistant</c> opens the Assistant
/// panel.  <c>--theme-editor</c> opens the theme editor on that theme, or on a new one, for check pictures (#21).  <c>--edit</c> opens the first entry of
/// the Terms panel in the editor (for check pictures).  <c>--zoom 200</c> zooms for this run, not saved.
/// <c>--entry-view</c> and <c>--entry-fields</c> set the entry view's layout (#31), kept like a choice in the toolbar.
/// <c>--export-help &lt;folder&gt;</c> writes the help pages as HTML and exits (TDD 11).  <c>--check</c> checks the
/// published program without a window and exits (TDD 8.1); it is handled before the others are read.
/// <c>--definition new|multilingual|edit</c> opens the New termbase window (from the glossary or the multilingual
/// template) or the chosen termbase's definition, for check pictures (#50).
/// <c>--filter edit|list</c> opens the Filter window with an example, or chooses the first filter in the Terms panel,
/// for check pictures (#53).
/// <c>--input-model edit|new</c> opens the Input model window with an example model, or a new entry started from it, for
/// check pictures (#65).
/// <c>--a11y-report &lt;file&gt;</c> runs the same way and writes the accessibility report instead (TDD 6.4).
/// <c>--high-contrast</c> uses the high-contrast palette for this run (with the system's current colours).  <c>--language &lt;code&gt;</c> sets the interface language for
/// this run (de, ja, ar…), not saved.  <c>--noautoupdate</c> skips the update check at start-up.  Anything else is a
/// termbase file to open.
/// </summary>
public sealed record CommandLine(string? Screenshot, int Width, int Height, double? Scale, string? Workspace, ThemeChoice? Theme, bool Assistant, IReadOnlyList<string> Files)
{
    public bool Edit { get; init; }

    /// <summary><c>--search text</c> runs that search in the Browse workspace, across all open termbases with <c>--all</c>
    /// (for check pictures).</summary>
    public string? Search { get; init; }
    public bool All { get; init; }

    /// <summary><c>--source name</c>: the source language for <c>--search</c>.</summary>
    public string? Source { get; init; }

    /// <summary><c>--language code</c>: the interface language for this run, not saved.</summary>
    public string? Language { get; init; }

    /// <summary><c>--a11y-report file</c>: write the accessibility report (TDD 6.4) and exit, like a screenshot.</summary>
    public string? Report { get; init; }

    /// <summary><c>--zoom percent</c>: the zoom for this run (TDD 4.3), not saved; for check pictures.</summary>
    public double? Zoom { get; init; }

    /// <summary><c>--entry-view terms|termfields|full</c>: how much of an entry the view shows (#31); for check pictures.</summary>
    public EntryViewKind? EntryView { get; init; }

    /// <summary><c>--entry-fields above|below|beside|off</c>: where the entry fields go (#31); for check pictures.</summary>
    public EntryFieldsPlace? EntryFields { get; init; }

    /// <summary><c>--export-help folder</c>: write the help pages as HTML there and exit (TDD 11).</summary>
    public string? ExportHelp { get; init; }

    /// <summary><c>--definition new|multilingual|edit</c>: the definition window, for check pictures (#50).</summary>
    public string? Definition { get; init; }

    /// <summary><c>--batch change|pattern|delete</c>: the Batch window with an example sentence, for check pictures (#51).</summary>
    public string? Batch { get; init; }

    /// <summary><c>--duplicates groups|merge</c>: the Duplicates panel, for check pictures (#52, #93).</summary>
    public string? Duplicates { get; init; }

    /// <summary><c>--readiness</c>: the Ready for AI translation panel, checked, for check pictures (#62, #91).</summary>
    public bool Readiness { get; init; }

    /// <summary><c>--translation-check</c>: the Translation check panel, for check pictures (#63, #93).</summary>
    public bool TranslationCheck { get; init; }

    /// <summary><c>--extract-memory</c> (with <c>--extract</c>): the translation memory lookup window, for check pictures (#64).</summary>
    public bool ExtractMemory { get; init; }

    /// <summary><c>--glossary</c>: the Glossary document window, for check pictures (#18).</summary>
    public bool Glossary { get; init; }

    /// <summary><c>--history termbase|entry</c>: the History window, for check pictures (#20).</summary>
    public string? History { get; init; }

    /// <summary><c>--filter edit|list</c>: the Filter window, or a filter chosen in the Terms panel, for check pictures (#53).</summary>
    public string? Filter { get; init; }

    /// <summary><c>--input-model edit|new</c>: the Input model window, or a new entry started from an example model, for check pictures (#65).</summary>
    public string? InputModel { get; init; }

    /// <summary>--import file: the Import window with that file compared, for check pictures (#81).</summary>
    public string? Import { get; init; }

    /// <summary><c>--update file</c>: the Update from file window with that file compared (#15).</summary>
    public string? Update { get; init; }

    /// <summary>--export [xml|excel|csv|txt]: the Export window in that format, for check pictures (#81, #82).</summary>
    public bool Export { get; init; }

    public string? ExportFormat { get; init; }

    /// <summary>--extract file: the Extract workspace with that source run by statistics, for check pictures (#16).</summary>
    public string? Extract { get; init; }

    /// <summary>--extract-select term: that candidate chosen, with --extract.</summary>
    public string? ExtractSelect { get; init; }

    /// <summary><c>--extract-add studio|cloud|files</c>: the Extract workspace's Add sources window on that tab, for check pictures (#29).</summary>
    public string? ExtractAdd { get; init; }

    /// <summary><c>--extract-stop-words</c>, with <c>--extract</c>: the Stop words window after the run, for check pictures (#47).</summary>
    public bool ExtractStopWords { get; init; }

    /// <summary><c>--extract-open file</c>: the Extract workspace with that extraction opened, for check pictures (#49).</summary>
    public string? ExtractOpen { get; init; }

    /// <summary><c>--convert file</c> (again for more): the Convert workspace with the files converted, for check pictures (#19).</summary>
    public IReadOnlyList<string> Convert { get; init; } = [];

    /// <summary><c>--convert-merge language</c> and <c>--convert-filter text</c>, with <c>--convert</c>: merged by a shared term in that language, filtered (#57).</summary>
    public string? ConvertMerge { get; init; }

    /// <summary><c>--convert-fields</c>, with <c>--convert</c>: the Fields window on the files' list instead of converting (#83).</summary>
    public bool ConvertFields { get; init; }
    public string? ConvertFilter { get; init; }

    /// <summary><c>--theme name</c>: a theme of the person's own, by its name, for this run (#21).</summary>
    public string? ThemeName { get; init; }

    /// <summary><c>--theme-editor</c>: the theme editor on the theme named with <c>--theme</c>, or a new one, for check pictures (#21).</summary>
    public bool ThemeEditor { get; init; }

    public static CommandLine Parse(string[] a)
    {
        var files = new List<string>();
        string? screenshot = null, workspace = null;
        int width = 1440, height = 900;
        double? scale = null;
        ThemeChoice? theme = null;
        string? themeName = null;
        var themeEditor = false;
        var assistant = false;
        var edit = false;
        var all = false;
        var readiness = false;
        var translationCheck = false;
        var extractMemory = false;
        var glossary = false;
        string? history = null;
        string? search = null, source = null, language = null, report = null;
        double? zoom = null;
        EntryViewKind? entryView = null;
        EntryFieldsPlace? entryFields = null;
        string? exportHelp = null, definition = null, batch = null, duplicates = null, filter = null, inputModel = null;
        string? extract = null, extractSelect = null, extractAdd = null, import = null, update = null;
        var extractStopWords = false;
        string? extractOpen = null;
        var convert = new List<string>();
        string? convertMerge = null, convertFilter = null;
        var convertFields = false;
        var export = false;
        string? exportFormat = null;
        for (var i = 0; i < a.Length; i++)
        {
            var next = i + 1 < a.Length ? a[i + 1] : null;
            switch (a[i])
            {
                case "--screenshot" when next is not null: screenshot = a[++i]; break;
                case "--a11y-report" when next is not null: report = a[++i]; break;
                case "--export-help" when next is not null: exportHelp = a[++i]; break;
                case "--definition" when next is "new" or "multilingual" or "edit": definition = a[++i]; break;
                case "--batch" when next is "change" or "pattern" or "delete": batch = a[++i]; break;
                case "--duplicates" when next is "groups" or "merge": duplicates = a[++i]; break;
                case "--readiness": readiness = true; break;
                case "--translation-check": translationCheck = true; break;
                case "--extract-memory": extractMemory = true; break;
                case "--glossary": glossary = true; break;
                case "--history" when next is "termbase" or "entry": history = a[++i]; break;
                case "--filter" when next is "edit" or "list": filter = a[++i]; break;
                case "--input-model" when next is "edit" or "new": inputModel = a[++i]; break;
                case "--workspace" when next is not null: workspace = a[++i]; break;
                case "--assistant": assistant = true; break;
                case "--edit": edit = true; break;
                case "--all": all = true; break;
                case "--noautoupdate": Updates.UpdateService.NoAutoUpdate = true; break;
                case "--high-contrast": ThemeManager.ForceHighContrast = true; break;
                case "--search" when next is not null: search = a[++i]; break;
                case "--extract" when next is not null: extract = a[++i]; break;
                case "--import" when next is not null: import = a[++i]; break;
                case "--update" when next is not null: update = a[++i]; break;
                case "--export":
                    export = true;
                    if (next is "xml" or "excel" or "csv" or "txt" or "tbx3basic" or "tbx3min" or "tbx3core" or "tbx2basic" or "tbx2" or "tbx2002" or "utx" or "tmx") exportFormat = a[++i];
                    break;
                case "--extract-select" when next is not null: extractSelect = a[++i]; break;
                case "--extract-add" when next is "studio" or "cloud" or "files": extractAdd = a[++i]; break;
                case "--extract-stop-words": extractStopWords = true; break;
                case "--extract-open" when next is not null: extractOpen = a[++i]; break;
                case "--convert" when next is not null: convert.Add(a[++i]); break;
                case "--convert-merge" when next is not null: convertMerge = a[++i]; break;
                case "--convert-fields": convertFields = true; break;
                case "--convert-filter" when next is not null: convertFilter = a[++i]; break;
                case "--source" when next is not null: source = a[++i]; break;
                case "--language" when next is not null: language = a[++i]; break;
                case "--zoom" when next is not null && double.TryParse(next.TrimEnd('%'), NumberStyles.Float, CultureInfo.InvariantCulture, out var z) && z is >= 50 and <= 300:
                    zoom = z / 100; i++; break;
                case "--theme" when next is not null && Enum.TryParse<ThemeChoice>(next, true, out var t) && !int.TryParse(next, out _): theme = t; i++; break;
                case "--theme" when next is not null: themeName = a[++i]; break;
                case "--theme-editor": themeEditor = true; break;
                case "--entry-view" when next is not null:
                    entryView = next.ToLowerInvariant() switch { "terms" => EntryViewKind.TermsOnly, "termfields" => EntryViewKind.TermFields, "full" => EntryViewKind.Full, _ => null };
                    i++;
                    break;
                case "--entry-fields" when next is not null && Enum.TryParse<EntryFieldsPlace>(next, true, out var place): entryFields = place; i++; break;
                case "--scale" when next is not null && double.TryParse(next, NumberStyles.Float, CultureInfo.InvariantCulture, out var s) && s is >= 0.5 and <= 4:
                    scale = s; i++; break;
                case "--size" when next is not null:
                    var parts = next.Split('x');
                    if (parts.Length == 2 && int.TryParse(parts[0], out var w) && int.TryParse(parts[1], out var h)) (width, height) = (w, h);
                    i++;
                    break;
                default:
                    if (!a[i].StartsWith("--", StringComparison.Ordinal)) files.Add(a[i]);
                    break;
            }
        }
        return new CommandLine(screenshot, width, height, scale, workspace, theme, assistant, files) { Edit = edit, Search = search, All = all, Source = source, Language = language, Zoom = zoom, Report = report, EntryView = entryView, EntryFields = entryFields, ExportHelp = exportHelp, Definition = definition, Batch = batch, Duplicates = duplicates, Readiness = readiness, TranslationCheck = translationCheck, ExtractMemory = extractMemory, Glossary = glossary, History = history, Filter = filter, InputModel = inputModel, Extract = extract, ExtractSelect = extractSelect, ExtractAdd = extractAdd, ExtractStopWords = extractStopWords, ExtractOpen = extractOpen, Convert = convert, ConvertMerge = convertMerge, ConvertFields = convertFields, ConvertFilter = convertFilter, Import = import, Update = update, Export = export, ExportFormat = exportFormat, ThemeName = themeName, ThemeEditor = themeEditor };
    }
}
