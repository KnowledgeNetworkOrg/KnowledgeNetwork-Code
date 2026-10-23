namespace KnowledgeNetwork.Orchestration.Agents;

/// <summary>
/// One agent as the board offers it: whether it can be run on this machine, and the models it can
/// be run with.
/// </summary>
public sealed record AgentEntry
{
    /// <summary>The name a run stores, e.g. <c>claude</c> or <c>opencode</c>.</summary>
    public required string Name { get; init; }

    /// <summary>Whether the agent can be run on this machine now. Not a check that it is signed in.</summary>
    public required bool Available { get; init; }

    /// <summary>One sentence saying why the agent is not available. Null when it is.</summary>
    public string? UnavailableReason { get; init; }

    /// <summary>The models the agent offers. Empty when the agent is not available.</summary>
    public required IReadOnlyList<string> Models { get; init; }

    /// <summary>
    /// The configured model, which a run uses when a step names none. An available agent lists it
    /// even if the agent itself does not.
    /// </summary>
    public required string DefaultModel { get; init; }

    /// <summary>The efforts the agent offers. Empty when it offers no choice, or is not available.</summary>
    public required IReadOnlyList<string> Efforts { get; init; }

    /// <summary>
    /// The configured effort, which a run uses when a step names none. Empty when the agent has no
    /// such setting.
    /// </summary>
    public required string DefaultEffort { get; init; }
}

/// <summary>What the tool knows about each agent it supports: whether it can run, and its models.</summary>
public interface IAgentModels
{
    /// <summary>
    /// One entry per agent in <see cref="IAgentHarnessRegistry.Names"/>. An agent whose list cannot
    /// be read is unavailable, with its reason, and is never an exception.
    /// </summary>
    Task<IReadOnlyList<AgentEntry>> ListAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// The concrete listing: one entry per registered agent, as each agent says it.
/// </summary>
/// <remarks>
/// Nothing is kept between calls. Which providers opencode has set up changes while the tool is
/// running, and a list cached at startup would offer a model that the next run cannot use.
/// </remarks>
public sealed class AgentModels(IAgentHarnessRegistry registry) : IAgentModels
{
    public async Task<IReadOnlyList<AgentEntry>> ListAsync(CancellationToken cancellationToken = default) =>
        await Task.WhenAll(
            registry.Names.Select(name => registry.ChoicesOf(name).ChoicesAsync(name, cancellationToken)));
}
