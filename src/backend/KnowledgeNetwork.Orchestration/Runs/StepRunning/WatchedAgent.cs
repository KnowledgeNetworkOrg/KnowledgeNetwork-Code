using KnowledgeNetwork.Orchestration.Agents;

namespace KnowledgeNetwork.Orchestration.Runs.StepRunning;

/// <summary>Everything worth keeping from one agent run.</summary>
public sealed record WatchedAgent
{
    public AgentOutcome Outcome { get; init; } = AgentOutcome.Failed;

    public string Message { get; init; } = "";

    public TimeSpan Duration { get; init; }

    public int Turns { get; init; }

    public decimal? SizeInDollars { get; init; }

    public AgentUsage? Usage { get; init; }

    /// <summary>How many tool calls were denied. Expected, and only interesting in bulk.</summary>
    public int Refusals { get; init; }

    public double? AllowanceUsed { get; init; }

    /// <summary>
    /// The agent's own id for this conversation, read off whichever of its first and last
    /// events carried one.
    /// </summary>
    public string? SessionId { get; init; }

    /// <summary>The model the agent said it was running, read off its first event.</summary>
    public string? Model { get; init; }
}
