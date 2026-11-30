using System.Globalization;
using System.Text.Json.Nodes;
using Vocabula.Ai;
using Vocabula.Ai.Extraction;
using Vocabula.Terminology.Extraction;

namespace Vocabula.Tests;

/// <summary>
/// Reasoning models in term extraction (#48): low reasoning effort asked of OpenAI and compatible services and dropped
/// when a service refuses it, and the cost at the rate seen so far against the estimate.
/// </summary>
public sealed class ReasoningEstimateTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-GB");

    [Fact]
    public void The_request_carries_the_reasoning_effort_only_when_set()
    {
        var options = new ChatProviderOptions(ModelProvider.OpenAI, "gpt-5", "key", "", 1024);
        Assert.Null(OpenAiChatProvider.Body(options, "system", [new UserTurn("hi")], [])["reasoning_effort"]);
        var low = OpenAiChatProvider.Body(options with { ReasoningEffort = "low" }, "system", [new UserTurn("hi")], []);
        Assert.Equal("low", low["reasoning_effort"]!.GetValue<string>());
    }

    /// <summary>A service that refuses reasoning_effort, as a model that doesn't reason does, and records each request.</summary>
    private sealed class RefusingService : IChatProvider
    {
        public List<ChatProviderOptions> Sent { get; } = [];
        public ChatProviderOptions Options { get; set; } = null!;

        public Task<ChatReply> CompleteAsync(string system, IReadOnlyList<ChatTurn> turns, IReadOnlyList<ToolSpec> tools, CancellationToken cancel, Action<string>? onText = null)
        {
            Sent.Add(Options);
            if (Options.ReasoningEffort is not null)
                throw new ChatException("Unsupported parameter: 'reasoning_effort' is not supported with this model.");
            return Task.FromResult(new ChatReply("", [new ToolCall("c1", "report_terms", new JsonObject { ["terms"] = new JsonArray() })], "tool_use", 100, 20));
        }
    }

    private static SourceSegment S(string source) => new("a.docx", "1", source, null, SegmentStatus.Translated, false);

    [Fact]
    public async Task Low_reasoning_effort_is_asked_of_OpenAI_and_left_out_once_refused()
    {
        var settings = new AssistantSettings { Provider = ModelProvider.OpenAI };
        settings.SetApiKey(ModelProvider.OpenAI, "test-key");
        var service = new RefusingService();
        // One segment a request, so the step sends three.
        var model = new ExtractionModel(settings, o => { service.Options = o; return service; }, new ExtractionModelOptions { BatchSegments = 1 });
        List<SourceSegment> segments = [S("Insert the ink cartridge."), S("Remove the ink cartridge."), S("Close the paper tray.")];
        var candidates = CandidateExtractor.Extract(segments, English, cancel: Cancel);

        await model.FindCandidatesAsync(candidates, segments, English, null, Cancel);
        // The first asked for low effort and was refused; it and every request after went without.
        Assert.Equal(ExtractionModel.ReasoningEffort, service.Sent[0].ReasoningEffort);
        Assert.All(service.Sent.Skip(1), o => Assert.Null(o.ReasoningEffort));
        Assert.Equal(segments.Count + 1, service.Sent.Count);
    }

    [Fact]
    public void The_cost_at_the_rate_seen_so_far_is_projected_after_a_few_requests()
    {
        var settings = new AssistantSettings();
        var model = new ExtractionModel(settings);
        var progress = new RunProgress();
        // Ten requests estimated at 0.10 each.
        progress.Start(DateTime.UtcNow, [new StepEstimate(ExtractionStep.Candidates, 10, 1000, 200, 1.00m)], model);
        IReadOnlyList<RunStage> plan = [RunStage.ModelCandidates];

        // Two back, at 0.20 each: too few to say.
        model.Spent.Add(new TokenUsage(200, 0, 0, 400), 0.40m, local: false);
        progress.Report(plan, RunStage.ModelCandidates, 2, 10);
        Assert.Null(progress.ProjectedCost);

        // Four back at 0.20 each: twice the estimate's rate, so about 2.00 in all, well over.
        model.Spent.Add(new TokenUsage(200, 0, 0, 400), 0.40m, local: false);
        progress.Report(plan, RunStage.ModelCandidates, 4, 10);
        Assert.Equal(2.00m, progress.ProjectedCost);
        Assert.True(progress.OverEstimate);

        // A run on the estimate's rate isn't flagged.
        var steady = new RunProgress();
        var other = new ExtractionModel(settings);
        steady.Start(DateTime.UtcNow, [new StepEstimate(ExtractionStep.Candidates, 10, 1000, 200, 1.00m)], other);
        other.Spent.Add(new TokenUsage(500, 0, 0, 100), 0.50m, local: false);
        steady.Report(plan, RunStage.ModelCandidates, 5, 10);
        Assert.Equal(1.00m, steady.ProjectedCost);
        Assert.False(steady.OverEstimate);
    }
}
