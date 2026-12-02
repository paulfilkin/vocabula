using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Microsoft.Win32;
using Vocabula.Ai;
using Vocabula.Ai.Mcp;
using Vocabula.Core;
using Vocabula.Resources;

namespace Vocabula.Ui;

/// <summary>
/// Settings › MCP servers (#22, TDD 12.9): other MCP servers whose tools the Assistant may use.  The list of servers,
/// each with its state; MCP Helper… (look a server up and set it up, <see cref="McpHelperWindow"/>), Add, Import… (the
/// mcpServers list of a Claude Desktop, Claude Code, Cursor or VS Code configuration) and Remove.  For the server chosen:
/// its name, on or off, and how it connects: a command on this computer (arguments, folder, environment) or a web
/// address (headers, a header made from a token, or browser sign-in by the MCP rules); how long to wait; the policy for
/// its tools (with read-only tools allowed as a group, and each tool's own once Test connection has listed them).  The
/// servers are a working copy kept by OK; secret values are kept encrypted.  Ported from Mycelia's Options › MCP
/// servers and multifariousStudio's.
/// </summary>
public sealed partial class SettingsWindow
{
    private McpHub? _hub;
    private List<McpServerConfig> _servers = [];
    private readonly Dictionary<string, List<McpToolInfo>> _knownTools = new(StringComparer.OrdinalIgnoreCase);
    private readonly ListBox _serverList = new() { MinHeight = 60, MaxHeight = 180, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly StackPanel _serverEditor = new();
    private readonly TextBox _serverName = Box();
    private readonly CheckBox _serverEnabled = new() { Content = Strings.McpOpt_Enabled, Margin = new Thickness(0, 10, 0, 0) };
    private readonly ComboBox _transport = new() { Width = 320, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly StackPanel _stdioFields = new(), _httpFields = new();
    private readonly TextBox _command = Box(), _workingFolder = Box(), _url = Box();
    private readonly TextBox _arguments = Box(lines: 3), _environment = Box(lines: 3), _headers = Box(lines: 3);
    private readonly TextBox _timeout = new() { Width = 80, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly ComboBox _defaultPolicy = new() { Width = 160, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly CheckBox _allowReadOnly = new() { Content = Strings.McpOpt_AllowReadOnly, Margin = new Thickness(0, 8, 0, 0) };
    private readonly TextBlock _mcpTestResult = new() { FontSize = 12, Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap };
    private readonly StackPanel _serverTools = new();
    private readonly TextBox _mcpLog = new()
    {
        IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.NoWrap, Height = 160, FontSize = 11.5,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, FlowDirection = FlowDirection.LeftToRight,
    };
    private Button? _serverRemove, _serverTest;
    private McpServerConfig? _editing;

    /// <summary>The fields are being filled from a server, not typed.</summary>
    private bool _loadingServer;

    private static TextBox Box(int lines = 1)
    {
        var box = new TextBox { Width = 360, HorizontalAlignment = HorizontalAlignment.Left, FlowDirection = FlowDirection.LeftToRight };
        if (lines > 1)
        {
            box.AcceptsReturn = true;
            box.TextWrapping = TextWrapping.NoWrap;
            box.Height = 18 * lines + 10;
            box.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        }
        return box;
    }

    /// <summary>A labelled field with a note under it.</summary>
    private static void Field(Panel panel, string label, FrameworkElement field, string? note = null)
    {
        panel.Children.Add(Label(label, 12));
        if (field is Control control) AutomationProperties.SetName(control, label);
        panel.Children.Add(field);
        if (note is not null) panel.Children.Add(Note(note, above: 4));
    }

    private FrameworkElement McpPage()
    {
        _servers = _settings.Assistant.McpServers.Select(s => s.Clone()).ToList();
        // While this window is open, a server signed in with a Trados Cloud account (#66) uses the accounts it edits.
        CloudCopy();
        var accounts = McpTradosSignIn.Accounts;
        McpTradosSignIn.Accounts = () => _cloud;
        Closed += (_, _) => McpTradosSignIn.Accounts = accounts;
        var page = new StackPanel { Margin = new Thickness(4, 0, 4, 4) };
        page.Children.Add(Note(Strings.McpOpt_Intro, above: 0));

        page.Children.Add(Label(Strings.McpOpt_Servers, 14));
        AutomationProperties.SetName(_serverList, Strings.McpOpt_Servers);
        _serverList.SelectionChanged += (_, _) =>
        {
            CommitServerEditor();
            ShowServerEditor((_serverList.SelectedItem as ListBoxItem)?.Tag as McpServerConfig);
        };
        page.Children.Add(_serverList);
        var buttons = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        var helper = UiKit.Button("PrimaryButton", Strings.McpOpt_Helper, (_, _) => ShowHelper(), tooltip: Strings.McpOpt_HelperTip);
        var add = UiKit.Button("SecondaryButton", Strings.McpOpt_Add, (_, _) => AddServer(new McpServerConfig { Name = Strings.McpOpt_NewServer }), icon: "Plus");
        // Weava (#66): its address and policies filled in, signed in with the default Trados Cloud account if there is one.
        var weava = UiKit.Button("SecondaryButton", Strings.McpOpt_AddWeava, (_, _) => AddWeava(), icon: "Cloud", tooltip: Strings.McpOpt_AddWeavaTip);
        var import = UiKit.Button("SecondaryButton", Strings.McpOpt_Import, (_, _) => ImportServers(), icon: "Open");
        _serverRemove = UiKit.Button("GhostButton", Strings.McpOpt_Remove, (_, _) => RemoveServer());
        foreach (var b in new[] { helper, add, weava, import, _serverRemove })
        {
            b.Margin = new Thickness(0, 0, 8, 6);
            b.IsEnabled = !_settings.ReadOnly;
            buttons.Children.Add(b);
        }
        page.Children.Add(buttons);
        page.Children.Add(Note(Strings.McpOpt_ImportHint, above: 2));

        // The server chosen.
        Field(_serverEditor, Strings.McpOpt_Name, _serverName);
        _serverName.FlowDirection = LanguageManager.Direction;
        _serverEditor.Children.Add(_serverEnabled);
        _transport.Items.Add(new ComboBoxItem { Content = Strings.McpOpt_TransportStdio, Tag = McpTransportKind.Stdio });
        _transport.Items.Add(new ComboBoxItem { Content = Strings.McpOpt_TransportHttp, Tag = McpTransportKind.Http });
        Field(_transportField, Strings.McpOpt_ConnectsBy, _transport);
        _serverEditor.Children.Add(_transportField);
        // Weava (#110): its own fields in place of the transport's.
        _serverEditor.Children.Add(WeavaFields());

        Field(_stdioFields, Strings.McpOpt_Command, _command, Strings.McpOpt_CommandHint);
        Field(_stdioFields, Strings.McpOpt_Arguments, _arguments, Strings.McpOpt_ArgumentsHint);
        Field(_stdioFields, Strings.McpOpt_Folder, _workingFolder);
        Field(_stdioFields, Strings.McpOpt_Environment, _environment, Strings.McpOpt_EnvironmentHint);
        _serverEditor.Children.Add(_stdioFields);

        Field(_httpFields, Strings.McpOpt_Address, _url, Strings.McpOpt_AddressHint);
        // Signing in with a Trados Cloud account (#66).
        AutomationProperties.SetName(_tradosAccount, Strings.McpOpt_TradosAccount);
        Field(_httpFields, Strings.McpOpt_TradosAccount, _tradosAccount, Strings.McpOpt_TradosAccountHint);
        _tradosAccount.SelectionChanged += (_, _) => CommitServerEditor();
        _httpFields.Children.Add(BrowserSignIn());
        _httpFields.Children.Add(Label(Strings.McpOpt_HeaderSignIn, 12));
        _httpFields.Children.Add(HeaderSignIn());
        _httpFields.Children.Add(Note(Strings.McpOpt_HeaderSignInHint, above: 4));
        Field(_httpFields, Strings.McpOpt_Headers, _headers, Strings.McpOpt_HeadersHint);
        _serverEditor.Children.Add(_httpFields);

        Field(_serverEditor, Strings.McpOpt_Timeout, _timeout, Strings.McpOpt_TimeoutHint);
        foreach (var (policy, text) in Policies()) _defaultPolicy.Items.Add(new ComboBoxItem { Content = text, Tag = policy });
        Field(_serverEditor, Strings.McpOpt_NewTools, _defaultPolicy, Strings.McpOpt_NewToolsHint);
        _serverEditor.Children.Add(_allowReadOnly);

        var testRow = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
        _serverTest = UiKit.Button("SecondaryButton", Strings.McpOpt_Test, async (_, _) => await TestServerAsync());
        var allowAll = UiKit.Button("GhostButton", Strings.McpOpt_AllowAll, (_, _) => SetAllPolicies(ToolPolicy.Allow));
        var askAll = UiKit.Button("GhostButton", Strings.McpOpt_AskAll, (_, _) => SetAllPolicies(ToolPolicy.Ask));
        foreach (var b in new[] { _serverTest, allowAll, askAll })
        {
            b.Margin = new Thickness(0, 0, 8, 6);
            testRow.Children.Add(b);
        }
        _serverEditor.Children.Add(testRow);
        AutomationProperties.SetLiveSetting(_mcpTestResult, AutomationLiveSetting.Polite);
        _serverEditor.Children.Add(_mcpTestResult.Themed(TextBlock.ForegroundProperty, "Muted"));
        _serverEditor.Children.Add(Label(Strings.McpOpt_Tools, 14));
        _serverEditor.Children.Add(_serverTools);
        page.Children.Add(_serverEditor);

        // What the servers said, for finding faults: English, as the servers' own messages are.
        var log = new Expander { Header = Strings.McpOpt_Log, Margin = new Thickness(0, 16, 0, 0) };
        AutomationProperties.SetName(log, Strings.McpOpt_Log);
        AutomationProperties.SetName(_mcpLog, Strings.McpOpt_Log);
        var logPanel = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
        logPanel.Children.Add(_mcpLog);
        var copyLog = UiKit.Button("GhostButton", Strings.McpOpt_CopyLog, (_, _) => Copy(_mcpLog.Text), icon: "Copy");
        copyLog.HorizontalAlignment = HorizontalAlignment.Left;
        copyLog.Margin = new Thickness(0, 6, 0, 0);
        logPanel.Children.Add(copyLog);
        log.Content = logPanel;
        log.Expanded += (_, _) => RefreshMcpLog();
        page.Children.Add(log);

        foreach (var box in new[] { _serverName, _command, _arguments, _workingFolder, _environment, _url, _headers, _timeout })
            box.TextChanged += (_, _) => CommitServerEditor();
        _serverEnabled.Click += (_, _) => CommitServerEditor();
        _allowReadOnly.Click += (_, _) => CommitServerEditor();
        _defaultPolicy.SelectionChanged += (_, _) => CommitServerEditor();
        _transport.SelectionChanged += (_, _) =>
        {
            ShowTransport();
            CommitServerEditor();
        };

        FillServers(_servers.FirstOrDefault());
        return page;
    }

    /// <summary>Allow, Ask and Off in the interface's words.</summary>
    private static IEnumerable<(ToolPolicy Policy, string Text)> Policies() =>
        [(ToolPolicy.Allow, Strings.Asst_PolicyAllow), (ToolPolicy.Ask, Strings.Asst_PolicyAsk), (ToolPolicy.Off, Strings.Asst_PolicyOff)];

    private bool Http => (_transport.SelectedItem as ComboBoxItem)?.Tag is McpTransportKind.Http;

    /// <summary>The fields for how the chosen server connects: Weava's own (#110), or those of its transport.</summary>
    private void ShowTransport()
    {
        var weava = _editing is { } config && McpPresets.IsWeava(config);
        _transportField.Visibility = weava ? Visibility.Collapsed : Visibility.Visible;
        _weavaFields.Visibility = weava ? Visibility.Visible : Visibility.Collapsed;
        _stdioFields.Visibility = weava || Http ? Visibility.Collapsed : Visibility.Visible;
        _httpFields.Visibility = !weava && Http ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>The list of servers again, with the given one chosen.</summary>
    private void FillServers(McpServerConfig? select)
    {
        _serverList.Items.Clear();
        foreach (var server in _servers)
        {
            var item = ServerItem(server);
            _serverList.Items.Add(item);
            if (server == select) _serverList.SelectedItem = item;
        }
        ShowServerEditor(select);
    }

    private ListBoxItem ServerItem(McpServerConfig config)
    {
        var item = new ListBoxItem { Tag = config, Padding = new Thickness(8, 5, 8, 5), Content = ServerRow(config) };
        AutomationProperties.SetName(item, NameOf(config));
        return item;
    }

    private static string NameOf(McpServerConfig config) => config.Name.Trim().Length > 0 ? config.Name.Trim() : config.Id;

    /// <summary>A row: the server's name, then how it connects and its state.</summary>
    private FrameworkElement ServerRow(McpServerConfig config)
    {
        var row = new StackPanel();
        row.Children.Add(new TextBlock { Text = NameOf(config), TextTrimming = TextTrimming.CharacterEllipsis });
        var how = config.Transport == McpTransportKind.Http ? Strings.McpOpt_KindHttp : Strings.McpOpt_KindStdio;
        row.Children.Add(new TextBlock { Text = how + "  ·  " + StatusOf(config), FontSize = 12, TextWrapping = TextWrapping.Wrap }.Themed(TextBlock.ForegroundProperty, "Muted"));
        return row;
    }

    private string StatusOf(McpServerConfig config) =>
        !config.Enabled ? Strings.McpSrv_StatusOff : _hub?.State(config.Id)?.StatusText ?? Strings.McpOpt_NotConnectedYet;

    /// <summary>The chosen server in the fields; none chosen hides them.</summary>
    private void ShowServerEditor(McpServerConfig? config)
    {
        _editing = config;
        _serverEditor.Visibility = config is null ? Visibility.Collapsed : Visibility.Visible;
        if (_serverRemove is not null) _serverRemove.IsEnabled = config is not null && !_settings.ReadOnly;
        if (config is null) return;
        _loadingServer = true;
        try
        {
            _serverName.Text = config.Name;
            _serverEnabled.IsChecked = config.Enabled;
            _transport.SelectedItem = _transport.Items.Cast<ComboBoxItem>().First(i => (McpTransportKind)i.Tag == config.Transport);
            ShowTransport();
            _command.Text = config.Command;
            _arguments.Text = string.Join(Environment.NewLine, config.Arguments);
            _workingFolder.Text = config.WorkingDirectory ?? "";
            _environment.Text = string.Join(Environment.NewLine, config.Environment.Select(p => $"{p.Key}={SecretStore.Unprotect(p.Value)}"));
            _url.Text = config.Url;
            FillTradosAccounts(config.TradosAccount);
            ShowWeava(config);
            _headers.Text = string.Join(Environment.NewLine, config.Headers.Select(p => $"{p.Key}: {SecretStore.Unprotect(p.Value)}"));
            _timeout.Text = config.TimeoutSeconds.ToString(CultureInfo.CurrentCulture);
            _defaultPolicy.SelectedItem = _defaultPolicy.Items.Cast<ComboBoxItem>().First(i => (ToolPolicy)i.Tag == config.DefaultPolicy);
            _allowReadOnly.IsChecked = config.AllowReadOnlyTools;
            ShowOAuth(config);
            _mcpTestResult.Text = _hub?.State(config.Id)?.ServerDescription ?? "";
            if (_serverTest is not null) _serverTest.IsEnabled = !_settings.ReadOnly;
        }
        finally
        {
            _loadingServer = false;
        }
        // Tools the hub already lists for a connected server, so they can be set without testing first.
        if (!_knownTools.ContainsKey(config.Id) && _hub?.State(config.Id) is { Status: McpServerStatus.Connected } state)
            _knownTools[config.Id] = [.. state.Tools];
        ShowServerTools();
    }

    private void ShowServerTools()
    {
        _serverTools.Children.Clear();
        if (_editing is not { } config || !_knownTools.TryGetValue(config.Id, out var tools))
        {
            _serverTools.Children.Add(Note(Strings.McpOpt_ToolsHint, above: 0));
            return;
        }
        if (tools.Count == 0) _serverTools.Children.Add(Note(Strings.McpOpt_NoTools, above: 0));
        foreach (var tool in tools)
        {
            var name = tool.Name;
            var kind = tool.ReadOnly ? Strings.McpOpt_ToolReads : tool.Destructive ? Strings.McpOpt_ToolDeletes : Strings.McpOpt_ToolChanges;
            _serverTools.Children.Add(ToolRow(tool.DisplayName, tool.Description, kind, config.PolicyFor(tool), policy => config.ToolPolicies[name] = policy));
        }
    }

    /// <summary>One tool: its name and what it does (the server's words), whether it reads or changes, and its policy.</summary>
    private static FrameworkElement ToolRow(string title, string description, string kind, ToolPolicy policy, Action<ToolPolicy> set)
    {
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
        var text = new StackPanel();
        text.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis }.LeftToRight().Themed(TextBlock.ForegroundProperty, "Ink"));
        var flat = description.ReplaceLineEndings(" ");
        text.Children.Add(new TextBlock { Text = flat, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = flat.Length > 0 ? flat : null }
            .InDirection(LanguageManager.DirectionOfText(flat, FlowDirection.LeftToRight)).Themed(TextBlock.ForegroundProperty, "Muted"));
        grid.Children.Add(text);
        var kindText = new TextBlock { Text = kind, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 8, 0) }.Themed(TextBlock.ForegroundProperty, "Muted");
        Grid.SetColumn(kindText, 1);
        grid.Children.Add(kindText);
        var choice = new ComboBox { VerticalAlignment = VerticalAlignment.Center };
        foreach (var (p, label) in Policies()) choice.Items.Add(new ComboBoxItem { Content = label, Tag = p });
        choice.SelectedItem = choice.Items.Cast<ComboBoxItem>().First(i => (ToolPolicy)i.Tag == policy);
        AutomationProperties.SetName(choice, string.Format(CultureInfo.CurrentCulture, Strings.McpOpt_PolicyFor, title));
        choice.SelectionChanged += (_, _) => { if ((choice.SelectedItem as ComboBoxItem)?.Tag is ToolPolicy chosen) set(chosen); };
        Grid.SetColumn(choice, 2);
        grid.Children.Add(choice);
        return grid;
    }

    private void SetAllPolicies(ToolPolicy policy)
    {
        if (_editing is not { } config || !_knownTools.TryGetValue(config.Id, out var tools)) return;
        foreach (var tool in tools) config.ToolPolicies[tool.Name] = policy;
        ShowServerTools();
    }

    /// <summary>The fields into the server being edited (secret values encrypted), and its row follows.</summary>
    private void CommitServerEditor()
    {
        if (_loadingServer || _editing is not { } c) return;
        c.Name = _serverName.Text.Trim();
        c.Enabled = _serverEnabled.IsChecked == true;
        c.Transport = Http ? McpTransportKind.Http : McpTransportKind.Stdio;
        c.Command = _command.Text.Trim();
        c.Arguments = [.. Lines(_arguments.Text)];
        c.WorkingDirectory = _workingFolder.Text.Trim().Length > 0 ? _workingFolder.Text.Trim() : null;
        c.Environment = Pairs(_environment.Text, '=');
        c.Url = _url.Text.Trim();
        c.TimeoutSeconds = int.TryParse(_timeout.Text, NumberStyles.Integer, CultureInfo.CurrentCulture, out var seconds) ? Math.Clamp(seconds, 5, 3600) : 60;
        if ((_defaultPolicy.SelectedItem as ComboBoxItem)?.Tag is ToolPolicy policy) c.DefaultPolicy = policy;
        c.AllowReadOnlyTools = _allowReadOnly.IsChecked == true;
        if (McpPresets.IsWeava(c))
        {
            // Weava (#110): a client ID and secret, or a Trados Cloud account; no headers and no browser sign-in.
            CommitWeava(c);
        }
        else
        {
            if (_tradosAccount.Items.Count > 0) c.TradosAccount = (_tradosAccount.SelectedItem as ComboBoxItem)?.Tag as string ?? "";
            c.Headers = Pairs(_headers.Text, ':');
            CommitOAuth(c);
        }
        if (_serverList.Items.Cast<ListBoxItem>().FirstOrDefault(i => i.Tag == c) is { } item)
        {
            item.Content = ServerRow(c);
            AutomationProperties.SetName(item, NameOf(c));
        }
    }

    private static IEnumerable<string> Lines(string text) =>
        text.Split('\n').Select(l => l.Trim('\r', ' ', '\t')).Where(l => l.Length > 0);

    /// <summary>"NAME=value" or "Name: value" lines as a dictionary, the values encrypted.</summary>
    private static Dictionary<string, string> Pairs(string text, char separator)
    {
        var pairs = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in Lines(text))
        {
            var at = line.IndexOf(separator);
            if (at <= 0) continue;
            pairs[line[..at].Trim()] = SecretStore.Protect(line[(at + 1)..].Trim());
        }
        return pairs;
    }

    private void AddServer(McpServerConfig config)
    {
        CommitServerEditor();
        if (config.Id.Length == 0) config.Id = McpServerConfig.MakeId(config.Name, _servers.Select(s => s.Id));
        _servers.Add(config);
        FillServers(config);
        _serverName.Focus();
        _serverName.SelectAll();
    }

    // ---- Weava and Trados Cloud accounts (#66) ----

    private readonly ComboBox _tradosAccount = new() { Width = 360, HorizontalAlignment = HorizontalAlignment.Left };

    /// <summary>The Trados Cloud accounts set up (in this window), with None first, the server's chosen.</summary>
    private void FillTradosAccounts(string chosen)
    {
        _tradosAccount.Items.Clear();
        _tradosAccount.Items.Add(new ComboBoxItem { Content = Strings.McpOpt_TradosNone, Tag = "" });
        foreach (var account in _cloud.Ready)
            _tradosAccount.Items.Add(new ComboBoxItem { Content = LanguageManager.Data(account.Name.Trim().Length > 0 ? account.Name : account.ClientId), Tag = account.Id });
        _tradosAccount.SelectedItem = _tradosAccount.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == chosen) ?? _tradosAccount.Items[0];
    }

    /// <summary>Add Weava: a new server from the preset, or the chosen one when it is Weava already.</summary>
    private void AddWeava()
    {
        CommitServerEditor();
        if (_servers.FirstOrDefault(McpPresets.IsWeava) is { } existing)
        {
            FillServers(existing);
            _mcpTestResult.Text = Strings.McpOpt_WeavaThere;
            return;
        }
        var server = McpPresets.Weava(_cloud.Default?.Id, _servers.Select(s => s.Id));
        AddServer(server);
        _mcpTestResult.Text = server.TradosAccount.Length > 0 ? Strings.McpOpt_WeavaAdded : Strings.McpOpt_WeavaAddedOwn;
    }

    /// <summary>A Weava server the MCP Helper set up from pasted settings gets the preset's policies and sign-in.</summary>
    private void Weava(McpServerConfig server)
    {
        var preset = McpPresets.Weava(_cloud.Default?.Id, []);
        server.AllowReadOnlyTools = preset.AllowReadOnlyTools;
        server.DefaultPolicy = preset.DefaultPolicy;
        server.TradosAccount = preset.TradosAccount;
        McpPresets.Correct(server);
    }

    // ---- Weava's own fields (#110) ----

    private readonly StackPanel _transportField = new(), _weavaFields = new() { Visibility = Visibility.Collapsed }, _weavaOwn = new();
    private readonly TextBlock _weavaIntro = new() { FontSize = 12, Margin = new Thickness(0, 10, 0, 0), TextWrapping = TextWrapping.Wrap };
    private readonly ComboBox _weavaSource = new() { Width = 360, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBox _weavaClientId = Box();
    private readonly PasswordBox _weavaSecret = new() { Width = 360, HorizontalAlignment = HorizontalAlignment.Left };

    /// <summary>
    /// Weava's fields: what it is and where it is, then what it signs in with: a client ID and secret typed here, or a
    /// Trados Cloud account (whose account ID it doesn't need).
    /// </summary>
    private FrameworkElement WeavaFields()
    {
        _weavaFields.Children.Add(_weavaIntro.Themed(TextBlock.ForegroundProperty, "Muted"));
        Field(_weavaFields, Strings.McpOpt_WeavaSignInWith, _weavaSource);
        Field(_weavaOwn, Strings.McpOpt_WeavaClientId, _weavaClientId);
        Field(_weavaOwn, Strings.McpOpt_WeavaSecret, _weavaSecret, Strings.McpOpt_WeavaOwnHint);
        _weavaFields.Children.Add(_weavaOwn);
        _weavaSource.SelectionChanged += (_, _) =>
        {
            ShowWeavaOwn();
            CommitServerEditor();
        };
        _weavaClientId.TextChanged += (_, _) => CommitServerEditor();
        _weavaSecret.PasswordChanged += (_, _) => CommitServerEditor();
        return _weavaFields;
    }

    /// <summary>The Weava fields for the server shown (called while the editor is filled).</summary>
    private void ShowWeava(McpServerConfig config)
    {
        if (!McpPresets.IsWeava(config)) return;
        _weavaIntro.Text = string.Format(CultureInfo.CurrentCulture, Strings.McpOpt_WeavaIntro, LanguageManager.Data(config.Url.Trim()));
        _weavaSource.Items.Clear();
        _weavaSource.Items.Add(new ComboBoxItem { Content = Strings.McpOpt_WeavaOwn, Tag = "" });
        foreach (var account in _cloud.WithCredentials)
            _weavaSource.Items.Add(new ComboBoxItem { Content = LanguageManager.Data(account.Name.Trim().Length > 0 ? account.Name : account.ClientId), Tag = account.Id });
        _weavaSource.SelectedItem = _weavaSource.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == config.TradosAccount) ?? _weavaSource.Items[0];
        _weavaClientId.Text = config.Credentials.ClientId;
        _weavaSecret.Password = SecretStore.Unprotect(config.Credentials.ClientSecret);
        ShowWeavaOwn();
    }

    private void ShowWeavaOwn() =>
        _weavaOwn.Visibility = (_weavaSource.SelectedItem as ComboBoxItem)?.Tag is "" ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Weava's fields into the server being edited; a changed client ID or secret drops the token kept for the old one.</summary>
    private void CommitWeava(McpServerConfig c)
    {
        c.TradosAccount = (_weavaSource.SelectedItem as ComboBoxItem)?.Tag as string ?? "";
        var own = c.Credentials;
        var clientId = _weavaClientId.Text.Trim();
        var secret = _weavaSecret.Password.Trim();
        if (clientId != own.ClientId || secret != SecretStore.Unprotect(own.ClientSecret))
        {
            own.ForgetToken();
            own.ClientId = clientId;
            own.ClientSecret = secret.Length > 0 ? SecretStore.Protect(secret) : "";
        }
        McpPresets.Correct(c);
    }

    private void RemoveServer()
    {
        if (_editing is not { } config) return;
        if (MessageDialog.Show(this, string.Format(Strings.McpOpt_RemoveAsk, LanguageManager.Data(NameOf(config))), Strings.Opt_Title,
                MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel) != MessageBoxResult.OK)
            return;
        _editing = null;
        _servers.Remove(config);
        FillServers(_servers.FirstOrDefault());
    }

    /// <summary>
    /// The MCP Helper: the server it set up goes into the chosen server when that one is still empty (no address or
    /// command), otherwise into a new server.
    /// </summary>
    private void ShowHelper()
    {
        CommitServerEditor();
        var window = new McpHelperWindow(_settings.Assistant) { Owner = this };
        if (window.ShowDialog() != true) return;
        // Weava by name or address (#110): the Weava server, not a generic one.
        if (window.ChoseWeava)
        {
            AddWeava();
            return;
        }
        if (window.Plan is not { } plan) return;
        if (_editing is { } current && current.Url.Trim().Length == 0 && current.Command.Trim().Length == 0)
        {
            plan.FillIn(current, window.Answers);
            FillServers(current);
        }
        else
        {
            var server = new McpServerConfig { Name = plan.Name };
            plan.FillIn(server, window.Answers);
            if (McpPresets.IsWeava(server)) Weava(server);
            AddServer(server);
        }
        _mcpTestResult.Text = plan.BrowserSignIn ? Strings.McpOpt_FilledSignIn : Strings.McpOpt_Filled;
    }

    /// <summary>Import…: the servers of a Claude Desktop, Claude Code, Cursor or VS Code configuration file, except those whose names are here already.</summary>
    private void ImportServers()
    {
        var claudeDesktop = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Claude", "claude_desktop_config.json");
        var dialog = new OpenFileDialog
        {
            Title = Strings.McpOpt_ImportTitle,
            Filter = Strings.McpOpt_ImportFilter,
            InitialDirectory = File.Exists(claudeDesktop) ? Path.GetDirectoryName(claudeDesktop) : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            FileName = File.Exists(claudeDesktop) ? "claude_desktop_config.json" : "",
        };
        if (dialog.ShowDialog(this) != true) return;
        List<McpServerConfig> imported;
        try
        {
            imported = McpServerConfig.ImportFromJson(File.ReadAllText(dialog.FileName), _servers.Select(s => s.Id));
        }
        catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or UnauthorizedAccessException or InvalidOperationException)
        {
            MessageDialog.Show(this, string.Format(Strings.McpOpt_ImportFailed, ex.Message), Strings.Opt_Title, MessageBoxButton.OK, MessageBoxImage.Warning, MessageBoxResult.OK);
            return;
        }
        var added = 0;
        foreach (var server in imported)
        {
            if (_servers.Any(s => string.Equals(s.Name, server.Name, StringComparison.OrdinalIgnoreCase))) continue;
            server.Environment = SecretStore.ProtectValues(server.Environment);
            server.Headers = SecretStore.ProtectValues(server.Headers);
            AddServer(server);
            added++;
        }
        MessageDialog.Show(this, imported.Count == 0 ? Strings.McpOpt_ImportNone : string.Format(CultureInfo.CurrentCulture, Strings.McpOpt_Imported, added, imported.Count),
            Strings.Opt_Title, MessageBoxButton.OK, MessageBoxImage.Information, MessageBoxResult.OK);
    }

    /// <summary>
    /// Test connection: connects once with what the page holds, lists the server's tools for their policies, and
    /// disconnects.  A token refreshed during the test belongs to the server being edited.
    /// </summary>
    private async Task TestServerAsync()
    {
        CommitServerEditor();
        if (_editing is not { } config || _serverTest is null) return;
        _serverTest.IsEnabled = false;
        _mcpTestResult.Text = Strings.McpSrv_StatusConnecting;
        var lines = new List<string>();
        var probe = config.Clone();
        try
        {
            var (ok, message, tools) = await McpHub.TestAsync(probe, line => { lock (lines) lines.Add(line); _hub?.Log(line); }, CancellationToken.None);
            if (probe.OAuth.Enabled && probe.OAuth.AccessToken != config.OAuth.AccessToken)
            {
                config.OAuth.TakeTokensFrom(probe.OAuth);
                ShowOAuthStatus(config);
            }
            // Weava's own client ID and secret (#110): the token they were given is kept.
            config.Credentials.TakeTokenFrom(probe.Credentials);
            _mcpTestResult.Text = message;
            if (ok)
            {
                _knownTools[config.Id] = tools;
                ShowServerTools();
            }
            else
            {
                string errors;
                lock (lines) errors = string.Join(Environment.NewLine, lines.Where(l => l.Contains("stderr", StringComparison.Ordinal)).TakeLast(4));
                if (errors.Length > 0) _mcpTestResult.Text += Environment.NewLine + errors;
            }
        }
        finally
        {
            _serverTest.IsEnabled = !_settings.ReadOnly;
        }
    }

    private void RefreshMcpLog()
    {
        var lines = _hub?.LogLines ?? [];
        _mcpLog.Text = lines.Count == 0 ? Strings.McpOpt_LogEmpty : string.Join(Environment.NewLine, lines);
        _mcpLog.ScrollToEnd();
    }

    private static void Copy(string text)
    {
        try
        {
            Clipboard.SetText(text);
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            // The clipboard is busy with another program: nothing is copied.
        }
    }

    // ---- Header sign-in ----

    /// <summary>For a server that takes a key: the Authorization header made from a user name and token (Basic) or a token (Bearer).</summary>
    private FrameworkElement HeaderSignIn()
    {
        var kind = new ComboBox { Width = 200, Margin = new Thickness(0, 0, 6, 4) };
        kind.Items.Add(new ComboBoxItem { Content = Strings.McpOpt_Basic });
        kind.Items.Add(new ComboBoxItem { Content = Strings.McpOpt_Bearer });
        kind.SelectedIndex = 1;
        AutomationProperties.SetName(kind, Strings.McpOpt_HeaderSignIn);
        var user = new TextBox { Width = 130, Margin = new Thickness(0, 0, 6, 4), Visibility = Visibility.Collapsed, ToolTip = Strings.McpOpt_UserName, FlowDirection = FlowDirection.LeftToRight };
        AutomationProperties.SetName(user, Strings.McpOpt_UserName);
        var secret = new PasswordBox { Width = 150, Margin = new Thickness(0, 0, 6, 4), ToolTip = Strings.McpOpt_Token };
        AutomationProperties.SetName(secret, Strings.McpOpt_Token);
        kind.SelectionChanged += (_, _) => user.Visibility = kind.SelectedIndex == 0 ? Visibility.Visible : Visibility.Collapsed;
        var apply = UiKit.Button("SecondaryButton", Strings.McpOpt_SetHeader, (_, _) =>
        {
            if (secret.Password.Length == 0 || (kind.SelectedIndex == 0 && user.Text.Trim().Length == 0))
            {
                _mcpTestResult.Text = kind.SelectedIndex == 0 ? Strings.McpOpt_TypeUserAndToken : Strings.McpOpt_TypeToken;
                return;
            }
            var value = kind.SelectedIndex == 0
                ? "Basic " + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(user.Text.Trim() + ":" + secret.Password))
                : "Bearer " + secret.Password.Trim();
            var lines = Lines(_headers.Text).Where(l => !l.StartsWith("Authorization:", StringComparison.OrdinalIgnoreCase)).ToList();
            lines.Insert(0, "Authorization: " + value);
            _headers.Text = string.Join(Environment.NewLine, lines);
            secret.Clear();
            _mcpTestResult.Text = Strings.McpOpt_HeaderSet;
        });
        apply.Margin = new Thickness(0, 0, 6, 4);
        return new WrapPanel { Children = { kind, user, secret, apply } };
    }

    // ---- Browser sign-in (McpOAuth) ----

    private readonly CheckBox _oauthEnabled = new() { Content = Strings.McpOpt_OAuth, Margin = new Thickness(0, 12, 0, 0) };
    private readonly StackPanel _oauthFields = new() { Visibility = Visibility.Collapsed, Margin = new Thickness(20, 0, 0, 0) };
    private readonly TextBox _oauthClientId = Box(), _oauthCallback = Box(), _oauthScopes = Box(), _oauthExtra = Box(lines: 2);
    private readonly PasswordBox _oauthSecret = new() { Width = 360, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly CheckBox _oauthResource = new() { Content = Strings.McpOpt_OAuthResource, Margin = new Thickness(0, 10, 0, 0) };
    private readonly TextBlock _oauthStatus = new() { FontSize = 12, Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap };
    private Button? _signIn;
    private CancellationTokenSource? _signInCancel;

    /// <summary>Servers signed in or out in this window: their tokens are this window's, not the saved ones.</summary>
    private readonly HashSet<string> _oauthTouched = new(StringComparer.OrdinalIgnoreCase);

    private FrameworkElement BrowserSignIn()
    {
        var panel = new StackPanel();
        panel.Children.Add(_oauthEnabled);
        panel.Children.Add(Note(Strings.McpOpt_OAuthHint, above: 4));
        Field(_oauthFields, Strings.McpOpt_ClientId, _oauthClientId, Strings.McpOpt_ClientIdHint);
        Field(_oauthFields, Strings.McpOpt_ClientSecret, _oauthSecret, Strings.McpOpt_ClientSecretHint);
        var callback = new StackPanel { Orientation = Orientation.Horizontal };
        callback.Children.Add(_oauthCallback);
        var copy = UiKit.IconButton("Copy", Strings.McpOpt_CopyCallback, (_, _) => Copy(_oauthCallback.Text.Trim()), 15);
        copy.Margin = new Thickness(6, 0, 0, 0);
        callback.Children.Add(copy);
        _oauthFields.Children.Add(Label(Strings.McpOpt_Callback, 12));
        AutomationProperties.SetName(_oauthCallback, Strings.McpOpt_Callback);
        _oauthFields.Children.Add(callback);
        _oauthFields.Children.Add(Note(Strings.McpOpt_CallbackHint, above: 4));
        Field(_oauthFields, Strings.McpOpt_Scopes, _oauthScopes, Strings.McpOpt_ScopesHint);
        Field(_oauthFields, Strings.McpOpt_Extra, _oauthExtra, Strings.McpOpt_ExtraHint);
        _oauthFields.Children.Add(_oauthResource);
        var buttons = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        _signIn = UiKit.Button("SecondaryButton", Strings.McpOpt_SignIn, async (_, _) => await SignInAsync());
        _signIn.Margin = new Thickness(0, 0, 8, 6);
        var signOut = UiKit.Button("GhostButton", Strings.McpOpt_SignOut, (_, _) => SignOut());
        signOut.Margin = new Thickness(0, 0, 8, 6);
        buttons.Children.Add(_signIn);
        buttons.Children.Add(signOut);
        _oauthFields.Children.Add(buttons);
        AutomationProperties.SetLiveSetting(_oauthStatus, AutomationLiveSetting.Polite);
        _oauthFields.Children.Add(_oauthStatus.Themed(TextBlock.ForegroundProperty, "Muted"));
        panel.Children.Add(_oauthFields);

        foreach (var box in new[] { _oauthClientId, _oauthCallback, _oauthScopes, _oauthExtra })
            box.TextChanged += (_, _) => CommitServerEditor();
        _oauthSecret.PasswordChanged += (_, _) => CommitServerEditor();
        _oauthResource.Click += (_, _) => CommitServerEditor();
        _oauthEnabled.Click += (_, _) =>
        {
            _oauthFields.Visibility = _oauthEnabled.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            CommitServerEditor();
        };
        return panel;
    }

    /// <summary>The sign-in fields for the server shown (called while the editor is filled).</summary>
    private void ShowOAuth(McpServerConfig c)
    {
        var o = c.OAuth;
        _oauthEnabled.IsChecked = o.Enabled;
        _oauthFields.Visibility = o.Enabled ? Visibility.Visible : Visibility.Collapsed;
        _oauthClientId.Text = o.ClientId;
        _oauthSecret.Password = SecretStore.Unprotect(o.ClientSecret);
        _oauthCallback.Text = o.CallbackAddress;
        _oauthScopes.Text = o.Scopes;
        _oauthExtra.Text = string.Join(Environment.NewLine, o.ExtraParameters.Select(p => $"{p.Key}={p.Value}"));
        _oauthResource.IsChecked = o.SendResource;
        ShowOAuthStatus(c);
    }

    /// <summary>The sign-in fields into the server being edited (from CommitServerEditor).</summary>
    private void CommitOAuth(McpServerConfig c)
    {
        var o = c.OAuth;
        o.Enabled = _oauthEnabled.IsChecked == true;
        o.ClientId = _oauthClientId.Text.Trim();
        o.ClientSecret = SecretStore.Protect(_oauthSecret.Password);
        o.CallbackAddress = _oauthCallback.Text.Trim().Length > 0 ? _oauthCallback.Text.Trim() : McpOAuthSettings.DefaultCallback;
        o.Scopes = _oauthScopes.Text.Trim();
        // Extra parameters go into the address as they are: not secrets, so not encrypted.
        o.ExtraParameters = Lines(_oauthExtra.Text)
            .Select(l => (At: l.IndexOf('='), Line: l))
            .Where(p => p.At > 0)
            .GroupBy(p => p.Line[..p.At].Trim())
            .ToDictionary(g => g.Key, g => g.Last().Line[(g.Last().At + 1)..].Trim());
        o.SendResource = _oauthResource.IsChecked == true;
    }

    private void ShowOAuthStatus(McpServerConfig? config)
    {
        var oauth = config?.OAuth;
        if (oauth is not { IsSignedIn: true })
        {
            _oauthStatus.Text = Strings.McpOpt_NotSignedIn;
            return;
        }
        var text = oauth.ExpiresUtc is { } until
            ? string.Format(CultureInfo.CurrentCulture, Strings.McpOpt_SignedInUntil, until.ToLocalTime().ToString("g", CultureInfo.CurrentCulture))
            : Strings.McpOpt_SignedIn;
        text += " " + (oauth.RefreshToken.Length > 0 ? Strings.McpOpt_Renewed : Strings.McpOpt_NotRenewed);
        if (oauth.GrantedScopes.Length > 0) text += " " + string.Format(CultureInfo.CurrentCulture, Strings.McpOpt_Scopes2, LanguageManager.Data(oauth.GrantedScopes));
        _oauthStatus.Text = text;
    }

    /// <summary>Signs the server being edited in through the browser; pressed again while waiting, it stops waiting.</summary>
    private async Task SignInAsync()
    {
        if (_signInCancel is not null)
        {
            _signInCancel.Cancel();
            return;
        }
        CommitServerEditor();
        if (_editing is not { } config || _signIn is null) return;
        config.OAuth.Enabled = true;
        _signInCancel = new CancellationTokenSource();
        _signIn.Content = Strings.McpOpt_StopWaiting;
        AutomationProperties.SetName(_signIn, Strings.McpOpt_StopWaiting);
        _oauthStatus.Text = Strings.McpOpt_Waiting;
        try
        {
            await McpOAuth.SignInAsync(config, uri => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(uri.OriginalString) { UseShellExecute = true }),
                line => _hub?.Log($"[{config.Name}] {line}"), _signInCancel.Token);
            _oauthTouched.Add(config.Id);
            ShowOAuthStatus(config);
            _mcpTestResult.Text = Strings.McpOpt_SignedInTest;
            Activate();
        }
        catch (OperationCanceledException)
        {
            _oauthStatus.Text = Strings.McpOpt_StoppedWaiting;
        }
        catch (Exception ex) when (ex is McpException or System.Net.Http.HttpRequestException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            _oauthStatus.Text = ex.Message;
        }
        finally
        {
            _signInCancel.Dispose();
            _signInCancel = null;
            _signIn.Content = Strings.McpOpt_SignIn;
            AutomationProperties.SetName(_signIn, Strings.McpOpt_SignIn);
        }
    }

    private void SignOut()
    {
        if (_editing is not { } config) return;
        config.OAuth.ClearTokens();
        _oauthTouched.Add(config.Id);
        ShowOAuthStatus(config);
    }

    /// <summary>
    /// OK: the servers into the settings, which the caller saves.  Tokens refreshed while this window was open went to
    /// the saved servers; this window's copies keep them, unless signed in or out here.
    /// </summary>
    private void ApplyMcp()
    {
        CommitServerEditor();
        foreach (var server in _servers.Where(s => s.Name.Trim().Length == 0)) server.Name = server.Id;
        foreach (var server in _servers.Where(s => !_oauthTouched.Contains(s.Id)))
            if (_settings.Assistant.McpServers.FirstOrDefault(s => s.Id == server.Id) is { } saved
                && string.Equals(saved.Url.Trim(), server.Url.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                server.OAuth.TakeTokensFrom(saved.OAuth);
                server.Credentials.TakeTokenFrom(saved.Credentials);
            }
        _settings.Assistant.McpServers = _servers.Select(s => s.Clone()).ToList();
    }
}
