namespace KnowledgeNetworkCode.Orchestration.Buttons;

/// <summary>One button an address offers, as MCP's <c>tools/list</c> describes it.</summary>
public sealed record OfferedButton(string Name, string Description, string Schema);
