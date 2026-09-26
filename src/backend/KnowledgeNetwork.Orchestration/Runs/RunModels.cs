namespace KnowledgeNetwork.Orchestration.Runs;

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
/// rather than leaving it to be inferred. A person's step is the gate: the run waits there until
/// an answer arrives, and the machine never answers its own gate.
/// </remarks>
public enum RunPerformer
{
    Tool,
    Agent,
    Person,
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

    /// <summary>
    /// Ran and found the change broken, and the run went on: a Fix and another try follow it.
    /// </summary>
    /// <remarks>
    /// Only a Check that said FAIL with the Check loop's bound not yet used up ends this way
    /// (ADR-008 §3). It is done, in that the run moves past it and it never makes the run failed or
    /// stops landing; it is not succeeded, because what it found was a broken build or failing
    /// tests, and a board that drew it green would say otherwise.
    /// </remarks>
    Retried,

    /// <summary>
    /// A person ended this step on purpose, before it finished: a decision, not a fault.
    /// </summary>
    /// <remarks>
    /// Only a person pressing Cancel ends a step this way (#54). A step the tool's own restart
    /// interrupted stays <see cref="Failed"/>, because a shutdown is not a decision about a run.
    /// </remarks>
    Cancelled,
}

public static class RunStepStates
{
    /// <summary>Whether the run has moved past a step in this state: it succeeded, or went round.</summary>
    public static bool IsDone(this RunStepState state) =>
        state is RunStepState.Succeeded or RunStepState.Retried;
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

    /// <summary>A person cancelled the run: an ending, not a fault.</summary>
    Cancelled,
}

/// <summary>
/// The three answers a person may give at a pause (a Decide step), as the run's review loop waits
/// on them. Carried beside the words so the coordinator knows which it got rather than having to
/// read the words back.
/// </summary>
/// <remarks>
/// An ordinary approve step is answered with just words; only a Decide step picks one of these.
/// </remarks>
public enum DecideAnswer
{
    /// <summary>Carry on: the loop inserts a Fix and a Review after the pause, and the bound restarts.</summary>
    Continue,

    /// <summary>End the loop as it is: the run moves on to Check, open findings noted on the pull request.</summary>
    Accept,

    /// <summary>Cancel the run, as pressing Cancel on it would.</summary>
    Stop,
}

/// <summary>
/// The run board's five fixed columns. A step's stage says only where a run carrying it is drawn —
/// never what runs next, which the engine still decides by <see cref="RunStepKind"/> alone.
/// </summary>
/// <remarks>
/// Decided 2026-09-16, replacing one column per kind: a run with several review rounds was
/// otherwise bouncing between columns as each one ran. The order below is both the columns' order
/// and the order a run moves through them — <see cref="RunCoordinator"/> refuses a list whose
/// stages ever move backwards along it, so nothing may compare two stages except by this order.
/// </remarks>
public enum RunStage
{
    Plan,
    PlanReview,
    Implementation,
    Review,
    Land,
}

/// <summary>One step of one run.</summary>
public sealed record RunStep
{
    /// <summary>
    /// The label a person sees. Free text, and two steps in one run may share it; nothing in the
    /// engine decides by it — <see cref="Kind"/> is what decides.
    /// </summary>
    public required string Name { get; init; }

    public required RunStepKind Kind { get; init; }

    public required RunPerformer Performer { get; init; }

    /// <summary>
    /// Which of the run board's five columns this step is drawn under.
    /// </summary>
    /// <remarks>
    /// Deliberately not <c>required</c>, unlike the rest of this record: a run stored before stages
    /// existed has none of this in its JSON, and <see cref="SqliteRunStore"/> needs to tell "no
    /// stage was stored" apart from "stage Plan was stored", which is this property's zero value,
    /// before it fills the gap in — so it reads steps into a shape of its own where the field is
    /// nullable, and only builds a <see cref="RunStep"/> once every step has a real answer.
    /// </remarks>
    public RunStage Stage { get; init; }

    /// <summary>
    /// Which agent performs this step, when it is not the run's own. Null means the run's default,
    /// <see cref="Run.Agent"/>.
    /// </summary>
    /// <remarks>
    /// Optional for the same reason <see cref="Stage"/> is: a step stored before an agent could be
    /// chosen for it has no such field in its JSON, and null must keep meaning "the run's default"
    /// rather than being filled in with a guess. Decided by
    /// <c>ADR-006-agent-identity-is-per-step.md</c>.
    /// </remarks>
    public string? Agent { get; init; }

    /// <summary>
    /// Which model this step's agent runs with, when it is not the configured one. Null means the
    /// configured model.
    /// </summary>
    public string? Model { get; init; }

    /// <summary>
    /// The most Fix steps the review loop may insert after this Review. Null means a REVISE here
    /// starts no loop, which is so for every other kind and for every run stored before the loop.
    /// </summary>
    /// <remarks>Decided by <c>ADR-008-loops-live-inside-a-stage.md</c>, §3 and §7.</remarks>
    public int? MaxFixes { get; init; }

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

    /// <summary>
    /// On a Decide step a person answered with "Accept as it is": true means the loop ended here
    /// with the review's Must fix findings still open, which the pull request shows under
    /// "Accepted with open findings". False for every other step, and for a Decide step the person
    /// continued from or stopped.
    /// </summary>
    public bool AcceptedOpenFindings { get; init; }

    /// <summary>The agent's own id for this conversation, when an agent performed this step.</summary>
    public string? SessionId { get; init; }

    /// <summary>
    /// What the agent actually ran with — its program and version, its model and its effort — once
    /// an agent has performed this step. Null for a tool step, a step not yet run, and every step
    /// stored before this was recorded.
    /// </summary>
    /// <remarks>
    /// Kept apart from <see cref="Agent"/> and <see cref="Model"/>, which say what the step
    /// <em>asked</em> for and may be null to mean a default. This says what it <em>got</em>, which
    /// is what a person comparing two runs needs to see.
    /// </remarks>
    public StepRanWith? RanWith { get; init; }

    /// <summary>Whole seconds this step took, once it has finished.</summary>
    public double? DurationSeconds =>
        StartedAt is { } started && FinishedAt is { } finished
            ? Math.Round((finished - started).TotalSeconds, 1)
            : null;
}

/// <summary>What an agent step actually ran with, recorded when the step ends.</summary>
public sealed record StepRanWith
{
    /// <summary>
    /// The agent program and its version, as <c>claude-code 2.1.269</c> — the same words the step
    /// commit's <c>Agent</c> trailer carries.
    /// </summary>
    public required string Program { get; init; }

    /// <summary>
    /// The model that ran. Claude Code announces its own and that announcement is what is kept;
    /// opencode announces nothing, so for it this is the model it was launched with — the step's
    /// own choice, or the configured default when the step named none. Null when there was neither
    /// an announcement nor a named model.
    /// </summary>
    public string? Model { get; init; }

    /// <summary>
    /// How hard the model was told to work, as <c>xhigh</c>. Null when neither agent was given one:
    /// Claude Code takes <c>--effort</c>, opencode takes <c>--variant</c>, and the latter is empty
    /// unless <c>Opencode:Variant</c> is set.
    /// </summary>
    public string? Effort { get; init; }
}

/// <summary>One step of a workflow, before any run has copied it.</summary>
public sealed record WorkflowStep
{
    public required RunStepKind Kind { get; init; }

    public required string Name { get; init; }

    public required RunPerformer Performer { get; init; }

    /// <summary>
    /// The stage this step is placed under, when someone has moved it away from its kind's default
    /// — that editing is a later card's business, not this one's. Null means "work out the default
    /// for where this step sits", via <see cref="Workflow.DefaultStages"/>.
    /// </summary>
    public RunStage? Stage { get; init; }

    /// <summary>
    /// The agent that performs this step, when it is not the run's own. Null means the run's
    /// default; a different vendor may review or run a later stage.
    /// </summary>
    /// <remarks>Decided by <c>ADR-006-agent-identity-is-per-step.md</c>.</remarks>
    public string? Agent { get; init; }

    /// <summary>The model this step's agent runs with, when it is not the configured one.</summary>
    public string? Model { get; init; }

    /// <summary>
    /// On a Review, the most Fix steps its loop may insert before the run fails. Null means a
    /// REVISE here starts no loop.
    /// </summary>
    /// <remarks>
    /// A bound rather than a number of rounds: the loop stops at the first clean review, so the
    /// bound is a ceiling, not a target (<c>ADR-008-loops-live-inside-a-stage.md</c>).
    /// </remarks>
    public int? MaxFixes { get; init; }
}

/// <summary>An ordered list of steps a run copies when it starts.</summary>
/// <remarks>
/// Decided by <c>ADR-004-steps-are-an-editable-list.md</c>: the steps are data, not calls. A run
/// keeps its own copy, so changing a workflow never rewrites a run already stored.
/// </remarks>
public sealed record Workflow
{
    public required string Name { get; init; }

    public required IReadOnlyList<WorkflowStep> Steps { get; init; }

    /// <summary>
    /// The built-in list: prepare, plan, edit, review, check, land, each named for its own kind —
    /// decided by the owner on 2026-09-15, so the word on screen is the word the engine dispatches
    /// on.
    /// </summary>
    /// <remarks>
    /// The Review is where the review loop starts, and Check stays after it so the build and tests
    /// judge the final code (<c>ADR-008-loops-live-inside-a-stage.md</c>).
    /// </remarks>
    public static Workflow Default { get; } = new()
    {
        Name = "Default",
        Steps =
        [
            Step(RunStepKind.Prepare),
            Step(RunStepKind.Plan),
            Step(RunStepKind.Edit),
            Step(RunStepKind.Review) with { MaxFixes = DefaultMaxFixes },
            Step(RunStepKind.Check),
            Step(RunStepKind.Land),
        ],
    };

    /// <summary>The owner's upper bound on a review loop's Fix steps (ADR-008).</summary>
    public const int DefaultMaxFixes = 5;

    /// <summary>
    /// Who performs a step of this kind: the tool for prepare and land, the agent for plan, edit,
    /// check and review, a person for approve. Every kind has one, which is what lets a run be
    /// drawn before it starts.
    /// </summary>
    public static RunPerformer PerformerOf(RunStepKind kind) => kind switch
    {
        RunStepKind.Prepare or RunStepKind.Land => RunPerformer.Tool,
        RunStepKind.Approve => RunPerformer.Person,
        RunStepKind.Plan or RunStepKind.Edit or RunStepKind.Check or RunStepKind.Review => RunPerformer.Agent,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "This step kind has no performer."),
    };

    /// <summary>This workflow's steps as a new run holds them, none of them started.</summary>
    public IReadOnlyList<RunStep> NewSteps() => NewSteps(Steps);

    public static IReadOnlyList<RunStep> NewSteps(IEnumerable<WorkflowStep> steps)
    {
        var list = steps.ToList();
        var stages = DefaultStages(list.Select(step => (step.Kind, step.Stage)));

        return list
            .Select((step, index) => new RunStep
            {
                Name = step.Name,
                Kind = step.Kind,
                Performer = step.Performer,
                Stage = stages[index],

                // Blank means "not set" rather than a name to look up, and trimming here keeps the
                // name the run stores identical to the one StartAsync validated against the registry.
                Agent = string.IsNullOrWhiteSpace(step.Agent) ? null : step.Agent.Trim(),
                Model = string.IsNullOrWhiteSpace(step.Model) ? null : step.Model.Trim(),
                MaxFixes = step.MaxFixes,
            })
            .ToList();
    }

    /// <summary>
    /// Every step's stage on the run board, resolved left to right along a list.
    /// </summary>
    /// <remarks>
    /// An explicitly given stage is kept exactly as given. Everything else takes its kind's own
    /// stage — Prepare and Plan sit in Plan; Approve and a Review with no Edit before it in the
    /// list sit in PlanReview, and a Review with one sits in Review; Edit and Check sit in
    /// Implementation; Land sits in Land — or the stage of the step before it, whichever is later,
    /// so a fix-up edit and check that follow a review stay in Review rather than sending the run
    /// back to Implementation.
    /// <para>
    /// Shared rather than private to either caller: <see cref="RunCoordinator"/> resolves a list's
    /// stages before any run exists, to refuse one that would move backwards or not end in Land,
    /// and <see cref="SqliteRunStore"/> resolves the same rule to fill in stages for a run stored
    /// before this card, whose JSON has none.
    /// </para>
    /// </remarks>
    public static IReadOnlyList<RunStage> DefaultStages(IEnumerable<(RunStepKind Kind, RunStage? Given)> steps)
    {
        var resolved = new List<RunStage>();
        RunStage? previous = null;
        var sawEdit = false;

        foreach (var (kind, given) in steps)
        {
            var own = KindStage(kind, sawEdit);
            var stage = given ?? Later(own, previous);

            resolved.Add(stage);
            previous = stage;

            if (kind == RunStepKind.Edit)
            {
                sawEdit = true;
            }
        }

        return resolved;
    }

    private static RunStage Later(RunStage stage, RunStage? previous) =>
        previous is { } value && value > stage ? value : stage;

    private static RunStage KindStage(RunStepKind kind, bool sawEditBefore) => kind switch
    {
        RunStepKind.Prepare or RunStepKind.Plan => RunStage.Plan,
        RunStepKind.Approve => RunStage.PlanReview,
        RunStepKind.Review => sawEditBefore ? RunStage.Review : RunStage.PlanReview,
        RunStepKind.Edit or RunStepKind.Check => RunStage.Implementation,
        RunStepKind.Land => RunStage.Land,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "This step kind has no stage."),
    };

    private static WorkflowStep Step(RunStepKind kind) =>
        new() { Kind = kind, Name = kind.ToString(), Performer = PerformerOf(kind) };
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

    /// <summary>
    /// The run's default agent, <c>claude</c> or <c>opencode</c>. A step that names its own agent
    /// overrides it; see <c>ADR-006-agent-identity-is-per-step.md</c>.
    /// </summary>
    /// <remarks>
    /// The default is Claude Code, which was this tool's only agent until opencode arrived. A run
    /// keeps its own choice, so a step that names none survives a restart and a workflow edit.
    /// </remarks>
    public string Agent { get; init; } = "claude";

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
    /// The step this run is sitting at: the first the run has not moved past. Null once it has
    /// moved past every step. This is the run board's column.
    /// </summary>
    public string? CurrentStep =>
        Steps.FirstOrDefault(step => !step.State.IsDone())?.Name;

    /// <summary>
    /// Where this run is sitting, as a zero-based position in <see cref="Steps"/>: the first step
    /// the run has not moved past. Null once it has moved past every step.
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
                if (!Steps[position].State.IsDone()) return position;
            }

            return null;
        }
    }

    public RunState State
    {
        get
        {
            // First, so a person's decision is never read as a fault by the rule below it.
            if (Steps.Any(step => step.State == RunStepState.Cancelled)) return RunState.Cancelled;
            if (Steps.Any(step => step.State == RunStepState.Failed)) return RunState.Failed;
            if (Steps.Any(step => step.State == RunStepState.Running)) return RunState.Working;
            if (Steps.All(step => step.State.IsDone())) return RunState.Finished;

            return RunState.Idle;
        }
    }

    public DateTimeOffset? FinishedAt =>
        State is RunState.Failed or RunState.Finished or RunState.Cancelled
            ? Steps.Where(step => step.FinishedAt is not null).Max(step => step.FinishedAt)
            : null;
}

/// <summary>What a caller must say to start a run. Plain fields, so this does not depend on the board.</summary>
public sealed record StartRunRequest
{
    public required string Repository { get; init; }

    /// <summary>
    /// The agent that performs every agent step but a Review: Plan, Edit, every Fix and Check.
    /// Empty means Claude Code.
    /// </summary>
    public string? Agent { get; init; }

    /// <summary>The model <see cref="Agent"/> runs with. Empty means that agent's default.</summary>
    public string? Model { get; init; }

    /// <summary>
    /// The agent that performs every Review step. Empty means the other agent when it is available,
    /// and <see cref="Agent"/> when it is not (#163).
    /// </summary>
    public string? Reviewer { get; init; }

    /// <summary>The model <see cref="Reviewer"/> runs with. Empty means that agent's default.</summary>
    public string? ReviewerModel { get; init; }

    public int? CardNumber { get; init; }

    public string CardTitle { get; init; } = "";

    public string? CardUrl { get; init; }

    public string? ItemId { get; init; }
}
