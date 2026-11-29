using System.Globalization;
using System.Text.Json.Nodes;
using Vocabula.Ai;
using Vocabula.Ai.Extraction;
using Vocabula.Terminology.Extraction;

namespace Vocabula.Tests;

/// <summary>
/// Term extraction's AI model steps (#16) with a scripted model: answers checked against the text, model terms joined
/// with the statistical ones, targets, base forms, draft definitions, temperature, JSON as text, the estimate, the
/// running cost, the spending limit and stopping.  Also the prices and costs, and the checks in the library.
/// </summary>
public sealed class ExtractionModelTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-GB");
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    /// <summary>A model that gives the replies queued, in order, and records each request.</summary>
    private sealed class ScriptedModel : IChatProvider
    {
        public Queue<Func<ChatReply>> Replies { get; } = new();
        public List<(ChatProviderOptions Options, string System, string User, string Tool)> Sent { get; } = [];
        public ChatProviderOptions Options { get; set; } = null!;

        public Task<ChatReply> CompleteAsync(string system, IReadOnlyList<ChatTurn> turns, IReadOnlyList<ToolSpec> tools, CancellationToken cancel, Action<string>? onText = null)
        {
            cancel.ThrowIfCancellationRequested();
            Sent.Add((Options, system, ((UserTurn)turns.Single()).Text, tools.Single().Name));
            return Task.FromResult(Replies.Count > 0 ? Replies.Dequeue()() : new ChatReply("", [], "end_turn", 0, 0));
        }

        public void Call(string tool, JsonObject args, int input = 100, int output = 20) =>
            Replies.Enqueue(() => new ChatReply("", [new ToolCall("c1", tool, args)], "tool_use", input, output));
    }

    private static (ExtractionModel Model, ScriptedModel Script, AssistantSettings Settings) Make(Action<AssistantSettings>? setUp = null)
    {
        var settings = new AssistantSettings();
        settings.SetApiKey(ModelProvider.Anthropic, "test-key");
        setUp?.Invoke(settings);
        var script = new ScriptedModel();
        var model = new ExtractionModel(settings, options => { script.Options = options; return script; });
        return (model, script, settings);
    }

    private static void Priced(AssistantSettings settings) =>
        settings.Prices[AssistantSettings.PriceKey(settings.Provider, settings.Model)] = new ModelPrice { Input = 3, Output = 15, CachedInput = 0.3m };

    private static SourceSegment S(string source, string? target = null, SegmentStatus status = SegmentStatus.Translated) =>
        new("a.docx", "1", source, target, status, false);

    private static JsonObject Terms(params (string Term, int Segment)[] terms) =>
        new() { ["terms"] = new JsonArray(terms.Select(t => (JsonNode)new JsonObject { ["term"] = t.Term, ["segment"] = t.Segment }).ToArray()) };

    private static readonly List<SourceSegment> Printer =
    [
        S("Insert the new ink cartridge."),
        S("Install the printer driver first."),
        S("Remove the old ink cartridge."),
        S("Update the Printer Driver after the ink cartridge."),
    ];

    [Fact]
    public async Task Model_terms_are_checked_against_their_segment_and_joined_with_the_statistical_ones()
    {
        var (model, script, _) = Make();
        // Three occurrences needed, so printer driver (two) is the model's to find.
        var candidates = CandidateExtractor.Extract(Printer, English, new CandidateOptions { MinFrequency = 3 }, Cancel);
        Assert.DoesNotContain(candidates, c => c.Text.Contains("driver", StringComparison.OrdinalIgnoreCase));
        // ink cartridge is a statistical candidate; printer driver is new; toner and a number outside the batch are dropped.
        script.Call("report_terms", Terms(("ink cartridge", 1), ("printer driver", 2), ("toner", 2), ("ink cartridge", 9)));

        var report = await model.FindCandidatesAsync(candidates, Printer, English, null, Cancel);
        Assert.Equal((1, 4, 2, StepEnd.Done), (report.Requests, report.Answers, report.Dropped, report.End));

        var (options, system, user, tool) = Assert.Single(script.Sent);
        Assert.Equal(ExtractionPrompts.Candidates, system);
        Assert.Equal("report_terms", tool);
        Assert.Equal(0, options.Temperature);
        Assert.Contains("English (United Kingdom) (en-GB)", user);
        Assert.Contains("\"2\":\"Install the printer driver first.\"", user);

        Assert.Equal(CandidateMethods.Statistics | CandidateMethods.Model, Assert.Single(candidates, c => c.Text == "ink cartridge").Methods);
        // Counted by code in every segment, in both spellings, not by the model.
        var driver = Assert.Single(candidates, c => c.Text.Equals("printer driver", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(CandidateMethods.Model, driver.Methods);
        Assert.Equal(2, driver.Frequency);
        Assert.Equal(2, driver.Forms.Count);
        Assert.DoesNotContain(candidates, c => c.Text == "toner");
    }

    [Fact]
    public async Task Temperature_is_left_out_once_refused_and_json_written_as_text_is_read()
    {
        var (model, script, _) = Make();
        script.Replies.Enqueue(() => throw new ChatException("Unsupported value: 'temperature' does not support 0 with this model."));
        script.Replies.Enqueue(() => new ChatReply("Here they are: {\"terms\":[{\"term\":\"printer driver\",\"segment\":2}]}", [], "end_turn", 50, 10));
        var candidates = CandidateExtractor.Extract(Printer, English, new CandidateOptions { MinFrequency = 3 }, Cancel);
        var report = await model.FindCandidatesAsync(candidates, Printer, English, null, Cancel);
        Assert.Equal(2, script.Sent.Count);
        Assert.Equal(0, script.Sent[0].Options.Temperature);
        Assert.Null(script.Sent[1].Options.Temperature);
        Assert.Equal(1, report.Answers);
        Assert.Contains(candidates, c => c.Methods == CandidateMethods.Model);
    }

    private static readonly List<SourceSegment> Bilingual =
    [
        S("Insert the ink cartridge.", "Setzen Sie die Tintenpatrone ein."),
        S("Remove the ink cartridge.", "Entfernen Sie die Tintenpatrone."),
        S("The ink cartridge is empty.", "Die Tintenpatrone ist leer."),
        S("Replace the ink cartridge.", "Ersetzen Sie die Patrone."),
        S("Swap the ink cartridge now.", "Tauschen Sie die Patrone jetzt aus."),
    ];

    private static CandidatePairing Cartridge(out List<TermCandidate> candidates)
    {
        candidates = CandidateExtractor.Extract(Bilingual, English, cancel: Cancel);
        return Assert.Single(TermPairing.Pair(Bilingual, candidates, German, cancel: Cancel), p => p.Candidate.Text == "ink cartridge");
    }

    [Fact]
    public async Task Model_targets_must_be_in_their_target_segment_and_replace_the_statistical_choice()
    {
        var pairing = Cartridge(out _);
        Assert.Equal([0, 1, 2], pairing.Preferred!.Segments);
        // Sent: the variants' segments first (3, 4), then the rest (0, 1, 2).
        Assert.Equal([3, 4, 0, 1, 2], TermPairing.SegmentsForModel(pairing, 5));

        var (model, script, _) = Make();
        script.Call("report_translations", new JsonObject
        {
            ["items"] = new JsonArray(
                new JsonObject { ["item"] = 1, ["translation"] = "Patrone" },
                new JsonObject { ["item"] = 2, ["translation"] = "Tintenpatrone" },
                new JsonObject { ["item"] = 3, ["translation"] = "Tintenpatrone" },
                new JsonObject { ["item"] = 4, ["translation"] = null },
                new JsonObject { ["item"] = 5, ["translation"] = "tintenpatrone" }),
        });
        var report = await model.FindTargetsAsync([pairing], Bilingual, English, German, null, Cancel);
        Assert.Equal((5, 1), (report.Answers, report.Dropped));
        Assert.Contains("\"suggested\":[\"Tintenpatrone\",\"Patrone\"]", script.Sent[0].User);

        // Segment 4's answer isn't in its target: the statistical choice stays there.  Segment 1: not translated.
        var tinte = Assert.Single(pairing.Suggestions, s => s.Text == "Tintenpatrone");
        Assert.Equal([0, 2], tinte.Segments);
        Assert.Equal(CandidateMethods.Statistics | CandidateMethods.Model, tinte.Methods);
        Assert.Equal([3, 4], Assert.Single(pairing.Suggestions, s => s.Text == "Patrone").Segments);
        Assert.Equal([1], pairing.Unmatched);
    }

    [Fact]
    public async Task A_target_only_the_model_found_becomes_a_suggestion_of_its_own()
    {
        var pairing = Cartridge(out _);
        TermPairing.ApplyModelTargets(pairing, Bilingual, German, [(0, "Setzen Sie die Tintenpatrone ein")]);
        var own = Assert.Single(pairing.Suggestions, s => s.Methods == CandidateMethods.Model);
        Assert.Null(own.Dice);
        Assert.Equal([0], own.Segments);
        Assert.Equal(1, TermPairing.ApplyModelTargets(pairing, Bilingual, German, [(9, "Patrone")]));
    }

    [Fact]
    public async Task Base_forms_must_be_forms_the_text_uses()
    {
        var pairing = Cartridge(out var candidates);
        var (model, script, _) = Make();
        var cartridge = candidates.IndexOf(pairing.Candidate);
        var items = new JsonArray();
        for (var i = 0; i < candidates.Count; i++)
            items.Add(new JsonObject { ["id"] = i + 1, ["base"] = i == cartridge ? "Ink Cartridge" : "made up" });
        script.Call("report_base_forms", new JsonObject { ["items"] = items });
        script.Call("report_base_forms", new JsonObject { ["items"] = new JsonArray(new JsonObject { ["id"] = 1, ["base"] = "Tintenpatrone" }) });

        var report = await model.FindBaseFormsAsync(candidates, [pairing], English, German, null, Cancel);
        Assert.Equal(2, report.Requests);
        Assert.Equal(candidates.Count - 1, report.Dropped);
        Assert.Contains("German (Germany) (de-DE)", script.Sent[1].User);
        Assert.Equal("ink cartridge", pairing.Candidate.BaseForm);
        Assert.Equal("ink cartridge", pairing.Candidate.Entry);
        Assert.All(candidates.Where(c => c != pairing.Candidate), c => Assert.Equal(c.Text, c.Entry));
        Assert.Equal("Tintenpatrone", pairing.Preferred!.BaseForm);
    }

    [Fact]
    public async Task Definitions_are_drafts_from_the_source_only_where_that_can_be_checked()
    {
        var candidates = CandidateExtractor.Extract(Printer, English, cancel: Cancel);
        var cartridge = Assert.Single(candidates, c => c.Text == "ink cartridge");
        var (model, script, _) = Make();
        script.Call("report_definitions", new JsonObject
        {
            ["items"] = new JsonArray(new JsonObject { ["id"] = 1, ["definition"] = "A replaceable  container of ink.", ["from"] = "source", ["segment"] = 1 }),
        });
        await model.DraftDefinitionsAsync([cartridge], Printer, English, null, Cancel);
        // Segment 1 doesn't hold the term: the draft is the model's own.
        Assert.Equal(new DraftDefinition("A replaceable container of ink.", DefinitionSource.Model, null), cartridge.Definition);

        script.Call("report_definitions", new JsonObject
        {
            ["items"] = new JsonArray(new JsonObject { ["id"] = 1, ["definition"] = "Ink in a case.", ["from"] = "source", ["segment"] = 2 }),
        });
        await model.DraftDefinitionsAsync([cartridge], Printer, English, null, Cancel);
        Assert.Equal(new DraftDefinition("Ink in a case.", DefinitionSource.Source, 2), cartridge.Definition);
        Assert.Contains("\"2\":\"Remove the old ink cartridge.\"", script.Sent[1].User);
    }

    [Fact]
    public async Task The_run_adds_up_its_cost_and_stops_at_the_spending_limit_keeping_what_it_has()
    {
        var (model, script, settings) = Make(s => { Priced(s); s.ExtractionLimit = 0.01m; });
        var segments = Enumerable.Range(1, 100).Select(i => S($"Segment {i} about the printer driver number {i}.")).ToList();
        var candidates = CandidateExtractor.Extract(segments, English, cancel: Cancel);
        var estimate = model.EstimateCandidates(segments, English);
        Assert.Equal(3, estimate.Requests);
        Assert.Equal(TokenCost.Of(new TokenUsage(estimate.InputTokens, 0, 0, estimate.OutputTokens), settings.Price), estimate.Cost);
        Assert.Equal(100 * ExtractionModel.AnswerTokens, estimate.OutputTokens);

        // The first reply costs 3,000 × 3 + 200 × 15 per million: 0.012, over the limit of 0.01.
        script.Call("report_terms", Terms(("printer driver", 1)), input: 3000, output: 200);
        script.Call("report_terms", Terms(("printer driver", 41)));
        var changed = 0;
        model.SpentChanged += () => changed++;
        var report = await model.FindCandidatesAsync(candidates, segments, English, null, Cancel);
        Assert.Equal((1, StepEnd.LimitReached), (report.Requests, report.End));
        Assert.Single(script.Sent);
        Assert.Equal(1, changed);
        Assert.Equal(0.012m, model.Spent.Cost);
        Assert.True(model.LimitReached);
        Assert.Contains(candidates, c => c.Methods.HasFlag(CandidateMethods.Model));
        Assert.True(model.OverLimit([new StepEstimate(ExtractionStep.Targets, 1, 1, 1, 0.02m)]));
    }

    [Fact]
    public async Task Stopping_keeps_what_the_step_has()
    {
        var (model, script, _) = Make(s => s.Endpoint = "http://localhost:11434/v1");
        var segments = Enumerable.Range(1, 60).Select(i => S($"Segment {i} about the printer driver.")).ToList();
        var candidates = CandidateExtractor.Extract(segments, English, cancel: Cancel);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Cancel);
        script.Replies.Enqueue(() =>
        {
            stop.Cancel();
            return new ChatReply("", [new ToolCall("c1", "report_terms", Terms(("printer driver", 1)))], "tool_use", 10, 5);
        });
        var report = await model.FindCandidatesAsync(candidates, segments, English, null, stop.Token);
        Assert.Equal((1, StepEnd.Cancelled), (report.Requests, report.End));
        Assert.Contains(candidates, c => c.Methods.HasFlag(CandidateMethods.Model));
    }

    [Fact]
    public void Large_sources_are_read_once_per_text_evenly_and_in_batches()
    {
        var (model, _, _) = Make();
        var segments = Enumerable.Range(0, 3000).Select(i => S(i % 3 == 0 ? "The same text." : $"Text number {i}.")).ToList();
        var picked = ModelSample.ForCandidates(segments, 1000);
        Assert.Equal(1000, picked.Count);
        Assert.Single(picked, s => segments[s].Source == "The same text.");
        Assert.Equal(picked.Order(), picked);
        Assert.True(picked[^1] > 2900);

        var requests = model.CandidateRequests(segments, English);
        Assert.Equal(25, requests.Count);
        Assert.All(requests, r => Assert.True(r.Map.Count <= 40));
        var long_ = Enumerable.Range(0, 10).Select(i => S(new string('x', 2500) + i)).ToList();
        Assert.Equal(5, model.CandidateRequests(long_, English).Count);
        Assert.Equal([0, 3, 6], ModelSample.Spread([0, 1, 2, 3, 4, 5, 6, 7, 8], 3));
    }

    [Fact]
    public void Costs_count_input_cache_and_output_at_their_prices()
    {
        var price = new ModelPrice { Input = 3, Output = 15, CachedInput = 0.3m };
        Assert.Equal((1000 * 3m + 500 * 3m + 2000 * 0.3m + 100 * 15m) / 1_000_000m, TokenCost.Of(new TokenUsage(1000, 2000, 500, 100), price));
        Assert.Equal((1000 * 3m + 2000 * 3m) / 1_000_000m, TokenCost.Of(new TokenUsage(1000, 2000, 0, 0), new ModelPrice { Input = 3, Output = 15 }));
        Assert.Null(TokenCost.Of(new TokenUsage(1, 0, 0, 1), new ModelPrice { Input = 3 }));

        var tally = new CostTally();
        tally.Add(new TokenUsage(10, 0, 0, 5), 0.5m, local: false);
        tally.Add(new TokenUsage(10, 0, 0, 5), null, local: false);
        tally.Add(new TokenUsage(10, 0, 0, 5), null, local: true);
        Assert.Equal((0.5m, true, true, 30L), (tally.Cost, tally.Priced, tally.Unpriced, tally.Usage.AllInput));
    }

    [Fact]
    public void Model_answers_are_found_in_the_text_with_its_own_spelling()
    {
        Assert.Equal("Ink Cartridge", ModelChecks.FindIn("Replace the Ink Cartridge.", "ink  cartridge"));
        Assert.Equal("ink cartridge", ModelChecks.FindIn("Replace the ink cartridge.", "ink cartridge"));
        Assert.Null(ModelChecks.FindIn("Replace the ink cartridge.", "ink cartridges"));
        Assert.Null(ModelChecks.FindIn("Replace the ink cartridge.", " "));
        Assert.Equal("Drucker", ModelChecks.FormAmong("drucker", ["Druckers", "Drucker"]));
        Assert.Null(ModelChecks.FormAmong("Druckern", ["Druckers", "Drucker"]));
    }
}
