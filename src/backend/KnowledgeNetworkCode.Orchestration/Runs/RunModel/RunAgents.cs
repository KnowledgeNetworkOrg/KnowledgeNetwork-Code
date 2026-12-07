namespace KnowledgeNetworkCode.Orchestration.Runs.RunModel;

/// <summary>
/// Which agent performed a run's steps, resolved and folded down for the surfaces that show it.
/// </summary>
/// <remarks>
/// The agent lives on the step and a run only carries a default
/// (<c>ADR-006-agent-identity-is-per-step.md</c>), so every surface that used to print one name has
/// to decide what to print when the steps disagree. The rule, decided there: name the agent when
/// the steps agree, and name it per step when they do not. The record and the pull request share it
/// here; the run board, in TypeScript, mirrors it.
/// </remarks>
public static class RunAgents
{
    /// <summary>The agent that performs a step: the step's own name, or the run's default.</summary>
    public static string Of(Run run, RunStep step) =>
        string.IsNullOrWhiteSpace(step.Agent) ? run.Agent : step.Agent;

    /// <summary>
    /// A step's agent as a reader sees it. Once the step has run, what it ran with —
    /// "claude-code 2.1.269 · claude-sonnet-5 · effort xhigh"; before that, or for a step stored
    /// before this was recorded, the agent it asked for and its model if it named one — "claude",
    /// "claude · sonnet". The board spells it the same way.
    /// </summary>
    public static string Label(Run run, RunStep step) =>
        step.RanWith is { } ran
            ? Describe(ran)
            : string.IsNullOrWhiteSpace(step.Model) ? Of(run, step) : $"{Of(run, step)} · {step.Model}";

    /// <summary>
    /// How a reviewer signs its review, as the house rules sign one: the model and effort the step
    /// ran with joined as "opus-high", or the model alone when it had no effort. A step that has not
    /// run is signed with the model and effort it asked for, and one with no model at all with
    /// "unknown", because a signature is never guessed. The two parts fall back separately: the
    /// model falls back to the step's own when the run recorded none, but once the run recorded what
    /// it ran with, its effort is the one it ran at, even none.
    /// </summary>
    public static string Signature(RunStep step)
    {
        var model = Named(step.RanWith?.Model) ?? Named(step.Model) ?? "unknown";
        var effort = Named(step.RanWith is { } ran ? ran.Effort : step.Effort);

        return effort is null ? model : $"{model}-{effort}";
    }

    private static string? Named(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>
    /// What a step ran with, as "claude-code 2.1.269 · claude-sonnet-5 · effort xhigh". A part that
    /// is not known is left out rather than written as a guess.
    /// </summary>
    public static string Describe(StepRanWith ran) =>
        string.Join(
            " · ",
            new[]
            {
                ran.Program,
                ran.Model,
                string.IsNullOrWhiteSpace(ran.Effort) ? null : $"effort {ran.Effort}",
            }.Where(part => !string.IsNullOrWhiteSpace(part)));

    /// <summary>
    /// Every distinct agent that performs one of the run's agent steps, in the order they appear.
    /// </summary>
    /// <remarks>
    /// Tool steps are left out. They have no agent, and counting one would make an ordinary run look
    /// as though its steps disagreed.
    /// </remarks>
    public static IReadOnlyList<string> Performed(Run run) => Performed(run, run.Steps);

    /// <summary>
    /// The distinct agents among <paramref name="steps"/>, in the order they appear. A caller that
    /// shows only some of the steps — the pull request lists the ones that said what they did —
    /// passes those, so it can never name an agent that appears on no line.
    /// </summary>
    public static IReadOnlyList<string> Performed(Run run, IEnumerable<RunStep> steps) =>
        steps
            .Where(step => step.Performer == RunPerformer.Agent)
            .Select(step => Of(run, step))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>The names as a phrase: "claude", "claude and opencode", "a, b and c".</summary>
    public static string Join(IReadOnlyList<string> names) => names.Count switch
    {
        0 => "",
        1 => names[0],
        _ => string.Join(", ", names.Take(names.Count - 1)) + " and " + names[^1],
    };
}
