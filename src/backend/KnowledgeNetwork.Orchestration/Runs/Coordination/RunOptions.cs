using KnowledgeNetwork.Orchestration.Runs.RunModel;

namespace KnowledgeNetwork.Orchestration.Runs.Coordination;

/// <summary>
/// How this machine is shared between runs. Bound from the "Runs" configuration section.
/// </summary>
public sealed class RunOptions
{
    public const string SectionName = "Runs";

    /// <summary>
    /// How many runs may be started and not yet ended at once, whether working, waiting for a person
    /// or paused; the rest wait to start, in the order they were asked for. A retry of an ended run
    /// starts even when the limit is reached. A value below 1 is read as 1 by
    /// <see cref="RunCoordinator"/>.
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

    /// <summary>How many fixes a failing Check gets before the run asks the person. Copied onto the run's Checks when it starts.</summary>
    public int CheckFixes { get; set; } = LoopRules.DefaultLimit;

    /// <summary>How many tries at a merge conflict before Land asks the person. Copied onto the run's Land when it starts.</summary>
    public int ConflictRounds { get; set; } = LoopRules.DefaultLimit;
}
