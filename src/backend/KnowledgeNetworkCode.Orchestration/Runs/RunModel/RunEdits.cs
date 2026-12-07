namespace KnowledgeNetworkCode.Orchestration.Runs.RunModel;

/// <summary>Small edits to a run's steps, so callers do not rebuild the list by hand each time.</summary>
/// <remarks>
/// Every edit addresses a step by its <b>position</b> — a zero-based index into
/// <see cref="Run.Steps"/> — and never by its name. A run's steps are a list a person edits
/// (<c>docs/ADR-004-steps-are-an-editable-list.md</c>), so two review rounds are two steps with
/// the same name, and only the position tells them apart. The position is for walking the run; its
/// record is filed by <see cref="RunStep.Id"/>.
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

    /// <summary>
    /// Marks a person's step as reached and waiting: the run has arrived, and will not move until
    /// somebody answers.
    /// </summary>
    /// <remarks>
    /// The state stays <see cref="RunStepState.Waiting"/> rather than becoming
    /// <see cref="RunStepState.Running"/>, because a run nobody is working on is not working: this
    /// is what leaves the run <see cref="RunState.Idle"/> while it waits. The moment it began
    /// waiting is recorded - so a person can see how long the run sat there, and so an answer can
    /// tell a step the run has reached from one it has only not got to yet. A step already waiting
    /// keeps the moment it first began, so the walk's later reach cannot move it.
    /// </remarks>
    public static Run Waiting(this Run run, int position, DateTimeOffset now) =>
        run.WithStep(position, step => step with { StartedAt = step.StartedAt ?? now });

    /// <summary>
    /// The sentence a cancelled step carries, on the board and as the body of its commit.
    /// </summary>
    public const string CancelledByAPerson = "Cancelled by a person before this step finished.";

    /// <summary>The sentence a step carries when a cancel reached it before it began.</summary>
    public const string CancelledBeforeItStarted = "Cancelled by a person before this step started.";

    /// <summary>Marks a step as ended by a person on purpose: a decision, not a fault.</summary>
    public static Run Cancelled(this Run run, int position, string detail, DateTimeOffset now) =>
        run.WithStep(position, step => step with
        {
            State = RunStepState.Cancelled,
            FinishedAt = now,
            Detail = detail,
        });

    /// <summary>
    /// The step as it read before it ended: running, with no finish, sentence, commit, verdict, flag,
    /// Nit cutoff or findings. The run's record file is rebuilt from this while the step's partner
    /// reads it, so the partner's ending is not on the page (ADR-013 §5).
    /// </summary>
    public static Run Unended(this Run run, int position) =>
        run.WithStep(position, step => step with
        {
            State = RunStepState.Running,
            FinishedAt = null,
            Detail = null,
            Commit = null,
            RanWith = null,
            ReviewVerdict = null,
            Flag = null,
            EndedAtNitCutoff = false,
            Findings = null,
            FilesCommittedApart = Array.Empty<string>(),
        });

    /// <summary>
    /// Puts new steps directly after a step, each placed in the stage given.
    /// </summary>
    /// <remarks>
    /// The one way the tool changes a run's list, and only for a loop adding its steps
    /// (<c>ADR-008-loops-live-inside-a-stage.md</c> §2); <see cref="Applying"/> is its one caller for
    /// loops. Nothing before the new steps moves, and every finished step keeps the identity its
    /// commit and file are addressed by, so an insert never changes which file belongs to which
    /// step. The stage is set rather than left to a default, because a default follows the kind, and
    /// a Fix is an Edit that belongs to the stage its loop runs in.
    /// <para>
    /// Each new step is given the run's next identity here, so call this only inside the store's
    /// write on the run as stored (<c>Update</c> or <c>Move</c>): a number taken from an earlier copy
    /// could already be spent.
    /// </para>
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">The run has no step at that position.</exception>
    public static Run InsertingAfter(this Run run, int position, RunStage stage, IEnumerable<RunStep> steps)
    {
        Within(run, position);

        var next = run.NextStepId;
        var added = new List<RunStep>();

        foreach (var step in steps)
        {
            added.Add(step with { Id = next, Stage = stage });

            next++;
        }

        return run with
        {
            Steps =
            [
                .. run.Steps.Take(position + 1),
                .. added,
                .. run.Steps.Skip(position + 1),
            ],
            NextStepId = next,
        };
    }

    /// <summary>
    /// Applies what a loop decided, in the order an answer needs: the answer is recorded on the
    /// decision, the decision's own waiting steps are dropped, and the new steps are inserted.
    /// </summary>
    /// <remarks>
    /// A change decided on a list that has since changed is refused rather than applied, because its
    /// position would point at another step. Nothing changes the list between a decision and its
    /// write today; this makes that a rule the code enforces for the writes #194 joins. It throws as
    /// the store's <c>Update</c> does for its own rules, and a throw inside <c>Update</c> rolls the
    /// write back.
    /// <para>
    /// A new decision is inserted unreached. A caller that knows the run stands at it marks it
    /// reached when it writes the change: the judge's pause writer does, so a person can answer a
    /// judge's pause while the pull request is still catching up. A decision a loop adds keeps the
    /// walk's own reach, which is after that update (#194).
    /// </para>
    /// </remarks>
    /// <exception cref="InvalidOperationException">The run is not the list the change was decided on.</exception>
    public static Run Applying(this Run run, LoopChange change)
    {
        if (run.Steps.Count != change.StepCountWhenDecided)
        {
            throw new InvalidOperationException(
                $"The change was decided on a run of {change.StepCountWhenDecided} steps, and this one has {run.Steps.Count}.");
        }

        Within(run, change.InsertAfterPosition);

        if (run.Steps[change.InsertAfterPosition].Kind != change.KindAtInsertPosition)
        {
            throw new InvalidOperationException(
                $"The change was decided on a {change.KindAtInsertPosition} at position {change.InsertAfterPosition}, "
                + $"and this run has a {run.Steps[change.InsertAfterPosition].Kind} there.");
        }

        var applied = run;

        if (change.Answer is { } answer)
        {
            applied = applied.WithStep(change.InsertAfterPosition, step => step with
            {
                Decision = answer,
                EndedLoop = change.EndedLoop ?? step.EndedLoop,
                ForACheck = change.ForACheck ?? step.ForACheck,
                ForTheLandReview = change.ForTheLandReview ?? step.ForTheLandReview,
            });
        }

        if (change.DropsTheLoopsWaitingSteps)
        {
            applied = applied.RemovingLoopStepsAfter(change.InsertAfterPosition, change.EndedLoop);
        }

        applied = applied.InsertingAfter(change.InsertAfterPosition, change.Stage, change.Added);

        return applied;
    }

    /// <summary>
    /// Only steps the decision's own loop inserted are dropped: from directly after the decision,
    /// steps whose <see cref="RunStep.Origin"/> equals the decision's are dropped and the first
    /// that does not is kept, along with everything after it. So a workflow step after the
    /// decision — a Review the workflow wrote — is kept. The step at
    /// <paramref name="position"/> must be the decision itself: a workflow step there is no
    /// decision, and nothing is dropped, or every workflow step after it would be. A dropped step
    /// is kept in <see cref="Run.DroppedSteps"/>.
    /// </summary>
    public static Run RemovingLoopStepsAfter(this Run run, int position, RunStepOrigin? endedLoop = null)
    {
        Within(run, position);

        var pause = run.Steps[position];
        var loop = endedLoop ?? pause.Origin;

        if (loop == RunStepOrigin.Workflow)
        {
            return run;
        }

        var kept = new List<RunStep>(run.Steps.Count);
        var dropped = new List<RunStep>();

        foreach (var (step, index) in run.Steps.Select((step, index) => (step, index)))
        {
            if (index <= position)
            {
                kept.Add(step);

                continue;
            }

            if (step.Origin == loop)
            {
                dropped.Add(step);

                continue;
            }

            kept.AddRange(run.Steps.Skip(index));

            break;
        }

        return run with { Steps = kept, DroppedSteps = [.. run.DroppedSteps, .. dropped] };
    }

    /// <summary>
    /// Records the commit a step ended on, the agent's session id, what the agent ran with, what
    /// a Check said and the findings it pressed, without disturbing anything else about the step.
    /// </summary>
    /// <remarks>
    /// Null means "nothing new to say" rather than "clear this": the fields start null and are only
    /// ever set once a step actually has a value to report, so a missing value here never blanks out
    /// one already stored.
    /// </remarks>
    public static Run Recording(
        this Run run,
        int position,
        string? commit,
        string? sessionId,
        StepRanWith? ranWith = null,
        CheckVerdict? checkVerdict = null,
        IReadOnlyList<string>? filesCommittedApart = null,
        ReviewVerdict? verdict = null,
        StepFindings? findings = null,
        Flag? flag = null,
        bool? endedAtNitCutoff = null) =>
        run.WithStep(position, step => step with
        {
            Commit = commit ?? step.Commit,
            SessionId = sessionId ?? step.SessionId,
            RanWith = ranWith ?? step.RanWith,
            CheckVerdict = checkVerdict ?? step.CheckVerdict,
            FilesCommittedApart = filesCommittedApart ?? step.FilesCommittedApart,
            ReviewVerdict = verdict ?? step.ReviewVerdict,
            Flag = flag ?? step.Flag,
            EndedAtNitCutoff = endedAtNitCutoff ?? step.EndedAtNitCutoff,
            Findings = findings is null ? step.Findings : NumberedFindings(run, position, step, findings),
        });

    /// <summary>
    /// Gives every new finding its lasting ID from the run as stored, in press order, and keeps the
    /// ID a Check's repeated failure or a Review's raise-again already has.
    /// </summary>
    internal static StepFindings NumberedFindings(Run run, int position, RunStep step, StepFindings findings)
    {
        var next = FindingsLedger.NextNumber(run);
        var reports = new List<FindingReport>(findings.Reports.Count);

        foreach (var report in findings.Reports)
        {
            if (report.Id is { } id)
            {
                reports.Add(report with { Id = id, RaisedAgain = true });

                continue;
            }

            if (report.Failure is { } failure && EarlierCheckId(run, position, failure) is { } earlier)
            {
                reports.Add(report with { Id = earlier, RaisedAgain = true });

                continue;
            }

            var prefix = step.Kind == RunStepKind.Check ? "C" : "R";

            reports.Add(report with
            {
                Id = $"{prefix}{step.Round ?? 0}-{next}",
                RaisedAgain = false,
            });

            next++;
        }

        return findings with { Reports = reports };
    }

    private static string? EarlierCheckId(Run run, int position, string failure)
    {
        foreach (var step in run.Steps.Take(position).Concat(run.DroppedSteps))
        {
            foreach (var report in step.Findings?.Reports ?? [])
            {
                if (report.Failure is { } held
                    && step.Kind == RunStepKind.Check
                    && string.Equals(held.Trim(), failure.Trim(), StringComparison.Ordinal)
                    && report.Id is { } id)
                {
                    return id;
                }
            }
        }

        return null;
    }

    private static void Within(Run run, int position)
    {
        if (position < 0 || position >= run.Steps.Count)
        {
            throw new ArgumentOutOfRangeException(
                nameof(position), position, $"The run has {run.Steps.Count} steps, numbered from 0.");
        }
    }
}
