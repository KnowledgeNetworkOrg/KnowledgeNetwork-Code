using KnowledgeNetworkCode.Orchestration.Agents;

namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Support.Fakes;

/// <summary>
/// Answers with the agents a test chose, so starting a run never starts an agent's own program to
/// ask it for its models.
/// </summary>
internal sealed class PretendAgentModels(params AgentEntry[] entries) : IAgentModels
{
    /// <summary>Claude Code as <see cref="AgentModels"/> lists it, with <c>Agent:Model</c> as shipped.</summary>
    public static AgentEntry Claude { get; } = new()
    {
        Name = "claude",
        Available = true,
        Models = ["fable", "opus", "sonnet", "haiku"],
        DefaultModel = "sonnet",
        Efforts = ["low", "medium", "high", "xhigh", "max"],
        DefaultEffort = "xhigh",
    };

    /// <summary>opencode with two providers set up.</summary>
    public static AgentEntry Opencode { get; } = new()
    {
        Name = "opencode",
        Available = true,
        Models = ["opencode/big-pickle", "anthropic/claude-sonnet-4-5"],
        DefaultModel = "opencode/big-pickle",
        Efforts = [],
        DefaultEffort = "",
    };

    /// <summary>How many times the listing was asked for.</summary>
    public int Asked { get; private set; }

    /// <summary>An agent that cannot be run here, for the reason given.</summary>
    public static AgentEntry Unavailable(AgentEntry agent, string reason) =>
        agent with { Available = false, UnavailableReason = reason, Models = [], Efforts = [] };

    public Task<IReadOnlyList<AgentEntry>> ListAsync(CancellationToken cancellationToken = default)
    {
        Asked++;

        return Task.FromResult<IReadOnlyList<AgentEntry>>(entries);
    }
}
