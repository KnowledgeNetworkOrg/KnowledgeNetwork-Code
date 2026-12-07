using KnowledgeNetworkCode.Orchestration.Agents;

namespace KnowledgeNetworkCode.Orchestration.Runs.StepRunning;

/// <summary>Everything worth keeping from one agent run.</summary>
public sealed record WatchedAgent
{
    public AgentOutcome Outcome { get; init; } = AgentOutcome.Failed;

    public string Message { get; init; } = "";

    public TimeSpan Duration { get; init; }

    public int Turns { get; init; }

    public decimal? SizeInDollars { get; init; }

    public AgentUsage? Usage { get; init; }

    /// <summary>How many tool calls were denied. Expected, and only interesting in bulk.</summary>
    public int Refusals { get; init; }

    public double? AllowanceUsed { get; init; }

    /// <summary>
    /// The agent's own id for this conversation, read off whichever of its first and last
    /// events carried one.
    /// </summary>
    public string? SessionId { get; init; }

    /// <summary>The model the agent said it was running, read off its first event.</summary>
    public string? Model { get; init; }

    /// <summary>
    /// Whether a Check or Review that ended without its answer was asked once more in the same
    /// session (ADR-010). Only the second ask sets it.
    /// </summary>
    public bool AskedAgain { get; init; }

    /// <summary>
    /// This run followed by its one extra ask: the step's words, session and model stay this run's,
    /// the outcome is the ask's, and the numbers of both runs are added.
    /// </summary>
    /// <remarks>
    /// The extra ask only closes a press, so its closing words are dropped; the words that later
    /// steps read and the Verify and flag lines come from the run that did the work. An ask that did
    /// not finish keeps its own words, so the step fails with that run's reason, as it does today.
    /// </remarks>
    internal WatchedAgent ThenAsked(WatchedAgent ask) => this with
    {
        Outcome = ask.Outcome,
        Message = ask.Outcome == AgentOutcome.Succeeded ? Message : ask.Message,
        Duration = Duration + ask.Duration,
        Turns = Turns + ask.Turns,
        SizeInDollars = Add(SizeInDollars, ask.SizeInDollars, (a, b) => a + b),
        Usage = Usage is { } first && ask.Usage is { } second
            ? new AgentUsage(
                Add(first.InputTokens, second.InputTokens, (a, b) => a + b),
                Add(first.OutputTokens, second.OutputTokens, (a, b) => a + b),
                Add(first.CacheReadTokens, second.CacheReadTokens, (a, b) => a + b),
                Add(first.CacheWriteTokens, second.CacheWriteTokens, (a, b) => a + b),
                Add(first.ReasoningTokens, second.ReasoningTokens, (a, b) => a + b),
                Add(first.ModelTime, second.ModelTime, (a, b) => a + b))
            : Usage ?? ask.Usage,
        Refusals = Refusals + ask.Refusals,

        // A reading of the account, not an amount spent, so the later one stands.
        AllowanceUsed = ask.AllowanceUsed ?? AllowanceUsed,
        AskedAgain = true,
    };

    /// <summary>The sum of two figures either run may not have reported: null only when neither did.</summary>
    private static T? Add<T>(T? first, T? second, Func<T, T, T> sum) where T : struct =>
        first is { } a ? (second is { } b ? sum(a, b) : a) : second;
}
