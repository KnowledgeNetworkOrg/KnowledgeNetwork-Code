using System.Globalization;

namespace KnowledgeNetwork.Orchestration.Runs;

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
    /// <param name="sessionId">The agent's own id for the conversation, when it announced one.</param>
    public static IReadOnlyList<KeyValuePair<string, string>> For(
        Run run,
        string step,
        int position,
        string stepBase,
        StepOutcome outcome,
        string? agent = null,
        string? sessionId = null)
    {
        var trailers = new List<KeyValuePair<string, string>>
        {
            new("Run-Id", run.Id),
            new("Step", step),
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

        // "needs-input" is the third value ADR-001 reserves. The person's step is deliberately not
        // it: outcome is about the step, and an answered step succeeded, however it was answered.
        trailers.Add(new KeyValuePair<string, string>("Outcome", outcome.ToString().ToLowerInvariant()));

        return trailers;
    }
}
