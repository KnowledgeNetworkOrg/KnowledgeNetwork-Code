namespace KnowledgeNetwork.Orchestration.Agents;

/// <summary>
/// The agents this tool can run, keyed by the name a run stores. A second agent is an entry here and
/// an <see cref="IAgentRunner"/> implementation; nothing above the runner needs to know which CLI a
/// name means.
/// </summary>
public interface IAgentRunnerRegistry
{
    /// <summary>Whether a run may carry <paramref name="name"/>.</summary>
    bool Supports(string name);

    /// <summary>The runner for a run that named <paramref name="name"/>.</summary>
    IAgentRunner Get(string name);

    /// <summary>The names a run may carry, e.g. <c>claude</c> and <c>opencode</c>.</summary>
    IReadOnlyList<string> Names { get; }
}

/// <summary>
/// The concrete registry: Claude Code and opencode, named for the runs that choose them.
/// </summary>
public sealed class AgentRunnerRegistry(
    AgentRunner claude,
    OpencodeAgentRunner opencode) : IAgentRunnerRegistry
{
    private readonly IReadOnlyDictionary<string, IAgentRunner> _byName =
        new Dictionary<string, IAgentRunner>(StringComparer.OrdinalIgnoreCase)
        {
            ["claude"] = claude,
            ["opencode"] = opencode,
        };

    public bool Supports(string name) => _byName.ContainsKey(name);

    public IAgentRunner Get(string name) =>
        _byName.TryGetValue(name, out var runner)
            ? runner
            : throw new ArgumentException(
                $"Unknown agent '{name}'. Known agents: {string.Join(", ", Names)}.", nameof(name));

    public IReadOnlyList<string> Names => _byName.Keys.ToList();
}
