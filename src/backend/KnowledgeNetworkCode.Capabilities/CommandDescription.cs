namespace KnowledgeNetworkCode.Capabilities;

public sealed record CommandDescription(
    string Name,
    string Description,
    CommandGroup Group,
    IReadOnlyList<CommandInput> Inputs);
