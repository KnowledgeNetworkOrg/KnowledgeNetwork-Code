namespace KnowledgeNetwork.Orchestration.Runs.RunModel;

/// <summary>
/// How this machine is shared between runs. Bound from the "Runs" configuration section.
/// </summary>
public sealed class RunOptions
{
    public const string SectionName = "Runs";

    /// <summary>
    /// How many runs may be started and not yet ended at once, whether working, waiting for a person
    /// or paused; the rest wait to start, in the order they were asked for. A retry of an ended run
    /// starts even when the limit is reached. A value below 1 is read as 1 by the run coordinator.
    /// </summary>
    public int RunsAtOnce { get; set; } = 5;

    /// <summary>
    /// How long an agent's step may say nothing before its sentence says so, in minutes. 0 turns
    /// the note off.
    /// </summary>
    public int SilenceNoteMinutes { get; set; } = 20;

    /// <summary>
    /// How long an agent's step may say nothing before it is stopped, in minutes. 0 turns the stop
    /// off. Time the machine slept does not count.
    /// </summary>
    public int SilenceStopMinutes { get; set; } = 60;

    /// <summary>
    /// How many rounds of review a run's review loop goes before it asks the person: the Fix steps
    /// one Review may add. Copied onto the run's Reviews when it starts (ADR-013, addendum of
    /// 2026-10-13 on loop limits).
    /// </summary>
    public int ReviewRounds { get; set; } = Workflow.DefaultMaxFixes;

    /// <summary>
    /// The review level a new run starts at unless the person picks another at the Run choices
    /// (ADR-013 §3). A run keeps the level it started with.
    /// </summary>
    public string Level { get; set; } = ReviewLevels.DefaultName;

    /// <summary>How many fixes a failing Check gets before the run asks the person. Copied onto the run's Checks when it starts.</summary>
    public int CheckFixes { get; set; } = LoopRules.DefaultLimit;

    /// <summary>How many tries at a merge conflict before Land asks the person. Copied onto the run's Land when it starts.</summary>
    public int ConflictRounds { get; set; } = LoopRules.DefaultLimit;

    /// <summary>
    /// How long preparing the working copy may take, in minutes, from the start of the wait for the
    /// shared clone to the working copy being ready. A step that runs out of time fails with a
    /// sentence asking for the card to be run again. A value below 1 is read as the default, 30.
    /// </summary>
    public int PrepareLimitMinutes { get; set; } = DefaultPrepareLimit;

    /// <summary>
    /// How long landing may take, in minutes, from its start to the pull request being ready. A
    /// landing that runs out of time fails with a sentence asking for a retry. A value below 1 is
    /// read as the default, 45.
    /// </summary>
    public int LandLimitMinutes { get; set; } = DefaultLandLimit;

    /// <summary>
    /// How long the work after an agent step may take, in minutes, from the agent ending to the
    /// step's push; and, separately, keeping the draft pull request current after the step. A step
    /// that runs out of time fails with a sentence asking for a retry. A value below 1 is read as
    /// the default, 30.
    /// </summary>
    public int AfterStepLimitMinutes { get; set; } = DefaultAfterStepLimit;

    /// <summary>
    /// How long the clean-up of unowned working copies may take at startup, in minutes. A value
    /// below 1 is read as the default, 10.
    /// </summary>
    public int StartupSweepLimitMinutes { get; set; } = DefaultStartupSweepLimit;

    /// <summary>
    /// How long a cancel request waits for the run to come to rest, in seconds, before it answers
    /// and lets the cancel finish in the background. A value below 1 is read as the default, 10.
    /// </summary>
    public int CancelWaitSeconds { get; set; } = DefaultCancelWait;

    /// <summary>
    /// How long recording a cancel may take, in minutes, from the commit of what the agent left to
    /// the closing of the draft pull request. A value below 1 is read as the default, 10.
    /// </summary>
    public int CancelRecordLimitMinutes { get; set; } = DefaultCancelRecordLimit;

    private const int DefaultPrepareLimit = 30;

    private const int DefaultLandLimit = 45;

    private const int DefaultAfterStepLimit = 30;

    private const int DefaultStartupSweepLimit = 10;

    private const int DefaultCancelWait = 10;

    private const int DefaultCancelRecordLimit = 10;

    internal int PrepareLimit => PrepareLimitMinutes < 1 ? DefaultPrepareLimit : PrepareLimitMinutes;

    internal int LandLimit => LandLimitMinutes < 1 ? DefaultLandLimit : LandLimitMinutes;

    internal int AfterStepLimit => AfterStepLimitMinutes < 1 ? DefaultAfterStepLimit : AfterStepLimitMinutes;

    internal int StartupSweepLimit =>
        StartupSweepLimitMinutes < 1 ? DefaultStartupSweepLimit : StartupSweepLimitMinutes;

    internal int CancelWait => CancelWaitSeconds < 1 ? DefaultCancelWait : CancelWaitSeconds;

    internal int CancelRecordLimit =>
        CancelRecordLimitMinutes < 1 ? DefaultCancelRecordLimit : CancelRecordLimitMinutes;

    /// <summary>How many minutes, as a person reads it.</summary>
    internal static string AsMinutes(int count) => count == 1 ? "1 minute" : $"{count} minutes";
}
