namespace KnowledgeNetworkCode.Orchestration.Agents;

/// <summary>
/// The agent could not continue the session the caller named, so the caller should start a new one.
/// </summary>
public sealed record ChatSessionLost : AgentEvent;
