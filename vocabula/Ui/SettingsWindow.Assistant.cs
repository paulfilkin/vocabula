using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Vocabula.Ai;
using Vocabula.Core;
using Vocabula.Resources;

namespace Vocabula.Ui;

/// <summary>
/// Settings › Assistant and Settings › Other programs (TDD 12): the AI service, model, key, limits and the tools'
/// policies; and vocabula's MCP server for other programs on this computer.  Everything here is a working copy kept by
/// OK, except starting and stopping Ollama, which happens at once.
/// </summary>
public sealed partial class SettingsWindow
{
    private readonly IReadOnlyList<AssistantTool> _assistantTools;
    private readonly OllamaServer? _ollama;

    private readonly ComboBox _provider = new() { Width = 320, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly ComboBox _endpoint = new() { IsEditable = true, Width = 420, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly ComboBox _model = new() { IsEditable = true, Width = 320, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly PasswordBox _apiKey = new() { Width = 320, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBlock _keyMask = new();
    private readonly TextBlock _keyState = new() { FontSize = 12, Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _modelState = new() { FontSize = 12, Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _testResult = new() { FontSize = 12, Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap };
    private readonly StackPanel _endpointRow = new();
    private readonly StackPanel _keyRow = new();
    private readonly StackPanel _ollamaRow = new();
    private readonly TextBox _ollamaContext = new() { Width = 120, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly CheckBox _ollamaThink = new() { Content = Strings.Asst_OllamaThink };
    private readonly CheckBox _ollamaAutoStart = new() { Content = Strings.Asst_OllamaAutoStart };
    private readonly TextBlock _ollamaState = new() { FontSize = 12, Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap };
    private readonly TextBox _maxTokens = new() { Width = 120, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBox _maxSteps = new() { Width = 120, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBox _instructions = new() { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 70, MaxHeight = 160, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly CheckBox _skipApprovals = new() { Content = Strings.Asst_SkipApprovals };

    // Costs (#16): the chosen model's prices, the currency and the spending limit for a term extraction run.
    private readonly TextBox _priceInput = new() { Width = 110, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBox _priceOutput = new() { Width = 110, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBox _priceCached = new() { Width = 110, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBox _currency = new() { Width = 110, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBox _extractionLimit = new() { Width = 110, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBlock _pricesLabel = new() { FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 12, 0, 4), TextWrapping = TextWrapping.Wrap };
    private readonly StackPanel _pricesRow = new();
    private readonly TextBlock _pricesLocal = new() { FontSize = 12, Margin = new Thickness(0, 12, 0, 0), TextWrapping = TextWrapping.Wrap, Text = Strings.Asst_PriceLocal };

    /// <summary>Prices as edited here, by model, kept by OK; the boxes show those of <see cref="_priceKey"/>.</summary>
    private readonly Dictionary<string, ModelPrice> _prices = [];
    private string _priceKey = "";
    private readonly Dictionary<string, ComboBox> _policies = [];

    /// <summary>Keys typed or removed here, by provider, kept by OK (null: removed).</summary>
    private readonly Dictionary<ModelProvider, string?> _apiKeys = [];

    private readonly CheckBox _serverOn = new() { Content = Strings.Opt_ServerOn };
    private readonly TextBox _serverPort = new() { Width = 120, HorizontalAlignment = HorizontalAlignment.Left };

    /// <summary>The token as it will be saved (plain), made when the server is first switched on.</summary>
    private string _serverToken = "";

    private ModelProvider SelectedProvider => _provider.SelectedItem is ComboBoxItem { Tag: ModelProvider p } ? p : ModelProvider.Anthropic;

    private string EndpointText => _endpoint.Text.Trim();

    private FrameworkElement AssistantPage()
    {
        var a = _settings.Assistant;
        foreach (var (provider, name) in new[] { (ModelProvider.Anthropic, "Anthropic"), (ModelProvider.OpenAI, "OpenAI"), (ModelProvider.OpenAICompatible, Strings.Asst_ProviderCompatible) })
            _provider.Items.Add(new ComboBoxItem { Content = name, Tag = provider });
        _provider.SelectedItem = _provider.Items.Cast<ComboBoxItem>().First(i => (ModelProvider)i.Tag == a.Provider);
        AutomationProperties.SetName(_provider, Strings.Asst_Provider);
        foreach (var (name, address) in ChatProviders.SuggestedEndpoints)
            _endpoint.Items.Add(new ComboBoxItem { Content = $"{name}  ·  {address}", Tag = address });
        _endpoint.Text = a.Endpoint;
        // Choosing a suggestion puts its address in the box, not the name.
        _endpoint.SelectionChanged += (_, _) =>
        {
            if (_endpoint.SelectedItem is ComboBoxItem { Tag: string address })
                Dispatcher.BeginInvoke(() => { _endpoint.SelectedItem = null; _endpoint.Text = address; ProviderChanged(); });
        };
        _endpoint.LostKeyboardFocus += (_, _) => ProviderChanged();
        _endpoint.FlowDirection = FlowDirection.LeftToRight;
        AutomationProperties.SetName(_endpoint, Strings.Asst_Endpoint);
        _model.Text = a.Model;
        _model.FlowDirection = FlowDirection.LeftToRight;
        AutomationProperties.SetName(_model, Strings.Asst_Model);
        AutomationProperties.SetName(_apiKey, Strings.Asst_ApiKey);
        _apiKey.PasswordChanged += (_, _) => { if (_apiKey.Password.Length > 0) _apiKeys[SelectedProvider] = _apiKey.Password; ShowKeyState(); };
        _provider.SelectionChanged += (_, _) => ProviderChanged();

        _maxTokens.Text = a.MaxTokens.ToString(CultureInfo.CurrentCulture);
        AutomationProperties.SetName(_maxTokens, Strings.Asst_MaxTokens);
        _maxSteps.Text = a.MaxSteps.ToString(CultureInfo.CurrentCulture);
        AutomationProperties.SetName(_maxSteps, Strings.Asst_MaxSteps);
        _instructions.Text = a.Instructions;
        AutomationProperties.SetName(_instructions, Strings.Asst_Instructions);
        _skipApprovals.IsChecked = a.SkipApprovals;
        _ollamaContext.Text = a.OllamaContext.ToString(CultureInfo.CurrentCulture);
        AutomationProperties.SetName(_ollamaContext, Strings.Asst_OllamaContext);
        _ollamaThink.IsChecked = a.OllamaThink;
        _ollamaAutoStart.IsChecked = a.AutoStartOllama;
        foreach (var (key, price) in a.Prices)
            _prices[key] = new ModelPrice { Input = price.Input, Output = price.Output, CachedInput = price.CachedInput };
        _currency.Text = a.Currency;
        _extractionLimit.Text = a.ExtractionLimit?.ToString(CultureInfo.CurrentCulture) ?? "";
        foreach (var (box, name) in new[] { (_priceInput, Strings.Asst_PriceInput), (_priceOutput, Strings.Asst_PriceOutput), (_priceCached, Strings.Asst_PriceCached),
                     (_currency, Strings.Asst_Currency), (_extractionLimit, Strings.Asst_ExtractionLimit) })
            AutomationProperties.SetName(box, name);
        // The prices follow the model typed or chosen.
        _model.LostKeyboardFocus += (_, _) => ShowPrices();
        _model.SelectionChanged += (_, _) => Dispatcher.BeginInvoke(ShowPrices);

        var page = new StackPanel { Margin = new Thickness(4, 0, 4, 4) };
        page.Children.Add(Note(Strings.Asst_WhatIsSent, above: 0));

        page.Children.Add(Label(Strings.Asst_Provider, 14));
        page.Children.Add(_provider);

        _endpointRow.Children.Add(Label(Strings.Asst_Endpoint, 12));
        _endpointRow.Children.Add(_endpoint);
        _endpointRow.Children.Add(Note(Strings.Asst_EndpointHint, above: 4));
        page.Children.Add(_endpointRow);

        _keyRow.Children.Add(Label(Strings.Asst_ApiKey, 12));
        var keyLine = new StackPanel { Orientation = Orientation.Horizontal };
        keyLine.Children.Add(UiKit.SecretBox(_apiKey, _keyMask));
        var remove = UiKit.Button("GhostButton", Strings.Asst_RemoveKey, (_, _) => { _apiKey.Clear(); _apiKeys[SelectedProvider] = null; ShowKeyState(); });
        remove.Margin = new Thickness(8, 0, 0, 0);
        keyLine.Children.Add(remove);
        _keyRow.Children.Add(keyLine);
        _keyRow.Children.Add(_keyState.Themed(TextBlock.ForegroundProperty, "Muted"));
        page.Children.Add(_keyRow);

        page.Children.Add(Label(Strings.Asst_Model, 12));
        var modelLine = new StackPanel { Orientation = Orientation.Horizontal };
        modelLine.Children.Add(_model);
        var list = UiKit.Button("GhostButton", Strings.Asst_ListModels, async (_, _) => await ListModels());
        list.Margin = new Thickness(8, 0, 0, 0);
        modelLine.Children.Add(list);
        page.Children.Add(modelLine);
        page.Children.Add(_modelState.Themed(TextBlock.ForegroundProperty, "Muted"));

        var test = UiKit.Button("SecondaryButton", Strings.Asst_Test, async (_, _) => await TestModel(), tooltip: Strings.Asst_TestTip);
        test.HorizontalAlignment = HorizontalAlignment.Left;
        test.Margin = new Thickness(0, 10, 0, 0);
        test.IsEnabled = !_settings.ReadOnly;
        page.Children.Add(test);
        page.Children.Add(_testResult.Themed(TextBlock.ForegroundProperty, "Muted"));

        // Ollama on this computer: the context it gives the model, thinking, and starting it.
        _ollamaRow.Children.Add(Label(Strings.Asst_OllamaContext, 14));
        _ollamaRow.Children.Add(_ollamaContext);
        _ollamaRow.Children.Add(Note(Strings.Asst_OllamaContextHint, above: 4));
        _ollamaThink.Margin = new Thickness(0, 10, 0, 0);
        _ollamaRow.Children.Add(_ollamaThink);
        _ollamaAutoStart.Margin = new Thickness(0, 6, 0, 0);
        _ollamaRow.Children.Add(_ollamaAutoStart);
        var start = UiKit.Button("SecondaryButton", Strings.Asst_OllamaStart, async (_, _) => await StartOrStopOllama());
        start.HorizontalAlignment = HorizontalAlignment.Left;
        start.Margin = new Thickness(0, 10, 0, 0);
        start.IsEnabled = !_settings.ReadOnly && _ollama is not null;
        _ollamaRow.Children.Add(start);
        _ollamaRow.Children.Add(_ollamaState.Themed(TextBlock.ForegroundProperty, "Muted"));
        _ollamaRow.Children.Add(Note(Strings.Asst_OllamaStopsHint, above: 6));
        page.Children.Add(_ollamaRow);

        // Costs: the chosen model's prices (none for a model on this computer), the currency and the limit for a run.
        page.Children.Add(Label(Strings.Asst_CostHeader, 16));
        page.Children.Add(Note(Strings.Asst_CostHint, above: 0));
        _pricesRow.Children.Add(_pricesLabel.Themed(TextBlock.ForegroundProperty, "Ink"));
        var prices = new WrapPanel();
        foreach (var (box, name) in new[] { (_priceInput, Strings.Asst_PriceInput), (_priceOutput, Strings.Asst_PriceOutput), (_priceCached, Strings.Asst_PriceCached) })
        {
            var cell = new StackPanel { Margin = new Thickness(0, 0, 16, 0) };
            cell.Children.Add(Note(name, above: 0));
            cell.Children.Add(box);
            prices.Children.Add(cell);
        }
        _pricesRow.Children.Add(prices);
        page.Children.Add(_pricesRow);
        page.Children.Add(_pricesLocal.Themed(TextBlock.ForegroundProperty, "Muted"));
        page.Children.Add(Label(Strings.Asst_Currency, 12));
        page.Children.Add(_currency);
        page.Children.Add(Note(Strings.Asst_CurrencyHint, above: 4));
        page.Children.Add(Label(Strings.Asst_ExtractionLimit, 12));
        page.Children.Add(_extractionLimit);
        page.Children.Add(Note(Strings.Asst_ExtractionLimitHint, above: 4));

        page.Children.Add(Label(Strings.Asst_MaxTokens, 16));
        page.Children.Add(_maxTokens);
        page.Children.Add(Note(Strings.Asst_MaxTokensHint, above: 4));
        page.Children.Add(Label(Strings.Asst_MaxSteps, 12));
        page.Children.Add(_maxSteps);
        page.Children.Add(Note(Strings.Asst_MaxStepsHint, above: 4));
        page.Children.Add(Label(Strings.Asst_Instructions, 12));
        page.Children.Add(_instructions);
        page.Children.Add(Note(Strings.Asst_InstructionsHint, above: 4));

        page.Children.Add(Label(Strings.Asst_ToolsHeader, 16));
        page.Children.Add(Note(Strings.Asst_ToolsHint, above: 0));
        _skipApprovals.Margin = new Thickness(0, 8, 0, 8);
        page.Children.Add(_skipApprovals);
        var tools = new Grid();
        tools.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        tools.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        foreach (var tool in _assistantTools)
        {
            tools.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var row = tools.RowDefinitions.Count - 1;
            var name = new TextBlock { Text = tool.Title(), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 3, 12, 3), TextWrapping = TextWrapping.Wrap };
            Grid.SetRow(name, row);
            tools.Children.Add(name);
            var policy = new ComboBox { Width = 150, Margin = new Thickness(0, 3, 0, 3) };
            // A tool that always asks can't be allowed without asking (TDD 12).
            policy.Items.Add(new ComboBoxItem { Content = tool.AlwaysAsks ? Strings.Asst_PolicyAlwaysAsk : Strings.Asst_PolicyAsk, Tag = ToolPolicy.Ask });
            if (!tool.AlwaysAsks) policy.Items.Insert(0, new ComboBoxItem { Content = Strings.Asst_PolicyAllow, Tag = ToolPolicy.Allow });
            policy.Items.Add(new ComboBoxItem { Content = Strings.Asst_PolicyOff, Tag = ToolPolicy.Off });
            var current = a.ToolPolicies.TryGetValue(tool.Name, out var p) ? p : tool.Default;
            if (tool.AlwaysAsks && current == ToolPolicy.Allow) current = ToolPolicy.Ask;
            policy.SelectedItem = policy.Items.Cast<ComboBoxItem>().First(i => (ToolPolicy)i.Tag == current);
            AutomationProperties.SetName(policy, tool.Title());
            Grid.SetRow(policy, row);
            Grid.SetColumn(policy, 1);
            tools.Children.Add(policy);
            _policies[tool.Name] = policy;
        }
        page.Children.Add(tools);

        ProviderChanged();
        return page;
    }

    /// <summary>The service changed (or its address): the address and key rows, the model and the Ollama options follow.</summary>
    private void ProviderChanged()
    {
        var provider = SelectedProvider;
        _endpointRow.Visibility = provider == ModelProvider.OpenAICompatible ? Visibility.Visible : Visibility.Collapsed;
        var local = ChatProviders.IsLocal(provider, EndpointText);
        _keyRow.Visibility = local ? Visibility.Collapsed : Visibility.Visible;
        _ollamaRow.Visibility = OllamaServer.IsOllamaEndpoint(provider, EndpointText) ? Visibility.Visible : Visibility.Collapsed;
        _apiKey.Clear();
        ShowKeyState();
        _model.Items.Clear();
        foreach (var m in ChatProviders.SuggestedModels(provider)) _model.Items.Add(m);
        if (_model.Text.Trim().Length == 0 || (provider != _settings.Assistant.Provider && !ChatProviders.SuggestedModels(provider).Contains(_model.Text.Trim())))
            _model.Text = provider == _settings.Assistant.Provider ? _settings.Assistant.Model : ChatProviders.DefaultModel(provider);
        _modelState.Text = Strings.Asst_ModelHint;
        ShowPrices();
        _ = ShowOllamaState();
    }

    /// <summary>
    /// The price boxes for the service and model chosen now: what was typed for the model shown before is kept first.
    /// A model on this computer has no prices.
    /// </summary>
    private void ShowPrices()
    {
        KeepPrices();
        var local = ChatProviders.IsLocal(SelectedProvider, EndpointText);
        _pricesRow.Visibility = local ? Visibility.Collapsed : Visibility.Visible;
        _pricesLocal.Visibility = local ? Visibility.Visible : Visibility.Collapsed;
        var model = _model.Text.Trim();
        _priceKey = local || model.Length == 0 ? "" : AssistantSettings.PriceKey(SelectedProvider, model);
        _pricesLabel.Text = string.Format(Strings.Asst_PriceFor, LanguageManager.Data(model));
        _prices.TryGetValue(_priceKey, out var price);
        _priceInput.Text = Number(price?.Input);
        _priceOutput.Text = Number(price?.Output);
        _priceCached.Text = Number(price?.CachedInput);
    }

    private static string Number(decimal? value) => value?.ToString(CultureInfo.CurrentCulture) ?? "";

    /// <summary>A price as typed, or null when the box is empty or isn't a number of 0 or more.</summary>
    private static decimal? Price(TextBox box) =>
        decimal.TryParse(box.Text.Trim(), NumberStyles.Number, CultureInfo.CurrentCulture, out var value) && value >= 0 ? value : null;

    /// <summary>The boxes into the working copy of the prices, for the model they show.</summary>
    private void KeepPrices()
    {
        if (_priceKey.Length == 0) return;
        var price = new ModelPrice { Input = Price(_priceInput), Output = Price(_priceOutput), CachedInput = Price(_priceCached) };
        if (price.Input is null && price.Output is null && price.CachedInput is null) _prices.Remove(_priceKey);
        else _prices[_priceKey] = price;
    }

    private string KeyFor(ModelProvider provider) =>
        _apiKeys.TryGetValue(provider, out var typed) ? typed ?? "" : _settings.Assistant.GetApiKey(provider);

    private void ShowKeyState()
    {
        var key = KeyFor(SelectedProvider);
        _keyState.Text = key.Length > 0 ? Strings.Asst_KeySaved : Strings.Asst_KeyNone;
        // The saved key, masked, in the empty box (#51); screen readers get it as the box's help text.
        _keyMask.Text = SecretStore.Mask(key);
        AutomationProperties.SetHelpText(_apiKey, _keyMask.Text);
    }

    /// <summary>The service's own list of models, read with the key given here.</summary>
    private async Task ListModels()
    {
        _modelState.Text = Strings.Asst_LoadingModels;
        var (reached, models) = await ChatProviders.ListModelsAsync(SelectedProvider, EndpointText, KeyFor(SelectedProvider));
        if (!reached)
        {
            _modelState.Text = Strings.Asst_ModelsAfterConnect;
            return;
        }
        if (models.Count == 0)
        {
            _modelState.Text = Strings.Asst_NoModels;
            return;
        }
        var typed = _model.Text;
        _model.Items.Clear();
        foreach (var m in models) _model.Items.Add(m);
        _model.Text = typed;
        _modelState.Text = models.Contains(typed.Trim(), StringComparer.OrdinalIgnoreCase)
            ? string.Format(CultureInfo.CurrentCulture, Strings.Asst_ModelsFound, models.Count)
            : string.Format(Strings.Asst_ModelNotOnService, LanguageManager.Data(typed.Trim()));
        _model.IsDropDownOpen = true;
    }

    /// <summary>One short message to the model with the settings on the page, before OK.</summary>
    private async Task TestModel()
    {
        _testResult.Text = Strings.Asst_Testing;
        var options = new ChatProviderOptions(SelectedProvider, _model.Text.Trim(), KeyFor(SelectedProvider), EndpointText, 200,
            int.TryParse(_ollamaContext.Text, NumberStyles.Integer, CultureInfo.CurrentCulture, out var ctx) ? Math.Clamp(ctx, AssistantSettings.MinOllamaContext, AssistantSettings.MaxOllamaContext) : AssistantSettings.DefaultOllamaContext);
        try
        {
            using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            var reply = await ChatProviders.Create(options).CompleteAsync("Answer in at most five words.", [new UserTurn("Say hello.")], [], cancel.Token);
            _testResult.Text = string.Format(Strings.Asst_TestOk, LanguageManager.Data(options.Model), LanguageManager.Data(reply.Text.Trim()));
        }
        catch (ChatException ex)
        {
            _testResult.Text = ex.Message;
        }
        catch (OperationCanceledException)
        {
            _testResult.Text = Strings.Asst_TestTimedOut;
        }
    }

    private async Task ShowOllamaState()
    {
        if (_ollamaRow.Visibility != Visibility.Visible) return;
        _ollamaState.Text = Strings.Asst_OllamaChecking;
        var running = await OllamaServer.IsRunningAsync(EndpointText);
        _ollamaState.Text = running ? (_ollama?.StartedHere == true ? Strings.Asst_OllamaRunningHere : Strings.Asst_OllamaRunning) : Strings.Asst_OllamaStopped;
    }

    private async Task StartOrStopOllama()
    {
        if (_ollama is null) return;
        if (_ollama.StartedHere)
        {
            _ollama.Stop();
        }
        else
        {
            _ollamaState.Text = Strings.Asst_StartingOllama;
            if (await _ollama.StartAsync(EndpointText) is { } problem)
            {
                _ollamaState.Text = string.Format(Strings.Asst_OllamaDidNotStart, problem);
                return;
            }
        }
        await ShowOllamaState();
    }

    // ---- Other programs (the MCP server) ----

    private FrameworkElement OtherProgramsPage()
    {
        var s = _settings.Assistant.Server;
        _serverOn.IsChecked = s.Enabled;
        _serverPort.Text = s.Port.ToString(CultureInfo.InvariantCulture);
        _serverPort.FlowDirection = FlowDirection.LeftToRight;
        AutomationProperties.SetName(_serverPort, Strings.Opt_ServerPort);
        _serverToken = SecretStore.Unprotect(s.Token);

        var page = new StackPanel { Margin = new Thickness(4, 0, 4, 4) };
        page.Children.Add(Note(Strings.Opt_ServerIntro, above: 0));
        _serverOn.Margin = new Thickness(0, 12, 0, 0);
        page.Children.Add(_serverOn);
        page.Children.Add(Label(Strings.Opt_ServerPort, 12));
        page.Children.Add(_serverPort);

        page.Children.Add(Label(Strings.Opt_ServerConnect, 16));
        var buttons = new WrapPanel();
        var desktop = UiKit.Button("SecondaryButton", Strings.Opt_CopyDesktop, (_, _) => CopyConfig(desktop: true), tooltip: Strings.Opt_CopyDesktopTip);
        desktop.Margin = new Thickness(0, 0, 8, 8);
        buttons.Children.Add(desktop);
        var code = UiKit.Button("SecondaryButton", Strings.Opt_CopyCode, (_, _) => CopyConfig(desktop: false), tooltip: Strings.Opt_CopyCodeTip);
        code.Margin = new Thickness(0, 0, 8, 8);
        buttons.Children.Add(code);
        var renew = UiKit.Button("GhostButton", Strings.Opt_NewToken, (_, _) => { _serverToken = McpServerSettings.NewToken(); _serverStatus.Text = Strings.Opt_TokenRenewed; }, tooltip: Strings.Opt_NewTokenTip);
        renew.Margin = new Thickness(0, 0, 8, 8);
        buttons.Children.Add(renew);
        page.Children.Add(buttons);
        page.Children.Add(_serverStatus.Themed(TextBlock.ForegroundProperty, "Muted"));
        page.Children.Add(Note(Strings.Opt_ServerApprovals, above: 8));
        return page;
    }

    private readonly TextBlock _serverStatus = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) };

    private int ServerPort => int.TryParse(_serverPort.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var port) && port is > 1024 and < 65536
        ? port
        : McpServerSettings.DefaultPort;

    /// <summary>
    /// Copies what an MCP client needs: Claude Desktop's entry, which starts vocabula's relay, or Claude Code's command,
    /// which reaches the server directly with the token.  A token is made first if there is none.
    /// </summary>
    private void CopyConfig(bool desktop)
    {
        if (_serverToken.Length == 0) _serverToken = McpServerSettings.NewToken();
        var exe = Environment.ProcessPath ?? "Vocabula.exe";
        var text = desktop
            ? new System.Text.Json.Nodes.JsonObject { ["vocabula"] = new System.Text.Json.Nodes.JsonObject { ["command"] = exe, ["args"] = new System.Text.Json.Nodes.JsonArray("--mcp-relay") } }
                .ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true })
            : $"claude mcp add --transport http vocabula http://127.0.0.1:{ServerPort}/mcp --header \"Authorization: Bearer {_serverToken}\"";
        try
        {
            Clipboard.SetText(text);
            _serverStatus.Text = desktop ? Strings.Opt_CopiedDesktop : Strings.Opt_CopiedCode;
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            // The clipboard is busy; the person can try again.
        }
    }

    // ---- OK ----

    private static TextBlock Note(string text, double above)
    {
        var note = Note(text);
        note.Margin = new Thickness(0, above, 0, 0);
        return note;
    }

    /// <summary>OK: the Assistant's choices into the settings, which the caller saves.</summary>
    private void ApplyAssistant()
    {
        var a = _settings.Assistant;
        a.Provider = SelectedProvider;
        if (a.Provider == ModelProvider.OpenAICompatible) a.Endpoint = EndpointText;
        if (_model.Text.Trim() is { Length: > 0 } model) a.Model = model;
        foreach (var (provider, key) in _apiKeys) a.SetApiKey(provider, key);
        if (int.TryParse(_maxTokens.Text, NumberStyles.Integer, CultureInfo.CurrentCulture, out var tokens)) a.MaxTokens = Math.Clamp(tokens, 256, 64000);
        if (int.TryParse(_maxSteps.Text, NumberStyles.Integer, CultureInfo.CurrentCulture, out var steps)) a.MaxSteps = Math.Clamp(steps, 1, 100);
        if (int.TryParse(_ollamaContext.Text, NumberStyles.Integer, CultureInfo.CurrentCulture, out var context))
            a.OllamaContext = Math.Clamp(context, AssistantSettings.MinOllamaContext, AssistantSettings.MaxOllamaContext);
        a.OllamaThink = _ollamaThink.IsChecked == true;
        a.AutoStartOllama = _ollamaAutoStart.IsChecked == true;
        a.Instructions = _instructions.Text.Trim();
        a.SkipApprovals = _skipApprovals.IsChecked == true;
        KeepPrices();
        a.Prices = new Dictionary<string, ModelPrice>(_prices);
        a.Currency = _currency.Text.Trim();
        a.ExtractionLimit = Price(_extractionLimit);
        foreach (var tool in _assistantTools)
        {
            if (!_policies.TryGetValue(tool.Name, out var box) || box.SelectedItem is not ComboBoxItem { Tag: ToolPolicy policy }) continue;
            // Only what differs from the default is kept.
            if (policy == tool.Default) a.ToolPolicies.Remove(tool.Name);
            else a.ToolPolicies[tool.Name] = policy;
        }

        var s = a.Server;
        s.Enabled = _serverOn.IsChecked == true;
        s.Port = ServerPort;
        if (s.Enabled && _serverToken.Length == 0) _serverToken = McpServerSettings.NewToken();
        if (_serverToken.Length > 0) s.Token = SecretStore.Protect(_serverToken);
    }
}
