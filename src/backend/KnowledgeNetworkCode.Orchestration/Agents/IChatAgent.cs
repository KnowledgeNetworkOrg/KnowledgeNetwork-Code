namespace KnowledgeNetworkCode.Orchestration.Agents;

/// <summary>
/// Holds a locked conversation on one agent: the agent's only way out is the tool's own commands.
/// </summary>
/// <remarks>
/// Beside <see cref="IAgentHarness"/> rather than a member on it, so the two uses share neither
/// arguments nor stand-ins: a harness that cannot hold a conversation simply does not implement
/// this. The contract is the same as a run's: nothing starts until the first read, a program that
/// cannot be started throws <c>ProcessRunException</c> on that read, and every event the reader
/// makes comes out, for the engine above to cut down.
/// </remarks>
public interface IChatAgent
{
    IAsyncEnumerable<AgentEvent> ChatAsync(ChatTurn turn, CancellationToken cancellationToken = default);
}
