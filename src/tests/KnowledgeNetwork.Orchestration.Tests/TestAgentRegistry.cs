using KnowledgeNetwork.Orchestration.Agents;

namespace KnowledgeNetwork.Orchestration.Tests;

/// <summary>
/// A registry that stands in for <see cref="AgentRunnerRegistry"/>, serving whatever runner a test
/// hands it under the name a run uses. The real registry wires the two concrete runners; a test
/// needs to hand the step runner a controlled agent, so this one just returns what it is given.
/// </summary>
/// <remarks>
/// Strict on purpose: a name it was not given an agent for is unknown, exactly as in the real
/// registry. Falling back to Claude Code would let a run that asked for opencode quietly get Claude
/// Code, and hide the very mistake a test of the choice is there to catch.
/// </remarks>
internal sealed class TestAgentRegistry(IAgentRunner claude, IAgentRunner? opencode = null) : IAgentRunnerRegistry
{
    public bool Supports(string name) => Find(name) is not null;

    public IAgentRunner Get(string name) =>
        Find(name) ?? throw new ArgumentException($"Unknown agent '{name}'.", nameof(name));

    public IReadOnlyList<string> Names => opencode is null ? ["claude"] : ["claude", "opencode"];

    private IAgentRunner? Find(string name) => name switch
    {
        "claude" => claude,
        "opencode" => opencode,
        _ => null,
    };
}
