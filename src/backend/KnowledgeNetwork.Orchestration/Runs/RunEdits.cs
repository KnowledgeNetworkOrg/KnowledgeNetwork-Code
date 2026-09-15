namespace KnowledgeNetwork.Orchestration.Runs;

/// <summary>Small edits to a run's steps, so callers do not rebuild the list by hand each time.</summary>
public static class RunEdits
{
    public static Run WithStep(this Run run, RunStepName name, Func<RunStep, RunStep> change) =>
        run with
        {
            Steps = [.. run.Steps.Select(step => step.Name == name ? change(step) : step)],
        };

    public static Run Starting(this Run run, RunStepName name) =>
        run.WithStep(name, step => step with
        {
            State = RunStepState.Running,
            StartedAt = DateTimeOffset.UtcNow,
        });

    public static Run Succeeded(this Run run, RunStepName name, string detail) =>
        run.WithStep(name, step => step with
        {
            State = RunStepState.Succeeded,
            FinishedAt = DateTimeOffset.UtcNow,
            Detail = detail,
        });

    public static Run Failed(this Run run, RunStepName name, string detail) =>
        run.WithStep(name, step => step with
        {
            State = RunStepState.Failed,
            FinishedAt = DateTimeOffset.UtcNow,
            Detail = detail,
        });

    /// <summary>
    /// Marks everything after a step as never going to happen.
    /// </summary>
    /// <remarks>
    /// A run that failed at step two should not leave three steps looking like they are still
    /// coming. "Skipped" and "waiting" look different on the board on purpose.
    /// </remarks>
    public static Run SkipAfter(this Run run, RunStepName name)
    {
        var reached = false;

        return run with
        {
            Steps =
            [
                .. run.Steps.Select(step =>
                {
                    if (step.Name == name)
                    {
                        reached = true;

                        return step;
                    }

                    return reached && step.State == RunStepState.Waiting
                        ? step with { State = RunStepState.Skipped }
                        : step;
                }),
            ],
        };
    }

    public static Run Noting(this Run run, RunStepName name, string detail) =>
        run.WithStep(name, step => step with { Detail = detail });

    /// <summary>
    /// Records the commit a step ended on and the agent's session id, without disturbing anything
    /// else about the step.
    /// </summary>
    /// <remarks>
    /// Null means "nothing new to say" rather than "clear this": both fields start null and are
    /// only ever set once a step actually has a value to report, so a missing value here never
    /// blanks out one already stored.
    /// </remarks>
    public static Run Recording(this Run run, RunStepName name, string? commit, string? sessionId) =>
        run.WithStep(name, step => step with
        {
            Commit = commit ?? step.Commit,
            SessionId = sessionId ?? step.SessionId,
        });
}
