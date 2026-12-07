using KnowledgeNetworkCode.Orchestration.Settings;

namespace KnowledgeNetworkCode.Orchestration.Runs.RunModel;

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

/// <summary>Where a step came from.</summary>
/// <remarks>
/// Decided 2026-09-28 by <c>ADR-009-step-moves-are-checked-and-recorded.md</c> §6 and its addendum:
/// a step copied from the workflow when the run started is <see cref="Workflow"/>, and one a loop
/// inserted — the Fix and Review of the review loop, the Resolve and Check of the Land loop, and a
/// Decide step — says which loop.
/// </remarks>
public enum RunStepOrigin
{
    /// <summary>Copied from the workflow when the run started. The default, and never null.</summary>
    Workflow,

    /// <summary>Inserted by the review loop: a Fix, a Review, in the review block a Check, or the Decide step.</summary>
    ReviewLoop,

    /// <summary>
    /// Inserted by the Land loop: a Resolve, the Check after it, a Fix answering that Check, a Review
    /// of the Land loop's change, a Fix answering that review, or the Decide step.
    /// </summary>
    LandLoop,

    /// <summary>
    /// The Decide step the tool inserts for locked files a step changed, asked in the run's one
    /// pause at a judge's moment (ADR-010, addendum of 2026-10-13; ADR-014 §5). Not a loop: it adds
    /// no rounds, and every loop's walk passes over it.
    /// </summary>
    LockedFiles,

    /// <summary>
    /// The Decide step the conflict judge's questions pause a run at (ADR-014 §5). Not a loop: every
    /// loop's walk passes over it, and it leaves no round in a review thread.
    /// </summary>
    ConflictJudge,

    /// <summary>
    /// The Decide step the tool inserts before a card written by someone outside the repository is
    /// run, until the person allows the version it holds. Not a loop: every loop's walk passes over
    /// it.
    /// </summary>
    OutsideCard,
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
/// <remarks>
/// A state changes only by a move <see cref="StepMoveTable"/> allows (<c>docs/STEP_MOVES_SPEC.md</c>
/// §1 and §2, ADR-009). A <see cref="Waiting"/> step of an ended run is drawn as skipped; nothing
/// stores that.
/// </remarks>
public enum RunStepState
{
    /// <summary>
    /// Not reached yet, or reached and waiting for a person's answer. Drawn anyway — a step nobody
    /// has reached yet is information.
    /// </summary>
    Waiting,

    /// <summary>A tool's or an agent's step is working.</summary>
    Running,

    /// <summary>The step did its job. The run moves past it.</summary>
    Succeeded,

    /// <summary>
    /// A Check said FAIL or BLOCKED and the run moved past it: a Fix and another Check follow, or,
    /// once its loop has no rounds left or it was BLOCKED, a Decide step. This step is not run
    /// again.
    /// </summary>
    /// <remarks>
    /// It is done, in that the run moves past it and it never makes the run failed or stops
    /// landing; it is not succeeded, because what it found was a broken build, failing tests, or a
    /// machine block, and a board that drew it green would say otherwise (ADR-008 §3).
    /// </remarks>
    FixRequested,

    /// <summary>The step went wrong, or something it needed did. The run has ended.</summary>
    Failed,

    /// <summary>
    /// The work was cut off from outside: the tool stopped while the step worked or before it began,
    /// or the account's allowance ran out. Nothing is known to be wrong with the work. The run has
    /// ended.
    /// </summary>
    Interrupted,

    /// <summary>
    /// A person ended this step on purpose, before it finished: a decision, not a fault. The run
    /// has ended.
    /// </summary>
    /// <remarks>
    /// Only a person ends a step this way, by Cancel on the board from a working run or a paused
    /// one. A step the tool's own stopping cut off is <see cref="Interrupted"/>, because a shutdown
    /// is not a decision about a run.
    /// </remarks>
    Cancelled,

    /// <summary>
    /// A person chose Pause run at this decision: the run rests, not ended, until a Resume puts the
    /// decision back to waiting.
    /// </summary>
    Paused,
}

/// <summary>What happened to a step: the one word a move is made with (<c>docs/STEP_MOVES_SPEC.md</c> §1).</summary>
/// <remarks>
/// Stored by name, like every other word (<c>RUN_STORE_DESIGN.md</c> §5). The event cannot be read
/// off the states before and after a move — <see cref="RunStepState.Waiting"/> to
/// <see cref="RunStepState.Succeeded"/> is an <see cref="Answer"/>, a
/// <see cref="ContinueWithFeedback"/> or a <see cref="ContinueWithoutResolution"/> — so the caller
/// names it.
/// </remarks>
public enum StepEvent
{
    /// <summary>A tool's or an agent's step begins.</summary>
    Start,

    /// <summary>The step did its job.</summary>
    Finish,

    /// <summary>
    /// A Check said FAIL or BLOCKED, and the run moved past it: a Fix and another Check follow, or
    /// a Decide step.
    /// </summary>
    RequestFix,

    /// <summary>The step went wrong, or something it needed did.</summary>
    Fail,

    /// <summary>The tool stopped: shut down, crashed, or the machine went off.</summary>
    Interrupt,

    /// <summary>The account's usage allowance ran out while an agent's step worked.</summary>
    RunOutOfAllowance,

    /// <summary>A person ended the run: Cancel on the board, from a working run or a paused one.</summary>
    Cancel,

    /// <summary>A person answered a gate.</summary>
    Answer,

    /// <summary>A person answered a decision with Continue with feedback.</summary>
    ContinueWithFeedback,

    /// <summary>A person answered a decision with Continue without resolution.</summary>
    ContinueWithoutResolution,

    /// <summary>A person chose Pause run at a decision.</summary>
    Pause,

    /// <summary>A person resumed a paused run: the decision goes back to waiting.</summary>
    Resume,

    /// <summary>A person retried an ended run (#74).</summary>
    Retry,
}

public static class RunStepStates
{
    /// <summary>
    /// Whether the run has moved past a step in this state: it succeeded, or a fix was requested.
    /// </summary>
    public static bool IsDone(this RunStepState state) =>
        state is RunStepState.Succeeded or RunStepState.FixRequested;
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

    /// <summary>
    /// The work was cut off from outside: the tool stopped, the agent went silent too long, or the
    /// allowance ran out. An ending, not a fault.
    /// </summary>
    Interrupted,

    /// <summary>
    /// A person paused the run at a decision. Not ended: a Resume brings the decision's three
    /// choices back.
    /// </summary>
    Paused,

    /// <summary>Waiting to start: the run is stored and its Prepare has not begun.</summary>
    Queued,
}

public static class RunStates
{
    /// <summary>
    /// Whether a run in this state has reached an ending, after which nothing moves it again:
    /// finished, failed, interrupted or cancelled (<c>STEP_MOVES_SPEC.md</c> §1). A paused run is
    /// not ended: a Resume moves it.
    /// </summary>
    public static bool IsEnded(this RunState state) =>
        state is RunState.Finished or RunState.Failed or RunState.Interrupted or RunState.Cancelled;
}

/// <summary>
/// The answers a person may give at a decision (a Decide step): a loop's three, or a locked-files
/// decision's Allow, Drop and Pause.
/// Carried beside the words so the coordinator knows which it got rather than having to read the
/// words back.
/// </summary>
/// <remarks>
/// An ordinary approve step is answered with just words; only a Decide step picks one of these.
/// </remarks>
public enum DecideAnswer
{
    /// <summary>
    /// Carry on: the loop inserts its next round after the decision — a Fix and a Review, a Fix and
    /// a Check, or a Resolve — and the bound restarts.
    /// </summary>
    ContinueWithFeedback,

    /// <summary>
    /// End the loop as it is: the run moves on, the review's open findings or the failing Check
    /// noted on the pull request.
    /// </summary>
    ContinueWithoutResolution,

    /// <summary>Rest the run: the loop stops, the draft pull request stays open, and nothing is cancelled.</summary>
    Pause,

    /// <summary>Keep a file's change to a locked file, recorded on its concern.</summary>
    Allow,

    /// <summary>
    /// Put a locked file back to the version the person last allowed, on the base as the run last
    /// merged it, recorded on its concern.
    /// </summary>
    Drop,
}

/// <summary>One held file's Allow or Drop, as a person sent it beside a decision's own choice.</summary>
public sealed record HeldFileAnswer
{
    public required string File { get; init; }

    public required DecideAnswer Answer { get; init; }
}

/// <summary>What one concern in a pause is, so the person can read them apart (ADR-014 §5).</summary>
public enum PauseConcernKind
{
    /// <summary>The loop's own reason for stopping.</summary>
    LoopReason,

    /// <summary>A reviewer's question, raised through the review loop.</summary>
    ReviewerQuestion,

    /// <summary>A question the conflict judge asked with <c>ask_person</c>.</summary>
    JudgeQuestion,

    /// <summary>A locked file the person must Allow or Drop.</summary>
    LockedFiles,

    /// <summary>A card written by someone outside the repository the person must Allow or Drop.</summary>
    OutsideCard,
}

/// <summary>One thing a pause asks the person about, with its own lasting id.</summary>
/// <remarks>
/// The id is the decision's <see cref="RunStep.Id"/> and the concern's number in it, as <c>12.2</c>.
/// A concern asked again keeps its id, so the pull request can name the ones still open.
/// </remarks>
public sealed record PauseConcern
{
    public required string Id { get; init; }

    public required PauseConcernKind Kind { get; init; }

    /// <summary>What the person reads.</summary>
    public required string Sentence { get; init; }

    /// <summary>What the judge saw, for a judge's question; null for every other kind.</summary>
    public string? Seen { get; init; }

    /// <summary>The criterion the judge gave, for a judge's question.</summary>
    public string? Reason { get; init; }

    /// <summary>The judge session that asked, for a judge's question.</summary>
    public int? Session { get; init; }

    /// <summary>The situation's place in its session, for a judge's question.</summary>
    public int? Place { get; init; }

    /// <summary>The locked file this concern holds, for a <see cref="PauseConcernKind.LockedFiles"/> one.</summary>
    public string? File { get; init; }

    /// <summary>The card's version this concern asks about, for an <see cref="PauseConcernKind.OutsideCard"/> one.</summary>
    public string? CardVersion { get; init; }

    /// <summary>The card's text this concern asks about, kept whole, for an <see cref="PauseConcernKind.OutsideCard"/> one.</summary>
    public string? CardText { get; init; }

    /// <summary>Whether an earlier Allow no longer applies to this file.</summary>
    public bool EarlierAllowNoLongerApplies { get; init; }

    /// <summary>This file's Allow or Drop once answered; null while it waits.</summary>
    public DecideAnswer? Answer { get; init; }

    /// <summary>What the judge found the answer left unanswered, on a question asked again; null otherwise.</summary>
    public string? Missing { get; init; }
}

/// <summary>A question one judge session asked, as the walk gathers it into a pause.</summary>
public sealed record JudgeQuestion
{
    public required int Session { get; init; }

    public required int Place { get; init; }

    public required string Question { get; init; }

    public required string Reason { get; init; }

    public required string Seen { get; init; }

    public required string Evidence { get; init; }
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

    /// <summary>Publishes the work. The Land step sits here, always last.</summary>
    Delivery,
}

/// <summary>Which half of the review block a step belongs to (ADR-013 §1).</summary>
public enum RunStepBlockPart
{
    /// <summary>The block's Check, and the Fix answering it.</summary>
    Tests,

    /// <summary>The block's Review, and the Fix answering it.</summary>
    Reviews,
}

/// <summary>Which reviewer a Review step is (ADR-013 §4).</summary>
public enum ReviewerRole
{
    /// <summary>The run's reviewer, and the one every step stored before roles read as.</summary>
    Journey,

    /// <summary>The second reviewer, on a model other than the journey reviewer's when one can run.</summary>
    Second,
}

/// <summary>One step of one run.</summary>
public sealed record RunStep
{
    /// <summary>
    /// This step's lasting identity within its run: a number from 1, given when the step is created
    /// and never reused. History rows name their step by this, so a row keeps meaning its step
    /// though the list is redrawn around it (#373).
    /// </summary>
    /// <remarks>
    /// Not <c>required</c>, because a loop builds its steps from an earlier copy of the run and leaves
    /// this 0: only <see cref="Workflow.NewSteps(IEnumerable{WorkflowStep})"/> and
    /// <see cref="RunEdits.InsertingAfter"/> give a number, and the store refuses a step without one.
    /// </remarks>
    public int Id { get; init; }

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
    /// Not <c>required</c>, unlike the rest of this record, so a step written out by hand need not
    /// name one. Every step the tool builds takes its stage from <see cref="Workflow.DefaultStages"/>,
    /// and the store requires one in every row it reads.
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
    /// How hard this step's agent is told to work, when it is not the configured effort. Null means
    /// the agent's configured effort, which is also what an agent that offers no choice uses.
    /// </summary>
    public string? Effort { get; init; }

    /// <summary>
    /// The point this step compacts at, chosen for its role when the run started: 0 is the agent's
    /// own point, a positive number is a token count, and null leaves the harness's setting to
    /// decide.
    /// </summary>
    public int? CompactAt { get; init; }

    /// <summary>
    /// The limit of the loop that judges this step, copied from the person's settings when the run
    /// started: on a Review, the most Fix steps its loop may insert; on a Check, the most fixes a
    /// failing Check gets; on Land, the most tries at a merge conflict. Null on a Review means a
    /// REVISE here starts no loop; null on a Check or Land, as in a run stored before the setting,
    /// means <see cref="LoopRules.DefaultLimit"/>.
    /// </summary>
    /// <remarks>
    /// Decided by <c>ADR-008-loops-live-inside-a-stage.md</c>, §3 and §7, and made the person's
    /// setting by ADR-013's addendum of 2026-10-13 on loop limits.
    /// </remarks>
    public int? MaxFixes { get; init; }

    /// <summary>
    /// Where this step came from: the workflow's list, or one of the loops. The default, so a step a
    /// person wrote by hand, and every step stored before this field existed, reads as the workflow's.
    /// </summary>
    /// <remarks>
    /// Decided 2026-09-28 by <c>ADR-009-step-moves-are-checked-and-recorded.md</c> §6 and its
    /// addendum. Never null.
    /// </remarks>
    public RunStepOrigin Origin { get; init; } = RunStepOrigin.Workflow;

    public int? Round { get; init; }

    /// <summary>
    /// The part of the review block this step belongs to, or null outside the block. A run is a
    /// block run exactly when one of its steps carries a part, and no run stored before the block
    /// existed does, which is what keeps those runs under the rules they started with.
    /// </summary>
    /// <remarks>
    /// On a decision the loop inserted, the part of the step it follows; on a conflict judge's
    /// decision, the part of the step after it when the review loop added that step. Decided by
    /// ADR-013 §1.
    /// </remarks>
    public RunStepBlockPart? BlockPart { get; init; }

    /// <summary>
    /// Which reviewer this Review step is. Null means <see cref="ReviewerRole.Journey"/>, so every
    /// workflow Review and every step stored before roles existed reads as the journey reviewer.
    /// </summary>
    public ReviewerRole? ReviewerRole { get; init; }

    /// <summary>
    /// What a Check step's agent pressed: PASS, FAIL or BLOCKED (#420; a Check recorded before then
    /// said it in its reply). Null for every other step and for a Check that gave none. Stored so <see cref="RunCoordinator"/> can tell a decision after a
    /// blocked Check from one after a failed Check once the tool restarts, without reading the
    /// Check's words back.
    /// </summary>
    public CheckVerdict? CheckVerdict { get; init; }

    /// <summary>
    /// What a Review step's reviewer pressed (ADR-010 §7). Null for every other kind, for a review
    /// that gave none, and for every step stored before it was recorded.
    /// </summary>
    /// <remarks>
    /// Stored rather than read back from the review's words, so the pull request's reviewer section
    /// and its run block cannot disagree with the press the step was judged by.
    /// </remarks>
    public ReviewVerdict? ReviewVerdict { get; init; }

    /// <summary>
    /// The question a step raised by ending its reply with a <c>FLAG:</c> line: a Review's, or a
    /// Fix's, though only a Review's is read. Null for a step that raised none, and for every step
    /// stored before it was recorded.
    /// </summary>
    /// <remarks>
    /// Stored because a round with two reviewers is judged once the second has ended, when the
    /// first's ending is read from its step rather than from a result (ADR-013 §4).
    /// </remarks>
    public Flag? Flag { get; init; }

    /// <summary>
    /// True on a Review that ended at the Nit cutoff with only Nits open, which the ledger then
    /// marks Left. False for every other step and for every step stored before it was recorded.
    /// </summary>
    public bool EndedAtNitCutoff { get; init; }

    /// <summary>
    /// What the step pressed about findings (#213): the findings it reported and its answers. Null
    /// for a step offered no finding buttons, for one whose presses did not count (ADR-010 §4), and
    /// for every step stored before it was recorded.
    /// </summary>
    public StepFindings? Findings { get; init; }

    /// <summary>
    /// This step's round in a loop: its <see cref="Round"/> when its <see cref="Origin"/> is that
    /// loop, and 0 otherwise. A loop reads only its own rounds.
    /// </summary>
    public int RoundIn(RunStepOrigin loop) => Origin == loop ? Round ?? 0 : 0;

    public RunStepState State { get; init; } = RunStepState.Waiting;

    /// <summary>
    /// How many times the step has been started: 1 until a retry. Every other field of a step is
    /// its current attempt's; the moves keep every attempt's (<c>RUN_STORE_DESIGN.md</c> §11).
    /// </summary>
    public int Attempt { get; init; } = 1;

    /// <summary>
    /// The commit the working copy stood at when the current attempt moved to
    /// <see cref="RunStepState.Running"/>: where a retry goes back to
    /// (<c>docs/STEP_MOVES_SPEC.md</c> §3). Null for Prepare, a person's step, a step that never
    /// started, and one whose read of the working copy failed.
    /// </summary>
    public string? StartCommit { get; init; }

    public DateTimeOffset? StartedAt { get; init; }

    public DateTimeOffset? FinishedAt { get; init; }

    /// <summary>
    /// One sentence a person can read without opening anything: what this step did, or why it
    /// could not. Never a stack trace and never raw command output.
    /// </summary>
    public string? Detail { get; init; }

    /// <summary>
    /// What a person's step was asking when it was cancelled: its <see cref="Detail"/> before the
    /// cancel's sentence replaced it. A retry puts it back, so the step asks again as it did.
    /// </summary>
    public string? AskedWhenCancelled { get; init; }

    /// <summary>The commit this step ended on, once it has written one.</summary>
    public string? Commit { get; init; }

    /// <summary>
    /// The files a Review or a Check left in the working copy besides its own record and words, which
    /// were committed apart from it under its name (ADR-013 §5). Empty for every other step.
    /// </summary>
    public IReadOnlyList<string> FilesCommittedApart { get; init; } = Array.Empty<string>();

    /// <summary>
    /// The choice a person gave at this decision: Continue with feedback or Continue without
    /// resolution. Null on every other step, and on a decision not yet answered. Never Pause: that
    /// rests the run before anything is recorded.
    /// </summary>
    public DecideAnswer? Decision { get; init; }

    /// <summary>
    /// True on a Land-loop Fix that answers a failing Check, and on a Land-loop decision taken
    /// after its Check; null on every other step.
    /// </summary>
    /// <remarks>
    /// A conflict decision can follow a passing Land-loop Check, so the step before a decision does
    /// not tell the two kinds apart.
    /// </remarks>
    public bool? ForACheck { get; init; }

    /// <summary>
    /// True on a Land-loop step that answers the Land loop's review: its decision, the Fix it adds,
    /// and a judge's decision that ends it. Null on every other step.
    /// </summary>
    /// <remarks>
    /// Kept apart from <see cref="ForACheck"/>, which reads as a conflict decision at a pause and
    /// as a Check's Fix in the Land loop's stretch.
    /// </remarks>
    public bool? ForTheLandReview { get; init; }

    /// <summary>
    /// The files the trial merge named, on the Resolve the Land loop added and on a conflict
    /// decision. Null on every other step, and on one stored before the files were recorded.
    /// </summary>
    public IReadOnlyList<string>? ConflictedFiles { get; init; }

    /// <summary>
    /// Everything this decision asks the person about, each with its own id. Null on a decision that
    /// carries only its own reason.
    /// </summary>
    public IReadOnlyList<PauseConcern>? Concerns { get; init; }

    /// <summary>
    /// The loop a Continue without resolution at this decision ended, when the decision itself
    /// belongs to another origin; null on every other step and every other answer.
    /// </summary>
    public RunStepOrigin? EndedLoop { get; init; }

    /// <summary>
    /// True on a review-loop decision a reviewer's flag raised, so its one concern reads as that
    /// reviewer's question rather than the loop's own reason.
    /// </summary>
    public bool ReviewerQuestion { get; init; }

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

    /// <summary>When a person released the queue this step's allowance interruption held.</summary>
    public DateTimeOffset? QueueReleasedAt { get; init; }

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
    /// Claude Code takes <c>--effort</c>, opencode takes it as the variant after the model's name
    /// (<c>model#variant</c>), and the latter is empty unless <c>Opencode:Variant</c> is set.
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

    /// <summary>How hard this step's agent is told to work, when it is not the configured effort.</summary>
    public string? Effort { get; init; }

    /// <summary>
    /// On a Review, the most Fix steps its loop may insert before it stops at a Decide step (#165).
    /// Null means a REVISE here starts no loop. A run replaces the number with the person's setting
    /// when it starts, and gives its Checks and its Land their own (<see cref="RunOptions"/>).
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
    /// The built-in list: prepare, plan, edit, check, review, land, each named for its own kind —
    /// decided by the owner on 2026-09-15, so the word on screen is the word the engine dispatches
    /// on.
    /// </summary>
    /// <remarks>
    /// The Check and the Review are one sealed block (ADR-013 §1): the tests run first, then the
    /// reviews, then the tests again if the reviews changed the code, and the review loop adds the
    /// rest. <see cref="WithReviewBlock"/> reads any other list as holding this block.
    /// </remarks>
    public static Workflow Default { get; } = new()
    {
        Name = "Default",
        Steps =
        [
            Step(RunStepKind.Prepare),
            Step(RunStepKind.Plan),
            Step(RunStepKind.Edit),
            Step(RunStepKind.Check),
            Step(RunStepKind.Review) with { MaxFixes = DefaultMaxFixes },
            Step(RunStepKind.Land),
        ],
    };

    /// <summary>
    /// The owner's upper bound on a review loop's Fix steps (ADR-008), and the setting's default:
    /// inside the review block, the review Fixes' default.
    /// </summary>
    public const int DefaultMaxFixes = 5;

    /// <summary>
    /// The list as the review block rule reads it (ADR-013 §1): at most one block, a Check directly
    /// followed by a Review, after the last Edit.
    /// </summary>
    /// <remarks>
    /// Steps before the first Edit stay where they are, a Review among them being a plan review
    /// outside the block, but a Check among them moves into it. Every other Check and every Review
    /// after the first Edit is taken out, and one Check and one Review go in where the first taken
    /// out after the last Edit sat, or directly after the last Edit when none did, so no Edit comes
    /// after the block untested and unreviewed. Each keeps the name, agent, model and effort of the
    /// first of its kind taken out, the Review its <see cref="WorkflowStep.MaxFixes"/> or
    /// <see cref="DefaultMaxFixes"/> when it had none, and a half the list lacked is the default's;
    /// a given stage is not kept. A list with no Edit has no change to review and comes back as it
    /// was, and so does one with neither a Check nor a Review after an Edit. Applying it again
    /// changes nothing.
    /// </remarks>
    public static IReadOnlyList<WorkflowStep> WithReviewBlock(IReadOnlyList<WorkflowStep> steps)
    {
        var firstEdit = -1;
        var lastEdit = -1;

        for (var index = 0; index < steps.Count; index++)
        {
            if (steps[index].Kind != RunStepKind.Edit)
            {
                continue;
            }

            firstEdit = firstEdit < 0 ? index : firstEdit;
            lastEdit = index;
        }

        if (firstEdit < 0)
        {
            return steps;
        }

        var taken = Enumerable.Range(0, steps.Count)
            .Where(index => steps[index].Kind == RunStepKind.Check
                || (steps[index].Kind == RunStepKind.Review && index > firstEdit))
            .ToList();

        if (taken.Count == 0)
        {
            return steps;
        }

        var check = taken.Select(index => steps[index]).FirstOrDefault(step => step.Kind == RunStepKind.Check)
            ?? Step(RunStepKind.Check);
        var review = taken.Select(index => steps[index]).FirstOrDefault(step => step.Kind == RunStepKind.Review)
            ?? Step(RunStepKind.Review);

        var block = new List<WorkflowStep>
        {
            Step(RunStepKind.Check) with
            {
                Name = check.Name,
                Performer = check.Performer,
                Agent = check.Agent,
                Model = check.Model,
                Effort = check.Effort,
            },
            Step(RunStepKind.Review) with
            {
                Name = review.Name,
                Performer = review.Performer,
                Agent = review.Agent,
                Model = review.Model,
                Effort = review.Effort,
                MaxFixes = review.MaxFixes ?? DefaultMaxFixes,
            },
        };

        var after = taken.FirstOrDefault(index => index > lastEdit, -1);
        var kept = Enumerable.Range(0, steps.Count).Where(index => !taken.Contains(index)).ToList();
        var at = kept.Count(index => after >= 0 ? index < after : index <= lastEdit);

        return
        [
            .. kept.Take(at).Select(index => steps[index]),
            .. block,
            .. kept.Skip(at).Select(index => steps[index]),
        ];
    }

    /// <summary>
    /// Where the review block's Check sits in a list of kinds: the first Check directly followed by
    /// a Review after an Edit, or -1 when the list holds none.
    /// </summary>
    internal static int BlockStart(IReadOnlyList<RunStepKind> kinds)
    {
        var sawEdit = false;

        for (var index = 0; index + 1 < kinds.Count; index++)
        {
            sawEdit |= kinds[index] == RunStepKind.Edit;

            if (sawEdit && kinds[index] == RunStepKind.Check && kinds[index + 1] == RunStepKind.Review)
            {
                return index;
            }
        }

        return -1;
    }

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
        var block = BlockStart(list.Select(step => step.Kind).ToList());

        return list
            .Select((step, index) => new RunStep
            {
                Id = index + 1,
                Name = step.Name,
                Kind = step.Kind,
                Performer = step.Performer,
                Stage = stages[index],
                BlockPart = PartAt(block, index),

                // Blank means "not set" rather than a name to look up, and trimming here keeps the
                // name the run stores identical to the one StartAsync validated against the registry.
                Agent = string.IsNullOrWhiteSpace(step.Agent) ? null : step.Agent.Trim(),
                Model = string.IsNullOrWhiteSpace(step.Model) ? null : step.Model.Trim(),
                Effort = string.IsNullOrWhiteSpace(step.Effort) ? null : step.Effort.Trim(),
                MaxFixes = step.MaxFixes,
            })
            .ToList();
    }

    private static RunStepBlockPart? PartAt(int block, int index)
    {
        if (block < 0)
        {
            return null;
        }

        if (index == block)
        {
            return RunStepBlockPart.Tests;
        }

        return index == block + 1 ? RunStepBlockPart.Reviews : null;
    }

    /// <summary>
    /// Every step's stage on the run board, resolved left to right along a list.
    /// </summary>
    /// <remarks>
    /// An explicitly given stage is kept exactly as given. Everything else takes its kind's own
    /// stage — Prepare and Plan sit in Plan; Approve and a Review with no Edit before it in the
    /// list sit in PlanReview, and a Review with one sits in Review, where a Check sits too, since
    /// a Check exists only in the review block; Edit sits in Implementation; Land sits in Delivery —
    /// or the stage of the step before it, whichever is later, so a fix-up edit that follows a
    /// review stays in Review rather than sending the run back to Implementation.
    /// <para>
    /// Public rather than private to <see cref="Workflow"/>: <see cref="RunCoordinator"/> resolves a
    /// list's stages before any run exists, to refuse one that would move backwards or not end in
    /// Delivery.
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
        RunStepKind.Check => RunStage.Review,
        RunStepKind.Edit => RunStage.Implementation,
        RunStepKind.Land => RunStage.Delivery,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "This step kind has no stage."),
    };

    private static WorkflowStep Step(RunStepKind kind) =>
        new() { Kind = kind, Name = kind.ToString(), Performer = PerformerOf(kind) };
}

/// <summary>When a conflict judge session runs (ADR-014 §2).</summary>
public enum JudgeMoment
{
    AfterRound,
    BeforeLand,
    AfterSuccess,
    AfterFailure,

    /// <summary>After a person's answer of Continue with feedback to a pause with questions.</summary>
    AfterAnswer,
}

/// <summary>How a conflict judge session ended.</summary>
public enum JudgeSessionOutcome
{
    Done,
    DidNotRun,
    Dropped,
}

/// <summary>One situation a session named, or one the tool wrote into its file.</summary>
public sealed record JudgeSituation
{
    public required string Criterion { get; init; }

    public string? ProposedName { get; init; }

    public required string Seen { get; init; }

    public required string Evidence { get; init; }

    /// <summary><c>judge</c> or <c>tool</c>.</summary>
    public required string WrittenBy { get; init; }

    /// <summary>True when the judge asked the person about this situation.</summary>
    public bool Asked { get; init; }

    /// <summary>What the judge asked, when it asked; null on a situation it only recorded.</summary>
    public string? Question { get; init; }

    /// <summary>
    /// The concern a <c>still_open</c> press names, with <see cref="Seen"/> holding what is missing;
    /// null on every other situation. A press is kept as a situation so the session row holds it,
    /// and every reader that counts or lists situations skips it.
    /// </summary>
    public string? StillOpen { get; init; }
}

public static class JudgeQuestions
{
    /// <summary>Every situation a session asked, numbered by its place in the session.</summary>
    public static IReadOnlyList<JudgeQuestion> AskedIn(int session, IReadOnlyList<JudgeSituation> situations) =>
        [.. situations
            .Select((situation, place) => (situation, place))
            .Where(entry => entry.situation.Asked)
            .Select(entry => new JudgeQuestion
            {
                Session = session,
                Place = entry.place,
                Question = entry.situation.Question ?? "",
                Reason = entry.situation.Criterion,
                Seen = entry.situation.Seen,
                Evidence = entry.situation.Evidence,
            })];
}

/// <summary>Which agent, model and effort judge a run, copied from the settings when the run starts.</summary>
/// <remarks>
/// Stored on the run rather than read from the settings while it runs, so a setting changed later
/// never changes who judges a run already going (ADR-014 §1).
/// </remarks>
public sealed record JudgePick
{
    public required string Agent { get; init; }

    public string? Model { get; init; }

    /// <summary>The effort the judge runs at, or null for the agent's configured effort.</summary>
    public string? Effort { get; init; }
}

/// <summary>Where a run took one of its values from.</summary>
public enum ValueSource
{
    /// <summary>The Run choices for this run.</summary>
    RunChoices,

    /// <summary>The person's own setting for this project, which a run stored before run profiles kept.</summary>
    Override,

    /// <summary>The profile the run used.</summary>
    Profile,

    /// <summary>The profile this tool ships.</summary>
    ShippedProfile,

    /// <summary>No source set it, so the tool's own rule chose it; only the reviewers can be this.</summary>
    Automatic,

    /// <summary>One of the person's own run profiles.</summary>
    OwnProfile,
}

/// <summary>The profile a run used, and the files that sat beside it.</summary>
public sealed record ProfileUsed
{
    public required string Name { get; init; }

    /// <summary>Where the profile was read from, or null for the shipped default profile.</summary>
    public string? Repository { get; init; }

    /// <summary>The commit it was read at, or null for the shipped default profile.</summary>
    public string? Commit { get; init; }

    /// <summary>The first name the start asked for, whether or not a profile of that name was found.</summary>
    public string? AskedFor { get; init; }

    public string? WorkflowBlob { get; init; }

    public string? ContextBlob { get; init; }

    /// <summary>
    /// Whether this is one of the person's own run profiles, which has no repository or commit.
    /// False for a run stored before run profiles.
    /// </summary>
    public bool IsOwn { get; init; }
}

/// <summary>One agent, model, effort and compaction point a run picked at the start.</summary>
public sealed record AgentPick
{
    public required string Agent { get; init; }

    public string? Model { get; init; }

    public string? Effort { get; init; }

    /// <summary>
    /// The point this role compacts at, chosen for the run: 0 is Auto, a positive number is a token
    /// count, and null leaves the harness's setting to decide. Null for a run stored before a run
    /// could choose one.
    /// </summary>
    public int? CompactAt { get; init; }

    /// <summary>Where this pick came from, or null for a run stored before sources existed.</summary>
    public ValueSource? From { get; init; }
}

/// <summary>
/// What a run chose at its start, and who started it: the writer and the two reviewers it keeps for
/// its whole life (ADR-013 §3, §4).
/// </summary>
public sealed record RunPicks
{
    public required AgentPick Writer { get; init; }

    public required AgentPick Reviewer { get; init; }

    public required AgentPick SecondReviewer { get; init; }

    /// <summary>The profile this run used, or null for a run stored before profiles existed.</summary>
    public ProfileUsed? Profile { get; init; }

    /// <summary>
    /// The forge login of whoever started the run, read at its start, or null when it could not be
    /// read or the run was stored before it was recorded.
    /// </summary>
    public string? StartedBy { get; init; }

    public ValueSource? JudgeFrom { get; init; }

    public ValueSource? LevelFrom { get; init; }

    public ValueSource? ReviewRoundsFrom { get; init; }

    public ValueSource? CheckFixesFrom { get; init; }

    public ValueSource? ConflictRoundsFrom { get; init; }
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

    /// <summary>
    /// The review level this run keeps for its whole life (ADR-013 §3). Stored on the run rather
    /// than read from the settings while it runs, so a later change never moves it. A run stored
    /// before levels existed, and so holding no name, reads as Minimal.
    /// </summary>
    public string Level { get; init; } = ReviewLevels.MinimalName;

    /// <summary>Who judges this run, or null when it has no judge (ADR-014 §1).</summary>
    public JudgePick? Judge { get; init; }

    /// <summary>
    /// The writer and the two reviewers chosen at the start, or null for a row written without
    /// them. They never change at a decision, a restart or a Retry.
    /// </summary>
    public RunPicks? Picks { get; init; }

    /// <summary>The issue number this run is doing, when the card has one behind it.</summary>
    public int? CardNumber { get; init; }

    public required string CardTitle { get; init; }

    public string? CardUrl { get; init; }

    /// <summary>The project item's node id, kept so the card can be moved when the run lands.</summary>
    public string? ItemId { get; init; }

    /// <summary>
    /// The board column Discard puts the card back in: where it sat when this run started, or for a
    /// run started while an earlier run of the card was on the board, where the earliest one started.
    /// Null for every run stored before the column was recorded, and then the card is not moved.
    /// </summary>
    public string? StartedFromStatus { get; init; }

    public required DateTimeOffset StartedAt { get; init; }

    public required IReadOnlyList<RunStep> Steps { get; init; }

    /// <summary>
    /// The number the next step this run creates is given. It only ever rises, so a dropped step's
    /// number is never given again (#373).
    /// </summary>
    /// <remarks>
    /// Stored rather than worked out from <see cref="Steps"/>: a dropped step's number may be the
    /// highest, and would then come back.
    /// </remarks>
    public int NextStepId { get; init; }

    /// <summary>
    /// The steps this run dropped from <see cref="Steps"/>, each as it was when dropped, in the order
    /// dropped. A step's history still names it after it leaves the list (#373).
    /// </summary>
    public IReadOnlyList<RunStep> DroppedSteps { get; init; } = [];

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
    /// The one comment that carries the run's reviews to its pull request, or null before posting
    /// was tried. A recorded attempt is never made again, whether it succeeded, failed, or was
    /// interrupted.
    /// </summary>
    public ReviewComment? ReviewComment { get; init; }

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

    /// <summary>Every decision a loop stopped this run at, in order. Computed, never stored.</summary>
    public IReadOnlyList<PauseFacts> Pauses => LoopRules.PausesOf(this);

    /// <summary>The run's findings ledger (#213). Computed, never stored.</summary>
    public IReadOnlyList<LedgerFinding> Findings => FindingsLedger.Of(this);

    public RunState State
    {
        get
        {
            // While a step runs the run is working, which a round's two reviewers both are.
            if (Steps.Any(step => step.State == RunStepState.Running)) return RunState.Working;

            // The first step in list order that the run cannot move past decides, so a round's two
            // reviewers may hold different endings and the earlier one's stands (ADR-013 §5).
            for (var position = 0; position < Steps.Count; position++)
            {
                switch (Steps[position].State)
                {
                    // A person's decision is an ending of its own, never a fault.
                    case RunStepState.Cancelled:
                        return RunState.Cancelled;
                    case RunStepState.Interrupted:
                        return RunState.Interrupted;
                    case RunStepState.Failed:
                        return RunState.Failed;
                    case RunStepState.Paused:
                        return RunState.Paused;
                }
            }

            if (Steps.All(step => step.State.IsDone())) return RunState.Finished;
            if (Steps[0].State == RunStepState.Waiting) return RunState.Queued;

            return RunState.Idle;
        }
    }

    public DateTimeOffset? FinishedAt =>
        State.IsEnded()
            ? Steps.Where(step => step.FinishedAt is not null).Max(step => step.FinishedAt)
            : null;
}

/// <summary>Which of the three buckets a finding sits in (ADR-013 §2).</summary>
public enum FindingBucket
{
    /// <summary>Wrong, or missing something the card requires.</summary>
    MustFix,

    /// <summary>Worth fixing, but the change is right without it.</summary>
    Optional,

    /// <summary>Minor, such as wording, naming or layout.</summary>
    Nit,
}

/// <summary>What a Review or a Fix pressed about one finding.</summary>
public enum FindingAnswerKind
{
    StillOpen,
    Fixed,
    Dropped,
    NotFixed,
    Duplicate,
}

/// <summary>Where a finding stands after every press about it. Computed, never stored.</summary>
public enum FindingStatus
{
    Open,
    ClaimedFixed,
    Fixed,
    Dropped,
    Duplicate,
    Left,
}

/// <summary>One finding a Review or a Check pressed, before or after the tool gives it its id.</summary>
public sealed record FindingReport
{
    /// <summary>The finding's lasting id; null until the tool records a new one, or the id named again.</summary>
    public string? Id { get; init; }

    /// <summary>Whether the press names an existing finding rather than raising a new one.</summary>
    public bool RaisedAgain { get; init; }

    public FindingBucket Bucket { get; init; }

    public required string What { get; init; }

    public string? File { get; init; }

    public int? Line { get; init; }

    public string? Breaks { get; init; }

    /// <summary>A Check's failing test name, or its file and error code. Null for a Review's finding.</summary>
    public string? Failure { get; init; }
}

/// <summary>One answer a Review or a Fix pressed about a finding.</summary>
public sealed record FindingAnswer
{
    public required string Id { get; init; }

    public FindingAnswerKind Answer { get; init; }

    public string? Because { get; init; }

    public string? DuplicateOf { get; init; }
}

/// <summary>What one step pressed about findings, as recorded with its ending.</summary>
public sealed record StepFindings
{
    public IReadOnlyList<FindingReport> Reports { get; init; } = [];

    public IReadOnlyList<FindingAnswer> Answers { get; init; } = [];
}

/// <summary>One press about a finding after the first, with the step that made it.</summary>
public sealed record FindingHistory
{
    public required int Step { get; init; }

    public FindingReport? Report { get; init; }

    public FindingAnswer? Answer { get; init; }

    /// <summary>
    /// True when the step pressed nothing about the finding it had to answer, and the ledger reads
    /// its silence as <see cref="Answer"/> (#213, decision 3 (b)), so a reader such as the conflict
    /// judge can tell a missed answer from a pressed one.
    /// </summary>
    public bool Missed { get; init; }
}

/// <summary>One finding as the ledger reads it, computed from the presses on the run's steps.</summary>
public sealed record LedgerFinding
{
    public required string Id { get; init; }

    public required int RaisedBy { get; init; }

    public required RunStepKind RaisedByKind { get; init; }

    /// <summary>The role of the Review that raised it, or null when a Check did.</summary>
    public ReviewerRole? RaisedByRole { get; init; }

    public required int Round { get; init; }

    public FindingBucket Bucket { get; init; }

    public required string What { get; init; }

    public string? File { get; init; }

    public int? Line { get; init; }

    public string? Breaks { get; init; }

    public string? Failure { get; init; }

    public FindingStatus Status { get; init; }

    public string? DuplicateOf { get; init; }

    /// <summary>
    /// Every report and answer about it after the first, in order, each with the step that pressed
    /// it, and a missed answer read from a step's silence marked <see cref="FindingHistory.Missed"/>.
    /// </summary>
    public IReadOnlyList<FindingHistory> History { get; init; } = [];
}

/// <summary>What a step is handed and may press about, computed from the ledger before it runs.</summary>
public sealed record FindingsHanded(
    IReadOnlyList<LedgerFinding> Open,
    IReadOnlyList<LedgerFinding> ToAnswer,
    IReadOnlyList<LedgerFinding> MustAnswer,
    IReadOnlyList<LedgerFinding> RaisableAgain,
    IReadOnlyList<LedgerFinding> Known)
{
    public static readonly FindingsHanded None = new([], [], [], [], []);

    public bool IsEmpty => Open.Count == 0 && Known.Count == 0;
}

/// <summary>What a caller must say to start a run. Plain fields, so this does not depend on the board.</summary>
public sealed record StartRunRequest
{
    public required string Repository { get; init; }

    /// <summary>
    /// The agent that performs every agent step but a Review: Plan, Edit, every Fix and Check.
    /// Empty means the person's default profile, the profile or the shipped default profile.
    /// </summary>
    public string? Agent { get; init; }

    /// <summary>The model <see cref="Agent"/> runs with. Empty means that agent's default.</summary>
    public string? Model { get; init; }

    /// <summary>
    /// The effort <see cref="Agent"/> runs with. Empty means that agent's configured effort.
    /// </summary>
    public string? Effort { get; init; }

    /// <summary>
    /// The point <see cref="Agent"/> compacts at. Null means the harness's setting, 0 means Auto,
    /// and a positive number must be between 100k and 1M tokens.
    /// </summary>
    public int? CompactAt { get; init; }

    /// <summary>
    /// The review level this run uses, by name (ADR-013 §3). Empty means the person's default
    /// profile, the profile or the shipped default profile, and an unknown name is refused.
    /// </summary>
    public string? Level { get; init; }

    /// <summary>
    /// The agent that performs every Review step. Empty means the person's default profile, the
    /// profile, or the tool's own rule: the other agent when it is available, and <see cref="Agent"/> when it
    /// is not (#163).
    /// </summary>
    public string? Reviewer { get; init; }

    /// <summary>The model <see cref="Reviewer"/> runs with. Empty means that agent's default.</summary>
    public string? ReviewerModel { get; init; }

    /// <summary>
    /// The effort <see cref="Reviewer"/> runs with. Empty means that agent's configured effort.
    /// </summary>
    public string? ReviewerEffort { get; init; }

    /// <summary>
    /// The point <see cref="Reviewer"/> compacts at. Null means the harness's setting, 0 means
    /// Auto, and a positive number must be between 100k and 1M tokens.
    /// </summary>
    public int? ReviewerCompactAt { get; init; }

    /// <summary>
    /// The second reviewer's agent. Empty means the person's default profile, the profile, or one
    /// preselected on a model other than the writer's and the reviewer's (ADR-013 §4).
    /// </summary>
    public string? SecondReviewer { get; init; }

    /// <summary>The model <see cref="SecondReviewer"/> runs with. Empty means that agent's default.</summary>
    public string? SecondReviewerModel { get; init; }

    /// <summary>
    /// The effort <see cref="SecondReviewer"/> runs with. Empty means that agent's configured effort.
    /// </summary>
    public string? SecondReviewerEffort { get; init; }

    /// <summary>
    /// The point <see cref="SecondReviewer"/> compacts at. Null means the harness's setting, 0 means
    /// Auto, and a positive number must be between 100k and 1M tokens.
    /// </summary>
    public int? SecondReviewerCompactAt { get; init; }

    /// <summary>
    /// A profile, the person's own or the team's, for this run only. Empty means the project's pick,
    /// then the person's default profile.
    /// </summary>
    public string? Profile { get; init; }

    /// <summary>The board that card was started from, so the run can find its project.</summary>
    public string? BoardOwner { get; init; }

    /// <summary>The board's number, beside <see cref="BoardOwner"/>.</summary>
    public int? BoardNumber { get; init; }

    public int? CardNumber { get; init; }

    public string CardTitle { get; init; } = "";

    public string? CardUrl { get; init; }

    public string? ItemId { get; init; }

    /// <summary>The board column the card sat in when the run started, for Discard to put it back.</summary>
    public string? StartedFromStatus { get; init; }
}
