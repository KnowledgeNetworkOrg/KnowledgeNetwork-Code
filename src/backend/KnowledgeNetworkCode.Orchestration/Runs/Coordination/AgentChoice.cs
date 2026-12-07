namespace KnowledgeNetworkCode.Orchestration.Runs.Coordination;

/// <summary>An agent and the model and effort it runs with, as chosen when a run starts.</summary>
public sealed record AgentChoice(string Agent, string? Model, string? Effort);
