namespace KnowledgeNetworkCode.Orchestration.Agents;

/// <summary>
/// The agents this tool can run, keyed by the name a run stores. A second agent is an entry here and
/// an <see cref="IAgentHarness"/> implementation; nothing above the harness needs to know which CLI a
/// name means.
/// </summary>
public interface IAgentHarnessRegistry
{
    /// <summary>Whether a run may carry <paramref name="name"/>.</summary>
    bool Supports(string name);

    /// <summary>The harness for a run that named <paramref name="name"/>.</summary>
    IAgentHarness Get(string name);

    /// <summary>The listing for an agent that named <paramref name="name"/>.</summary>
    IAgentChoices ChoicesOf(string name);

    /// <summary>The names a run may carry, e.g. <c>claude</c> and <c>opencode</c>.</summary>
    IReadOnlyList<string> Names { get; }
}

/// <summary>
/// The concrete registry: Claude Code and opencode, named for the runs that choose them.
/// </summary>
public sealed class AgentHarnessRegistry(
    ClaudeCodeHarness claude,
    OpencodeHarness opencode) : IAgentHarnessRegistry
{
    private readonly IReadOnlyDictionary<string, (IAgentHarness Harness, IAgentChoices Choices)> _byName =
        new Dictionary<string, (IAgentHarness Harness, IAgentChoices Choices)>(StringComparer.OrdinalIgnoreCase)
        {
            ["claude"] = Agent(claude),
            ["opencode"] = Agent(opencode),
        };

    public bool Supports(string name) => _byName.ContainsKey(name);

    public IAgentHarness Get(string name) => Find(name).Harness;

    public IAgentChoices ChoicesOf(string name) => Find(name).Choices;

    public IReadOnlyList<string> Names => _byName.Keys.ToList();

    private (IAgentHarness Harness, IAgentChoices Choices) Find(string name) =>
        _byName.TryGetValue(name, out var agent)
            ? agent
            : throw new ArgumentException(
                $"Unknown agent '{name}'. Known agents: {string.Join(", ", Names)}.", nameof(name));

    private static (IAgentHarness Harness, IAgentChoices Choices) Agent<T>(T agent)
        where T : IAgentHarness, IAgentChoices => (agent, agent);
}
