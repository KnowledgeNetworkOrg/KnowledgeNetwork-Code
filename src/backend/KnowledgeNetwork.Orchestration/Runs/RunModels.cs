namespace KnowledgeNetwork.Orchestration.Runs;

/// <summary>
/// The five steps every run has, in order.
/// </summary>
/// <remarks>
/// Fixed by the addendum to <c>ADR-001-step-commits.md</c>, and being fixed is the point: a run
/// can only be drawn <em>before</em> it happens if its steps are known before it starts. This is
/// a vocabulary, not a workflow definition — nothing configures it and no file declares it.
/// </remarks>
public enum RunStepName
{
    Prepare,
    Understand,
    Change,
    Check,
    Land,
}

/// <summary>The fixed kind of a step — what it is, as opposed to what a person calls it.</summary>
/// <remarks>
/// Decided 2026-09-14 by <c>ADR-004-steps-are-an-editable-list.md</c>: this is the fixed
/// vocabulary the engine dispatches on, while <see cref="RunStep.Name"/> stays the label a person
/// sees and can edit. A step's kind never changes; its name can.
/// </remarks>
public enum RunStepKind
{
    Prepare,
    Plan,
    Edit,
    Check,
    Review,
    Approve,
    Land,
}

/// <summary>Who performs a step. The trust boundary, made visible.</summary>
/// <remarks>
/// The tool's steps are deterministic git and GitHub calls. The agent's steps edit files and
/// nothing else. That split is why a run nobody watched can still be trusted, so a run states it
/// rather than leaving it to be inferred.
/// </remarks>
public enum RunPerformer
{
    Tool,
    Agent,
}

/// <summary>How far one step has got.</summary>
public enum RunStepState
{
    /// <summary>Not started. Drawn anyway — a step nobody has reached yet is information.</summary>
    Waiting,

    Running,
    Succeeded,
    Failed,

    /// <summary>Will never run, because something before it failed.</summary>
    Skipped,
}

/// <summary>What a whole run amounts to right now, derived from its steps.</summary>
public enum RunState
{
    /// <summary>A step is happening.</summary>
    Working,

    /// <summary>Nothing is happening and nothing has failed: the next step has no one to run it yet.</summary>
    Idle,

    Failed,
    Finished,
}

/// <summary>One step of one run.</summary>
public sealed record RunStep
{
    public required RunStepName Name { get; init; }

    public required RunStepKind Kind { get; init; }

    public required RunPerformer Performer { get; init; }

    public RunStepState State { get; init; } = RunStepState.Waiting;

    public DateTimeOffset? StartedAt { get; init; }

    public DateTimeOffset? FinishedAt { get; init; }

    /// <summary>
    /// One sentence a person can read without opening anything: what this step did, or why it
    /// could not. Never a stack trace and never raw command output.
    /// </summary>
    public string? Detail { get; init; }

    /// <summary>The commit this step ended on, once it has written one.</summary>
    public string? Commit { get; init; }

    /// <summary>The agent's own id for this conversation, when an agent performed this step.</summary>
    public string? SessionId { get; init; }

    /// <summary>Whole seconds this step took, once it has finished.</summary>
    public double? DurationSeconds =>
        StartedAt is { } started && FinishedAt is { } finished
            ? Math.Round((finished - started).TotalSeconds, 1)
            : null;
}

/// <summary>The five steps, in order, none of them started.</summary>
public static class RunSteps
{
    public static IReadOnlyList<RunStep> Initial() =>
    [
        new() { Name = RunStepName.Prepare, Kind = RunStepKind.Prepare, Performer = RunPerformer.Tool },
        new() { Name = RunStepName.Understand, Kind = RunStepKind.Plan, Performer = RunPerformer.Agent },
        new() { Name = RunStepName.Change, Kind = RunStepKind.Edit, Performer = RunPerformer.Agent },
        new() { Name = RunStepName.Check, Kind = RunStepKind.Check, Performer = RunPerformer.Agent },
        new() { Name = RunStepName.Land, Kind = RunStepKind.Land, Performer = RunPerformer.Tool },
    ];
}

/// <summary>
/// One attempt at one card.
/// </summary>
/// <remarks>
/// <b>This is execution history, and emphatically not task state.</b> GitHub owns what needs
/// doing and whether it is done. A run only knows what happened while an agent was pointed at a
/// card, which is meaningless anywhere but this machine.
/// <para>
/// Held in a SQLite file, so stopping and starting the tool keeps every run. That was not always
/// true: guessing a database schema before watching real runs was the pre-design this project
/// moved away from, and losing run history on restart was an accepted cost while runs were still
/// being built. <c>docs/ADR-002-remembering-runs.md</c> decided that cost was no longer worth
/// paying.
/// </para>
/// </remarks>
public sealed record Run
{
    /// <summary>Eight hex characters, unique to this run. It is what a run is addressed by.</summary>
    public required string Id { get; init; }

    /// <summary>The repository as <c>owner/name</c>.</summary>
    public required string Repository { get; init; }

    /// <summary>The issue number this run is doing, when the card has one behind it.</summary>
    public int? CardNumber { get; init; }

    public required string CardTitle { get; init; }

    public string? CardUrl { get; init; }

    /// <summary>The project item's node id, kept so the card can be moved when the run lands.</summary>
    public string? ItemId { get; init; }

    public required DateTimeOffset StartedAt { get; init; }

    public required IReadOnlyList<RunStep> Steps { get; init; }

    /// <summary>The branch this run works on. Known once <c>prepare</c> has succeeded.</summary>
    public string? Branch { get; init; }

    /// <summary>Where the working copy is on disk, for anyone who wants to look inside it.</summary>
    public string? Directory { get; init; }

    /// <summary>
    /// The branch this run was cut from, which is the branch a pull request asks to merge into.
    /// </summary>
    public string? BaseBranch { get; init; }

    /// <summary>The commit the branch was cut from, so what the run changed stays computable.</summary>
    public string? BaseCommit { get; init; }

    /// <summary>The pull request this run opened, once landing has opened one.</summary>
    /// <remarks>
    /// Empty is an ordinary answer rather than a missing one. A run that correctly produced no
    /// changes finishes without a pull request, and its landing step says so in words.
    /// </remarks>
    public int? PullRequestNumber { get; init; }

    public string? PullRequestUrl { get; init; }

    /// <summary>
    /// The step this run is sitting at: the first that has not succeeded. Null once every step
    /// has. This is the run board's column.
    /// </summary>
    public RunStepName? CurrentStep =>
        Steps.FirstOrDefault(step => step.State != RunStepState.Succeeded)?.Name;

    /// <summary>
    /// Where this run is sitting, as a zero-based position in <see cref="Steps"/>: the first step
    /// that has not succeeded. Null once every step has.
    /// </summary>
    /// <remarks>
    /// The position, not the name, is what identifies a step, because two steps in one run can
    /// share a name. <see cref="CurrentStep"/> stays for the browser, which still reads names.
    /// </remarks>
    public int? CurrentPosition
    {
        get
        {
            for (var position = 0; position < Steps.Count; position++)
            {
                if (Steps[position].State != RunStepState.Succeeded) return position;
            }

            return null;
        }
    }

    public RunState State
    {
        get
        {
            if (Steps.Any(step => step.State == RunStepState.Failed)) return RunState.Failed;
            if (Steps.Any(step => step.State == RunStepState.Running)) return RunState.Working;
            if (Steps.All(step => step.State == RunStepState.Succeeded)) return RunState.Finished;

            return RunState.Idle;
        }
    }

    public DateTimeOffset? FinishedAt =>
        State is RunState.Failed or RunState.Finished
            ? Steps.Where(step => step.FinishedAt is not null).Max(step => step.FinishedAt)
            : null;
}

/// <summary>What a caller must say to start a run. Plain fields, so this does not depend on the board.</summary>
public sealed record StartRunRequest
{
    public required string Repository { get; init; }

    public int? CardNumber { get; init; }

    public string CardTitle { get; init; } = "";

    public string? CardUrl { get; init; }

    public string? ItemId { get; init; }
}
