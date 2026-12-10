using System.Globalization;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;

namespace KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;

/// <summary>How a step ended, as its commit's <c>Outcome</c> trailer says it, in lower case.</summary>
/// <remarks>
/// A word rather than a yes or no, because a step a person cancelled neither succeeded nor failed.
/// <c>cancelled</c> takes the place of the <c>stopped</c> that
/// <c>ADR-003-steps-pushed-and-runs-resumed.md</c> first wrote down.
/// </remarks>
public enum StepOutcome
{
    Succeeded,
    Failed,

    /// <summary>
    /// The tool stopped before the step finished. Not a fault in the work and not a person's
    /// decision, so it has a word of its own (#74).
    /// </summary>
    Interrupted,

    Cancelled,
}

/// <summary>
/// The structured facts a step's commit carries, as git trailers.
/// </summary>
/// <remarks>
/// Git parses these itself, so a run's history is queryable with git alone — no parser, no sidecar
/// file, no database. The field names are the ones proposed in <c>ADR-001-step-commits.md</c>.
/// <para>
/// One builder for every performer, so the vocabulary has one home: the agent's steps and a
/// person's answer differ only in the trailers they have to leave out. An agent names its program
/// and, sometimes, its session; a person has neither, and a trailer with an empty value would be a
/// fact invented rather than recorded (<c>ADR-007-step-words-live-in-files.md</c> §6).
/// </para>
/// <para>
/// Three of the commits it builds are no step's ending: <see cref="ForRetry"/> marks a fresh start
/// rather than a step's ending, <see cref="ForRunCommit"/> is the run's own record-clearing commit
/// at landing, and <see cref="ForJudgeSession"/> is what a conflict judge's session left behind.
/// </para>
/// </remarks>
public static class StepTrailers
{
    /// <param name="agent">Which agent and version produced the step, or null for a person or the tool.</param>
    /// <param name="id">The step's lasting identity, which a reader matches on.</param>
    /// <param name="sessionId">The agent's own id for the conversation, when it announced one.</param>
    /// <param name="attempt">Left out for a commit that is no attempt's record: a person's answer.</param>
    /// <param name="cause">From <see cref="CauseOf"/>.</param>
    /// <param name="held">The locked files the commit changed, one trailer each (ADR-010, addendum of 2026-10-13).</param>
    /// <param name="spending">What the attempt spent, or null when this commit is no attempt's report of one.</param>
    public static IReadOnlyList<KeyValuePair<string, string>> For(
        Run run,
        string step,
        int id,
        int position,
        string stepBase,
        StepOutcome outcome,
        string? agent = null,
        string? sessionId = null,
        int? attempt = null,
        string? cause = null,
        IReadOnlyList<string>? held = null,
        StepSpending? spending = null)
    {
        var trailers = Opening(run, step, id, position, stepBase);

        if (agent is { Length: > 0 })
        {
            trailers.Add(new KeyValuePair<string, string>("Agent", agent));
        }

        if (sessionId is { Length: > 0 })
        {
            trailers.Add(new KeyValuePair<string, string>("Session", sessionId));
        }

        // Attempt and Cause travel together, so an absent pair is never read as a first attempt.
        if (attempt is { } attemptNumber)
        {
            trailers.AddRange(AttemptAndCause(attemptNumber, cause));
        }

        foreach (var path in held ?? [])
        {
            trailers.Add(new KeyValuePair<string, string>(LockedFilesGuard.Trailer, path));
        }

        if (spending is { } report)
        {
            trailers.AddRange(SpendingTrailers(report));
        }

        // "needs-input" is the third value ADR-001 reserves. The person's step is deliberately not
        // it: outcome is about the step, and an answered step succeeded, however it was answered.
        trailers.Add(new KeyValuePair<string, string>("Outcome", OutcomeOf(outcome)));

        return trailers;
    }

    /// <summary>
    /// The trailers on the commit that marks a retry. Written through the shared opening rather than
    /// <see cref="For"/> because it is not the end of a step and has no outcome.
    /// </summary>
    public static IReadOnlyList<KeyValuePair<string, string>> ForRetry(
        Run run,
        string step,
        int id,
        int position,
        string stepBase,
        int attempt)
    {
        var trailers = Opening(run, step, id, position, stepBase);

        trailers.AddRange(AttemptAndCause(attempt, CauseOf(attempt)));

        return trailers;
    }

    /// <summary>
    /// The trailers on the commit for what a conflict judge's session left behind: the run, the
    /// session and an outcome, since the judge is no step.
    /// </summary>
    public static IReadOnlyList<KeyValuePair<string, string>> ForJudgeSession(Run run, int session) =>
    [
        new("Run-Id", run.Id),
        new("Judge-Session", session.ToString(CultureInfo.InvariantCulture)),
        new("Outcome", OutcomeOf(StepOutcome.Succeeded)),
    ];

    /// <summary>
    /// The trailers on a commit the tool makes for the run as a whole, outside every step. It has no
    /// step trailers because no step made it.
    /// </summary>
    public static IReadOnlyList<KeyValuePair<string, string>> ForRunCommit(Run run) =>
    [
        new("Run-Id", run.Id),
        new("Outcome", OutcomeOf(StepOutcome.Succeeded)),
    ];

    /// <summary>
    /// What caused an attempt: the card for the first, and a person for every retry after it
    /// (<c>ADR-003</c> §4). The cause word <c>retry</c> stays reserved for an automatic one nobody
    /// has built.
    /// </summary>
    public static string CauseOf(int attempt) => attempt <= 1 ? "card" : "person";

    /// <summary>The trailers every step's commit starts with: the run, the step and, when it has them, the card and its board item.</summary>
    private static List<KeyValuePair<string, string>> Opening(
        Run run,
        string step,
        int id,
        int position,
        string stepBase)
    {
        var trailers = new List<KeyValuePair<string, string>>
        {
            new("Run-Id", run.Id),
            new("Step", step),
            new("Step-Id", id.ToString(CultureInfo.InvariantCulture)),
            new("Step-Position", position.ToString(CultureInfo.InvariantCulture)),
            new("Step-Base", stepBase),
        };

        if (run.CardNumber is { } number)
        {
            trailers.Add(new KeyValuePair<string, string>("Card", $"{run.Repository}#{number}"));
        }

        if (run.ItemId is { Length: > 0 } itemId)
        {
            trailers.Add(new KeyValuePair<string, string>("Board-Item", itemId));
        }

        return trailers;
    }

    /// <summary>The attempt number and, when one is known, what caused it.</summary>
    private static IEnumerable<KeyValuePair<string, string>> AttemptAndCause(int attempt, string? cause)
    {
        yield return new("Attempt", attempt.ToString(CultureInfo.InvariantCulture));

        if (cause is { Length: > 0 })
        {
            yield return new("Cause", cause);
        }
    }

    /// <summary>
    /// The spending trailers, in order, leaving out every figure the agent did not report: a
    /// dollar amount or token count it never gave is absent, never zero.
    /// </summary>
    private static IEnumerable<KeyValuePair<string, string>> SpendingTrailers(StepSpending spending)
    {
        if (spending.SizeInDollars is { } dollars)
        {
            yield return new("Cost-Usd", dollars.ToString("0.0000", CultureInfo.InvariantCulture));
        }

        if (spending.Duration > TimeSpan.Zero)
        {
            yield return new("Duration", spending.Duration.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture));
        }

        if (spending.Turns > 0)
        {
            yield return new("Turns", spending.Turns.ToString(CultureInfo.InvariantCulture));
        }

        if (spending.Usage is { } usage)
        {
            foreach (var (key, count) in new (string Key, long? Count)[]
            {
                ("Input-Tokens", usage.InputTokens),
                ("Output-Tokens", usage.OutputTokens),
                ("Cache-Read-Tokens", usage.CacheReadTokens),
                ("Cache-Write-Tokens", usage.CacheWriteTokens),
                ("Reasoning-Tokens", usage.ReasoningTokens),
            })
            {
                if (count is { } value)
                {
                    yield return new(key, value.ToString(CultureInfo.InvariantCulture));
                }
            }
        }
    }

    /// <summary>How an outcome reads in a commit's <c>Outcome</c> trailer.</summary>
    private static string OutcomeOf(StepOutcome outcome) => outcome.ToString().ToLowerInvariant();
}
