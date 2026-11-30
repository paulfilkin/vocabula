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

namespace Vocabula.Ui;

/// <summary>
/// Translation check (#63): a short test text from a termbase's entries goes through another MCP server's translation
/// tool, and the window shows, for each term and target language, whether the translation used the preferred term, an
/// inflected or admitted one, none, or a forbidden one.  The choices are on the left: the tool and which of its
/// parameters are which (guessed from its schema), the languages, how many entries and which.  Prepare shows what will
/// be sent; Send sends it, one call per target language, with progress and Cancel.
/// </summary>
public sealed class TranslationCheckWindow : Window
{
    private readonly OpenTermbase _open;
    private readonly McpHub _hub;
    private readonly Action<int> _showEntry;
    private readonly string? _filterSource, _filterTarget;
    private TtbTermbase Tb => _open.Termbase;

    private readonly ComboBox _tool = new() { MinWidth = 300 };
    private readonly ComboBox _textParam = new(), _sourceParam = new(), _targetParam = new(), _codes = new();
    private readonly ComboBox _source = new();
    private readonly StackPanel _targets = new();
    private readonly ComboBox _count = new(), _among = new();
    private readonly TextBlock _noTools = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) };
    private readonly Button _prepare;
    private readonly ContentControl _right = new() { Focusable = false };
    private readonly ProgressBar _progress = new() { Height = 4, Minimum = 0, Maximum = 1, Margin = new Thickness(0, 6, 0, 0), Visibility = Visibility.Collapsed };
    private CancellationTokenSource? _running;
    private (string Server, McpToolInfo Tool)? _chosen;
    private bool _filling;

    /// <summary>A prepared check: the items and what goes to each target language.</summary>
    private sealed record Prepared(string Server, string ServerName, McpToolInfo Tool, TranslationArguments Arguments, string Source,
        IReadOnlyList<(string Language, string Locale, List<TranslationTestItem> Items)> Targets);

    private Prepared? _prepared;

    /// <param name="source">The Terms panel's source language, and <paramref name="target"/> its target, chosen first.</param>
    public TranslationCheckWindow(OpenTermbase open, McpHub hub, Action<int> showEntry, string? source, string? target)
    {
        _open = open;
        _hub = hub;
        _showEntry = showEntry;
        _filterSource = source;
        _filterTarget = target;
        Title = string.Format(CultureInfo.CurrentCulture, Strings.Tc_Title, LanguageManager.Data(open.Summary.Name));
        Width = 1180;
        Height = 780;
        MinWidth = 820;
        MinHeight = 520;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        UseLayoutRounding = true;
        FontFamily = UiKit.Res<FontFamily>("UiFont");
        FontSize = 13;
        this.Themed(BackgroundProperty, "Surface");
        this.Themed(ForegroundProperty, "Ink");
        ThemeManager.ApplyTitleBar(this);
        LanguageManager.Prepare(this);

        // ---- the choices ----
        var left = new StackPanel { Margin = new Thickness(0, 0, 16, 0) };
        _noTools.SetResourceReference(TextBlock.ForegroundProperty, "Warning");
        left.Children.Add(_noTools);
        Field(left, Strings.Tc_Tool, _tool);
        Field(left, Strings.Tc_TextParam, _textParam);
        Field(left, Strings.Tc_SourceParam, _sourceParam);
        Field(left, Strings.Tc_TargetParam, _targetParam);
        _codes.Items.Add(new ComboBoxItem { Content = Strings.Tc_CodesFull, Tag = LanguageCodeForm.Full });
        _codes.Items.Add(new ComboBoxItem { Content = Strings.Tc_CodesLanguage, Tag = LanguageCodeForm.LanguageOnly });
        _codes.SelectedIndex = 0;
        Field(left, Strings.Tc_Codes, _codes);

        foreach (var l in Tb.Indexes) _source.Items.Add(new ComboBoxItem { Content = LanguageManager.Data(l.Name), Tag = l });
        _source.SelectedItem = _source.Items.Cast<ComboBoxItem>().FirstOrDefault(i => ((TermIndex)i.Tag).Name == source) ?? (_source.Items.Count > 0 ? _source.Items[0] : null);
        Field(left, Strings.Tc_Source, _source);
        var targetsLabel = UiKit.Text(Strings.Tc_Targets, "SectionLabel");
        targetsLabel.Margin = new Thickness(0, 8, 0, 4);
        left.Children.Add(targetsLabel);
        left.Children.Add(_targets);
        FillTargets(target);
        _source.SelectionChanged += (_, _) => FillTargets(null);

        foreach (var (n, label) in new (int?, string)[] { (20, "20"), (50, "50"), (100, "100"), (null, Strings.Tc_CountAll) })
            _count.Items.Add(new ComboBoxItem { Content = label, Tag = n });
        _count.SelectedIndex = 0;
        Field(left, Strings.Tc_Count, _count);
        _among.Items.Add(new ComboBoxItem { Content = Strings.Rdy_AmongAll, Tag = null });
        foreach (var f in Tb.Filters().Where(f => f.CanRun))
            _among.Items.Add(new ComboBoxItem { Content = string.Format(CultureInfo.CurrentCulture, Strings.Rdy_AmongFilter, LanguageManager.Data(f.Name)), Tag = f });
        _among.SelectedIndex = 0;
        if (_among.Items.Count > 1) Field(left, Strings.Tc_Among, _among);

        _prepare = UiKit.Button("PrimaryButton", Strings.Tc_Prepare, async (_, _) => await Prepare(), icon: "Check");
        _prepare.HorizontalAlignment = HorizontalAlignment.Left;
        _prepare.Margin = new Thickness(0, 14, 0, 0);
        left.Children.Add(_prepare);

        _tool.SelectionChanged += (_, _) => { if (!_filling) ToolChosen(); };
        _hub.Changed += HubChanged;
        Closed += (_, _) => { _hub.Changed -= HubChanged; _running?.Cancel(); };
        FillTools();

        var head = new StackPanel();
        var heading = UiKit.Text(Strings.Tc_Heading, "H3");
        heading.Margin = new Thickness(0, 0, 0, 6);
        head.Children.Add(heading);
        head.Children.Add(new TextBlock { Text = Strings.Tc_Caption, Style = UiKit.Res<Style>("Caption"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) });
        AutomationProperties.SetName(_progress, Strings.Tc_Heading);
        head.Children.Add(_progress);

        var columns = new Grid();
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(340) });
        columns.ColumnDefinitions.Add(new ColumnDefinition());
        var leftScroll = new ScrollViewer { Content = left, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        columns.Children.Add(leftScroll);
        Grid.SetColumn(_right, 1);
        columns.Children.Add(_right);
        _right.Content = UiKit.EmptyState("Check", Strings.Tc_StartTitle, Strings.Tc_StartText);

        var close = UiKit.Button("SecondaryButton", Strings.Batch_Close, (_, _) => Close());
        close.IsCancel = true;
        close.MinWidth = 90;
        var footer = new DockPanel { Margin = new Thickness(0, 12, 0, 0), LastChildFill = false };
        DockPanel.SetDock(close, Dock.Right);
        footer.Children.Add(close);

        var root = new DockPanel();
        DockPanel.SetDock(head, Dock.Top);
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(head);
        root.Children.Add(footer);
        root.Children.Add(columns);
        var frame = new Border { Padding = new Thickness(20, 16, 20, 16), Child = root };
        frame.SetResourceReference(Border.BackgroundProperty, "Surface");
        Content = frame;
        Zoom.Prepare(this);
        HelpWindow.Prepare(this, () => HelpTopics.TranslationCheck);
    }

    private static void Field(Panel panel, string label, Control control)
    {
        var text = UiKit.Text(label, "SectionLabel");
        text.Margin = new Thickness(0, 8, 0, 4);
        panel.Children.Add(text);
        AutomationProperties.SetName(control, label);
        control.HorizontalAlignment = HorizontalAlignment.Stretch;
        panel.Children.Add(control);
    }

    private void FillTargets(string? chosen)
    {
        var was = _targets.Children.OfType<CheckBox>().Where(c => c.IsChecked == true).Select(c => ((TermIndex)c.Tag).Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (chosen is not null) was.Add(chosen);
        _targets.Children.Clear();
        var source = SourceIndex;
        foreach (var l in Tb.Indexes.Where(l => l.Id != source?.Id))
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
        var tools = _hub.States.Where(s => s.Status == McpServerStatus.Connected)
            .SelectMany(s => s.Tools.Where(McpTranslation.TakesText).Select(t => (State: s, Tool: t)))
            .OrderByDescending(x => McpTranslation.Rank(x.Tool))
            .ThenBy(x => x.State.Config.Name, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(x => x.Tool.Name, StringComparer.Ordinal);
        foreach (var (state, tool) in tools)
            _tool.Items.Add(new ComboBoxItem { Content = $"{LanguageManager.Data(state.Config.Name)} › {LanguageManager.Data(tool.Title ?? tool.Name)}", Tag = (state.Config.Id, tool) });
        _filling = false;
        var keep = _tool.Items.Cast<ComboBoxItem>().FirstOrDefault(i => was is { } w && ((string, McpToolInfo))i.Tag is var (id, t) && id == w.Server && t.Name == w.Tool.Name);
        _noTools.Text = _tool.Items.Count > 0 ? ""
            : _hub.States.Any(s => s.Status == McpServerStatus.Connecting) ? Strings.Tc_Connecting : Strings.Tc_NoTools;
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
        if (_chosen is not { } chosen || Arguments is not { } arguments || SourceIndex is not { } source) return;
        var targets = _targets.Children.OfType<CheckBox>().Where(c => c.IsChecked == true).Select(c => (TermIndex)c.Tag).ToList();
        if (targets.Count == 0)
        {
            _right.Content = UiKit.EmptyState("Warning", Strings.Tc_NoTargetTitle, Strings.Tc_NoTargetText);
            return;
        }
        var count = (_count.SelectedItem as ComboBoxItem)?.Tag as int?;
        var filter = (_among.SelectedItem as ComboBoxItem)?.Tag as TermbaseFilter;
        _prepare.IsEnabled = false;
        try
        {
            var seed = Environment.TickCount;
            var built = await Task.Run(() =>
            {
                var among = filter is null ? null : Tb.FilterEntries(filter.Conditions, _filterSource, _filterTarget, CancellationToken.None);
                return targets.Select(t => (t.Name, t.Locale, TranslationCheck.Build(Tb, source.Name, t.Name, count, among, count is null ? null : seed))).ToList();
            });
            var serverName = _hub.State(chosen.Server)?.Config.Name ?? chosen.Server;
            _prepared = new Prepared(chosen.Server, serverName, chosen.Tool, arguments, source.Locale, built);
            ShowPrepared(_prepared);
        }
        catch (Exception ex)
        {
            Log.Error("Preparing the translation check failed.", ex);
            _right.Content = UiKit.EmptyState("Warning", Strings.Tc_FailedTitle, ex is TermbaseException te ? LibraryText.Describe(te) : ex.Message);
        }
        finally
        {
            _prepare.IsEnabled = true;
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
            panel.Children.Add(UiKit.EmptyState("Warning", Strings.Tc_NoItemsTitle, Strings.Tc_NoItemsText));
            _right.Content = panel;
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
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        var send = UiKit.Button("PrimaryButton", Strings.Tc_Send, async (_, _) => await Send(p), icon: "Send");
        buttons.Children.Add(send);
        top.Children.Add(buttons);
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
        _right.Content = panel;
    }

    // ---- sending and the results ----

    private async Task Send(Prepared p)
    {
        _running?.Cancel();
        var cancel = _running = new CancellationTokenSource();
        var all = new List<(string Language, TranslationResult Result)>();
        var errors = new List<string>();
        var stop = UiKit.Button("SecondaryButton", Strings.Tc_Cancel, (_, _) => cancel.Cancel(), icon: "Stop");
        stop.HorizontalAlignment = HorizontalAlignment.Left;
        var sending = new StackPanel();
        var line = new TextBlock { Text = Strings.Tc_Sending, Margin = new Thickness(0, 0, 0, 8) };
        AutomationProperties.SetLiveSetting(line, AutomationLiveSetting.Polite);
        sending.Children.Add(line);
        sending.Children.Add(stop);
        _right.Content = sending;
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
                    var (results, _) = await McpTranslation.CheckAsync(_hub, p.Server, p.Tool, p.Arguments, items, p.Source, locale, cancel.Token);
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
            top.Children.Add(new TextBlock { Text = Strings.Tc_LinesLost, TextWrapping = TextWrapping.Wrap, Style = UiKit.Res<Style>("Caption") });
        foreach (var e in errors)
        {
            var t = new TextBlock { Text = e, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) };
            t.SetResourceReference(TextBlock.ForegroundProperty, "Danger");
            top.Children.Add(t);
        }
        DockPanel.SetDock(top, Dock.Top);
        panel.Children.Add(top);

        var list = new ListBox { BorderThickness = new Thickness(1), HorizontalContentAlignment = HorizontalAlignment.Stretch };
        list.SetResourceReference(BorderBrushProperty, "Border");
        list.SetResourceReference(BackgroundProperty, "Surface");
        AutomationProperties.SetName(list, Strings.Tc_ResultsHeading);
        VirtualizingPanel.SetIsVirtualizing(list, true);
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        // Problems first: forbidden terms, then terms not used, admitted, inflected and used.
        foreach (var (language, r) in all.OrderByDescending(x => x.Result.ForbiddenFound.Count > 0).ThenByDescending(x => x.Result.Outcome))
            list.Items.Add(ResultRow(language, r));
        panel.Children.Add(list);
        _right.Content = panel;
    }

    private ListBoxItem ResultRow(string language, TranslationResult r)
    {
        var row = new DockPanel();
        var open = UiKit.Button("GhostButton", string.Format(CultureInfo.CurrentCulture, Strings.Batch_SampleEntry, r.Item.Entry), (_, _) => _showEntry(r.Item.Entry), icon: "Open");
        AutomationProperties.SetName(open, string.Format(CultureInfo.CurrentCulture, Strings.Dup_OpenName, r.Item.Entry));
        open.VerticalAlignment = VerticalAlignment.Top;
        DockPanel.SetDock(open, Dock.Right);
        row.Children.Add(open);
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
        row.Children.Add(text);
        var item = new ListBoxItem { Content = row, Padding = new Thickness(8, 5, 8, 5) };
        AutomationProperties.SetName(item, $"{r.Item.SourceTerm}, {language}: {said}");
        return item;
    }
}
