namespace KnowledgeNetworkCode.Orchestration.Runs.RunModel;

/// <summary>The tool's own numbers, handed to a judge session instead of guessed (ADR-014 §3).</summary>
/// <remarks>
/// A number the tool does not keep is null, never zero. The judge is told an empty number is unknown.
/// </remarks>
public sealed record JudgeNumbers
{
    /// <summary>The rounds the loop added since its last decision; filled by this card (#440).</summary>
    public int? RoundsSinceLastDecision { get; init; }

    /// <summary>The required findings the ledger holds open; filled by #418.</summary>
    public int? OpenFindings { get; init; }

    /// <summary>The lowest that count has been; filled by #418.</summary>
    public int? LowestOpenFindings { get; init; }

    /// <summary>How many times the review block went from its reviews back to its tests.</summary>
    public int? ReturnsToTheTests { get; init; }

    /// <summary>What the run has cost so far; filled by #411.</summary>
    public decimal? RunCostSoFar { get; init; }

    /// <summary>The steps that reported no cost; filled by #411.</summary>
    public int? StepsWithoutCost { get; init; }
}
