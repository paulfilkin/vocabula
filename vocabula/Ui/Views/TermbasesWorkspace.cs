using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Vocabula.Resources;

namespace Vocabula.Ui.Views;

/// <summary>
/// The Termbases workspace (TDD 4): three folding panels side by side (<see cref="FoldLayout"/>).  Termbases lists
/// the open and recent termbases; choosing one shows its terms and entries in Terms, and its details in Termbase
/// details.  Any of them can be removed, and Menu › Panels brings it back (TDD 4.1).  The keyboard shortcuts work
/// from anywhere in the workspace, and bring the Terms panel back if it was folded or removed.
/// </summary>
public sealed class TermbasesWorkspace : ContentControl
{
    private readonly FoldPanel _listPanel, _termsPanel, _readinessPanel, _duplicatesPanel, _translationPanel, _detailsPanel;

    /// <summary>The check panels (#91, #93): one of them on show at a time, beside the terms.</summary>
    private readonly FoldPanel[] _checkPanels;

    /// <summary>Upload to Trados Cloud from a termbase's menu; set by the main window (#17).</summary>
    public Action<OpenTermbase>? UploadToCloud { get; set; }

    /// <summary>The other MCP servers' hub (#22), for the translation check (#63); the main window gives it.</summary>
    public Func<Ai.Mcp.McpHub>? McpHub { get; set; }

    public TermbasesWorkspace(OpenTermbases termbases, AppSettings settings, Action<string> status)
    {
        Focusable = false;
        Selection = new TermbaseSelection(termbases, settings);
        Actions = new TermbaseActions(termbases, status, () => UiKit.OwnerOf(this));
        Terms = new TermsPanel(termbases, Selection, settings, status);
        // An entry's change history (#20).
        Terms.ShowHistory = (t, id) => History(t, id);
        // Upload to Trados Cloud (#17) goes through the Cloud workspace, which the main window gives.
        var tools = new TermbaseTools(EditDefinition, FindDuplicates, t => Actions.Compact(t), t => UploadToCloud?.Invoke(t), Import, Export, UpdateFromFile, CheckReadiness, CheckTranslation, Glossary, t => History(t));
        Details = new TermbaseDetailsPanel(termbases, Selection, Actions, tools);
        _settings = settings;
        _status = status;

        var open = UiKit.IconButton("Open", Strings.Tb_Open, async (_, _) => await Actions.BrowseAndOpen());
        var create = Shortcuts.Show(UiKit.IconButton("Plus", Strings.Def_NewTip, (_, _) => NewTermbase()), "Termbases.NewTermbase", Strings.Def_NewTip);
        var headerTools = new StackPanel { Orientation = Orientation.Horizontal, Children = { create, open } };
        List = new TermbaseListPanel(termbases, Selection, Actions, ShowDetails, FocusTerms, tools);

        _listPanel = new FoldPanel { Key = "List", Title = Strings.Ws_Termbases, Icon = "Termbase", Side = FoldSide.Start, Size = new GridLength(300), MinSize = 240, CanRemove = true, HeaderTools = headerTools, Body = List };
        _termsPanel = new FoldPanel { Key = "Terms", Title = Strings.Pn_Terms, Icon = "Browse", Side = FoldSide.Start, MinSize = TermsPanel.LeastWidth, CanRemove = true, Body = Terms };
        _detailsPanel = new FoldPanel { Key = "Details", Title = Strings.Pn_Details, Icon = "Info", Side = FoldSide.End, Size = new GridLength(360), MinSize = 280, CanRemove = true, Body = Details };
        // The checks (#91, #93): Ready for AI translation, Duplicates and Translation check, beside the terms while
        // their findings are worked through.  They start removed, and one is on show at a time.
        void ShowEntry(OpenTermbase t, int id) { Bring(_termsPanel); Terms.ShowEntry(t, id); }
        Readiness = new ReadinessPanel(ShowEntry, Terms.OpenBatchFor, EditDefinition, settings);
        _readinessPanel = new FoldPanel { Key = "Readiness", Title = Strings.Rdy_Heading, Icon = "Check", Side = FoldSide.End, Size = new GridLength(440), MinSize = 340, CanRemove = true, Transient = true, Body = Readiness };
        Duplicates = new DuplicatesPanel(ShowEntry, Terms.OfferUndo, settings);
        _duplicatesPanel = new FoldPanel { Key = "Duplicates", Title = Strings.Dup_Heading, Icon = "Copy", Side = FoldSide.End, Size = new GridLength(440), MinSize = 340, CanRemove = true, Transient = true, Body = Duplicates };
        Translation = new TranslationCheckPanel(() => McpHub?.Invoke(), ShowEntry, settings);
        _translationPanel = new FoldPanel { Key = "TranslationCheck", Title = Strings.Tc_Heading, Icon = "Language", Side = FoldSide.End, Size = new GridLength(440), MinSize = 340, CanRemove = true, Transient = true, Body = Translation };
        _checkPanels = [_readinessPanel, _duplicatesPanel, _translationPanel];

        Layout = new FoldLayout(settings, "Termbases") { Margin = new Thickness(12) };
        Layout.SetPanels(_listPanel, _termsPanel, _readinessPanel, _duplicatesPanel, _translationPanel, _detailsPanel);
        // Removed, a check panel lets its termbase go; a termbase closed removes the check panel on it.
        Layout.ShownChanged += () =>
        {
            if (!Layout.IsShown(_readinessPanel)) Readiness.Clear();
            if (!Layout.IsShown(_duplicatesPanel)) Duplicates.Clear();
            if (!Layout.IsShown(_translationPanel)) Translation.Clear();
        };
        termbases.Items.CollectionChanged += (_, _) =>
        {
            foreach (var (panel, checkedTb) in new[] { (_readinessPanel, Readiness.Termbase), (_duplicatesPanel, Duplicates.Termbase), (_translationPanel, Translation.Termbase) })
                if (checkedTb is not null && !termbases.Items.Contains(checkedTb)) Layout.SetShown(panel, false, focus: false);
        };
        // While an entry is being edited, its termbase stays the one chosen.
        Terms.EditingChanged += editing => List.IsEnabled = !editing;
        Content = Layout;

        // The workspace's shortcuts, from the table (TDD 4.4), after the focused control has had the key.
        KeyDown += (_, e) => Shortcuts.Run(e,
        [
            ("Termbases.Search", () => { Bring(_termsPanel); Then(() => Terms.FocusSearch()); }),
            ("Termbases.Back", Terms.Back),
            ("Termbases.Forward", Terms.Forward),
            ("Termbases.New", () => { Bring(_termsPanel); Then(() => Terms.New()); }),
            ("Termbases.Edit", () => { Bring(_termsPanel); Then(() => Terms.Edit()); }),
            ("Termbases.ToggleList", () => { Bring(_termsPanel); Then(() => Terms.ToggleList()); }),
            ("Termbases.Open", async () => await Actions.BrowseAndOpen()),
            ("Termbases.NewTermbase", NewTermbase),
            ("Termbases.ViewTerms", () => { Bring(_termsPanel); Terms.SetView(EntryViewKind.TermsOnly); }),
            ("Termbases.ViewTermFields", () => { Bring(_termsPanel); Terms.SetView(EntryViewKind.TermFields); }),
            ("Termbases.ViewFull", () => { Bring(_termsPanel); Terms.SetView(EntryViewKind.Full); }),
            ("Termbases.History", () => { Bring(_termsPanel); Terms.ToggleHistory(); }),
            ("Termbases.Batch", () => { Bring(_termsPanel); Then(() => Terms.Batch()); }),
        ]);
    }

    public TermbaseSelection Selection { get; }
    public TermbaseActions Actions { get; }
    public TermbaseListPanel List { get; }
    public TermsPanel Terms { get; }
    public TermbaseDetailsPanel Details { get; }
    public ReadinessPanel Readiness { get; }
    public DuplicatesPanel Duplicates { get; }
    public TranslationCheckPanel Translation { get; }
    public FoldLayout Layout { get; }

    /// <summary>Brings a check panel; the other check panels are removed, so one is on show at a time (#93).</summary>
    private void BringCheck(FoldPanel panel)
    {
        foreach (var other in _checkPanels.Where(p => p != panel)) Layout.SetShown(other, false, focus: false);
        Bring(panel);
    }

    /// <summary>
    /// Puts a panel on show and open, back if it was removed and unfolded if it was folded; the caller puts the focus
    /// where it belongs.
    /// </summary>
    private void Bring(FoldPanel panel)
    {
        Layout.SetShown(panel, true, focus: false);
        if (panel.IsFolded) panel.SetFolded(false, byPerson: true);
    }

    /// <summary>
    /// Runs a shortcut's own step after any unfolding Bring did, which moves the focus into the panel first: the
    /// step (the search box, the editor) then has the last word.
    /// </summary>
    private void Then(Action step) => Dispatcher.BeginInvoke(step, System.Windows.Threading.DispatcherPriority.Input);

    /// <summary>Enter or a double-click on a termbase: on to its terms.</summary>
    private void FocusTerms()
    {
        Bring(_termsPanel);
        Dispatcher.BeginInvoke(Terms.FocusInside, System.Windows.Threading.DispatcherPriority.Input);
    }

    /// <summary>Menu › Panels: shows a panel (open, with the focus in it) or removes it.</summary>
    public void SetPanelShown(FoldPanel panel, bool shown)
    {
        if (!shown)
        {
            Layout.SetShown(panel, false);
            return;
        }
        if (_checkPanels.Contains(panel)) BringCheck(panel);
        else Bring(panel);
        Then(panel.FocusInside);
        // A check brought back from the menu works on the termbase chosen.
        if (Selection.Current is not { } t) return;
        if (panel == _readinessPanel && Readiness.Termbase is null) _ = Readiness.Start(t);
        else if (panel == _duplicatesPanel && Duplicates.Termbase is null && !t.Termbase.ReadOnly) _ = Duplicates.Start(t);
        else if (panel == _translationPanel && Translation.Termbase is null && McpHub is not null) Translation.Start(t);
    }

    /// <summary>New termbase (TDD 9.2): the definition window; the new termbase opens and is chosen.</summary>
    public void NewTermbase() => Actions.NewTermbase();

    /// <summary>
    /// Termbase definition for an open termbase.  Not while an entry is being edited: the editor works from the
    /// definition as it is.
    /// </summary>
    public void EditDefinition(OpenTermbase t)
    {
        if (Terms.IsEditing)
        {
            MessageDialog.Show(Window.GetWindow(this), Strings.Def_FinishEditing, Strings.App_Name, MessageBoxButton.OK, MessageBoxImage.Information, MessageBoxResult.OK);
            return;
        }
        Actions.EditDefinition(t);
    }

    private readonly AppSettings _settings;
    private readonly Action<string> _status;

    /// <summary>
    /// Find duplicates (#52, #93): the Duplicates panel on a termbase, beside the Terms panel; a group shows its entries
    /// in the Terms panel, and deleting or merging offers Undo in the status bar.
    /// </summary>
    public void FindDuplicates(OpenTermbase t)
    {
        if (t.Termbase.ReadOnly) return;
        _ = StartDuplicates(t);
    }

    /// <summary>Brings the Duplicates panel and finds the termbase's duplicates; done when the search is.</summary>
    internal Task StartDuplicates(OpenTermbase t)
    {
        BringCheck(_duplicatesPanel);
        return Duplicates.Start(t);
    }

    /// <summary>
    /// Ready for AI translation (#62, #91): the check on a termbase in its panel beside the Terms panel; a finding shows
    /// its entry in the Terms panel, and Change these entries… opens the Batch window on them.
    /// </summary>
    public void CheckReadiness(OpenTermbase t) => _ = StartReadiness(t);

    /// <summary>Brings the Ready for AI translation panel and checks the termbase; done when the check is.</summary>
    internal Task StartReadiness(OpenTermbase t)
    {
        BringCheck(_readinessPanel);
        return Readiness.Start(t);
    }

    /// <summary>
    /// Translation check (#63, #93): the Translation check panel on a termbase, beside the Terms panel; a result shows its
    /// entry in the Terms panel.
    /// </summary>
    public void CheckTranslation(OpenTermbase t)
    {
        if (McpHub is null) return;
        BringCheck(_translationPanel);
        Translation.Start(t);
    }

    /// <summary>
    /// Change history (#20): the History window for a termbase's changes, or one entry's, beside the main window; Open entry
    /// shows the entry in the Terms panel, and a restore shows it as it now is.
    /// </summary>
    public void History(OpenTermbase t, int? entryId = null) => HistoryWindowFor(t, entryId).Show();

    internal HistoryWindow HistoryWindowFor(OpenTermbase t, int? entryId = null) =>
        new(t, entryId, _settings,
            id => { Bring(_termsPanel); Terms.ShowEntry(t, id); },
            () => Terms.AfterAssistantChange())
        { Owner = UiKit.OwnerOf(this) };

    /// <summary>Glossary document (#18): the Glossary document window for a termbase, beside the main window.</summary>
    public void Glossary(OpenTermbase t) => GlossaryWindowFor(t).Show();

    internal GlossaryWindow GlossaryWindowFor(OpenTermbase t) =>
        new(t, _settings, _settings.BrowseSource, _settings.BrowseTarget) { Owner = UiKit.OwnerOf(this) };

    /// <summary>
    /// Import (#81): the Import window for a termbase, beside the main window; importing offers Undo in the status bar.
    /// Not while an entry is being edited.
    /// </summary>
    public void Import(OpenTermbase t)
    {
        if (t.Termbase.ReadOnly) return;
        if (Terms.IsEditing)
        {
            MessageDialog.Show(Window.GetWindow(this), Strings.Def_FinishEditing, Strings.App_Name, MessageBoxButton.OK, MessageBoxImage.Information, MessageBoxResult.OK);
            return;
        }
        ImportWindowFor(t).Show();
    }

    internal ImportWindow ImportWindowFor(OpenTermbase t, string? file = null) =>
        new(t, _settings, (undo, text) => Terms.OfferUndo(t, undo, text), file) { Owner = UiKit.OwnerOf(this) };

    /// <summary>
    /// Update from file (#15): the window that compares a changed file with a termbase and writes the changes accepted;
    /// updating offers Undo in the status bar.  Not while an entry is being edited.
    /// </summary>
    public void UpdateFromFile(OpenTermbase t)
    {
        if (t.Termbase.ReadOnly) return;
        if (Terms.IsEditing)
        {
            MessageDialog.Show(Window.GetWindow(this), Strings.Def_FinishEditing, Strings.App_Name, MessageBoxButton.OK, MessageBoxImage.Information, MessageBoxResult.OK);
            return;
        }
        UpdateWindowFor(t).Show();
    }

    internal UpdateWindow UpdateWindowFor(OpenTermbase t, string? file = null) =>
        new(t, _settings, (undo, text) => Terms.OfferUndo(t, undo, text), file) { Owner = UiKit.OwnerOf(this) };

    /// <summary>Export (#81): the Export window for a termbase; a filter's Source and Target are the Terms panel's.</summary>
    public void Export(OpenTermbase t) => ExportWindowFor(t).Show();

    internal ExportWindow ExportWindowFor(OpenTermbase t) =>
        new(t, _status, _settings.BrowseSource, _settings.BrowseTarget, _settings) { Owner = UiKit.OwnerOf(this) };

    /// <summary>A termbase row's "Show termbase details": the Termbase details panel on show and open.</summary>
    public void ShowDetails() => Bring(_detailsPanel);
}
