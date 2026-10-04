namespace KnowledgeNetwork.Orchestration.Runs;

/// <summary>
/// The Check loop's one rule: a Check that says FAIL goes round, a Fix and another Check, until
/// three Fixes have answered it, then a Decide pause — never a failed run (ADR-008 §3, #195). A
/// Check that says BLOCKED pauses at once, whatever its round, because no Fix can help (#173).
/// </summary>
/// <remarks>
/// Kept in one place because two callers decide it: the coordinator, which inserts the round or the
/// pause, and the step runner, which writes the Check's state into its own commit before the
/// coordinator hears of it. Deciding it twice in two ways would leave the branch and the store
/// disagreeing about the same step.
/// </remarks>
public static class CheckLoop
{
    /// <summary>
    /// The most Fix steps the Check loop inserts before its Decide pause. Fixed here rather than
    /// set on the step, and three because that is the number every automatic retry in this tool
    /// starts from (ADR-008 §3). A Continue at the pause grants a fresh three.
    /// </summary>
    public const int MaxFixes = 3;

    /// <summary>Whether the Check at this position goes round again rather than pausing.</summary>
    /// <remarks>
    /// The bound counts from the loop's last pause: the workflow's Check is round 0, and a Check of
    /// round 4 after a pause of round 3 goes round because only one round has passed since that
    /// pause.
    /// </remarks>
    public static bool GoesRound(Run run, int position, CheckVerdict? verdict) =>
        run.Steps[position].Kind == RunStepKind.Check
        && verdict == CheckVerdict.Fail
        && run.RoundsSinceLastPause(position, RunStepOrigin.CheckLoop) < MaxFixes;

    /// <summary>Whether the Check at this position pauses the run for a person.</summary>
    /// <remarks>
    /// A Check that said FAIL and does not go round, its loop having no rounds left, or a Check that
    /// said BLOCKED, whatever its round: nothing outside the change can be fixed by going round.
    /// </remarks>
    public static bool Pauses(Run run, int position, CheckVerdict? verdict) =>
        run.Steps[position].Kind == RunStepKind.Check
        && (verdict == CheckVerdict.Blocked
            || (verdict == CheckVerdict.Fail && !GoesRound(run, position, verdict)));
}
