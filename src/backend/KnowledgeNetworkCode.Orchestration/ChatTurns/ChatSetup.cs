namespace KnowledgeNetworkCode.Orchestration.ChatTurns;

/// <summary>The agent and model a new chat would use, or why it cannot start at all.</summary>
public sealed record ChatSetup(string? Agent, string? Model, ChatRefusal? CannotStart);
