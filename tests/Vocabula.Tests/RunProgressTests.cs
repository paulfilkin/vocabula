using Vocabula.Ai;
using Vocabula.Ai.Extraction;

namespace Vocabula.Tests;

/// <summary>
/// The Extract workspace's progress (#28): the steps a run or a question to the model will take as the options stand,
/// and how the progress card's steps move from waiting to done, stopped or skipped.
/// </summary>
public sealed class RunProgressTests
{
    /// <summary>A model on this computer, so the model is ready without a key.</summary>
    private static AssistantSettings LocalModel() => new() { Provider = ModelProvider.OpenAICompatible, Endpoint = "http://localhost:11434/v1", Model = "llama3" };

    private static ExtractionSession Session(AssistantSettings settings, ExtractOptions options, string? target) =>
        new(settings, options) { SourceLanguage = "en-GB", TargetLanguage = target };

    [Fact]
    public void A_run_by_statistics_plans_reading_finding_and_pairing_only_with_a_target()
    {
        var options = new ExtractOptions();
        Assert.Equal([RunStage.Reading, RunStage.Candidates, RunStage.Pairing], Session(new AssistantSettings { Model = "" }, options, "de-DE").PlannedRun());
        Assert.Equal([RunStage.Reading, RunStage.Candidates], Session(new AssistantSettings { Model = "" }, options, null).PlannedRun());
    }

    [Fact]
    public void A_run_with_a_model_plans_the_model_steps_that_are_on()
    {
        var options = new ExtractOptions { ModelCandidates = true, ModelTargets = true, ModelBaseForms = true, ModelTerms = 200 };
        Assert.Equal([RunStage.Reading, RunStage.Candidates, RunStage.ModelCandidates, RunStage.Pairing, RunStage.ModelTargets, RunStage.ModelBaseForms],
            Session(LocalModel(), options, "de-DE").PlannedRun());

        // No target: no pairing and no targets.  No terms sent: no targets or base forms.
        Assert.Equal([RunStage.Reading, RunStage.Candidates, RunStage.ModelCandidates, RunStage.ModelBaseForms], Session(LocalModel(), options, null).PlannedRun());
        options.ModelTerms = 0;
        Assert.Equal([RunStage.Reading, RunStage.Candidates, RunStage.ModelCandidates, RunStage.Pairing], Session(LocalModel(), options, "de-DE").PlannedRun());

        // Steps switched off are left out.
        var some = new ExtractOptions { ModelCandidates = false, ModelTargets = true, ModelBaseForms = false };
        Assert.Equal([RunStage.Reading, RunStage.Candidates, RunStage.Pairing, RunStage.ModelTargets], Session(LocalModel(), some, "de-DE").PlannedRun());
    }

    [Fact]
    public void Steps_before_the_one_reported_are_done_and_those_never_reached_are_skipped()
    {
        var progress = new RunProgress();
        var start = new DateTime(2026, 11, 30, 9, 0, 0, DateTimeKind.Utc);
        progress.Start(start, null, null);
        Assert.True(progress.Running);
        Assert.Empty(progress.Steps);

        IReadOnlyList<RunStage> plan = [RunStage.Reading, RunStage.Candidates, RunStage.ModelCandidates, RunStage.Pairing, RunStage.ModelTargets];
        progress.Report(plan, RunStage.Reading, 0, 0);
        Assert.Equal([StepState.UnderWay, StepState.Waiting, StepState.Waiting, StepState.Waiting, StepState.Waiting], progress.Steps.Select(s => s.State));

        // A model step's requests; reaching Pairing marks the steps before it done.
        progress.Report(plan, RunStage.ModelCandidates, 3, 10);
        Assert.Equal(new RunStep(RunStage.ModelCandidates, StepState.UnderWay, 3, 10), progress.Current);
        progress.Report(plan, RunStage.Pairing, 0, 0);
        Assert.Equal([StepState.Done, StepState.Done, StepState.Done, StepState.UnderWay, StepState.Waiting], progress.Steps.Select(s => s.State));

        // Ending there: the step under way is done, and the model's targets, never reached, are skipped.
        progress.Finish(start.AddSeconds(75), stopped: false);
        Assert.False(progress.Running);
        Assert.Equal([StepState.Done, StepState.Done, StepState.Done, StepState.Done, StepState.Skipped], progress.Steps.Select(s => s.State));
        Assert.Equal(TimeSpan.FromSeconds(75), progress.Elapsed(start.AddHours(1)));
    }

    [Fact]
    public void Stop_marks_the_step_under_way_stopped_and_a_new_operation_starts_afresh()
    {
        var progress = new RunProgress();
        var now = DateTime.UtcNow;
        progress.Start(now, null, null);
        IReadOnlyList<RunStage> plan = [RunStage.ModelTargets, RunStage.ModelBaseForms];
        progress.Report(plan, RunStage.ModelTargets, 4, 9);
        progress.Finish(now, stopped: true);
        Assert.Equal([StepState.Stopped, StepState.Skipped], progress.Steps.Select(s => s.State));

        progress.Start(now, null, null);
        Assert.Empty(progress.Steps);
        progress.Report([RunStage.Definitions], RunStage.Definitions, 0, 2);
        Assert.Equal(RunStage.Definitions, Assert.Single(progress.Steps).Stage);
    }

    [Fact]
    public void The_estimated_cost_is_kept_only_when_every_step_has_a_price()
    {
        var progress = new RunProgress();
        progress.Start(DateTime.UtcNow, [new StepEstimate(ExtractionStep.Candidates, 2, 1000, 200, 0.01m), new StepEstimate(ExtractionStep.Targets, 3, 900, 100, 0.02m)], null);
        Assert.Equal(0.03m, progress.EstimatedCost);
        progress.Start(DateTime.UtcNow, [new StepEstimate(ExtractionStep.Candidates, 2, 1000, 200, 0.01m), new StepEstimate(ExtractionStep.Targets, 3, 900, 100, null)], null);
        Assert.Null(progress.EstimatedCost);
        Assert.True(progress.Usage.IsEmpty);
        Assert.Null(progress.Cost);
    }
}
