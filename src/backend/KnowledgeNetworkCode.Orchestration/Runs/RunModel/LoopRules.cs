using System.Globalization;

namespace KnowledgeNetworkCode.Orchestration.Runs.RunModel;

/// <summary>How a loop judged what happened.</summary>
public enum LoopOutcome
{
    /// <summary>Carry on: nothing for the loop to do, or only a step to add that is not a new round.</summary>
    Passes,

    /// <summary>The tool can fix it: one more round.</summary>
    Again,

    /// <summary>Only the person can decide: the loop stops at a decision.</summary>
    AskThePerson,
}

/// <summary>One loop's form: the values that make it this loop rather than another.</summary>
public sealed record LoopForm
{
    /// <summary>The name its added steps carry.</summary>
    public required RunStepOrigin Name { get; init; }

    /// <summary>
    /// The most rounds before it asks the person when the judged step carries none of its own; null
    /// means only the step's MaxFixes counts. A run copies the person's settings onto its steps when
    /// it starts, so this is the limit of a run stored before that.
    /// </summary>
    public int? Limit { get; init; }

    /// <summary>The steps whose ending this loop decides what follows: it owns a step that one of these matches.</summary>
    public required IReadOnlyList<StepMatch> Owns { get; init; }
}

/// <summary>One of the five review levels: how hard the run's review goes (ADR-013 §3).</summary>
/// <remarks>
/// Plain data fixed in code, like a <see cref="LoopForm"/>: a person picks one by name and never
/// writes one. Every column is held here now, so a later card reads the form rather than adding
/// another place the levels are described.
/// </remarks>
public sealed record ReviewLevelForm
{
    public required string Name { get; init; }

    /// <summary>One line a person reads when picking it.</summary>
    public required string Description { get; init; }

    /// <summary>The buckets its Fix must fix; a finding left in one is answered NOT_FIXED with why.</summary>
    public required IReadOnlyList<FindingBucket> Fixes { get; init; }

    /// <summary>
    /// How many reviews a single reviewer takes before a second joins, or null for one throughout.
    /// Counted by reviews, not by stored round numbers (ADR-013 §4).
    /// </summary>
    public int? SecondReviewerAfter { get; init; }

    /// <summary>Whether two reviewers must agree before the sign-off.</summary>
    public bool SignsOffWithTwo { get; init; }

    /// <summary>The one line the Run choices show beside "Second reviewer", or null when the level has none.</summary>
    public string? SecondReviewerPart =>
        SecondReviewerAfter is { } after
            ? $"joins after {after} reviews, and signs off"
            : SignsOffWithTwo
                ? "signs off"
                : null;

    /// <summary>Whether the Land loop's change is reviewed once, before Land (ADR-013 §10).</summary>
    public bool ReviewsLandChange { get; init; }

    /// <summary>Whether a person can pick it now, served to the pick and to Settings.</summary>
    public bool Offered { get; init; } = true;

    /// <summary>Whether a review with this verdict sends the loop round.</summary>
    public bool GoesRoundOn(ReviewVerdict? verdict) =>
        verdict == ReviewVerdict.Revise
        || (verdict == ReviewVerdict.Minor && Fixes.Contains(FindingBucket.Optional));
}

/// <summary>The five review levels (ADR-013 §3), fixed in code and read by name.</summary>
public static class ReviewLevels
{
    public const string ExhaustiveName = "Exhaustive";

    public const string StrictName = "Strict";

    public const string BalancedName = "Balanced";

    public const string LenientName = "Lenient";

    public const string MinimalName = "Minimal";

    public static readonly ReviewLevelForm Exhaustive = new()
    {
        Name = ExhaustiveName,
        Description = "Fix every finding, Nits included, and leave only what is out of scope or impossible.",
        Offered = true,
        Fixes = [FindingBucket.MustFix, FindingBucket.Optional, FindingBucket.Nit],
        SecondReviewerAfter = 2,
        SignsOffWithTwo = true,
        ReviewsLandChange = true,
    };

    public static readonly ReviewLevelForm Strict = new()
    {
        Name = StrictName,
        Description = "Fix Must fix and Optional findings; Nits may be left.",
        Fixes = [FindingBucket.MustFix, FindingBucket.Optional],
        SecondReviewerAfter = 3,
        SignsOffWithTwo = true,
        ReviewsLandChange = false,
    };

    public static readonly ReviewLevelForm Balanced = new()
    {
        Name = BalancedName,
        Description = "Fix Must fix and Optional findings; Nits may be left.",
        Fixes = [FindingBucket.MustFix, FindingBucket.Optional],
        SignsOffWithTwo = true,
        ReviewsLandChange = false,
    };

    public static readonly ReviewLevelForm Lenient = new()
    {
        Name = LenientName,
        Description = "Fix Must fix findings only; Optional and Nit findings may be left.",
        Fixes = [FindingBucket.MustFix],
        SignsOffWithTwo = true,
        ReviewsLandChange = false,
    };

    public static readonly ReviewLevelForm Minimal = new()
    {
        Name = MinimalName,
        Description = "Fix Must fix findings only; one reviewer signs off.",
        Fixes = [FindingBucket.MustFix],
        SignsOffWithTwo = false,
        ReviewsLandChange = false,
    };

    /// <summary>All five, in the order the card's table lists them.</summary>
    public static readonly IReadOnlyList<ReviewLevelForm> All =
        [Exhaustive, Strict, Balanced, Lenient, Minimal];

    /// <summary>The level a new run starts at unless the person picked another.</summary>
    public const string DefaultName = BalancedName;

    /// <summary>The level named, or null when the name is empty or not one of the five.</summary>
    public static ReviewLevelForm? Named(string? name) =>
        string.IsNullOrWhiteSpace(name)
            ? null
            : All.FirstOrDefault(level => string.Equals(level.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>The run's level; a run stored with none reads as Minimal, the closest to its old behaviour.</summary>
    public static ReviewLevelForm Of(Run run) => Named(run.Level) ?? Minimal;
}

/// <summary>One kind of step a loop owns: a kind, in a stage, of some origins. Plain data, so a loop can be drawn from it.</summary>
public sealed record StepMatch
{
    public required RunStepKind Kind { get; init; }

    /// <summary>The one stage it matches in; null means any stage.</summary>
    public RunStage? Stage { get; init; }

    /// <summary>The origins it matches; empty means any origin.</summary>
    public IReadOnlyList<RunStepOrigin> Origins { get; init; } = [];

    /// <summary>Whether the step must belong to the review block (true), must not (false), or either (null).</summary>
    public bool? InBlock { get; init; }

    public bool Matches(RunStep step) =>
        step.Kind == Kind
        && (Stage is null || step.Stage == Stage)
        && (Origins.Count == 0 || Origins.Contains(step.Origin))
        && (InBlock is null || InBlock == (step.BlockPart is not null));
}

/// <summary>What the review block adds next (ADR-013 §1).</summary>
public enum BlockAddition
{
    /// <summary>A Fix answering the tests, then the Check again, with no review between them.</summary>
    TestRound,

    /// <summary>The Check alone: after a sign-off, or again after a BLOCKED.</summary>
    CheckAlone,

    /// <summary>A Review alone, when the reviews begin again after a return to the tests.</summary>
    ReviewAlone,

    /// <summary>A Fix answering the review, then the Review again.</summary>
    ReviewRound,

    /// <summary>The second reviewer's Review alone, straight after the journey reviewer's clean review.</summary>
    SignOffRound,

    /// <summary>A Fix answering the review, then the journey Review and the second reviewer's Review.</summary>
    ReviewRoundOfTwo,

    /// <summary>The journey Review and the second reviewer's, with no Fix before them.</summary>
    ReviewsOfTwo,
}

/// <summary>What a loop's decision adds or settles, one value per sentence the log writes.</summary>
public enum LoopDecisionKind
{
    /// <summary>A decision the log writes no sentence about.</summary>
    Nothing,

    /// <summary>A decision stopped at, so a person decides how to go on.</summary>
    AsksThePerson,

    /// <summary>A failing Check gets a Fix and runs again.</summary>
    FixAndCheckAgain,

    /// <summary>The Check runs again without a Fix.</summary>
    CheckAgain,

    /// <summary>A clean Review asks the second reviewer to sign off.</summary>
    SecondReviewerSignsOff,

    /// <summary>The reviews begin again with the journey reviewer alone.</summary>
    ReviewAgain,

    /// <summary>The reviews begin again with both reviewers.</summary>
    BothReviewersAgain,

    /// <summary>A Fix and both reviewers follow.</summary>
    FixAndBothReviewers,

    /// <summary>A Fix and one Review follow.</summary>
    FixAndReviewAgain,

    /// <summary>The person continued without resolution, without a passing Check.</summary>
    EndedWithoutAPassingCheck,

    /// <summary>The Check runs again after a blocked one, with no Fix.</summary>
    CheckAgainAfterBlocked,

    /// <summary>The person continued from a check decision with a Fix and a Check.</summary>
    FixAndCheckFromTheDecision,

    /// <summary>The person continued without resolution, with the reviews' open findings.</summary>
    EndedWithOpenFindings,

    /// <summary>The person continued from a review decision with a Fix and a Review.</summary>
    FixAndReviewFromTheDecision,

    /// <summary>The person continued from a review decision with a Fix and both reviewers.</summary>
    FixAndBothReviewersFromTheDecision,

    /// <summary>The person continued without resolution, landing without the base merged in.</summary>
    LandedWithoutTheBase,

    /// <summary>The person continued from a conflict decision with another Resolve.</summary>
    ResolveAgain,

    /// <summary>The conflict judge's answer continued without resolution.</summary>
    JudgeContinuedWithoutResolution,

    /// <summary>The conflict judge's answer continued with feedback.</summary>
    JudgeFeedback,

    /// <summary>The Land loop's two reviewers are added before Land.</summary>
    LandReviewsAdded,

    /// <summary>A Land-loop review's findings get a Fix and the Land loop's Check.</summary>
    LandReviewFixAndCheck,

    /// <summary>The person continued from the Land loop's review decision with a Fix and a Check.</summary>
    LandReviewFixAndCheckFromTheDecision,

    /// <summary>The person continued without resolution at the Land loop's review decision.</summary>
    LandReviewEnded,
}

/// <summary>One reviewer's question, as a round with two reviewers asks it.</summary>
public sealed record ReviewerFlag(ReviewerRole Reviewer, Flag Flag);

/// <summary>A change to a run's list that a loop decided, applied by RunEdits.Applying in one write.</summary>
public sealed record LoopChange
{
    /// <summary>The position the added steps go directly after; at an answer, the decision, where the answer is recorded.</summary>
    public required int InsertAfterPosition { get; init; }

    /// <summary>How many steps the run had when the change was decided; Applying refuses a run with any other count.</summary>
    public required int StepCountWhenDecided { get; init; }

    /// <summary>The kind of the step at InsertAfterPosition when the change was decided; Applying refuses any other.</summary>
    public required RunStepKind KindAtInsertPosition { get; init; }

    /// <summary>The stage every added step is drawn under.</summary>
    public required RunStage Stage { get; init; }

    public IReadOnlyList<RunStep> Added { get; init; } = [];

    /// <summary>The one added step is a decision, which the walk marks reached once the pull request is updated.</summary>
    public bool AddsADecision { get; init; }

    /// <summary>At an answer: the answer, recorded on the decision at InsertAfterPosition.</summary>
    public DecideAnswer? Answer { get; init; }

    /// <summary>At an answer: first drop the decision's own loop's waiting steps directly after it.</summary>
    public bool DropsTheLoopsWaitingSteps { get; init; }

    /// <summary>At an answer: the loop the answer ended, when it is not the decision's own.</summary>
    public RunStepOrigin? EndedLoop { get; init; }

    /// <summary>At an answer: mark the decision as one after a Land-loop Check, when it is.</summary>
    public bool? ForACheck { get; init; }

    /// <summary>At an answer: mark the decision as one that ends the Land loop's review, when it is.</summary>
    public bool? ForTheLandReview { get; init; }
}

/// <summary>What a loop decided.</summary>
public sealed record LoopDecision
{
    /// <summary>Nothing for any loop to do.</summary>
    public static readonly LoopDecision NothingToDo = new()
    {
        Kind = LoopDecisionKind.Nothing,
        Outcome = LoopOutcome.Passes,
    };

    /// <summary>The loop that decided; null when none owns what happened.</summary>
    public RunStepOrigin? Loop { get; init; }

    /// <summary>What the decision did, which the log reads instead of the steps it added.</summary>
    public required LoopDecisionKind Kind { get; init; }

    public required LoopOutcome Outcome { get; init; }

    /// <summary>
    /// The ended step is moved as "fix requested" rather than "finished" (the review block's Check,
    /// or the Land loop for its own Check).
    /// </summary>
    public bool EndsAsFixRequested { get; init; }

    /// <summary>A sentence added after the ended step's own, with one space between.</summary>
    public string? SentenceAdded { get; init; }

    /// <summary>The change to write; null when the list does not change.</summary>
    public LoopChange? Change { get; init; }

    /// <summary>
    /// The questions a round with two reviewers asks in its one decision. The walk writes them onto
    /// the decision as concerns once the change is applied, because a concern's id is built from the
    /// decision's own, which only that write gives.
    /// </summary>
    public IReadOnlyList<ReviewerFlag>? ReviewerQuestions { get; init; }

    /// <summary>An answer the loop could not take: logged as a warning, and nothing is written. A log message template with one placeholder, {RunId}.</summary>
    public string? NotTakenWarning { get; init; }

    /// <summary>True when the loop stopped at the Nit cutoff, leaving the open Nits behind.</summary>
    public bool LeftNitsAtCutoff { get; init; }
}

/// <summary>One decision a loop stopped at, and what a person reads and chose there.</summary>
public sealed record PauseFacts
{
    /// <summary>The decision's zero-based position in <see cref="Run.Steps"/>.</summary>
    public required int Position { get; init; }

    public required RunStepOrigin Loop { get; init; }

    public int? Round { get; init; }

    /// <summary>The decision's sentence without the answer's ending.</summary>
    public required string Reason { get; init; }

    /// <summary>The answers it offers, in the order the card shows them.</summary>
    public required IReadOnlyList<DecideAnswer> Choices { get; init; }

    /// <summary>A Paused decision counts as waiting.</summary>
    public required bool Waiting { get; init; }

    /// <summary>The answer once given, or null while it waits.</summary>
    public DecideAnswer? Answer { get; init; }

    /// <summary>
    /// What Continue without resolution would end here and what comes next, in a sentence for the
    /// person. Null while the pause is not waiting, and when the answer would not be taken.
    /// </summary>
    public string? IfContinuedWithoutResolution { get; init; }

    /// <summary>Every concern the person is asked about, each with its own id.</summary>
    public IReadOnlyList<PauseConcern> Concerns { get; init; } = [];
}

/// <summary>
/// The two loops — review and Land — decided in one place, as two forms of one model
/// (ADR-008, <c>docs/ADR-008-loops-live-inside-a-stage.md</c>).
/// </summary>
/// <remarks>
/// Only decides. It never touches the store, git, GitHub, the clock or a log: it is handed a run and
/// what happened, and returns the change to make. <see cref="RunCoordinator"/> keeps every write and
/// names every move's event (ADR-009 §4). Why the forms are fixed in code: ADR-008 §1
/// and #268.
/// </remarks>
public static class LoopRules
{
    /// <summary>
    /// The name a loop gives its decision: an approve-kind step, performed by a person, so there is
    /// no new step kind — just as a Fix is an Edit named Fix. Nothing recognises the decision by
    /// this name, only <see cref="IsDecision"/>.
    /// </summary>
    public const string DecisionName = "Decide";

    /// <summary>The sentence of the one decision a round with two reviewers stops at when either asks a question.</summary>
    public const string ReviewersAskSentence = "The reviewers have something to ask the person.";

    /// <summary>What an answered decision's sentence adds after its reason.</summary>
    public const string ContinueWithFeedbackEnding = " — Continued with feedback.";

    /// <inheritdoc cref="ContinueWithFeedbackEnding"/>
    public const string ContinueWithoutResolutionEnding = " — Continued anyway.";

    /// <summary>The ending older stored decisions carry; kept so their reason still reads back alone.</summary>
    private const string ContinueWithoutResolutionEndingStoredEarlier = " — Continued without resolution.";

    /// <summary>The reason a Check blocked by something outside the change asks the person with.</summary>
    public const string CheckBlockedReason =
        "The check was blocked by something outside the change, so no fix was tried.";

    /// <summary>What every decision a Check reaches adds after its reason.</summary>
    public const string CheckDecidesSentence = "A person decides how to go on.";

    /// <summary>What a Land review's end says, at its own decision and at the judge's pause before its Fix.</summary>
    private const string LandReviewEndedSentence =
        "The Land loop's review ends here, and its open findings are left and recorded on the pull request. "
        + "The run goes on to the trial merge and land.";

    /// <summary>The reason a Check at its limit asks the person with.</summary>
    public static string CheckLimitReason(int limit) =>
        $"{RoundsOf(limit)} of fixes did not make the check pass.";

    /// <summary>The reason a review at its limit asks the person with, naming what it leaves open.</summary>
    public static string ReviewLimitReason(int limit, Run run)
    {
        var (open, _) = FindingsLedger.RequiredOpen(run);

        var left = open switch
        {
            0 => "no required finding is still open",
            1 => "1 required finding is still open",
            _ => $"{open} required findings are still open",
        };

        return $"{RoundsOf(limit)} of review did not reach a clean review, and {left}.";
    }

    /// <summary>
    /// Its limit is the judged Review's own MaxFixes, so a Review with none never adds a round. It
    /// also owns the review block's Check (ADR-013 §1): the limit of the block's test Fixes is that
    /// Check's own MaxFixes.
    /// </summary>
    public static readonly LoopForm Review = new()
    {
        Name = RunStepOrigin.ReviewLoop,
        Owns =
        [
            new StepMatch { Kind = RunStepKind.Review, Stage = RunStage.Review },
            new StepMatch
            {
                Kind = RunStepKind.Check,
                Stage = RunStage.Review,
                Origins = [RunStepOrigin.Workflow, RunStepOrigin.ReviewLoop],
                InBlock = true,
            },
            new StepMatch
            {
                Kind = RunStepKind.Edit,
                Stage = RunStage.Review,
                Origins = [RunStepOrigin.Workflow, RunStepOrigin.ReviewLoop],
            },
        ],
    };

    /// <summary>
    /// The limit of the Land loop when a run's step carries none: three, the number every automatic
    /// retry in this tool starts from (ADR-008 §3), and the settings' default.
    /// </summary>
    public const int DefaultLimit = 3;

    /// <summary>
    /// Its limit is the Land step's own MaxFixes, as the review block's is its Check's. Its steps
    /// always sit together directly before Land.
    /// </summary>
    public static readonly LoopForm Land = new()
    {
        Name = RunStepOrigin.LandLoop,
        Limit = DefaultLimit,
        Owns =
        [
            new StepMatch { Kind = RunStepKind.Edit, Origins = [RunStepOrigin.LandLoop] },
            new StepMatch { Kind = RunStepKind.Check, Origins = [RunStepOrigin.LandLoop] },
            new StepMatch
            {
                Kind = RunStepKind.Review,
                Stage = RunStage.Delivery,
                Origins = [RunStepOrigin.LandLoop],
            },
        ],
    };

    // After the forms it lists: declared above them, it would be filled with nulls.
    public static readonly IReadOnlyList<LoopForm> Forms = [Review, Land];

    /// <summary>
    /// Whether this step's ending ends a loop round, which is where the conflict judge looks after
    /// the round's one write (ADR-014 §2).
    /// </summary>
    /// <remarks>
    /// A Check is a round's end, whether the review block or the Land loop owns it. A Review is a
    /// round's end only when it carries a limit: one a review loop added, or one whose own limit
    /// starts it. The Land loop's reviewers carry the block's bound, so they end their round too. A
    /// Review with no limit outside a loop, a Fix, a Plan and an Edit end no round. A journey Review
    /// whose partner comes after it ends none either: the round ends with the second reviewer
    /// (ADR-013 §4). The run is the one after the step's write, so a sign-off Review that the very
    /// ending added is in it.
    /// </remarks>
    public static bool EndsARound(Run run, int position)
    {
        var step = run.Steps[position];

        return (step.Kind == RunStepKind.Check
                || (step.Kind == RunStepKind.Review
                    && (step.Origin == RunStepOrigin.ReviewLoop || step.MaxFixes is not null)))
            && !WaitsForItsPartner(run, position);
    }

    private static bool WaitsForItsPartner(Run run, int position) =>
        IsPairedReview(run.Steps[position])
        && RoleOf(run.Steps[position]) == ReviewerRole.Journey
        && PartnerOf(run, position) is { } partner
        && partner > position;

    /// <summary>Whether a step is a decision the tool inserted, recognised by its origin and not its name.</summary>
    public static bool IsDecision(RunStep step) =>
        step.Kind == RunStepKind.Approve
        && step.Origin != RunStepOrigin.Workflow;

    /// <summary>A decision's sentence once answered: its reason, then the choice's own ending.</summary>
    public static string AnsweredSentence(string reason, DecideAnswer answer) => reason + EndingOf(answer);

    private static string EndingOf(DecideAnswer? answer) => answer switch
    {
        DecideAnswer.ContinueWithFeedback => ContinueWithFeedbackEnding,
        DecideAnswer.ContinueWithoutResolution => ContinueWithoutResolutionEnding,
        _ => "",
    };

    /// <summary>The answers a decision offers, in the order the card shows them.</summary>
    /// <remarks>
    /// Every decision is answered with a Continue or Pause, each held file's Allow or Drop travelling
    /// beside the choice.
    /// </remarks>
    public static IReadOnlyList<DecideAnswer> ChoicesAt(RunStep step) =>
        [DecideAnswer.ContinueWithFeedback, DecideAnswer.ContinueWithoutResolution, DecideAnswer.Pause];

    /// <summary>
    /// The nearest step before a position that is not a pause outside a loop, or -1. The loops read
    /// the step a decision answers as the one before it, and a locked-files or judge's decision may
    /// sit between.
    /// </summary>
    public static int Before(Run run, int position)
    {
        var at = position - 1;

        while (at >= 0 && run.Steps[at].Origin is RunStepOrigin.LockedFiles or RunStepOrigin.ConflictJudge or RunStepOrigin.OutsideCard)
        {
            at--;
        }

        return at;
    }

    private static bool IsPauseOutsideALoop(RunStep step) =>
        step.Origin is RunStepOrigin.LockedFiles or RunStepOrigin.ConflictJudge or RunStepOrigin.OutsideCard;

    /// <summary>Every decision in a run, in order, with what a person reads and chose at each.</summary>
    public static IReadOnlyList<PauseFacts> PausesOf(Run run)
    {
        var pauses = new List<PauseFacts>();

        for (var position = 0; position < run.Steps.Count; position++)
        {
            var step = run.Steps[position];

            if (IsDecision(step))
            {
                pauses.Add(FactsOf(run, position, step));
            }
        }

        return pauses;
    }

    private static PauseFacts FactsOf(Run run, int position, RunStep step)
    {
        var waiting = run.CurrentPosition == position
            && step.State is RunStepState.Waiting or RunStepState.Paused;

        return new()
        {
            Position = position,
            Loop = step.EndedLoop ?? step.Origin,
            Round = step.Round,
            Reason = ReasonOf(step),
            Choices = ChoicesAt(step),
            Waiting = waiting,
            Answer = AnswerAt(step),
            IfContinuedWithoutResolution = waiting ? ContinuedWithoutResolution(run, position, step) : null,
            Concerns = ConcernsOf(step),
        };
    }

    /// <summary>
    /// Read from the same rule that applies the answer, so the sentence cannot drift from what the
    /// press does. It is written only where the answer is taken, so it never promises a move that
    /// would be refused.
    /// </summary>
    private static string? ContinuedWithoutResolution(Run run, int position, RunStep step)
    {
        var decided = AfterAnswer(run, position, DecideAnswer.ContinueWithoutResolution);

        if (decided.NotTakenWarning is not null)
        {
            return null;
        }

        var applied = decided.Change is null ? run : run.Applying(decided.Change);
        var next = applied.Steps.Skip(position + 1).FirstOrDefault(one => !one.State.IsDone());

#pragma warning disable CS8524 // An unnamed kind cannot reach here, but a new named one must be an error.
        var sentence = decided.Kind switch
        {
            LoopDecisionKind.Nothing => "Nothing is skipped and no loop ends.",
            LoopDecisionKind.EndedWithoutAPassingCheck when decided.Loop == RunStepOrigin.LandLoop =>
                "The run lands without a passing check, and the pull request will record that.",
            LoopDecisionKind.EndedWithoutAPassingCheck => EndsTheTests(next),
            LoopDecisionKind.EndedWithOpenFindings => EndsTheReviews(next),
            LoopDecisionKind.LandReviewEnded => LandReviewEndedSentence,
            LoopDecisionKind.LandedWithoutTheBase =>
                "The run lands without the base branch merged in, and the pull request will record that.",
            LoopDecisionKind.JudgeContinuedWithoutResolution => JudgeContinues(
                step,
                decided,
                next,
                run.Steps.Take(position).Any(one =>
                    IsLandReview(one) && one.State == RunStepState.Succeeded)),
            LoopDecisionKind.AsksThePerson => NotAnAnswer(decided),
            LoopDecisionKind.FixAndCheckAgain => NotAnAnswer(decided),
            LoopDecisionKind.CheckAgain => NotAnAnswer(decided),
            LoopDecisionKind.SecondReviewerSignsOff => NotAnAnswer(decided),
            LoopDecisionKind.ReviewAgain => NotAnAnswer(decided),
            LoopDecisionKind.BothReviewersAgain => NotAnAnswer(decided),
            LoopDecisionKind.FixAndBothReviewers => NotAnAnswer(decided),
            LoopDecisionKind.FixAndReviewAgain => NotAnAnswer(decided),
            LoopDecisionKind.CheckAgainAfterBlocked => NotAnAnswer(decided),
            LoopDecisionKind.FixAndCheckFromTheDecision => NotAnAnswer(decided),
            LoopDecisionKind.FixAndReviewFromTheDecision => NotAnAnswer(decided),
            LoopDecisionKind.FixAndBothReviewersFromTheDecision => NotAnAnswer(decided),
            LoopDecisionKind.ResolveAgain => NotAnAnswer(decided),
            LoopDecisionKind.JudgeFeedback => NotAnAnswer(decided),
            LoopDecisionKind.LandReviewsAdded => NotAnAnswer(decided),
            LoopDecisionKind.LandReviewFixAndCheck => NotAnAnswer(decided),
            LoopDecisionKind.LandReviewFixAndCheckFromTheDecision => NotAnAnswer(decided),
        };
#pragma warning restore CS8524

        if (step.Concerns?.Any(concern =>
                concern.Kind == PauseConcernKind.LockedFiles && concern.Answer is null) == true)
        {
            sentence += " Continue anyway is refused until each held file has its Allow or Drop.";
        }

        if (step.Concerns?.Any(concern =>
                concern.Kind == PauseConcernKind.OutsideCard && concern.Answer is null) == true)
        {
            sentence += " Continue anyway is refused until the card written by someone outside the "
                + "repository has its Allow or Drop.";
        }

        if (QuestionsOf(step).Any(concern => concern.Answer is null))
        {
            sentence += " The questions still open are recorded on the pull request as left open.";
        }

        return sentence;
    }

    private static string EndsTheTests(RunStep? next) =>
        "The tests end here, and the check that did not pass is left and recorded on the pull request. "
        + (next?.Kind == RunStepKind.Review
            ? "The reviews come next."
            : "The run goes on past the review block.");

    private static string EndsTheReviews(RunStep? next) =>
        "The review ends here, and its open findings are left and recorded on the pull request. "
        + (next?.Kind == RunStepKind.Check
            ? "The tests run once more first."
            : "The run goes on.");

    private static string JudgeContinues(RunStep step, LoopDecision decided, RunStep? next, bool landReviewRan)
    {
        if (decided.Change?.EndedLoop is not { } ended)
        {
            return "Nothing is skipped: the run carries on as Continue with feedback would, with no words."
                + NextStepAfter(next);
        }

        if (ended == RunStepOrigin.LandLoop)
        {
            if (decided.Change.ForTheLandReview == true)
            {
                // The same flag covers the pause before the reviewers, where no review has run, and
                // the pause before their Fix, where it has and its findings are what is left.
                return landReviewRan
                    ? LandReviewEndedSentence
                    : "The Land loop's review is skipped, and the run goes on to the trial merge and land.";
            }

            return decided.Change.ForACheck == true
                ? "The run lands without a passing check, and the pull request will record that."
                : "The run lands without the base branch merged in, and the pull request will record that.";
        }

        return ended == RunStepOrigin.ReviewLoop
            ? step.BlockPart == RunStepBlockPart.Tests ? EndsTheTests(next) : EndsTheReviews(next)
            : "Nothing is skipped and no loop ends.";
    }

    private static string NextStepAfter(RunStep? next) => next?.Kind switch
    {
        RunStepKind.Review => " The reviews come next.",
        RunStepKind.Check => " The tests come next.",
        RunStepKind.Land => " The run goes on to land.",
        RunStepKind.Edit => " A fix comes next.",
        RunStepKind.Plan => " The plan comes next.",
        RunStepKind.Prepare => " Preparation comes next.",
        RunStepKind.Approve => " Another pause comes next.",
        _ => "",
    };

    private static string NotAnAnswer(LoopDecision decided) =>
        throw new InvalidOperationException(
            $"Continue without resolution cannot decide {decided.Kind}.");

    /// <summary>
    /// The concerns a pause shows: the ones it stores, or one made from its own sentence otherwise.
    /// </summary>
    private static IReadOnlyList<PauseConcern> ConcernsOf(RunStep step) =>
        step.Concerns is { Count: > 0 } stored
            ? stored
            : [
                new PauseConcern
                {
                    Id = $"{step.Id}.1",
                    Kind = ConcernKindOf(step),
                    Sentence = ReasonOf(step),
                },
            ];

    /// <summary>
    /// The questions a pause asks, as <see cref="PausesOf"/> shows them: a reviewer's or the judge's
    /// concerns, never a loop's own reason or a held file, which the tool and the choice answer.
    /// </summary>
    public static IReadOnlyList<PauseConcern> QuestionsOf(RunStep step) =>
        [.. ConcernsOf(step).Where(concern =>
            concern.Kind is PauseConcernKind.ReviewerQuestion or PauseConcernKind.JudgeQuestion)];

    /// <summary>
    /// Whether a decision asks again what an earlier pause asked: a concern keeps the id its first
    /// pause gave it, so one that carries another step's id comes from there.
    /// </summary>
    public static bool IsAskedAgain(RunStep step) =>
        step.Concerns is { Count: > 0 } concerns
        && concerns.Any(concern => IdPrefix(concern) != step.Id.ToString(CultureInfo.InvariantCulture));

    /// <summary>
    /// The positions of the pauses a pause asks again from, oldest first: the first pause its
    /// concerns' ids name, and every pause between that and this one that carries one of those ids.
    /// </summary>
    public static IReadOnlyList<int> AskedAgainFrom(Run run, int position)
    {
        var step = run.Steps[position];
        var own = step.Id.ToString(CultureInfo.InvariantCulture);
        var firsts = (step.Concerns ?? [])
            .Select(IdPrefix)
            .Where(prefix => prefix != own)
            .ToHashSet(StringComparer.Ordinal);
        var first = Enumerable.Range(0, position).FirstOrDefault(
            at => firsts.Contains(run.Steps[at].Id.ToString(CultureInfo.InvariantCulture)),
            -1);

        if (first < 0)
        {
            return [];
        }

        return [.. Enumerable.Range(first, position - first)
            .Where(at => at == first
                || (IsDecision(run.Steps[at])
                    && IsPauseOutsideALoop(run.Steps[at])
                    && (run.Steps[at].Concerns ?? []).Any(concern => firsts.Contains(IdPrefix(concern)))))];
    }

    private static string IdPrefix(PauseConcern concern) => concern.Id.Split('.')[0];

    /// <summary>
    /// The concerns of a round with two reviewers' one decision: a reviewer's question each, in the
    /// order given, numbered from the decision's own id.
    /// </summary>
    public static IReadOnlyList<PauseConcern> ConcernsOfQuestions(int decision, IReadOnlyList<ReviewerFlag> asked) =>
        [.. asked.Select((question, index) => new PauseConcern
        {
            Id = $"{decision}.{index + 1}",
            Kind = PauseConcernKind.ReviewerQuestion,
            Sentence = $"{(question.Reviewer == ReviewerRole.Second ? "Second reviewer" : "Reviewer")}: "
                + $"{question.Flag.Category}: {question.Flag.Question}",
        })];

    /// <summary>The kind of the one concern a decision shows when it stores none of its own.</summary>
    public static PauseConcernKind ConcernKindOf(RunStep step) =>
        step.Origin == RunStepOrigin.LockedFiles
            ? PauseConcernKind.LockedFiles
            : step.Origin == RunStepOrigin.OutsideCard
                ? PauseConcernKind.OutsideCard
                : step.ReviewerQuestion
                    ? PauseConcernKind.ReviewerQuestion
                    : PauseConcernKind.LoopReason;

    private static string ReasonOf(RunStep step)
    {
        var answer = AnswerAt(step);
        var sentence = step.Detail ?? "";
        var ending = EndingOf(answer);

        if (answer == DecideAnswer.ContinueWithoutResolution
            && !sentence.EndsWith(ending, StringComparison.Ordinal))
        {
            ending = ContinueWithoutResolutionEndingStoredEarlier;
        }

        return TrimEnding(sentence, ending);
    }

    private static string TrimEnding(string sentence, string ending) =>
        ending.Length > 0 && sentence.EndsWith(ending, StringComparison.Ordinal)
            ? sentence[..^ending.Length]
            : sentence;

    /// <summary>The loop that decides what follows this step's ending, or null when none does.</summary>
    /// <remarks>
    /// Ownership is by step and not by the name a step carries: a Check in the review block belongs
    /// to the review loop, one the Land loop added belongs to the Land loop, and a Review the person
    /// wrote belongs to the review loop though it carries no loop name.
    /// </remarks>
    public static LoopForm? OwnerOf(RunStep step) =>
        Forms.FirstOrDefault(form => form.Owns.Any(match => match.Matches(step)));

    /// <summary>
    /// How many of a loop's rounds the run has had since that loop's last decision, so the bound
    /// counts from the decision rather than from the start.
    /// </summary>
    /// <remarks>
    /// Walks back from the position over the loop's own steps, and stops at the loop's own decision
    /// or at any step of another origin.
    /// </remarks>
    public static int RoundsSinceLastDecision(Run run, int position, RunStepOrigin loop)
    {
        var highest = 0;
        var decided = 0;

        for (var at = Math.Min(position, run.Steps.Count - 1); at >= 0; at--)
        {
            var step = run.Steps[at];

            if (IsPauseOutsideALoop(step))
            {
                continue;
            }

            if (step.Origin == loop)
            {
                if (step.Kind == RunStepKind.Approve)
                {
                    decided = step.Round ?? 0;

                    break;
                }

                highest = Math.Max(highest, step.Round ?? 0);
            }
            else
            {
                break;
            }
        }

        return Math.Max(0, highest - decided);
    }

    /// <summary>
    /// The steps of round <paramref name="round"/> + <paramref name="k"/> of a loop: with k = 1 the
    /// next round, a Fix then the step that judges it, or for the Land loop one Resolve; with k = 0
    /// the Land loop's Fix and Check. The Land loop's Check alone, after a BLOCKED answered with
    /// feedback, is built by CheckBeforeLand instead.
    /// </summary>
    /// <remarks>
    /// <paramref name="judgedPosition"/> is where copies are read from: the step being judged, the
    /// decision being answered, or Land. A Fix and a Check copy their agent, model, effort and point
    /// from the step of their kind before them (ADR-006). A journey Review copies the journey Review
    /// before it, which carries the run's pick or the agent its workflow step names, and a
    /// second-reviewer Review takes the run's second-reviewer pick. So whoever was chosen to fix and
    /// to review keeps doing so every round.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">The loop does not add steps for that k.</exception>
    /// <exception cref="InvalidOperationException">The run has no Review or Check to copy.</exception>
    public static IReadOnlyList<RunStep> AddSomeSteps(
        Run run,
        RunStepOrigin loop,
        int judgedPosition,
        int round,
        int k)
    {
        var next = round + k;

        switch (loop)
        {
            case RunStepOrigin.ReviewLoop when k == 1:
                return
                [
                    FixOf(run, judgedPosition, "Fix", loop, next),
                    JudgeOf(run, judgedPosition, RunStepKind.Review, loop, next),
                ];

            case RunStepOrigin.LandLoop when k == 1:
                return [FixOf(run, judgedPosition, "Resolve", loop, next)];

            case RunStepOrigin.LandLoop when k == 0:
                return
                [
                    FixOf(run, judgedPosition, "Fix", loop, next) with { ForACheck = true },
                    JudgeOf(run, judgedPosition, RunStepKind.Check, loop, next),
                ];

            default:
                throw new ArgumentOutOfRangeException(
                    nameof(k), k, $"The {loop} does not add steps with k = {k}.");
        }
    }

    /// <summary>
    /// The steps the review block adds, each carrying its part and the round given, and copying its
    /// agent, model, effort and point as <see cref="AddSomeSteps(Run, RunStepOrigin, int, int, int)"/> does.
    /// </summary>
    /// <remarks>
    /// The caller gives the round: a Fix and the step that judges it share one new number, and a
    /// Check alone takes the round of the step it follows (ADR-013 §4).
    /// </remarks>
    /// <exception cref="InvalidOperationException">The run has no Review or Check to copy.</exception>
    public static IReadOnlyList<RunStep> AddSomeSteps(
        Run run,
        int judgedPosition,
        BlockAddition addition,
        int round) =>
        addition switch
        {
            BlockAddition.TestRound =>
            [
                BlockFixOf(run, judgedPosition, RunStepBlockPart.Tests, round),
                BlockJudgeOf(run, judgedPosition, RunStepKind.Check, RunStepBlockPart.Tests, round),
            ],
            BlockAddition.CheckAlone =>
            [
                BlockJudgeOf(run, judgedPosition, RunStepKind.Check, RunStepBlockPart.Tests, round),
            ],
            BlockAddition.ReviewAlone =>
            [
                BlockJudgeOf(run, judgedPosition, RunStepKind.Review, RunStepBlockPart.Reviews, round),
            ],
            BlockAddition.ReviewRound =>
            [
                BlockFixOf(run, judgedPosition, RunStepBlockPart.Reviews, round),
                BlockJudgeOf(run, judgedPosition, RunStepKind.Review, RunStepBlockPart.Reviews, round),
            ],
            BlockAddition.SignOffRound =>
            [
                AddedReview(run, judgedPosition, ReviewerRole.Second, round),
            ],
            BlockAddition.ReviewRoundOfTwo =>
            [
                BlockFixOf(run, judgedPosition, RunStepBlockPart.Reviews, round),
                AddedReview(run, judgedPosition, ReviewerRole.Journey, round),
                AddedReview(run, judgedPosition, ReviewerRole.Second, round),
            ],
            BlockAddition.ReviewsOfTwo =>
            [
                AddedReview(run, judgedPosition, ReviewerRole.Journey, round),
                AddedReview(run, judgedPosition, ReviewerRole.Second, round),
            ],
            _ => throw new ArgumentOutOfRangeException(
                nameof(addition), addition, $"The review block does not add steps for {addition}."),
        };

    private static RunStep BlockFixOf(Run run, int position, RunStepBlockPart part, int round) =>
        FixOf(run, position, "Fix", Review.Name, round) with { BlockPart = part };

    private static RunStep BlockJudgeOf(
        Run run, int position, RunStepKind kind, RunStepBlockPart part, int round) =>
        JudgeOf(run, position, kind, Review.Name, round, ReviewerRole.Journey) with { BlockPart = part };

    /// <summary>
    /// The Review the loop adds for <paramref name="role"/> in <paramref name="round"/>, as a block
    /// Review. It takes its agent, model, effort and point from its own role's pick, never from the
    /// Review just before it (ADR-013 §4).
    /// </summary>
    /// <exception cref="InvalidOperationException">The run has no Review at or before the position.</exception>
    public static RunStep AddedReview(Run run, int position, ReviewerRole role, int round) =>
        JudgeOf(run, position, RunStepKind.Review, Review.Name, round, role) with
        {
            BlockPart = RunStepBlockPart.Reviews,
        };

    /// <summary>
    /// The position of a Review's partner: the nearest Review of the other role in the same pair,
    /// before or after it with no Fix and no Check between them, or null when there is none.
    /// </summary>
    public static int? PartnerOf(Run run, int position)
    {
        if (position < 0 || position >= run.Steps.Count || !IsPairedReview(run.Steps[position]))
        {
            return null;
        }

        var step = run.Steps[position];
        var role = RoleOf(step);
        int? before = null;
        int? after = null;

        for (var at = position - 1; at >= 0; at--)
        {
            var earlier = run.Steps[at];

            if (earlier.Kind is RunStepKind.Edit or RunStepKind.Check)
            {
                break;
            }

            if (InSamePair(step, earlier) && RoleOf(earlier) != role)
            {
                before = at;

                break;
            }
        }

        for (var at = position + 1; at < run.Steps.Count; at++)
        {
            var earlier = run.Steps[at];

            if (earlier.Kind is RunStepKind.Edit or RunStepKind.Check)
            {
                break;
            }

            if (InSamePair(step, earlier) && RoleOf(earlier) != role)
            {
                after = at;

                break;
            }
        }

        return (before, after) switch
        {
            ({ } left, { } right) => position - left <= right - position ? left : right,
            ({ } left, null) => left,
            _ => after,
        };
    }

    /// <summary>Whether two Reviews belong to the same pair: the block's, or the Land loop's of one round.</summary>
    private static bool InSamePair(RunStep step, RunStep other) =>
        IsBlockReview(step)
            ? IsBlockReview(other)
            : IsLandReview(step) && IsLandReview(other) && step.Round == other.Round;

    private static bool IsPairedReview(RunStep step) => IsBlockReview(step) || IsLandReview(step);

    private static bool IsLandReview(RunStep step) =>
        step is { Kind: RunStepKind.Review, Origin: RunStepOrigin.LandLoop, Stage: RunStage.Delivery };

    /// <summary>
    /// What the loop that owns an agent step decides once it has returned, before its ending is moved.
    /// </summary>
    /// <remarks>
    /// Called with the run as it stood when the step started: nothing between then and the write
    /// changes a position or a field the change copies, so deciding early gives the same list.
    /// </remarks>
    /// <para>
    /// A step whose commit held locked files adds no decision of its own: the files are asked in the
    /// run's next pause at one of the judge's moments, so the person answers once at a place.
    /// </para>
    public static LoopDecision AfterStepEnded(Run run, int position, AgentStepResult result)
    {
        var step = run.Steps[position];

        return OwnerOf(step)?.Name switch
        {
            RunStepOrigin.ReviewLoop when step.BlockPart is not null => AfterBlockStep(run, position, result),
            RunStepOrigin.ReviewLoop => AfterReviewStep(run, position, result),
            RunStepOrigin.LandLoop when step.Kind == RunStepKind.Review => AfterLandReview(run, position, result),
            RunStepOrigin.LandLoop when step.Kind == RunStepKind.Check => AfterLandCheck(run, position, result),
            RunStepOrigin.LandLoop when step.ForACheck == true => LoopDecision.NothingToDo,
            RunStepOrigin.LandLoop when step.ForTheLandReview == true => LoopDecision.NothingToDo,
            RunStepOrigin.LandLoop => AfterResolve(run, position, result),
            _ => LoopDecision.NothingToDo,
        };
    }

    /// <summary>Whether the trial merge is made before Land: always, but for one continued without resolution.</summary>
    /// <remarks>Land is always waiting when the walk reaches it, a retried one included (#270).</remarks>
    public static bool TriesBeforeLand(Run run) => !LandContinuedWithoutResolution(run);

    /// <summary>What the Land loop decides once the trial merge has said which files conflict.</summary>
    public static LoopDecision AfterTrial(Run run, IReadOnlyList<string> conflicted)
    {
        if (conflicted.Count == 0)
        {
            if (LandReviewsApply(run))
            {
                var landPosition = run.Steps.Count - 1;
                var round = LatestResolveRound(run);

                return new LoopDecision
                {
                    Loop = Land.Name,
                    Kind = LoopDecisionKind.LandReviewsAdded,
                    Outcome = LoopOutcome.Again,
                    Change = ChangeAfter(
                        run,
                        landPosition - 1,
                        RunStage.Delivery,
                        LandReviews(run, landPosition, round)),
                };
            }

            return new LoopDecision
            {
                Loop = Land.Name,
                Kind = LoopDecisionKind.Nothing,
                Outcome = LoopOutcome.Passes,
            };
        }

        var land = run.Steps.Count - 1;
        var limit = run.Steps[land].MaxFixes ?? Land.Limit!.Value;
        var highest = LatestResolveRound(run);

        // A Resolve stored before its trial's files were recorded has none, so it never repeats.
        if (run.Steps.LastOrDefault(IsResolve)?.ConflictedFiles is { Count: > 0 } earlier)
        {
            var repeated = earlier.Where(conflicted.Contains).Distinct().ToList();

            if (repeated.Count > 0)
            {
                return AsksThePersonAfter(
                    run,
                    land - 1,
                    Land.Name,
                    $"The base branch {run.BaseBranch} changed again and touched the same files the last "
                        + $"resolve fixed: {FileListText.FilesNamed(repeated)}.",
                    highest,
                    conflictedFiles: conflicted);
            }
        }

        if (RoundsSinceLastDecision(run, land - 1, Land.Name) < limit)
        {
            return new LoopDecision
            {
                Loop = Land.Name,
                Kind = LoopDecisionKind.Nothing,
                Outcome = LoopOutcome.Again,
                Change = ChangeAfter(
                    run,
                    land - 1,
                    RunStage.Delivery,
                    AddSomeSteps(run, Land.Name, land, highest, 1)
                        .Select(step => step with { ConflictedFiles = conflicted })
                        .ToList()),
            };
        }

        // The decision carries the round the loop really reached rather than the round of the step
        // before it, which may be a Check the loop inserted.
        return AsksThePersonAfter(
            run,
            land - 1,
            Land.Name,
            $"The branch still conflicts with {run.BaseBranch} after "
                + $"{RoundsOf(limit, sentenceCase: false)} of resolving it: {FileListText.FilesNamed(conflicted)}.",
            highest,
            conflictedFiles: conflicted);
    }

    /// <summary>What the loop that inserted a decision decides once a person's answer is sealed and moved.</summary>
    /// <remarks>
    /// Pause never reaches here: it rests the run rather than answering the loop. An answer the loop
    /// cannot take returns a warning and no change rather than throwing, so nothing more is written;
    /// the answer itself was already recorded with its move. Nothing a step's answer reaches should
    /// crash the run.
    /// </remarks>
    /// <param name="droppedFiles">The held files answered Drop at this decision.</param>
    /// <param name="openConcerns">
    /// The held-file concerns left unanswered, which the same write asks again in a new decision
    /// directly after this one.
    /// </param>
    public static LoopDecision AfterAnswer(
        Run run,
        int decision,
        DecideAnswer answer,
        IReadOnlyList<string>? droppedFiles = null,
        IReadOnlyList<PauseConcern>? openConcerns = null)
    {
        if (answer == DecideAnswer.Pause || !IsDecision(run.Steps[decision]))
        {
            return LoopDecision.NothingToDo;
        }

        if (!ChoicesAt(run.Steps[decision]).Contains(answer))
        {
            return NotTaken(run.Steps[decision].Origin, $"Run {{RunId}} was answered {answer}, which its decision does not offer.");
        }

        var decided = run.Steps[decision].Origin switch
        {
            RunStepOrigin.ReviewLoop when run.Steps[decision].BlockPart is not null =>
                AfterBlockAnswer(run, decision, answer),
            RunStepOrigin.ReviewLoop => AfterReviewAnswer(run, decision, answer),
            RunStepOrigin.LandLoop => AfterLandAnswer(run, decision, answer),
            RunStepOrigin.LockedFiles => AfterLockedFilesAnswer(run, decision, answer),
            RunStepOrigin.ConflictJudge => AfterConflictJudgeAnswer(run, decision, answer),
            _ => LoopDecision.NothingToDo,
        };

        return WithHeldFiles(run, decision, answer, decided, droppedFiles ?? [], openConcerns ?? []);
    }

    /// <summary>
    /// The answer's own change, with the held files it settles: unanswered ones asked again directly
    /// after the decision, and a Drop directly before Land given the Check that judges the restored
    /// files unless the answer already adds a step whose own Check or Review follows.
    /// </summary>
    private static LoopDecision WithHeldFiles(
        Run run,
        int decision,
        DecideAnswer answer,
        LoopDecision decided,
        IReadOnlyList<string> droppedFiles,
        IReadOnlyList<PauseConcern> openConcerns)
    {
        if (decided.NotTakenWarning is not null)
        {
            return decided;
        }

        var step = run.Steps[decision];
        var added = decided.Change?.Added.ToList() ?? [];
        var answerAddedAStep = added.Count > 0;
        var dropped = droppedFiles.Count > 0;

        if (openConcerns.Count > 0)
        {
            added.Insert(0, ReaskDecision(run, decision, openConcerns));
        }

        if (dropped && !answerAddedAStep && LandFollows(run, decision, decided.Change))
        {
            added.Add(CheckBeforeLand(run, decision));
        }

        if (added.Count == 0)
        {
            return decided;
        }

        var change = decided.Change is { } existing
            ? existing with { Added = added, AddsADecision = existing.AddsADecision || openConcerns.Count > 0 }
            : ChangeAfter(run, decision, step.Stage, added) with { Answer = answer };

        return decided with { Change = change };
    }

    /// <summary>The new decision a held file left unanswered is asked in, keeping the id it was first given.</summary>
    private static RunStep ReaskDecision(Run run, int decision, IReadOnlyList<PauseConcern> open)
    {
        var files = open
            .Select(concern => concern.File)
            .Where(file => file is { Length: > 0 })
            .Select(file => file!)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        return new RunStep
        {
            Name = DecisionName,
            Kind = RunStepKind.Approve,
            Performer = RunPerformer.Person,
            Stage = run.Steps[decision].Stage,
            Origin = RunStepOrigin.LockedFiles,
            Detail = $"This run still needs your Allow or Drop for {FileListText.FilesNamed(files)}. "
                + "Allow keeps the change; Drop puts back the version you last allowed, on the base as the run last merged it.",
            Concerns = [.. open.Select(concern => concern with { Answer = null })],
        };
    }

    /// <summary>
    /// Whether Land is the next step that survives the answer, a judge's decision passed over and a
    /// Land-loop step passed over only when the answer drops it.
    /// </summary>
    private static bool LandFollows(Run run, int decision, LoopChange? change)
    {
        var landsStepsDropped = change is { DropsTheLoopsWaitingSteps: true }
            && (change.EndedLoop ?? run.Steps[decision].Origin) == RunStepOrigin.LandLoop;

        for (var at = decision + 1; at < run.Steps.Count - 1; at++)
        {
            var step = run.Steps[at];

            if (step.Origin == RunStepOrigin.ConflictJudge)
            {
                continue;
            }

            if (step.Origin == RunStepOrigin.LandLoop && landsStepsDropped)
            {
                continue;
            }

            return false;
        }

        return true;
    }

    /// <summary>A held-files pause answered: the choice is recorded and no step is added.</summary>
    private static LoopDecision AfterLockedFilesAnswer(Run run, int decision, DecideAnswer answer) =>
        new()
        {
            Loop = RunStepOrigin.LockedFiles,
            Kind = LoopDecisionKind.Nothing,
            Outcome = LoopOutcome.Passes,
            Change = ChangeAfter(run, decision, run.Steps[decision].Stage, []) with { Answer = answer },
        };

    /// <summary>
    /// The judge's decision answered. Continue without resolution ends a loop only when the next step
    /// is one that loop added; before anything else it is feedback with no words, so no step the
    /// workflow placed is ever skipped. In the review block it ends the part of the step it held
    /// back, and the block goes on as it does after that part's own decision. A pause asked again
    /// ends no loop: the first answer already settled the loop's own reason (ADR-014, addendum of
    /// 2026-10-14).
    /// </summary>
    private static LoopDecision AfterConflictJudgeAnswer(Run run, int decision, DecideAnswer answer)
    {
        var step = run.Steps[decision];
        var next = decision + 1 < run.Steps.Count ? run.Steps[decision + 1] : null;

        if (answer == DecideAnswer.ContinueWithFeedback
            || next is null
            || next.Origin == RunStepOrigin.Workflow
            || IsAskedAgain(step))
        {
            return new LoopDecision
            {
                Loop = RunStepOrigin.ConflictJudge,
                Kind = answer == DecideAnswer.ContinueWithoutResolution
                    ? LoopDecisionKind.JudgeContinuedWithoutResolution
                    : LoopDecisionKind.JudgeFeedback,
                Outcome = LoopOutcome.Passes,
                Change = ChangeAfter(run, decision, step.Stage, []) with { Answer = answer },
            };
        }

        var ended = next.Origin;
        var forACheck = ended == RunStepOrigin.LandLoop && next.ForACheck == true;
        var forTheLandReview = ended == RunStepOrigin.LandLoop
            && (next.Kind == RunStepKind.Review || next.ForTheLandReview == true);

        IReadOnlyList<RunStep> added = ended == RunStepOrigin.ReviewLoop && step.BlockPart is { } part
            ? FollowOnAfterEnding(run, decision, part)
            : [];

        return new LoopDecision
        {
            Loop = RunStepOrigin.ConflictJudge,
            Kind = answer == DecideAnswer.ContinueWithoutResolution
                ? LoopDecisionKind.JudgeContinuedWithoutResolution
                : LoopDecisionKind.JudgeFeedback,
            Outcome = LoopOutcome.Passes,
            Change = ChangeAfter(run, decision, next.Stage, added) with
            {
                Answer = answer,
                DropsTheLoopsWaitingSteps = true,
                EndedLoop = ended,
                ForACheck = forACheck ? true : null,
                ForTheLandReview = forTheLandReview ? true : null,
            },
        };
    }

    /// <summary>
    /// The one place the Land loop's Check is built: after a Resolve, after a Drop directly before
    /// Land, and after a blocked Land-loop Check.
    /// </summary>
    private static RunStep CheckBeforeLand(Run run, int position)
    {
        var check = run.Steps.Take(position).LastOrDefault(step => step.Kind == RunStepKind.Check);

        return new RunStep
        {
            Name = check?.Name ?? "Check",
            Kind = RunStepKind.Check,
            Performer = RunPerformer.Agent,
            Agent = check?.Agent,
            Model = check?.Model,
            Effort = check?.Effort,
            CompactAt = check?.CompactAt,
            MaxFixes = check?.MaxFixes,
            Origin = RunStepOrigin.LandLoop,
            Round = LatestResolveRound(run),
        };
    }

    /// <summary>
    /// Whether the person at the last Land-loop conflict decision chose Continue without resolution,
    /// and no Resolve has run since.
    /// </summary>
    /// <remarks>
    /// Continue with feedback at the decision inserts a Resolve, and from then on the run tries the
    /// base merge again rather than landing unchecked.
    /// </remarks>
    public static bool LandContinuedWithoutResolution(Run run) =>
        PausesOf(run).LastOrDefault(pause =>
                pause.Loop == RunStepOrigin.LandLoop
                && run.Steps[pause.Position].ForACheck != true
                && run.Steps[pause.Position].ForTheLandReview != true)
            is { Answer: DecideAnswer.ContinueWithoutResolution } landed
        && !run.Steps.Skip(landed.Position + 1).Any(IsResolve);

    /// <summary>The answer a person gave at this decision, or null when it has none.</summary>
    public static DecideAnswer? AnswerAt(RunStep step) => step.Decision;

    /// <summary>Whether a step that ended with this verdict is moved as "fix requested": a Check that said FAIL or BLOCKED.</summary>
    public static bool EndsAsFixRequested(RunStep step, CheckVerdict? verdict) =>
        step.Kind == RunStepKind.Check && verdict is CheckVerdict.Fail or CheckVerdict.Blocked;

    /// <summary>
    /// The order every loop judges a failing Check with: a pass, a block, the caller's own stop, the
    /// limit, then a Fix and the Check again.
    /// </summary>
    /// <param name="pass">What a Check that did not fail does; called only then.</param>
    /// <param name="ask">The decision a stop makes, from the reason it gives the person.</param>
    /// <param name="add">The steps a Fix adds; called only when the loop goes again.</param>
    private static LoopDecision AfterFailingCheck(
        Run run,
        int position,
        AgentStepResult result,
        RunStepOrigin loop,
        int limit,
        int fixes,
        string? extraStop,
        Func<LoopDecision> pass,
        Func<string, LoopDecision> ask,
        Func<IReadOnlyList<RunStep>> add,
        RunStage stage)
    {
        var step = run.Steps[position];

        if (!EndsAsFixRequested(step, result.CheckVerdict))
        {
            return pass();
        }

        // A blocked Check runs no Fix, because the agent cannot fix the machine.
        if (result.CheckVerdict == CheckVerdict.Blocked)
        {
            return ask(CheckBlockedReason);
        }

        if (extraStop is not null)
        {
            return ask(extraStop);
        }

        if (fixes >= limit)
        {
            return ask(CheckLimitReason(limit));
        }

        return new LoopDecision
        {
            Loop = loop,
            Kind = LoopDecisionKind.FixAndCheckAgain,
            Outcome = LoopOutcome.Again,
            EndsAsFixRequested = true,
            SentenceAdded = $"A fix and another {step.Name.ToLowerInvariant()} follow.",
            Change = ChangeAfter(run, position, stage, add()),
        };
    }

    private static LoopDecision AfterReviewStep(Run run, int position, AgentStepResult result)
    {
        var step = run.Steps[position];
        var loop = Review.Name;

        // A step that did not succeed has no flag, no findings and no verdict to read.
        if (!result.Succeeded)
        {
            return new LoopDecision { Loop = loop, Kind = LoopDecisionKind.Nothing, Outcome = LoopOutcome.Passes };
        }

        // Only a running review loop pauses: the workflow Review that starts one, with a bound, or a
        // step the loop inserted. A Review with no bound starts no loop, and a workflow step in the
        // Review stage is not the loop's, so a flag from either is the run's own.
        if (step.Origin != RunStepOrigin.ReviewLoop && step.MaxFixes is null)
        {
            return new LoopDecision { Loop = loop, Kind = LoopDecisionKind.Nothing, Outcome = LoopOutcome.Passes };
        }

        // Asking the person wins over going again, so a flag is read first.
        if (result.Flag is { } flag)
        {
            return AsksThePersonAfter(
                run, position, loop, $"{flag.Category}: {flag.Question}", reviewerQuestion: true);
        }

        if (step.MaxFixes is not { } bound)
        {
            return new LoopDecision { Loop = loop, Kind = LoopDecisionKind.Nothing, Outcome = LoopOutcome.Passes };
        }

        // The review is judged with its own presses applied, so a finding it has just raised counts.
        var judged = run.Recording(position, null, null, verdict: result.Verdict, findings: result.Findings);

        // A verdict that does not go round is still no clean review while a finding the level fixes
        // is open, so the loop goes on as the block's does.
        if (IsClean(judged, position))
        {
            return new LoopDecision { Loop = loop, Kind = LoopDecisionKind.Nothing, Outcome = LoopOutcome.Passes };
        }

        // Reaching the bound stops the loop at a Decide step rather than failing the run (#165):
        // the draft stays open, and nothing after the Review is drawn as skipped.
        if (RoundsSinceLastDecision(run, position, loop) >= bound)
        {
            return ReviewLevels.Of(run).Fixes.Contains(FindingBucket.Nit) && CleanApartFromNits(judged, position)
                ? LeftOnlyNits(loop)
                : AsksThePersonAfter(run, position, loop, ReviewLimitReason(bound, judged));
        }

        return new LoopDecision
        {
            Loop = loop,
            Kind = LoopDecisionKind.FixAndReviewAgain,
            Outcome = LoopOutcome.Again,
            Change = ChangeAfter(
                run,
                position,
                RunStage.Review,
                AddSomeSteps(run, loop, position, step.RoundIn(loop), 1)),
        };
    }

    /// <summary>
    /// What the review loop decides once a step of the review block has returned (ADR-013 §1): the
    /// tests first, then the reviews, then the tests again if the reviews changed the code.
    /// </summary>
    /// <remarks>
    /// Reads each step's part and never its kind or round, because the stored rounds are one sequence
    /// across the block and tell nothing of which part a step is in (ADR-013 §4).
    /// </remarks>
    private static LoopDecision AfterBlockStep(Run run, int position, AgentStepResult result) =>
        run.Steps[position].Kind == RunStepKind.Check
            ? AfterBlockCheck(run, position, result)
            : AfterBlockReviewOrFix(run, position, result);

    private static LoopDecision AfterBlockCheck(Run run, int position, AgentStepResult result)
    {
        var step = run.Steps[position];
        var loop = Review.Name;
        var limit = step.MaxFixes ?? DefaultLimit;

        return AfterFailingCheck(
            run,
            position,
            result,
            loop,
            limit,
            TestFixesInARow(run, position),
            null,
            () =>
            {
                // Passed, or finished with no answer, which ends the run. A Review is added only when
                // the reviews begin again after a return to the tests.
                if (!result.Succeeded || !ReviewsBeginAgain(run, position))
                {
                    return new LoopDecision
                    {
                        Loop = loop,
                        Kind = LoopDecisionKind.Nothing,
                        Outcome = LoopOutcome.Passes,
                    };
                }

                var addition = ReviewsBeginAddition(run);

                return new LoopDecision
                {
                    Loop = loop,
                    Kind = addition == BlockAddition.ReviewAlone
                        ? LoopDecisionKind.ReviewAgain
                        : LoopDecisionKind.BothReviewersAgain,
                    Outcome = LoopOutcome.Again,
                    Change = ChangeAfter(
                        run,
                        position,
                        RunStage.Review,
                        AddSomeSteps(run, position, addition, HighestBlockRound(run) + 1)),
                };
            },
            reason => CheckDecidesAfter(run, position, loop, reason, blockPart: RunStepBlockPart.Tests),
            () => AddSomeSteps(run, position, BlockAddition.TestRound, HighestBlockRound(run) + 1),
            RunStage.Review);
    }

    private static LoopDecision AfterBlockReviewOrFix(Run run, int position, AgentStepResult result)
    {
        var step = run.Steps[position];
        var loop = Review.Name;
        var part = step.BlockPart!.Value;

        // A step that did not succeed has no flag, no findings and no verdict to read.
        if (!result.Succeeded)
        {
            return new LoopDecision { Loop = loop, Kind = LoopDecisionKind.Nothing, Outcome = LoopOutcome.Passes };
        }

        // A Review with no bound starts no loop, as outside the block.
        if (step.Origin != RunStepOrigin.ReviewLoop && step.MaxFixes is null)
        {
            return new LoopDecision { Loop = loop, Kind = LoopDecisionKind.Nothing, Outcome = LoopOutcome.Passes };
        }

        if (step.Kind != RunStepKind.Review)
        {
            return result.Flag is { } fixFlag
                ? AsksThePersonAfter(
                    run, position, loop, $"{fixFlag.Category}: {fixFlag.Question}", reviewerQuestion: true, blockPart: part)
                : new LoopDecision { Loop = loop, Kind = LoopDecisionKind.Nothing, Outcome = LoopOutcome.Passes };
        }

        // The review is judged with its own presses applied, so a finding it answered or raised again
        // counts before the step is written.
        var judged = run.Recording(position, null, null, verdict: result.Verdict, findings: result.Findings);

        return RoleOf(step) == ReviewerRole.Second
            ? AfterSecondReviewer(run, judged, position, result)
            : AfterJourneyReview(run, judged, position, result);
    }

    private static LoopDecision AfterJourneyReview(Run run, Run judged, int position, AgentStepResult result)
    {
        var step = run.Steps[position];
        var loop = Review.Name;
        var part = step.BlockPart!.Value;
        var level = ReviewLevels.Of(run);

        // The round is judged once its second reviewer has ended.
        if (WaitsForItsPartner(run, position))
        {
            return new LoopDecision { Loop = loop, Kind = LoopDecisionKind.Nothing, Outcome = LoopOutcome.Passes };
        }

        // Asking the person wins over going again, so a flag is read first.
        if (result.Flag is { } flag)
        {
            return AsksThePersonAfter(
                run, position, loop, $"{flag.Category}: {flag.Question}", reviewerQuestion: true, blockPart: part);
        }

        if (IsClean(judged, position))
        {
            return level.SignsOffWithTwo
                ? new LoopDecision
                {
                    Loop = loop,
                    Kind = LoopDecisionKind.SecondReviewerSignsOff,
                    Outcome = LoopOutcome.Again,
                    Change = ChangeAfter(
                        run,
                        position,
                        RunStage.Review,
                        AddSomeSteps(run, position, BlockAddition.SignOffRound, step.Round ?? 0)),
                }
                : SignedOff(run, position);
        }

        if (step.MaxFixes is not { } bound)
        {
            return SignedOff(run, position);
        }

        if (ReviewFixesSinceDecision(run, position) >= bound)
        {
            return level.Fixes.Contains(FindingBucket.Nit) && CleanApartFromNits(judged, position)
                ? SignedOff(run, position) with { LeftNitsAtCutoff = true }
                : AsksThePersonAfter(
                    run, position, loop, ReviewLimitReason(bound, judged), blockPart: part);
        }

        var secondJoins = HadSecondReviewer(run)
            || (level.SecondReviewerAfter is { } after && JourneyReviewsCounted(run, position) >= after);

        return new LoopDecision
        {
            Loop = loop,
            Kind = secondJoins ? LoopDecisionKind.FixAndBothReviewers : LoopDecisionKind.FixAndReviewAgain,
            Outcome = LoopOutcome.Again,
            Change = ChangeAfter(
                run,
                position,
                RunStage.Review,
                AddSomeSteps(
                    run,
                    position,
                    secondJoins ? BlockAddition.ReviewRoundOfTwo : BlockAddition.ReviewRound,
                    HighestBlockRound(run) + 1)),
        };
    }

    /// <summary>
    /// A round with two reviewers judged once the second has ended (ADR-013 §4, §5): a flag from
    /// either, then both clean, then the round limit, and otherwise one Fix and both again. In a
    /// sign-off round the partner is the clean journey Review before it.
    /// </summary>
    private static LoopDecision AfterSecondReviewer(Run run, Run judged, int position, AgentStepResult result)
    {
        var step = run.Steps[position];
        var loop = Review.Name;
        var part = step.BlockPart!.Value;
        var level = ReviewLevels.Of(run);
        int? journey = PartnerOf(run, position) is { } partner && partner < position ? partner : null;

        var asked = new List<ReviewerFlag>();

        if (journey is { } earlier && run.Steps[earlier].Flag is { } journeyFlag)
        {
            asked.Add(new ReviewerFlag(ReviewerRole.Journey, journeyFlag));
        }

        if (result.Flag is { } secondFlag)
        {
            asked.Add(new ReviewerFlag(ReviewerRole.Second, secondFlag));
        }

        if (asked.Count > 0)
        {
            return AsksThePersonAfter(
                    run, position, loop, ReviewersAskSentence, reviewerQuestion: true, blockPart: part) with
            {
                ReviewerQuestions = asked,
            };
        }

        if ((journey is not { } reviewed || IsClean(judged, reviewed)) && IsClean(judged, position))
        {
            return SignedOff(run, position);
        }

        // A Review with no bound ends the reviews, as the journey reviewer's does. One the loop adds
        // always copies the bound of the Review it follows, so this is only a hand-built or old run.
        if (step.MaxFixes is not { } bound)
        {
            return SignedOff(run, position);
        }

        if (ReviewFixesSinceDecision(run, position) >= bound)
        {
            return level.Fixes.Contains(FindingBucket.Nit)
                && (journey is not { } reviewedEarlier || CleanApartFromNits(judged, reviewedEarlier))
                && CleanApartFromNits(judged, position)
                    ? SignedOff(run, position) with { LeftNitsAtCutoff = true }
                    : AsksThePersonAfter(
                        run, position, loop, ReviewLimitReason(bound, judged), blockPart: part);
        }

        return new LoopDecision
        {
            Loop = loop,
            Kind = LoopDecisionKind.FixAndBothReviewers,
            Outcome = LoopOutcome.Again,
            Change = ChangeAfter(
                run,
                position,
                RunStage.Review,
                AddSomeSteps(run, position, BlockAddition.ReviewRoundOfTwo, HighestBlockRound(run) + 1)),
        };
    }

    /// <summary>
    /// Whether the Review at <paramref name="position"/> is clean (ADR-013 §2, §4): its verdict does
    /// not send the loop round, none of its own findings is open in a bucket the level fixes in the
    /// ledger after it, and neither is any it raised again, whoever raised it first. The run must
    /// carry the step's presses.
    /// </summary>
    private static bool IsClean(Run run, int position) =>
        IsCleanIn(run, position, ReviewLevels.Of(run).Fixes);

    /// <summary>Whether the Review is clean if only the buckets given count, the Nit cutoff's own check.</summary>
    private static bool CleanApartFromNits(Run run, int position) =>
        IsCleanIn(run, position, [.. ReviewLevels.Of(run).Fixes.Where(bucket => bucket != FindingBucket.Nit)]);

    private static bool IsCleanIn(Run run, int position, IReadOnlyList<FindingBucket> fixes)
    {
        var step = run.Steps[position];
        var level = ReviewLevels.Of(run);

        if (level.GoesRoundOn(step.ReviewVerdict))
        {
            return false;
        }

        var role = RoleOf(step);
        var raisedAgain = (step.Findings?.Reports ?? [])
            .Where(report => report.RaisedAgain && report.Id is not null)
            .Select(report => report.Id!)
            .ToHashSet(StringComparer.Ordinal);

        return !FindingsLedger.After(run, position).Any(finding =>
            finding.Status is FindingStatus.Open or FindingStatus.ClaimedFixed
            && fixes.Contains(finding.Bucket)
            && ((finding.RaisedByKind == RunStepKind.Review && finding.RaisedByRole == role)
                || raisedAgain.Contains(finding.Id)));
    }

    /// <summary>A non-block Review that stops at its limit with only Nits open passes, leaving them for the pull request.</summary>
    private static LoopDecision LeftOnlyNits(RunStepOrigin loop) =>
        new()
        {
            Loop = loop,
            Kind = LoopDecisionKind.Nothing,
            Outcome = LoopOutcome.Passes,
            LeftNitsAtCutoff = true,
        };

    private static bool HadSecondReviewer(Run run) =>
        run.Steps.Any(step => IsBlockReview(step) && RoleOf(step) == ReviewerRole.Second);

    /// <summary>
    /// The journey reviewer's Reviews of the block that have succeeded, plus the one at
    /// <paramref name="position"/>, which is still running in the run the decision is handed.
    /// </summary>
    private static int JourneyReviewsCounted(Run run, int position) =>
        1 + JourneyReviewsSucceededBefore(run, position);

    private static int JourneyReviewsSucceededBefore(Run run, int position) =>
        run.Steps
            .Take(position)
            .Count(step => IsBlockReview(step)
                && RoleOf(step) == ReviewerRole.Journey
                && step.State == RunStepState.Succeeded);

    private static BlockAddition ReviewsBeginAddition(Run run) =>
        HadSecondReviewer(run) ? BlockAddition.ReviewsOfTwo : BlockAddition.ReviewAlone;

    // A pause on the review that reached the level's count must not push the second reviewer
    // one round late, so a decision's answer counts the Reviews before it as the count does.
    private static BlockAddition ReviewRoundAddition(Run run, int decision) =>
        HadSecondReviewer(run)
        || (ReviewLevels.Of(run).SecondReviewerAfter is { } after && JourneyReviewsSucceededBefore(run, decision) >= after)
            ? BlockAddition.ReviewRoundOfTwo
            : BlockAddition.ReviewRound;

    /// <summary>
    /// The sign-off: the block is done unless a Fix came after the Check last passed, when the Check
    /// runs again, taking the sign-off's round. Not after the tests ended without resolution.
    /// </summary>
    private static LoopDecision SignedOff(Run run, int position)
    {
        var loop = Review.Name;

        if (PartEnded(run, RunStepBlockPart.Tests) || !FixCameAfterTheCheckPassed(run, position))
        {
            return new LoopDecision { Loop = loop, Kind = LoopDecisionKind.Nothing, Outcome = LoopOutcome.Passes };
        }

        return new LoopDecision
        {
            Loop = loop,
            Kind = LoopDecisionKind.CheckAgain,
            Outcome = LoopOutcome.Again,
            Change = ChangeAfter(
                run,
                position,
                RunStage.Review,
                AddSomeSteps(run, position, BlockAddition.CheckAlone, run.Steps[position].Round ?? 0)),
        };
    }

    /// <summary>
    /// A decision of the review block answered. Continue with feedback grants the part it was asked in
    /// a fresh count; Continue without resolution ends that part for good, and the block goes on to
    /// what the other part still owes.
    /// </summary>
    private static LoopDecision AfterBlockAnswer(Run run, int decision, DecideAnswer answer)
    {
        var loop = Review.Name;
        var step = run.Steps[decision];
        var part = step.BlockPart!.Value;

        if (answer == DecideAnswer.ContinueWithoutResolution)
        {
            return Answered(
                run,
                decision,
                loop,
                part == RunStepBlockPart.Tests
                    ? LoopDecisionKind.EndedWithoutAPassingCheck
                    : LoopDecisionKind.EndedWithOpenFindings,
                answer,
                step.Stage,
                FollowOnAfterEnding(run, decision, part));
        }

        var before = Before(run, decision);

        if (part == RunStepBlockPart.Reviews)
        {
            if (!run.Steps.Take(decision).Any(earlier => earlier.Kind == RunStepKind.Review))
            {
                return NotTaken(loop, "Run {RunId} carried on from a decision with no review before it to answer.");
            }

            // The waiting Review a Fix's decision left behind is dropped with the answer, and the
            // fresh round takes its place.
            var addition = ReviewRoundAddition(run, decision);

            return Answered(
                run,
                decision,
                loop,
                addition == BlockAddition.ReviewRoundOfTwo
                    ? LoopDecisionKind.FixAndBothReviewersFromTheDecision
                    : LoopDecisionKind.FixAndReviewFromTheDecision,
                answer,
                RunStage.Review,
                AddSomeSteps(run, decision, addition, HighestBlockRound(run) + 1));
        }

        if (before < 0 || run.Steps[before].Kind is not (RunStepKind.Check or RunStepKind.Edit))
        {
            return NotTaken(loop, "Run {RunId} carried on from a check decision with no check before it to answer.");
        }

        // A blocked Check runs no Fix: it runs again alone, keeping the decision's round.
        if (run.Steps[before] is { Kind: RunStepKind.Check, CheckVerdict: CheckVerdict.Blocked })
        {
            return Answered(
                run,
                decision,
                loop,
                LoopDecisionKind.CheckAgainAfterBlocked,
                answer,
                RunStage.Review,
                AddSomeSteps(run, decision, BlockAddition.CheckAlone, step.Round ?? 0));
        }

        return Answered(
            run,
            decision,
            loop,
            LoopDecisionKind.FixAndCheckFromTheDecision,
            answer,
            RunStage.Review,
            AddSomeSteps(run, decision, BlockAddition.TestRound, HighestBlockRound(run) + 1));
    }

    /// <summary>
    /// What the block adds once <paramref name="ended"/> has been ended without resolution at the
    /// decision at <paramref name="decision"/>: after the tests, a Review alone if the reviews begin
    /// again; after the reviews, the Check alone if a Fix came after it last passed. Nothing when
    /// the other part has ended too, or has nothing left to do.
    /// </summary>
    private static IReadOnlyList<RunStep> FollowOnAfterEnding(Run run, int decision, RunStepBlockPart ended)
    {
        if (ended == RunStepBlockPart.Tests)
        {
            return ReviewsBeginAgain(run, decision)
                ? AddSomeSteps(run, decision, ReviewsBeginAddition(run), HighestBlockRound(run) + 1)
                : [];
        }

        if (PartEnded(run, RunStepBlockPart.Tests) || !FixCameAfterTheCheckPassed(run, decision))
        {
            return [];
        }

        // A judge's decision carries no round of its own, so the Check takes that of the step it
        // follows.
        var before = Before(run, decision);
        var round = run.Steps[decision].Round ?? (before >= 0 ? run.Steps[before].Round : null) ?? 0;

        return AddSomeSteps(run, decision, BlockAddition.CheckAlone, round);
    }

    /// <summary>The part a decision ended by being answered Continue without resolution, or null when it ended none.</summary>
    /// <remarks>
    /// Read from the stored decision and its part, never from the step beside it, so a judge's
    /// decision before a step the workflow placed, which carries none, ends nothing.
    /// </remarks>
    public static RunStepBlockPart? PartEndedBy(RunStep decision) =>
        IsDecision(decision)
        && AnswerAt(decision) == DecideAnswer.ContinueWithoutResolution
        && (decision.Origin == RunStepOrigin.ReviewLoop || decision.EndedLoop == RunStepOrigin.ReviewLoop)
            ? decision.BlockPart
            : null;

    /// <summary>Whether a run is one of the review block: some step carries a part.</summary>
    public static bool IsBlockRun(Run run) => run.Steps.Any(step => step.BlockPart is not null);

    /// <summary>Whether a person continued without resolution in this part, so the block never goes back to it.</summary>
    public static bool PartEnded(Run run, RunStepBlockPart part) => run.Steps.Any(step => PartEndedBy(step) == part);

    /// <summary>
    /// Whether a review follows a Fix: a test Fix of the block whose reviews have not ended, or the
    /// Land loop's Fix under Exhaustive while its one review of that change is still to come.
    /// </summary>
    public static bool ReviewFollows(Run run, RunStep fix) =>
        (fix.BlockPart == RunStepBlockPart.Tests && !PartEnded(run, RunStepBlockPart.Reviews))
        || (fix.Origin == RunStepOrigin.LandLoop && LandReviewStillToCome(run));

    /// <summary>Whether the Land loop's change has its one review still to come (ADR-013 §10).</summary>
    private static bool LandReviewStillToCome(Run run) =>
        ReviewLevels.Of(run).ReviewsLandChange
        && IsBlockRun(run)
        && run.Steps.Any(step => step is { Kind: RunStepKind.Review, BlockPart: not null })
        && !run.Steps.Concat(run.DroppedSteps).Any(step => step is
        {
            Kind: RunStepKind.Review,
            Origin: RunStepOrigin.LandLoop,
        });

    /// <summary>
    /// Whether a Fix of the block succeeded after the Check last passed, walking back from the
    /// position. A Fix that changed nothing and said why counts too.
    /// </summary>
    private static bool FixCameAfterTheCheckPassed(Run run, int position)
    {
        for (var at = position - 1; at >= 0; at--)
        {
            var step = run.Steps[at];

            if (step is { Kind: RunStepKind.Edit, BlockPart: not null, State: RunStepState.Succeeded })
            {
                return true;
            }

            if (step is { Kind: RunStepKind.Check, BlockPart: not null, State: RunStepState.Succeeded })
            {
                return false;
            }
        }

        return false;
    }

    /// <summary>
    /// Whether the reviews begin again after a return to the tests: a Review of the block has already
    /// succeeded, a test Fix came after it, and the reviews have not ended. Otherwise the Review the
    /// workflow placed is still waiting, or the reviews are done.
    /// </summary>
    private static bool ReviewsBeginAgain(Run run, int position)
    {
        if (PartEnded(run, RunStepBlockPart.Reviews))
        {
            return false;
        }

        var testFix = false;

        for (var at = position - 1; at >= 0; at--)
        {
            var step = run.Steps[at];

            if (step is { Kind: RunStepKind.Review, BlockPart: not null, State: RunStepState.Succeeded })
            {
                return testFix;
            }

            if (step is { Kind: RunStepKind.Edit, BlockPart: RunStepBlockPart.Tests, State: RunStepState.Succeeded })
            {
                testFix = true;
            }
        }

        return false;
    }

    /// <summary>
    /// How many test Fixes the run has had in a row, walking back over the tests part and stopping at
    /// a step of the reviews or at the tests part's own last decision. A judge's or locked-files
    /// decision is passed over, so it restarts no count.
    /// </summary>
    private static int TestFixesInARow(Run run, int position)
    {
        var fixes = 0;

        for (var at = position; at >= 0; at--)
        {
            var step = run.Steps[at];

            if (IsPauseOutsideALoop(step))
            {
                continue;
            }

            if (step.BlockPart != RunStepBlockPart.Tests || step.Kind == RunStepKind.Approve)
            {
                break;
            }

            if (step.Kind == RunStepKind.Edit)
            {
                fixes++;
            }
        }

        return fixes;
    }

    /// <summary>
    /// How many review Fixes the run has had since the reviews part's own last decision. The tests
    /// part's steps are passed over, so they neither count nor restart it.
    /// </summary>
    private static int ReviewFixesSinceDecision(Run run, int position)
    {
        var fixes = 0;

        for (var at = position; at >= 0; at--)
        {
            var step = run.Steps[at];

            if (IsPauseOutsideALoop(step) || step.BlockPart == RunStepBlockPart.Tests)
            {
                continue;
            }

            if (step.BlockPart != RunStepBlockPart.Reviews || step.Kind == RunStepKind.Approve)
            {
                break;
            }

            if (step.Kind == RunStepKind.Edit)
            {
                fixes++;
            }
        }

        return fixes;
    }

    /// <summary>The highest round any step of the block carries; a step the workflow placed is round 0.</summary>
    private static int HighestBlockRound(Run run) =>
        run.Steps
            .Where(step => step.BlockPart is not null)
            .Select(step => step.Round ?? 0)
            .DefaultIfEmpty(0)
            .Max();

    private static LoopDecision AfterResolve(Run run, int position, AgentStepResult result)
    {
        var loop = Land.Name;

        if (!result.Succeeded)
        {
            return new LoopDecision { Loop = loop, Kind = LoopDecisionKind.Nothing, Outcome = LoopOutcome.Passes };
        }

        // Added only once the Resolve has succeeded: the Land loop then takes its FAIL or BLOCKED
        // with its own Check rule.
        return new LoopDecision
        {
            Loop = loop,
            Kind = LoopDecisionKind.Nothing,
            Outcome = LoopOutcome.Passes,
            Change = ChangeAfter(run, position, RunStage.Delivery, [CheckBeforeLand(run, position)]),
        };
    }

    /// <summary>What the Land loop decides once its two reviewers have ended.</summary>
    /// <remarks>
    /// Modeled on the review block's round with two reviewers, but with one round only: a flag from
    /// either reviewer asks the person once, both clean goes on to Land, and anything else adds one
    /// Fix and the Land loop's Check. Nothing after that is reviewed again (ADR-013 §10).
    /// </remarks>
    private static LoopDecision AfterLandReview(Run run, int position, AgentStepResult result)
    {
        var step = run.Steps[position];
        var loop = Land.Name;

        if (!result.Succeeded)
        {
            return new LoopDecision { Loop = loop, Kind = LoopDecisionKind.Nothing, Outcome = LoopOutcome.Passes };
        }

        var partner = PartnerOf(run, position);

        if (partner is { } other && run.Steps[other].State is RunStepState.Waiting or RunStepState.Running)
        {
            return new LoopDecision { Loop = loop, Kind = LoopDecisionKind.Nothing, Outcome = LoopOutcome.Passes };
        }

        var judged = run.Recording(position, null, null, verdict: result.Verdict, findings: result.Findings);
        var asked = new List<ReviewerFlag>();

        if (partner is { } earlier && earlier < position && judged.Steps[earlier].Flag is { } partnerFlag)
        {
            asked.Add(new ReviewerFlag(RoleOf(judged.Steps[earlier]), partnerFlag));
        }

        if (result.Flag is { } flag)
        {
            asked.Add(new ReviewerFlag(RoleOf(step), flag));
        }

        if (asked.Count > 0)
        {
            return AsksThePersonAfter(
                    judged,
                    position,
                    loop,
                    ReviewersAskSentence,
                    round: step.Round,
                    reviewerQuestion: true,
                    forTheLandReview: true) with
            {
                ReviewerQuestions = asked,
            };
        }

        var partnerClean = partner is not { } reviewed || reviewed >= position || IsClean(judged, reviewed);

        if (partnerClean && IsClean(judged, position))
        {
            return new LoopDecision { Loop = loop, Kind = LoopDecisionKind.Nothing, Outcome = LoopOutcome.Passes };
        }

        var round = step.Round ?? LatestResolveRound(judged);

        return new LoopDecision
        {
            Loop = loop,
            Kind = LoopDecisionKind.LandReviewFixAndCheck,
            Outcome = LoopOutcome.Again,
            Change = ChangeAfter(
                judged,
                position,
                RunStage.Delivery,
                AddSomeSteps(judged, Land.Name, position, round, 0)
                    .Select(added => added.Kind == RunStepKind.Edit
                        ? added with { ForACheck = null, ForTheLandReview = true }
                        : added)
                    .ToList()),
        };
    }

    /// <summary>Whether the Land loop's change gets its one review before Land (ADR-013 §10).</summary>
    private static bool LandReviewsApply(Run run) =>
        LandReviewStillToCome(run)
        && run.Steps.Any(step => step is
        {
            Kind: RunStepKind.Edit,
            Origin: RunStepOrigin.LandLoop,
            State: RunStepState.Succeeded,
        })
        && run.Steps.LastOrDefault(step => step is
        {
            Kind: RunStepKind.Check,
            Origin: RunStepOrigin.LandLoop,
        }) is { State: RunStepState.Succeeded };

    /// <summary>The Land loop's two reviewers, journey first, carrying the latest Resolve's round.</summary>
    private static IReadOnlyList<RunStep> LandReviews(Run run, int position, int round) =>
    [
        JudgeOf(run, position, RunStepKind.Review, Land.Name, round, ReviewerRole.Journey),
        JudgeOf(run, position, RunStepKind.Review, Land.Name, round, ReviewerRole.Second),
    ];

    private static LoopDecision AfterLandCheck(Run run, int position, AgentStepResult result)
    {
        var step = run.Steps[position];
        var loop = Land.Name;
        var limit = step.MaxFixes ?? Land.Limit!.Value;
        var round = LatestResolveRound(run);
        var (low, fixes) = StretchBefore(run, position);
        var count = result.Findings?.Reports.Count;

        var extraStop = low is { } lowest && count is { } reported && reported >= lowest
            ? $"The check after the fix still reports {reported} failures, no fewer than {lowest} before it."
            : null;

        return AfterFailingCheck(
            run,
            position,
            result,
            loop,
            limit,
            fixes,
            extraStop,
            () => new LoopDecision { Loop = loop, Kind = LoopDecisionKind.Nothing, Outcome = LoopOutcome.Passes },
            reason => CheckDecidesAfter(run, position, loop, reason, round, forACheck: true),
            () => AddSomeSteps(run, loop, position, round, 0),
            step.Stage);
    }

    /// <summary>
    /// The lowest number of failures an earlier Land-loop Check of the current stretch reported, and
    /// how many Land-loop Fixes the stretch has had. A Check with no findings sets no low and is not
    /// counted, and a locked-files decision is passed over.
    /// </summary>
    private static (int? Low, int Fixes) StretchBefore(Run run, int position)
    {
        int? low = null;
        var fixes = 0;

        for (var at = position - 1; at >= 0; at--)
        {
            var step = run.Steps[at];

            if (IsPauseOutsideALoop(step))
            {
                continue;
            }

            if (IsResolve(step)
                || step is { Origin: RunStepOrigin.LandLoop, Kind: RunStepKind.Approve }
                || (step is { Origin: RunStepOrigin.LandLoop, Kind: RunStepKind.Check }
                    && (step.State == RunStepState.Succeeded
                        || step.CheckVerdict is not (CheckVerdict.Fail or CheckVerdict.Blocked))))
            {
                break;
            }

            if (step is { Origin: RunStepOrigin.LandLoop, Kind: RunStepKind.Edit, ForACheck: true })
            {
                fixes++;
            }

            if (step is { Origin: RunStepOrigin.LandLoop, Kind: RunStepKind.Check, Findings: { } findings })
            {
                low = low is null ? findings.Reports.Count : Math.Min(low.Value, findings.Reports.Count);
            }
        }

        return (low, fixes);
    }

    private static LoopDecision AfterReviewAnswer(Run run, int decision, DecideAnswer answer)
    {
        var loop = Review.Name;

        if (answer == DecideAnswer.ContinueWithoutResolution)
        {
            return Answered(
                run, decision, loop, LoopDecisionKind.EndedWithOpenFindings, answer, run.Steps[decision].Stage, []);
        }

        if (!run.Steps.Take(decision).Any(step => step.Kind == RunStepKind.Review))
        {
            return NotTaken(loop, "Run {RunId} carried on from a decision with no review before it to answer.");
        }

        // The waiting Review a Fix's decision left behind is dropped with the answer, and the fresh
        // round takes its place: the same list as renumbering it, by one rule for both kinds of
        // decision.
        return Answered(
            run,
            decision,
            loop,
            LoopDecisionKind.FixAndReviewFromTheDecision,
            answer,
            RunStage.Review,
            AddSomeSteps(run, loop, decision, run.Steps[decision].Round ?? 0, 1));
    }

    private static LoopDecision AfterLandAnswer(Run run, int decision, DecideAnswer answer)
    {
        var step = run.Steps[decision];

        if (step.ForTheLandReview == true)
        {
            if (answer == DecideAnswer.ContinueWithoutResolution)
            {
                return Answered(
                    run,
                    decision,
                    Land.Name,
                    LoopDecisionKind.LandReviewEnded,
                    answer,
                    step.Stage,
                    []);
            }

            var reviewedRound = step.Round ?? LatestResolveRound(run);
            IReadOnlyList<RunStep> reviewed = AddSomeSteps(run, Land.Name, decision, reviewedRound, 0)
                .Select(added => added.Kind == RunStepKind.Edit
                    ? added with { ForACheck = null, ForTheLandReview = true }
                    : added)
                .ToList();

            return Answered(
                run,
                decision,
                Land.Name,
                LoopDecisionKind.LandReviewFixAndCheckFromTheDecision,
                answer,
                RunStage.Delivery,
                reviewed);
        }

        if (answer == DecideAnswer.ContinueWithoutResolution)
        {
            return Answered(
                run,
                decision,
                Land.Name,
                step.ForACheck == true
                    ? LoopDecisionKind.EndedWithoutAPassingCheck
                    : LoopDecisionKind.LandedWithoutTheBase,
                answer,
                step.Stage,
                []);
        }

        var round = LatestResolveRound(run);

        if (step.ForACheck == true)
        {
            var before = Before(run, decision);

            if (before < 0 || run.Steps[before].Kind != RunStepKind.Check)
            {
                return NotTaken(Land.Name, "Run {RunId} carried on from a check decision with no check before it to answer.");
            }

            var check = run.Steps[before];

            // A blocked Check runs no Fix, because the agent cannot fix the machine.
            var blocked = check.CheckVerdict == CheckVerdict.Blocked;
            IReadOnlyList<RunStep> added = blocked
                ? [CheckBeforeLand(run, decision)]
                : AddSomeSteps(run, Land.Name, decision, round, 0);

            return Answered(
                run,
                decision,
                Land.Name,
                blocked
                    ? LoopDecisionKind.CheckAgainAfterBlocked
                    : LoopDecisionKind.FixAndCheckFromTheDecision,
                answer,
                check.Stage,
                added);
        }

        var resolve = AddSomeSteps(run, Land.Name, decision, round, 1)
            .Select(added => added with { ConflictedFiles = step.ConflictedFiles })
            .ToList();

        return Answered(
            run, decision, Land.Name, LoopDecisionKind.ResolveAgain, answer, RunStage.Delivery, resolve);
    }

    private static LoopDecision Answered(
        Run run,
        int decision,
        RunStepOrigin loop,
        LoopDecisionKind kind,
        DecideAnswer answer,
        RunStage stage,
        IReadOnlyList<RunStep> added) =>
        new()
        {
            Loop = loop,
            Kind = kind,
            Outcome = answer == DecideAnswer.ContinueWithFeedback ? LoopOutcome.Again : LoopOutcome.Passes,
            Change = ChangeAfter(run, decision, stage, added) with
            {
                Answer = answer,
                DropsTheLoopsWaitingSteps = true,
            },
        };

    private static LoopDecision NotTaken(RunStepOrigin loop, string warning) =>
        new() { Loop = loop, Kind = LoopDecisionKind.Nothing, Outcome = LoopOutcome.Passes, NotTakenWarning = warning };

    private static LoopDecision AsksThePersonAfter(
        Run run,
        int position,
        RunStepOrigin loop,
        string reason,
        int? round = null,
        bool? forACheck = null,
        bool? forTheLandReview = null,
        IReadOnlyList<string>? conflictedFiles = null,
        bool reviewerQuestion = false,
        RunStepBlockPart? blockPart = null)
    {
        var step = run.Steps[position];

        return new LoopDecision
        {
            Loop = loop,
            Kind = LoopDecisionKind.AsksThePerson,
            Outcome = LoopOutcome.AskThePerson,
            Change = ChangeAfter(
                run,
                position,
                step.Stage,
                [
                    new RunStep
                    {
                        Name = DecisionName,
                        Kind = RunStepKind.Approve,
                        Performer = RunPerformer.Person,
                        Detail = reason,
                        Origin = loop,
                        Round = round ?? step.RoundIn(loop),
                        BlockPart = blockPart,
                        ForACheck = forACheck,
                        ForTheLandReview = forTheLandReview,
                        ConflictedFiles = conflictedFiles,
                        ReviewerQuestion = reviewerQuestion,
                    },
                ]) with
            {
                AddsADecision = true,
            },
        };
    }

    private static LoopDecision CheckDecidesAfter(
        Run run,
        int position,
        RunStepOrigin loop,
        string reason,
        int? round = null,
        RunStepBlockPart? blockPart = null,
        bool forACheck = false) =>
        AsksThePersonAfter(run, position, loop, reason, round, forACheck: forACheck ? true : null, blockPart: blockPart) with
        {
            EndsAsFixRequested = true,
            SentenceAdded = CheckDecidesSentence,
        };

    private static LoopChange ChangeAfter(
        Run run,
        int position,
        RunStage stage,
        IReadOnlyList<RunStep> added) =>
        new()
        {
            InsertAfterPosition = position,
            StepCountWhenDecided = run.Steps.Count,
            KindAtInsertPosition = run.Steps[position].Kind,
            Stage = stage,
            Added = added,
        };

    /// <summary>A Fix, or a Resolve, copying its agent, model, effort and point from the nearest Edit before a position.</summary>
    private static RunStep FixOf(Run run, int position, string name, RunStepOrigin loop, int round)
    {
        var edit = run.Steps.Take(position).LastOrDefault(step => step.Kind == RunStepKind.Edit);

        // An ordinary Edit named Fix: there is no Fix kind, and none is needed.
        return new RunStep
        {
            Name = name,
            Kind = RunStepKind.Edit,
            Performer = Workflow.PerformerOf(RunStepKind.Edit),
            Agent = edit?.Agent,
            Model = edit?.Model,
            Effort = edit?.Effort,
            CompactAt = edit?.CompactAt,
            Origin = loop,
            Round = round,
        };
    }

    /// <summary>
    /// A fresh Review or Check, restating the nearest one at or before a position. A Review takes its
    /// agent, model, effort and point from its role's pick, while a Check copies the nearest Check as before.
    /// </summary>
    private static RunStep JudgeOf(
        Run run,
        int position,
        RunStepKind kind,
        RunStepOrigin loop,
        int round,
        ReviewerRole role = ReviewerRole.Journey)
    {
        var judge = run.Steps.Take(position + 1).LastOrDefault(step => step.Kind == kind)
            ?? throw new InvalidOperationException($"The run has no {kind} at or before position {position} to copy.");

        var (agent, model, effort, compactAt) = kind == RunStepKind.Review
            ? ReviewerChoice(run, position, role, judge)
            : (judge.Agent, judge.Model, judge.Effort, judge.CompactAt);

        return new RunStep
        {
            Name = judge.Name,
            Kind = kind,
            Performer = judge.Performer,
            Agent = agent,
            Model = model,
            Effort = effort,
            CompactAt = compactAt,
            MaxFixes = judge.MaxFixes,
            Origin = loop,
            Round = round,
            ReviewerRole = kind == RunStepKind.Review ? role : null,
        };
    }

    private static (string? Agent, string? Model, string? Effort, int? CompactAt) ReviewerChoice(
        Run run, int position, ReviewerRole role, RunStep nearestReview)
    {
        if (run.Picks is null)
        {
            return (nearestReview.Agent, nearestReview.Model, nearestReview.Effort, nearestReview.CompactAt);
        }

        if (role == ReviewerRole.Second)
        {
            return (run.Picks.SecondReviewer.Agent, run.Picks.SecondReviewer.Model,
                run.Picks.SecondReviewer.Effort, run.Picks.SecondReviewer.CompactAt);
        }

        // A journey Review carries the agent its workflow step names (ADR-006); the nearest earlier
        // one is that step, or the run's journey pick when the workflow named none.
        var journey = run.Steps
            .Take(position + 1)
            .LastOrDefault(step => step.Kind == RunStepKind.Review
                && (step.ReviewerRole ?? ReviewerRole.Journey) == ReviewerRole.Journey);

        return journey is null
            ? (run.Picks.Reviewer.Agent, run.Picks.Reviewer.Model, run.Picks.Reviewer.Effort,
                run.Picks.Reviewer.CompactAt)
            : (journey.Agent, journey.Model, journey.Effort, journey.CompactAt);
    }

    private static bool IsBlockReview(RunStep step) =>
        step.Kind == RunStepKind.Review && step.BlockPart == RunStepBlockPart.Reviews;

    private static ReviewerRole RoleOf(RunStep step) => step.ReviewerRole ?? ReviewerRole.Journey;

    public static bool IsResolve(RunStep step) =>
        step.Kind == RunStepKind.Edit
        && step.Origin == RunStepOrigin.LandLoop
        && step.ForACheck != true
        && step.ForTheLandReview != true;

    /// <summary>The round of the run's latest Resolve, or 0 when it has none.</summary>
    private static int LatestResolveRound(Run run) =>
        run.Steps.Where(IsResolve).Select(step => step.Round ?? 0).DefaultIfEmpty(0).Max();

    /// <summary>A number of rounds as a sentence begins it, as "Five rounds".</summary>
    private static string RoundsOf(int count, bool sentenceCase = true)
    {
        string[] words = ["No", "One", "Two", "Three", "Four", "Five", "Six", "Seven", "Eight", "Nine", "Ten"];

        var number = count >= 0 && count < words.Length ? words[count] : count.ToString(CultureInfo.InvariantCulture);

        if (!sentenceCase)
        {
            number = char.ToLowerInvariant(number[0]) + number[1..];
        }

        return count == 1 ? $"{number} round" : $"{number} rounds";
    }
}
