namespace Vocabula.Ai.Extraction;

/// <summary>Where a step of a run stands (#28).</summary>
public enum StepState
{
    Waiting,
    UnderWay,
    Done,
    Stopped,
    Skipped,
}

/// <summary>A step of a run as the progress card shows it: its stage, where it stands, and requests done of all (model steps).</summary>
public sealed record RunStep(RunStage Stage, StepState State, int Done, int Total);

/// <summary>
/// The progress of one operation in the Extract workspace (a run, or asking the model about candidates), for the
/// progress card (#28, TDD 4.5): the steps it will take, in order, each waiting, under way, done, stopped or skipped;
/// the time it has taken; and what the model has used and cost since it started.  It is told the plan and the stages
/// as they are reported, and the end; it holds no interface text.
/// </summary>
public sealed class RunProgress
{
    private readonly List<RunStep> _steps = [];
    private IReadOnlyList<RunStage>? _plan;
    private DateTime _started, _ended;
    private ExtractionModel? _model;
    private TokenUsage _usageBefore;
    private decimal _costBefore;
    private IReadOnlyList<StepEstimate> _estimates = [];

    /// <summary>The fewest requests back before <see cref="ProjectedCost"/> says anything.</summary>
    public const int ProjectAfter = 3;

    /// <summary>How far over the estimate the projection must be for the card to say so: a quarter.</summary>
    public const decimal OverBy = 1.25m;

    /// <summary>The steps of the operation, in order.</summary>
    public IReadOnlyList<RunStep> Steps => _steps;

    /// <summary>An operation has started and not yet ended.</summary>
    public bool Running { get; private set; }

    /// <summary>An operation has started (and the card has something to show).</summary>
    public bool Started { get; private set; }

    /// <summary>What the estimate said the model's steps would cost, when every step had a price.</summary>
    public decimal? EstimatedCost { get; private set; }

    /// <summary>The time the operation has taken, so far or in all.</summary>
    public TimeSpan Elapsed(DateTime now) => !Started ? TimeSpan.Zero : (Running ? now : _ended) - _started;

    /// <summary>The step under way, if any.</summary>
    public RunStep? Current => _steps.FirstOrDefault(s => s.State == StepState.UnderWay);

    /// <summary>
    /// An operation starts: the steps are cleared until its plan comes with the first stage; <paramref name="model"/> is
    /// the model it starts with (what it had used is left out of this operation's tokens and cost).
    /// </summary>
    public void Start(DateTime now, IReadOnlyList<StepEstimate>? estimates, ExtractionModel? model)
    {
        _steps.Clear();
        _plan = null;
        _started = now;
        Running = Started = true;
        EstimatedCost = estimates is { Count: > 0 } e && e.Any(x => x.Requests > 0) && e.All(x => x.Cost is not null) ? e.Sum(x => x.Cost!.Value) : null;
        _estimates = estimates ?? [];
        Follow(model);
    }

    /// <summary>
    /// A stage reported: with a new plan, the steps are made from it, all waiting; the steps before the stage are done,
    /// and the stage is under way with its requests.  A stage not in the plan is added where it belongs.
    /// </summary>
    public void Report(IReadOnlyList<RunStage> plan, RunStage stage, int done, int total)
    {
        if (!ReferenceEquals(plan, _plan))
        {
            _plan = plan;
            _steps.Clear();
            _steps.AddRange(plan.Select(s => new RunStep(s, StepState.Waiting, 0, 0)));
        }
        var at = _steps.FindIndex(s => s.Stage == stage);
        if (at < 0)
        {
            at = _steps.FindIndex(s => s.Stage > stage);
            if (at < 0) at = _steps.Count;
            _steps.Insert(at, new RunStep(stage, StepState.Waiting, 0, 0));
        }
        for (var i = 0; i < at; i++)
            if (_steps[i].State is StepState.Waiting or StepState.UnderWay) _steps[i] = _steps[i] with { State = StepState.Done };
        _steps[at] = new RunStep(stage, StepState.UnderWay, done, total);
    }

    /// <summary>
    /// The operation ended: the step under way is done, or stopped when <paramref name="stopped"/>; steps never reached
    /// are skipped (Stop, the spending limit, or nothing to read).
    /// </summary>
    public void Finish(DateTime now, bool stopped)
    {
        if (!Running) return;
        Running = false;
        _ended = now;
        for (var i = 0; i < _steps.Count; i++)
        {
            _steps[i] = _steps[i].State switch
            {
                StepState.UnderWay => _steps[i] with { State = stopped ? StepState.Stopped : StepState.Done },
                StepState.Waiting => _steps[i] with { State = StepState.Skipped },
                _ => _steps[i],
            };
        }
    }

    /// <summary>A new extraction (#49): the card has nothing to show until the next operation.</summary>
    public void Reset()
    {
        _steps.Clear();
        _plan = null;
        _estimates = [];
        Running = Started = false;
        EstimatedCost = null;
        Follow(null);
    }

    /// <summary>The model the operation uses: a new one starts from nothing, the one it started with from what it had then.</summary>
    public void Follow(ExtractionModel? model)
    {
        if (ReferenceEquals(model, _model)) return;
        _model = model;
        _usageBefore = model?.Spent.Usage ?? default;
        _costBefore = model?.Spent.Cost ?? 0;
    }

    /// <summary>The tokens the model has used in this operation.</summary>
    public TokenUsage Usage => _model is null ? default : Minus(_model.Spent.Usage, _usageBefore);

    /// <summary>What this operation has cost at the prices set; null while no request had a price.</summary>
    public decimal? Cost => _model is { Spent.Priced: true } m ? m.Spent.Cost - _costBefore : null;

    /// <summary>Some hosted request in this operation had no price, so the cost is less than the whole or unknown.</summary>
    public bool Unpriced => _model?.Spent.Unpriced == true && !Usage.IsEmpty;

    /// <summary>
    /// What the operation will cost at the rate seen so far (#48): the estimate scaled by what the requests back have
    /// cost against what was estimated for them (each model step's estimated cost times the share of its requests
    /// done).  Null until <see cref="ProjectAfter"/> requests are back, or without an estimate with prices.  A reasoning
    /// model's thinking, billed as output, makes it come out above the estimate.
    /// </summary>
    public decimal? ProjectedCost
    {
        get
        {
            if (EstimatedCost is not { } estimate || estimate <= 0 || Cost is not { } cost) return null;
            var requests = 0;
            var estimatedDone = 0m;
            foreach (var e in _estimates)
            {
                if (e.Cost is not { } stepCost || e.Requests == 0) continue;
                if (_steps.FirstOrDefault(s => s.Stage == StageOf(e.Step)) is not { } step) continue;
                var share = step.State is StepState.Done or StepState.Stopped && step.Total == 0 ? 1m
                    : step.Total > 0 ? Math.Min(1m, (decimal)step.Done / step.Total) : 0m;
                estimatedDone += stepCost * share;
                requests += step.Done;
            }
            return requests < ProjectAfter || estimatedDone <= 0 ? null : estimate * (cost / estimatedDone);
        }
    }

    /// <summary>The projection is more than a quarter over the estimate, so the card says so.</summary>
    public bool OverEstimate => ProjectedCost is { } projected && EstimatedCost is { } estimate && projected > estimate * OverBy;

    private static RunStage StageOf(ExtractionStep step) => step switch
    {
        ExtractionStep.Candidates => RunStage.ModelCandidates,
        ExtractionStep.Targets => RunStage.ModelTargets,
        ExtractionStep.BaseForms => RunStage.ModelBaseForms,
        _ => RunStage.Definitions,
    };

    private static TokenUsage Minus(TokenUsage a, TokenUsage b) =>
        new(a.Input - b.Input, a.CacheRead - b.CacheRead, a.CacheWrite - b.CacheWrite, a.Output - b.Output);
}
