using System.Globalization;
using KnowledgeNetwork.Orchestration.Runs.RunModel;

namespace KnowledgeNetwork.Orchestration.Runs.BranchRecord;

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
/// </remarks>
public static class StepTrailers
{
    /// <param name="agent">Which agent and version produced the step, or null for a person or the tool.</param>
    /// <param name="id">The step's lasting identity, which a reader matches on.</param>
    /// <param name="sessionId">The agent's own id for the conversation, when it announced one.</param>
    /// <param name="attempt">Left out for a commit that is no attempt's record: a person's answer, landing's.</param>
    /// <param name="cause">From <see cref="CauseOf"/>.</param>
    /// <param name="held">The locked files the commit changed, one trailer each (ADR-010, addendum of 2026-10-13).</param>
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
        IReadOnlyList<string>? held = null)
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
            trailers.Add(new KeyValuePair<string, string>(
                "Attempt", attemptNumber.ToString(CultureInfo.InvariantCulture)));

            if (cause is { Length: > 0 })
            {
                trailers.Add(new KeyValuePair<string, string>("Cause", cause));
            }
        }

        foreach (var path in held ?? [])
        {
            trailers.Add(new KeyValuePair<string, string>(LockedFilesGuard.Trailer, path));
        }

        // "needs-input" is the third value ADR-001 reserves. The person's step is deliberately not
        // it: outcome is about the step, and an answered step succeeded, however it was answered.
        trailers.Add(new KeyValuePair<string, string>("Outcome", outcome.ToString().ToLowerInvariant()));

        return trailers;
    }

    /// <summary>
    /// What caused an attempt: the card for the first, and a person for every retry after it
    /// (<c>ADR-003</c> §4). The cause word <c>retry</c> stays reserved for an automatic one nobody
    /// has built.
    /// </summary>
    public static string CauseOf(int attempt) => attempt <= 1 ? "card" : "person";
}
