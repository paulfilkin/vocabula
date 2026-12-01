using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Vocabula.Ai.Mcp;
using Vocabula.Core;
using Vocabula.Resources;
using Vocabula.Terminology.Exchange;
using Vocabula.Terminology.Languages;
using Vocabula.Terminology.Storage;

namespace Vocabula.Ui.Views;

/// <summary>
/// Translation check (#63, #93) in a panel beside the Terms panel: a short test text from a termbase's entries goes
/// through another MCP server's translation tool, and the panel shows, for each term and target language, whether the
/// translation used the preferred term, an inflected or admitted one, none, or a forbidden one.  The settings come
/// first: the tool and which of its parameters are which (guessed from its schema), the languages, how many entries
/// and which.  Prepare shows what will be sent, and Change settings goes back; Send sends it, one call per target
/// language, with progress and Cancel.  Choosing a result shows its entry in the Terms panel; Next and Previous step
/// through the problems not ticked.  Ticks are by hand only: checking a change means sending again.
/// </summary>
public sealed class TranslationCheckPanel : ContentControl
{
    private readonly Func<McpHub?> _hubOf;
    private readonly Action<OpenTermbase, int> _showEntry;
    private readonly AppSettings _settings;

    private readonly TextBlock _name = new() { TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) };
    private readonly ComboBox _tool = new();
    private readonly ComboBox _textParam = new(), _sourceParam = new(), _targetParam = new(), _codes = new();
    private readonly ComboBox _source = new();
    private readonly StackPanel _targets = new();
    private readonly ComboBox _count = new(), _among = new();
    private readonly TextBlock _amongLabel;
    private readonly TextBlock _noTools = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) };
    private readonly Button _prepare, _previous, _next;
    private readonly FrameworkElement _settingsView, _checked;
    private readonly ContentControl _body = new() { Focusable = false };
    private readonly ProgressBar _progress = new() { Height = 4, Minimum = 0, Maximum = 1, Margin = new Thickness(0, 6, 0, 0), Visibility = Visibility.Collapsed };
    private readonly ListBox _list = new() { BorderThickness = new Thickness(1), HorizontalContentAlignment = HorizontalAlignment.Stretch };
    private readonly StackPanel _steps;

    private OpenTermbase? _open;
    private McpHub? _hub;
    private CancellationTokenSource? _running;
    private (string Server, McpToolInfo Tool)? _chosen;
    private bool _filling;

    /// <summary>A result row: the language, the result and whether it is ticked.</summary>
    private sealed class Row(string language, TranslationResult result)
    {
        public string Language { get; } = language;
        public TranslationResult Result { get; } = result;
        public bool Ticked { get; set; }
        public ListBoxItem? Item { get; set; }

        /// <summary>A forbidden term used, or the preferred term not used.</summary>
        public bool Problem => Result.ForbiddenFound.Count > 0 || Result.Outcome is not (TranslationOutcome.Used or TranslationOutcome.UsedInflected);
    }

    private readonly List<Row> _rows = [];

    /// <summary>A prepared check: the items and what goes to each target language.</summary>
    private sealed record Prepared(string Server, string ServerName, McpToolInfo Tool, TranslationArguments Arguments, string Source,
        IReadOnlyList<(string Language, string Locale, List<TranslationTestItem> Items)> Targets);

    private TtbTermbase? Tb => _open?.Termbase;

    /// <param name="hubOf">The other MCP servers' hub (#22), whose translation tools the check uses.</param>
    /// <param name="showEntry">Shows an entry of a termbase in the Terms panel.</param>
    public TranslationCheckPanel(Func<McpHub?> hubOf, Action<OpenTermbase, int> showEntry, AppSettings settings)
    {
        _hubOf = hubOf;
        _showEntry = showEntry;
        _settings = settings;
        Focusable = false;

        // ---- the settings ----
        var form = new StackPanel();
        form.Children.Add(_name);
        form.Children.Add(new TextBlock { Text = Strings.Tc_Caption, Style = UiKit.Res<Style>("Caption"), TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.None, Margin = new Thickness(0, 0, 0, 8) });
        _noTools.SetResourceReference(TextBlock.ForegroundProperty, "Warning");
        form.Children.Add(_noTools);
        Field(form, Strings.Tc_Tool, _tool);
        Field(form, Strings.Tc_TextParam, _textParam);
        Field(form, Strings.Tc_SourceParam, _sourceParam);
        Field(form, Strings.Tc_TargetParam, _targetParam);
        _codes.Items.Add(new ComboBoxItem { Content = Strings.Tc_CodesFull, Tag = LanguageCodeForm.Full });
        _codes.Items.Add(new ComboBoxItem { Content = Strings.Tc_CodesLanguage, Tag = LanguageCodeForm.LanguageOnly });
        _codes.SelectedIndex = 0;
        Field(form, Strings.Tc_Codes, _codes);
        Field(form, Strings.Tc_Source, _source);
        var targetsLabel = UiKit.Text(Strings.Tc_Targets, "SectionLabel");
        targetsLabel.Margin = new Thickness(0, 8, 0, 4);
        form.Children.Add(targetsLabel);
        form.Children.Add(_targets);
        _source.SelectionChanged += (_, _) => { if (!_filling) FillTargets(null); };
        foreach (var (n, label) in new (int?, string)[] { (20, "20"), (50, "50"), (100, "100"), (null, Strings.Tc_CountAll) })
            _count.Items.Add(new ComboBoxItem { Content = label, Tag = n });
        _count.SelectedIndex = 0;
        Field(form, Strings.Tc_Count, _count);
        _amongLabel = Field(form, Strings.Tc_Among, _among);
        _prepare = UiKit.Button("PrimaryButton", Strings.Tc_Prepare, async (_, _) => await Prepare(), icon: "Check");
        _prepare.HorizontalAlignment = HorizontalAlignment.Left;
        _prepare.Margin = new Thickness(0, 14, 0, 0);
        form.Children.Add(_prepare);
        _tool.SelectionChanged += (_, _) => { if (!_filling) ToolChosen(); };
        _settingsView = new ScrollViewer { Content = form, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };

        // ---- the preview, sending and the results ----
        _list.SetResourceReference(BorderBrushProperty, "Border");
        _list.SetResourceReference(BackgroundProperty, "Surface");
        AutomationProperties.SetName(_list, Strings.Tc_ResultsHeading);
        ScrollViewer.SetHorizontalScrollBarVisibility(_list, ScrollBarVisibility.Disabled);
        _list.SelectionChanged += (_, _) =>
        {
            if (_list.SelectedItem is ListBoxItem { Tag: Row row } && _open is { } open) _showEntry(open, row.Result.Item.Entry);
            UpdateSteps();
        };
        _previous = UiKit.Button("SecondaryButton", Strings.Rdy_Previous, (_, _) => Step(-1), tooltip: Strings.Tc_PreviousTip);
        _next = UiKit.Button("SecondaryButton", Strings.Rdy_Next, (_, _) => Step(1), tooltip: Strings.Tc_NextTip);
        _next.Margin = new Thickness(8, 0, 0, 0);
        _steps = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0), Visibility = Visibility.Collapsed };
        _steps.Children.Add(_previous);
        _steps.Children.Add(_next);
        var change = UiKit.Button("SecondaryButton", Strings.Tc_ChangeSettings, (_, _) => ShowSettings(), icon: "Options");
        change.HorizontalAlignment = HorizontalAlignment.Left;
        change.Margin = new Thickness(0, 0, 0, 10);
        var work = new DockPanel();
        var workHead = new StackPanel();
        workHead.Children.Add(change);
        workHead.Children.Add(_progress);
        AutomationProperties.SetName(_progress, Strings.Tc_Heading);
        DockPanel.SetDock(workHead, Dock.Top);
        DockPanel.SetDock(_steps, Dock.Bottom);
        work.Children.Add(workHead);
        work.Children.Add(_steps);
        work.Children.Add(_body);
        _checked = work;

        Content = Empty;
    }

    private static FrameworkElement Empty => UiKit.EmptyState("Check", Strings.Tc_EmptyTitle, Strings.Tc_EmptyText);

    private static TextBlock Field(Panel panel, string label, Control control)
    {
        var text = UiKit.Text(label, "SectionLabel");
        text.Margin = new Thickness(0, 8, 0, 4);
        panel.Children.Add(text);
        AutomationProperties.SetName(control, label);
        control.HorizontalAlignment = HorizontalAlignment.Stretch;
        panel.Children.Add(control);
        return text;
    }

    private readonly Border _frame = new() { Padding = new Thickness(14, 10, 14, 14) };

    /// <summary>The settings or the work on show, in the panel's frame.</summary>
    private void Show(FrameworkElement view)
    {
        _frame.Child = view;
        Content = _frame;
    }

    /// <summary>The termbase checked, or null when none is.</summary>
    public OpenTermbase? Termbase => _open;

    /// <summary>Sets up the check for a termbase, its settings on show; the one before is let go.</summary>
    public void Start(OpenTermbase open)
    {
        if (!ReferenceEquals(open, _open))
        {
            Clear();
            _open = open;
            _hub = _hubOf();
            if (_hub is not null) _hub.Changed += HubChanged;
            _filling = true;
            _source.Items.Clear();
            foreach (var l in open.Termbase.Indexes) _source.Items.Add(new ComboBoxItem { Content = LanguageManager.Data(l.Name), Tag = l });
            _source.SelectedItem = _source.Items.Cast<ComboBoxItem>().FirstOrDefault(i => ((TermIndex)i.Tag).Name == _settings.BrowseSource) ?? (_source.Items.Count > 0 ? _source.Items[0] : null);
            _targets.Children.Clear();
            _among.Items.Clear();
            _among.Items.Add(new ComboBoxItem { Content = Strings.Rdy_AmongAll, Tag = null });
            foreach (var f in open.Termbase.Filters().Where(f => f.CanRun))
                _among.Items.Add(new ComboBoxItem { Content = string.Format(CultureInfo.CurrentCulture, Strings.Rdy_AmongFilter, LanguageManager.Data(f.Name)), Tag = f });
            _among.SelectedIndex = 0;
            _among.Visibility = _amongLabel.Visibility = _among.Items.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
            _filling = false;
            FillTargets(_settings.BrowseTarget);
            FillTools();
            _name.Text = LanguageManager.Data(open.Summary.Name);
        }
        ShowSettings();
    }

    /// <summary>Stops sending and lets the termbase go: the panel is empty again.</summary>
    public void Clear()
    {
        _running?.Cancel();
        if (_hub is not null) _hub.Changed -= HubChanged;
        _hub = null;
        _open = null;
        _rows.Clear();
        Content = Empty;
    }

    private void ShowSettings() => Show(_settingsView);

    private void ShowWork(FrameworkElement content, bool steps = false)
    {
        _body.Content = content;
        _steps.Visibility = steps ? Visibility.Visible : Visibility.Collapsed;
        Show(_checked);
    }

    private void FillTargets(string? chosen)
    {
        if (Tb is not { } tb) return;
        var was = _targets.Children.OfType<CheckBox>().Where(c => c.IsChecked == true).Select(c => ((TermIndex)c.Tag).Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (chosen is not null) was.Add(chosen);
        _targets.Children.Clear();
        var source = SourceIndex;
        foreach (var l in tb.Indexes.Where(l => l.Id != source?.Id))
            _targets.Children.Add(new CheckBox { Content = LanguageManager.Data(l.Name), Tag = l, IsChecked = was.Contains(l.Name), Margin = new Thickness(0, 2, 0, 2) });
        if (_targets.Children.OfType<CheckBox>().All(c => c.IsChecked != true) && _targets.Children.Count > 0)
            ((CheckBox)_targets.Children[0]).IsChecked = true;
    }

    private TermIndex? SourceIndex => (_source.SelectedItem as ComboBoxItem)?.Tag as TermIndex;

    // ---- the tool and its parameters ----

    private void HubChanged() => Dispatcher.BeginInvoke(FillTools);

    /// <summary>The connected servers' tools that take a text, those most likely to translate first; the chosen one kept.</summary>
    private void FillTools()
    {
        _filling = true;
        var was = _chosen;
        _tool.Items.Clear();
        var states = _hub?.States ?? [];
        var tools = states.Where(s => s.Status == McpServerStatus.Connected)
            .SelectMany(s => s.Tools.Where(McpTranslation.TakesText).Select(t => (State: s, Tool: t)))
            .OrderByDescending(x => McpTranslation.Rank(x.Tool))
            .ThenBy(x => x.State.Config.Name, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(x => x.Tool.Name, StringComparer.Ordinal);
        foreach (var (state, tool) in tools)
            _tool.Items.Add(new ComboBoxItem { Content = $"{LanguageManager.Data(state.Config.Name)} › {LanguageManager.Data(tool.Title ?? tool.Name)}", Tag = (state.Config.Id, tool) });
        _filling = false;
        var keep = _tool.Items.Cast<ComboBoxItem>().FirstOrDefault(i => was is { } w && ((string, McpToolInfo))i.Tag is var (id, t) && id == w.Server && t.Name == w.Tool.Name);
        _noTools.Text = _tool.Items.Count > 0 ? ""
            : states.Any(s => s.Status == McpServerStatus.Connecting) ? Strings.Tc_Connecting : Strings.Tc_NoTools;
        _noTools.Visibility = _noTools.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _prepare.IsEnabled = _tool.Items.Count > 0;
        if (keep is not null) { _filling = true; _tool.SelectedItem = keep; _filling = false; }
        else if (_tool.Items.Count > 0) _tool.SelectedIndex = 0;
        else ToolChosen();
    }

    /// <summary>A tool chosen: its parameters offered, with the guess chosen.</summary>
    private void ToolChosen()
    {
        _chosen = (_tool.SelectedItem as ComboBoxItem)?.Tag is (string id, McpToolInfo tool) ? (id, tool) : null;
        foreach (var box in new[] { _textParam, _sourceParam, _targetParam }) box.Items.Clear();
        if (_chosen is not { } chosen) return;
        var names = McpTranslation.TextParameters(chosen.Tool).Select(p => p.Name).ToList();
        var guess = McpTranslation.Guess(chosen.Tool);
        foreach (var n in names) _textParam.Items.Add(new ComboBoxItem { Content = n, Tag = n });
        foreach (var box in new[] { _sourceParam, _targetParam })
        {
            box.Items.Add(new ComboBoxItem { Content = Strings.Tc_ParamNone, Tag = null });
            foreach (var n in names) box.Items.Add(new ComboBoxItem { Content = n, Tag = n });
        }
        static void Choose(ComboBox box, string? name) =>
            box.SelectedItem = box.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string?)i.Tag == name) ?? (box.Items.Count > 0 ? box.Items[0] : null);
        Choose(_textParam, guess.Text);
        Choose(_sourceParam, guess.Source);
        Choose(_targetParam, guess.Target);
        _codes.SelectedIndex = guess.Form == LanguageCodeForm.Full ? 0 : 1;
    }

    private TranslationArguments? Arguments =>
        _textParam.SelectedItem is ComboBoxItem { Tag: string text }
            ? new TranslationArguments(text, (_sourceParam.SelectedItem as ComboBoxItem)?.Tag as string, (_targetParam.SelectedItem as ComboBoxItem)?.Tag as string,
                (_codes.SelectedItem as ComboBoxItem)?.Tag is LanguageCodeForm f ? f : LanguageCodeForm.Full)
            : null;

    // ---- preparing: what will be sent ----

    internal async Task Prepare()
    {
        if (_open is not { } open || _chosen is not { } chosen || Arguments is not { } arguments || SourceIndex is not { } source) return;
        var targets = _targets.Children.OfType<CheckBox>().Where(c => c.IsChecked == true).Select(c => (TermIndex)c.Tag).ToList();
        if (targets.Count == 0)
        {
            ShowWork(UiKit.EmptyState("Warning", Strings.Tc_NoTargetTitle, Strings.Tc_NoTargetText));
            return;
        }
        var count = (_count.SelectedItem as ComboBoxItem)?.Tag as int?;
        var filter = (_among.SelectedItem as ComboBoxItem)?.Tag as TermbaseFilter;
        string? filterSource = _settings.BrowseSource, filterTarget = _settings.BrowseTarget;
        var tb = open.Termbase;
        _prepare.IsEnabled = false;
        try
        {
            var seed = Environment.TickCount;
            var built = await Task.Run(() =>
            {
                var among = filter is null ? null : tb.FilterEntries(filter.Conditions, filterSource, filterTarget, CancellationToken.None);
                return targets.Select(t => (t.Name, t.Locale, TranslationCheck.Build(tb, source.Name, t.Name, count, among, count is null ? null : seed))).ToList();
            });
            var serverName = _hub?.State(chosen.Server)?.Config.Name ?? chosen.Server;
            ShowPrepared(new Prepared(chosen.Server, serverName, chosen.Tool, arguments, source.Locale, built));
        }
        catch (Exception ex)
        {
            Log.Error("Preparing the translation check failed.", ex);
            ShowWork(UiKit.EmptyState("Warning", Strings.Tc_FailedTitle, ex is TermbaseException te ? LibraryText.Describe(te) : ex.Message));
        }
        finally
        {
            _prepare.IsEnabled = _tool.Items.Count > 0;
        }
    }

    private void ShowPrepared(Prepared p)
    {
        var panel = new DockPanel();
        var top = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
        var calls = p.Targets.Count(t => t.Items.Count > 0);
        var characters = p.Targets.Sum(t => TranslationCheck.Text(t.Items).Length);
        var items = p.Targets.Sum(t => t.Items.Count);
        top.Children.Add(UiKit.Text(Strings.Tc_PreviewHeading, "H3"));
        string N(int n) => n.ToString("N0", CultureInfo.CurrentCulture);
        if (items == 0)
        {
            ShowWork(UiKit.EmptyState("Warning", Strings.Tc_NoItemsTitle, Strings.Tc_NoItemsText));
            return;
        }
        top.Children.Add(new TextBlock
        {
            Text = string.Format(CultureInfo.CurrentCulture, Strings.Tc_PreviewLine, N(items), N(calls), N(characters),
                LanguageManager.Data(p.ServerName), LanguageManager.Data(p.Tool.Name)),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 0, 4),
        });
        var note = new TextBlock { Text = Strings.Tc_CreditsNote, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
        note.SetResourceReference(TextBlock.ForegroundProperty, "Warning");
        top.Children.Add(note);
        var send = UiKit.Button("PrimaryButton", Strings.Tc_Send, async (_, _) => await Send(p), icon: "Send");
        send.HorizontalAlignment = HorizontalAlignment.Left;
        top.Children.Add(send);
        DockPanel.SetDock(top, Dock.Top);
        panel.Children.Add(top);

        // The first call's arguments, then the text.
        var first = p.Targets.First(t => t.Items.Count > 0);
        var args = McpTranslation.Arguments(p.Tool, p.Arguments, TranslationCheck.Text(first.Items),
            MultiTermLocales.ToCulture(p.Source) ?? CultureInfo.InvariantCulture, MultiTermLocales.ToCulture(first.Locale) ?? CultureInfo.InvariantCulture);
        var shown = string.Format(CultureInfo.CurrentCulture, Strings.Tc_FirstCall, LanguageManager.Data(first.Language)) + "\n"
            + args.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        var box = new TextBox
        {
            Text = shown,
            IsReadOnly = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            FontFamily = new FontFamily("Cascadia Mono, Consolas"),
            FlowDirection = FlowDirection.LeftToRight,
        };
        AutomationProperties.SetName(box, Strings.Tc_PreviewHeading);
        panel.Children.Add(box);
        ShowWork(panel);
    }

    // ---- sending and the results ----

    private async Task Send(Prepared p)
    {
        if (_hub is not { } hub) return;
        _running?.Cancel();
        var cancel = _running = new CancellationTokenSource();
        var all = new List<(string Language, TranslationResult Result)>();
        var errors = new List<string>();
        var stop = UiKit.Button("SecondaryButton", Strings.Tc_Cancel, (_, _) => cancel.Cancel(), icon: "Stop");
        stop.HorizontalAlignment = HorizontalAlignment.Left;
        var sending = new StackPanel();
        var line = new TextBlock { Text = Strings.Tc_Sending, Margin = new Thickness(0, 0, 0, 8), TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetLiveSetting(line, AutomationLiveSetting.Polite);
        sending.Children.Add(line);
        sending.Children.Add(stop);
        ShowWork(sending);
        _progress.Visibility = Visibility.Visible;
        _progress.Value = 0;
        _prepare.IsEnabled = false;
        var targets = p.Targets.Where(t => t.Items.Count > 0).ToList();
        try
        {
            for (var i = 0; i < targets.Count; i++)
            {
                var (language, locale, items) = targets[i];
                line.Text = string.Format(CultureInfo.CurrentCulture, Strings.Tc_SendingLanguage, LanguageManager.Data(language), i + 1, targets.Count);
                try
                {
                    var (results, _) = await McpTranslation.CheckAsync(hub, p.Server, p.Tool, p.Arguments, items, p.Source, locale, cancel.Token);
                    all.AddRange(results.Select(r => (language, r)));
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex)
                {
                    Log.Error($"The translation check's call for {language} failed.", ex);
                    errors.Add(string.Format(CultureInfo.CurrentCulture, Strings.Tc_CallFailed, LanguageManager.Data(language), ex.Message));
                }
                _progress.Value = (i + 1) / (double)targets.Count;
            }
        }
        catch (OperationCanceledException)
        {
            errors.Add(Strings.Tc_Cancelled);
        }
        finally
        {
            _progress.Visibility = Visibility.Collapsed;
            _prepare.IsEnabled = _tool.Items.Count > 0;
        }
        if (!ReferenceEquals(cancel, _running) || _open is null) return;
        ShowResults(all, errors);
    }

    private static string OutcomeText(TranslationOutcome o) => o switch
    {
        TranslationOutcome.Used => Strings.Tc_OutcomeUsed,
        TranslationOutcome.UsedInflected => Strings.Tc_OutcomeUsedInflected,
        TranslationOutcome.AdmittedUsed => Strings.Tc_OutcomeAdmittedUsed,
        _ => Strings.Tc_OutcomeNotUsed,
    };

    private void ShowResults(List<(string Language, TranslationResult Result)> all, List<string> errors)
    {
        var panel = new DockPanel();
        var top = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
        top.Children.Add(UiKit.Text(Strings.Tc_ResultsHeading, "H3"));
        string N(int n) => n.ToString("N0", CultureInfo.CurrentCulture);
        int Count(TranslationOutcome o) => all.Count(r => r.Result.Outcome == o);
        var summary = new TextBlock
        {
            Text = string.Format(CultureInfo.CurrentCulture, Strings.Tc_Summary, N(all.Count), N(Count(TranslationOutcome.Used) + Count(TranslationOutcome.UsedInflected)),
                N(Count(TranslationOutcome.AdmittedUsed)), N(Count(TranslationOutcome.NotUsed)), N(all.Count(r => r.Result.ForbiddenFound.Count > 0))),
            TextWrapping = TextWrapping.Wrap,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 4, 0, 4),
        };
        AutomationProperties.SetLiveSetting(summary, AutomationLiveSetting.Polite);
        top.Children.Add(summary);
        if (all.Count > 0 && all.All(r => !r.Result.LineFound))
            top.Children.Add(new TextBlock { Text = Strings.Tc_LinesLost, TextWrapping = TextWrapping.Wrap, Style = UiKit.Res<Style>("Caption"), TextTrimming = TextTrimming.None });
        foreach (var e in errors)
        {
            var t = new TextBlock { Text = e, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) };
            t.SetResourceReference(TextBlock.ForegroundProperty, "Danger");
            top.Children.Add(t);
        }
        DockPanel.SetDock(top, Dock.Top);
        panel.Children.Add(top);

        // Problems first: forbidden terms, then terms not used, admitted, inflected and used.
        _rows.Clear();
        _rows.AddRange(all.OrderByDescending(x => x.Result.ForbiddenFound.Count > 0).ThenByDescending(x => x.Result.Outcome).Select(x => new Row(x.Language, x.Result)));
        _list.Items.Clear();
        foreach (var row in _rows) _list.Items.Add(row.Item = ResultRow(row));
        // The list is the same one each time: out of the last results' view first.
        if (_list.Parent is Panel last) last.Children.Remove(_list);
        panel.Children.Add(_list);
        ShowWork(panel, steps: true);
        UpdateSteps();
    }

    private ListBoxItem ResultRow(Row row)
    {
        var (language, r) = (row.Language, row.Result);
        var tick = new CheckBox { VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 8, 0) };
        var text = new StackPanel();
        var head = new TextBlock { TextWrapping = TextWrapping.Wrap };
        head.Inlines.Add(new Run(r.Item.SourceTerm) { FontWeight = FontWeights.SemiBold });
        head.Inlines.Add(new Run($" → {string.Join(", ", r.Item.Preferred)} ({LanguageManager.Data(language)})   "));
        var outcome = new Run(OutcomeText(r.Outcome) + (r.Found is { } f && r.Outcome != TranslationOutcome.Used ? $": {f}" : "")) { FontWeight = FontWeights.SemiBold };
        outcome.SetResourceReference(TextElement.ForegroundProperty, r.Outcome switch
        {
            TranslationOutcome.Used or TranslationOutcome.UsedInflected => "Brand",
            TranslationOutcome.AdmittedUsed => "Ink",
            _ => "Warning",
        });
        head.Inlines.Add(outcome);
        text.Children.Add(head);
        var said = OutcomeText(r.Outcome);
        if (r.ForbiddenFound.Count > 0)
        {
            var forbidden = new TextBlock { Text = string.Format(CultureInfo.CurrentCulture, Strings.Tc_ForbiddenUsed, string.Join(", ", r.ForbiddenFound)), TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold };
            forbidden.SetResourceReference(TextBlock.ForegroundProperty, "Danger");
            text.Children.Add(forbidden);
            said += ". " + forbidden.Text;
        }
        if (r.LineFound)
        {
            var translated = new TextBlock { Text = r.Line, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) };
            translated.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            text.Children.Add(translated);
        }
        var open = UiKit.Button("GhostButton", string.Format(CultureInfo.CurrentCulture, Strings.Batch_SampleEntry, r.Item.Entry), (_, _) => { if (_open is { } t) _showEntry(t, r.Item.Entry); }, icon: "Open");
        AutomationProperties.SetName(open, string.Format(CultureInfo.CurrentCulture, Strings.Dup_OpenName, r.Item.Entry));
        open.HorizontalAlignment = HorizontalAlignment.Left;
        open.Margin = new Thickness(-6, 2, 0, 0);
        text.Children.Add(open);

        var row2 = new DockPanel();
        DockPanel.SetDock(tick, Dock.Left);
        row2.Children.Add(tick);
        row2.Children.Add(text);
        var name = $"{r.Item.SourceTerm}, {language}: {said}";
        AutomationProperties.SetName(tick, string.Format(CultureInfo.CurrentCulture, Strings.Rdy_MarkName, name));
        var item = new ListBoxItem { Content = row2, Padding = new Thickness(8, 5, 8, 5), Tag = row };
        AutomationProperties.SetName(item, name);
        tick.Click += (_, _) =>
        {
            row.Ticked = tick.IsChecked == true;
            text.Opacity = row.Ticked ? 0.6 : 1;
            AutomationProperties.SetName(item, row.Ticked ? string.Format(CultureInfo.CurrentCulture, Strings.Rdy_DoneName, name) : name);
            UpdateSteps();
        };
        return item;
    }

    // ---- next and previous ----

    /// <summary>The next (or previous) problem not ticked after the result chosen; its entry is shown.</summary>
    private void Step(int direction)
    {
        if (Target(direction) is not { Item: { } item }) return;
        _list.SelectedItem = item;
        _list.ScrollIntoView(item);
        item.Focus();
    }

    private Row? Target(int direction)
    {
        var at = _list.SelectedItem is ListBoxItem { Tag: Row chosen } ? _rows.IndexOf(chosen) : -1;
        if (at < 0 && direction < 0) at = _rows.Count;
        for (var i = at + direction; i >= 0 && i < _rows.Count; i += direction)
            if (_rows[i].Problem && !_rows[i].Ticked) return _rows[i];
        return null;
    }

    private void UpdateSteps()
    {
        _previous.IsEnabled = Target(-1) is not null;
        _next.IsEnabled = Target(1) is not null;
    }
}
