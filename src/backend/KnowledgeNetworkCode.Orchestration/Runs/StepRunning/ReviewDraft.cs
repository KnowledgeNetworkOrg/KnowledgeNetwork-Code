using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Runs.Storage;

namespace KnowledgeNetworkCode.Orchestration.Runs.StepRunning;

/// <summary>
/// A paired reviewer's work, read and judged but not yet sealed (ADR-013 §5).
/// </summary>
/// <remarks>
/// Nothing of it is on disk, in the store or on the branch while its partner runs. The walk seals
/// the two drafts in list order and records both endings in one write.
/// </remarks>
public sealed record ReviewDraft
{
    public required Run Run { get; init; }

    public required int Position { get; init; }

    public required RunStep Step { get; init; }

    public required StepAssignment Assignment { get; init; }

    public required string Directory { get; init; }

    public required string StepBase { get; init; }

    public required string Description { get; init; }

    public required StepRanWith RanWith { get; init; }

    public required WatchedAgent Watched { get; init; }

    public required StepJudgement Judged { get; init; }

    public ReviewVerdict? Pressed { get; init; }

    public StepFindings? FindingsPressed { get; init; }

    public bool PressesCount { get; init; }

    public bool TouchedFiles { get; init; }

    public required string WordsFile { get; init; }

    public StepCost? Cost { get; init; }
}

/// <summary>
/// What reading a paired reviewer produced: a draft to seal, or the ending it reached before it
/// could start.
/// </summary>
public sealed record ReviewRead(ReviewDraft? Draft, AgentStepResult? EndedBeforeRunning);

/// <summary>What the round's reviewers left besides their words, in one commit of its own.</summary>
public sealed record RoundLeftovers(string Commit, IReadOnlyList<string> Held, IReadOnlyList<string> Files);
