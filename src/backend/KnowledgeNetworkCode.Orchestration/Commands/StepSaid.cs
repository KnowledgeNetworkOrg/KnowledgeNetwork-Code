using KnowledgeNetworkCode.Orchestration.Runs.RunModel;

namespace KnowledgeNetworkCode.Orchestration.Commands;

public sealed record StepSaid
{
    public required string Run { get; init; }

    public int? CardNumber { get; init; }

    public required int Step { get; init; }

    public required string Name { get; init; }

    public required RunStepKind Kind { get; init; }

    public required RunStepState State { get; init; }

    public required string Words { get; init; }
}
