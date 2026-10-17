using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Runs.RunModel;

namespace KnowledgeNetwork.Orchestration.Runs.Coordination;

/// <summary>
/// The pure part of starting a run: choosing the agent and model, and writing that choice onto the
/// workflow's steps.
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
    /// The agent and model a run was asked for, with an omitted model taken as the agent's default.
    /// </summary>
    /// <exception cref="ArgumentException">The agent is not available, or does not offer the model.</exception>
    internal static AgentChoice Chosen(string agent, string? model, IReadOnlyList<AgentEntry> listed)
    {
        var entry = Available(agent, listed);

        if (model is null)
        {
            return new AgentChoice(entry.Name, Named(entry.DefaultModel));
        }

        return Offered(entry, model) is { } offered
            ? new AgentChoice(entry.Name, offered)
            : throw new ArgumentException(
                $"Agent '{entry.Name}' does not offer the model '{model}'. Its models: {ModelsOf(entry)}.");
    }

    /// <summary>
    /// The agent's own spelling of a model it offers, or null when it offers none such. Matched
    /// without case so "Opus" finds "opus".
    /// </summary>
    private static string? Offered(AgentEntry entry, string model) =>
        entry.Models.FirstOrDefault(name => string.Equals(name, model, StringComparison.OrdinalIgnoreCase));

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

    private static string ModelsOf(AgentEntry entry) =>
        entry.Models.Count <= ModelsNamed
            ? string.Join(", ", entry.Models)
            : $"{string.Join(", ", entry.Models.Take(ModelsNamed))} and {entry.Models.Count - ModelsNamed} more";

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
    /// for "opencode/big-pickle".
    /// </remarks>
    /// <param name="reviewer">The reviewer the person named, or null when it was picked for them.</param>
    /// <exception cref="ArgumentException">
    /// The step names only a model, and the agent it takes does not offer it.
    /// </exception>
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
            return step with { Agent = choice.Agent, Model = choice.Model };
        }

        var entry = Available(choice.Agent, listed);

        if (Offered(entry, model) is { } offered)
        {
            return step with { Agent = choice.Agent, Model = offered };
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
