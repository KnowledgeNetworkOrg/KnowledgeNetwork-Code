namespace KnowledgeNetwork.Orchestration.Runs;

/// <summary>Small edits to a run's steps, so callers do not rebuild the list by hand each time.</summary>
/// <remarks>
/// Every edit addresses a step by its <b>position</b> — a zero-based index into
/// <see cref="Run.Steps"/> — and never by its name. A run's steps are a list a person edits
/// (<c>docs/ADR-004-steps-are-an-editable-list.md</c>), so two review rounds are two steps with
/// the same name, and only the position tells them apart.
/// </remarks>
public static class RunEdits
{
    /// <exception cref="ArgumentOutOfRangeException">The run has no step at that position.</exception>
    public static Run WithStep(this Run run, int position, Func<RunStep, RunStep> change)
    {
        Within(run, position);

        return run with
        {
            Steps = [.. run.Steps.Select((step, index) => index == position ? change(step) : step)],
        };
    }

    public static Run Starting(this Run run, int position) =>
        run.WithStep(position, step => step with
        {
            State = RunStepState.Running,
            StartedAt = DateTimeOffset.UtcNow,
        });

    public static Run Succeeded(this Run run, int position, string detail) =>
        run.WithStep(position, step => step with
        {
            State = RunStepState.Succeeded,
            FinishedAt = DateTimeOffset.UtcNow,
            Detail = detail,
        });

    /// <summary>Marks a Check that said FAIL as gone round: a Fix and another Check follow it.</summary>
    public static Run Retried(this Run run, int position, string detail) =>
        run.WithStep(position, step => step with
        {
            State = RunStepState.Retried,
            FinishedAt = DateTimeOffset.UtcNow,
            Detail = detail,
        });

    /// <summary>
    /// Marks a person's step as reached and waiting: the run has arrived, and will not move until
    /// somebody answers.
    /// </summary>
    /// <remarks>
    /// The state stays <see cref="RunStepState.Waiting"/> rather than becoming
    /// <see cref="RunStepState.Running"/>, because a run nobody is working on is not working: this
    /// is what leaves the run <see cref="RunState.Idle"/> while it waits. The moment it began
    /// waiting is recorded — so a person can see how long the run sat there, and so an answer can
    /// tell a step the run has reached from one it has only not got to yet.
    /// </remarks>
    public static Run Waiting(this Run run, int position) =>
        run.WithStep(position, step => step with { StartedAt = DateTimeOffset.UtcNow });

    public static Run Failed(this Run run, int position, string detail) =>
        run.WithStep(position, step => step with
        {
            State = RunStepState.Failed,
            FinishedAt = DateTimeOffset.UtcNow,
            Detail = detail,
        });

    /// <summary>
    /// The sentence a cancelled step carries, on the board and as the body of its commit.
    /// </summary>
    public const string CancelledByAPerson = "Cancelled by a person before this step finished.";

    /// <summary>The sentence a step carries when a cancel reached it before it began.</summary>
    public const string CancelledBeforeItStarted = "Cancelled by a person before this step started.";

    /// <summary>Marks a step as ended by a person on purpose: a decision, not a fault.</summary>
    public static Run Cancelled(this Run run, int position, string detail) =>
        run.WithStep(position, step => step with
        {
            State = RunStepState.Cancelled,
            FinishedAt = DateTimeOffset.UtcNow,
            Detail = detail,
        });

    /// <summary>
    /// Marks everything after a step as never going to happen.
    /// </summary>
    /// <remarks>
    /// A run that failed or was cancelled at step two should not leave three steps looking like
    /// they are still coming. "Skipped" and "waiting" look different on the board on purpose.
    /// </remarks>
    public static Run SkipAfter(this Run run, int position)
    {
        Within(run, position);

        return run with
        {
            Steps =
            [
                .. run.Steps.Select((step, index) =>
                    index > position && step.State == RunStepState.Waiting
                        ? step with { State = RunStepState.Skipped }
                        : step),
            ],
        };
    }

    /// <summary>
    /// Puts new steps directly after a step, each placed in the stage given.
    /// </summary>
    /// <remarks>
    /// The one way the tool changes a run's list, and only for a loop going round again
    /// (<c>ADR-008-loops-live-inside-a-stage.md</c> §2). Nothing before the new steps moves, so
    /// every finished step keeps the position its commit and file are addressed by. The stage is
    /// set rather than left to a default, because a default follows the kind, and a Fix is an Edit
    /// that belongs to the stage its loop runs in.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">The run has no step at that position.</exception>
    public static Run InsertingAfter(this Run run, int position, RunStage stage, IEnumerable<RunStep> steps)
    {
        Within(run, position);

        return run with
        {
            Steps =
            [
                .. run.Steps.Take(position + 1),
                .. steps.Select(step => step with { Stage = stage }),
                .. run.Steps.Skip(position + 1),
            ],
        };
    }

    public static Run Noting(this Run run, int position, string detail) =>
        run.WithStep(position, step => step with { Detail = detail });

    /// <summary>
    /// Drops the loop steps that sit directly after a Decide pause: the Review (and any Fix) the loop
    /// had queued to follow the step that raised the pause but that never ran. A pause answered with
    /// "Accept as it is" ends the loop, so those steps are never going to run, and taking them out
    /// leaves the run to carry on with whatever came after the loop — the Check, in the default list.
    /// </summary>
    /// <remarks>
    /// Nothing recorded points at a dropped step: it had not run, and the steps after it — Check and
    /// Land — had not run either, so their positions moving up is harmless. The loop only ever
    /// inserts Review and Fix steps inside the Review stage, so a Review, or an Edit in that stage,
    /// directly after the pause is the whole of what is queued; the first step of any other kind or
    /// stage ends it and is kept, along with everything after it.
    /// </remarks>
    public static Run RemovingLoopStepsAfter(this Run run, int position)
    {
        Within(run, position);

        var kept = new List<RunStep>(run.Steps.Count);

        foreach (var (step, index) in run.Steps.Select((step, index) => (step, index)))
        {
            if (index <= position)
            {
                kept.Add(step);

                continue;
            }

            if (IsLoopStep(step))
            {
                continue;
            }

            kept.AddRange(run.Steps.Skip(index));

            break;
        }

        return run with { Steps = kept };
    }

    /// <summary>Whether a step is one the review loop inserts: a Review, or a Fix (an Edit in the Review stage).</summary>
    private static bool IsLoopStep(RunStep step) =>
        step.Kind == RunStepKind.Review
        || (step.Kind == RunStepKind.Edit && step.Stage == RunStage.Review);

    /// <summary>
    /// Records the commit a step ended on, the agent's session id and what the agent ran with,
    /// without disturbing anything else about the step.
    /// </summary>
    /// <remarks>
    /// Null means "nothing new to say" rather than "clear this": all three fields start null and are
    /// only ever set once a step actually has a value to report, so a missing value here never
    /// blanks out one already stored.
    /// </remarks>
    public static Run Recording(
        this Run run, int position, string? commit, string? sessionId, StepRanWith? ranWith = null) =>
        run.WithStep(position, step => step with
        {
            Commit = commit ?? step.Commit,
            SessionId = sessionId ?? step.SessionId,
            RanWith = ranWith ?? step.RanWith,
        });

    private static void Within(Run run, int position)
    {
        if (position < 0 || position >= run.Steps.Count)
        {
            throw new ArgumentOutOfRangeException(
                nameof(position), position, $"The run has {run.Steps.Count} steps, numbered from 0.");
        }
    }
}
