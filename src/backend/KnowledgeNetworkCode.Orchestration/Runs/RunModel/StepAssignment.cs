namespace KnowledgeNetworkCode.Orchestration.Runs.RunModel;

/// <summary>The job an agent step does, which decides what it is told, what it may press and how
/// its reply is judged.</summary>
public enum StepRole
{
    /// <summary>Work out how to do the card, and write the plan.</summary>
    Plan,

    /// <summary>Make the change, answering neither a review nor a check.</summary>
    Change,

    /// <summary>Fix what a review found.</summary>
    FixReview,

    /// <summary>Fix what a check found.</summary>
    FixCheck,

    /// <summary>Resolve the conflicts a merge of the base branch left.</summary>
    Resolve,

    /// <summary>Run the build, the tests and the plan's own check.</summary>
    Check,

    /// <summary>Judge the change against the card.</summary>
    Review,

    /// <summary>Judge the change again, as the second reviewer of a round.</summary>
    SecondReview,
}

/// <summary>What an agent step is for, and the step it answers.</summary>
/// <remarks>
/// Worked out from the steps as stored and never saved, so a run stored before this existed reads
/// the same job. It uses nothing but the run model, so the model and the agent prompts both read it.
/// </remarks>
public sealed record StepAssignment(
    StepRole Role,
    (int Position, RunStep Step)? Answered,
    bool KeepsFindings)
{
    /// <summary>The job of the agent step at <paramref name="position"/>.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The step is a tool's or a person's.</exception>
    public static StepAssignment Of(Run run, int position) =>
        TryOf(run, position)
        ?? throw new ArgumentOutOfRangeException(
            nameof(position), position, "Only plan, edit, check and review steps run here.");

    /// <summary>The job of the agent step at <paramref name="position"/>, or null when it has none.</summary>
    public static StepAssignment? TryOf(Run run, int position)
    {
        if (position < 0 || position >= run.Steps.Count)
        {
            return null;
        }

        var step = run.Steps[position];
        var answered = AnsweredBy(run, position);
        var role = RoleOf(step, answered);

        if (role is null)
        {
            return null;
        }

        var owned = role switch
        {
            StepRole.Review or StepRole.SecondReview =>
                LoopRules.OwnerOf(step)?.Name is RunStepOrigin.ReviewLoop or RunStepOrigin.LandLoop,
            StepRole.FixReview =>
                answered is { } review
                && LoopRules.OwnerOf(review.Step)?.Name is RunStepOrigin.ReviewLoop or RunStepOrigin.LandLoop,
            _ => false,
        };

        return new StepAssignment(role.Value, answered, owned);
    }

    private static StepRole? RoleOf(RunStep step, (int Position, RunStep Step)? answered) =>
        step.Kind switch
        {
            RunStepKind.Plan => StepRole.Plan,
            RunStepKind.Check => StepRole.Check,
            RunStepKind.Review when step.ReviewerRole == ReviewerRole.Second => StepRole.SecondReview,
            RunStepKind.Review => StepRole.Review,
            RunStepKind.Edit when LoopRules.IsResolve(step) => StepRole.Resolve,
            RunStepKind.Edit => answered?.Step.Kind switch
            {
                RunStepKind.Review => StepRole.FixReview,
                RunStepKind.Check => StepRole.FixCheck,
                _ => StepRole.Change,
            },
            _ => null,
        };

    /// <summary>
    /// The earlier agent step an Edit step answers, and the one whose words it is handed. For every
    /// other kind this is simply the nearest earlier agent step.
    /// </summary>
    /// <remarks>
    /// Normally a fix sits directly after the Review it answers, so the nearest earlier agent step
    /// <em>is</em> the Review. A Fix that raised a flag and was continued from breaks that:
    /// the new Fix is inserted after the flagging Fix, so the nearest earlier agent step is that
    /// Fix — itself a Fix, an Edit the review loop added — while the Review the new Fix must still
    /// answer, and whose Must fix findings it must still be handed, sits one step further back. Only
    /// an added Fix is skipped for that reason: a workflow Edit is never skipped, so a workflow Edit
    /// directly after a Review still answers that Review.
    /// <para>
    /// A Review of the review block answers the change and not the Check before it, so it passes over
    /// the block's Checks to the nearest Fix or Edit: its first review covers the whole change,
    /// every test Fix included. It passes over the block's Reviews too: a second reviewer sits just
    /// after its partner, whose words it is never handed (ADR-013 §5). A test Fix still answers its
    /// Check.
    /// </para>
    /// </remarks>
    internal static (int Position, RunStep Step)? AnsweredBy(Run run, int position)
    {
        var step = run.Steps[position];
        var answers = step.Kind == RunStepKind.Edit;
        var reviewsTheChange = step is { Kind: RunStepKind.Review, BlockPart: not null };

        return LastBefore(
            run,
            position,
            earlier => earlier.Performer == RunPerformer.Agent
                && !(answers && earlier is { Kind: RunStepKind.Edit, Origin: not RunStepOrigin.Workflow })
                && !(reviewsTheChange
                    && earlier is { Kind: RunStepKind.Check or RunStepKind.Review, BlockPart: not null }));
    }

    /// <summary>
    /// The nearest earlier step that matches, with its position, or null when there is none.
    /// </summary>
    /// <remarks>
    /// The position travels with the step because the position, not the name, is what identifies a
    /// step — two steps in one run can share a name (ADR-004) — and it is half of the step's file
    /// name.
    /// </remarks>
    private static (int Position, RunStep Step)? LastBefore(
        Run run,
        int position,
        Func<RunStep, bool> matches)
    {
        for (var earlier = position - 1; earlier >= 0; earlier--)
        {
            if (matches(run.Steps[earlier]))
            {
                return (earlier, run.Steps[earlier]);
            }
        }

        return null;
    }
}
