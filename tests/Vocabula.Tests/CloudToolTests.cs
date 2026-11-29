using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using Vocabula.Ai;
using Vocabula.Ai.Tools;
using Vocabula.Cloud;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Storage;

namespace Vocabula.Tests;

/// <summary>
/// The Assistant's Trados Cloud tools (#17, TDD 12.3, 13.4) against the in-memory cloud of <see cref="CloudCopyTests"/>:
/// which ask, listing and searching, opening a working copy that the terminology tools then know, saving it (always
/// asks, nothing to save refused, held-back entries reported), and upload's checks.
/// </summary>
public sealed class CloudToolTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "VocabulaTests", "cloud-tools-" + Guid.NewGuid().ToString("N"));
    private readonly CloudCopyTests.FakeCloud _cloud = new();
    private readonly Hosts _host;
    private readonly Dictionary<string, AssistantTool> _tools;
    private readonly TtbTermbase _local;

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public CloudToolTests()
    {
        Directory.CreateDirectory(_folder);
        CloudCopies.Root = Path.Combine(_folder, "copies");
        _cloud.Add("""{"termbaseFieldValues":[{"termbaseFieldId":"f1","value":"Legal"}],"languages":[{"language":{"languageCode":"en-GB"},"terms":[{"text":"seize"}]},{"language":{"languageCode":"fr"},"terms":[{"text":"saisir"}]}]}""");
        _cloud.Add("""{"languages":[{"language":{"languageCode":"en-GB"},"terms":[{"text":"capture"}]}]}""");
        var def = new TermbaseDefinition { Name = "Local" };
        def.Languages.Add(new IndexDefinition("English", "EN-GB"));
        _local = TtbTermbase.Create(Path.Combine(_folder, "Local.ttb"), def);
        var account = new CloudAccount { Name = "ACME", TenantId = "t", ClientId = "c" };
        account.SetSecret("s");
        _host = new Hosts(_cloud, account, new HostTermbase(_local, _local.FilePath, false));
        _tools = new CloudTools(_host, _host).All().ToDictionary(t => t.Name);
    }

    public void Dispose()
    {
        _local.Dispose();
        foreach (var c in _host.Copies) c.Termbase.Dispose();
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private async Task<ToolOutcome> Call(string tool, JsonObject args) =>
        _tools[tool].Check?.Invoke(args) ?? await _tools[tool].Run(args, Cancel);

    private static JsonObject Json(string text) => (JsonObject)JsonNode.Parse(text)!;

    [Fact]
    public void Saving_and_uploading_always_ask_reading_and_opening_dont()
    {
        Assert.All(_tools.Values, t => Assert.Equal(ToolGroups.Cloud, t.Group));
        Assert.True(_tools["save_to_cloud"].AlwaysAsks);
        Assert.True(_tools["upload_to_cloud"].AlwaysAsks);
        Assert.Equal(ToolPolicy.Ask, _tools["refresh_from_cloud"].Default);
        Assert.False(_tools["refresh_from_cloud"].AlwaysAsks);
        foreach (var name in new[] { "list_cloud_termbases", "get_cloud_termbase", "search_cloud_termbase", "open_cloud_termbase" })
            Assert.Equal(ToolPolicy.Allow, _tools[name].Default);
    }

    [Fact]
    public async Task Termbases_are_listed_by_account_name_without_ids_of_the_account()
    {
        var list = await Call("list_cloud_termbases", []);
        Assert.False(list.IsError, list.Content);
        var json = Json(list.Content);
        Assert.Equal("ACME", (string)json["account"]!);
        Assert.Equal("tb1", (string)json["termbases"]![0]!["id"]!);
        Assert.DoesNotContain("\"t\"", list.Content);
        Assert.True((await Call("list_cloud_termbases", new JsonObject { ["account"] = "Other" })).IsError);

        var get = Json((await Call("get_cloud_termbase", new JsonObject { ["termbase"] = "Copy test" })).Content);
        Assert.Equal(2, (int)get["entries"]!);
        Assert.Contains(get["fields"]!.AsArray(), f => (string)f!["name"]! == "Subject" && (string)f["level"]! == "entry");
    }

    [Fact]
    public async Task Search_gives_hits_with_their_entries_terms()
    {
        var found = await Call("search_cloud_termbase", new JsonObject { ["termbase"] = "tb1", ["text"] = "sei", ["language"] = "English (United Kingdom)" });
        Assert.False(found.IsError, found.Content);
        var json = Json(found.Content);
        Assert.Equal("seize", (string)json["hits"]![0]!["term"]!);
        Assert.Equal("saisir", (string)json["entries"]![0]!["terms"]!["fr"]![0]!);
        Assert.True((await Call("search_cloud_termbase", new JsonObject { ["termbase"] = "tb1", ["text"] = "x", ["language"] = "Klingon" })).IsError);
    }

    [Fact]
    public async Task Open_gives_an_id_the_termbase_tools_use_and_save_sends_its_changes()
    {
        var opened = await Call("open_cloud_termbase", new JsonObject { ["termbase"] = "tb1" });
        Assert.False(opened.IsError, opened.Content);
        var id = (string)Json(opened.Content)["id"]!;
        Assert.Equal(TermIds.Of(CloudCopies.AddressOf(_host.Account.Id, "tb1")), id);
        var copy = _host.Copies.Single();
        Assert.Equal(2, copy.Termbase.EntryCount);

        // Nothing to save yet: refused before any card.
        Assert.Contains("no changes", (await Call("save_to_cloud", new JsonObject { ["termbase"] = id })).Content);

        var entryId = copy.Termbase.EntryIds().First();
        var entry = copy.Termbase.GetEntry(entryId)!;
        entry.Languages.First().AddTerm("impound");
        copy.Termbase.UpdateEntry(entry, "tester", expectedStored: copy.Termbase.GetStoredText(entryId));
        var args = new JsonObject { ["termbase"] = id };
        Assert.Null(_tools["save_to_cloud"].Check!(args));
        Assert.Contains("0", _tools["save_to_cloud"].Describe!(args));
        var saved = await _tools["save_to_cloud"].Run(args, Cancel);
        Assert.False(saved.IsError, saved.Content);
        Assert.Equal(1, (int)Json(saved.Content)["changed"]!);
        Assert.NotNull(saved.Changed);
        Assert.Null(saved.Undo);
        Assert.Contains(_cloud.Entries.Values, e => e.ToJsonString().Contains("impound"));
    }

    [Fact]
    public async Task Save_reports_entries_held_back()
    {
        var id = (string)Json((await Call("open_cloud_termbase", new JsonObject { ["termbase"] = "tb1" })).Content)["id"]!;
        var copy = _host.Copies.Single();
        var entryId = copy.Termbase.EntryIds().First(i => copy.Termbase.GetEntry(i)!.Languages.SelectMany(l => l.Terms).Any(t => t.Text == "capture"));
        _cloud.Edit(_host.States[copy].Entries[entryId].CloudId, e => e["languages"]![0]!["terms"]![0]!["text"] = "catch");
        var entry = copy.Termbase.GetEntry(entryId)!;
        entry.Languages.Single().Terms.Single().Text = "captured";
        copy.Termbase.UpdateEntry(entry, "tester", expectedStored: copy.Termbase.GetStoredText(entryId));
        var held = Json((await Call("save_to_cloud", new JsonObject { ["termbase"] = id })).Content);
        Assert.Equal(entryId, (int)held["changed_in_cloud_since"]![0]!);
        Assert.NotNull(held["held_back"]);
        var written = Json((await Call("save_to_cloud", new JsonObject { ["termbase"] = id, ["overwrite"] = true })).Content);
        Assert.Equal(1, (int)written["changed"]!);
    }

    [Fact]
    public async Task Upload_takes_an_open_termbase_that_isnt_a_cloud_one()
    {
        var localId = TermIds.Of(_local.FilePath);
        var args = new JsonObject { ["termbase"] = localId, ["name"] = "Local in the cloud" };
        Assert.Null(_tools["upload_to_cloud"].Check!(args));
        Assert.Contains("Local in the cloud", _tools["upload_to_cloud"].Describe!(args));
        Assert.True((await Call("upload_to_cloud", new JsonObject { ["termbase"] = "t-00000000" })).IsError);

        var copyId = (string)Json((await Call("open_cloud_termbase", new JsonObject { ["termbase"] = "tb1" })).Content)["id"]!;
        Assert.Contains("save_to_cloud", (await Call("upload_to_cloud", new JsonObject { ["termbase"] = copyId })).Content);
    }

    [Fact]
    public async Task Without_an_account_the_tools_say_where_to_set_one_up()
    {
        _host.NoAccounts = true;
        var list = await Call("list_cloud_termbases", []);
        Assert.True(list.IsError);
        Assert.Contains("Settings", list.Content);
    }

    [Fact]
    public void A_cloud_address_has_a_termbase_id_of_its_own()
    {
        var id = TermIds.Of("trados-cloud:acc/tb1");
        Assert.Matches("^t-[0-9a-f]{8}$", id);
        Assert.Equal(id, TermIds.Of("trados-cloud:acc/tb1"));
        Assert.NotEqual(id, TermIds.Of("trados-cloud:acc/tb2"));
    }

    /// <summary>The terminology host and the cloud host: one local termbase, one account on the in-memory cloud, copies opened for real.</summary>
    private sealed class Hosts(CloudCopyTests.FakeCloud cloud, CloudAccount account, HostTermbase local) : ITermHost, ICloudHost
    {
        public CloudAccount Account { get; } = account;
        public bool NoAccounts;
        public List<HostTermbase> Copies { get; } = [];
        public Dictionary<HostTermbase, CloudCopyState> States { get; } = [];
        private readonly Dictionary<HostTermbase, string> _folders = [];

        public IReadOnlyList<HostTermbase> Termbases => [local, .. Copies];
        public HostTermbase? Chosen => null;
        public string? SourceLanguage => null;
        public string? TargetLanguage => null;
        public string UserName => "Assistant test";
        public bool ShowEntry(HostTermbase t, int entry) => true;
        public void AfterWrite(HostTermbase t) { }
        public string? ReadHelp(string? page) => null;

        public IReadOnlyList<CloudAccount> CloudAccounts => NoAccounts ? [] : [Account];
        public CloudAccount? DefaultCloudAccount => NoAccounts ? null : Account;
        public CloudTermbaseService ServiceFor(CloudAccount a) => cloud.Service;
        public bool CloudBusy => false;

        public (string AccountId, string TermbaseId)? CloudOf(HostTermbase t) => States.TryGetValue(t, out var s) ? (s.AccountId, s.TermbaseId) : null;

        public HostTermbase? OpenCopy(string accountId, string termbaseId) => Copies.FirstOrDefault(c => States[c].TermbaseId == termbaseId);

        public (int Added, int Changed, int Deleted) PendingChanges(HostTermbase t)
        {
            var (a, c, d) = CloudCopies.LocalChanges(States[t], t.Termbase);
            return (a.Count, c.Count, d.Count);
        }

        public async Task<HostTermbase> OpenCloudAsync(CloudAccount a, string termbaseId, CancellationToken cancel)
        {
            if (OpenCopy(a.Id, termbaseId) is { } open) return open;
            var folder = CloudCopies.FolderOf(a.Id, termbaseId);
            var state = await CloudCopies.ReadAsync(cloud.Service, a.Id, termbaseId, folder, UserName, null, cancel);
            var copy = new HostTermbase(TtbTermbase.Open(CloudCopies.TtbOf(folder)), CloudCopies.AddressOf(a.Id, termbaseId), false, true);
            Copies.Add(copy);
            States[copy] = state;
            _folders[copy] = folder;
            return copy;
        }

        public Task<CloudSaveResult> SaveToCloudAsync(HostTermbase t, bool overwrite, CancellationToken cancel) =>
            CloudCopies.SaveAsync(cloud.Service, _folders[t], States[t], t.Termbase, overwrite, null, cancel);

        public Task<CloudRefreshResult> RefreshFromCloudAsync(HostTermbase t, CancellationToken cancel) =>
            CloudCopies.RefreshAsync(cloud.Service, _folders[t], States[t], t.Termbase, UserName, null, cancel);

        public void Uploaded(CloudAccount a, CloudTermbase termbase) { }
    }
}
