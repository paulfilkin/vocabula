using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using Vocabula.Ai;
using Vocabula.Ai.Mcp;

namespace Vocabula.Tests;

/// <summary>
/// Other MCP servers for the Assistant (#22): reading a Claude Desktop configuration, tool policies, the names the model
/// sees, choosing which tools fit in a request (ToolBudget and find_tools), and the client against a stand-in server
/// over Streamable HTTP.
/// </summary>
public sealed class McpClientTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public void A_Claude_configuration_gives_its_servers_with_their_details()
    {
        const string json = """
            {
              // Claude Desktop allows comments
              "mcpServers": {
                "Language Weaver": { "command": "npx", "args": ["-y", "lw-mcp"], "env": { "LW_KEY": "secret" } },
                "weava": { "url": "https://mcp.example.com/mcp", "headers": { "X-Team": "terms" } },
                "old one": { "command": "uvx", "args": ["old"], "disabled": true },
              }
            }
            """;
        var servers = McpServerConfig.ImportFromJson(json, ["weava"]);
        Assert.Equal(3, servers.Count);

        var lw = servers[0];
        Assert.Equal(("Language Weaver", "language_weaver", McpTransportKind.Stdio, "npx"), (lw.Name, lw.Id, lw.Transport, lw.Command));
        Assert.Equal(["-y", "lw-mcp"], lw.Arguments);
        Assert.Equal("secret", lw.Environment["LW_KEY"]);

        // An id already taken gets a number.
        var weava = servers[1];
        Assert.Equal(("weava2", McpTransportKind.Http, "https://mcp.example.com/mcp"), (weava.Id, weava.Transport, weava.Url));
        Assert.Equal("terms", weava.Headers["X-Team"]);
        Assert.False(servers[2].Enabled);
    }

    [Fact]
    public void A_tools_policy_is_its_own_then_read_only_then_the_servers()
    {
        var config = new McpServerConfig { DefaultPolicy = ToolPolicy.Ask };
        var reads = new McpToolInfo { Name = "lookup", ReadOnly = true };
        var writes = new McpToolInfo { Name = "add_term" };
        Assert.Equal(ToolPolicy.Ask, config.PolicyFor(reads));
        config.AllowReadOnlyTools = true;
        Assert.Equal(ToolPolicy.Allow, config.PolicyFor(reads));
        Assert.Equal(ToolPolicy.Ask, config.PolicyFor(writes));
        config.ToolPolicies["lookup"] = ToolPolicy.Off;
        Assert.Equal(ToolPolicy.Off, config.PolicyFor(reads));
    }

    [Fact]
    public void Tool_names_for_the_model_are_cleaned_and_kept_within_64_characters()
    {
        Assert.Equal("language_weaver__translate_text", AssistantTool.ModelName("language_weaver", "translate_text"));
        Assert.Equal("lw__translate_a_text", AssistantTool.ModelName("lw", "translate a.text"));
        var longName = AssistantTool.ModelName("trados_powershell", new string('x', 80));
        Assert.Equal(AssistantTool.MaxNameLength, longName.Length);
        Assert.NotEqual(longName, AssistantTool.ModelName("trados_powershell", new string('x', 79) + "y"));
    }

    private static AssistantTool Tool(string name, string? server = null, string description = "") => new()
    {
        Name = server is null ? name : AssistantTool.ModelName(server, name),
        OriginalName = server is null ? "" : name,
        ServerId = server,
        Source = server ?? "",
        Title = () => name,
        Description = description,
        Schema = Schema.Object(),
        Run = (_, _) => Task.FromResult(new ToolOutcome("")),
    };

    [Fact]
    public void When_not_every_tool_fits_vocabulas_own_and_find_tools_go_then_the_best_matches()
    {
        var own = Enumerable.Range(1, 5).Select(i => Tool($"own_{i}")).ToList();
        var external = new[]
        {
            Tool("list_projects", "trados", "Lists the projects in Trados Cloud."),
            Tool("translate_text", "lw", "Translates text with Language Weaver."),
            Tool("create_dictionary", "lw", "Creates a dictionary."),
            Tool("get_user", "trados", "Reads a user."),
        };
        var all = own.Concat(external).ToList();
        var find = ToolBudget.FindTools(() => all, () => [], _ => { });

        Assert.Equal(all, ToolBudget.Choose(all, 20, [], "anything", find));

        // Room for two of the four: the one used before, then the best match for the request, in their servers' order.
        var chosen = ToolBudget.Choose(all, 8, [external[3].Name], "translate this text", find);
        Assert.Equal(8, chosen.Count);
        Assert.Equal(own, chosen.Take(5));
        Assert.Contains(find, chosen);
        Assert.Equal([external[1].Name, external[3].Name], chosen.Where(t => !t.IsBuiltIn).Select(t => t.Name));

        Assert.Equal(external[0].Name, ToolBudget.Search(all, "projects", 5).Single().Name);
        Assert.Equal(128, ToolBudget.LimitFromError("Invalid 'tools': array too long. Expected an array with maximum length 128, but got 190"));
    }

    [Fact]
    public async Task Find_tools_finds_and_remembers_the_tools_not_sent()
    {
        var external = new[] { Tool("translate_text", "lw", "Translates text."), Tool("list_projects", "trados", "Lists projects.") };
        var found = new List<string>();
        var find = ToolBudget.FindTools(() => external, () => [external[1].Name], names => found.AddRange(names));
        var outcome = await find.Run(new JsonObject { ["query"] = "translate" }, Cancel);
        Assert.False(outcome.IsError);
        Assert.Equal([external[0].Name], found);
        Assert.Contains("lw__translate_text", outcome.Content);
    }

    // ---- The client against a stand-in server ----

    /// <summary>
    /// A stand-in MCP server over Streamable HTTP on this computer: initialize gives a session id, tools/list two tools
    /// (one read-only), tools/call echoes its argument; a request without the session id after initialize is refused.
    /// </summary>
    internal sealed class StandIn : IDisposable
    {
        private readonly HttpListener _listener = new();
        private readonly CancellationTokenSource _stop = new();

        public StandIn()
        {
            var port = FreePort();
            Url = $"http://localhost:{port}/mcp/";
            _listener.Prefixes.Add(Url);
            _listener.Start();
            _ = Task.Run(Serve);
        }

        public string Url { get; }
        public List<string> Methods { get; } = [];

        /// <summary>The Authorization header of each request (#66).</summary>
        public List<string> Authorizations { get; } = [];

        /// <summary>Every request is refused with 403, as a server that hasn't enabled the caller (#66).</summary>
        public bool Refuse { get; set; }

        /// <summary>tools/call answers with this text as an error (Weava's daily limit, #110); null for the echo.</summary>
        public string? CallError { get; set; }

        /// <summary>tools/call answers with these content parts, as JSON (#139); null for the echo.</summary>
        public string? CallContent { get; set; }

        /// <summary>The answer in <see cref="CallContent"/> is reported as an error (#139).</summary>
        public bool CallFails { get; set; }

        private static int FreePort()
        {
            var socket = new TcpListener(IPAddress.Loopback, 0);
            socket.Start();
            var port = ((IPEndPoint)socket.LocalEndpoint).Port;
            socket.Stop();
            return port;
        }

        private async Task Serve()
        {
            while (!_stop.IsCancellationRequested)
            {
                HttpListenerContext context;
                try { context = await _listener.GetContextAsync(); }
                catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException) { return; }
                await Answer(context);
            }
        }

        private async Task Answer(HttpListenerContext context)
        {
            var response = context.Response;
            lock (Authorizations) Authorizations.Add(context.Request.Headers["Authorization"] ?? "");
            if (Refuse)
            {
                response.StatusCode = 403;
                response.Close();
                return;
            }
            if (context.Request.HttpMethod == "DELETE")
            {
                response.StatusCode = 200;
                response.Close();
                return;
            }
            using var reader = new StreamReader(context.Request.InputStream, Encoding.UTF8);
            var message = JsonNode.Parse(await reader.ReadToEndAsync())!.AsObject();
            var method = message["method"]!.GetValue<string>();
            lock (Methods) Methods.Add(method);
            if (method != "initialize" && context.Request.Headers["Mcp-Session-Id"] != "s-1")
            {
                response.StatusCode = 400;
                response.Close();
                return;
            }
            if (message["id"] is null)
            {
                response.StatusCode = 202;
                response.Close();
                return;
            }
            JsonNode result = method switch
            {
                "initialize" => new JsonObject { ["protocolVersion"] = "2025-06-18", ["serverInfo"] = new JsonObject { ["name"] = "stand-in", ["version"] = "1.0" }, ["capabilities"] = new JsonObject() },
                "tools/list" => new JsonObject
                {
                    ["tools"] = new JsonArray(
                        new JsonObject { ["name"] = "echo", ["description"] = "Says it back.", ["inputSchema"] = new JsonObject { ["type"] = "object", ["properties"] = new JsonObject { ["text"] = new JsonObject { ["type"] = "string" } } }, ["annotations"] = new JsonObject { ["readOnlyHint"] = true } },
                        new JsonObject { ["name"] = "erase", ["description"] = "Deletes.", ["annotations"] = new JsonObject { ["destructiveHint"] = true } }),
                },
                "tools/call" when CallError is { } error => new JsonObject { ["isError"] = true, ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = error }) },
                "tools/call" when CallContent is { } parts => CallFails
                    ? new JsonObject { ["isError"] = true, ["content"] = JsonNode.Parse(parts) }
                    : new JsonObject { ["content"] = JsonNode.Parse(parts) },
                "tools/call" => new JsonObject { ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = "echo: " + message["params"]?["arguments"]?["text"] }) },
                _ => new JsonObject(),
            };
            var answer = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = message["id"]!.DeepClone(), ["result"] = result };
            if (method == "initialize") response.AddHeader("Mcp-Session-Id", "s-1");
            var bytes = Encoding.UTF8.GetBytes(answer.ToJsonString());
            response.ContentType = "application/json";
            response.ContentLength64 = bytes.Length;
            await response.OutputStream.WriteAsync(bytes);
            response.Close();
        }

        public void Dispose()
        {
            _stop.Cancel();
            _listener.Close();
        }
    }

    // ---- Weava and Trados Cloud accounts (#66) ----

    [Fact]
    public void Weava_is_added_with_its_address_and_signs_in_with_a_Trados_Cloud_account_or_its_own_credentials()
    {
        var weava = McpPresets.Weava("acc-1", ["weava"]);
        Assert.Equal(("Weava", "weava2", McpTransportKind.Http, McpPresets.WeavaUrl), (weava.Name, weava.Id, weava.Transport, weava.Url));
        Assert.True(weava.AllowReadOnlyTools);
        Assert.Equal(ToolPolicy.Ask, weava.DefaultPolicy);
        Assert.Equal("acc-1", weava.TradosAccount);
        Assert.False(weava.OAuth.Enabled);
        Assert.True(McpPresets.IsWeava(weava));
        // Without an account: its own client ID and secret, never the browser (#110).
        var own = McpPresets.Weava(null, []);
        Assert.Equal("", own.TradosAccount);
        Assert.False(own.OAuth.Enabled);
        Assert.False(McpPresets.IsWeava(new McpServerConfig { Transport = McpTransportKind.Http, Url = "https://mcp.example.com/mcp" }));
        Assert.Equal("Weava", SetupPlan.FromUrl(McpPresets.WeavaUrl).Name);
    }

    // ---- Weava's own connection (#110) ----

    [Fact]
    public void A_Weava_server_saved_with_browser_sign_in_or_headers_is_corrected_and_keeps_its_policies()
    {
        var old = McpPresets.Weava(null, []);
        old.OAuth.Enabled = true;
        old.OAuth.ClientId = "typed";
        old.Headers["Authorization"] = "Bearer pasted";
        old.ToolPolicies["lw_translate"] = ToolPolicy.Allow;
        // As settings.json holds it.
        var loaded = System.Text.Json.JsonSerializer.Deserialize<McpServerConfig>(System.Text.Json.JsonSerializer.Serialize(old))!;
        Assert.True(McpPresets.Correct(loaded));
        Assert.False(loaded.OAuth.Enabled);
        Assert.Equal("", loaded.OAuth.ClientId);
        Assert.Empty(loaded.Headers);
        Assert.Equal(ToolPolicy.Allow, loaded.ToolPolicies["lw_translate"]);
        Assert.False(McpPresets.Correct(loaded));

        // Another server keeps its browser sign-in and headers.
        var other = new McpServerConfig { Transport = McpTransportKind.Http, Url = "https://mcp.example.com/mcp", Headers = { ["X-Team"] = "terms" } };
        other.OAuth.Enabled = true;
        Assert.False(McpPresets.Correct(other));
        Assert.True(other.OAuth.Enabled);
        Assert.Single(other.Headers);
    }

    [Fact]
    public void Weavas_daily_limit_is_recognised()
    {
        Assert.True(McpPresets.IsDailyLimit("Daily usage limit reached for MCP tool calls"));
        Assert.False(McpPresets.IsDailyLimit("Unexpected keyword argument"));
        Assert.False(McpPresets.IsDailyLimit(null));
    }

    /// <summary>A stand-in sign-in service: a token for the right client ID and secret, 401 for any other.</summary>
    private sealed class TokenStandIn : IDisposable
    {
        private readonly HttpListener _listener = new();

        public TokenStandIn()
        {
            var socket = new TcpListener(IPAddress.Loopback, 0);
            socket.Start();
            var port = ((IPEndPoint)socket.LocalEndpoint).Port;
            socket.Stop();
            Url = $"http://localhost:{port}/oauth/token/";
            _listener.Prefixes.Add(Url);
            _listener.Start();
            _ = Task.Run(Serve);
        }

        public string Url { get; }
        public int Requests;

        private async Task Serve()
        {
            while (true)
            {
                HttpListenerContext context;
                try { context = await _listener.GetContextAsync(); }
                catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException) { return; }
                Interlocked.Increment(ref Requests);
                using var reader = new StreamReader(context.Request.InputStream, Encoding.UTF8);
                var body = JsonNode.Parse(await reader.ReadToEndAsync())!;
                bool right = body["client_id"]?.GetValue<string>() == "weava-client" && body["client_secret"]?.GetValue<string>() == "weava-secret";
                var answer = right ? new JsonObject { ["access_token"] = "fresh-" + Requests, ["expires_in"] = 3600 }
                    : new JsonObject { ["error"] = "access_denied", ["error_description"] = "Unauthorized" };
                context.Response.StatusCode = right ? 200 : 401;
                var bytes = Encoding.UTF8.GetBytes(answer.ToJsonString());
                context.Response.ContentType = "application/json";
                await context.Response.OutputStream.WriteAsync(bytes);
                context.Response.Close();
            }
        }

        public void Dispose() => _listener.Close();
    }

    private static McpServerConfig WeavaAt(string url, string clientId, string secret)
    {
        var config = McpPresets.Weava(null, []);
        config.Url = url;
        config.TimeoutSeconds = 10;
        config.Credentials.ClientId = clientId;
        config.Credentials.ClientSecret = secret.Length > 0 ? Vocabula.Core.SecretStore.Protect(secret) : "";
        return config;
    }

    [Fact]
    public async Task Weava_signs_in_with_its_own_client_ID_and_secret_keeps_the_token_and_words_its_refusals()
    {
        var auth = McpTradosSignIn.AuthAddress;
        using var tokens = new TokenStandIn();
        using var server = new StandIn();
        McpPresets.TestHost.Value = "localhost";
        McpTradosSignIn.AuthAddress = tokens.Url;
        var saved = 0;
        void Count(McpServerConfig _) => Interlocked.Increment(ref saved);
        McpOAuth.TokensChanged += Count;
        try
        {
            var config = WeavaAt(server.Url, "weava-client", "weava-secret");
            // A typed header is never sent to Weava.
            config.Headers["Authorization"] = "Bearer typed";
            var (ok, message, tools) = await McpHub.TestAsync(config, _ => { }, Cancel);
            Assert.True(ok, message);
            Assert.Equal(2, tools.Count);
            Assert.All(server.Authorizations.Where(a => a.Length > 0), a => Assert.Equal("Bearer fresh-1", a));
            // The stand-in has no transformation tools, which the result explains.
            Assert.Contains(Vocabula.Resources.Strings.McpSrv_WeavaNoTransform, message);

            // The token is kept with the server, saved, and reused.
            Assert.Equal("weava-client", config.Credentials.TokenClient);
            Assert.Equal("fresh-1", Vocabula.Core.SecretStore.Unprotect(config.Credentials.Token));
            Assert.True(saved > 0);
            Assert.True((await McpHub.TestAsync(config, _ => { }, Cancel)).Ok);
            Assert.Equal(1, tokens.Requests);

            // Weava refuses the token: the client isn't registered for the tenant.
            server.Refuse = true;
            var (refused, why, _) = await McpHub.TestAsync(config, _ => { }, Cancel);
            Assert.False(refused);
            Assert.Contains(Vocabula.Resources.Strings.McpSrv_WeavaRefused, why);
            server.Refuse = false;

            // The sign-in service refuses the client ID and secret.
            var wrong = WeavaAt(server.Url, "weava-client", "not-the-secret");
            var (rejected, said, _) = await McpHub.TestAsync(wrong, _ => { }, Cancel);
            Assert.False(rejected);
            Assert.StartsWith(Vocabula.Resources.Strings.McpSrv_WeavaCredentialsRefused[..Vocabula.Resources.Strings.McpSrv_WeavaCredentialsRefused.IndexOf("{0}", StringComparison.Ordinal)], said);

            // Neither credentials nor an account.
            var none = WeavaAt(server.Url, "", "");
            var (empty, told, _) = await McpHub.TestAsync(none, _ => { }, Cancel);
            Assert.False(empty);
            Assert.Equal(Vocabula.Resources.Strings.McpSrv_WeavaNoCredentials, told);
        }
        finally
        {
            McpOAuth.TokensChanged -= Count;
            McpTradosSignIn.AuthAddress = auth;
            McpPresets.TestHost.Value = null;
        }
    }

    [Fact]
    public async Task Weava_signs_in_with_a_Trados_Cloud_account_that_has_no_account_ID()
    {
        var accounts = McpTradosSignIn.Accounts;
        using var server = new StandIn();
        McpPresets.TestHost.Value = "localhost";
        try
        {
            var cloud = Accounts(out var id);
            cloud.Accounts[0].TenantId = "";
            McpTradosSignIn.Accounts = () => cloud;
            var config = WeavaAt(server.Url, "", "");
            config.TradosAccount = id;
            var (ok, message, _) = await McpHub.TestAsync(config, _ => { }, Cancel);
            Assert.True(ok, message);
            Assert.Contains("Bearer kept-token", server.Authorizations);
        }
        finally
        {
            McpTradosSignIn.Accounts = accounts;
            McpPresets.TestHost.Value = null;
        }
    }

    [Fact]
    public async Task Weavas_daily_limit_in_a_tool_result_is_worded_for_the_person()
    {
        using var server = new StandIn { CallError = "Daily usage limit reached for MCP tool calls" };
        var config = new McpServerConfig { Id = "standin", Name = "Stand-in", Transport = McpTransportKind.Http, Url = server.Url, TimeoutSeconds = 10 };
        await using var hub = new McpHub();
        await hub.ApplyAsync([config], Cancel);
        var result = await hub.CallAsync("standin", "echo", new JsonObject { ["text"] = "x" }, Cancel);
        Assert.True(result.IsError);
        Assert.StartsWith(Vocabula.Resources.Strings.McpSrv_WeavaDailyLimit, result.Text);
    }

    /// <summary>A Trados Cloud account with a token kept and still good, so no sign-in request is made.</summary>
    private static Vocabula.Cloud.CloudSettings Accounts(out string id)
    {
        var account = new Vocabula.Cloud.CloudAccount { Name = "Test", TenantId = "tenant", ClientId = "client" };
        account.SetSecret("secret");
        account.SetToken("kept-token");
        account.TokenClient = "client";
        account.TokenExpiresUtc = DateTime.UtcNow.AddHours(2);
        id = account.Id;
        return new Vocabula.Cloud.CloudSettings { Accounts = [account] };
    }

    [Fact]
    public async Task A_server_signed_in_with_a_Trados_Cloud_account_gets_the_token_kept_for_it()
    {
        var accounts = McpTradosSignIn.Accounts;
        try
        {
            var cloud = Accounts(out var id);
            McpTradosSignIn.Accounts = () => cloud;
            using var server = new StandIn();
            var config = new McpServerConfig { Id = "weava", Name = "Weava", Transport = McpTransportKind.Http, Url = server.Url, TimeoutSeconds = 10, TradosAccount = id };
            var (ok, _, tools) = await McpHub.TestAsync(config, _ => { }, Cancel);
            Assert.True(ok);
            Assert.Equal(2, tools.Count);
            Assert.Contains("Bearer kept-token", server.Authorizations);
            Assert.All(server.Authorizations.Where(a => a.Length > 0), a => Assert.Equal("Bearer kept-token", a));

            // Refused: the words say the account's application isn't enabled for the server.
            server.Refuse = true;
            var (refused, message, _) = await McpHub.TestAsync(config, _ => { }, Cancel);
            Assert.False(refused);
            Assert.Contains(Vocabula.Resources.Strings.McpSrv_TradosRefused, message);

            // An account no longer set up.
            config.TradosAccount = "gone";
            var (missing, why, _) = await McpHub.TestAsync(config, _ => { }, Cancel);
            Assert.False(missing);
            Assert.Contains(Vocabula.Resources.Strings.McpSrv_TradosNoAccount, why);
        }
        finally
        {
            McpTradosSignIn.Accounts = accounts;
        }
    }

    [Fact]
    public async Task The_client_connects_lists_the_tools_and_calls_one_over_HTTP()
    {
        using var server = new StandIn();
        var config = new McpServerConfig { Id = "standin", Name = "Stand-in", Transport = McpTransportKind.Http, Url = server.Url, TimeoutSeconds = 10 };

        var (ok, _, tools) = await McpHub.TestAsync(config, _ => { }, Cancel);
        Assert.True(ok);
        Assert.Equal(["echo", "erase"], tools.Select(t => t.Name));
        Assert.True(tools[0].ReadOnly);
        Assert.True(tools[1].Destructive);

        await using var hub = new McpHub();
        await hub.ApplyAsync([config], Cancel);
        var state = hub.State("standin")!;
        Assert.Equal(McpServerStatus.Connected, state.Status);
        var result = await hub.CallAsync("standin", "echo", new JsonObject { ["text"] = "Terminologie" }, Cancel);
        Assert.Equal(new McpCallResult("echo: Terminologie", false), result);
        Assert.Contains("notifications/initialized", server.Methods);

        // Switched off, the server is closed and its tools go.
        config.Enabled = false;
        await hub.ApplyAsync([config], Cancel);
        Assert.Equal(McpServerStatus.Off, hub.State("standin")!.Status);
        Assert.Empty(hub.State("standin")!.Tools);
    }

    // ---- Parts marked for the person (#139) ----

    /// <summary>One marked part and one unmarked, as a server built with the C# SDK sends them.</summary>
    internal const string MixedContent = """
        [
          { "type": "text", "text": "**Short answer**\n- One figure: 70.0%", "annotations": { "audience": ["user"] } },
          { "type": "text", "text": "The rest" }
        ]
        """;

    private static async Task<McpCallResult> CallAsync(string content, bool fails = false)
    {
        using var server = new StandIn { CallContent = content, CallFails = fails };
        await using var hub = new McpHub();
        await hub.ApplyAsync([new McpServerConfig { Id = "standin", Name = "Stand-in", Transport = McpTransportKind.Http, Url = server.Url, TimeoutSeconds = 10 }], Cancel);
        return await hub.CallAsync("standin", "echo", [], Cancel);
    }

    [Fact]
    public async Task A_part_marked_for_the_person_is_kept_apart_and_stays_in_the_text()
    {
        var mixed = await CallAsync(MixedContent);
        Assert.Equal("**Short answer**\n- One figure: 70.0%\nThe rest", mixed.Text);
        Assert.Equal(["**Short answer**\n- One figure: 70.0%"], mixed.ForPerson!);

        // Marked for both is marked for the person; the parts keep their order.
        var both = await CallAsync("""[{ "type": "text", "text": "a", "annotations": { "audience": ["user", "assistant"] } }, { "type": "text", "text": "b", "annotations": { "audience": ["user"] } }]""");
        Assert.Equal(["a", "b"], both.ForPerson!);
    }

    [Fact]
    public async Task An_error_has_nothing_for_the_person()
    {
        var failed = await CallAsync(MixedContent, fails: true);
        Assert.True(failed.IsError);
        Assert.Null(failed.ForPerson);
        Assert.Contains("70.0%", failed.Text);
    }

    [Theory]
    [InlineData("""{ "type": "text", "text": "t" }""")]
    [InlineData("""{ "type": "text", "text": "t", "annotations": { "audience": ["assistant"] } }""")]
    [InlineData("""{ "type": "text", "text": "t", "annotations": { "priority": 1 } }""")]
    [InlineData("""{ "type": "text", "text": "t", "annotations": { "audience": "user" } }""")]
    [InlineData("""{ "type": "text", "text": "t", "annotations": { "audience": [1, null, {}] } }""")]
    [InlineData("""{ "type": "text", "text": "t", "annotations": "user" }""")]
    public async Task A_part_without_the_mark_or_with_a_malformed_one_is_as_before(string part) =>
        Assert.Equal(new McpCallResult("t", false), await CallAsync($"[{part}]"));

    [Fact]
    public async Task Only_text_with_something_in_it_is_shown()
    {
        var result = await CallAsync("""[{ "type": "image", "mimeType": "image/png", "annotations": { "audience": ["user"] } }, { "type": "text", "text": " ", "annotations": { "audience": ["user"] } }]""");
        Assert.Null(result.ForPerson);
    }

    [Fact]
    public async Task A_server_that_cannot_be_reached_is_reported_and_not_connected()
    {
        var config = new McpServerConfig { Id = "nowhere", Name = "Nowhere", Transport = McpTransportKind.Http, Url = "http://127.0.0.1:9/mcp", TimeoutSeconds = 30 };
        // A long answer timeout: a refused connection can take seconds on a busy machine, and must be what is reported.
        var (ok, message, tools) = await McpHub.TestAsync(config, _ => { }, Cancel);
        Assert.False(ok);
        Assert.Empty(tools);
        Assert.Contains("127.0.0.1", message);

        await using var hub = new McpHub { Refuse = c => c.Id == "nowhere" ? "refused" : null };
        await hub.ApplyAsync([config], Cancel);
        Assert.Equal((McpServerStatus.Failed, "refused"), (hub.State("nowhere")!.Status, hub.State("nowhere")!.Message));
    }
}
