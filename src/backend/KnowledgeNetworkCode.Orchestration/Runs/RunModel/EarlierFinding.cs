namespace KnowledgeNetworkCode.Orchestration.Runs.RunModel;

/// <summary>
/// A finding handed to a step as history rather than as one it may answer, with the step that
/// raised it already named.
/// </summary>
public sealed record EarlierFinding(LedgerFinding Finding, NamedStep? RaisedBy);
