using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using Vocabula.Ai;
using Vocabula.Ai.Extraction;
using Vocabula.Ai.Tools;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Extraction;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Storage;

namespace Vocabula.Tests;

/// <summary>
/// The Assistant's tools for term extraction (#16, TDD 12.3) on a scratch TMX and termbase: setting up, running,
/// listing and reading candidates, reviewing with Revert, asking the model only with an approval that shows the
/// estimate, and adding accepted candidates, which always asks, with Revert.
/// </summary>
public sealed class ExtractToolTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "VocabulaTests", Guid.NewGuid().ToString("N"));
    private readonly TtbTermbase _tb;
    private readonly Hosts _host;
    private readonly Dictionary<string, AssistantTool> _tools;
    private readonly string _tmx;

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public ExtractToolTests()
    {
        Directory.CreateDirectory(_folder);
        var def = new TermbaseDefinition { Name = "Printing" };
        def.Languages.Add(new IndexDefinition("English", "EN-GB"));
        def.Languages.Add(new IndexDefinition("German", "DE-DE"));
        def.Fields.Add(new FieldDefinition { Name = "Context" });
        def.TermLevel!.Children.Add(new StructureNode { Name = "Context", Level = StructureLevel.Field });
        _tb = TtbTermbase.Create(Path.Combine(_folder, "Printing.ttb"), def);
        var e = Entry.New();
        e.AddLanguage("English", "EN-GB").AddTerm("paper tray");
        e.AddLanguage("German", "DE-DE").AddTerm("Papierfach");
        _tb.AddEntry(e, "ann");

        var units = new[]
        {
            ("Insert the ink cartridge.", "Setzen Sie die Tintenpatrone ein."),
            ("Remove the ink cartridge.", "Entfernen Sie die Tintenpatrone."),
            ("Close the paper tray.", "Schließen Sie das Papierfach."),
            ("Open the paper tray.", "Öffnen Sie das Papierfach."),
            ("Replace the toner cartridge.", "Ersetzen Sie die Tonerkartusche."),
            ("The toner cartridge is new.", "Die Tonerkartusche ist neu."),
        };
        _tmx = Path.Combine(_folder, "memory.tmx");
        File.WriteAllText(_tmx, "<?xml version=\"1.0\"?><tmx version=\"1.4\"><header srclang=\"en-GB\"/><body>" + string.Concat(units.Select(u =>
            $"<tu><tuv xml:lang=\"en-GB\"><seg>{u.Item1}</seg></tuv><tuv xml:lang=\"de-DE\"><seg>{u.Item2}</seg></tuv></tu>")) + "</body></tmx>", new UTF8Encoding(false));

        _host = new Hosts(new HostTermbase(_tb, _tb.FilePath, false), new AssistantSettings());
        _tools = new ExtractTools(_host, _host).All().ToDictionary(t => t.Name);
    }

    public void Dispose()
    {
        _tb.Dispose();
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    [Fact]
    public async Task Trados_Cloud_projects_are_added_by_name()
    {
        var none = await _tools["add_extraction_sources"].Run(new JsonObject { ["cloud_projects"] = new JsonArray("Pumps") }, Cancel);
        Assert.Contains("Settings", none.Content);

        _host.Accounts.Add(new Vocabula.Cloud.CloudAccount { Name = "ACME" });
        var added = await _tools["add_extraction_sources"].Run(new JsonObject { ["cloud_projects"] = new JsonArray("pumps", "Nothing") }, Cancel);
        var json = (JsonObject)JsonNode.Parse(added.Content)!;
        var source = json["sources"]!.AsArray().Single()!;
        Assert.Equal("Pumps", (string)source["name"]!);
        Assert.Equal("CloudProject", (string)source["kind"]!);
        Assert.Contains("Labels", json["problems"]![0]!.ToString());
    }

    /// <summary>The terminology host and the extraction host: one termbase, an extraction, no Studio projects.</summary>
    private sealed class Hosts(HostTermbase termbase, AssistantSettings settings) : ITermHost, IExtractHost
    {
        public AssistantSettings Settings { get; } = settings;
        public ExtractionSession Session { get; } = new(settings, new ExtractOptions());
        public int Refreshes, Writes;
        public IReadOnlyList<HostTermbase> Termbases => [termbase];
        public HostTermbase? Chosen => termbase;
        public string? SourceLanguage => null;
        public string? TargetLanguage => null;
        public string UserName => "Assistant test";
        public bool ShowEntry(HostTermbase t, int entry) => true;
        public void AfterWrite(HostTermbase t) => Writes++;
        public string? ReadHelp(string? page) => null;
        // Trados Cloud (#72): one account with two projects; adding one makes a source of it without files.
        public List<Vocabula.Cloud.CloudAccount> Accounts { get; } = [];
        public IReadOnlyList<Vocabula.Cloud.CloudAccount> CloudAccounts => Accounts;
        public Vocabula.Cloud.CloudAccount? DefaultCloudAccount => Accounts.FirstOrDefault();
        public IReadOnlyList<Vocabula.Cloud.CloudProject> Projects { get; } =
            [new("p1", "Pumps", "inProgress", null, "en-GB", ["de-DE"]), new("p2", "Labels", "created", null, "en-GB", ["fr-FR"])];
        public Task<IReadOnlyList<Vocabula.Cloud.CloudProject>> CloudProjectsAsync(Vocabula.Cloud.CloudAccount account, CancellationToken cancel) => Task.FromResult(Projects);
        public Task<(IReadOnlyList<ExtractionSource> Added, IReadOnlyList<string> Problems)> AddCloudProjectsAsync(Vocabula.Cloud.CloudAccount account, IReadOnlyList<Vocabula.Cloud.CloudProject> projects, CancellationToken cancel)
        {
            var added = projects.Select(p => ExtractionSource.FromCloud(new Vocabula.Cloud.CloudProjectCopy(account.Id, p.Id, p.Name, p.SourceLanguage, p.TargetLanguages, []))).ToList();
            Session.Sources.AddRange(added);
            return Task.FromResult<(IReadOnlyList<ExtractionSource>, IReadOnlyList<string>)>((added, []));
        }
        public bool IsBusy { get; private set; }

        public async Task RunAsync(Func<IProgress<(RunStage Stage, int Done, int Total)>, CancellationToken, Task> work, CancellationToken cancel)
        {
            IsBusy = true;
            try { await work(new Progress<(RunStage, int, int)>(), cancel); }
            finally { IsBusy = false; }
        }

        public void Refresh() => Refreshes++;
        public IReadOnlyList<StudioProjectInfo> StudioProjects => [];
        public HostTermbase? HostTermbaseOf(TtbTermbase? tb) => tb == termbase.Termbase ? termbase : null;
    }

    private async Task<(JsonObject Json, ToolOutcome Outcome)> Call(string tool, JsonObject? args = null)
    {
        args ??= [];
        var t = _tools[tool];
        if (t.Check?.Invoke(args) is { } refused) return (new JsonObject { ["error"] = refused.Content }, refused);
        var outcome = await t.Run(args, Cancel);
        return (outcome.IsError ? new JsonObject { ["error"] = outcome.Content } : (JsonObject)JsonNode.Parse(outcome.Content)!, outcome);
    }

    private async Task SetUpAndRun()
    {
        await Call("add_extraction_sources", new JsonObject { ["paths"] = new JsonArray(_tmx) });
        await Call("set_extraction", new JsonObject { ["source_language"] = "en-gb", ["target_language"] = "de-DE", ["termbase"] = _host.HostTermbaseOf(_tb)!.Id });
        await Call("run_extraction");
    }

    [Fact]
    public async Task Every_tool_is_in_the_extraction_group_and_only_adding_changes_a_termbase()
    {
        Assert.All(_tools.Values, t => Assert.Equal(ToolGroups.Extraction, t.Group));
        Assert.Equal(["add_accepted_to_termbase"], _tools.Values.Where(t => t.Changes).Select(t => t.Name));
        Assert.True(_tools["add_accepted_to_termbase"].AlwaysAsks);
        Assert.Contains(ToolGroups.Optional, g => g.Name == ToolGroups.Extraction);
    }

    [Fact]
    public async Task Sources_and_settings_are_set_and_a_run_gives_numbered_candidates()
    {
        var (none, _) = await Call("list_candidates");
        Assert.Contains("hasn't been run", (string?)none["error"]);
        Assert.Contains("no sources", (string?)(await Call("run_extraction")).Json["error"]);

        var (state, outcome) = await Call("add_extraction_sources", new JsonObject { ["paths"] = new JsonArray(_tmx, Path.Combine(_folder, "missing.tmx")) });
        Assert.False(outcome.IsError);
        Assert.Single(state["sources"]!.AsArray());
        Assert.Single(state["problems"]!.AsArray());
        Assert.Contains("no target language fr-FR", (string?)(await Call("set_extraction", new JsonObject { ["target_language"] = "fr-FR" })).Json["error"]);

        await Call("set_extraction", new JsonObject { ["source_language"] = "en-gb", ["target_language"] = "de-DE", ["termbase"] = _host.HostTermbaseOf(_tb)!.Id, ["max_words"] = 3 });
        Assert.Equal("en-GB", _host.Session.SourceLanguage);
        Assert.Equal(3, _host.Session.Options.MaxWords);
        Assert.Same(_tb, _host.Session.Termbase);

        // No model is set up, so the run costs nothing and doesn't ask.
        Assert.False(_tools["run_extraction"].NeedsApproval(false, []));
        var (run, _) = await Call("run_extraction");
        var best = run["best"]!.AsArray().Select(n => (string?)n!["term"]).ToList();
        Assert.Contains("ink cartridge", best);
        Assert.DoesNotContain("paper tray", best); // in the termbase with the same translation
        Assert.True(_host.Refreshes > 0);

        var (list, _) = await Call("list_candidates", new JsonObject { ["include_in_termbase"] = true });
        var tray = list["candidates"]!.AsArray().Single(n => (string?)n!["term"] == "paper tray")!;
        Assert.True((bool)tray["in_termbase"]!);
        var (one, _) = await Call("get_candidate", new JsonObject { ["number"] = (int)tray["number"]! });
        Assert.Equal("Papierfach", (string?)one["translations"]![0]!["translation"]);
        Assert.Equal(2, one["segments"]!.AsArray().Count);
    }

    [Fact]
    public async Task Review_changes_only_the_workspace_and_reverts()
    {
        await SetUpAndRun();
        var session = _host.Session;
        var cartridge = session.Rows.Single(r => r.Term == "ink cartridge");
        var toner = session.Rows.Single(r => r.Term == "toner cartridge");
        var (json, outcome) = await Call("review_candidates", new JsonObject
        {
            ["accept"] = new JsonArray(cartridge.Number),
            ["edits"] = new JsonArray(new JsonObject { ["number"] = cartridge.Number, ["translation"] = "Druckerpatrone" }),
            ["merge"] = new JsonArray(cartridge.Number, toner.Number),
        });
        Assert.Equal(1, (int)json["accepted"]!);
        Assert.Equal("Druckerpatrone", cartridge.Target);
        Assert.Contains(toner, cartridge.Merged);
        Assert.DoesNotContain(toner, session.Rows);
        Assert.NotNull(outcome.Changed);

        Assert.Null(outcome.Undo!());
        Assert.Equal(ReviewState.None, cartridge.State);
        Assert.Equal("Tintenpatrone", cartridge.Target);
        Assert.Empty(cartridge.Merged);
        Assert.Contains(toner, session.Rows);

        Assert.Contains("no candidates 999", (string?)(await Call("review_candidates", new JsonObject { ["accept"] = new JsonArray(999) })).Json["error"]);
    }

    [Fact]
    public async Task Adding_accepted_candidates_always_asks_and_reverts()
    {
        await SetUpAndRun();
        var tool = _tools["add_accepted_to_termbase"];
        Assert.Contains("No candidate is accepted", (string?)(await Call("add_accepted_to_termbase")).Json["error"]);
        var cartridge = _host.Session.Rows.Single(r => r.Term == "ink cartridge");
        await Call("review_candidates", new JsonObject { ["accept"] = new JsonArray(cartridge.Number) });

        Assert.True(tool.NeedsApproval(skipApprovals: true, []));
        Assert.Contains("Printing", tool.Describe!([]));
        var before = _tb.TermList(_tb.Indexes[0].Id).Count;
        var (json, outcome) = await Call("add_accepted_to_termbase", new JsonObject { ["context_field"] = "Context" });
        Assert.Single(json["added"]!.AsArray());
        Assert.Equal(before + 1, _tb.TermList(_tb.Indexes[0].Id).Count);
        Assert.Equal(ReviewState.Added, cartridge.State);
        Assert.Equal(1, _host.Writes);

        Assert.Null(outcome.Undo!());
        Assert.Equal(before, _tb.TermList(_tb.Indexes[0].Id).Count);
        Assert.Equal(ReviewState.Accepted, cartridge.State);
    }

    [Fact]
    public async Task Stop_during_a_run_ends_it_and_leaves_the_workspace_free()
    {
        await Call("add_extraction_sources", new JsonObject { ["paths"] = new JsonArray(_tmx) });
        await Call("set_extraction", new JsonObject { ["source_language"] = "en-GB" });
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _tools["run_extraction"].Run([], stop.Token));
        Assert.Empty(_host.Session.Rows);
        Assert.False(_host.IsBusy);
        Assert.Null(_tools["set_extraction"].Check!(new JsonObject()));
    }

    [Fact]
    public async Task Asking_the_model_needs_one_and_asks_first_with_the_estimate_for_a_hosted_one()
    {
        await SetUpAndRun();
        var cartridge = _host.Session.Rows.Single(r => r.Term == "ink cartridge");
        var args = new JsonObject { ["numbers"] = new JsonArray(cartridge.Number), ["what"] = "translations" };
        Assert.Contains("No AI model", (string?)(await Call("ask_model_about_candidates", args)).Json["error"]);

        // A hosted model with a key and prices: the call asks, even with Don't ask before tools run, and its card gives
        // the estimate; no Always allow.
        _host.Settings.SetApiKey(ModelProvider.Anthropic, "test-key");
        _host.Settings.Prices[AssistantSettings.PriceKey(_host.Settings.Provider, _host.Settings.Model)] = new ModelPrice { Input = 3, Output = 15 };
        _host.Settings.Currency = "GBP";
        var tool = _tools["ask_model_about_candidates"];
        tool.Policy = ToolPolicy.Allow;
        Assert.True(tool.NeedsApproval(skipApprovals: true, args));
        Assert.Contains("GBP", tool.Describe!(args));
        Assert.False(new ApprovalRequest(tool, args).CanAlwaysAllow);

        // A run with the model's steps on asks too; on this computer it doesn't.
        Assert.True(_tools["run_extraction"].NeedsApproval(false, []));
        _host.Settings.Provider = ModelProvider.OpenAICompatible;
        _host.Settings.Endpoint = "http://localhost:11434/v1";
        Assert.False(_tools["run_extraction"].NeedsApproval(false, []));
        Assert.False(tool.NeedsApproval(false, args));
    }
}
