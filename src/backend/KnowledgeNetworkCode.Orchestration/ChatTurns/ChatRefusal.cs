namespace KnowledgeNetworkCode.Orchestration.ChatTurns;

/// <summary>One refusal: what kind it is, and the sentence the person reads.</summary>
public sealed record ChatRefusal(ChatRefusalKind Kind, string Sentence);
