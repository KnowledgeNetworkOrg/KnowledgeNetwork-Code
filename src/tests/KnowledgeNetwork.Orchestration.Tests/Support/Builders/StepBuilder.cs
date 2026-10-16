using KnowledgeNetwork.Orchestration.Runs;

namespace KnowledgeNetwork.Orchestration.Tests.Support.Builders;

/// <summary>
/// A step of a run that has not started: the usual one of its kind, with only what a test names
/// changed.
/// </summary>
/// <remarks>
/// Sets no state, time, commit or decision. A step is marked started or ended by
/// <see cref="DescribedRuns"/>, and stored so by <see cref="StoredRuns.AddWithMoves"/>.
/// </remarks>
internal sealed class StepBuilder
{
    private readonly RunStepKind kind;

    private string name;

    private RunStage? stage;

    private string? agent;

    private string? model;

    private int? maxFixes;

    private RunStepOrigin origin = RunStepOrigin.Workflow;

    private int? round;

    private StepBuilder(RunStepKind kind)
    {
        this.kind = kind;
        name = kind.ToString();
    }

    public static StepBuilder Of(RunStepKind kind) => new(kind);

    public static StepBuilder Prepare() => Of(RunStepKind.Prepare);

    public static StepBuilder Plan() => Of(RunStepKind.Plan);

    public static StepBuilder Edit() => Of(RunStepKind.Edit);

    public static StepBuilder Check() => Of(RunStepKind.Check);

    /// <summary>
    /// A Review with no limit on fixes, so its REVISE starts no review loop, unlike the Review in
    /// the tool's default list; <see cref="LimitedToFixes"/> gives it one.
    /// </summary>
    public static StepBuilder Review() => Of(RunStepKind.Review);

    public static StepBuilder Approve() => Of(RunStepKind.Approve);

    public static StepBuilder Land() => Of(RunStepKind.Land);

    /// <summary>The Decide step a loop or a locked-files hold puts in front of a person.</summary>
    public static StepBuilder Decide(RunStepOrigin origin, int? round = null) =>
        Approve().Named("Decide").InsertedBy(origin, round);

    public StepBuilder Named(string name)
    {
        this.name = name;

        return this;
    }

    public StepBuilder InStage(RunStage stage)
    {
        this.stage = stage;

        return this;
    }

    public StepBuilder ByAgent(string agent)
    {
        this.agent = agent;

        return this;
    }

    public StepBuilder RunningModel(string model)
    {
        this.model = model;

        return this;
    }

    public StepBuilder LimitedToFixes(int maxFixes)
    {
        this.maxFixes = maxFixes;

        return this;
    }

    /// <summary>A step a loop inserted, in the round it was inserted for.</summary>
    public StepBuilder InsertedBy(RunStepOrigin origin, int? round = null)
    {
        this.origin = origin;
        this.round = round;

        return this;
    }

    /// <summary>
    /// The step alone, in the stage its kind sits in by default, numbered 0. The store refuses a
    /// step numbered below 1, so a step reaches the store inside a run made by
    /// <see cref="RunBuilder"/> or stored by <see cref="StoredRuns.AddWithMoves"/>, which both
    /// number their steps.
    /// </summary>
    public RunStep Build() => BuildIn(Workflow.DefaultStages([Placement])[0], id: 0);

    /// <summary>What <see cref="RunBuilder"/> needs to place this step along its run's list.</summary>
    public (RunStepKind Kind, RunStage? Given) Placement => (kind, stage);

    /// <summary>The step as <see cref="RunBuilder"/> numbers and places it along its run's list.</summary>
    public RunStep BuildIn(RunStage placed, int id) => new()
    {
        Id = id,
        Name = name,
        Kind = kind,
        Performer = Workflow.PerformerOf(kind),
        Stage = placed,
        Agent = agent,
        Model = model,
        MaxFixes = maxFixes,
        Origin = origin,
        Round = round,
    };
}
