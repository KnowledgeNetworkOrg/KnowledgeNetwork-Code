using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;

namespace KnowledgeNetworkCode.Orchestration.Runs.Storage;

/// <summary>What one agent step attempt spent (<c>RUN_STORE_DESIGN.md</c> §14).</summary>
public sealed record StepCost
{
    public required string RunId { get; init; }

    public required int PositionWhenWritten { get; init; }

    /// <summary>The step this cost is filed under: its <see cref="RunStep.Id"/>.</summary>
    public required int StepId { get; init; }

    public required int Attempt { get; init; }

    public required RunStepKind Kind { get; init; }

    public required string Name { get; init; }

    public required RunStepOrigin Origin { get; init; }

    public required int? Round { get; init; }

    public required string Agent { get; init; }

    public required string Program { get; init; }

    public required string? Model { get; init; }

    public required string? Effort { get; init; }

    public required AgentOutcome Outcome { get; init; }

    public required DateTimeOffset FinishedAt { get; init; }

    public required TimeSpan Duration { get; init; }

    public required int Turns { get; init; }

    public required decimal? SizeInDollars { get; init; }

    public required AgentUsage? Usage { get; init; }
}

/// <summary>One row of a run's <c>StepCosts</c>, as the page reads it.</summary>
public sealed record AttemptSpend
{
    public required int StepId { get; init; }

    public required int Attempt { get; init; }

    public required AgentOutcome Outcome { get; init; }

    public required DateTimeOffset FinishedAt { get; init; }

    public string? Model { get; init; }

    /// <summary>Null when the row holds none, never zero.</summary>
    public long? DurationMs { get; init; }

    /// <summary>Null when the row holds none, never zero.</summary>
    public int? Turns { get; init; }

    public decimal? SizeInDollars { get; init; }

    public AgentUsage? Usage { get; init; }
}

/// <summary>What a run's attempts spent, and their totals.</summary>
public sealed record RunSpend
{
    public IReadOnlyList<AttemptSpend> Attempts { get; init; } = [];

    /// <summary>Null when no attempt has a figure, rather than zero.</summary>
    public decimal? SizeInDollars { get; init; }

    /// <summary>Rows with no dollar figure, so the page can say "3 of 9".</summary>
    public int AttemptsWithoutAFigure { get; init; }

    public long? DurationMs { get; init; }

    public int? Turns { get; init; }

    /// <summary>The five token counts summed over the rows that reported each; the model time is not summed.</summary>
    public AgentUsage? Usage { get; init; }

    /// <summary>
    /// Summed here rather than in SQL: the store keeps dollars as a REAL, and a sum of doubles
    /// would put float error into a money figure.
    /// </summary>
    public static RunSpend Of(IEnumerable<StepCost> rows)
    {
        var attempts = rows.Select(row => new AttemptSpend
        {
            StepId = row.StepId,
            Attempt = row.Attempt,
            Outcome = row.Outcome,
            FinishedAt = row.FinishedAt,
            Model = row.Model,
            DurationMs = row.Duration.TotalMilliseconds != 0 ? (long)row.Duration.TotalMilliseconds : null,
            Turns = row.Turns != 0 ? row.Turns : null,
            SizeInDollars = row.SizeInDollars,
            Usage = row.Usage,
        }).ToList();

        var dollars = attempts.Where(attempt => attempt.SizeInDollars is not null).ToList();
        var durations = attempts.Where(attempt => attempt.DurationMs is not null).ToList();
        var turns = attempts.Where(attempt => attempt.Turns is not null).ToList();

        return new RunSpend
        {
            Attempts = attempts,
            SizeInDollars = dollars.Count > 0 ? dollars.Sum(attempt => attempt.SizeInDollars!.Value) : null,
            AttemptsWithoutAFigure = attempts.Count - dollars.Count,
            DurationMs = durations.Count > 0 ? durations.Sum(attempt => attempt.DurationMs!.Value) : null,
            Turns = turns.Count > 0 ? turns.Sum(attempt => attempt.Turns!.Value) : null,
            Usage = TotalUsage(attempts),
        };
    }

    private static AgentUsage? TotalUsage(IEnumerable<AttemptSpend> attempts)
    {
        var usages = attempts
            .Select(attempt => attempt.Usage)
            .OfType<AgentUsage>()
            .ToList();

        long? Sum(Func<AgentUsage, long?> count) =>
            usages.Any(usage => count(usage) is not null)
                ? usages.Sum(usage => count(usage) ?? 0)
                : null;

        var input = Sum(usage => usage.InputTokens);
        var output = Sum(usage => usage.OutputTokens);
        var cacheRead = Sum(usage => usage.CacheReadTokens);
        var cacheWrite = Sum(usage => usage.CacheWriteTokens);
        var reasoning = Sum(usage => usage.ReasoningTokens);

        return input is null
            && output is null
            && cacheRead is null
            && cacheWrite is null
            && reasoning is null
                ? null
                : new AgentUsage(input, output, cacheRead, cacheWrite, reasoning, null);
    }
}

/// <summary>Synchronous, because the store it writes to is (<c>RUN_STORE_DESIGN.md</c> §6).</summary>
public interface IStepCosts
{
    void Record(StepCost cost);

    RunSpend SpentBy(string runId);
}
