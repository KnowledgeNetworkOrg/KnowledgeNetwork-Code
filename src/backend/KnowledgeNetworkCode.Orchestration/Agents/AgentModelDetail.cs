namespace KnowledgeNetworkCode.Orchestration.Agents;

/// <summary>What a listed model says about itself, alongside the name a run passes to the agent.</summary>
public sealed record AgentModelDetail
{
    /// <summary>The name to pass to the agent, e.g. <c>claude-opus-4-6</c>.</summary>
    public required string Value { get; init; }

    /// <summary>The name the agent shows a person.</summary>
    public required string DisplayName { get; init; }

    /// <summary>The agent's own description of when to choose this model.</summary>
    public required string Description { get; init; }

    /// <summary>The full model the value resolves to.</summary>
    public required string ResolvedModel { get; init; }
}
