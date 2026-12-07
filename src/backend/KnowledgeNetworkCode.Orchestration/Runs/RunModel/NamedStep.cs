namespace KnowledgeNetworkCode.Orchestration.Runs.RunModel;

public sealed record NamedStep(int Id, string Name, int Round, string? Loop, ReviewerRole? Reviewer);
