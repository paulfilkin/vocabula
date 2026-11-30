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
    public void Weava_is_added_with_its_address_and_signs_in_with_a_Trados_Cloud_account_or_the_browser()
    {
        var weava = McpPresets.Weava("acc-1", ["weava"]);
        Assert.Equal(("Weava", "weava2", McpTransportKind.Http, McpPresets.WeavaUrl), (weava.Name, weava.Id, weava.Transport, weava.Url));
        Assert.True(weava.AllowReadOnlyTools);
        Assert.Equal(ToolPolicy.Ask, weava.DefaultPolicy);
        Assert.Equal("acc-1", weava.TradosAccount);
        Assert.False(weava.OAuth.Enabled);
        Assert.True(McpPresets.IsWeava(weava));
        var browser = McpPresets.Weava(null, []);
        Assert.Equal("", browser.TradosAccount);
        Assert.True(browser.OAuth.Enabled);
        Assert.False(McpPresets.IsWeava(new McpServerConfig { Url = "https://mcp.example.com/mcp" }));
        Assert.Equal("Weava", SetupPlan.FromUrl(McpPresets.WeavaUrl).Name);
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
