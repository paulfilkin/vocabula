using System.Globalization;
using System.Text.Json.Nodes;
using System.Windows;
using Vocabula.Ai;
using Vocabula.Ai.Tools;
using Vocabula.Resources;
using Vocabula.Ui;

namespace Vocabula;

/// <summary>
/// The main window's side of the Assistant (TDD 12): the session and its tools, what is on screen for the model, and the
/// termbases as the tools see them.  The session runs on this window's thread, so tools read and change the termbases
/// and panels directly.
/// </summary>
public partial class MainWindow : IAssistantHost, ITermHost, IExtractHost, ICloudHost, Ai.Server.IMcpServerHost
{
    private AssistantSession? _assistant;
    private IReadOnlyList<AssistantTool>? _tools;
    private AssistantPane? _pane;

    /// <summary>The Assistant, made when first needed (the pane is shown, or another program calls a tool).</summary>
    internal AssistantSession Assistant => _assistant ??= CreateAssistant();

    private AssistantSession CreateAssistant()
    {
        // Values put into translated sentences keep their own direction in Arabic and Hebrew (TDD 6.2).
        AssistantText.Data = LanguageManager.Data;
        AssistantText.Describe = ex => ex is Terminology.Storage.TermbaseException te ? LibraryText.Describe(te)
            : ex is Vocabula.Cloud.CloudException ce ? CloudText.Describe(ce.Failure) : ex.Message;
        // MCP servers signed in with a Trados Cloud account, such as Weava (#66), share its kept token.
        Ai.Mcp.McpTradosSignIn.Accounts = () => _settings.TradosCloud;
        Ai.Mcp.McpTradosSignIn.Save = () => _settings.Save();
        // Screenshot mode keeps no conversation.
        var session = new AssistantSession(this, _settings.ReadOnly ? null : ConversationStore.DefaultPath);
        session.Status += SetStatus;
        session.ShowForApproval = () =>
        {
            if (!AssistantOpen) ShowAssistant();
            if (_assistantPanel is { IsFolded: true } panel) panel.SetFolded(false);
        };
        // The other MCP servers (#22): connected now, never to vocabula itself, and the pane's tools line follows them.
        // New tokens from a browser sign-in (refreshed, or refused and forgotten) are kept.
        session.Hub.Refuse = RefuseOwnServer;
        Ai.Mcp.McpOAuth.TokensChanged += McpTokensChanged;
        session.Hub.Changed += () => Dispatcher.BeginInvoke(() => _pane?.Refresh());
        if (!_settings.ReadOnly) _ = session.Hub.ApplyAsync(_settings.Assistant.McpServers, CancellationToken.None);
        return session;
    }

    /// <summary>
    /// A server's browser sign-in, or Weava's own client ID and secret (#110), got new tokens in a working copy (the hub's
    /// or Settings'): they go into the saved server with the same id and address, and are saved (#22).
    /// </summary>
    private void McpTokensChanged(Ai.Mcp.McpServerConfig changed)
    {
        void Keep()
        {
            var saved = _settings.Assistant.McpServers.FirstOrDefault(s => string.Equals(s.Id, changed.Id, StringComparison.OrdinalIgnoreCase));
            if (saved == null || !string.Equals(saved.Url.Trim(), changed.Url.Trim(), StringComparison.OrdinalIgnoreCase)) return;
            if (!ReferenceEquals(saved, changed))
            {
                saved.OAuth.TakeTokensFrom(changed.OAuth);
                saved.Credentials.TakeTokenFrom(changed.Credentials);
            }
            _settings.Save();
        }
        if (Dispatcher.CheckAccess()) Keep();
        else Dispatcher.BeginInvoke(Keep);
    }

    /// <summary>
    /// Why not to connect to an MCP server, or null: vocabula's own relay or server, which would have the Assistant
    /// calling itself (#22, TDD 12.9).
    /// </summary>
    private string? RefuseOwnServer(Ai.Mcp.McpServerConfig config)
    {
        if (config.Transport == Ai.Mcp.McpTransportKind.Http)
        {
            return Uri.TryCreate(config.Url.Trim(), UriKind.Absolute, out var uri) && uri.IsLoopback && uri.Port == _settings.Assistant.Server.Port
                ? Strings.Asst_McpRefuseSelf : null;
        }
        var command = System.IO.Path.GetFileNameWithoutExtension(config.Command.Trim().Trim('"'));
        var own = System.IO.Path.GetFileNameWithoutExtension(Environment.ProcessPath ?? "vocabula");
        return string.Equals(command, own, StringComparison.OrdinalIgnoreCase) || config.Arguments.Contains("--mcp-relay", StringComparer.OrdinalIgnoreCase)
            ? Strings.Asst_McpRefuseSelf : null;
    }

    /// <summary>The Assistant with an invented exchange, for check pictures and reports (#139).</summary>
    internal void ShowAssistantSample() => AssistantSample.Fill(Assistant);

    /// <summary>The Assistant panel's body: the pane, made with the session.</summary>
    private FrameworkElement AssistantBody()
    {
        _pane ??= new AssistantPane(Assistant, _settings.Assistant, () => ShowSettings("Assistant")) { Announce = SetStatus };
        return _pane;
    }

    /// <summary>Ctrl+Shift+A (TDD 4.4): the Assistant on show and open, with the keyboard in its message box.</summary>
    private void FocusAssistant()
    {
        if (!AssistantOpen) ShowAssistant();
        if (_assistantPanel is { IsFolded: true } panel) panel.SetFolded(false, byPerson: true);
        _pane?.FocusInput();
    }

    /// <summary>After Settings › OK: the tools' policies again, and the pane's model line.</summary>
    private void AssistantSettingsChanged()
    {
        ApplyServer();
        if (_assistant is null) return;
        _assistant.ApplyPolicies();
        // The other MCP servers as now set: removed or switched off ones closed, changed ones connected again (#22).
        _ = _assistant.Hub.ApplyAsync(_settings.Assistant.McpServers, CancellationToken.None);
        _pane?.Refresh();
    }

    /// <summary>The window is closing: the server stops, a request still running stops, and the conversation is saved.</summary>
    private void ShutdownAssistant()
    {
        StopServer();
        _assistant?.Shutdown();
    }

    // ---- The MCP server for other programs (TDD 12) ----

    private Ai.Server.McpServer? _server;

    /// <summary>
    /// Starts the server when Settings › Other programs has it on (at start-up and after Settings), or stops it; a port
    /// already taken is said in the status bar.  Never in screenshot mode.
    /// </summary>
    private void ApplyServer()
    {
        var s = _settings.Assistant.Server;
        var token = Core.SecretStore.Unprotect(s.Token);
        var wanted = s.Enabled && !_settings.ReadOnly && token.Length > 0;
        if (_server is not null && (!wanted || _server.Port != s.Port || _serverToken != token)) StopServer();
        if (!wanted || _server is not null) return;
        var server = new Ai.Server.McpServer(this, s.Port, token);
        try
        {
            server.Start();
            _server = server;
            _serverToken = token;
        }
        catch (System.Net.Sockets.SocketException ex)
        {
            Core.Log.Warn($"The MCP server couldn't start on port {s.Port}: {ex.Message}");
            SetStatus(string.Format(Strings.Asst_ServerPortTaken, s.Port));
        }
    }

    private string _serverToken = "";

    private void StopServer()
    {
        if (_server is null) return;
        _ = _server.DisposeAsync().AsTask();
        _server = null;
    }

    IReadOnlyList<AssistantTool> Ai.Server.IMcpServerHost.Tools() =>
        Dispatcher.Invoke(() => Assistant.ToolsForPrograms());

    string Ai.Server.IMcpServerHost.Instructions() => Dispatcher.Invoke(() => Assistant.InstructionsForPrograms());

    /// <summary>A program's call, run on this window's thread so its approval shows in the pane.</summary>
    Task<ToolOutcome> Ai.Server.IMcpServerHost.RunAsync(AssistantTool tool, JsonObject arguments, string client, CancellationToken gone, CancellationToken stop) =>
        Dispatcher.InvokeAsync(() => Assistant.RunForProgramAsync(tool, arguments, client, stop, gone)).Task.Unwrap();

    void Ai.Server.IMcpServerHost.Log(string line) => Core.Log.Info(line);

    // ---- IAssistantHost ----

    AssistantSettings IAssistantHost.Settings => _settings.Assistant;

    void IAssistantHost.SaveSettings() => _settings.Save();

    IReadOnlyList<AssistantTool> IAssistantHost.Tools => _tools ??= [.. new TermTools(this).All(), .. new ExtractTools(this, this).All(), .. new CloudTools(this, this).All()];

    // ---- ICloudHost: the Trados Cloud tools (#17) ----

    IReadOnlyList<Cloud.CloudAccount> ICloudHost.CloudAccounts => _settings.TradosCloud.Ready;

    Cloud.CloudAccount? ICloudHost.DefaultCloudAccount => _settings.TradosCloud.Default;

    Cloud.CloudTermbaseService ICloudHost.ServiceFor(Cloud.CloudAccount account) => new(new Cloud.TradosCloudClient(account, _settings.Save));

    bool ICloudHost.CloudBusy => CloudWorkspace.IsBusy || TermbasesWorkspace.Actions.CloudBusy;

    private OpenTermbase? OpenOf(HostTermbase t) => Termbases.Items.FirstOrDefault(o => o.Termbase == t.Termbase);

    (string AccountId, string TermbaseId)? ICloudHost.CloudOf(HostTermbase t) =>
        OpenOf(t)?.Cloud is { } c ? (c.State.AccountId, c.State.TermbaseId) : null;

    HostTermbase? ICloudHost.OpenCopy(string accountId, string termbaseId) =>
        Termbases.Items.FirstOrDefault(o => o.Path == Cloud.CloudCopies.AddressOf(accountId, termbaseId)) is { } open ? Host(open) : null;

    (int Added, int Changed, int Deleted) ICloudHost.PendingChanges(HostTermbase t)
    {
        if (OpenOf(t)?.Cloud is not { } c) return (0, 0, 0);
        var (a, ch, d) = Cloud.CloudCopies.LocalChanges(c.State, t.Termbase);
        return (a.Count, ch.Count, d.Count);
    }

    async Task<HostTermbase> ICloudHost.OpenCloudAsync(Cloud.CloudAccount account, string termbaseId, CancellationToken cancel)
    {
        var service = ((ICloudHost)this).ServiceFor(account);
        var progress = new Progress<Cloud.TransferProgress>(p => SetStatus(Ui.Views.CloudWorkspace.Describe(p)));
        var open = await Termbases.OpenCloudAsync(service, account.Id, termbaseId, progress, cancel);
        Navigate("Termbases");
        TermbasesWorkspace.Selection.Select(open);
        SetStatus(string.Format(CultureInfo.CurrentCulture, Strings.Cl_Opened, LanguageManager.Data(open.Summary.Name), open.Summary.EntryCount));
        return Host(open);
    }

    Task<Cloud.CloudSaveResult> ICloudHost.SaveToCloudAsync(HostTermbase t, bool overwrite, CancellationToken cancel) =>
        Termbases.SaveToCloudAsync(OpenOf(t)!, overwrite, new Progress<Cloud.TransferProgress>(p => SetStatus(Ui.Views.CloudWorkspace.Describe(p))), cancel);

    Task<Cloud.CloudRefreshResult> ICloudHost.RefreshFromCloudAsync(HostTermbase t, CancellationToken cancel) =>
        Termbases.RefreshFromCloudAsync(OpenOf(t)!, new Progress<Cloud.TransferProgress>(p => SetStatus(Ui.Views.CloudWorkspace.Describe(p))), cancel);

    void ICloudHost.Uploaded(Cloud.CloudAccount account, Cloud.CloudTermbase termbase) => _ = CloudWorkspace.ShowUploadedAsync(account, termbase);

    // ---- IExtractHost: the extraction tools on the Extract workspace's own extraction (#16) ----

    Ai.Extraction.ExtractionSession IExtractHost.Session => ExtractWorkspace.Session;

    bool IExtractHost.IsBusy => ExtractWorkspace.IsBusy;

    Task IExtractHost.RunAsync(Func<IProgress<(Ai.Extraction.RunStage Stage, int Done, int Total)>, CancellationToken, Task> work, CancellationToken cancel) =>
        ExtractWorkspace.RunForTool(work, cancel);

    void IExtractHost.Refresh() => ExtractWorkspace.FromSession();

    IReadOnlyList<Terminology.Extraction.StudioProjectInfo> IExtractHost.StudioProjects => ExtractWorkspace.Sources.StudioProjectList;

    HostTermbase? IExtractHost.HostTermbaseOf(Terminology.Storage.TtbTermbase? termbase) =>
        termbase is null ? null : ((ITermHost)this).Termbases.FirstOrDefault(t => t.Termbase == termbase);

    IReadOnlyList<Cloud.CloudAccount> IExtractHost.CloudAccounts => _settings.TradosCloud.Ready;

    Cloud.CloudAccount? IExtractHost.DefaultCloudAccount => _settings.TradosCloud.Default;

    Task<IReadOnlyList<Cloud.CloudProject>> IExtractHost.CloudProjectsAsync(Cloud.CloudAccount account, CancellationToken cancel) =>
        ExtractWorkspace.Sources.CloudProjectsAsync(account, cancel);

    Task<(IReadOnlyList<Ai.Extraction.ExtractionSource> Added, IReadOnlyList<string> Problems)> IExtractHost.AddCloudProjectsAsync(Cloud.CloudAccount account, IReadOnlyList<Cloud.CloudProject> projects, CancellationToken cancel) =>
        ExtractWorkspace.Sources.AddCloudProjectsAsync(account, projects, cancel);

    /// <summary>
    /// What is on screen, for the model: the workspace, the interface language (the language to reply in), the open
    /// termbases by id and name, the chosen one, its source and target languages, the entry shown, the search, the
    /// filter and input model, and whether an entry is being edited.  Ids only, never paths.
    /// </summary>
    JsonObject IAssistantHost.Context()
    {
        var view = TermbasesWorkspace.Terms.ForAssistant();
        var json = new JsonObject
        {
            ["workspace"] = _workspace,
            ["interface_language"] = CultureInfo.CurrentUICulture.Name,
            ["open_termbases"] = new JsonArray(Termbases.Items.Select(t => (JsonNode)new JsonObject { ["id"] = TermIds.Of(t.Path), ["name"] = Host(t).Name }).ToArray()),
        };
        var selection = TermbasesWorkspace.Selection;
        if (selection.IsAll) json["chosen_termbase"] = "all";
        else if (selection.Current is { } current) json["chosen_termbase"] = TermIds.Of(current.Path);
        if (view.Source is { } source) json["source_language"] = source;
        if (view.Target is { } target) json["target_language"] = target;
        if (view.ShownTermbase is { } shown && view.Entry is { } entry)
        {
            var shownJson = new JsonObject { ["termbase"] = TermIds.Of(shown.Path), ["entry"] = entry };
            if (shown.Termbase.GetEntry(entry)?.Languages.FirstOrDefault()?.Terms.FirstOrDefault()?.Text is { } term) shownJson["term"] = term;
            json["entry_shown"] = shownJson;
        }
        if (view.Search is { } search) json["search"] = search;
        if (view.Filter is { } filter) json["filter"] = filter;
        if (view.InputModel is { } model) json["input_model"] = model;
        if (view.Editing) json["editing_an_entry"] = true;
        return json;
    }

    /// <summary>Where the person is, under their message: the workspace, the termbase and the languages.</summary>
    string IAssistantHost.ContextLine()
    {
        var parts = new List<string> { Workspaces.FirstOrDefault(w => w.Name == _workspace).Title?.Invoke() ?? _workspace };
        var selection = TermbasesWorkspace.Selection;
        if (selection.IsAll) parts.Add(Strings.Br_AllTermbases);
        else if (selection.Current is { } current) parts.Add(LanguageManager.Data(Host(current).Name));
        var view = TermbasesWorkspace.Terms.ForAssistant();
        if (view.Source is { } source)
            parts.Add(view.Target is { } target ? string.Format(Strings.Asst_LanguagePair, LanguageManager.Data(source), LanguageManager.Data(target)) : LanguageManager.Data(source));
        return string.Join(" · ", parts);
    }

    void IAssistantHost.OpenEntry(EntryRow row)
    {
        if (Termbases.Items.FirstOrDefault(t => TermIds.Of(t.Path) == row.TermbaseId) is { } open)
            ((ITermHost)this).ShowEntry(Host(open), row.Entry);
        else
            SetStatus(string.Format(Strings.Asst_TermbaseClosed, LanguageManager.Data(row.Termbase)));
    }

    // ---- ITermHost ----

    private static HostTermbase Host(OpenTermbase open) => new(open.Termbase, open.Path, open.IsSdltb, open.IsCloud, open.Unsaved);

    IReadOnlyList<HostTermbase> ITermHost.Termbases => Termbases.Items.Select(Host).ToList();

    HostTermbase? ITermHost.Chosen =>
        TermbasesWorkspace.Selection is { IsAll: false, Current: { } current } ? Host(current) : null;

    string? ITermHost.SourceLanguage => TermbasesWorkspace.Terms.ForAssistant().Source;

    string? ITermHost.TargetLanguage => TermbasesWorkspace.Terms.ForAssistant().Target;

    string ITermHost.UserName => _settings.UserName;

    bool ITermHost.ShowEntry(HostTermbase termbase, int entry)
    {
        var terms = TermbasesWorkspace.Terms;
        if (terms.IsEditing || Termbases.Items.FirstOrDefault(t => t.Termbase == termbase.Termbase) is not { } open) return false;
        Navigate("Termbases");
        // The Terms panel back on show and open, if it was removed or folded.
        if (TermbasesWorkspace.Layout.Panels.FirstOrDefault(p => p.Body == terms) is { } panel)
        {
            if (!TermbasesWorkspace.Layout.IsShown(panel)) TermbasesWorkspace.SetPanelShown(panel, true);
            if (panel.IsFolded) panel.SetFolded(false);
        }
        terms.ShowEntry(open, entry);
        return true;
    }

    void ITermHost.AfterWrite(HostTermbase termbase)
    {
        if (Termbases.Items.FirstOrDefault(t => t.Termbase == termbase.Termbase) is { } open) open.Refresh();
        TermbasesWorkspace.Terms.AfterAssistantChange();
    }

    string? ITermHost.ReadHelp(string? page)
    {
        if (page is null)
        {
            var lines = HelpContent.Pages().Select(p =>
            {
                var title = HelpContent.Load(p)?.Markdown.Split('\n').FirstOrDefault(l => l.StartsWith("# ", StringComparison.Ordinal))?[2..].Trim() ?? p;
                return $"{p}.md: {title}";
            });
            return string.Join("\n", lines);
        }
        var name = page.EndsWith(".md", StringComparison.OrdinalIgnoreCase) ? page[..^3] : page;
        return HelpContent.Load(name)?.Markdown;
    }
}
