using KnowledgeNetwork.Orchestration.Runs.RunModel;

namespace KnowledgeNetwork.Orchestration.Commands;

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
