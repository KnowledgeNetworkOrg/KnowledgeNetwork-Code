using KnowledgeNetworkCode.Orchestration.Runs.RunModel;

namespace KnowledgeNetworkCode.Orchestration.Commands;

public sealed record StandstillStep(
    int Id,
    string Name,
    RunStepKind Kind,
    RunStage Stage,
    RunPerformer Performer,
    RunStepState State,
    int? Round,
    int Attempt,
    string? Detail);
