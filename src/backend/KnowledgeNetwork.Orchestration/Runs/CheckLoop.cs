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
    public static bool GoesRound(Run run, int position, CheckVerdict? verdict) =>
        run.Steps[position].Kind == RunStepKind.Check
        && verdict == CheckVerdict.Fail
        && FixesBefore(run, position) < MaxFixes;

    /// <summary>
    /// How many Fix steps already answer a Check in the stretch that ends at this one.
    /// </summary>
    /// <remarks>
    /// Counted back from the run's own list, a Check with an Edit directly after it at a time, so a
    /// resumed run counts exactly as one that never stopped, and a second Check elsewhere in the
    /// list starts a count of its own.
    /// </remarks>
    public static int FixesBefore(Run run, int position)
    {
        var fixes = 0;

        for (var at = position;
            at >= 2 && run.Steps[at - 1].Kind == RunStepKind.Edit && run.Steps[at - 2].Kind == RunStepKind.Check;
            at -= 2)
        {
            fixes++;
        }

        return fixes;
    }
}
