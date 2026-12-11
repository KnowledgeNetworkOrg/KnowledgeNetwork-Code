namespace KnowledgeNetworkCode.Orchestration.Commands;

/// <summary>The three columns whose cards an AI is given, each named in the answer.</summary>
public enum ColumnRole
{
    Ready,
    InProgress,
    InReview,
}
