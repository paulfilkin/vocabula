using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using Vocabula.Ai;
using Vocabula.Ai.Server;
using Vocabula.Ai.Tools;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Storage;

namespace Vocabula.Tests;

/// <summary>
/// The Assistant's terminology tools on a scratch termbase (TDD 12, #18): reading, searching, adding, changing and
/// deleting entries with Revert, batch changes, the checks, refusals that name the tool to use, and the MCP server's
/// handshake, list and call over the loopback address.  Also the library's AddEntries and UpdateEntries with UndoBatch.
/// </summary>
public sealed class AssistantToolTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "VocabulaTests", Guid.NewGuid().ToString("N"));
    private readonly TtbTermbase _tb;
    private readonly Host _host;
    private readonly Dictionary<string, AssistantTool> _tools;

    public AssistantToolTests()
    {
        Directory.CreateDirectory(_folder);
        _tb = TtbTermbase.Create(Path.Combine(_folder, "Medical.ttb"), Definition());
        Add("printer", "Drucker", "Approved");
        Add("scanner", "Scanner", "Draft");
        Add("Printer", "Druckgerät", "Draft");
        _host = new Host(new HostTermbase(_tb, _tb.FilePath, false));
        _tools = new TermTools(_host).All().ToDictionary(t => t.Name);
    }

    public void Dispose()
    {
        _tb.Dispose();
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private static TermbaseDefinition Definition()
    {
        var def = new TermbaseDefinition { Name = "Medical" };
        def.Languages.Add(new IndexDefinition("English", "EN-GB"));
        def.Languages.Add(new IndexDefinition("German", "DE-DE"));
        def.Fields.Add(new FieldDefinition { Name = "Subject", Type = FieldType.Picklist, Picklist = { "Legal", "Medical" } });
        def.Fields.Add(new FieldDefinition { Name = "Definition" });
        def.Fields.Add(new FieldDefinition { Name = "Status", Type = FieldType.Picklist, Picklist = { "Approved", "Draft" } });
        def.Structure.Children.Insert(0, new StructureNode { Name = "Subject", Level = StructureLevel.Field, Multiple = false });
        def.IndexLevel!.Children.Insert(0, new StructureNode { Name = "Definition", Level = StructureLevel.Field });
        def.TermLevel!.Children.Add(new StructureNode { Name = "Status", Level = StructureLevel.Field, Multiple = false });
        return def;
    }

    private int Add(string english, string german, string status)
    {
        var entry = Entry.New();
        entry.AddLanguage("English", "EN-GB").AddTerm(english);
        entry.AddLanguage("German", "DE-DE").AddTerm(german).AddField("Status", status);
        return _tb.AddEntry(entry, "test");
    }

    private sealed class Host(HostTermbase termbase) : ITermHost
    {
        public List<HostTermbase> Open { get; } = [termbase];
        public int Writes;
        public List<int> Shown { get; } = [];
        public IReadOnlyList<HostTermbase> Termbases => Open;
        public HostTermbase? Chosen => Open.FirstOrDefault();
        public string? SourceLanguage => "English";
        public string? TargetLanguage => "German";
        public string UserName => "Assistant test";
        public bool ShowEntry(HostTermbase t, int entry) { Shown.Add(entry); return true; }
        public void AfterWrite(HostTermbase t) => Writes++;
        public string? ReadHelp(string? page) => page is null ? "index.md: Contents" : page == "searching.md" ? "# Searching" : null;
    }

    private async Task<ToolOutcome> Call(string tool, JsonObject args) =>
        _tools[tool].Check?.Invoke(args) ?? await _tools[tool].Run(args, CancellationToken.None);

    private static JsonObject Json(string text) => (JsonObject)JsonNode.Parse(text)!;

    [Fact]
    public async Task Termbases_and_definitions_are_read_by_id_never_by_path()
    {
        var list = await Call("list_termbases", []);
        Assert.DoesNotContain(_folder, list.Content, StringComparison.OrdinalIgnoreCase);
        var id = (string)Json(list.Content)["termbases"]![0]!["id"]!;
        Assert.Matches("^t-[0-9a-f]{8}$", id);
        Assert.Equal(TermIds.Of(_tb.FilePath.ToLowerInvariant()), id);

        var def = Json((await Call("get_termbase", new JsonObject { ["termbase"] = id })).Content);
        var status = def["fields"]!.AsArray().Single(f => (string)f!["name"]! == "Status")!;
        Assert.Equal("picklist", (string)status["type"]!);
        Assert.Equal("term", (string)status["places"]![0]!["place"]!);
        Assert.True((bool)status["places"]![0]!["once"]!);

        // A wrong id says where the right ones come from.
        var wrong = await Call("get_termbase", new JsonObject { ["termbase"] = "t-00000000" });
        Assert.True(wrong.IsError);
        Assert.Contains("list_termbases", wrong.Content);
    }

    [Fact]
    public async Task A_search_gives_the_model_hits_and_draws_them_for_the_person()
    {
        var outcome = await Call("search_terms", new JsonObject { ["text"] = "printers" });
        var hits = Json(outcome.Content)["hits"]!.AsArray();
        Assert.Equal(2, hits.Count);
        Assert.All(hits, h => Assert.Equal("word form", (string)h!["match"]!));
        var list = Assert.IsType<EntryList>(outcome.Show);
        Assert.Equal(2, list.Rows.Count);

        var german = await Call("search_terms", new JsonObject { ["text"] = "druck", ["language"] = "DE-DE", ["mode"] = "starts_with" });
        Assert.Equal(2, Json(german.Content)["found"]!.GetValue<int>());
        var bad = await Call("search_terms", new JsonObject { ["text"] = "x", ["language"] = "French" });
        Assert.Contains("English (EN-GB)", bad.Content);
    }

    [Fact]
    public async Task Entries_are_read_listed_and_shown()
    {
        var entry = Json((await Call("get_entry", new JsonObject { ["entries"] = new JsonArray(1, 99) })).Content);
        var e = entry["entries"]![0]!;
        Assert.Equal("Drucker", (string)e["languages"]![1]!["terms"]![0]!["term"]!);
        Assert.Equal("Approved", (string)e["languages"]![1]!["terms"]![0]!["fields"]![0]!["value"]!);
        Assert.Equal(99, entry["not_found"]![0]!.GetValue<int>());

        var page = Json((await Call("list_entries", new JsonObject { ["limit"] = 2 })).Content);
        Assert.Equal(3, page["total_terms"]!.GetValue<int>());
        Assert.Equal(2, page["next_offset"]!.GetValue<int>());

        await Call("show_entry", new JsonObject { ["entry"] = 2 });
        Assert.Equal([2], _host.Shown);
        Assert.Contains("# Searching", (await Call("read_help", new JsonObject { ["page"] = "searching.md" })).Content);
    }

    [Fact]
    public async Task Added_entries_are_checked_first_and_reverted_whole()
    {
        var args = new JsonObject
        {
            ["entries"] = new JsonArray(new JsonObject
            {
                ["fields"] = new JsonArray(new JsonObject { ["name"] = "subject", ["value"] = "medical" }),
                ["languages"] = new JsonArray(
                    new JsonObject { ["language"] = "English", ["terms"] = new JsonArray(new JsonObject { ["term"] = "stethoscope" }) },
                    new JsonObject { ["language"] = "DE-DE", ["terms"] = new JsonArray(new JsonObject { ["term"] = "Stethoskop", ["fields"] = new JsonArray(new JsonObject { ["name"] = "Status", ["value"] = "draft" }) }) }),
            }),
        };
        Assert.Null(_tools["add_entries"].Check!(args));
        Assert.Contains("stethoscope", _tools["add_entries"].Describe!(args));
        var outcome = await _tools["add_entries"].Run(args, CancellationToken.None);
        var id = Json(outcome.Content)["added"]![0]!.GetValue<int>();
        var stored = _tb.GetEntry(id)!;
        // Names and picklist values spelt as the definition spells them; history by the person in Settings.
        Assert.Equal("Medical", stored.Fields.Single(f => f.Type == "Subject").Value);
        Assert.Equal("Draft", stored.Language("German")!.Terms.Single().Fields.Single().Value);
        Assert.Contains(stored.Transactions, t => t.User == "Assistant test");
        Assert.Equal(4, _tb.EntryCount);

        Assert.Null(outcome.Undo!());
        Assert.Null(_tb.GetEntry(id));
        Assert.Equal(3, _tb.EntryCount);

        // A picklist value not in the list, an unknown field or language: refused before any card.
        var bad = new JsonObject { ["entries"] = new JsonArray(new JsonObject { ["fields"] = new JsonArray(new JsonObject { ["name"] = "Subject", ["value"] = "Cooking" }), ["languages"] = new JsonArray(new JsonObject { ["language"] = "English", ["terms"] = new JsonArray(new JsonObject { ["term"] = "pan" }) }) }) };
        Assert.Contains("NotInPicklist", _tools["add_entries"].Check!(bad)!.Content);
        Assert.Contains("has no field", _tools["add_entries"].Check!(new JsonObject { ["entries"] = new JsonArray(new JsonObject { ["fields"] = new JsonArray(new JsonObject { ["name"] = "Colour", ["value"] = "x" }) }) })!.Content);
    }

    [Fact]
    public async Task Changes_keep_the_rest_of_the_entry_and_revert()
    {
        var before = _tb.GetStoredText(1);
        var args = new JsonObject
        {
            ["entries"] = new JsonArray(new JsonObject
            {
                ["entry"] = 1,
                ["changes"] = new JsonArray(
                    new JsonObject { ["op"] = "set_field", ["field"] = "Status", ["value"] = "draft", ["language"] = "German", ["term"] = "Drucker" },
                    new JsonObject { ["op"] = "set_field", ["field"] = "Definition", ["value"] = "A machine that prints.", ["language"] = "English" },
                    new JsonObject { ["op"] = "add_term", ["language"] = "English", ["term"] = "printing device" },
                    new JsonObject { ["op"] = "change_term", ["language"] = "German", ["term"] = "Drucker", ["to"] = "Druckmaschine" }),
            }),
        };
        Assert.Null(_tools["update_entries"].Check!(args));
        var outcome = await _tools["update_entries"].Run(args, CancellationToken.None);
        Assert.False(outcome.IsError, outcome.Content);
        var entry = _tb.GetEntry(1)!;
        Assert.Equal(["printer", "printing device"], entry.Language("English")!.Terms.Select(t => t.Text));
        Assert.Equal("Druckmaschine", entry.Language("German")!.Terms.Single().Text);
        Assert.Equal("Draft", entry.Language("German")!.Terms.Single().Fields.Single().Value);
        Assert.Equal("A machine that prints.", entry.Language("English")!.Fields.Single().Value);

        Assert.Null(outcome.Undo!());
        Assert.Equal(before, _tb.GetStoredText(1));

        // A field placed once can't be added twice; a term that isn't there is said.
        var twice = new JsonObject { ["entries"] = new JsonArray(new JsonObject { ["entry"] = 1, ["changes"] = new JsonArray(new JsonObject { ["op"] = "add_field", ["field"] = "Status", ["value"] = "Draft", ["language"] = "German", ["term"] = "Drucker" }) }) };
        Assert.Contains("RepeatedField", _tools["update_entries"].Check!(twice)!.Content);
        var missing = new JsonObject { ["entries"] = new JsonArray(new JsonObject { ["entry"] = 1, ["changes"] = new JsonArray(new JsonObject { ["op"] = "remove_term", ["language"] = "German", ["term"] = "Kopierer" }) }) };
        Assert.Contains("no German term Kopierer", _tools["update_entries"].Check!(missing)!.Content);
    }

    [Fact]
    public async Task Deleting_always_asks_and_reverts()
    {
        Assert.True(_tools["delete_entries"].AlwaysAsks);
        var outcome = await Call("delete_entries", new JsonObject { ["entries"] = new JsonArray(2) });
        Assert.Null(_tb.GetEntry(2));
        Assert.Null(outcome.Undo!());
        Assert.NotNull(_tb.GetEntry(2));
        Assert.Contains("no entry 7", (await Call("delete_entries", new JsonObject { ["entries"] = new JsonArray(7) })).Content);
    }

    [Fact]
    public async Task A_batch_change_is_previewed_then_run_and_reverted()
    {
        var args = new JsonObject { ["verb"] = "change", ["field"] = "Status", ["match"] = "exactly", ["text"] = "Draft", ["value"] = "approved" };
        var preview = Json((await Call("preview_batch", args)).Content);
        Assert.Equal(2, preview["would_change"]!.GetValue<int>());
        Assert.Contains("2", _tools["run_batch"].Describe!(args));
        var outcome = await Call("run_batch", args);
        Assert.Equal(2, Json(outcome.Content)["changed"]!.GetValue<int>());
        Assert.All(_tb.EntryIds().Select(i => _tb.GetEntry(i)!), e => Assert.Equal("Approved", e.Language("German")!.Terms.Single().Fields.Single().Value));
        Assert.Null(outcome.Undo!());
        Assert.Equal("Draft", _tb.GetEntry(2)!.Language("German")!.Terms.Single().Fields.Single().Value);
    }

    [Fact]
    public async Task The_checks_find_duplicates_gaps_and_inconsistent_translations()
    {
        var duplicates = Json((await Call("find_duplicates", new JsonObject { ["language"] = "English" })).Content);
        Assert.Equal(1, duplicates["groups_found"]!.GetValue<int>());

        var inconsistent = Json((await Call("find_inconsistencies", [])).Content);
        var found = inconsistent["cases"]![0]!;
        Assert.Equal(2, found["entries"]!.AsArray().Count);

        var noDefinition = Json((await Call("find_missing", new JsonObject { ["field"] = "Definition", ["language"] = "English" })).Content);
        Assert.Equal(3, noDefinition["entries_found"]!.GetValue<int>());
        Assert.Equal(0, Json((await Call("check_entries", [])).Content)["entries_with_problems"]!.GetValue<int>());

        // Readiness for AI translation (#62): the fields it read, and a finding for each kind it counts.
        var readiness = Json((await Call("check_readiness", [])).Content);
        Assert.Equal("Status", readiness["status_field"]!.GetValue<string>());
        Assert.Equal(_tb.EntryIds().Count, readiness["entries_checked"]!.GetValue<int>());
        Assert.Equal(readiness["findings_found"]!.GetValue<int>(), readiness["counts"]!.AsObject().Sum(c => c.Value!.GetValue<int>()));
        Assert.All(readiness["findings"]!.AsArray(), f => Assert.Contains(f!["kind"]!.GetValue<string>(), readiness["counts"]!.AsObject().Select(c => c.Key)));

        // Merging keeps the first entry, with the second's German term, and reverts.
        var merge = await Call("merge_entries", new JsonObject { ["entries"] = new JsonArray(1, 3) });
        Assert.False(merge.IsError, merge.Content);
        Assert.Equal(["Drucker", "Druckgerät"], _tb.GetEntry(1)!.Language("German")!.Terms.Select(t => t.Text));
        Assert.Null(_tb.GetEntry(3));
        Assert.Null(merge.Undo!());
        Assert.NotNull(_tb.GetEntry(3));
    }

    [Fact]
    public void A_read_only_termbase_is_refused_before_any_card()
    {
        _tb.Dispose();
        using var readOnly = TtbTermbase.Open(_tb.FilePath, readOnly: true);
        var host = new Host(new HostTermbase(readOnly, readOnly.FilePath, false));
        var tools = new TermTools(host).All().ToDictionary(t => t.Name);
        Assert.Contains("read-only", tools["delete_entries"].Check!(new JsonObject { ["entries"] = new JsonArray(1) })!.Content);
    }

    [Fact]
    public void Added_entries_and_changes_undo_in_the_library()
    {
        var entry = Entry.New();
        entry.AddLanguage("English", "EN-GB").AddTerm("lancet");
        var (ids, undo) = _tb.AddEntries([entry], "test");
        Assert.Equal(1, undo.AddedCount);
        var changed = _tb.GetEntry(ids[0])!;
        changed.Language("English")!.Terms.Single().Text = "scalpel";
        var change = _tb.UpdateEntries([(changed, _tb.GetStoredText(ids[0]))], "test");
        // The added entry changed since: its add can't be undone, and nothing is.
        Assert.Equal(TermbaseError.BatchChangedSince, Assert.Throws<TermbaseException>(() => _tb.UndoBatch(undo, "Tester")).Error);
        _tb.UndoBatch(change, "Tester");
        _tb.UndoBatch(undo, "Tester");
        Assert.Null(_tb.GetEntry(ids[0]));
    }

    // ---- The MCP server ----

    private sealed class ServerHost(IReadOnlyList<AssistantTool> tools) : IMcpServerHost
    {
        public IReadOnlyList<AssistantTool> Tools() => tools;
        public string Instructions() => "Rules.";
        public Task<ToolOutcome> RunAsync(AssistantTool tool, JsonObject arguments, string client, CancellationToken gone, CancellationToken stop) => tool.Run(arguments, stop);
        public void Log(string line) { }
    }

    [Fact]
    public async Task The_server_needs_the_token_and_serves_the_tools()
    {
        var port = 48000 + Random.Shared.Next(1000);
        await using var server = new McpServer(new ServerHost(_tools.Values.ToList()), port, "secret");
        server.Start();
        using var http = new HttpClient();
        var ct = TestContext.Current.CancellationToken;
        var url = $"http://127.0.0.1:{port}/mcp";
        HttpRequestMessage Post(string body, string? token = "secret", string? session = null, string? origin = null)
        {
            var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            if (token is not null) request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
            if (session is not null) request.Headers.Add("Mcp-Session-Id", session);
            if (origin is not null) request.Headers.Add("Origin", origin);
            return request;
        }
        const string init = """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","clientInfo":{"name":"test"}}}""";

        Assert.Equal(HttpStatusCode.Unauthorized, (await http.SendAsync(Post(init, token: "wrong"), ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await http.SendAsync(Post(init, origin: "https://example.com"), ct)).StatusCode);

        var started = await http.SendAsync(Post(init), ct);
        Assert.Equal(HttpStatusCode.OK, started.StatusCode);
        var session = started.Headers.GetValues("Mcp-Session-Id").Single();
        Assert.Equal("vocabula", (string)Json(await started.Content.ReadAsStringAsync(ct))["result"]!["serverInfo"]!["name"]!);

        var list = Json(await (await http.SendAsync(Post("""{"jsonrpc":"2.0","id":2,"method":"tools/list"}""", session: session), ct)).Content.ReadAsStringAsync(ct));
        var tools = list["result"]!["tools"]!.AsArray();
        Assert.Contains(tools, t => (string)t!["name"]! == "search_terms");
        Assert.True((bool)tools.Single(t => (string)t!["name"]! == "delete_entries")!["annotations"]!["destructiveHint"]!);
        Assert.True((bool)tools.Single(t => (string)t!["name"]! == "get_entry")!["annotations"]!["readOnlyHint"]!);

        var call = Json(await (await http.SendAsync(Post("""{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"search_terms","arguments":{"text":"scanner"}}}""", session: session), ct)).Content.ReadAsStringAsync(ct));
        Assert.False((bool)call["result"]!["isError"]!);
        Assert.Contains("scanner", (string)call["result"]!["content"]![0]!["text"]!);
    }
}
