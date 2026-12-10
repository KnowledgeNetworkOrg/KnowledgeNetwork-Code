using KnowledgeNetworkCode.Orchestration.Runs.RunModel;

namespace KnowledgeNetworkCode.Orchestration.Commands;

public sealed record FindingRow
{
    public required string Id { get; init; }

    public required FindingBucket Bucket { get; init; }

    public required string What { get; init; }

    public string? File { get; init; }

    public int? Line { get; init; }

    public string? Breaks { get; init; }

    public string? Failure { get; init; }

    public required FindingStatus Status { get; init; }

    public string? DuplicateOf { get; init; }

    public required int Round { get; init; }

    public required int RaisedBy { get; init; }

    public required RunStepKind RaisedByKind { get; init; }

    public ReviewerRole? RaisedByRole { get; init; }
}
