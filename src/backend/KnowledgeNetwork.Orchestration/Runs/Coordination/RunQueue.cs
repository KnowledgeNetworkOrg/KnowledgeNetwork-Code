namespace KnowledgeNetwork.Orchestration.Runs.Coordination;

/// <summary>What the run board shows about the runs waiting to start, and why they wait.</summary>
public sealed record RunQueue
{
    /// <summary>How many runs may be under way at once, as the coordinator reads the setting.</summary>
    public required int RunsAtOnce { get; init; }

    /// <summary>How many runs are under way now.</summary>
    public required int Working { get; init; }

    /// <summary>
    /// Whether a run that ran out of allowance is holding the queue: no waiting run starts, whatever
    /// room there is, until a person releases it.
    /// </summary>
    public required bool Held { get; init; }

    /// <summary>The waiting runs' ids, in the order they will start.</summary>
    public required IReadOnlyList<string> Waiting { get; init; }
}
