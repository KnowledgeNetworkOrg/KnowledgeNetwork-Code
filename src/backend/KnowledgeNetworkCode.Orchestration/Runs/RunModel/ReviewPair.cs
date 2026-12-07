namespace KnowledgeNetworkCode.Orchestration.Runs.RunModel;

/// <summary>
/// The two Review steps of one round, which run side by side (ADR-013 §5).
/// </summary>
/// <remarks>
/// Only an adjacent journey Review and second Review of one pair are a pair: the block's, of the
/// same part and round, or the Land loop's, of the same round. A sign-off round's second Review has
/// no partner to start with: the journey Review it follows already ended.
/// </remarks>
public static class ReviewPair
{
    /// <summary>The pair, when <paramref name="position"/> is its first step; null otherwise.</summary>
    public static (int First, int Second)? At(Run run, int position)
    {
        if (position < 0 || position + 1 >= run.Steps.Count)
        {
            return null;
        }

        var first = run.Steps[position];
        var second = run.Steps[position + 1];

        return IsReview(first, ReviewerRole.Journey)
            && IsReview(second, ReviewerRole.Second)
            && first.Round == second.Round
            && LoopRules.PartnerOf(run, position) == position + 1
                ? (position, position + 1)
                : null;
    }

    /// <summary>The pair, when <paramref name="position"/> is either of its steps; null otherwise.</summary>
    public static (int First, int Second)? Containing(Run run, int position) =>
        At(run, position) ?? (position > 0 && At(run, position - 1) is { } pair && pair.Second == position
            ? pair
            : null);

    /// <summary>
    /// Whether a step may begin while the step before it is not done because it is the second
    /// Review of a pair whose first Review is running.
    /// </summary>
    public static bool SecondMayStartWhileBeforeRuns(Run run, int position) =>
        position > 0
        && position < run.Steps.Count
        && IsReview(run.Steps[position], ReviewerRole.Second)
        && run.Steps[position - 1].State == RunStepState.Running
        && IsReview(run.Steps[position - 1], ReviewerRole.Journey)
        && LoopRules.PartnerOf(run, position - 1) == position;

    /// <summary>
    /// The pair's steps that ended without succeeding, in list order: the ones a Retry runs again.
    /// A step still waiting never ran, so the pair's ordinary start runs it.
    /// </summary>
    public static IReadOnlyList<int> NotSucceeded(Run run, (int First, int Second) pair) =>
        new[] { pair.First, pair.Second }
            .Where(position => run.Steps[position].State
                is RunStepState.Failed or RunStepState.Interrupted or RunStepState.Cancelled)
            .ToList();

    private static bool IsReview(RunStep step, ReviewerRole role) =>
        (step is { Kind: RunStepKind.Review, BlockPart: not null }
            || step is { Kind: RunStepKind.Review, Origin: RunStepOrigin.LandLoop, Stage: RunStage.Delivery })
        && (step.ReviewerRole ?? ReviewerRole.Journey) == role;
}
