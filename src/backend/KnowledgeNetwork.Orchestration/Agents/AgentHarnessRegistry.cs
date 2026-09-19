namespace KnowledgeNetwork.Orchestration.Agents;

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
    private readonly IReadOnlyDictionary<string, IAgentHarness> _byName =
        new Dictionary<string, IAgentHarness>(StringComparer.OrdinalIgnoreCase)
        {
            ["claude"] = claude,
            ["opencode"] = opencode,
        };

    public bool Supports(string name) => _byName.ContainsKey(name);

    public IAgentHarness Get(string name) =>
        _byName.TryGetValue(name, out var harness)
            ? harness
            : throw new ArgumentException(
                $"Unknown agent '{name}'. Known agents: {string.Join(", ", Names)}.", nameof(name));

    public IReadOnlyList<string> Names => _byName.Keys.ToList();
}
