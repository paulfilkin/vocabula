using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using Vocabula.Ai.Extraction;
using Vocabula.Resources;
using Vocabula.Terminology.Extraction;
using Vocabula.Terminology.Storage;

namespace Vocabula.Ui.Views;

/// <summary>
/// A candidate as a row of the list: the texts each column shows, and the boxes for editing the term and translation
/// in place.
/// </summary>
public sealed class CandidateRowView(CandidateRow row, FlowDirection termFlow, FlowDirection targetFlow) : INotifyPropertyChanged
{
    public CandidateRow Row { get; } = row;

    /// <summary>The term's and translation's directions, by their languages, and where they sit in a mirrored row.</summary>
    public FlowDirection TermFlow { get; } = termFlow;
    public FlowDirection TargetFlow { get; } = targetFlow;
    public TextAlignment TermAlignment => TermFlow == LanguageManager.Direction ? TextAlignment.Left : TextAlignment.Right;
    public TextAlignment TargetAlignment => TargetFlow == LanguageManager.Direction ? TextAlignment.Left : TextAlignment.Right;

    public string State => Row.State switch
    {
        ReviewState.Accepted => Strings.Ex_StateAccepted,
        ReviewState.Rejected => Strings.Ex_StateRejected,
        ReviewState.Added => Strings.Ex_StateAdded,
        _ => "",
    };

    public string Term => Row.Term;
    public string Target => Row.Target ?? "";
    public string Frequency => Row.Candidate.Frequency.ToString("N0", CultureInfo.CurrentCulture);
    public string Documents => Row.Candidate.Documents.ToString("N0", CultureInfo.CurrentCulture);
    public string Score => Row.Candidate.CValue.ToString("N1", CultureInfo.CurrentCulture);

    public string FoundBy => Row.Candidate.Methods switch
    {
        CandidateMethods.Model => Strings.Ex_FoundModel,
        CandidateMethods.Statistics => Strings.Ex_FoundStatistics,
        _ => Strings.Ex_FoundBoth,
    };

    /// <summary>In the termbase, translated in more than one way, translated differently from the termbase.</summary>
    public string Notes => string.Join(" · ", new[]
    {
        Row.Candidate.Known is not null && Row.Pairing?.DifferentFromTermbase != true ? Strings.Ex_FlagKnown : null,
        Row.Pairing?.DifferentFromTermbase == true ? Strings.Ex_FlagDifferent : null,
        Row.Pairing?.DifferentTranslations == true ? Strings.Ex_FlagVariants : null,
    }.OfType<string>());

    private bool _editing;

    public bool IsEditing
    {
        get => _editing;
        set
        {
            _editing = value;
            if (value)
            {
                EditTerm = Row.Term;
                EditTarget = Row.Target ?? "";
            }
            Changed();
        }
    }

    public string EditTerm { get; set; } = "";
    public string EditTarget { get; set; } = "";
    public Visibility TextShown => _editing ? Visibility.Collapsed : Visibility.Visible;
    public Visibility EditorShown => _editing ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>What a screen reader says for the row: the term, its translation and where it stands.</summary>
    public override string ToString() => string.Join(", ", new[] { Term, Target, State, Notes }.Where(s => s.Length > 0));

    public event PropertyChangedEventHandler? PropertyChanged;

    public void Changed() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
}

/// <summary>
/// The Extract workspace's Candidates panel (#16): the candidates of the last run, filtered by text and by where they
/// stand in review, sorted by any column; Accept, Reject, Edit in place, Merge, ask the model for translations and base
/// forms or for draft definitions, and Add accepted to termbase.
/// </summary>
public sealed class ExtractCandidatesPanel : ContentControl
{
    /// <summary>
    /// The columns' widths, the same for the headings and each row: review, term, translation, occurrences, documents,
    /// score, found by, notes.  The translation has none in a single-language run.
    /// </summary>
    private static string[] Widths(bool bilingual) => ["64", "2*", bilingual ? "2*" : "0", "52", "52", "52", "70", "1.2*"];

    private readonly Grid _header = new() { Margin = new Thickness(8, 0, 8, 2) };
    private bool? _bilingual;

    private readonly ExtractWorkspace _workspace;
    private readonly Action<OpenTermbase, BatchUndo, string> _offerUndo;
    private readonly ListBox _list = new();
    private readonly TextBox _filter = new();
    private readonly ComboBox _view = new();
    private readonly CheckBox _showKnown = new() { Content = Strings.Ex_ShowKnown, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
    private readonly TextBlock _info = UiKit.Text("", "Caption");
    private readonly List<Button> _commands = [];
    private string _sort = "Score";
    private bool _descending = true;

    public ExtractCandidatesPanel(ExtractWorkspace workspace, Action<OpenTermbase, BatchUndo, string> offerUndo)
    {
        _workspace = workspace;
        _offerUndo = offerUndo;
        Focusable = false;
        var root = new DockPanel { Margin = new Thickness(12, 10, 12, 12) };

        // The commands, with their shortcuts from the table (TDD 4.4).
        var toolbar = new WrapPanel();
        Button Command(string text, string icon, string id, string tip, Action click)
        {
            var b = Shortcuts.Show(UiKit.Button("GhostButton", text, (_, _) => click(), icon: icon), id, tip);
            b.Margin = new Thickness(0, 0, 4, 4);
            _commands.Add(b);
            toolbar.Children.Add(b);
            return b;
        }
        Command(Strings.Ex_Accept, "Check", "Extract.Accept", Strings.Ex_AcceptTip, () => SetState(ReviewState.Accepted));
        Command(Strings.Ex_Reject, "Close", "Extract.Reject", Strings.Ex_RejectTip, () => SetState(ReviewState.Rejected));
        Command(Strings.Ex_RejectStop, "Close", "Extract.RejectStop", Strings.Ex_RejectStopTip, RejectAsStopWords);
        Command(Strings.Ex_Edit, "Edit", "Extract.Edit", Strings.Ex_EditTip, Edit);
        Command(Strings.Ex_Merge, "Link", "Extract.Merge", Strings.Ex_MergeTip, Merge);
        Command(Strings.Ex_AskModel, "Assistant", "Extract.AskModel", Strings.Ex_AskModelTip, async () => await AskModel(definitions: false));
        Command(Strings.Ex_Definitions, "Assistant", "Extract.Definitions", Strings.Ex_DefinitionsTip, async () => await AskModel(definitions: true));
        Command(Strings.Ex_AddAccepted, "Plus", "Extract.Add", Strings.Ex_AddAcceptedTip, AddAccepted);
        // Translation memory matches for candidates without a translation (#64).
        var memory = UiKit.Button("GhostButton", Strings.Exm_Menu, async (_, _) => await LookUpMemory(), icon: "Language", tooltip: Strings.Exm_MenuTip);
        memory.Margin = new Thickness(0, 0, 4, 4);
        _commands.Add(memory);
        toolbar.Children.Add(memory);
        var stopWords = UiKit.Button("GhostButton", Strings.Ex_StopWordsEdit, (_, _) => workspace.EditStopWords(), icon: "Options");
        stopWords.Margin = new Thickness(0, 0, 4, 4);
        stopWords.ToolTip = Strings.Ex_StopWordsTip;
        _commands.Add(stopWords);
        toolbar.Children.Add(stopWords);
        DockPanel.SetDock(toolbar, Dock.Top);
        root.Children.Add(toolbar);

        // The filter and the view.
        var filterRow = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };
        foreach (var (label, tag) in new[] { (Strings.Ex_ViewAll, "all"), (Strings.Ex_ViewNone, "none"), (Strings.Ex_ViewAccepted, "accepted"), (Strings.Ex_ViewRejected, "rejected") })
            _view.Items.Add(new ComboBoxItem { Content = label, Tag = tag });
        _view.SelectedIndex = 0;
        _view.Margin = new Thickness(8, 0, 0, 0);
        AutomationProperties.SetName(_view, Strings.Ex_View);
        _view.SelectionChanged += (_, _) => Rebuild();
        _showKnown.Click += (_, _) => Rebuild();
        DockPanel.SetDock(_showKnown, Dock.Right);
        DockPanel.SetDock(_view, Dock.Right);
        filterRow.Children.Add(_showKnown);
        filterRow.Children.Add(_view);
        AutomationProperties.SetName(_filter, Strings.Ex_Filter);
        _filter.ToolTip = Strings.Ex_Filter;
        _filter.TextChanged += (_, _) => Rebuild();
        filterRow.Children.Add(_filter);
        DockPanel.SetDock(filterRow, Dock.Top);
        root.Children.Add(filterRow);

        _info.Margin = new Thickness(4, 8, 0, 4);
        DockPanel.SetDock(_info, Dock.Top);
        root.Children.Add(_info);

        // The column headings: each sorts the list, again for the other way (ApplyColumns).
        DockPanel.SetDock(_header, Dock.Top);
        root.Children.Add(_header);

        _list.Style = UiKit.Res<Style>("PlainList");
        VirtualizingPanel.SetVirtualizationMode(_list, VirtualizationMode.Recycling);
        _list.SelectionMode = SelectionMode.Extended;
        AutomationProperties.SetName(_list, Strings.Ex_Candidates);
        _list.SelectionChanged += (_, _) => _workspace.ShowCandidate(Current);
        // Enter keeps an edit and Esc leaves it, as in a search box: the boxes' own keys, not commands.
        _list.PreviewKeyDown += (_, e) =>
        {
            if (e.OriginalSource is not TextBox || EditingRow() is not { } editing) return;
            if (e.Key == Key.Enter) { Commit(editing); e.Handled = true; }
            else if (e.Key == Key.Escape) { editing.IsEditing = false; _list.Focus(); e.Handled = true; }
        };
        root.Children.Add(_list);
        Content = root;

        workspace.BusyChanged += () => { foreach (var b in _commands) b.IsEnabled = !workspace.IsBusy; };
        Rebuild();
    }

    /// <summary>The headings and the rows' template for a bilingual or single-language run, when that changes.</summary>
    private void ApplyColumns(bool bilingual)
    {
        if (_bilingual == bilingual) return;
        _bilingual = bilingual;
        var widths = Widths(bilingual);
        var converter = new GridLengthConverter();
        _header.Children.Clear();
        _header.ColumnDefinitions.Clear();
        foreach (var w in widths) _header.ColumnDefinitions.Add(new ColumnDefinition { Width = (GridLength)converter.ConvertFromInvariantString(w)! });
        void Heading(int column, string text, string key)
        {
            // A heading too long for its column is cut short; its tooltip says it whole.
            var b = UiKit.Button("GhostButton", "", (_, _) => SortBy(key));
            b.Content = new TextBlock { Text = text, TextTrimming = TextTrimming.CharacterEllipsis };
            b.Padding = new Thickness(2, 2, 2, 2);
            b.HorizontalAlignment = HorizontalAlignment.Stretch;
            b.HorizontalContentAlignment = HorizontalAlignment.Left;
            b.ToolTip = string.Format(Strings.Ex_SortBy, text);
            AutomationProperties.SetName(b, string.Format(Strings.Ex_SortBy, text));
            Grid.SetColumn(b, column);
            _header.Children.Add(b);
        }
        Heading(0, Strings.Ex_ColState, "State");
        Heading(1, Strings.Ex_ColTerm, "Term");
        if (bilingual) Heading(2, Strings.Ex_ColTarget, "Target");
        Heading(3, Strings.Ex_ColFrequency, "Frequency");
        Heading(4, Strings.Ex_ColDocuments, "Documents");
        Heading(5, Strings.Ex_ColScore, "Score");
        Heading(6, Strings.Ex_ColFoundBy, "FoundBy");
        Heading(7, Strings.Ex_ColNotes, "Notes");
        _list.ItemTemplate = (DataTemplate)XamlReader.Parse(ItemTemplate(widths));
    }

    private static string ItemTemplate(string[] w) => $$"""
        <DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
            <Grid>
                <Grid.ColumnDefinitions>
                    <ColumnDefinition Width="{{w[0]}}" />
                    <ColumnDefinition Width="{{w[1]}}" />
                    <ColumnDefinition Width="{{w[2]}}" />
                    <ColumnDefinition Width="{{w[3]}}" />
                    <ColumnDefinition Width="{{w[4]}}" />
                    <ColumnDefinition Width="{{w[5]}}" />
                    <ColumnDefinition Width="{{w[6]}}" />
                    <ColumnDefinition Width="{{w[7]}}" />
                </Grid.ColumnDefinitions>
                <TextBlock Grid.Column="0" Text="{Binding State}" Foreground="{DynamicResource Muted}" TextTrimming="CharacterEllipsis" Margin="0,0,6,0" />
                <TextBlock Grid.Column="1" Text="{Binding Term}" TextTrimming="CharacterEllipsis" Margin="0,0,8,0" Visibility="{Binding TextShown}" FlowDirection="{Binding TermFlow}" TextAlignment="{Binding TermAlignment}" />
                <TextBox Grid.Column="1" Text="{Binding EditTerm, UpdateSourceTrigger=PropertyChanged}" Margin="0,0,8,0" Visibility="{Binding EditorShown}" Tag="term" FlowDirection="{Binding TermFlow}" />
                <TextBlock Grid.Column="2" Text="{Binding Target}" TextTrimming="CharacterEllipsis" Margin="0,0,8,0" Visibility="{Binding TextShown}" FlowDirection="{Binding TargetFlow}" TextAlignment="{Binding TargetAlignment}" />
                <TextBox Grid.Column="2" Text="{Binding EditTarget, UpdateSourceTrigger=PropertyChanged}" Margin="0,0,8,0" Visibility="{Binding EditorShown}" FlowDirection="{Binding TargetFlow}" />
                <TextBlock Grid.Column="3" Text="{Binding Frequency}" Foreground="{DynamicResource Muted}" />
                <TextBlock Grid.Column="4" Text="{Binding Documents}" Foreground="{DynamicResource Muted}" />
                <TextBlock Grid.Column="5" Text="{Binding Score}" Foreground="{DynamicResource Muted}" />
                <TextBlock Grid.Column="6" Text="{Binding FoundBy}" Foreground="{DynamicResource Muted}" TextTrimming="CharacterEllipsis" />
                <TextBlock Grid.Column="7" Text="{Binding Notes}" ToolTip="{Binding Notes}" Foreground="{DynamicResource Muted}" TextTrimming="CharacterEllipsis" FontSize="12" />
            </Grid>
        </DataTemplate>
        """;

    private ExtractionSession Session => _workspace.Session;

    /// <summary>The candidate the context shows: the one with the keyboard, or the first chosen.</summary>
    public CandidateRow? Current => (_list.SelectedItem as CandidateRowView)?.Row;

    private List<CandidateRowView> Chosen() => _list.SelectedItems.OfType<CandidateRowView>().ToList();

    public void FocusFilter() => Dispatcher.BeginInvoke(() => _filter.Focus(), System.Windows.Threading.DispatcherPriority.Input);

    // ---- The list ----

    private void SortBy(string key)
    {
        _descending = key == _sort ? !_descending : key is "Frequency" or "Documents" or "Score";
        _sort = key;
        Rebuild();
    }

    /// <summary>The list drawn again from the session: filtered, sorted, keeping the choice where it can.</summary>
    public void Rebuild()
    {
        ApplyColumns(Session.Rows.Any(r => r.Pairing is not null));
        var chosen = Chosen().Select(v => v.Row).ToHashSet();
        var filter = _filter.Text.Trim();
        var view = (_view.SelectedItem as ComboBoxItem)?.Tag as string ?? "all";
        var termFlow = LanguageManager.DirectionOf(Session.SourceLanguage ?? "");
        var targetFlow = LanguageManager.DirectionOf(Session.TargetLanguage ?? "");
        var rows = Session.Rows.Where(r =>
                (filter.Length == 0 || r.Term.Contains(filter, StringComparison.CurrentCultureIgnoreCase) || (r.Target ?? "").Contains(filter, StringComparison.CurrentCultureIgnoreCase))
                && (_showKnown.IsChecked == true || !r.KnownOnly)
                && view switch
                {
                    "none" => r.State == ReviewState.None,
                    "accepted" => r.State is ReviewState.Accepted or ReviewState.Added,
                    "rejected" => r.State == ReviewState.Rejected,
                    _ => true,
                })
            .Select(r => new CandidateRowView(r, termFlow, targetFlow)).ToList();
        IEnumerable<CandidateRowView> sorted = _sort switch
        {
            "State" => Order(rows, v => v.Row.State),
            "Term" => Order(rows, v => v.Term, StringComparer.CurrentCultureIgnoreCase),
            "Target" => Order(rows, v => v.Target, StringComparer.CurrentCultureIgnoreCase),
            "Frequency" => Order(rows, v => v.Row.Candidate.Frequency),
            "Documents" => Order(rows, v => v.Row.Candidate.Documents),
            "FoundBy" => Order(rows, v => v.Row.Candidate.Methods),
            "Notes" => Order(rows, v => v.Notes, StringComparer.CurrentCultureIgnoreCase),
            _ => Order(rows, v => v.Row.Candidate.CValue),
        };
        var list = sorted.ToList();
        _list.ItemsSource = list;
        foreach (var v in list.Where(v => chosen.Contains(v.Row))) _list.SelectedItems.Add(v);
        _info.Text = Session.Rows.Count == 0
            ? Strings.Ex_NoRun
            : string.Format(CultureInfo.CurrentCulture, Strings.Ex_Count, list.Count, Session.Rows.Count, Session.Rows.Count(r => r.State == ReviewState.Accepted));
    }

    private IEnumerable<CandidateRowView> Order<T>(List<CandidateRowView> rows, Func<CandidateRowView, T> key, IComparer<T>? comparer = null) =>
        _descending ? rows.OrderByDescending(key, comparer) : rows.OrderBy(key, comparer);

    /// <summary>--extract-select: the first candidate with this term, chosen and in view.</summary>
    public void Select(string term)
    {
        var view = _list.Items.OfType<CandidateRowView>().FirstOrDefault(v => string.Equals(v.Term, term, StringComparison.CurrentCultureIgnoreCase));
        if (view is null) return;
        _list.SelectedItem = view;
        _list.ScrollIntoView(view);
    }

    // ---- Review ----

    /// <summary>Accept or Reject the chosen candidates; again on an accepted one takes the state away.  Added ones stay.</summary>
    public void SetState(ReviewState state)
    {
        var chosen = Chosen();
        if (chosen.Count == 0) return;
        var all = chosen.All(v => v.Row.State == state);
        foreach (var v in chosen.Where(v => v.Row.State != ReviewState.Added))
        {
            v.Row.State = all ? ReviewState.None : state;
            v.Changed();
        }
        // On to the next candidate, as when going through a list.
        if (chosen.Count == 1 && _list.SelectedIndex is var at and >= 0 && at + 1 < _list.Items.Count)
        {
            _list.SelectedIndex = at + 1;
            _list.ScrollIntoView(_list.SelectedItem);
            (_list.ItemContainerGenerator.ContainerFromIndex(at + 1) as ListBoxItem)?.Focus();
        }
        RefreshCount();
    }

    /// <summary>
    /// Reject as stop words (#47): the chosen candidates are rejected and their words become stop words of the source
    /// language; the candidates not yet reviewed that start or end with one leave the list.
    /// </summary>
    public void RejectAsStopWords()
    {
        if (_workspace.IsBusy) return;
        var rows = Chosen().Select(v => v.Row).Where(r => r.State != ReviewState.Added).ToList();
        if (rows.Count == 0) return;
        var words = rows.SelectMany(r => Terminology.Extraction.StopWords.WordsOf(r.Candidate.Text, Session.SourceCulture)).Distinct().ToList();
        var gone = Session.RejectAsStopWords(rows);
        _workspace.Settings.Save();
        _workspace.Refresh();
        _workspace.Sources.ShowStopWords();
        _workspace.SetStatus(string.Format(CultureInfo.CurrentCulture, Strings.Ex_RejectStopDone,
            LanguageManager.Data(string.Join(", ", words)), gone));
    }

    private void RefreshCount()
    {
        _workspace.Changed();
        _info.Text = string.Format(CultureInfo.CurrentCulture, Strings.Ex_Count, _list.Items.Count, Session.Rows.Count, Session.Rows.Count(r => r.State == ReviewState.Accepted));
    }

    private CandidateRowView? EditingRow() => _list.Items.OfType<CandidateRowView>().FirstOrDefault(v => v.IsEditing);

    /// <summary>Edit: the chosen candidate's term and translation become boxes in its row.</summary>
    public void Edit()
    {
        if (_list.SelectedItem is not CandidateRowView view) return;
        if (EditingRow() is { } other && other != view) Commit(other);
        view.IsEditing = true;
        Dispatcher.BeginInvoke(() =>
        {
            if (_list.ItemContainerGenerator.ContainerFromItem(view) is ListBoxItem item && Find<TextBox>(item, t => (string?)t.Tag == "term") is { } box)
            {
                box.Focus();
                box.SelectAll();
            }
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void Commit(CandidateRowView view)
    {
        var term = Terminology.Extraction.SourceFiles.Clean(view.EditTerm);
        var target = Terminology.Extraction.SourceFiles.Clean(view.EditTarget);
        if (term.Length > 0) view.Row.EditedTerm = term == view.Row.Candidate.Entry ? null : term;
        view.Row.EditedTarget = target == (view.Row.Pairing?.Preferred?.Entry ?? "") ? null : target;
        view.IsEditing = false;
        _workspace.ShowCandidate(view.Row);
        if (_list.ItemContainerGenerator.ContainerFromItem(view) is ListBoxItem item) item.Focus();
    }

    private static T? Find<T>(DependencyObject parent, Func<T, bool> match) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T t && match(t)) return t;
            if (Find(child, match) is { } found) return found;
        }
        return null;
    }

    /// <summary>Merge: the chosen candidates become one, the first, with the others' terms as its synonyms.</summary>
    public void Merge()
    {
        var chosen = Chosen();
        if (chosen.Count < 2)
        {
            Tell(Strings.Ex_MergeNeedsTwo);
            return;
        }
        // The first in the list's order is kept.
        var ordered = chosen.OrderBy(v => _list.Items.IndexOf(v)).Select(v => v.Row).ToList();
        var kept = Session.Merge(ordered);
        Rebuild();
        if (kept is not null) Select(kept.Term);
        _workspace.SetStatus(string.Format(CultureInfo.CurrentCulture, Strings.Ex_Merged, ordered.Count, LanguageManager.Data(kept?.Term ?? "")));
    }

    private void Tell(string text) =>
        MessageDialog.Show(Window.GetWindow(this), text, Strings.Ws_Extract, MessageBoxButton.OK, MessageBoxImage.Information, MessageBoxResult.OK);

    /// <summary>
    /// Ask the model about the chosen candidates: translations (in a bilingual run) and base forms, or draft definitions.
    /// The estimate is shown first, and the cost as it goes.
    /// </summary>
    public async Task AskModel(bool definitions)
    {
        var rows = Chosen().Select(v => v.Row).ToList();
        if (rows.Count == 0)
        {
            Tell(Strings.Ex_SelectFirst);
            return;
        }
        if (!Session.ModelReady)
        {
            Tell(Strings.Ex_NoModel);
            return;
        }
        var estimates = Session.EstimateFor(rows, definitions);
        var question = string.Format(CultureInfo.CurrentCulture, Strings.Ex_AskConfirm, _workspace.EstimateText(estimates));
        if (MessageDialog.Show(Window.GetWindow(this), question, Strings.Ws_Extract, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.Yes) != MessageBoxResult.Yes)
            return;
        var done = await _workspace.Busy(estimates, async (progress, cancel) =>
        {
            var reports = definitions ? [await Session.DraftDefinitionsAsync(rows, progress, cancel)] : await Session.AskAboutAsync(rows, progress, cancel);
            _workspace.SetStatus(string.Join("  ", reports.Select(ExtractionTexts.Report)));
        });
        _workspace.Refresh();
    }

    /// <summary>The rows a lookup is for: those chosen, otherwise every row without a translation that isn't rejected.</summary>
    private List<CandidateRow> MemoryRows()
    {
        var chosen = Chosen().Select(v => v.Row).ToList();
        return chosen.Count > 0 ? chosen : Session.Rows.Where(r => r.Target is null && r.State != ReviewState.Rejected).ToList();
    }

    /// <summary>The lookup window for the rows, or null (with the reason told) when there is no target or nothing to look up.</summary>
    internal ExtractMemoryWindow? MemoryWindow()
    {
        if (Session.TargetLanguage is null)
        {
            Tell(Strings.Exm_NoTarget);
            return null;
        }
        var rows = MemoryRows();
        if (rows.Count == 0)
        {
            Tell(Strings.Exm_NoRows);
            return null;
        }
        return _workspace.McpHub?.Invoke() is { } hub ? new ExtractMemoryWindow(Session, hub, rows) { Owner = UiKit.OwnerOf(this) } : null;
    }

    /// <summary>
    /// Look up in a translation memory (#64): the window sends the rows' segments, and the matches accepted are added
    /// to the extraction and paired, with the AI model's step when chosen; the status bar says what it gave.
    /// </summary>
    public async Task LookUpMemory()
    {
        if (_workspace.IsBusy || MemoryWindow() is not { } window) return;
        if (window.ShowDialog() != true || window.Outcome is not { } outcome || window.Sent is not { } sent) return;
        var rows = sent.Candidates.Select(c => c.Candidate).ToHashSet();
        var looked = Session.Rows.Where(r => rows.Contains(r.Candidate)).ToList();
        var translated = 0;
        await _workspace.Busy([], async (progress, cancel) =>
        {
            (_, translated) = await Session.AddMemoryMatchesAsync(looked, outcome.Accepted, window.UseModel, progress, cancel);
        });
        string N(int n) => n.ToString("N0", CultureInfo.CurrentCulture);
        var text = string.Format(CultureInfo.CurrentCulture, Strings.Exm_Done, N(outcome.Accepted.Count), N(outcome.MatchesRead), N(sent.Calls), N(translated), N(looked.Count));
        if (outcome.Unread > 0) text += " " + string.Format(CultureInfo.CurrentCulture, Strings.Exm_Unread, N(outcome.Unread));
        if (outcome.Failed.Count > 0) text += " " + string.Format(CultureInfo.CurrentCulture, Strings.Exm_Failed, N(outcome.Failed.Count), outcome.Failed[0]);
        _workspace.SetStatus(text);
        _workspace.Refresh();
    }

    /// <summary>Add accepted to termbase: the fields chosen in the window, then one transaction, with Undo.</summary>
    public void AddAccepted()
    {
        if (_workspace.Sources.ChosenTermbase is not { } open)
        {
            Tell(Strings.Ex_NoTermbaseToAdd);
            return;
        }
        if (open.Termbase.ReadOnly) return;
        if (Session.IndexFor(Session.SourceLanguage) is null)
        {
            Tell(string.Format(Strings.Ex_NoSourceIndex, LanguageManager.Data(open.Summary.Name), LanguageManager.Data(Session.SourceLanguage ?? "")));
            return;
        }
        var accepted = Session.Rows.Count(r => r.State == ReviewState.Accepted);
        if (accepted == 0)
        {
            Tell(Strings.Ex_NothingAccepted);
            return;
        }
        var window = new ExtractAddWindow(open, Session) { Owner = UiKit.OwnerOf(this) };
        if (window.ShowDialog() != true) return;
        _workspace.Settings.Save();
        var entries = Session.EntriesToAdd();
        if (entries.Count == 0) return;
        try
        {
            using var source = TermbaseHistory.From(ChangeSource.Extract);
            var (_, undo) = open.Termbase.AddEntries(entries.Select(e => e.Entry).ToList(), _workspace.Settings.UserName);
            foreach (var (row, _) in entries) row.State = ReviewState.Added;
            _offerUndo(open, undo, string.Format(CultureInfo.CurrentCulture, Strings.Ex_Added, entries.Count, LanguageManager.Data(open.Summary.Name)));
        }
        catch (TermbaseException ex)
        {
            MessageDialog.Show(Window.GetWindow(this), LibraryText.Describe(ex), Strings.Ws_Extract, MessageBoxButton.OK, MessageBoxImage.Warning, MessageBoxResult.OK);
        }
        Rebuild();
    }
}
