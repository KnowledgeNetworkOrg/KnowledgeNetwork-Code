namespace KnowledgeNetworkCode.Capabilities;

public sealed record CommandCall(Caller Caller, IReadOnlyDictionary<string, string> Inputs);
