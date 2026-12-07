namespace KnowledgeNetworkCode.Orchestration.Runs.StepRunning;

/// <summary>What a step's own rules make of the run.</summary>
public sealed record StepJudgement(bool Succeeded, bool StageEverything, string? Because);
