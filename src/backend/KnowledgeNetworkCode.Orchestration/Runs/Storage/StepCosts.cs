using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;

namespace KnowledgeNetworkCode.Orchestration.Runs.Storage;

/// <summary>What one agent step attempt spent (<c>RUN_STORE_DESIGN.md</c> §14).</summary>
public sealed record StepCost
{
    public required string RunId { get; init; }

    public required int PositionWhenWritten { get; init; }

    /// <summary>The step this cost is filed under: its <see cref="RunStep.Id"/>.</summary>
    public required int StepId { get; init; }

    public required int Attempt { get; init; }

    public required RunStepKind Kind { get; init; }

    public required string Name { get; init; }

    public required RunStepOrigin Origin { get; init; }

    public required int? Round { get; init; }

    public required string Agent { get; init; }

    public required string Program { get; init; }

    public required string? Model { get; init; }

    public required string? Effort { get; init; }

    public required AgentOutcome Outcome { get; init; }

    public required DateTimeOffset FinishedAt { get; init; }

    public required TimeSpan Duration { get; init; }

    public required int Turns { get; init; }

    public required decimal? SizeInDollars { get; init; }

    public required AgentUsage? Usage { get; init; }
}

/// <summary>Synchronous, because the store it writes to is (<c>RUN_STORE_DESIGN.md</c> §6).</summary>
public interface IStepCosts
{
    void Record(StepCost cost);
}
