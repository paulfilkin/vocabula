using System.ComponentModel;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Vocabula.Resources;
using Vocabula.Ui;

namespace Vocabula;

/// <summary>The main window: top bar with the workspace tabs, the workspace, the Assistant panel and the status bar.</summary>
public partial class MainWindow : Window, Updates.IUpdateHost
{
    /// <summary>
    /// Narrowest the Assistant may be; the room kept for a workspace without folding panels (the placeholders); and
    /// the workspace's own margin on each side.
    /// </summary>
    private const double AssistantMinWidth = 300, WorkspaceMinWidth = 480, WorkspaceMargin = 12;

    private readonly AppSettings _settings;
    private readonly Dictionary<string, RadioButton> _tabs;
    private readonly Dictionary<string, FrameworkElement> _views = [];
    private string _workspace = "";

    /// <summary>The workspaces in tab order, with their icon and the text their placeholder shows.</summary>
    private static readonly (string Name, string Icon, Func<string> Title, Func<string> Text)[] Workspaces =
    [
        ("Termbases", "Termbase", () => Strings.Ws_Termbases, () => Strings.Ws_Termbases_Text),
        ("Convert", "Convert", () => Strings.Ws_Convert, () => Strings.Ws_Convert_Text),
        ("Extract", "Extract", () => Strings.Ws_Extract, () => Strings.Ws_Extract_Text),
        ("Cloud", "Cloud", () => Strings.Ws_Cloud, () => Strings.Ws_Cloud_Text),
    ];

    public MainWindow(AppSettings settings)
    {
        _settings = settings;
        Termbases = new OpenTermbases(settings);
        InitializeComponent();
        TermbasesWorkspace = new Ui.Views.TermbasesWorkspace(Termbases, settings, SetStatus);
        // The Extract workspace (#16): adding offers Undo through the Terms panel, as a batch change does.
        ExtractWorkspace = new Ui.Views.ExtractWorkspace(Termbases, settings, SetStatus, page => ShowSettings(page),
            (open, undo, text) => TermbasesWorkspace.Terms.OfferUndo(open, undo, text))
        {
            // Extract starts with the termbase chosen here, and with none it offers to open or make one.
            CurrentTermbase = () => TermbasesWorkspace.Selection.Current ?? Termbases.Items.FirstOrDefault(),
            OpenTermbase = () => TermbasesWorkspace.Actions.BrowseAndOpen(),
            NewTermbase = languages => TermbasesWorkspace.Actions.NewTermbase(languages),
        };
        // The Convert workspace (#19).
        ConvertWorkspace = new Ui.Views.ConvertWorkspace(settings, SetStatus);
        // While one of the Assistant's tools runs an extraction, its busy line says the step under way (#28).
        ExtractWorkspace.StageChanged += line => _assistant?.ShowProgress(line);
        // The Cloud workspace (#17): a downloaded termbase opens in the Termbases workspace.
        CloudWorkspace = new Ui.Views.CloudWorkspace(settings, Termbases, SetStatus, () => ShowSettings("TradosCloud"),
            async path => await OpenAtStartAsync([path], showTermbases: true),
            open =>
            {
                Navigate("Termbases");
                TermbasesWorkspace.Selection.Select(open);
            });
        // The translation check (#63) uses the Assistant's MCP servers, connected when first needed.
        TermbasesWorkspace.McpHub = () => Assistant.Hub;
        ExtractWorkspace.McpHub = () => Assistant.Hub;
        TermbasesWorkspace.UploadToCloud = async t =>
        {
            Navigate("Cloud");
            await CloudWorkspace.UploadAsync(t);
        };
        // Undo for a batch change, offered in the status bar (#51).
        TermbasesWorkspace.Selection.Changed += ShowTermbase;
        TermbasesWorkspace.Terms.UndoOffered += (text, undo) => { if (undo is null) WithdrawUndo(); else OfferUndo(text, undo); };
        StatusUndo.Click += async (_, _) =>
        {
            if (_undo is not { } undo) return;
            WithdrawUndo();
            await undo();
        };
        ThemeManager.ApplyTitleBar(this);
        LanguageManager.Prepare(this);

        _tabs = new()
        {
            ["Termbases"] = TabTermbases,
            ["Convert"] = TabConvert,
            ["Extract"] = TabExtract,
            ["Cloud"] = TabCloud,
        };

        VersionText.Text = string.Format(Strings.Status_Version, Version);
        StatusLeft.Text = Strings.Status_Ready;

        RestorePlacement();
        // The window fits the monitor it is on, after a move to one with other scaling and at start-up (#26).
        // Screenshot mode places and sizes the window itself.
        if (!settings.ReadOnly) Ui.WindowFit.Attach(this, MinWidth, MinHeight);
        Navigate(settings.Workspace);
        if (settings.AssistantOpen) ShowAssistant();
        Body.SizeChanged += (_, _) => UpdateAssistantColumn();
        SizeChanged += (_, _) => FitTopBar();
        // Shortcuts from the table (TDD 4.4), after the focused control has had the key.
        KeyDown += (_, e) => Shortcuts.Run(e, [("Window.Settings", ShowSettings), ("Window.Panels", ShowPanelsMenu), ("Window.Help", () => HelpWindow.Open(this, HelpTopic())), ("Window.Assistant", FocusAssistant)]);
        Shortcuts.Show(SettingsButton, "Window.Settings", Strings.Opt_Title);
        PreviewKeyDown += MovePanels;
        // Zoom (TDD 4.3): the area below the top bar, at the level saved; Ctrl+wheel over it changes the level.
        Body.LayoutTransform = Ui.Zoom.Transform;
        // Windows' text size multiplies into it unless turned off in Settings › Accessibility (TDD 6.4).
        Ui.Zoom.FollowTextSize = settings.FollowTextSize;
        ShowZoom(settings.Zoom);
        // The zoom keys in other windows (About, the update window) save the level as they do here.
        Ui.Zoom.Change = SetZoom;
        Body.PreviewMouseWheel += (_, e) =>
        {
            if (Ui.Zoom.FromWheel(e) is not { } level) return;
            SetZoom(level);
            e.Handled = true;
        };

        // The quiet update check (TDD 10); it does nothing in screenshot mode, where settings are read-only.
        Loaded += async (_, _) => await Updates.UpdateService.CheckAtStartupAsync(this);
        // Other programs' MCP server, when Settings › Other programs has it on (TDD 12).
        Loaded += (_, _) => ApplyServer();
    }

    /// <summary>The open termbases, shared by the workspaces.</summary>
    public OpenTermbases Termbases { get; }

    private Ui.Views.TermbasesWorkspace TermbasesWorkspace { get; }

    private Ui.Views.ExtractWorkspace ExtractWorkspace { get; }

    private Ui.Views.CloudWorkspace CloudWorkspace { get; }

    private Ui.Views.ConvertWorkspace ConvertWorkspace { get; }

    /// <summary>The folding panels of the workspace on show, or null for a workspace without them.</summary>
    private FoldLayout? CurrentLayout =>
        WorkspaceHost.Content == TermbasesWorkspace ? TermbasesWorkspace.Layout
        : WorkspaceHost.Content == ExtractWorkspace ? ExtractWorkspace.Layout
        : WorkspaceHost.Content == CloudWorkspace ? CloudWorkspace.Layout
        : WorkspaceHost.Content == ConvertWorkspace ? ConvertWorkspace.Layout
        : null;

    /// <summary>--convert: the Convert workspace with files added and converted, for check pictures (#19).</summary>
    internal async Task ConvertForCheck(IEnumerable<string> files, string? mergeLanguage = null, string? filter = null)
    {
        Navigate("Convert");
        await ConvertWorkspace.ConvertForCheck(files.Select(System.IO.Path.GetFullPath), mergeLanguage, filter);
    }

    /// <summary>--convert-fields: the Convert workspace with files added and the Fields window on their list, for check pictures (#83).</summary>
    internal async Task<Ui.Views.ConvertFieldsWindow> ConvertFieldsForCheck(IEnumerable<string> files)
    {
        Navigate("Convert");
        return await ConvertWorkspace.FieldsForCheck(files.Select(System.IO.Path.GetFullPath));
    }

    /// <summary>--extract and --extract-select: the Extract workspace with a source run, for check pictures (#16).</summary>
    internal async Task ExtractForCheck(string path, string? select, string? source = null)
    {
        Navigate("Extract");
        await ExtractWorkspace.RunForCheck(path, select, source);
    }

    /// <summary>--extract-open: the Extract workspace with an extraction file opened, for check pictures (#49).</summary>
    internal async Task ExtractOpenForCheck(string path)
    {
        Navigate("Extract");
        await ExtractWorkspace.OpenExtraction(System.IO.Path.GetFullPath(path), quiet: true);
    }

    /// <summary>--extract-stop-words: the Stop words window of the Extract workspace's source language, for check pictures (#47).</summary>
    internal Window StopWordsWindowForCheck() => ExtractWorkspace.StopWordsWindowForCheck();

    /// <summary>--extract-memory: the translation memory lookup window, for check pictures (#64).</summary>
    internal Window? MemoryWindowForCheck() => ExtractWorkspace.MemoryWindowForCheck();

    /// <summary>--extract-add: the Extract workspace with its Add sources window on a tab, for check pictures (#29).</summary>
    internal Window ExtractAddWindowForCheck(string tab)
    {
        Navigate("Extract");
        return ExtractWorkspace.Sources.AddWindowForCheck(tab);
    }

    /// <summary>Shows a message on the left of the status bar.</summary>
    public void SetStatus(string text) => StatusLeft.Text = text;

    private Func<Task>? _undo;

    /// <summary>Offers Undo for a batch change in the status bar beside its message (#51); null takes the offer away.</summary>
    public void OfferUndo(string text, Func<Task>? undo)
    {
        SetStatus(text);
        _undo = undo;
        StatusUndo.Content = Strings.Batch_Undo;
        System.Windows.Automation.AutomationProperties.SetName(StatusUndo, Strings.Batch_UndoName);
        StatusUndo.Visibility = undo is null ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>The Undo offer goes, leaving the message.</summary>
    public void WithdrawUndo()
    {
        _undo = null;
        StatusUndo.Visibility = Visibility.Collapsed;
    }

    /// <summary>
    /// Opens termbases at start-up: those named on the command line, otherwise those open when the program last
    /// closed.  Problems with remembered termbases go to the status bar only.
    /// </summary>
    public async Task OpenAtStartAsync(IReadOnlyList<string> files, bool showTermbases, bool edit = false, string? search = null, bool all = false, string? source = null)
    {
        var quiet = files.Count == 0;
        foreach (var file in quiet ? _settings.OpenTermbases.ToList() : files)
            await TermbasesWorkspace.Actions.Open(file, quiet);
        // The termbase chosen last time, once they are all open (each one opened takes the choice in turn).
        if (quiet) TermbasesWorkspace.Selection.Restore();
        var terms = TermbasesWorkspace.Terms;
        if (search is not null && Termbases.Items.Count > 0)
        {
            // --search text [--all]: the Terms panel with that search run (for check pictures).
            Navigate("Termbases");
            await Dispatcher.InvokeAsync(() => terms.SearchFor(search, all, source), System.Windows.Threading.DispatcherPriority.ContextIdle);
            if (edit) await Dispatcher.InvokeAsync(terms.EditShown, System.Windows.Threading.DispatcherPriority.ContextIdle);
            return;
        }
        if (edit && Termbases.Items.Count > 0)
        {
            // --edit: the Terms panel with its first entry in the editor (for check pictures).
            Navigate("Termbases");
            await Dispatcher.InvokeAsync(terms.EditShown, System.Windows.Threading.DispatcherPriority.ContextIdle);
            return;
        }
        if (Termbases.Items.Count == 0 || quiet || !showTermbases) return;
        Navigate("Termbases");
    }

    /// <summary>
    /// Termbases from a later start (a double-click while vocabula is open; TDD 4, #55): the window comes to the front,
    /// restored if minimised, and each file opens as Open would, in the Termbases workspace.  Without files, the
    /// window only comes to the front.
    /// </summary>
    public async void OpenFromAnotherStart(IReadOnlyList<string> files)
    {
        if (WindowState == WindowState.Minimized) WindowState = _wasMaximised ? WindowState.Maximized : WindowState.Normal;
        Show();
        Activate();
        // Windows may refuse the foreground to a window that didn't ask for it; a moment on top brings it up anyway.
        Topmost = true;
        Topmost = false;
        Focus();
        if (files.Count == 0) return;
        Navigate("Termbases");
        foreach (var file in files)
            await TermbasesWorkspace.Actions.Open(file);
    }

    /// <summary>Whether the window was maximised before it was minimised, to restore it the same way.</summary>
    private bool _wasMaximised;

    protected override void OnStateChanged(EventArgs e)
    {
        base.OnStateChanged(e);
        if (WindowState != WindowState.Minimized) _wasMaximised = WindowState == WindowState.Maximized;
    }

    /// <summary>The running version, from &lt;Version&gt; in the project file.</summary>
    public static string Version =>
        Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0";

    /// <summary>Hides the version in the status bar, so check pictures don't date.</summary>
    public void HideVersion() => VersionText.Visibility = Visibility.Collapsed;

    /// <summary>
    /// The chosen termbase in the status bar, in the Termbases workspace: its name (where it is as the tooltip), "All open
    /// termbases", or nothing when none is open.
    /// </summary>
    private void ShowTermbase()
    {
        var selection = TermbasesWorkspace.Selection;
        var name = selection.IsAll ? Strings.Br_AllTermbases : selection.Current is { } t ? LanguageManager.Data(t.Summary.Name) : null;
        TermbaseText.Text = name is null ? "" : string.Format(System.Globalization.CultureInfo.CurrentCulture, Strings.Status_Termbase, name);
        TermbaseText.ToolTip = selection.Current is { } current ? current.Place : null;
        TermbaseText.Visibility = name is not null && _workspace == "Termbases" ? Visibility.Visible : Visibility.Collapsed;
    }

    // ---- workspaces ----

    /// <summary>
    /// Shows a workspace by name; an unknown name shows the first one.  "Browse", from settings and command lines of
    /// before the Termbases panels (TDD 4), is the Termbases workspace.
    /// </summary>
    public void Navigate(string name)
    {
        var ws = Workspaces.FirstOrDefault(w => string.Equals(w.Name, name, StringComparison.OrdinalIgnoreCase));
        if (ws.Name is null) ws = Workspaces[0];
        if (_workspace == ws.Name) return;
        _workspace = ws.Name;

        if (!_views.TryGetValue(ws.Name, out var view))
        {
            view = ws.Name switch
            {
                "Termbases" => TermbasesWorkspace,
                "Extract" => ExtractWorkspace,
                "Cloud" => CloudWorkspace,
                "Convert" => ConvertWorkspace,
                _ => new Border { Style = UiKit.Res<Style>("Panel"), Margin = new Thickness(WorkspaceMargin), Child = UiKit.EmptyState(ws.Icon, ws.Title(), ws.Text()) },
            };
            _views[ws.Name] = view;
        }
        WorkspaceHost.Content = view;
        _tabs[ws.Name].IsChecked = true;
        _settings.Workspace = ws.Name;
        UpdateAssistantColumn();
        ShowTermbase();
    }

    /// <summary>The folding panels on show, in order: the workspace's, then the Assistant (F6).</summary>
    private List<FoldPanel> PanelsOnShow()
    {
        var panels = CurrentLayout?.Shown.ToList() ?? [];
        if (_assistantPanel is not null && AssistantOpen) panels.Add(_assistantPanel);
        return panels;
    }

    /// <summary>
    /// F6 and Shift+F6 (or the keys they are changed to, TDD 4.4) move the keyboard focus to the next or previous
    /// panel: into it when open, onto its strip when folded.  From outside the panels (the top bar), F6 goes to the first.
    /// </summary>
    private void MovePanels(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (FoldOrClosePanel(e) || ZoomKeys(e)) return;
        var forward = Shortcuts.Matches("Window.NextPanel", e);
        var back = !forward && Shortcuts.Matches("Window.PreviousPanel", e);
        if (!forward && !back) return;
        var panels = PanelsOnShow();
        if (panels.Count == 0) return;
        var at = panels.FindIndex(p => p.IsKeyboardFocusWithin);
        var next = at < 0 ? (back ? panels.Count - 1 : 0) : (at + (back ? panels.Count - 1 : 1)) % panels.Count;
        var panel = panels[next];
        if (panel.Body == TermbasesWorkspace.List && !panel.IsFolded) TermbasesWorkspace.List.FocusList();
        else if (panel.Body == TermbasesWorkspace.Terms && !panel.IsFolded) TermbasesWorkspace.Terms.FocusInside();
        else panel.FocusInside();
        e.Handled = true;
    }

    /// <summary>
    /// The panel with the keyboard focus: Ctrl+Shift+Minus folds it, or opens it again from its strip; Ctrl+Shift+W
    /// closes it (not the last one on show; the Assistant is hidden).  The focus goes where folding and closing put it
    /// (the strip, or the first panel).  True when the key was one of these.
    /// </summary>
    private bool FoldOrClosePanel(System.Windows.Input.KeyEventArgs e)
    {
        var fold = Shortcuts.Matches("Window.FoldPanel", e);
        var close = !fold && Shortcuts.Matches("Window.ClosePanel", e);
        if (!fold && !close) return false;
        if (PanelsOnShow().FirstOrDefault(p => p.IsKeyboardFocusWithin) is not { } panel) return false;
        e.Handled = true;
        if (fold)
        {
            if (panel.IsFolded || panel.CanFold) panel.SetFolded(!panel.IsFolded, byPerson: true);
        }
        else if (panel == _assistantPanel) HideAssistant();
        else CurrentLayout?.SetShown(panel, false);
        return true;
    }

    // ---- zoom (TDD 4.3) ----


    /// <summary>
    /// Draws the area below the top bar, and every other Vocabula window, at a level without saving it (Settings shows
    /// its choice this way).
    /// </summary>
    public void ShowZoom(double level)
    {
        Ui.Zoom.Set(level);
        UpdateAssistantColumn();
    }


    /// <summary>Zooms to a level, saves it, and says so in the status bar (which screen readers read out).</summary>
    public void SetZoom(double level)
    {
        ShowZoom(level);
        _settings.Zoom = Ui.Zoom.Current;
        _settings.Save();
        SetStatus(string.Format(System.Globalization.CultureInfo.CurrentCulture, Strings.Zoom_Level, Ui.Zoom.Current));
    }

    /// <summary>Ctrl+Plus, Ctrl+Minus and Ctrl+0 (main keyboard or number pad): zoom in, out, and back to 100 %.</summary>
    private bool ZoomKeys(System.Windows.Input.KeyEventArgs e)
    {
        if (Ui.Zoom.FromKey(e) is not { } l) return false;
        SetZoom(l);
        e.Handled = true;
        return true;
    }

    private void OnTabChecked(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { Tag: string name }) Navigate(name);
    }

    // ---- Assistant panel (as in Mycelia: the top bar's button shows or hides it; shown, it folds like any panel) ----

    private FoldPanel? _assistantPanel;

    private bool AssistantOpen => AssistantHost.Content is not null;

    private void OnAssistantToggle(object sender, RoutedEventArgs e)
    {
        if (AssistantOpen) HideAssistant();
        else ShowAssistant();
    }

    /// <summary>Opens the Assistant as a panel on the right, folded or open as it was left.</summary>
    public void ShowAssistant()
    {
        if (_assistantPanel is null)
        {
            var body = AssistantBody();
            _assistantPanel = new FoldPanel
            {
                Key = "Assistant",
                Title = Strings.Assistant_Title,
                Icon = "Assistant",
                Side = FoldSide.End,
                MinSize = AssistantMinWidth,
                CanRemove = true,
                // The pane's own buttons (copy, new conversation) in the panel's header (TDD 12).
                HeaderTools = _pane?.Tools,
                Body = body,
            };
            _assistantPanel.EnsureBuilt();
            _assistantPanel.SetFolded(_settings.AssistantFolded);
            _assistantPanel.FoldedChanged += UpdateAssistantColumn;
            _assistantPanel.FoldToggled += () =>
            {
                _settings.AssistantFolded = _assistantPanel.IsFolded;
                _settings.Save();
            };
            _assistantPanel.RemoveRequested += HideAssistant;
        }
        AssistantHost.Content = _assistantPanel;
        UpdateAssistantColumn();
        if (!_settings.AssistantOpen)
        {
            _settings.AssistantOpen = true;
            _settings.Save();
        }
    }

    public void HideAssistant()
    {
        var hadFocus = AssistantHost.IsKeyboardFocusWithin;
        AssistantColumn.Width = new GridLength(0);
        AssistantSplitter.Visibility = Visibility.Collapsed;
        AssistantHost.Content = null;
        _settings.AssistantOpen = false;
        _settings.Save();
        // The focus was in the panel that has gone: back to the button that brings it back.
        if (hadFocus) AssistantButton.Focus();
    }

    /// <summary>The panel's column: a strip when folded, else its width within the room the workspace leaves.</summary>
    private void UpdateAssistantColumn()
    {
        if (!AssistantOpen || _assistantPanel is null) return;
        var folded = _assistantPanel.IsFolded;
        var width = folded ? FoldPanel.StripWidth : ClampAssistantWidth(_settings.AssistantWidth);
        AssistantColumn.Width = new GridLength(width + WorkspaceMargin);
        AssistantSplitter.Visibility = folded ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>
    /// The panel's width kept between its least and what leaves the workspace's open panels their least.  When even its
    /// least doesn't leave that, the workspace folds panels to make room (FoldLayout).
    /// </summary>
    private double ClampAssistantWidth(double width)
    {
        var workspace = CurrentLayout is { } layout ? layout.MinimumWidth + 2 * WorkspaceMargin : WorkspaceMinWidth;
        var room = (Body.ActualWidth > 0 ? Body.ActualWidth : Width) - workspace - WorkspaceMargin;
        return Math.Max(AssistantMinWidth, Math.Min(width, room));
    }

    private void OnAssistantDrag(object sender, DragDeltaEventArgs e)
    {
        var width = ClampAssistantWidth(AssistantColumn.ActualWidth - WorkspaceMargin - e.HorizontalChange);
        AssistantColumn.Width = new GridLength(width + WorkspaceMargin);
    }

    private void OnAssistantDragDone(object sender, DragCompletedEventArgs e)
    {
        _settings.AssistantWidth = AssistantColumn.ActualWidth - WorkspaceMargin;
        _settings.Save();
    }

    /// <summary>
    /// The definition window for a check picture or report (#50): a new termbase from the glossary or multilingual
    /// template, or the chosen termbase's definition, with the first field of each level opened.  Nothing it does is
    /// kept.
    /// </summary>
    /// <summary>--batch: the Batch window on the chosen termbase, for check pictures (#51).</summary>
    internal Ui.BatchWindow? BatchWindowForCheck(string which) => TermbasesWorkspace.Terms.BatchWindowForCheck(which);

    /// <summary>--filter edit: the Filter window on the chosen termbase, for check pictures (#53).</summary>
    internal Ui.FilterWindow? FilterWindowForCheck() => TermbasesWorkspace.Terms.FilterWindowForCheck();

    /// <summary>--filter list: the chosen termbase's first filter in the Terms panel, for check pictures (#53).</summary>
    internal void ChooseFirstFilter() => TermbasesWorkspace.Terms.ChooseFirstFilter();

    /// <summary>--input-model edit: the Input model window on the chosen termbase, for check pictures (#65).</summary>
    internal Ui.InputModelWindow? InputModelWindowForCheck() => TermbasesWorkspace.Terms.InputModelWindowForCheck();

    /// <summary>--input-model new: a new entry started from an example input model, for check pictures (#65).</summary>
    internal void NewEntryWithExampleModel() => TermbasesWorkspace.Terms.NewEntryWithExampleModel();

    /// <summary>The Import window with a file (or the Export window when there is none) on the chosen termbase, for check pictures (#81).</summary>
    internal Window? ExchangeWindowForCheck(string? import) =>
        TermbasesWorkspace.Selection.Current is not { } t ? null
        : import is null ? TermbasesWorkspace.ExportWindowFor(t)
        : TermbasesWorkspace.ImportWindowFor(t, System.IO.Path.GetFullPath(import));

    /// <summary>--update: the Update from file window on the chosen termbase, for check pictures (#15).</summary>
    internal Ui.UpdateWindow? UpdateWindowForCheck(string file) =>
        TermbasesWorkspace.Selection.Current is { } t ? TermbasesWorkspace.UpdateWindowFor(t, System.IO.Path.GetFullPath(file)) : null;

    /// <summary>--duplicates groups|merge: the Duplicates panel on the chosen termbase, searched, for check pictures (#52, #93).</summary>
    internal async Task DuplicatesForCheck(bool merge)
    {
        if (TermbasesWorkspace.Selection.Current is not { } t) return;
        await TermbasesWorkspace.StartDuplicates(t);
        if (merge) TermbasesWorkspace.Duplicates.ShowFirstMerge();
    }

    /// <summary>--translation-check: the Translation check panel on the chosen termbase, for check pictures (#63, #93).</summary>
    internal void TranslationCheckForCheck()
    {
        if (TermbasesWorkspace.Selection.Current is { } t) TermbasesWorkspace.CheckTranslation(t);
    }

    /// <summary>--history: the History window on the chosen termbase, or the entry the Terms panel shows, for check pictures (#20).</summary>
    internal Ui.HistoryWindow? HistoryWindowForCheck(bool entry) =>
        TermbasesWorkspace.Selection.Current is not { } t ? null
        : entry ? (TermbasesWorkspace.Terms.ShownEntryId is { } id ? TermbasesWorkspace.HistoryWindowFor(t, id) : null)
        : TermbasesWorkspace.HistoryWindowFor(t);

    /// <summary>--glossary: the Glossary document window on the chosen termbase, for check pictures (#18).</summary>
    internal Ui.GlossaryWindow? GlossaryWindowForCheck() =>
        TermbasesWorkspace.Selection.Current is { } t ? TermbasesWorkspace.GlossaryWindowFor(t) : null;

    /// <summary>--readiness: the Ready for AI translation panel on the chosen termbase, checked, for check pictures (#62, #91).</summary>
    internal Task ReadinessForCheck() =>
        TermbasesWorkspace.Selection.Current is { } t ? TermbasesWorkspace.StartReadiness(t) : Task.CompletedTask;

    internal Window DefinitionWindowForCheck(string which)
    {
        var editing = which == "edit" ? TermbasesWorkspace.Selection.Current : null;
        var window = new TermbaseDefinitionWindow(Termbases, editing, (_, _, _) => Task.FromResult(false)) { Owner = this };
        if (which == "multilingual") window.StartWith(TermbaseTemplates.Start.Multilingual);
        window.OpenFirstFields();
        return window;
    }

    // ---- menu, language and settings (TDD 4.2) ----

    /// <summary>The menu: what isn't a setting.  Settings and the interface language have their own buttons.</summary>
    private void OnMenu(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = MenuButton, Placement = PlacementMode.Bottom };

        // New termbase (TDD 9.2): in the Termbases workspace, where it opens.
        var create = new MenuItem { Header = Strings.Def_NewMenu, Icon = UiKit.Icon("Plus", 16), InputGestureText = Shortcuts.Of("Termbases.NewTermbase") is { } newKeys ? Shortcuts.Display(newKeys) : "", IsEnabled = !_settings.ReadOnly };
        create.Click += (_, _) => { Navigate("Termbases"); TermbasesWorkspace.NewTermbase(); };
        menu.Items.Add(create);
        menu.Items.Add(new Separator());

        var panels = new MenuItem { Header = Strings.Menu_Panels, InputGestureText = Shortcuts.Of("Window.Panels") is { } keys ? Shortcuts.Display(keys) : "" };
        foreach (var item in PanelItems()) panels.Items.Add(item);
        menu.Items.Add(panels);
        menu.Items.Add(new Separator());

        var help = new MenuItem { Header = Strings.Menu_Help, Icon = UiKit.Icon("Question", 16), InputGestureText = Shortcuts.Of("Window.Help") is { } helpKeys ? Shortcuts.Display(helpKeys) : "" };
        help.Click += (_, _) => HelpWindow.Open(this, HelpTopic());
        menu.Items.Add(help);

        var updates = new MenuItem { Header = Strings.Menu_CheckUpdates, Icon = UiKit.Icon("Update", 16) };
        updates.Click += (_, _) => CheckForUpdates();
        menu.Items.Add(updates);

        var about = new MenuItem { Header = Strings.Menu_About, Icon = UiKit.Icon("Info", 16) };
        about.Click += (_, _) => new AboutWindow { Owner = this }.ShowDialog();
        menu.Items.Add(about);
        menu.Items.Add(new Separator());

        var exit = new MenuItem { Header = Strings.Menu_Exit };
        exit.Click += (_, _) => Close();
        menu.Items.Add(exit);

        menu.IsOpen = true;
    }

    /// <summary>
    /// Menu › Panels (TDD 4.1): every panel, ticked when on show; choosing one shows it or removes it.  The last
    /// workspace panel on show can't be removed.  The panels are the Extract or Cloud workspace's while it is on show,
    /// otherwise the Termbases workspace's; one chosen from another workspace goes to its own first.
    /// </summary>
    private IEnumerable<MenuItem> PanelItems()
    {
        var extract = WorkspaceHost.Content == ExtractWorkspace;
        var cloud = WorkspaceHost.Content == CloudWorkspace;
        var layout = extract ? ExtractWorkspace.Layout : cloud ? CloudWorkspace.Layout : TermbasesWorkspace.Layout;
        var shownCount = layout.Shown.Count();
        foreach (var panel in layout.Panels)
        {
            var shown = layout.IsShown(panel);
            var item = new MenuItem { Header = panel.Title, IsCheckable = true, IsChecked = shown, IsEnabled = !shown || shownCount > 1 };
            item.Click += (_, _) =>
            {
                if (extract) ExtractWorkspace.SetPanelShown(panel, !shown);
                else if (cloud) CloudWorkspace.SetPanelShown(panel, !shown);
                else
                {
                    Navigate("Termbases");
                    TermbasesWorkspace.SetPanelShown(panel, !shown);
                }
            };
            yield return item;
        }
        var assistant = new MenuItem { Header = Strings.Assistant_Title, IsCheckable = true, IsChecked = AssistantOpen };
        assistant.Click += (_, _) =>
        {
            if (AssistantOpen) HideAssistant();
            else
            {
                ShowAssistant();
                Dispatcher.BeginInvoke(() => _assistantPanel?.FocusInside(), System.Windows.Threading.DispatcherPriority.Input);
            }
        };
        yield return assistant;
    }

    /// <summary>
    /// The help page for what has the keyboard focus (TDD 11): the editor, the entry view, the terms list and search
    /// box, the Termbases panel or the details; another workspace or the Assistant, getting started; anywhere else,
    /// the contents.
    /// </summary>
    private string HelpTopic()
    {
        if (_assistantPanel is not null && _assistantPanel.IsKeyboardFocusWithin) return HelpTopics.Assistant;
        if (WorkspaceHost.Content == ExtractWorkspace) return HelpTopics.Extract;
        if (WorkspaceHost.Content == ConvertWorkspace) return HelpTopics.Convert;
        if (WorkspaceHost.Content == CloudWorkspace) return HelpTopics.Cloud;
        if (WorkspaceHost.Content != TermbasesWorkspace) return HelpTopics.GettingStarted;
        for (var d = System.Windows.Input.Keyboard.FocusedElement as DependencyObject; d is not null; d = ParentOf(d))
        {
            switch (d)
            {
                case EntryEditor: return HelpTopics.Editing;
                case EntryView: return HelpTopics.EntryView;
                case Ui.Views.TermsPanel: return HelpTopics.Searching;
                case Ui.Views.TermbaseListPanel: return HelpTopics.OpeningAndSaving;
                case Ui.Views.TermbaseDetailsPanel: return HelpTopics.Details;
            }
            if (_assistantPanel is not null && d == _assistantPanel) return HelpTopics.Assistant;
        }
        return HelpTopics.Contents;
    }

    /// <summary>The parent of an element, through the visual tree and, inside documents, the logical one.</summary>
    private static DependencyObject? ParentOf(DependencyObject d) =>
        (d is System.Windows.Media.Visual or System.Windows.Media.Media3D.Visual3D ? System.Windows.Media.VisualTreeHelper.GetParent(d) : null)
        ?? LogicalTreeHelper.GetParent(d);

    /// <summary>Ctrl+Shift+P: the Panels list on its own, under the menu button.</summary>
    private void ShowPanelsMenu()
    {
        var menu = new ContextMenu { PlacementTarget = MenuButton, Placement = PlacementMode.Bottom };
        System.Windows.Automation.AutomationProperties.SetName(menu, Strings.Menu_Panels);
        foreach (var item in PanelItems()) menu.Items.Add(item);
        menu.IsOpen = true;
        if (menu.Items.Count > 0 && menu.Items[0] is MenuItem first) first.Focus();
    }

    /// <summary>
    /// The language button: Match Windows, then each language in its own name.  The interface is built in one
    /// language, so a change is saved and takes effect at the next start; Vocabula offers to restart now.
    /// </summary>
    private void OnLanguage(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = LanguageButton, Placement = PlacementMode.Bottom };
        System.Windows.Automation.AutomationProperties.SetName(menu, Strings.Lang_Title);
        var choices = new List<(string? Code, string Name)> { (null, Strings.Lang_System) };
        choices.AddRange(LanguageManager.Languages.Select(l => ((string?)l.Code, l.Name)));
        foreach (var (code, name) in choices)
        {
            var item = new MenuItem { Header = name, IsCheckable = true, IsChecked = _settings.Language == code };
            // A language's own name is set in its own direction (Arabic and Hebrew right to left) and with its glyphs.
            if (code is not null)
            {
                var culture = System.Globalization.CultureInfo.GetCultureInfo(code);
                item.Header = new TextBlock
                {
                    Text = name,
                    FlowDirection = culture.TextInfo.IsRightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
                    Language = System.Windows.Markup.XmlLanguage.GetLanguage(culture.IetfLanguageTag),
                };
                System.Windows.Automation.AutomationProperties.SetName(item, name);
            }
            item.Click += (_, _) => ChooseLanguage(code, name);
            menu.Items.Add(item);
            if (code is null) menu.Items.Add(new Separator());
        }
        menu.IsOpen = true;
    }

    /// <summary>True when the window is closing to start again in another language.</summary>
    private bool _restart;

    private void ChooseLanguage(string? code, string name)
    {
        if (_settings.Language == code) return;
        _settings.Language = code;
        _settings.Save();
        var question = string.Format(Strings.Lang_Restart, code is null ? Strings.Lang_System : name);
        if (MessageDialog.Show(this, question, Strings.App_Name, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.Yes) != MessageBoxResult.Yes)
            return;
        _restart = true;
        Close();
        // Closing can be refused (an entry with unsaved changes, kept by Cancel): then there is no restart.
        _restart = false;
    }

    private void OnSettings(object sender, RoutedEventArgs e) => ShowSettings();

    /// <summary>The Settings window (the cog, or Ctrl+,), on the page used last or the one given; OK saves.</summary>
    public void ShowSettings() => ShowSettings(null);

    public void ShowSettings(string? page)
    {
        if (page is not null) _settings.SettingsPage = page;
        var dialog = new SettingsWindow(_settings, ((Ai.IAssistantHost)this).Tools, Assistant.Ollama, Assistant.Hub) { Owner = this };
        dialog.CheckForUpdatesNow = channel => Updates.UpdateService.CheckManuallyAsync(dialog, this, channel);
        dialog.PreviewZoom = ShowZoom;
        var ok = dialog.ShowDialog() == true;
        // OK or not, the window remembers its last tab; OK also changes the settings themselves.
        _settings.Save();
        // The entry view's layout may have changed on its page (#31).
        if (ok) TermbasesWorkspace.Terms.LayoutChanged();
        // How long change history is kept may have changed (#20).
        if (ok) _ = Termbases.ApplyHistoryKeepingAsync();
        // The Assistant's model and tool policies may have changed on its page (TDD 12).
        if (ok) AssistantSettingsChanged();
        // The Trados Cloud accounts may have changed (#17).
        if (ok) _ = CloudWorkspace.SettingsChangedAsync();
        if (ok) ExtractWorkspace.Sources.ShowCloudAccounts();
    }

    /// <summary>Window widths below which the top bar drops words: first on Assistant and Update, then on the tabs.</summary>
    private const double CompactButtonsWidth = 1240, CompactTabsWidth = 1140;

    /// <summary>
    /// Keeps the top bar from overlapping in a narrow window (as in Mycelia): the Assistant and Update buttons, then
    /// the workspace tabs, show their icons only; each keeps its name as a tooltip and for screen readers.
    /// </summary>
    private void FitTopBar()
    {
        var buttons = ActualWidth < CompactButtonsWidth ? Visibility.Collapsed : Visibility.Visible;
        AssistantLabel.Visibility = buttons;
        UpdateLabel.Visibility = buttons;
        var tabs = ActualWidth < CompactTabsWidth ? Visibility.Collapsed : Visibility.Visible;
        foreach (var tab in NavTabs.Children.OfType<RadioButton>())
        {
            if (tab.Content is not StackPanel panel) continue;
            foreach (var label in panel.Children.OfType<TextBlock>())
            {
                label.Visibility = tabs;
                tab.ToolTip = tabs == Visibility.Visible ? null : label.Text;
            }
        }
    }
    /// <summary>Menu › Check for updates… and the update notice: checks now and offers a newer version.</summary>
    public void CheckForUpdates() => _ = Updates.UpdateService.CheckManuallyAsync(this, this);

    private void OnUpdateNotice(object sender, RoutedEventArgs e) => CheckForUpdates();

    AppSettings Updates.IUpdateHost.Settings => _settings;

    void Updates.IUpdateHost.ShowStatus(string text) => SetStatus(text);

    void Updates.IUpdateHost.ShowUpdateNotice(string? version, bool required)
    {
        UpdateButton.Visibility = version is null ? Visibility.Collapsed : Visibility.Visible;
        if (version is null) return;
        var tip = string.Format(required ? Strings.Upd_NoticeRequiredTip : Strings.Upd_NoticeTip, LanguageManager.Data(version));
        UpdateButton.ToolTip = tip;
        System.Windows.Automation.AutomationProperties.SetName(UpdateButton, tip);
    }

    /// <summary>True once the window has closed; closing can be refused by an entry with unsaved changes.</summary>
    private bool _closed;

    bool Updates.IUpdateHost.CloseForUpdate()
    {
        Close();
        return _closed;
    }

    protected override void OnClosed(EventArgs e)
    {
        _closed = true;
        base.OnClosed(e);
        if (_restart && Environment.ProcessPath is { } exe)
        {
            // Let go first, so the new start is the one vocabula rather than handing over to this one (TDD 4, #55).
            App.Instance?.Release();
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe) { UseShellExecute = false });
        }
    }

    // ---- window placement ----

    private void RestorePlacement()
    {
        if (_settings.ReadOnly) return;
        Width = Math.Max(MinWidth, _settings.WindowWidth);
        Height = Math.Max(MinHeight, _settings.WindowHeight);
        if (!double.IsNaN(_settings.WindowLeft) && !double.IsNaN(_settings.WindowTop) && IsOnScreen(_settings.WindowLeft, _settings.WindowTop))
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = _settings.WindowLeft;
            Top = _settings.WindowTop;
        }
        if (_settings.WindowMaximised) WindowState = WindowState.Maximized;
    }

    /// <summary>True when the window's top-left corner would land on the visible desktop (a monitor may have gone).</summary>
    private static bool IsOnScreen(double left, double top) =>
        left >= SystemParameters.VirtualScreenLeft - 40 && top >= SystemParameters.VirtualScreenTop - 10
        && left < SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 100
        && top < SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 60;

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel) return;
        if (!TermbasesWorkspace.Terms.ConfirmLeave())
        {
            e.Cancel = true;
            return;
        }
        var bounds = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
        // A maximised window Windows has no restored size for gives empty bounds, whose numbers are infinite: the last
        // real position and size are kept instead (#85).
        if (!bounds.IsEmpty && double.IsFinite(bounds.Left) && double.IsFinite(bounds.Top) && double.IsFinite(bounds.Width) && double.IsFinite(bounds.Height))
        {
            _settings.WindowLeft = bounds.Left;
            _settings.WindowTop = bounds.Top;
            _settings.WindowWidth = bounds.Width;
            _settings.WindowHeight = bounds.Height;
        }
        _settings.WindowMaximised = WindowState == WindowState.Maximized;
        _settings.Save();
        // Before the termbases close: a request still running stops, and the conversation is saved (TDD 12).
        ShutdownAssistant();
        Termbases.Dispose();
    }
}
