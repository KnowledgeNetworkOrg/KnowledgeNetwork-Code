namespace KnowledgeNetworkCode.Orchestration.Agents;

/// <summary>One launch a chat harness is asked to make, with every value it needs in the open.</summary>
public sealed record ChatTurn
{
    /// <summary>The one server name a chat's agent may reach the tool through.</summary>
    public const string ServerName = "kncode";

    /// <summary>The folder the agent runs in.</summary>
    public required string Folder { get; init; }

    /// <summary>
    /// The message to send. It already carries the fixed opening when the session is new, so a
    /// harness never has to know which conversation it is in.
    /// </summary>
    public required string Message { get; init; }

    public required string Model { get; init; }

    public required string McpAddress { get; init; }

    public required string Secret { get; init; }

    /// <summary>The agent's own id of a session to continue, or null to start a new one.</summary>
    public string? ResumeSessionId { get; init; }

    /// <summary>The effort level to answer at. Only the Claude Code launcher reads it.</summary>
    public string? Effort { get; init; }

    /// <summary>How long this one reply may take.</summary>
    public required TimeSpan Timeout { get; init; }

    /// <summary>
    /// Prints only the record's name: a record's default printout carries every property, and one
    /// of them is the secret.
    /// </summary>
    public override string ToString() => nameof(ChatTurn);
}
