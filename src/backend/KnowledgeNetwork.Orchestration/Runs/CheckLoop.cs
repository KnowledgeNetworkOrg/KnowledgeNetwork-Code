namespace KnowledgeNetwork.Orchestration.Runs;

/// <summary>
/// The Check loop's one rule: a Check that says FAIL goes round, a Fix and another Check, until
/// three Fixes have answered it (ADR-008 §3).
/// </summary>
/// <remarks>
/// Kept in one place because two callers decide it: the coordinator, which inserts the round, and
/// the step runner, which writes the Check's state into its own commit before the coordinator
/// hears of it. Deciding it twice in two ways would leave the branch and the store disagreeing
/// about the same step.
/// </remarks>
public static class CheckLoop
{
    /// <summary>The most Fix steps the Check loop inserts before a FAIL fails the run.</summary>
    /// <remarks>
    /// Fixed here rather than set on the step, and three because that is the number every automatic
    /// retry in this tool starts from (ADR-008 §3).
    /// </remarks>
    public const int MaxFixes = 3;

    /// <summary>Whether the Check at this position goes round again rather than failing the run.</summary>
    /// <remarks>
    /// The bound is read off the Check's own round in the check loop: the workflow's Check is round
    /// 0, and each Check the loop inserts carries the next round, so a resumed run counts exactly as
    /// one that never stopped.
    /// </remarks>
    public static bool GoesRound(Run run, int position, CheckVerdict? verdict) =>
        run.Steps[position].Kind == RunStepKind.Check
        && verdict == CheckVerdict.Fail
        && run.Steps[position].RoundIn(RunStepOrigin.CheckLoop) < MaxFixes;
}
