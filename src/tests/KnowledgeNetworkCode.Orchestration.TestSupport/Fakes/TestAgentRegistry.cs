using KnowledgeNetworkCode.Orchestration.Agents;

namespace KnowledgeNetworkCode.Orchestration.TestSupport.Fakes;

/// <summary>
/// A registry that stands in for <see cref="AgentHarnessRegistry"/>, serving whatever harness a test
/// hands it under the name a run uses. The real registry wires the two concrete harnesses; a test
/// needs to hand the step runner a controlled agent, so this one just returns what it is given.
/// </summary>
/// <remarks>
/// Strict on purpose: a name it was not given an agent for is unknown, exactly as in the real
/// registry. Falling back to Claude Code would let a run that asked for opencode quietly get Claude
/// Code, and hide the very mistake a test of the choice is there to catch.
/// </remarks>
internal sealed class TestAgentRegistry(IAgentHarness claude, IAgentHarness? opencode = null) : IAgentHarnessRegistry
{
    public bool Supports(string name) => Find(name) is not null;

    public IAgentHarness Get(string name) =>
        Find(name) ?? throw new ArgumentException($"Unknown agent '{name}'.", nameof(name));

    public IAgentChoices ChoicesOf(string name) =>
        Get(name) is IAgentChoices choices
            ? choices
            : throw new NotSupportedException();

    public IReadOnlyList<string> Names => opencode is null ? ["claude"] : ["claude", "opencode"];

    private IAgentHarness? Find(string name) => name switch
    {
        "claude" => claude,
        "opencode" => opencode,
        _ => null,
    };
}
