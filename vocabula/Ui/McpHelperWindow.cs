using System.Globalization;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Vocabula.Ai;
using Vocabula.Ai.Mcp;
using Vocabula.Core;
using Vocabula.Resources;

namespace Vocabula.Ui;

/// <summary>
/// The MCP Helper, over Settings › Assistant › MCP servers: the person names a server (or gives its address, its
/// documentation page or a configuration snippet); the helper looks it up in the official MCP Registry, asks the address
/// how it signs in (McpProbe), reads its documentation, has the AI model explain what to do in that product (when one is
/// set up), asks for the details still needed, and fills in the server's settings (SetupPlan.FillIn).  Ported from
/// multifariousStudio's MCP Helper (#22).
/// </summary>
public sealed class McpHelperWindow : Window
{
    private readonly AssistantSettings _assistant;
    private readonly TextBox _query;
    private readonly Button _lookUp;
    private readonly StackPanel _matchesPanel = new() { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 0, 10) };
    private readonly ListBox _matches;
    private readonly ChatText _explain = new() { Margin = new Thickness(0, 0, 0, 10) };
    private readonly DockPanel _explainHeader = new() { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 0, 4) };
    private readonly Button _copy;
    private readonly StackPanel _questionsPanel = new() { Visibility = Visibility.Collapsed };
    /// <summary>The questions asked about the steps and the helper's answers, as a conversation under the steps.</summary>
    private readonly StackPanel _conversation = new() { Margin = new Thickness(0, 4, 0, 0) };
    private readonly List<(string Question, string Answer)> _asked = new();
    private readonly StackPanel _askPanel = new() { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 10, 0, 0) };
    private readonly WrapPanel _suggestions = new() { Margin = new Thickness(0, 0, 0, 6) };
    private readonly Button _ask;
    private readonly ScrollViewer _scroll;
    private readonly TextBox _followUp;
    private readonly TextBlock _status;
    private readonly Button _fill;
    private readonly Dictionary<string, Func<string>> _answers = new();
    private readonly List<ChatTurn> _turns = new();
    private CancellationTokenSource? _cancel;
    private string _context = string.Empty;
    private string _notes = string.Empty;
    private string _steps = string.Empty;

    /// <summary>The choice being worked out (registry entry, probe, documentation, explanation).</summary>
    public Task Working { get; private set; } = Task.CompletedTask;

    /// <summary>The plan to fill in, once the person pressed Fill in the settings.</summary>
    public SetupPlan? Plan { get; private set; }

    /// <summary>The person's answers, by question key.</summary>
    public Dictionary<string, string> Answers { get; } = new();

    /// <summary>Weava was named or its address given (#110): Settings selects or adds the Weava server instead.</summary>
    public bool ChoseWeava { get; private set; }

    public McpHelperWindow(AssistantSettings assistant)
    {
        _assistant = assistant;
        Title = Strings.McpHelp_Title;
        Width = 820;
        Height = 700;
        MinWidth = 560;
        MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        UseLayoutRounding = true;
        UiKit.Typeface(this);
        this.Themed(BackgroundProperty, "Surface");
        this.Themed(ForegroundProperty, "Ink");
        ThemeManager.ApplyTitleBar(this);
        LanguageManager.Prepare(this);

        // Padding on a border rather than a margin, so the content starts at the window's edge (and pictures of it aren't cut).
        var root = new DockPanel();

        var top = new StackPanel();
        var heading = UiKit.Text(Strings.McpHelp_Title, "H3");
        heading.Margin = new Thickness(0, 0, 0, 6);
        top.Children.Add(heading);
        top.Children.Add(Note(Strings.McpHelp_Intro));
        var queryRow = new DockPanel { Margin = new Thickness(0, 10, 0, 4) };
        _lookUp = UiKit.Button("SecondaryButton", Strings.McpHelp_LookUp, async (_, _) => await LookUpAsync());
        _lookUp.MinWidth = 90;
        _lookUp.Margin = new Thickness(8, 0, 0, 0);
        _lookUp.IsDefault = true;
        DockPanel.SetDock(_lookUp, Dock.Right);
        queryRow.Children.Add(_lookUp);
        // Names, addresses and configuration snippets read left to right in any interface.
        _query = new TextBox { Padding = new Thickness(4, 3, 4, 3), AcceptsReturn = false }.LeftToRight();
        AutomationProperties.SetName(_query, Strings.McpHelp_QueryName);
        queryRow.Children.Add(_query);
        top.Children.Add(queryRow);
        top.Children.Add(Note(Strings.McpHelp_QueryHint));
        top.Children.Add(new Border { Height = 10 });
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top);

        var bottom = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        var close = UiKit.Button("SecondaryButton", Strings.Cl_Close, (_, _) => Close());
        close.MinWidth = 75;
        close.Margin = new Thickness(8, 0, 0, 0);
        close.IsCancel = true;
        _fill = UiKit.Button("PrimaryButton", Strings.McpHelp_Fill, (_, _) => FillIn(), icon: "Check");
        _fill.MinWidth = 140;
        _fill.IsEnabled = false;
        DockPanel.SetDock(close, Dock.Right);
        DockPanel.SetDock(_fill, Dock.Right);
        bottom.Children.Add(close);
        bottom.Children.Add(_fill);
        _status = new TextBlock { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        _status.Themed(TextBlock.ForegroundProperty, "Muted");
        AutomationProperties.SetLiveSetting(_status, AutomationLiveSetting.Polite);
        bottom.Children.Add(_status);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(bottom);

        // Asking about the steps: always on show above the buttons once the steps are written, with a few ready-made
        // questions; Enter asks, Shift+Enter starts a new line.
        var askHeader = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
        askHeader.Children.Add(new TextBlock { Text = Strings.McpHelp_AskTitle, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        var askHint = Note(Strings.McpHelp_AskHint);
        askHint.VerticalAlignment = VerticalAlignment.Center;
        askHint.Margin = new Thickness(8, 0, 0, 0);
        askHeader.Children.Add(askHint);
        _askPanel.Children.Add(askHeader);
        foreach (string suggestion in new[] { Strings.McpHelp_SuggestSimpler, Strings.McpHelp_SuggestWhere, Strings.McpHelp_SuggestSignIn })
        {
            var chip = UiKit.Button("GhostButton", suggestion, async (_, _) => await AskAsync(suggestion));
            chip.Margin = new Thickness(0, 0, 6, 4);
            chip.FontSize = 12;
            _suggestions.Children.Add(chip);
        }
        AutomationProperties.SetName(_suggestions, Strings.McpHelp_AskTitle);
        _askPanel.Children.Add(_suggestions);
        var askRow = new DockPanel();
        _ask = UiKit.Button("SecondaryButton", Strings.McpHelp_Ask, async (_, _) => await AskAsync(), icon: "Send");
        _ask.MinWidth = 80;
        _ask.Margin = new Thickness(8, 0, 0, 0);
        _ask.VerticalAlignment = VerticalAlignment.Bottom;
        DockPanel.SetDock(_ask, Dock.Right);
        askRow.Children.Add(_ask);
        _followUp = new TextBox
        {
            Padding = new Thickness(4, 3, 4, 3),
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            MinHeight = 46,
            MaxHeight = 110,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            ToolTip = Strings.McpHelp_EnterTip
        };
        AutomationProperties.SetName(_followUp, Strings.McpHelp_FollowUpName);
        _followUp.PreviewKeyDown += async (_, e) =>
        {
            if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Shift) == 0)
            {
                e.Handled = true;
                await AskAsync();
            }
        };
        askRow.Children.Add(_followUp);
        _askPanel.Children.Add(askRow);
        var line = new Border { Height = 1, Margin = new Thickness(0, 0, 0, 8) };
        line.Themed(Border.BackgroundProperty, "Border");
        _askPanel.Children.Insert(0, line);
        DockPanel.SetDock(_askPanel, Dock.Bottom);
        root.Children.Add(_askPanel);

        var body = new StackPanel();
        body.Children.Add(BuildWorkingPanel());
        _matchesPanel.Children.Add(new TextBlock { Text = Strings.McpHelp_WhichOne, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) });
        _matches = new ListBox { MaxHeight = 170, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetName(_matches, Strings.McpHelp_WhichOne);
        _matches.SelectionChanged += async (_, _) =>
        {
            if (_matches.SelectedItem is ListBoxItem { Tag: RegistryServer server })
                await (Working = ChooseAsync(server));
        };
        _matchesPanel.Children.Add(_matches);
        body.Children.Add(_matchesPanel);
        // "Instructions" with Copy instructions at its right, over the notes and steps.
        _copy = UiKit.Button("GhostButton", Strings.McpHelp_Copy, (_, _) => CopyInstructions(), icon: "Copy", tooltip: Strings.McpHelp_CopyTip);
        DockPanel.SetDock(_copy, Dock.Right);
        _explainHeader.Children.Add(_copy);
        _explainHeader.Children.Add(new TextBlock { Text = Strings.McpHelp_Instructions, FontSize = 15, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        body.Children.Add(_explainHeader);
        AutomationProperties.SetName(_explain, Strings.McpHelp_Instructions);
        body.Children.Add(_explain);
        body.Children.Add(_questionsPanel);
        body.Children.Add(_conversation);

        _scroll = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(0, 0, 6, 0), Focusable = false };
        root.Children.Add(_scroll);
        Content = new Border { Padding = new Thickness(20, 16, 20, 16), Child = root }.Themed(Border.BackgroundProperty, "Surface");
        Loaded += (_, _) => _query.Focus();
        Closed += (_, _) => _cancel?.Cancel();
        Zoom.Prepare(this);
        HelpWindow.Prepare(this, () => HelpTopics.Assistant + "#mcp-servers");
    }

    private static TextBlock Note(string text) =>
        new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 12 }.Themed(TextBlock.ForegroundProperty, "Muted");

    /// <summary>A button's words changed (Copied, Thinking…), its accessible name with them.</summary>
    private static void Relabel(Button button, string text, string? icon = null)
    {
        button.Content = icon is null ? text : UiKit.IconText(icon, text);
        AutomationProperties.SetName(button, text);
    }

    private bool HasModel => _assistant.HasKey && _assistant.Model.Trim().Length > 0;

    // ---- Working: the pulsing vocabula mark while the helper looks up, checks, reads and writes ---------

    private readonly Border _workingPanel = new() { Visibility = Visibility.Collapsed, Padding = new Thickness(12, 10, 12, 10), Margin = new Thickness(0, 0, 0, 12), CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1) };
    private readonly TextBlock _workingText = new() { FontSize = 14, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
    private readonly Image _workingPicture = new() { Width = 40, Height = 40, RenderTransformOrigin = new Point(0.5, 0.5) };
    private int _busy;

    private FrameworkElement BuildWorkingPanel()
    {
        _workingPanel.Themed(Border.BackgroundProperty, "BrandSoft");
        _workingPanel.Themed(Border.BorderBrushProperty, "Border");
        // The vocabula mark (TDD 5.1), which never mirrors.
        _workingPicture.Source = UiKit.Res<ImageSource>("IconImage");
        _workingPicture.FlowDirection = FlowDirection.LeftToRight;
        _workingPicture.RenderTransform = _workingScale;
        AutomationProperties.SetName(_workingPicture, Strings.McpHelp_PleaseWait);
        AutomationProperties.SetLiveSetting(_workingText, AutomationLiveSetting.Polite);
        // The animation runs only while the panel is on show.
        _workingPanel.IsVisibleChanged += (_, e) => Pulse((bool)e.NewValue);
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
        words.Children.Add(_workingText);
        words.Children.Add(Note(Strings.McpHelp_PleaseWait));
        var row = new DockPanel();
        DockPanel.SetDock(_workingPicture, Dock.Left);
        row.Children.Add(_workingPicture);
        row.Children.Add(words);
        _workingPanel.Child = row;
        return _workingPanel;
    }

    private readonly ScaleTransform _workingScale = new(1, 1);

    /// <summary>
    /// Starts or stops the pulse: slightly larger and brighter, then back, once a second.  Windows set to show fewer
    /// animations keeps the picture still.
    /// </summary>
    private void Pulse(bool on)
    {
        if (!on || !SystemParameters.ClientAreaAnimation)
        {
            _workingScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            _workingScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            _workingPicture.BeginAnimation(OpacityProperty, null);
            return;
        }
        var grow = new System.Windows.Media.Animation.DoubleAnimation(0.9, 1.08, TimeSpan.FromMilliseconds(500))
        { AutoReverse = true, RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever, EasingFunction = new System.Windows.Media.Animation.SineEase() };
        _workingScale.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
        _workingScale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
        _workingPicture.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0.55, 1, TimeSpan.FromMilliseconds(500))
        { AutoReverse = true, RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever });
    }

    /// <summary>Whether the status line holds a progress message ("Checking…"), which says nothing once the work is done.</summary>
    private bool _progress;

    /// <summary>Says what the helper is doing: in the working panel while it works, else in the status line.</summary>
    private void Status(string text, bool progress = false)
    {
        _status.Text = text;
        _progress = progress && text.Length > 0;
        if (_busy > 0 && text.Length > 0)
            _workingText.Text = text;
    }

    /// <summary>A progress message, cleared when the work ends.</summary>
    private void Progress(string text) => Status(text, progress: true);

    /// <summary>Starts a piece of work: the panel shows, Look up and Fill in wait.  Disposing it ends the work.</summary>
    private IDisposable Busy(string text)
    {
        _busy++;
        _workingText.Text = text;
        _workingPanel.Visibility = Visibility.Visible;
        _status.Text = string.Empty;
        _progress = false;
        _lookUp.IsEnabled = false;
        _fill.IsEnabled = false;
        // The wait cursor while it works; the helper stays usable (Close, scrolling), so the arrow with the hourglass.
        Cursor = Cursors.AppStarting;
        _workingPanel.BringIntoView();
        return new EndOfWork(this);
    }

    private sealed class EndOfWork(McpHelperWindow window) : IDisposable
    {
        private bool _done;

        public void Dispose()
        {
            if (_done)
                return;
            _done = true;
            if (--window._busy > 0)
                return;
            window._workingPanel.Visibility = Visibility.Collapsed;
            window.Cursor = null;
            // A progress message ("Checking…") left over says nothing once the work is done.
            if (window._progress)
            {
                window._status.Text = string.Empty;
                window._progress = false;
            }
            window._lookUp.IsEnabled = true;
            window._fill.IsEnabled = window._plan is { } plan && (plan.Url.Length > 0 || plan.Command.Length > 0);
        }
    }

    private CancellationToken Restart()
    {
        _cancel?.Cancel();
        _cancel = new CancellationTokenSource();
        return _cancel.Token;
    }

    private static string F(string format, params object?[] values) => string.Format(CultureInfo.CurrentCulture, format, values);

    // ---- Looking up ------------------------------------------------------------------------------------

    /// <summary>Looks a server up as if typed (check pictures).</summary>
    public Task LookUpAsync(string query)
    {
        _query.Text = query;
        return LookUpAsync();
    }

    private async Task LookUpAsync()
    {
        string query = _query.Text.Trim();
        if (query.Length == 0)
        {
            Status(Strings.McpHelp_TypeFirst);
            return;
        }
        var cancel = Restart();
        Reset();
        using var work = Busy(F(Strings.McpHelp_LookingUp, LanguageManager.Data(Shorten(query, 80))));
        try
        {
            using var http = McpOAuth.NewHttp();
            if (query.StartsWith('{') || query.Contains("\"mcpServers\"") || query.Contains("\"command\"") || query.Contains("\"url\""))
            {
                var plan = SetupPlan.FromConfig(query);
                if (plan == null)
                {
                    Status(Strings.McpHelp_BadConfig);
                    return;
                }
                if (plan.Transport == McpTransportKind.Http && plan.Url.Length > 0 && !plan.Url.Contains('{'))
                {
                    Progress(F(Strings.McpHelp_CheckingSignIn, LanguageManager.Data(plan.Url)));
                    plan.Apply(await McpProbe.ProbeAsync(http, plan.Url, cancel));
                }
                await ShowAsync(plan, "The person pasted this configuration:\n" + Shorten(query, 4000), null, cancel);
                return;
            }

            // Weava by name or address (#110): it has its own settings, so the helper hands it to Settings unprobed.
            if (query.Equals("Weava", StringComparison.OrdinalIgnoreCase) || McpPresets.IsWeava(query))
            {
                ChoseWeava = true;
                DialogResult = true;
                return;
            }
            if (Uri.TryCreate(query, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp))
            {
                Progress(F(Strings.McpHelp_Checking, LanguageManager.Data(uri.Host)));
                var probe = await McpProbe.ProbeAsync(http, query, cancel);
                if (probe.Kind != ProbeKind.NotMcp && probe.Kind != ProbeKind.Unreachable)
                {
                    var plan = SetupPlan.FromUrl(query);
                    plan.Apply(probe);
                    await ShowAsync(plan, $"The person gave the server's address {query}. vocabula's check: {probe.Kind}: {probe.Detail}", null, cancel);
                    return;
                }
                // A documentation page: read it, and let the model find the server's address in it.
                Progress(F(Strings.McpHelp_Reading, LanguageManager.Data(uri.Host)));
                string? docs = await McpDocs.FetchAsync(http, query, cancel);
                await FromDocumentationAsync(http, query, docs, $"The person gave this page: {query} ({probe.Detail})", cancel);
                return;
            }

            Progress(F(Strings.McpHelp_LookingUpRegistry, LanguageManager.Data(query)));
            List<RegistryServer> found;
            try
            {
                found = await McpRegistry.FindAsync(http, query, cancel);
            }
            catch (Exception ex) when (ex is McpException or HttpRequestException or System.Text.Json.JsonException)
            {
                found = new List<RegistryServer>();
                Status(F(Strings.McpHelp_RegistryUnreachable, ex.Message));
            }
            var ranked = McpRegistry.Rank(found, query);
            if (ranked.Count == 0)
            {
                await FromDocumentationAsync(http, null, null, $"The person asked for \"{query}\", which isn't in the MCP Registry.", cancel);
                return;
            }
            ShowMatches(ranked);
            _matchesPanel.Visibility = ranked.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
            Status(ranked.Count > 1 ? F(Strings.McpHelp_Matches, ranked.Count) : string.Empty);
            _matches.SelectedIndex = 0;
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>The registry's servers to choose from: name, kind and id, with the description under them.</summary>
    private void ShowMatches(IReadOnlyList<RegistryServer> servers)
    {
        _matches.Items.Clear();
        foreach (var server in servers)
        {
            var direction = LanguageManager.DirectionOfText(server.DisplayName, LanguageManager.Direction);
            var title = new TextBlock().InDirection(direction);
            title.Inlines.Add(new Run(server.DisplayName) { FontWeight = FontWeights.SemiBold });
            title.Inlines.Add(new Run("  ·  " + KindOf(server) + "  ·  "));
            var id = new Run(server.Name);
            id.SetResourceReference(TextElement.ForegroundProperty, "Muted");
            title.Inlines.Add(id);
            var description = new TextBlock { Text = server.Description, TextWrapping = TextWrapping.Wrap, FontSize = 12 }
                .InDirection(LanguageManager.DirectionOfText(server.Description, direction)).Themed(TextBlock.ForegroundProperty, "Muted");
            var item = new ListBoxItem { Tag = server, Content = new StackPanel { Margin = new Thickness(2, 3, 2, 3), Children = { title, description } } };
            AutomationProperties.SetName(item, server.DisplayName);
            _matches.Items.Add(item);
        }
    }

    /// <summary>"Web address" or the package kind, for the list.</summary>
    private static string KindOf(RegistryServer server) =>
        server.Remotes.Count > 0 ? Strings.McpHelp_KindWeb
        : server.Packages.Count > 0 ? F(Strings.McpHelp_KindPackage, server.Packages[0].RegistryType)
        : Strings.McpHelp_KindNone;

    private async Task ChooseAsync(RegistryServer server)
    {
        var cancel = Restart();
        using var work = Busy(F(Strings.McpHelp_GettingReady, LanguageManager.Data(server.DisplayName)));
        try
        {
            using var http = McpOAuth.NewHttp();
            var plan = SetupPlan.FromRegistry(server);
            string company = _query.Text.Trim();
            if (company.Length > 0 && company.All(c => char.IsLetterOrDigit(c) || c is '-' or ' ') && !server.IsFrom(company))
                plan.Notes.Insert(0, F(Strings.McpHelp_NotPublisher, LanguageManager.Data(server.Publisher), LanguageManager.Data(company)));
            if (plan.Transport == McpTransportKind.Http && plan.Url.Length > 0 && !plan.Url.Contains('{'))
            {
                Progress(F(Strings.McpHelp_CheckingSignIn, LanguageManager.Data(new Uri(plan.Url).Host)));
                plan.Apply(await McpProbe.ProbeAsync(http, plan.Url, cancel));
            }
            Progress(Strings.McpHelp_ReadingDocs);
            var docs = new StringBuilder();
            foreach (var url in new[] { server.WebsiteUrl, McpDocs.ReadmeUrl(server.RepositoryUrl, server.RepositorySubfolder) }.Where(u => u != null).Distinct())
            {
                if (await McpDocs.FetchAsync(http, url!, cancel) is { Length: > 0 } text)
                    docs.Append("Documentation from ").Append(url).AppendLine(":").AppendLine(text).AppendLine();
            }
            string entry = $"MCP Registry entry {server.Name} {server.Version}: {server.DisplayName}. {server.Description}" +
                           (server.WebsiteUrl != null ? $" Website: {server.WebsiteUrl}." : string.Empty) +
                           (server.RepositoryUrl != null ? $" Repository: {server.RepositoryUrl}." : string.Empty);
            await ShowAsync(plan, entry, docs.Length > 0 ? docs.ToString() : null, cancel);
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>
    /// No registry entry or a documentation page: the model (when set up) reads what there is and names the server's
    /// address on an "ADDRESS:" line, which is only used once the address answers as an MCP server.
    /// </summary>
    private async Task FromDocumentationAsync(HttpClient http, string? page, string? docs, string what, CancellationToken cancel)
    {
        if (!HasModel)
        {
            _notes = page != null ? Strings.McpHelp_NotFoundAtAddress : Strings.McpHelp_NotFound;
            _explain.Markdown = _notes;
            Status(string.Empty);
            return;
        }
        Progress(Strings.McpHelp_FindingOut);
        string prompt = what + (docs != null ? "\n\nThe page says:\n" + docs : string.Empty) +
                        "\n\nIf you know or the page says the MCP server's address (Streamable HTTP, often ending in /mcp), put it alone on the first line as 'ADDRESS: https://...'; otherwise write 'ADDRESS: unknown'. " +
                        "If it's a program to run instead, put the command on the first line as 'COMMAND: npx -y package' or similar. Then explain as usual.";
        string answer = await AskModelAsync(prompt, cancel);
        var address = Regex.Match(answer, @"^ADDRESS:\s*(https?://\S+)", RegexOptions.Multiline);
        var command = Regex.Match(answer, @"^COMMAND:\s*(.+)$", RegexOptions.Multiline);
        string text = Regex.Replace(answer, @"^(ADDRESS|COMMAND):.*\r?\n?", string.Empty, RegexOptions.Multiline).Trim();
        SetupPlan? plan = null;
        if (address.Success)
        {
            string url = address.Groups[1].Value.TrimEnd('.', ')');
            var probe = await McpProbe.ProbeAsync(http, url, cancel);
            if (probe.Kind is not (ProbeKind.NotMcp or ProbeKind.Unreachable))
            {
                plan = SetupPlan.FromUrl(url);
                plan.Apply(probe);
                plan.Notes.Insert(0, Strings.McpHelp_ModelNamedAddress);
            }
            else
            {
                text = "(" + F(Strings.McpHelp_SuggestedDidntAnswer, LanguageManager.Data(url), probe.Detail) + ")\n\n" + text;
            }
        }
        else if (command.Success)
        {
            var parts = command.Groups[1].Value.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            plan = new SetupPlan { Name = _query.Text.Trim(), Source = Strings.McpHelp_SuggestedSource, Transport = McpTransportKind.Stdio, Command = parts[0] };
            plan.Arguments.AddRange(parts.Skip(1));
            plan.Notes.Add(F(Strings.McpHelp_RunsHere, LanguageManager.Data(command.Groups[1].Value.Trim())));
            plan.Notes.Add(SetupPlan.Prerequisite(parts[0]));
        }
        if (plan != null)
        {
            ShowPlan(plan);
            _steps = text;
            Render();
        }
        else
        {
            _explain.Markdown = text;
            Status(Strings.McpHelp_NoAddress);
        }
        _askPanel.Visibility = Visibility.Visible;
    }

    // ---- Showing the plan ---------------------------------------------------------------------------------

    private void Reset()
    {
        Plan = null;
        _fill.IsEnabled = false;
        _matches.Items.Clear();
        _matchesPanel.Visibility = Visibility.Collapsed;
        _questionsPanel.Children.Clear();
        _questionsPanel.Visibility = Visibility.Collapsed;
        _askPanel.Visibility = Visibility.Collapsed;
        _explainHeader.Visibility = Visibility.Collapsed;
        _explain.Markdown = string.Empty;
        _conversation.Children.Clear();
        _asked.Clear();
        _turns.Clear();
        _answers.Clear();
        _notes = _steps = string.Empty;
    }

    private SetupPlan? _plan;

    private async Task ShowAsync(SetupPlan plan, string context, string? docs, CancellationToken cancel)
    {
        ShowPlan(plan);
        _context = context + "\n\nWhat vocabula will fill in:\n" + plan.Describe() + (docs != null ? "\n\n" + docs : string.Empty);
        _turns.Clear();
        if (!HasModel)
        {
            _steps = Strings.McpHelp_SetUpModel;
            Render();
            Status(plan.Questions.Count > 0 ? Strings.McpHelp_AnswerThenFill : Strings.McpHelp_PressFill);
            return;
        }
        Progress(Strings.McpHelp_WritingSteps);
        _steps = Strings.McpHelp_WritingStepsBody;
        Render();
        _steps = await AskModelAsync(_context, cancel);
        Render();
        _askPanel.Visibility = Visibility.Visible;
        Status(plan.Questions.Count > 0 ? Strings.McpHelp_AnswerThenFill : Strings.McpHelp_PressFill);
    }

    private void ShowPlan(SetupPlan plan)
    {
        _plan = plan;
        var notes = new StringBuilder();
        notes.Append("**").Append(plan.Name).Append("** · ").Append(plan.Source).AppendLine().AppendLine();
        foreach (string note in plan.Notes)
            notes.Append("- ").AppendLine(note);
        if (plan.BrowserSignIn)
            notes.Append("- ").AppendLine(F(Strings.McpHelp_Callback, "`" + McpOAuthSettings.DefaultCallback + "`"));
        _notes = notes.ToString();
        BuildQuestions(plan);
        // While the helper is still working, Fill in waits for it (the end of the work turns it on).
        if (_busy == 0)
            _fill.IsEnabled = plan.Url.Length > 0 || plan.Command.Length > 0;
        Render();
    }

    private void Render()
    {
        _explain.Markdown = _notes + (_steps.Length > 0 ? "\n**" + Strings.McpHelp_WhatToDo + "**\n\n" + _steps : string.Empty);
        _explainHeader.Visibility = _notes.Length > 0 || _steps.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>
    /// Copy instructions: the server's notes, the steps and every question with its answer, as Markdown turned into HTML
    /// and plain text (ChatText.CopyFormatted, as the Assistant's Copy button), to keep as a reference elsewhere.
    /// </summary>
    private void CopyInstructions()
    {
        var text = new StringBuilder();
        text.Append("**").Append(_plan is { Name.Length: > 0 } plan ? F(Strings.McpHelp_CopyHeading, plan.Name) : Strings.McpHelp_CopyHeadingNoName).AppendLine("**").AppendLine();
        text.Append(_notes);
        if (_steps.Length > 0)
            text.AppendLine().Append("**").Append(Strings.McpHelp_WhatToDo).AppendLine("**").AppendLine().AppendLine(_steps);
        foreach (var (question, answer) in _asked)
            text.AppendLine().Append("**").Append(Strings.McpHelp_CopyQuestion).Append("** ").AppendLine(question).AppendLine().AppendLine(answer);
        try
        {
            ChatText.CopyFormatted(text.ToString());
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            // Another program has the clipboard open.
            Status(Strings.McpHelp_ClipboardBusy);
            return;
        }
        Relabel(_copy, Strings.Asst_Copied, "Copy");
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        timer.Tick += (_, _) => { Relabel(_copy, Strings.McpHelp_Copy, "Copy"); timer.Stop(); };
        timer.Start();
        Status(Strings.McpHelp_Copied);
    }

    /// <summary>A question in the conversation: at the end of the line, in the brand's soft colour.</summary>
    private static Border QuestionBubble(string question)
    {
        var bubble = new Border
        {
            Child = new TextBlock { Text = question, TextWrapping = TextWrapping.Wrap, FlowDirection = LanguageManager.DirectionOfMost(question) },
            Padding = new Thickness(10, 6, 10, 6),
            CornerRadius = new CornerRadius(8, 8, 2, 8),
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Right,
            MaxWidth = 560,
            Margin = new Thickness(60, 8, 0, 4)
        };
        bubble.Themed(Border.BackgroundProperty, "BrandSoft");
        bubble.Themed(Border.BorderBrushProperty, "Border");
        return bubble;
    }

    /// <summary>An answer in the conversation: at the start of the line, in a bordered card, with simple Markdown.</summary>
    private static Border AnswerBubble(string markdown)
    {
        var answer = new ChatText { Markdown = markdown };
        AutomationProperties.SetName(answer, Strings.McpHelp_AnswerName);
        var bubble = new Border
        {
            Child = answer,
            Padding = new Thickness(10, 6, 10, 4),
            CornerRadius = new CornerRadius(8, 8, 8, 2),
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 0, 60, 4)
        };
        bubble.Themed(Border.BackgroundProperty, "SurfaceAlt");
        bubble.Themed(Border.BorderBrushProperty, "Border");
        return bubble;
    }

    private void ScrollToEnd() => Dispatcher.BeginInvoke(_scroll.ScrollToEnd, System.Windows.Threading.DispatcherPriority.Loaded);

    private void BuildQuestions(SetupPlan plan)
    {
        _questionsPanel.Children.Clear();
        _answers.Clear();
        if (plan.Questions.Count == 0)
        {
            _questionsPanel.Visibility = Visibility.Collapsed;
            return;
        }
        _questionsPanel.Visibility = Visibility.Visible;
        _questionsPanel.Children.Add(new TextBlock { Text = Strings.McpHelp_DetailsToEnter, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 6, 0, 6) });
        foreach (var question in plan.Questions)
        {
            var grid = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(200) });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            string label = question.Required ? question.Label : F(Strings.McpHelp_Optional, question.Label);
            grid.Children.Add(new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 8, 0) });
            var field = new StackPanel();
            // Keys, tokens, addresses and identifiers read left to right in any interface.
            if (question.Secret)
            {
                var box = new PasswordBox { Padding = new Thickness(3, 2, 3, 2), Password = question.Default ?? string.Empty }.LeftToRight();
                AutomationProperties.SetName(box, label);
                _answers[question.Key] = () => box.Password;
                field.Children.Add(box);
            }
            else
            {
                var box = new TextBox { Padding = new Thickness(3, 2, 3, 2), Text = question.Default ?? string.Empty }.LeftToRight();
                AutomationProperties.SetName(box, label);
                _answers[question.Key] = () => box.Text;
                field.Children.Add(box);
            }
            if (question.Help != null)
            {
                var help = Note(question.Secret ? F(Strings.McpHelp_HelpEncrypted, question.Help) : question.Help);
                help.Margin = new Thickness(0, 2, 0, 0);
                field.Children.Add(help);
            }
            Grid.SetColumn(field, 1);
            grid.Children.Add(field);
            _questionsPanel.Children.Add(grid);
        }
    }

    // ---- The AI model -------------------------------------------------------------------------------------

    private async Task<string> AskModelAsync(string message, CancellationToken cancel)
    {
        // Reasoning models (gpt-5, o-series) spend part of the allowance thinking, so at least 8000 tokens.
        var options = _assistant.ProviderOptions(Math.Clamp(Math.Max(8000, _assistant.MaxTokens), 256, 64000));
        var provider = ChatProviders.Create(options);
        _turns.Add(new UserTurn(message));
        try
        {
            var reply = await provider.CompleteAsync(McpDocs.ExplainPrompt, _turns, Array.Empty<ToolSpec>(), cancel);
            Log.Info(reply.Stats is { } stats ? $"MCP Helper, {options.Model}: {stats}" : $"MCP Helper, {options.Model}: {reply.Usage}");
            Status(string.Empty);
            if (reply.Text.Trim().Length == 0)
            {
                // An empty reply isn't kept: the model services refuse one in the conversation.
                return reply.StopReason is "length" or "max_tokens" ? Strings.McpHelp_OutOfRoom : Strings.McpHelp_NoAnswer;
            }
            _turns.Add(new AssistantTurn(reply.Text, Array.Empty<ToolCall>()));
            return reply.Text.Trim();
        }
        catch (ChatException ex)
        {
            _turns.RemoveAt(_turns.Count - 1);
            Status(F(Strings.McpHelp_ModelFailed, ex.Message));
            return Strings.McpHelp_ModelFailedNotes;
        }
    }

    private bool _asking;

    /// <summary>
    /// Asks the AI model about the steps: the question and, once it comes, the answer join the conversation under the
    /// steps (the steps themselves stay as written), with "Thinking…" in its place meanwhile.
    /// </summary>
    private async Task AskAsync(string? asked = null)
    {
        string question = (asked ?? _followUp.Text).Trim();
        if (question.Length == 0 || !HasModel || _turns.Count == 0 || _asking)
            return;
        _asking = true;
        if (asked == null)
            _followUp.Clear();
        _ask.IsEnabled = false;
        Relabel(_ask, Strings.Asst_Thinking, "Send");
        _suggestions.IsEnabled = false;
        _conversation.Children.Add(QuestionBubble(question));
        var thinking = AnswerBubble(Strings.McpHelp_ThinkingAbout);
        _conversation.Children.Add(thinking);
        ScrollToEnd();
        try
        {
            string answer = await AskModelAsync(question, _cancel?.Token ?? CancellationToken.None);
            _conversation.Children.Remove(thinking);
            _conversation.Children.Add(AnswerBubble(answer));
            _asked.Add((question, answer));
            ScrollToEnd();
        }
        catch (OperationCanceledException)
        {
            // A new look-up or closing the window stopped it.
            _conversation.Children.Remove(thinking);
            if (_turns.Count > 0 && _turns[^1] is UserTurn { } last && last.Text == question)
                _turns.RemoveAt(_turns.Count - 1);
        }
        finally
        {
            _asking = false;
            _ask.IsEnabled = true;
            Relabel(_ask, Strings.McpHelp_Ask, "Send");
            _suggestions.IsEnabled = true;
            if (IsVisible)
                _followUp.Focus();
        }
    }

    // ---- Filling in ---------------------------------------------------------------------------------------------

    private void FillIn()
    {
        if (_plan is not { } plan)
            return;
        Answers.Clear();
        foreach (var (key, read) in _answers)
            Answers[key] = read();
        var missing = plan.Missing(Answers);
        if (missing.Count > 0)
        {
            Status(F(Strings.McpHelp_StillNeeded, string.Join(", ", missing.Select(q => q.Label))));
            return;
        }
        Plan = plan;
        DialogResult = true;
    }

    private static string Shorten(string text, int length) => text.Length <= length ? text : text[..length] + "…";
}
