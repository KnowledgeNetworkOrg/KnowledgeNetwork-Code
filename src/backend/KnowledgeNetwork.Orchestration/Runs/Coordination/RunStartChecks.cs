using KnowledgeNetwork.Orchestration.Runs.RunModel;

namespace KnowledgeNetwork.Orchestration.Runs.Coordination;

/// <summary>The pure part of starting a run: whether a list of steps can be run at all.</summary>
public static class RunStartChecks
{
    /// <summary>
    /// Why a list of steps cannot be run at all, or null when it can.
    /// </summary>
    /// <remarks>
    /// Checked once, at start, before a run exists. Prepare must come first because every other
    /// step works inside the copy it makes, and land last because it is what publishes the work.
    /// An approve step is performed by a person and is not refused: the run stops there and waits
    /// until an answer arrives. The first review or approve step must not come right after prepare
    /// either, because the draft pull request opens once the step before it has been pushed (#144)
    /// and prepare pushes nothing. The list's stages must never move backwards and must end in Delivery,
    /// so the board only ever shows a run moving left to right — since a default stage is never
    /// earlier than the step before it, only an explicitly given stage can trip either of those.
    /// The review block must sit in the Review stage, and a Check needs an Edit to review the change
    /// of (ADR-013 §1). Anything else about a list is the business of whoever edits it.
    /// </remarks>
    public static string? Unrunnable(IReadOnlyList<WorkflowStep> list)
    {
        if (list.Count == 0)
        {
            return "This list of steps is empty. A run needs at least a prepare step first and a land step last.";
        }

        if (list[0].Kind != RunStepKind.Prepare)
        {
            return "A run's first step must be a prepare step, because every other step works inside the copy it makes.";
        }

        if (list[^1].Kind != RunStepKind.Land)
        {
            return "A run's last step must be a land step, because nothing else publishes the work.";
        }

        if (BoundaryIn(list.Select(step => step.Kind)) == 1)
        {
            return "This list's first review or approve step comes right after prepare, and nothing "
                + "has been pushed for a draft pull request to point at. A step that writes a "
                + "commit must come before it.";
        }

        var stages = Workflow.DefaultStages(list.Select(step => (step.Kind, step.Stage)));

        for (var position = 1; position < stages.Count; position++)
        {
            if (stages[position] < stages[position - 1])
            {
                return "This list's steps move backwards on the board: a step's stage must never "
                    + "come before the stage of the step before it, so a run only ever moves forward.";
            }
        }

        if (stages[^1] != RunStage.Delivery)
        {
            return "A run's last step must sit in the Delivery stage, because that is where the board shows a finished run.";
        }

        // Read from a list Workflow.WithReviewBlock has been through, so the block is one Check
        // directly followed by one Review and only a stage given to an earlier step can move it.
        if (list.Any(step => step.Kind == RunStepKind.Check) && !list.Any(step => step.Kind == RunStepKind.Edit))
        {
            return "The review block reviews a change: put an Edit step before it.";
        }

        var block = Workflow.BlockStart(list.Select(step => step.Kind).ToList());

        if (block >= 0 && (stages[block] != RunStage.Review || stages[block + 1] != RunStage.Review))
        {
            return "This list's review block must sit in the Review stage: its Check and its Review are "
                + "one piece, after the change is made and before Land.";
        }

        return null;
    }

    /// <summary>
    /// Where a run's first review or approve step sits, or null when its list has neither.
    /// </summary>
    /// <remarks>
    /// The point the run's pull request opens as a draft before (#144): the step before this one
    /// has been pushed, so there is a branch for the draft to point at, and a person waiting at a
    /// gate has the run's account in front of them. Taken from the run's own list, which is the
    /// snapshot it started with (ADR-004), and never judged per step.
    /// </remarks>
    internal static int? BoundaryIn(IEnumerable<RunStepKind> kinds)
    {
        var position = 0;

        foreach (var kind in kinds)
        {
            if (kind is RunStepKind.Review or RunStepKind.Approve)
            {
                return position;
            }

            position++;
        }

        return null;
    }

    /// <summary>
    /// Where a stored run's first review or approve step sits, or null when its list has no such
    /// step besides an outside-card decision.
    /// </summary>
    /// <remarks>
    /// The outside-card decision asks before anything has been pushed, so it is not a place a draft
    /// pull request can open. Leaving it out keeps a card the person drops from opening one.
    /// </remarks>
    internal static int? BoundaryIn(IEnumerable<RunStep> steps)
    {
        var position = 0;

        foreach (var step in steps)
        {
            if (step.Origin != RunStepOrigin.OutsideCard
                && (step.Kind is RunStepKind.Review or RunStepKind.Approve))
            {
                return position;
            }

            position++;
        }

        return null;
    }
}
