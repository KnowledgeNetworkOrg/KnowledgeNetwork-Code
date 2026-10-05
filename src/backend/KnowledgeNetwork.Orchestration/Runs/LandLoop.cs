namespace KnowledgeNetwork.Orchestration.Runs;

/// <summary>
/// The Land loop's count: how many Resolves a run has tried since its last pause, and whether the
/// person at that pause chose to land as it is (ADR-008 §3, #167).
/// </summary>
/// <remarks>
/// Kept in one place because two callers decide it: the coordinator, which inserts the next Resolve
/// or the pause, and the trial before Land, which reads whether the person already chose to land
/// without the base merged in.
/// </remarks>
public static class LandLoop
{
    /// <summary>
    /// The most Resolves the Land loop inserts before its Decide pause. Fixed here rather than set
    /// on the step, and three because that is the number every automatic retry in this tool starts
    /// from (ADR-008 §3). A Continue at the pause grants a fresh three.
    /// </summary>
    public const int MaxResolves = 3;

    /// <summary>
    /// How many Resolves the run has tried since its last Land-loop pause.
    /// </summary>
    /// <remarks>
    /// The highest round among its Resolve steps minus the round of its last pause. <see
    /// cref="Run.RoundsSinceLastPause"/> cannot be used here: the Check the loop inserts between a
    /// Resolve and Land is not the Land loop's own step, and its walk would stop there.
    /// </remarks>
    public static int ResolvesSinceLastPause(Run run)
    {
        var highest = 0;
        var paused = 0;

        foreach (var step in run.Steps)
        {
            if (step is { Origin: RunStepOrigin.LandLoop, Kind: RunStepKind.Edit })
            {
                highest = Math.Max(highest, step.Round ?? 0);
            }
            else if (step is { Origin: RunStepOrigin.LandLoop, Kind: RunStepKind.Approve })
            {
                paused = step.Round ?? 0;
            }
        }

        return highest - paused;
    }

    /// <summary>
    /// Whether the person at the last Land-loop pause chose Accept, and no Resolve has run since.
    /// </summary>
    /// <remarks>
    /// A Continue at the pause inserts a Resolve, and from then on the run tries the base merge
    /// again rather than landing unchecked.
    /// </remarks>
    public static bool LastPauseAccepted(Run run)
    {
        var pause = -1;

        for (var position = run.Steps.Count - 1; position >= 0; position--)
        {
            if (run.Steps[position] is { Origin: RunStepOrigin.LandLoop, Kind: RunStepKind.Approve })
            {
                pause = position;

                break;
            }
        }

        if (pause < 0 || !run.Steps[pause].AcceptedOpenFindings)
        {
            return false;
        }

        return !run.Steps
            .Skip(pause + 1)
            .Any(step => step is { Origin: RunStepOrigin.LandLoop, Kind: RunStepKind.Edit });
    }
}
