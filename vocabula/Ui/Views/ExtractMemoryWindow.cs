using System.Globalization;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Vocabula.Ai.Extraction;
using Vocabula.Ai.Mcp;
using Vocabula.Core;
using Vocabula.Resources;
using Vocabula.Terminology.Extraction;

namespace Vocabula.Ui.Views;

/// <summary>
/// Look up in a translation memory (#64): the candidates' segments go to a translation memory lookup tool of another
/// MCP server.  The choices are on the left: the tool, which of its parameters take the text and languages (guessed
/// from its schema), other settings as JSON, the lowest score, and whether the AI model then picks the target terms
/// out.  Prepare shows what will be sent; Look up sends it with progress and Cancel, and the window closes with the
/// matches accepted (<see cref="Outcome"/>), which the Candidates panel adds to the extraction.
/// </summary>
public sealed class ExtractMemoryWindow : Window
{
    private readonly ExtractionSession _session;
    private readonly McpHub _hub;
    private readonly IReadOnlyList<CandidateRow> _rows;

    private readonly ComboBox _tool = new();
    private readonly ComboBox _textParam = new(), _sourceParam = new(), _targetParam = new(), _codes = new();
    private readonly TextBox _other = new() { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 56, FontFamily = new FontFamily("Cascadia Mono, Consolas"), FlowDirection = FlowDirection.LeftToRight };
    private readonly TextBlock _otherHint = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
    private readonly ComboBox _score = new();
    private readonly CheckBox _model = new() { Content = Strings.Exm_UseModel, Margin = new Thickness(0, 12, 0, 0) };
    private readonly TextBlock _noTools = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) };
    private readonly Button _prepare;
    private readonly ContentControl _right = new() { Focusable = false };
    private readonly ProgressBar _progress = new() { Height = 4, Minimum = 0, Maximum = 1, Margin = new Thickness(0, 6, 0, 0), Visibility = Visibility.Collapsed };
    private CancellationTokenSource? _running;
    private (string Server, McpToolInfo Tool)? _chosen;
    private bool _filling;

    /// <summary>The lookup's result when Look up finished; null when closed without one.</summary>
    public MemoryOutcome? Outcome { get; private set; }

    /// <summary>Whether the AI model is to pick the target terms out of the matches.</summary>
    public bool UseModel => _model.IsChecked == true && _model.IsEnabled;

    /// <summary>The plan that was sent.</summary>
    public MemoryPlan? Sent { get; private set; }

    public ExtractMemoryWindow(ExtractionSession session, McpHub hub, IReadOnlyList<CandidateRow> rows)
    {
        _session = session;
        _hub = hub;
        _rows = rows;
        Title = Strings.Exm_Title;
        Width = 1100;
        Height = 740;
        MinWidth = 800;
        MinHeight = 500;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        UseLayoutRounding = true;
        FontFamily = UiKit.Res<FontFamily>("UiFont");
        FontSize = 13;
        this.Themed(BackgroundProperty, "Surface");
        this.Themed(ForegroundProperty, "Ink");
        ThemeManager.ApplyTitleBar(this);
        LanguageManager.Prepare(this);

        var left = new StackPanel { Margin = new Thickness(0, 0, 16, 0) };
        _noTools.SetResourceReference(TextBlock.ForegroundProperty, "Warning");
        left.Children.Add(_noTools);
        Field(left, Strings.Exm_Tool, _tool);
        Field(left, Strings.Tc_TextParam, _textParam);
        Field(left, Strings.Tc_SourceParam, _sourceParam);
        Field(left, Strings.Tc_TargetParam, _targetParam);
        _codes.Items.Add(new ComboBoxItem { Content = Strings.Tc_CodesFull, Tag = LanguageCodeForm.Full });
        _codes.Items.Add(new ComboBoxItem { Content = Strings.Tc_CodesLanguage, Tag = LanguageCodeForm.LanguageOnly });
        _codes.SelectedIndex = 0;
        Field(left, Strings.Tc_Codes, _codes);
        Field(left, Strings.Exm_Other, _other);
        _otherHint.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        left.Children.Add(_otherHint);
        foreach (var s in new[] { 100, 95, 85, 70, 50 })
            _score.Items.Add(new ComboBoxItem { Content = string.Format(CultureInfo.CurrentCulture, Strings.Exm_ScoreValue, s), Tag = (double)s });
        _score.SelectedIndex = 3;
        Field(left, Strings.Exm_Score, _score);
        _model.IsEnabled = session.ModelReady;
        _model.IsChecked = session.ModelReady && session.Options.ModelTargets;
        _model.ToolTip = session.ModelReady ? Strings.Exm_UseModelTip : Strings.Ex_NoModel;
        ToolTipService.SetShowOnDisabled(_model, true);
        left.Children.Add(_model);
        _prepare = UiKit.Button("PrimaryButton", Strings.Tc_Prepare, (_, _) => Prepare(), icon: "Check");
        _prepare.HorizontalAlignment = HorizontalAlignment.Left;
        _prepare.Margin = new Thickness(0, 14, 0, 0);
        left.Children.Add(_prepare);

        _tool.SelectionChanged += (_, _) => { if (!_filling) ToolChosen(); };
        _textParam.SelectionChanged += (_, _) => ShowUnfilled();
        _sourceParam.SelectionChanged += (_, _) => ShowUnfilled();
        _targetParam.SelectionChanged += (_, _) => ShowUnfilled();
        _hub.Changed += HubChanged;
        Closed += (_, _) => { _hub.Changed -= HubChanged; _running?.Cancel(); };
        FillTools();

        var head = new StackPanel();
        var heading = UiKit.Text(Strings.Exm_Heading, "H3");
        heading.Margin = new Thickness(0, 0, 0, 6);
        head.Children.Add(heading);
        head.Children.Add(new TextBlock
        {
            Text = string.Format(CultureInfo.CurrentCulture, Strings.Exm_Caption, rows.Count.ToString("N0", CultureInfo.CurrentCulture),
                LanguageManager.Data($"{session.SourceLanguage} → {session.TargetLanguage}")),
            Style = UiKit.Res<Style>("Caption"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 12),
        });
        AutomationProperties.SetName(_progress, Strings.Exm_Heading);
        head.Children.Add(_progress);

        var columns = new Grid();
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(360) });
        columns.ColumnDefinitions.Add(new ColumnDefinition());
        columns.Children.Add(new ScrollViewer { Content = left, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
        Grid.SetColumn(_right, 1);
        columns.Children.Add(_right);
        _right.Content = UiKit.EmptyState("Language", Strings.Exm_StartTitle, Strings.Tc_StartText);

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
        HelpWindow.Prepare(this, () => HelpTopics.ExtractMemory);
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

    // ---- the tool ----

    private void HubChanged() => Dispatcher.BeginInvoke(FillTools);

    /// <summary>The connected servers' tools that take a text, those most likely to look up a memory first.</summary>
    private void FillTools()
    {
        _filling = true;
        var was = _chosen;
        _tool.Items.Clear();
        var tools = _hub.States.Where(s => s.Status == McpServerStatus.Connected)
            .SelectMany(s => s.Tools.Where(McpTranslation.TakesText).Select(t => (State: s, Tool: t)))
            .OrderByDescending(x => McpMemory.Rank(x.Tool))
            .ThenBy(x => x.State.Config.Name, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(x => x.Tool.Name, StringComparer.Ordinal);
        foreach (var (state, tool) in tools)
            _tool.Items.Add(new ComboBoxItem { Content = $"{LanguageManager.Data(state.Config.Name)} › {LanguageManager.Data(tool.Title ?? tool.Name)}", Tag = (state.Config.Id, tool) });
        _filling = false;
        var keep = _tool.Items.Cast<ComboBoxItem>().FirstOrDefault(i => was is { } w && ((string, McpToolInfo))i.Tag is var (id, t) && id == w.Server && t.Name == w.Tool.Name);
        _noTools.Text = _tool.Items.Count > 0 ? ""
            : _hub.States.Any(s => s.Status == McpServerStatus.Connecting) ? Strings.Tc_Connecting : Strings.Exm_NoTools;
        _noTools.Visibility = _noTools.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _prepare.IsEnabled = _tool.Items.Count > 0;
        if (keep is not null) { _filling = true; _tool.SelectedItem = keep; _filling = false; }
        else if (_tool.Items.Count > 0) _tool.SelectedIndex = 0;
        else ToolChosen();
    }

    private void ToolChosen()
    {
        _chosen = (_tool.SelectedItem as ComboBoxItem)?.Tag is (string id, McpToolInfo tool) ? (id, tool) : null;
        foreach (var box in new[] { _textParam, _sourceParam, _targetParam }) box.Items.Clear();
        if (_chosen is not { } chosen) { ShowUnfilled(); return; }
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
        ShowUnfilled();
    }

    private TranslationArguments? Arguments =>
        _textParam.SelectedItem is ComboBoxItem { Tag: string text }
            ? new TranslationArguments(text, (_sourceParam.SelectedItem as ComboBoxItem)?.Tag as string, (_targetParam.SelectedItem as ComboBoxItem)?.Tag as string,
                (_codes.SelectedItem as ComboBoxItem)?.Tag is LanguageCodeForm f ? f : LanguageCodeForm.Full)
            : null;

    /// <summary>The tool's required settings the text and languages don't fill, under the other settings.</summary>
    private void ShowUnfilled()
    {
        var unfilled = _chosen is { } c && Arguments is { } a ? McpMemory.Unfilled(c.Tool, a) : [];
        _otherHint.Text = unfilled.Count == 0 ? Strings.Exm_OtherHint
            : string.Format(CultureInfo.CurrentCulture, Strings.Exm_OtherRequired, LanguageManager.Data(string.Join(", ", unfilled)));
    }

    // ---- preparing and looking up ----

    private record Prepared(string Server, McpToolInfo Tool, TranslationArguments Arguments, System.Text.Json.Nodes.JsonObject? Other, MemoryPlan Plan, double MinScore);

    internal void Prepare()
    {
        if (_chosen is not { } chosen || Arguments is not { } arguments) return;
        System.Text.Json.Nodes.JsonObject? other;
        try { other = McpMemory.Other(_other.Text); }
        catch (JsonException)
        {
            _right.Content = UiKit.EmptyState("Warning", Strings.Exm_OtherBadTitle, Strings.Exm_OtherBad);
            return;
        }
        var plan = McpMemory.Plan(_rows.Select(r => r.Candidate).ToList(), _session.Segments, McpMemory.PerCall(chosen.Tool, arguments));
        var p = new Prepared(chosen.Server, chosen.Tool, arguments, other, plan, (_score.SelectedItem as ComboBoxItem)?.Tag as double? ?? 70);
        string N(int n) => n.ToString("N0", CultureInfo.CurrentCulture);
        var panel = new DockPanel();
        var top = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
        top.Children.Add(UiKit.Text(Strings.Tc_PreviewHeading, "H3"));
        if (plan.Texts.Count == 0)
        {
            panel.Children.Add(UiKit.EmptyState("Warning", Strings.Exm_NothingTitle, Strings.Exm_Nothing));
            _right.Content = panel;
            return;
        }
        var server = _hub.State(chosen.Server)?.Config.Name ?? chosen.Server;
        top.Children.Add(new TextBlock
        {
            Text = string.Format(CultureInfo.CurrentCulture, Strings.Exm_PreviewLine, N(plan.Candidates.Count), N(plan.Texts.Count), N(plan.Calls), N(plan.Characters),
                LanguageManager.Data(server), LanguageManager.Data(chosen.Tool.Name)),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 0, 4),
        });
        var note = new TextBlock { Text = Strings.Tc_CreditsNote, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
        note.SetResourceReference(TextBlock.ForegroundProperty, "Warning");
        top.Children.Add(note);
        var look = UiKit.Button("PrimaryButton", Strings.Exm_LookUp, async (_, _) => await LookUp(p), icon: "Send");
        look.HorizontalAlignment = HorizontalAlignment.Left;
        top.Children.Add(look);
        DockPanel.SetDock(top, Dock.Top);
        panel.Children.Add(top);

        var first = plan.Texts.Take(plan.PerCall).ToList();
        var args = McpMemory.Arguments(chosen.Tool, arguments, first, _session.SourceCulture, _session.TargetCulture ?? CultureInfo.InvariantCulture, other);
        var box = new TextBox
        {
            Text = Strings.Exm_FirstCall + "\n" + args.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }),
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

    private async Task LookUp(Prepared p)
    {
        _running?.Cancel();
        var cancel = _running = new CancellationTokenSource();
        var line = new TextBlock { Text = Strings.Exm_LookingUp, Margin = new Thickness(0, 0, 0, 8) };
        AutomationProperties.SetLiveSetting(line, AutomationLiveSetting.Polite);
        var stop = UiKit.Button("SecondaryButton", Strings.Tc_Cancel, (_, _) => cancel.Cancel(), icon: "Stop");
        stop.HorizontalAlignment = HorizontalAlignment.Left;
        _right.Content = new StackPanel { Children = { line, stop } };
        _progress.Visibility = Visibility.Visible;
        _progress.Value = 0;
        _prepare.IsEnabled = false;
        var progress = new Progress<(int Done, int Total)>(x =>
        {
            _progress.Value = x.Total == 0 ? 0 : x.Done / (double)x.Total;
            line.Text = string.Format(CultureInfo.CurrentCulture, Strings.Exm_LookingUpCount, x.Done, x.Total);
        });
        try
        {
            Outcome = await McpMemory.LookupAsync(_hub, p.Server, p.Tool, p.Arguments, p.Other, p.Plan, _session.SourceCulture,
                _session.TargetCulture ?? CultureInfo.InvariantCulture, p.MinScore, progress, cancel.Token);
            Sent = p.Plan;
            DialogResult = true;
        }
        catch (OperationCanceledException)
        {
            _right.Content = UiKit.EmptyState("Stop", Strings.Exm_Cancelled, "");
        }
        catch (Exception ex)
        {
            Log.Error("The translation memory lookup failed.", ex);
            _right.Content = UiKit.EmptyState("Warning", Strings.Exm_FailedTitle, ex.Message);
        }
        finally
        {
            _progress.Visibility = Visibility.Collapsed;
            _prepare.IsEnabled = _tool.Items.Count > 0;
        }
    }
}
