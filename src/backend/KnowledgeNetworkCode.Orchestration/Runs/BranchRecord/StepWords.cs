namespace KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;

/// <summary>One step's words, as the run page reads them: which step, and what its file says.</summary>
/// <remarks>
/// Read out of the commit that sealed the file, never the working copy
/// (<c>docs/ADR-007-step-words-live-in-files.md</c>): a later step may have moved the folder on,
/// and the words a person decides on are the ones the run recorded.
/// </remarks>
public sealed record StepWords
{
    /// <summary>
    /// Zero-based position in the run's steps. The position, not the name, identifies a step,
    /// because two steps in one run can share a name.
    /// </summary>
    public required int Position { get; init; }

    /// <summary>The label the run's own list gave this step.</summary>
    public required string Name { get; init; }

    /// <summary>The file's whole text, as the step's commit sealed it.</summary>
    public required string Words { get; init; }
}
