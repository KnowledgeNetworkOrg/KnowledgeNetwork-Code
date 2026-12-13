namespace KnowledgeNetworkCode.Orchestration.Agents;

/// <summary>What a caller asks the tool's chat to send, and with which secret.</summary>
public sealed record ChatRequest
{
    /// <summary>The model to answer with. The caller names it; the engine picks none.</summary>
    public required string Model { get; init; }

    /// <summary>The address of the tool's commands, on this computer.</summary>
    public required string McpAddress { get; init; }

    /// <summary>The secret that lets the agent reach the tool's commands.</summary>
    public required string Secret { get; init; }

    /// <summary>The person's message.</summary>
    public required string Message { get; init; }

    /// <summary>The agent's own id of a session to continue, or null to start a new one.</summary>
    public string? ResumeSessionId { get; init; }

    /// <summary>The effort level to answer at, or null to leave it to the agent.</summary>
    public string? Effort { get; init; }

    /// <summary>
    /// Prints only the record's name: a record's default printout carries every property, and one
    /// of them is the secret.
    /// </summary>
    public override string ToString() => nameof(ChatRequest);
}
