using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Runs.RunModel;

namespace KnowledgeNetwork.Orchestration.Runs.Coordination;

/// <summary>
/// The pure part of starting a run: choosing the agent, model and effort, and writing that choice
/// onto the workflow's steps.
/// </summary>
public static class AgentAndModelChoice
{
    /// <summary>
    /// The most models a refusal names. opencode can offer hundreds, and a sentence that lists them
    /// all is no longer one a person reads.
    /// </summary>
    private const int ModelsNamed = 8;

    /// <summary>A name as given, or null when it is blank and so means "not chosen".</summary>
    internal static string? Named(string? name) => string.IsNullOrWhiteSpace(name) ? null : name.Trim();

    /// <summary>
    /// The agent and model a run was asked for, with an omitted model taken as the agent's default,
    /// and the same for its effort.
    /// </summary>
    /// <exception cref="ArgumentException">The agent is not available, or does not offer the model or effort.</exception>
    internal static AgentChoice Chosen(
        string agent, string? model, string? effort, IReadOnlyList<AgentEntry> listed)
    {
        var entry = Available(agent, listed);

        var chosenModel = model is null
            ? Named(entry.DefaultModel)
            : Offered(entry, model) is { } offered
                ? offered
                : throw new ArgumentException(
                    $"Agent '{entry.Name}' does not offer the model '{model}'. Its models: {ModelsOf(entry)}.");

        var chosenEffort = Effort(entry, effort);

        return new AgentChoice(entry.Name, chosenModel, chosenEffort);
    }

    /// <summary>
    /// The agent's own spelling of an effort it offers, its configured one when none was asked
    /// for, or null when it has neither.
    /// </summary>
    /// <exception cref="ArgumentException">An effort was asked for that the agent cannot run at.</exception>
    private static string? Effort(AgentEntry entry, string? effort)
    {
        if (effort is null)
        {
            return Named(entry.DefaultEffort) is { } configured
                ? OfferedEffort(entry, configured) ?? configured
                : null;
        }

        if (entry.Efforts.Count == 0)
        {
            throw new ArgumentException(
                $"Agent '{entry.Name}' does not offer an effort, so it cannot run at '{effort}'.");
        }

        return OfferedEffort(entry, effort)
            ?? throw new ArgumentException(
                $"Agent '{entry.Name}' does not offer the effort '{effort}'. Its efforts: {EffortsOf(entry)}.");
    }

    /// <summary>
    /// The agent's own spelling of a model it offers, or null when it offers none such. Matched
    /// without case so "Opus" finds "opus".
    /// </summary>
    private static string? Offered(AgentEntry entry, string model) =>
        entry.Models.FirstOrDefault(name => string.Equals(name, model, StringComparison.OrdinalIgnoreCase));

    /// <summary>The agent's own spelling of an effort it offers, or null when it offers none such.</summary>
    private static string? OfferedEffort(AgentEntry entry, string effort) =>
        entry.Efforts.FirstOrDefault(name => string.Equals(name, effort, StringComparison.OrdinalIgnoreCase));

    /// <summary>The agent's entry in the listing, when it can be run on this machine.</summary>
    /// <exception cref="ArgumentException">It cannot, said with the listing's own reason.</exception>
    internal static AgentEntry Available(string agent, IReadOnlyList<AgentEntry> listed)
    {
        var entry = listed.FirstOrDefault(
            candidate => string.Equals(candidate.Name, agent, StringComparison.OrdinalIgnoreCase));

        return entry switch
        {
            { Available: true } => entry,
            { } unavailable => throw new ArgumentException(
                $"Agent '{unavailable.Name}' is not available. {unavailable.UnavailableReason}"),
            null => throw new ArgumentException(
                $"Agent '{agent}' is not available. This tool could not ask it for its models."),
        };
    }

    /// <summary>
    /// The reviewer when none was named: the other agent, so the review is independent of the
    /// writing, or the same agent when no other is available (ADR-008 §6). The same agent is still
    /// a fresh session, because every step is one.
    /// </summary>
    internal static string OtherThan(string agent, IReadOnlyList<AgentEntry> listed) =>
        listed.FirstOrDefault(entry =>
            entry.Available && !string.Equals(entry.Name, agent, StringComparison.OrdinalIgnoreCase))?.Name
        ?? agent;

    /// <summary>
    /// The second reviewer when none was named: a model neither the writer's nor the reviewer's if
    /// one is offered, else any model but the reviewer's, else the reviewer's own pick, whose fresh
    /// session is another reviewer (ADR-013 §4).
    /// </summary>
    internal static AgentChoice SecondReviewer(
        AgentChoice writing, AgentChoice reviewing, IReadOnlyList<AgentEntry> listed)
    {
        foreach (var avoidTheWriterToo in new[] { true, false })
        {
            foreach (var entry in listed.Where(entry => entry.Available))
            {
                var fits = entry.Models
                    .Where(model => !SameChoice(entry.Name, model, reviewing.Agent, reviewing.Model)
                        && (!avoidTheWriterToo
                            || !SameChoice(entry.Name, model, writing.Agent, writing.Model)))
                    .ToList();

                if (fits.Count == 0)
                {
                    continue;
                }

                var model = fits[0];

                if (Named(entry.DefaultModel) is { } configured
                    && fits.FirstOrDefault(candidate =>
                        string.Equals(candidate, configured, StringComparison.OrdinalIgnoreCase)) is { } preferred)
                {
                    model = preferred;
                }

                return new AgentChoice(entry.Name, model, Effort(entry, null));
            }
        }

        return reviewing;
    }

    /// <summary>
    /// Refuses a start whose two reviewers are the same agent and model while a different model can
    /// run, since a fresh session of one reviewer is not the second reviewer ADR-013 asks for.
    /// </summary>
    /// <exception cref="ArgumentException">They are the same, and another model can run.</exception>
    internal static void RefuseSameReviewers(
        AgentChoice reviewing, AgentChoice secondReviewer, IReadOnlyList<AgentEntry> listed)
    {
        if (!SameChoice(reviewing.Agent, reviewing.Model, secondReviewer.Agent, secondReviewer.Model)
            || !AnotherModelCanRun(reviewing, listed))
        {
            return;
        }

        throw new ArgumentException(
            "The second reviewer must be a different model from the reviewer while another model can run; "
            + $"both are '{reviewing.Agent}' with '{reviewing.Model}'.");
    }

    private static bool SameChoice(string agent, string? model, string otherAgent, string? otherModel) =>
        string.Equals(agent, otherAgent, StringComparison.OrdinalIgnoreCase)
        && string.Equals(model, otherModel, StringComparison.OrdinalIgnoreCase);

    private static bool AnotherModelCanRun(AgentChoice reviewing, IReadOnlyList<AgentEntry> listed) =>
        listed.Any(entry => entry.Available
            && entry.Models.Any(model => !SameChoice(entry.Name, model, reviewing.Agent, reviewing.Model)));

    private static string ModelsOf(AgentEntry entry) =>
        entry.Models.Count <= ModelsNamed
            ? string.Join(", ", entry.Models)
            : $"{string.Join(", ", entry.Models.Take(ModelsNamed))} and {entry.Models.Count - ModelsNamed} more";

    private static string EffortsOf(AgentEntry entry) => string.Join(", ", entry.Efforts);

    /// <summary>
    /// A workflow step with the loops' limits from the person's settings: the rounds a Review's loop
    /// goes, the fixes a failing Check gets, and the tries at a merge conflict before Land (ADR-013,
    /// addendum of 2026-10-13 on loop limits).
    /// </summary>
    internal static WorkflowStep Limited(WorkflowStep step, RunOptions limits) => step.Kind switch
    {
        // A Review the workflow gives no limit starts no loop, and the setting does not give it one.
        RunStepKind.Review when step.MaxFixes is not null => step with { MaxFixes = limits.ReviewRounds },
        RunStepKind.Check => step with { MaxFixes = limits.CheckFixes },
        RunStepKind.Land => step with { MaxFixes = limits.ConflictRounds },
        _ => step,
    };

    /// <summary>
    /// A workflow step with the choice made at start written onto it: the reviewer on a Review, the
    /// agent on every other agent step. The choice lives on the steps (ADR-006), so the run's table
    /// needs nothing new.
    /// </summary>
    /// <remarks>
    /// The step's own name wins. A model belongs to its agent, so a step that names its own agent
    /// keeps its own model too, unchecked, and a null one there means that agent's configured
    /// default rather than a model chosen for a different agent. A step that names only a model
    /// keeps that model and takes the chosen agent, which must offer it; it is stored as that agent
    /// spells it, as a model chosen at start is, because an agent may not take "OpenCode/Big-Pickle"
    /// for "opencode/big-pickle". An effort set on the step is kept as it is, unchecked, since no
    /// workflow sets one until #78's editor; otherwise it takes the effort chosen at start.
    /// </remarks>
    /// <param name="reviewer">The reviewer the person named, or null when it was picked for them.</param>
    /// <exception cref="ArgumentException">
    /// The step names only a model, and the agent it takes does not offer it.
    /// </exception>
    internal static WorkflowStep Stamped(
        WorkflowStep step,
        AgentChoice writing,
        AgentChoice reviewing,
        string? reviewer,
        IReadOnlyList<AgentEntry> listed)
    {
        if (ChoiceFor(step, writing, reviewing) is not { } choice)
        {
            return step;
        }

        if (Named(step.Model) is not { } model)
        {
            return step with { Agent = choice.Agent, Model = choice.Model, Effort = Named(step.Effort) ?? choice.Effort };
        }

        var entry = Available(choice.Agent, listed);

        if (Offered(entry, model) is { } offered)
        {
            return step with { Agent = choice.Agent, Model = offered, Effort = Named(step.Effort) ?? choice.Effort };
        }

        var review = step.Kind == RunStepKind.Review;

        throw new ArgumentException(
            $"Step '{step.Name}' names the model '{model}' but no agent, so it would run under "
            + (review ? $"the reviewer, '{entry.Name}'" : $"'{entry.Name}'")
            + $", which does not offer that model. Its models: {ModelsOf(entry)}."
            + (review && reviewer is null ? PickedBecause(writing, reviewing, listed) : ""));
    }

    /// <summary>
    /// Why a reviewer nobody named is the one it is, said after a refusal that names it, because
    /// the person never chose that agent and may not know where it came from.
    /// </summary>
    private static string PickedBecause(
        AgentChoice writing, AgentChoice reviewing, IReadOnlyList<AgentEntry> listed)
    {
        if (!string.Equals(reviewing.Agent, writing.Agent, StringComparison.OrdinalIgnoreCase))
        {
            return " No reviewer was chosen, so the review goes to the agent that is not writing the change.";
        }

        // The reviewer fell back to the writer, so the agent that would have reviewed is named with
        // its own reason, in the sentence a refusal of that agent would use.
        var missing = listed
            .Where(entry => !entry.Available
                && !string.Equals(entry.Name, writing.Agent, StringComparison.OrdinalIgnoreCase))
            .Select(entry => $" Agent '{entry.Name}' is not available."
                + (Named(entry.UnavailableReason) is { } reason ? $" {reason}" : ""));

        return " No reviewer was chosen and no other agent is available, so the writing agent reviews too."
            + string.Concat(missing);
    }

    /// <summary>
    /// The choice made at start that a step takes: the reviewer's on a Review, the writer's on every
    /// other agent step. Null for a step that is not an agent's or names its own agent.
    /// </summary>
    private static AgentChoice? ChoiceFor(WorkflowStep step, AgentChoice writing, AgentChoice reviewing)
    {
        if (step.Performer != RunPerformer.Agent || Named(step.Agent) is not null)
        {
            return null;
        }

        return step.Kind == RunStepKind.Review ? reviewing : writing;
    }
}
