using KnowledgeNetworkCode.Orchestration.Runs.RunModel;

namespace KnowledgeNetworkCode.Orchestration.Commands;

public sealed record StepRow
{
    public required int Id { get; init; }

    public required string Name { get; init; }

    public required RunStepKind Kind { get; init; }

    public required RunStage Stage { get; init; }

    public required RunPerformer Performer { get; init; }

    public required RunStepState State { get; init; }

    public int? Round { get; init; }

    public required int Attempt { get; init; }

    public DateTimeOffset? StartedAt { get; init; }

    public DateTimeOffset? FinishedAt { get; init; }

    public string? Detail { get; init; }

    public CheckVerdict? CheckVerdict { get; init; }

    public ReviewVerdict? ReviewVerdict { get; init; }

    public ReviewerRole? ReviewerRole { get; init; }
}
