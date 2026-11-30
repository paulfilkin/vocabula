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

    private static TokenUsage Minus(TokenUsage a, TokenUsage b) =>
        new(a.Input - b.Input, a.CacheRead - b.CacheRead, a.CacheWrite - b.CacheWrite, a.Output - b.Output);
}
