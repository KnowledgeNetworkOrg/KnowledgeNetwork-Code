namespace KnowledgeNetwork.Orchestration.Runs.Coordination;

/// <summary>An agent and the model it runs with, as chosen when a run starts.</summary>
public sealed record AgentChoice(string Agent, string? Model);
