using KnowledgeNetwork.Orchestration.Runs.RunModel;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.UnitTests.Runs.RunModel;

/// <summary>
/// The three loops decided in one place: who owns a step's ending, what each loop adds or asks after
/// a result, and what each does with a person's answer (<c>ADR-008</c> §3).
/// </summary>
public sealed partial class LoopRulesTests
{
    private const RunStepOrigin W = RunStepOrigin.Workflow;
    private const RunStepOrigin RL = RunStepOrigin.ReviewLoop;
    private const RunStepOrigin CL = RunStepOrigin.CheckLoop;
    private const RunStepOrigin LL = RunStepOrigin.LandLoop;

    private const string EditAgent = "edit-agent";
    private const string EditModel = "edit-model";
    private const string ReviewAgent = "review-agent";
    private const string ReviewModel = "review-model";
    private const string CheckAgent = "check-agent";
    private const string CheckModel = "check-model";

    [Fact]
    public void OwnerOf_EveryKindStageAndOrigin_HasAtMostOneOwner()
    {
        // A step with two owning loops would be judged twice, and its ending would have two answers.
        var shared = new List<string>();

        foreach (var kind in Enum.GetValues<RunStepKind>())
        {
            foreach (var stage in Enum.GetValues<RunStage>())
            {
                foreach (var origin in Enum.GetValues<RunStepOrigin>())
                {
                    foreach (var part in new RunStepBlockPart?[] { null, RunStepBlockPart.Tests, RunStepBlockPart.Reviews })
                    {
                        var builder = StepBuilder.Of(kind).Named("Any").InStage(stage).InsertedBy(origin);
                        var step = (part is { } given ? builder.InTheBlock(given) : builder).Build();

                        if (LoopRules.Forms.Count(form => form.Owns.Any(match => match.Matches(step))) > 1)
                        {
                            shared.Add($"{kind} in {stage} of {origin} in part {part}");
                        }
                    }
                }
            }
        }

        shared.ShouldBeEmpty();
    }

    [Fact]
    public void Forms_Always_AreReviewCheckAndLandInThatOrder()
    {
        // Declared above the three forms, the list would hold nulls, and OwnerOf would throw on every step.
        LoopRules.Forms.Select(form => form.Name).ShouldBe([RunStepOrigin.ReviewLoop, RunStepOrigin.CheckLoop, RunStepOrigin.LandLoop]);
        LoopRules.Forms[0].ShouldBeSameAs(LoopRules.Review);
        LoopRules.Forms[1].ShouldBeSameAs(LoopRules.Check);
        LoopRules.Forms[2].ShouldBeSameAs(LoopRules.Land);
    }

    [Fact]
    public void Forms_Always_HoldEachLoopsLimitAndTheLoopsInsideIt()
    {
        // The bounds decide when a run asks the person (ADR-008 §3), and the Land loop's count walks
        // over the check loop's steps (#271): a change to either changes the rule.
        LoopRules.Review.Limit.ShouldBeNull();
        LoopRules.Check.Limit.ShouldBe(3);
        LoopRules.Land.Limit.ShouldBe(3);
        LoopRules.Review.LoopsRunningInsideIt.ShouldBeEmpty();
        LoopRules.Check.LoopsRunningInsideIt.ShouldBeEmpty();
        LoopRules.Land.LoopsRunningInsideIt.ShouldBe([RunStepOrigin.CheckLoop]);
    }

    [Fact]
    public void Forms_Always_OwnExactlyTheStepsEachLoopDecides()
    {
        // A step no loop owns has no one to decide its ending: a FAIL or REVISE goes unanswered.
        LoopRules.Review.Owns.Select(Described).ShouldBe(
            ["Review/Review/any", "Check/Review/Workflow+ReviewLoop/in the block", "Edit/Review/Workflow+ReviewLoop"]);
        LoopRules.Check.Owns.Select(Described).ShouldBe(
            ["Check/any/Workflow+CheckLoop/outside the block", "Edit/any/CheckLoop"]);
        LoopRules.Land.Owns.Select(Described).ShouldBe(["Edit/any/LandLoop", "Check/any/LandLoop"]);
    }

    [Fact]
    public void DecisionName_Always_IsDecide()
    {
        // The board shows every decision by this name, and runs already stored carry it.
        LoopRules.DecisionName.ShouldBe("Decide");
    }

    [Fact]
    public void IsDecision_ApproveStepOfALoop_IsADecision()
    {
        // A decision is known by its origin, so its answer reaches the loop whatever it is called.
        LoopRules.IsDecision(Decision(RL, 0, RunStage.Review)).ShouldBeTrue();
    }

    [Fact]
    public void IsDecision_ApproveStepOfTheWorkflow_IsNotADecision()
    {
        // A person's own approve step is answered with words; read as a decision, it would refuse
        // them and demand one of the three choices.
        LoopRules.IsDecision(Decision(W, 0, RunStage.PlanReview)).ShouldBeFalse();
    }

    [Fact]
    public void IsDecision_LoopStepThatIsNotApprove_IsNotADecision()
    {
        // A decision demands a choice instead of words, so a loop's Fix must not read as one.
        LoopRules.IsDecision(Fix(RL, 1)).ShouldBeFalse();
    }

    [Fact]
    public void OwnerOf_CheckInTheReviewStage_IsTheCheckLoop()
    {
        // Ownership is by step, not stage: a Check in the review stage is not judged as a review.
        LoopRules.OwnerOf(CheckStep(W, null, stage: RunStage.Review)).ShouldBeSameAs(LoopRules.Check);
    }

    [Fact]
    public void OwnerOf_CheckTheLandLoopAdded_IsTheLandLoop()
    {
        // The Land loop decides its own Check's FAIL or BLOCKED, not the check loop's rule.
        LoopRules.OwnerOf(CheckStep(LL, 1, stage: RunStage.Delivery)).ShouldBeSameAs(LoopRules.Land);
    }

    [Fact]
    public void OwnerOf_WorkflowReviewInTheReviewStage_IsTheReviewLoop()
    {
        // A Review the person wrote carries no loop name, yet its REVISE must start the loop.
        LoopRules.OwnerOf(ReviewStep(W, null)).ShouldBeSameAs(LoopRules.Review);
    }

    [Fact]
    public void OwnerOf_ReviewInThePlanReviewStage_IsNone()
    {
        // No loop is decided for PlanReview yet, so a REVISE there must not start one.
        LoopRules.OwnerOf(ReviewStep(W, null) with { Stage = RunStage.PlanReview }).ShouldBeNull();
    }

    [Fact]
    public void OwnerOf_WorkflowEditInTheImplementationStage_IsNone()
    {
        // The card's own Edit is the run's work, not a loop's round, so no loop adds a Fix or a
        // decision after it.
        LoopRules.OwnerOf(EditStep()).ShouldBeNull();
    }

    [Fact]
    public void OwnerOf_Resolve_IsTheLandLoop()
    {
        // A Resolve's success adds the Check before Land; unowned, it would land unchecked.
        LoopRules.OwnerOf(Resolve(1)).ShouldBeSameAs(LoopRules.Land);
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void IsResolve_LandLoopEditAndForACheck_IsTrueOnlyWhenItAnswersAConflict(bool? forACheck, bool expected)
    {
        // A step stored before ForACheck existed reads it as null, so every old Land-loop Edit stays a
        // Resolve; only a Fix the loop added after its Check is something else.
        LoopRules.IsResolve(Resolve(1) with { ForACheck = forACheck }).ShouldBe(expected);
    }

    [Fact]
    public void OwnerOf_FixTheReviewLoopAdded_IsTheReviewLoop()
    {
        // A Fix that answers a review may raise a flag, and only the review loop asks the person about it.
        LoopRules.OwnerOf(Fix(RL, 1)).ShouldBeSameAs(LoopRules.Review);
    }

    [Fact]
    public void OwnerOf_FixTheCheckLoopAdded_IsTheCheckLoop()
    {
        // A Fix is owned by its origin, so a check-loop Fix in the review stage is not a review's.
        LoopRules.OwnerOf(Fix(CL, 1) with { Stage = RunStage.Review }).ShouldBeSameAs(LoopRules.Check);
    }

    [Fact]
    public void OwnerOf_FixInAnotherStageThanTheReview_IsNotTheReviewLoops()
    {
        // A loop lives only inside its stage (ADR-008), so a Fix outside it is not the loop's.
        LoopRules.OwnerOf(Fix(RL, 1) with { Stage = RunStage.Implementation }).ShouldBeNull();
    }

    // Counting rounds.

    [Fact]
    public void RoundsSinceLastDecision_EmptyRun_ReturnsZero()
    {
        // The walk starts at the last step when the position is past it; on an empty list that is
        // -1, which must read as no rounds, not an index error.
        LoopRules.RoundsSinceLastDecision(Run(), -1, LL).ShouldBe(0);
    }

    [Fact]
    public void RoundsSinceLastDecision_PositionBelowZero_ReturnsZero()
    {
        // The Land loop counts from the step before Land, which is -1 when Land is the only step.
        LoopRules.RoundsSinceLastDecision(Run(Resolve(1)), -1, LL).ShouldBe(0);
    }

    [Fact]
    public void RoundsSinceLastDecision_OtherLoopsDecision_IsNotCounted()
    {
        // Only the loop's own decision resets its count: a review-loop decision between two check-loop
        // checks is not the check loop's, so it is not counted.
        var run = Run(CheckStep(CL, 0), Decision(RL, 4, RunStage.Review), CheckStep(CL, 2));

        LoopRules.RoundsSinceLastDecision(run, 2, CL).ShouldBe(2);
    }

    [Fact]
    public void RoundsSinceLastDecision_CheckAfterADecision_CountsFromTheDecision()
    {
        // Counted from the start, every Check after a Continue with feedback would be past the bound,
        // and the person's Continue with feedback would grant no round at all.
        var run = Run(Decision(CL, 3, RunStage.Review), CheckStep(CL, 4));

        LoopRules.RoundsSinceLastDecision(run, 1, CL).ShouldBe(1);
    }

    [Fact]
    public void RoundsSinceLastDecision_WorkflowCheck_ReturnsZero()
    {
        // The workflow's own Check carries no round, so its loop starts with the whole bound ahead.
        LoopRules.RoundsSinceLastDecision(Run(CheckStep(W, null)), 0, CL).ShouldBe(0);
    }

    [Fact]
    public void RoundsSinceLastDecision_NoResolves_ReturnsZero()
    {
        // A first conflict must be resolved, not read as a loop already used up.
        LastCount(Run(EditStep())).ShouldBe(0);
    }

    [Fact]
    public void RoundsSinceLastDecision_TwoResolves_ReturnsTwo()
    {
        // The count decides when Land asks the person: off by one, it asks a round late or early.
        LastCount(Run(Resolve(1), Resolve(2))).ShouldBe(2);
    }

    [Fact]
    public void RoundsSinceLastDecision_ResolvesAfterALandDecision_CountsFromTheDecision()
    {
        // Continue with feedback grants a fresh three; counted from the start, the loop would ask
        // again at once.
        LastCount(Run(Resolve(1), Resolve(2), Decision(LL, 2, RunStage.Delivery), Resolve(3))).ShouldBe(1);
    }

    [Fact]
    public void RoundsSinceLastDecision_CheckLoopStepsBetweenResolves_StillCounts()
    {
        // When the Check after a Resolve fails, the check loop's Fix and Check sit between Resolves;
        // they run inside the Land loop and must not stop its count.
        LastCount(Run(Resolve(1), CheckStep(CL, 1), Resolve(2))).ShouldBe(2);
    }

    [Fact]
    public void RoundsSinceLastDecision_CheckLoopDecisionBetweenTwoResolves_StillCounts()
    {
        // A check-loop decision inside the Land loop is not the Land loop's decision, so it does not
        // reset the Land loop's count.
        var run = Run(Resolve(1), CheckStep(CL, 1), Decision(CL, 1, RunStage.Delivery), Resolve(2));

        LastCount(run).ShouldBe(2);
    }

    [Fact]
    public void RoundsSinceLastDecision_LandLoopCheckDecisionBetweenTwoResolves_RestartsTheCount()
    {
        // The Land loop now owns the Check after a Resolve, so its decision restarts the conflict count.
        var run = Run(
            Resolve(1),
            CheckStep(LL, 1, stage: RunStage.Delivery),
            Decision(LL, 1, RunStage.Delivery) with { ForACheck = true },
            CheckStep(LL, 1, stage: RunStage.Delivery),
            Resolve(2));

        LastCount(run).ShouldBe(1);
    }

    [Fact]
    public void RoundsSinceLastDecision_LandLoopCheckBetweenResolves_StillCounts()
    {
        // The Check after each Resolve carries the Land loop's name, and must not stop the walk.
        LastCount(Run(Resolve(1), CheckStep(LL, 1, stage: RunStage.Delivery), Resolve(2))).ShouldBe(2);
    }

    // After a step ends.

    [Theory]
    [InlineData(RunStepKind.Check, CheckVerdict.Fail, true)]
    [InlineData(RunStepKind.Check, CheckVerdict.Blocked, true)]
    [InlineData(RunStepKind.Check, CheckVerdict.Pass, false)]
    [InlineData(RunStepKind.Check, null, false)]
    [InlineData(RunStepKind.Edit, CheckVerdict.Fail, false)]
    public void EndsAsFixRequested_KindAndVerdict_IsTrueOnlyForACheckThatFailedOrWasBlocked(
        RunStepKind kind,
        CheckVerdict? verdict,
        bool expected)
    {
        // The step runner and the coordinator both mark a step by this answer; read wrongly, a
        // failing Check would be marked failed and end the run instead of being fixed.
        var step = kind == RunStepKind.Check ? CheckStep(W, null) : EditStep();

        LoopRules.EndsAsFixRequested(step, verdict).ShouldBe(expected);
    }

    [Fact]
    public void AfterStepEnded_WorkflowCheckFails_IsAgain()
    {
        // The workflow's own Check is round 0, so it has the whole bound ahead of it.
        var run = Run(CheckStep(W, null));

        Ended(run, 0, check: CheckVerdict.Fail).Outcome.ShouldBe(LoopOutcome.Again);
    }

    [Fact]
    public void AfterStepEnded_CheckLoopCheckBelowItsBound_IsAgain()
    {
        // While rounds are left a FAIL is the tool's to fix, and the person is not asked.
        var run = Run(CheckStep(CL, LoopRules.Check.Limit!.Value - 1));

        Ended(run, 0, check: CheckVerdict.Fail).Outcome.ShouldBe(LoopOutcome.Again);
    }

    [Fact]
    public void AfterStepEnded_CheckAfterADecision_CountsFromTheDecision()
    {
        // Continue with feedback at a check decision grants a fresh three; counted from the start,
        // the loop would ask again at once.
        var run = Run(
            Decision(CL, LoopRules.Check.Limit!.Value, RunStage.Review),
            CheckStep(CL, LoopRules.Check.Limit!.Value + 1));

        Ended(run, 1, check: CheckVerdict.Fail).Outcome.ShouldBe(LoopOutcome.Again);
    }

    [Fact]
    public void AfterStepEnded_CheckLoopCheckAtItsBound_IsNotAgain()
    {
        // Round 3 is the fourth Check: three Fixes have answered, so its FAIL asks the person.
        var run = Run(CheckStep(CL, LoopRules.Check.Limit!.Value));

        Ended(run, 0, check: CheckVerdict.Fail).Outcome.ShouldNotBe(LoopOutcome.Again);
    }

    [Fact]
    public void AfterStepEnded_CheckLoopCheckAtItsBound_AsksThePerson()
    {
        // Reaching the bound asks the person rather than failing the run, so the draft stays open (#195).
        var run = Run(CheckStep(CL, LoopRules.Check.Limit!.Value));

        Ended(run, 0, check: CheckVerdict.Fail).Outcome.ShouldBe(LoopOutcome.AskThePerson);
    }

    [Fact]
    public void AfterStepEnded_CheckBelowItsBound_DoesNotAskThePerson()
    {
        // A decision before the bound would hold up a run the tool could still fix.
        var run = Run(CheckStep(CL, LoopRules.Check.Limit!.Value - 1));

        Ended(run, 0, check: CheckVerdict.Fail).Outcome.ShouldNotBe(LoopOutcome.AskThePerson);
    }

    [Fact]
    public void AfterStepEnded_CheckCarryingItsOwnLimit_AsksAtThatLimit()
    {
        // The limit is the person's setting the run copied onto its Check, not the default of three.
        var run = Run(CheckStep(CL, 1) with { MaxFixes = 1 });

        Ended(run, 0, check: CheckVerdict.Fail).Outcome.ShouldBe(LoopOutcome.AskThePerson);
    }

    [Fact]
    public void AfterStepEnded_CheckLoopAddsACheck_CarriesTheJudgedChecksLimit()
    {
        // Each round's Check restates the one it follows, limit included, or the second round would
        // fall back to the default.
        var run = Run(CheckStep(W, null) with { MaxFixes = 5 });

        var decision = Ended(run, 0, check: CheckVerdict.Fail);

        decision.Outcome.ShouldBe(LoopOutcome.Again);
        decision.Change!.Added.Single(step => step.Kind == RunStepKind.Check).MaxFixes.ShouldBe(5);
    }

    [Fact]
    public void AfterStepEnded_CheckSaidNothing_Passes()
    {
        // Only a FAIL or a BLOCKED is taken: a Check that gave no verdict did not succeed, and the
        // run stops on it.
        var decision = Ended(Run(CheckStep(W, null)), 0, succeeded: false, check: null);

        decision.Outcome.ShouldBe(LoopOutcome.Passes);
        decision.Change.ShouldBeNull();
        decision.EndsAsFixRequested.ShouldBeFalse();
    }

    [Fact]
    public void AfterStepEnded_CheckSaysBlocked_AsksThePersonAtRoundZero()
    {
        // Nothing outside the change can be fixed, so a blocked Check asks at once, whatever its
        // round and however many fixes its loop had left.
        Ended(Run(CheckStep(W, null)), 0, check: CheckVerdict.Blocked).Outcome.ShouldBe(LoopOutcome.AskThePerson);
    }

    [Fact]
    public void AfterStepEnded_CheckSaysBlockedAfterAFix_AsksThePerson()
    {
        // A block is the machine's, not the change's, so it asks at once in any round (#173).
        var decision = Ended(Run(CheckStep(CL, 1)), 0, check: CheckVerdict.Blocked);

        decision.Outcome.ShouldBe(LoopOutcome.AskThePerson);
    }

    [Fact]
    public void AfterStepEnded_CheckPasses_Passes()
    {
        // A Fix or a decision after a PASS would hold back a change that is ready to land.
        Ended(Run(CheckStep(W, null)), 0, check: CheckVerdict.Pass).Outcome.ShouldBe(LoopOutcome.Passes);
    }

    [Fact]
    public void AfterStepEnded_StepIsNotACheck_IsNotAgain()
    {
        // A verdict counts only from a Check; FAIL in another step's words must not start a Fix.
        var run = Run(EditStep());

        Ended(run, 0, check: CheckVerdict.Fail).Outcome.ShouldBe(LoopOutcome.Passes);
    }

    [Fact]
    public void AfterStepEnded_WorkflowCheckCarryingAnotherLoopsRound_ReadsItAsRoundZero()
    {
        // A loop reads only its own rounds: a round another loop gave a step means nothing here.
        var run = Run(CheckStep(W, 9));

        Ended(run, 0, check: CheckVerdict.Fail).Outcome.ShouldBe(LoopOutcome.Again);
    }

    [Fact]
    public void AfterStepEnded_CheckFailsWithRoundsLeft_AddsAFixAndACheck()
    {
        // Each added step copies the agent of its kind before it, so the chosen agents keep their
        // jobs (ADR-006). Positions: Prepare 0, Plan 1, Edit 2, Review 3, Check 4, Land 5.
        var run = Around(ReviewStep(W, null), CheckStep(W, null, CheckAgent, CheckModel, RunStage.Review));

        var decision = Ended(run, 4, check: CheckVerdict.Fail);

        decision.Loop.ShouldBe(CL);
        decision.Outcome.ShouldBe(LoopOutcome.Again);
        decision.EndsAsFixRequested.ShouldBeTrue();
        decision.SentenceAdded.ShouldBe("A fix and another check follow.");
        decision.Change!.AddsADecision.ShouldBeFalse();
        AssertChange(decision.Change, 4, 6, RunStepKind.Check, RunStage.Review, added: 2);
        AssertStep(decision.Change.Added[0], "Fix", RunStepKind.Edit, RunPerformer.Agent, EditAgent, EditModel, null, CL, 1);
        AssertStep(decision.Change.Added[1], "Check", RunStepKind.Check, RunPerformer.Agent, CheckAgent, CheckModel, null, CL, 1);
    }

    [Fact]
    public void AfterStepEnded_CheckFailsWithNoRoundsLeft_AsksThePerson()
    {
        // The decision carries the loop's round, so Continue with feedback counts its fresh three from
        // it. Three Fixes have answered the Check: Check 4, Fix 5, Check 6, Fix 7, Check 8, Fix 9,
        // Check 10.
        var run = Around(
            ReviewStep(W, null),
            CheckStep(W, null, CheckAgent, CheckModel, RunStage.Review),
            Fix(CL, 1), CheckStep(CL, 1, CheckAgent, CheckModel, RunStage.Review),
            Fix(CL, 2), CheckStep(CL, 2, CheckAgent, CheckModel, RunStage.Review),
            Fix(CL, 3), CheckStep(CL, 3, CheckAgent, CheckModel, RunStage.Review));

        var decision = Ended(run, 10, check: CheckVerdict.Fail);

        decision.Loop.ShouldBe(CL);
        decision.Outcome.ShouldBe(LoopOutcome.AskThePerson);
        decision.EndsAsFixRequested.ShouldBeTrue();
        decision.SentenceAdded.ShouldBe("A person decides how to go on.");
        AssertChange(decision.Change, 10, 12, RunStepKind.Check, RunStage.Review, added: 1);
        decision.Change!.AddsADecision.ShouldBeTrue();
        AssertDecision(decision.Change.Added[0], CL, 3, "Three rounds of fixes did not make the check pass.");
    }

    [Fact]
    public void AfterStepEnded_CheckSaysBlocked_AsksThePersonWithNoFix()
    {
        // The agent cannot fix the machine, so a Fix would only spend a round (#173).
        var run = Around(ReviewStep(W, null), CheckStep(W, null, CheckAgent, CheckModel, RunStage.Review));

        var decision = Ended(run, 4, check: CheckVerdict.Blocked);

        decision.Loop.ShouldBe(CL);
        decision.Outcome.ShouldBe(LoopOutcome.AskThePerson);
        decision.EndsAsFixRequested.ShouldBeTrue();
        decision.SentenceAdded.ShouldBe("A person decides how to go on.");
        AssertChange(decision.Change, 4, 6, RunStepKind.Check, RunStage.Review, added: 1);
        AssertDecision(
            decision.Change!.Added[0],
            CL,
            0,
            "The check was blocked by something outside the change, so no fix was tried.");
    }

    [Fact]
    public void AfterStepEnded_ReviewStageStepRaisesAFlag_AsksThePerson()
    {
        // A flag is a question only the person can answer, so the loop asks rather than guesses.
        // A Review here, though a Fix that answers a review may raise one too.
        var run = Around(ReviewStep(W, null), CheckStep(W, null, stage: RunStage.Review));
        var flag = new Flag { Category = "scope", Question = "Is this inside the card?" };

        var decision = Ended(run, 3, flag: flag);

        decision.Loop.ShouldBe(RL);
        decision.Outcome.ShouldBe(LoopOutcome.AskThePerson);
        decision.EndsAsFixRequested.ShouldBeFalse();
        decision.SentenceAdded.ShouldBeNull();
        AssertChange(decision.Change, 3, 6, RunStepKind.Review, RunStage.Review, added: 1);
        decision.Change!.AddsADecision.ShouldBeTrue();
        AssertDecision(decision.Change.Added[0], RL, 0, "scope: Is this inside the card?");
    }

    [Fact]
    public void AfterStepEnded_FixRaisesAFlag_AsksThePersonAtTheFixsRound()
    {
        // The Fix that answered a review raised it, so the decision carries the Fix's own round.
        var run = Around(ReviewStep(W, null), Fix(RL, 1), ReviewStep(RL, 1), CheckStep(W, null));
        var flag = new Flag { Category = "risky", Question = "May I delete the table?" };

        var decision = Ended(run, 4, flag: flag);

        decision.Outcome.ShouldBe(LoopOutcome.AskThePerson);
        AssertChange(decision.Change, 4, 8, RunStepKind.Edit, RunStage.Review, added: 1);
        AssertDecision(decision.Change!.Added[0], RL, 1, "risky: May I delete the table?");
    }

    [Fact]
    public void AfterStepEnded_FlagFromAnotherStageThanTheReview_IsIgnored()
    {
        // A flag in any other stage was never taken, and stays ignored.
        var run = Around(EditStep() with { Stage = RunStage.Implementation });
        var flag = new Flag { Category = "scope", Question = "Is this inside the card?" };

        var decision = Ended(run, 3, flag: flag);

        decision.Outcome.ShouldBe(LoopOutcome.Passes);
        decision.Change.ShouldBeNull();
    }

    [Fact]
    public void AfterStepEnded_ReviewMarksAFindingAgain_AsksThePerson()
    {
        // A repeated finding won't change in another round, so going again only spends the bound.
        var run = Around(ReviewStep(W, null), CheckStep(W, null, stage: RunStage.Review));

        var decision = Ended(run, 3, verdict: ReviewVerdict.Revise, noProgress: true);

        decision.Loop.ShouldBe(RL);
        decision.Outcome.ShouldBe(LoopOutcome.AskThePerson);
        AssertChange(decision.Change, 3, 6, RunStepKind.Review, RunStage.Review, added: 1);
        AssertDecision(
            decision.Change!.Added[0],
            RL,
            0,
            "The review repeated an earlier finding, so another round will not change it.");
    }

    [Fact]
    public void AfterStepEnded_ReviseWithRoundsLeft_AddsAFixAndAReview()
    {
        // The fresh Review keeps the judged one's MaxFixes, or the next round would have no bound.
        // The Review is round 0 and may have two Fixes.
        var run = Around(ReviewStep(W, null), CheckStep(W, null, stage: RunStage.Review));

        var decision = Ended(run, 3, verdict: ReviewVerdict.Revise);

        decision.Loop.ShouldBe(RL);
        decision.Outcome.ShouldBe(LoopOutcome.Again);
        decision.EndsAsFixRequested.ShouldBeFalse();
        decision.SentenceAdded.ShouldBeNull();
        decision.Change!.AddsADecision.ShouldBeFalse();
        AssertChange(decision.Change, 3, 6, RunStepKind.Review, RunStage.Review, added: 2);
        AssertStep(decision.Change.Added[0], "Fix", RunStepKind.Edit, RunPerformer.Agent, EditAgent, EditModel, null, RL, 1);
        AssertStep(decision.Change.Added[1], "Review", RunStepKind.Review, RunPerformer.Agent, ReviewAgent, ReviewModel, 2, RL, 1);
    }

    [Fact]
    public void AfterStepEnded_ReviseWithNoRoundsLeft_AsksThePerson()
    {
        // Reaching the bound asks the person rather than failing the run, so the draft stays open (#165). Two
        // Fixes have answered, and the bound is two.
        var run = Around(
            ReviewStep(W, null),
            Fix(RL, 1), ReviewStep(RL, 1),
            Fix(RL, 2), ReviewStep(RL, 2),
            CheckStep(W, null, stage: RunStage.Review));

        var decision = Ended(run, 7, verdict: ReviewVerdict.Revise);

        decision.Loop.ShouldBe(RL);
        decision.Outcome.ShouldBe(LoopOutcome.AskThePerson);
        AssertChange(decision.Change, 7, 10, RunStepKind.Review, RunStage.Review, added: 1);
        AssertDecision(decision.Change!.Added[0], RL, 2, "Two rounds of review did not reach a clean review.");
    }

    [Fact]
    public void AfterStepEnded_ReviseWithNoBound_Passes()
    {
        // A Review with no MaxFixes reports and does not loop, so its REVISE adds no round.
        var run = Around(ReviewStep(W, null) with { MaxFixes = null }, CheckStep(W, null, stage: RunStage.Review));

        var decision = Ended(run, 3, verdict: ReviewVerdict.Revise);

        decision.Outcome.ShouldBe(LoopOutcome.Passes);
        decision.Change.ShouldBeNull();
    }

    [Fact]
    public void AfterStepEnded_NoBoundReviewRaisesAFlag_DoesNotAskThePerson()
    {
        // A Review with no MaxFixes starts no loop, so a flag from it is the run's own business and
        // must not pause a run that has nothing to go round with.
        var run = Around(ReviewStep(W, null) with { MaxFixes = null }, CheckStep(W, null, stage: RunStage.Review));
        var flag = new Flag { Category = "scope", Question = "Is this inside the card?" };

        var decision = Ended(run, 3, flag: flag);

        decision.Outcome.ShouldBe(LoopOutcome.Passes);
        decision.Change.ShouldBeNull();
    }

    [Fact]
    public void AfterStepEnded_NoBoundReviewMarksAFindingAgain_DoesNotAskThePerson()
    {
        // The same rule for an (again) mark: with no loop to send round, there is no no-progress to act on.
        var run = Around(ReviewStep(W, null) with { MaxFixes = null }, CheckStep(W, null, stage: RunStage.Review));

        var decision = Ended(run, 3, verdict: ReviewVerdict.Revise, noProgress: true);

        decision.Outcome.ShouldBe(LoopOutcome.Passes);
        decision.Change.ShouldBeNull();
    }

    [Fact]
    public void AfterStepEnded_WorkflowEditAfterANoBoundReviewRaisesAFlag_DoesNotAskThePerson()
    {
        // The Edit sits in the Review stage, but the workflow wrote it and the Review before it
        // started no loop, so a flag from it is the run's own business.
        var run = Around(
            ReviewStep(W, null) with { MaxFixes = null },
            EditStep() with { Stage = RunStage.Review },
            CheckStep(W, null, stage: RunStage.Review));
        var flag = new Flag { Category = "scope", Question = "Is this inside the card?" };

        var decision = Ended(run, 4, flag: flag);

        decision.Outcome.ShouldBe(LoopOutcome.Passes);
        decision.Change.ShouldBeNull();
    }

    [Fact]
    public void AfterStepEnded_ReviewPasses_Passes()
    {
        // A Fix after a clean review would send the agent looking for findings that are not there.
        var run = Around(ReviewStep(W, null), CheckStep(W, null, stage: RunStage.Review));

        var decision = Ended(run, 3, verdict: ReviewVerdict.Pass);

        decision.Outcome.ShouldBe(LoopOutcome.Passes);
        decision.Change.ShouldBeNull();
    }

    [Theory]
    [InlineData(ReviewLevels.StrictName, ReviewVerdict.Pass, false)]
    [InlineData(ReviewLevels.StrictName, ReviewVerdict.Minor, true)]
    [InlineData(ReviewLevels.StrictName, ReviewVerdict.Revise, true)]
    [InlineData(ReviewLevels.BalancedName, ReviewVerdict.Pass, false)]
    [InlineData(ReviewLevels.BalancedName, ReviewVerdict.Minor, true)]
    [InlineData(ReviewLevels.BalancedName, ReviewVerdict.Revise, true)]
    [InlineData(ReviewLevels.LenientName, ReviewVerdict.Pass, false)]
    [InlineData(ReviewLevels.LenientName, ReviewVerdict.Minor, false)]
    [InlineData(ReviewLevels.LenientName, ReviewVerdict.Revise, true)]
    [InlineData(ReviewLevels.MinimalName, ReviewVerdict.Pass, false)]
    [InlineData(ReviewLevels.MinimalName, ReviewVerdict.Minor, false)]
    [InlineData(ReviewLevels.MinimalName, ReviewVerdict.Revise, true)]
    public void AfterStepEnded_EachLevel_GoesRoundOnWhatItFixes(
        string level,
        ReviewVerdict verdict,
        bool goesRound)
    {
        var run = Around(ReviewStep(W, null), CheckStep(W, null, stage: RunStage.Review)) with { Level = level };

        var decision = Ended(run, 3, verdict: verdict);

        (decision.Outcome == LoopOutcome.Again).ShouldBe(goesRound);
    }

    [Fact]
    public void AfterStepEnded_ReviewInThePlanReviewStage_HasNothingToDo()
    {
        // A loop in PlanReview is not decided yet, so a REVISE there starts none.
        var run = Around(ReviewStep(W, null) with { Stage = RunStage.PlanReview });

        Ended(run, 3, verdict: ReviewVerdict.Revise).ShouldBeSameAs(LoopDecision.NothingToDo);
    }

    [Fact]
    public void AfterStepEnded_StepNoLoopOwns_HasNothingToDo()
    {
        // A step outside every loop ends as the run's own, and no loop may add steps after it.
        var run = Run(StepBuilder.Plan().Build());

        Ended(run, 0).ShouldBeSameAs(LoopDecision.NothingToDo);
    }

    [Fact]
    public void AfterStepEnded_FixTheCheckLoopAdded_HasNothingToDo()
    {
        // The Check after the Fix judges it; deciding at the Fix as well would add a second round.
        var run = Run(CheckStep(W, null), Fix(CL, 1) with { Stage = RunStage.Review });

        Ended(run, 1).ShouldBeSameAs(LoopDecision.NothingToDo);
    }

    [Fact]
    public void AfterStepEnded_ResolveSucceeds_AddsACheckAfterIt()
    {
        // A Resolve edits code, so Land must not publish it before a Check has run. The Check
        // copies the nearest earlier Check, and carries the Resolve's round.
        var run = Around(
            ReviewStep(W, null),
            CheckStep(W, null, CheckAgent, CheckModel, RunStage.Review) with { Effort = "max" },
            Resolve(1));

        var decision = Ended(run, 5);

        decision.Loop.ShouldBe(LL);
        decision.Outcome.ShouldBe(LoopOutcome.Passes);
        decision.EndsAsFixRequested.ShouldBeFalse();
        AssertChange(decision.Change, 5, 7, RunStepKind.Edit, RunStage.Delivery, added: 1);
        decision.Change!.AddsADecision.ShouldBeFalse();
        AssertStep(decision.Change.Added[0], "Check", RunStepKind.Check, RunPerformer.Agent, CheckAgent, CheckModel, null, LL, 1);
        decision.Change.Added[0].Effort.ShouldBe("max");
    }

    [Fact]
    public void AfterStepEnded_ResolveSucceeds_CheckCarriesTheChecksLimit()
    {
        // A Land-loop Check has no limit of its own, so it copies the person's fixes a failing Check
        // gets from the Check it restates.
        var run = Around(
            ReviewStep(W, null),
            CheckStep(W, null, CheckAgent, CheckModel, RunStage.Review) with { MaxFixes = 2 },
            Resolve(1));

        var decision = Ended(run, 5);

        decision.Change!.Added[0].MaxFixes.ShouldBe(2);
    }

    [Fact]
    public void AfterStepEnded_ResolveSucceedsWithNoCheckBefore_AddsAPlainCheck()
    {
        // A workflow with no Check of its own still has its Resolve checked before Land.
        var run = Around(Resolve(2));

        var decision = Ended(run, 3);

        AssertStep(decision.Change!.Added[0], "Check", RunStepKind.Check, RunPerformer.Agent, null, null, null, LL, 2);
    }

    [Fact]
    public void AfterStepEnded_ResolveDidNotSucceed_PassesWithNoChange()
    {
        // A failed Resolve stops the run; a Check added after it would judge a broken merge.
        var run = Around(Resolve(1));

        var decision = Ended(run, 3, succeeded: false);

        decision.Outcome.ShouldBe(LoopOutcome.Passes);
        decision.Change.ShouldBeNull();
    }

    [Fact]
    public void AfterStepEnded_LandCheckFails_AddsALandFixAndCheckAtTheResolvesRound()
    {
        // The Land loop answers its own Check, and its Fix is marked so it never opens the base merge.
        var run = Around(
            ReviewStep(W, null),
            CheckStep(W, null, CheckAgent, CheckModel, RunStage.Review),
            Resolve(1),
            CheckStep(LL, 1, CheckAgent, CheckModel, RunStage.Delivery));

        var decision = Ended(run, 6, check: CheckVerdict.Fail);

        decision.Loop.ShouldBe(LL);
        decision.Outcome.ShouldBe(LoopOutcome.Again);
        decision.EndsAsFixRequested.ShouldBeTrue();
        decision.SentenceAdded.ShouldBe("A fix and another check follow.");
        AssertChange(decision.Change, 6, 8, RunStepKind.Check, RunStage.Delivery, added: 2);
        AssertStep(decision.Change!.Added[0], "Fix", RunStepKind.Edit, RunPerformer.Agent, EditAgent, EditModel, null, LL, 1);
        decision.Change.Added[0].ForACheck.ShouldBe(true);
        AssertStep(decision.Change.Added[1], "Check", RunStepKind.Check, RunPerformer.Agent, CheckAgent, CheckModel, null, LL, 1);
    }

    [Fact]
    public void AfterStepEnded_LandCheckFailsAtAnotherRound_AddsTheFixAndCheckAtTheResolvesRound()
    {
        // The Land Check carries an older round than the Resolve, so the Resolve must decide the round.
        var run = Around(
            ReviewStep(W, null),
            CheckStep(W, null, CheckAgent, CheckModel, RunStage.Review),
            Resolve(2),
            CheckStep(LL, 1, CheckAgent, CheckModel, RunStage.Delivery));

        var decision = Ended(run, 6, check: CheckVerdict.Fail);

        AssertStep(decision.Change!.Added[0], "Fix", RunStepKind.Edit, RunPerformer.Agent, EditAgent, EditModel, null, LL, 2);
        AssertStep(decision.Change.Added[1], "Check", RunStepKind.Check, RunPerformer.Agent, CheckAgent, CheckModel, null, LL, 2);
    }

    [Fact]
    public void AfterStepEnded_LandCheckFailsWithNoFewerFailures_AsksThePerson()
    {
        // The same count as the Check before it is no progress, so another Fix would only spend a round.
        var run = Around(
            ReviewStep(W, null),
            CheckStep(W, null, stage: RunStage.Review),
            Resolve(1),
            CheckStep(LL, 1, stage: RunStage.Delivery) with { CheckVerdict = CheckVerdict.Fail, Findings = Failures(2) },
            Fix(LL, 1) with { ForACheck = true },
            CheckStep(LL, 1, stage: RunStage.Delivery));

        var decision = Ended(run, 8, check: CheckVerdict.Fail, findings: Failures(2));

        decision.Loop.ShouldBe(LL);
        decision.Outcome.ShouldBe(LoopOutcome.AskThePerson);
        decision.EndsAsFixRequested.ShouldBeTrue();
        AssertDecision(
            decision.Change!.Added[0],
            LL,
            1,
            "The check after the fix still reports 2 failures, no fewer than 2 before it.");
        decision.Change.Added[0].ForACheck.ShouldBe(true);
    }

    [Fact]
    public void AfterStepEnded_LandCheckAtItsLimitWithNoFewerFailures_AsksBecauseOfNoFewerFailures()
    {
        // No progress is checked before the limit, so the person reads why the fixes stalled.
        var run = Around(
            ReviewStep(W, null),
            CheckStep(W, null, stage: RunStage.Review),
            Resolve(1),
            CheckStep(LL, 1, stage: RunStage.Delivery) with
            {
                CheckVerdict = CheckVerdict.Fail,
                Findings = Failures(2),
                MaxFixes = 1,
            },
            Fix(LL, 1) with { ForACheck = true },
            CheckStep(LL, 1, stage: RunStage.Delivery) with { MaxFixes = 1 });

        var decision = Ended(run, 8, check: CheckVerdict.Fail, findings: Failures(2));

        decision.Outcome.ShouldBe(LoopOutcome.AskThePerson);
        decision.Change!.Added.ShouldHaveSingleItem().Detail.ShouldBe(
            "The check after the fix still reports 2 failures, no fewer than 2 before it.");
    }

    [Fact]
    public void AfterStepEnded_LandCheckFailsWithFewerFailures_AddsAnotherFix()
    {
        // Fewer failures than the Check before is progress, so the Land loop goes round again.
        var run = Around(
            ReviewStep(W, null),
            CheckStep(W, null, stage: RunStage.Review),
            Resolve(1),
            CheckStep(LL, 1, stage: RunStage.Delivery) with { CheckVerdict = CheckVerdict.Fail, Findings = Failures(3) },
            Fix(LL, 1) with { ForACheck = true },
            CheckStep(LL, 1, stage: RunStage.Delivery));

        var decision = Ended(run, 8, check: CheckVerdict.Fail, findings: Failures(2));

        decision.Loop.ShouldBe(LL);
        decision.Outcome.ShouldBe(LoopOutcome.Again);
        decision.EndsAsFixRequested.ShouldBeTrue();
    }

    [Fact]
    public void AfterStepEnded_LandCheckAtTheFixBound_AsksThePerson()
    {
        // The person's fixes a failing Check gets, copied onto the Land-loop Check, stop the loop.
        var run = Around(
            ReviewStep(W, null),
            CheckStep(W, null, stage: RunStage.Review),
            Resolve(1),
            CheckStep(LL, 1, stage: RunStage.Delivery) with { CheckVerdict = CheckVerdict.Fail, MaxFixes = 1 },
            Fix(LL, 1) with { ForACheck = true },
            CheckStep(LL, 1, stage: RunStage.Delivery) with { MaxFixes = 1 });

        var decision = Ended(run, 8, check: CheckVerdict.Fail);

        decision.Outcome.ShouldBe(LoopOutcome.AskThePerson);
        AssertDecision(decision.Change!.Added[0], LL, 1, "One round of fixes did not make the check pass.");
    }

    [Fact]
    public void AfterStepEnded_LandCheckSaysBlocked_AsksThePersonWithNoFix()
    {
        // The agent cannot fix the machine, so the Land loop asks at once with no Fix.
        var run = Around(
            ReviewStep(W, null),
            CheckStep(W, null, stage: RunStage.Review),
            Resolve(1),
            CheckStep(LL, 1, stage: RunStage.Delivery));

        var decision = Ended(run, 6, check: CheckVerdict.Blocked);

        decision.Loop.ShouldBe(LL);
        decision.Outcome.ShouldBe(LoopOutcome.AskThePerson);
        decision.EndsAsFixRequested.ShouldBeTrue();
        AssertDecision(
            decision.Change!.Added[0],
            LL,
            1,
            "The check was blocked by something outside the change, so no fix was tried.");
        decision.Change.Added[0].ForACheck.ShouldBe(true);
    }

    [Fact]
    public void AfterStepEnded_LandFix_AddsNothing()
    {
        // The Check after the Fix was added with it, so deciding at the Fix too would double the round.
        var run = Around(
            ReviewStep(W, null),
            CheckStep(W, null, stage: RunStage.Review),
            Resolve(1),
            CheckStep(LL, 1, stage: RunStage.Delivery),
            Fix(LL, 1) with { ForACheck = true });

        Ended(run, 7).ShouldBeSameAs(LoopDecision.NothingToDo);
    }

    [Fact]
    public void AfterStepEnded_LandCheckPasses_Passes()
    {
        // A Fix or a decision after a PASS would hold back a change that is ready to land.
        var run = Around(
            ReviewStep(W, null),
            CheckStep(W, null, stage: RunStage.Review),
            Resolve(1),
            CheckStep(LL, 1, stage: RunStage.Delivery));

        Ended(run, 6, check: CheckVerdict.Pass).Outcome.ShouldBe(LoopOutcome.Passes);
    }

    [Fact]
    public void AfterStepEnded_LandCheckAfterAPassingCheck_StartsANewStretch()
    {
        // A Resolve's Check fails with 1, a Fix makes it pass, a Drop before Land adds another Check,
        // and the stretch from there starts its own low: 1 failure after 2 is progress, so another Fix
        // follows. Carried over, the earlier low of 1 would pause it.
        var run = Around(
            ReviewStep(W, null),
            CheckStep(W, null, stage: RunStage.Review),
            Resolve(1),
            CheckStep(LL, 1, stage: RunStage.Delivery) with { CheckVerdict = CheckVerdict.Fail, Findings = Failures(1) },
            Fix(LL, 1) with { ForACheck = true },
            CheckStep(LL, 1, stage: RunStage.Delivery) with { CheckVerdict = CheckVerdict.Pass },
            LockedFilesDecision(RunStage.Delivery) with { Decision = DecideAnswer.Drop, State = RunStepState.Succeeded },
            CheckStep(LL, 1, stage: RunStage.Delivery) with { CheckVerdict = CheckVerdict.Fail, Findings = Failures(2) },
            Fix(LL, 1) with { ForACheck = true },
            CheckStep(LL, 1, stage: RunStage.Delivery));

        var decision = Ended(run, 12, check: CheckVerdict.Fail, findings: Failures(1));

        decision.Outcome.ShouldBe(LoopOutcome.Again);
        decision.EndsAsFixRequested.ShouldBeTrue();
        decision.Change!.Added.Count.ShouldBe(2);
        decision.Change.Added[0].ForACheck.ShouldBe(true);
    }

    [Fact]
    public void AfterStepEnded_LandCheckThatSucceededWithNoVerdict_EndsTheStretch()
    {
        // A Check that succeeded with no verdict has passed too, so the low and Fix count before it
        // do not carry into the next stretch.
        var run = Around(
            ReviewStep(W, null),
            CheckStep(W, null, stage: RunStage.Review),
            Resolve(1),
            CheckStep(LL, 1, stage: RunStage.Delivery) with { CheckVerdict = CheckVerdict.Fail, Findings = Failures(1) },
            Fix(LL, 1) with { ForACheck = true },
            CheckStep(LL, 1, stage: RunStage.Delivery) with { State = RunStepState.Succeeded },
            CheckStep(LL, 1, stage: RunStage.Delivery) with { CheckVerdict = CheckVerdict.Fail, Findings = Failures(4) },
            Fix(LL, 1) with { ForACheck = true },
            CheckStep(LL, 1, stage: RunStage.Delivery));

        var decision = Ended(run, 11, check: CheckVerdict.Fail, findings: Failures(3));

        decision.Outcome.ShouldBe(LoopOutcome.Again);
        decision.Change!.Added.Count.ShouldBe(2);
    }

    [Fact]
    public void AfterStepEnded_LandCheckUnnamedFailure_CountsAsItsOnePress()
    {
        // A FAIL that named no failure is stored as one unnamed press, so it is no progress against
        // a Check that pressed one before it.
        var run = Around(
            ReviewStep(W, null),
            CheckStep(W, null, stage: RunStage.Review),
            Resolve(1),
            CheckStep(LL, 1, stage: RunStage.Delivery) with { CheckVerdict = CheckVerdict.Fail, Findings = UnnamedFailure() },
            Fix(LL, 1) with { ForACheck = true },
            CheckStep(LL, 1, stage: RunStage.Delivery));

        var decision = Ended(run, 8, check: CheckVerdict.Fail, findings: UnnamedFailure());

        decision.Outcome.ShouldBe(LoopOutcome.AskThePerson);
        decision.Change!.Added[0].Detail.ShouldNotBeNull().ShouldContain("no fewer than 1", Case.Sensitive);
    }

    [Fact]
    public void AfterStepEnded_FlagWithRevise_AsksWithTheFlagsReason()
    {
        // A flag is a question only the person can answer; another round would guess at it.
        var run = Around(ReviewStep(W, null), CheckStep(W, null, stage: RunStage.Review));
        var flag = new Flag { Category = "conflict", Question = "Which wins?" };

        var decision = Ended(run, 3, verdict: ReviewVerdict.Revise, flag: flag);

        decision.Outcome.ShouldBe(LoopOutcome.AskThePerson);
        decision.Change!.Added[0].Detail.ShouldBe("conflict: Which wins?");
    }

    [Fact]
    public void AfterStepEnded_FlagWithAFindingMarkedAgain_AsksWithTheFlagsReason()
    {
        // The flag is the person's question; the repeated-finding reason would hide it.
        var run = Around(ReviewStep(W, null), CheckStep(W, null, stage: RunStage.Review));
        var flag = new Flag { Category = "conflict", Question = "Which wins?" };

        var decision = Ended(run, 3, verdict: ReviewVerdict.Revise, flag: flag, noProgress: true);

        decision.Change!.Added[0].Detail.ShouldBe("conflict: Which wins?");
    }

    [Fact]
    public void AfterStepEnded_StepFailedThatIsNotAFailingCheck_PassesWithNoChange()
    {
        // The coordinator stops a run only on a failed step its loop passes; a loop that answered
        // one would have it moved as finished, and the run would walk past the failure.
        var run = Around(ReviewStep(W, null), CheckStep(W, null, stage: RunStage.Review));
        var flag = new Flag { Category = "scope", Question = "Is this inside the card?" };

        var decision = Ended(run, 3, succeeded: false, verdict: ReviewVerdict.Revise, flag: flag, noProgress: true);

        decision.Outcome.ShouldBe(LoopOutcome.Passes);
        decision.Change.ShouldBeNull();
        decision.SentenceAdded.ShouldBeNull();
    }

    // Adding some steps.

    [Fact]
    public void AddSomeSteps_ZeroOnTheCheckLoop_GivesTheCheckAloneInTheSameRound()
    {
        // After a block there is nothing to fix, and the round stays so the bound counts from the
        // decision (#173).
        var run = Around(ReviewStep(W, null), CheckStep(W, null, CheckAgent, CheckModel, RunStage.Review));

        var added = LoopRules.AddSomeSteps(run, CL, 4, 2, 0);

        var check = added.ShouldHaveSingleItem();
        AssertStep(check, "Check", RunStepKind.Check, RunPerformer.Agent, CheckAgent, CheckModel, null, CL, 2);
    }

    [Fact]
    public void AddSomeSteps_ZeroOnTheReviewLoop_Throws()
    {
        // Only a Check is run again without a Fix; a review would go round changing nothing.
        var run = Around(ReviewStep(W, null), CheckStep(W, null));

        Should.Throw<ArgumentOutOfRangeException>(() => LoopRules.AddSomeSteps(run, RL, 4, 0, 0)).ShouldBeOfType<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void AddSomeSteps_ZeroOnTheLandLoop_GivesAFixAndTheCheckInTheSameRound()
    {
        // A failing Land-loop Check gets its own Fix, marked so it never opens the base merge.
        var run = Around(
            ReviewStep(W, null),
            CheckStep(W, null, CheckAgent, CheckModel, RunStage.Review) with { MaxFixes = 2 },
            Resolve(1),
            CheckStep(LL, 1, CheckAgent, CheckModel, RunStage.Delivery) with { MaxFixes = 2 });

        var added = LoopRules.AddSomeSteps(run, LL, 7, 1, 0);

        added.Count.ShouldBe(2);
        AssertStep(added[0], "Fix", RunStepKind.Edit, RunPerformer.Agent, EditAgent, EditModel, null, LL, 1);
        added[0].ForACheck.ShouldBe(true);
        AssertStep(added[1], "Check", RunStepKind.Check, RunPerformer.Agent, CheckAgent, CheckModel, 2, LL, 1);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(-1)]
    public void AddSomeSteps_KOtherThanZeroOrOne_Throws(int k)
    {
        // Rounds are added one at a time; any other k would skip or repeat a counted round.
        var run = Around(ReviewStep(W, null), CheckStep(W, null));

        Should.Throw<ArgumentOutOfRangeException>(() => LoopRules.AddSomeSteps(run, CL, 4, 0, k)).ShouldBeOfType<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void AddSomeSteps_OneOnTheLandLoop_GivesOneResolve()
    {
        // The Land loop's Check is added only once its Resolve succeeds, so a round is one Resolve.
        var run = Around(ReviewStep(W, null), CheckStep(W, null));

        var added = LoopRules.AddSomeSteps(run, LL, 5, 0, 1);

        AssertStep(added.ShouldHaveSingleItem(), "Resolve", RunStepKind.Edit, RunPerformer.Agent, EditAgent, EditModel, null, LL, 1);
    }

    [Fact]
    public void AddSomeSteps_NoReviewToCopy_Throws()
    {
        // A Review made up from nothing would have no agent, model or bound to run with.
        var run = Around(CheckStep(W, null));

        Should.Throw<InvalidOperationException>(() => LoopRules.AddSomeSteps(run, RL, 3, 0, 1)).ShouldBeOfType<InvalidOperationException>();
    }

    [Fact]
    public void AddSomeSteps_NoCheckToCopy_Throws()
    {
        // A Check made up from nothing would have no agent or model to run with.
        var run = Around(ReviewStep(W, null));

        Should.Throw<InvalidOperationException>(() => LoopRules.AddSomeSteps(run, CL, 3, 0, 1)).ShouldBeOfType<InvalidOperationException>();
    }

    // Before Land.

    [Fact]
    public void TriesBeforeLand_FreshLand_ReturnsTrue()
    {
        // Landing without a trial merge could publish a branch that conflicts with the base.
        LoopRules.TriesBeforeLand(Around(CheckStep(W, null))).ShouldBeTrue();
    }

    [Fact]
    public void TriesBeforeLand_LandContinuedWithoutResolution_ReturnsFalse()
    {
        // The person continued without resolution, landing without the base merged in; a trial would
        // bring the decision back.
        LoopRules.TriesBeforeLand(Around(CheckStep(W, null), Decision(LL, 0, RunStage.Delivery, DecideAnswer.ContinueWithoutResolution))).ShouldBeFalse();
    }

    [Fact]
    public void TriesBeforeLand_ContinuedWithoutResolutionAtALandCheckDecision_ReturnsTrue()
    {
        // Only a conflict decision skips the trial merge; a Check decision continued without
        // resolution still runs it again before Land.
        var run = Around(
            ReviewStep(W, null),
            CheckStep(W, null, stage: RunStage.Review),
            Resolve(1),
            CheckStep(LL, 1, stage: RunStage.Delivery) with { CheckVerdict = CheckVerdict.Fail },
            Decision(LL, 1, RunStage.Delivery, DecideAnswer.ContinueWithoutResolution) with { ForACheck = true });

        LoopRules.LandContinuedWithoutResolution(run).ShouldBeFalse();
        LoopRules.TriesBeforeLand(run).ShouldBeTrue();
    }

    [Fact]
    public void AfterTrial_NothingConflicts_PassesWithNoChange()
    {
        // A clean branch lands at once, with no Resolve to spend an agent on.
        var decision = LoopRules.AfterTrial(Around(CheckStep(W, null)), []);

        decision.Outcome.ShouldBe(LoopOutcome.Passes);
        decision.Change.ShouldBeNull();
    }

    [Fact]
    public void AfterTrial_ConflictsWithResolvesLeft_AddsAResolveBeforeLand()
    {
        // A conflict is the tool's to resolve while rounds are left. Land is last, at 5, and the
        // Resolve goes after the step before it.
        var run = Around(ReviewStep(W, null), CheckStep(W, null, CheckAgent, CheckModel, RunStage.Review));

        var decision = LoopRules.AfterTrial(run, ["a.cs"]);

        decision.Loop.ShouldBe(LL);
        decision.Outcome.ShouldBe(LoopOutcome.Again);
        AssertChange(decision.Change, 4, 6, RunStepKind.Check, RunStage.Delivery, added: 1);
        AssertStep(decision.Change!.Added[0], "Resolve", RunStepKind.Edit, RunPerformer.Agent, EditAgent, EditModel, null, LL, 1);
    }

    [Fact]
    public void AfterTrial_ConflictsAfterAResolve_AddsTheNextRound()
    {
        // Each Resolve carries the next round, or the bound would never be reached.
        var run = Around(
            ReviewStep(W, null),
            CheckStep(W, null, stage: RunStage.Review),
            Resolve(1), CheckStep(LL, 1, stage: RunStage.Delivery));

        var decision = LoopRules.AfterTrial(run, ["a.cs"]);

        AssertStep(decision.Change!.Added.ShouldHaveSingleItem(), "Resolve", RunStepKind.Edit, RunPerformer.Agent, EditAgent, EditModel, null, LL, 2);
    }

    [Fact]
    public void AfterTrial_TheSameFileConflictsAgain_AsksThePerson()
    {
        // The base moved under the same file, so another Resolve would try the same fix again.
        var run = Around(
            ReviewStep(W, null),
            CheckStep(W, null, stage: RunStage.Review),
            Resolve(1) with { ConflictedFiles = ["a.cs"] },
            CheckStep(LL, 1, stage: RunStage.Delivery)) with { BaseBranch = "main" };

        var decision = LoopRules.AfterTrial(run, ["a.cs", "b.cs"]);

        decision.Loop.ShouldBe(LL);
        decision.Outcome.ShouldBe(LoopOutcome.AskThePerson);
        AssertDecision(
            decision.Change!.Added[0],
            LL,
            1,
            "The base branch main changed again and touched the same files the last resolve fixed: a.cs.");
        decision.Change.Added[0].ConflictedFiles.ShouldBe(["a.cs", "b.cs"]);
    }

    [Fact]
    public void AfterTrial_OnlyNewFilesConflict_AddsAnotherResolve()
    {
        // A file the trial before never named is a new conflict, not the same one coming back.
        var run = Around(
            ReviewStep(W, null),
            CheckStep(W, null, stage: RunStage.Review),
            Resolve(1) with { ConflictedFiles = ["a.cs"] },
            CheckStep(LL, 1, stage: RunStage.Delivery));

        var decision = LoopRules.AfterTrial(run, ["b.cs"]);

        decision.Outcome.ShouldBe(LoopOutcome.Again);
        AssertStep(decision.Change!.Added.ShouldHaveSingleItem(), "Resolve", RunStepKind.Edit, RunPerformer.Agent, EditAgent, EditModel, null, LL, 2);
        decision.Change.Added[0].ConflictedFiles.ShouldBe(["b.cs"]);
    }

    [Fact]
    public void AfterTrial_ConflictsWithNoResolvesLeft_AsksThePerson()
    {
        // Resolving without end would spend agents for nothing, so the person decides at the bound
        // (#167). Three Resolves have been tried, each followed by its Check.
        var run = AfterThreeResolves();

        var decision = LoopRules.AfterTrial(run, ["a.cs", "b.cs"]);

        decision.Loop.ShouldBe(LL);
        decision.Outcome.ShouldBe(LoopOutcome.AskThePerson);
        AssertChange(decision.Change, 10, 12, RunStepKind.Check, RunStage.Delivery, added: 1);
        decision.Change!.AddsADecision.ShouldBeTrue();
        AssertDecision(
            decision.Change.Added[0],
            LL,
            3,
            "The branch still conflicts with main after three rounds of resolving it: a.cs, b.cs.");
    }

    [Fact]
    public void AfterTrial_LandCarryingItsOwnLimit_AsksAtThatLimit()
    {
        // One try at the conflict, as the person set it: after the first Resolve the next conflict
        // asks rather than resolving again.
        var run = Around(
            ReviewStep(W, null),
            CheckStep(W, null, stage: RunStage.Review),
            Resolve(1),
            CheckStep(LL, 1, stage: RunStage.Delivery)) with { BaseBranch = "main" };

        run = run.WithStep(run.Steps.Count - 1, land => land with { MaxFixes = 1 });

        LoopRules.AfterTrial(run, ["a.cs"]).Outcome.ShouldBe(LoopOutcome.AskThePerson);
    }

    [Fact]
    public void AfterTrial_ConflictsWithNoResolvesLeft_AsksInTheStageOfTheStepBeforeLand()
    {
        // Only the Resolve and its Check go into Delivery after a step of another stage; the decision
        // keeps the stage of the step before it (#271).
        var run = AfterThreeResolves();
        run = run.WithStep(10, step => step with { Stage = RunStage.Review });

        var decision = LoopRules.AfterTrial(run, ["a.cs"]);

        decision.Change!.Stage.ShouldBe(RunStage.Review);
    }

    [Fact]
    public void AfterTrial_ConflictsInManyFiles_NamesFiveAndCountsTheRest()
    {
        // The decision's reason is read on the board, where a long list of files would bury it.
        var run = AfterThreeResolves();

        var decision = LoopRules.AfterTrial(run, ["a", "b", "c", "d", "e", "f", "g"]);

        decision.Change!.Added[0].Detail.ShouldEndWith("a, b, c, d, e, and 2 more.", Case.Sensitive);
    }

    [Fact]
    public void AfterTrial_ConflictsAfterALandDecision_CountsFromTheDecision()
    {
        // Continue with feedback grants a fresh three: one Resolve has run since the decision, so the
        // next is round 5.
        var run = Around(
            ReviewStep(W, null),
            CheckStep(W, null, stage: RunStage.Review),
            Resolve(1), CheckStep(LL, 1, stage: RunStage.Delivery),
            Resolve(2), CheckStep(LL, 2, stage: RunStage.Delivery),
            Resolve(3), CheckStep(LL, 3, stage: RunStage.Delivery),
            Decision(LL, 3, RunStage.Delivery, DecideAnswer.ContinueWithFeedback),
            Resolve(4), CheckStep(LL, 4, stage: RunStage.Delivery));

        var decision = LoopRules.AfterTrial(run, ["a.cs"]);

        decision.Outcome.ShouldBe(LoopOutcome.Again);
        decision.Change!.Added[0].Round.ShouldBe(5);
    }

    [Fact]
    public void AfterTrial_AfterACheckDecisionAndTwoResolves_CountsOnlyTheResolves()
    {
        // A Land check decision restarts the conflict count, and the Fixes it adds are not rounds of it.
        var run = Around(
            ReviewStep(W, null),
            CheckStep(W, null, stage: RunStage.Review),
            Resolve(1), CheckStep(LL, 1, stage: RunStage.Delivery),
            Decision(LL, 1, RunStage.Delivery) with { ForACheck = true },
            Resolve(2),
            CheckStep(LL, 2, stage: RunStage.Delivery) with { CheckVerdict = CheckVerdict.Fail, Findings = Failures(1) },
            Fix(LL, 2) with { ForACheck = true },
            CheckStep(LL, 2, stage: RunStage.Delivery),
            Resolve(3), CheckStep(LL, 3, stage: RunStage.Delivery)) with { BaseBranch = "main" };

        var decision = LoopRules.AfterTrial(run, ["a.cs"]);

        decision.Outcome.ShouldBe(LoopOutcome.Again);
        decision.Change!.Added[0].Round.ShouldBe(4);
    }

    [Fact]
    public void AfterTrial_AfterACheckDecisionAndTwoResolvesAtALandLimitOfTwo_AsksThePerson()
    {
        // At the limit the count must see both Resolves; stopping at the Land Fix would count one
        // and add a Resolve the limit no longer allows.
        var run = Around(
            ReviewStep(W, null),
            CheckStep(W, null, stage: RunStage.Review),
            Resolve(1), CheckStep(LL, 1, stage: RunStage.Delivery),
            Decision(LL, 1, RunStage.Delivery) with { ForACheck = true },
            Resolve(2),
            CheckStep(LL, 2, stage: RunStage.Delivery) with { CheckVerdict = CheckVerdict.Fail, Findings = Failures(1) },
            Fix(LL, 2) with { ForACheck = true },
            CheckStep(LL, 2, stage: RunStage.Delivery),
            Resolve(3), CheckStep(LL, 3, stage: RunStage.Delivery)) with { BaseBranch = "main" };

        run = run.WithStep(run.Steps.Count - 1, land => land with { MaxFixes = 2 });

        var decision = LoopRules.AfterTrial(run, ["a.cs"]);

        decision.Outcome.ShouldBe(LoopOutcome.AskThePerson);
    }

    [Fact]
    public void AfterTrial_AConflictJudgeDecisionBetweenTwoResolves_CountsFromTheLandDecisionBeforeIt()
    {
        // A judge's pause outside a loop does not restart the conflict tries: the count walks past
        // it to the Land loop's own decision at round 1, so two rounds have passed, under the limit
        // of 3. Stopping at the judge's decision would count three and ask the person instead.
        var run = Around(
            ReviewStep(W, null),
            CheckStep(W, null, stage: RunStage.Review),
            Resolve(1), CheckStep(LL, 1, stage: RunStage.Delivery),
            Decision(LL, 1, RunStage.Delivery),
            Resolve(2), CheckStep(LL, 2, stage: RunStage.Delivery),
            ConflictJudgeDecision(RunStage.Delivery),
            Resolve(3), CheckStep(LL, 3, stage: RunStage.Delivery)) with { BaseBranch = "main" };

        var decision = LoopRules.AfterTrial(run, ["a.cs"]);

        decision.Outcome.ShouldBe(LoopOutcome.Again);
        decision.Change!.Added[0].Round.ShouldBe(4);
    }

    [Fact]
    public void AfterTrial_RunStoredWithCheckLoopStepsInsideLand_StillCountsTheResolves()
    {
        // A run stored before the Land loop owned its Check holds the check loop's steps between
        // Resolves; they run inside the Land loop, so its count passes over them as before.
        var run = Around(
            ReviewStep(W, null),
            CheckStep(W, null, stage: RunStage.Review),
            Resolve(1),
            CheckStep(CL, 1, stage: RunStage.Delivery),
            Decision(CL, 1, RunStage.Delivery, DecideAnswer.ContinueWithFeedback),
            Resolve(2),
            CheckStep(CL, 2, stage: RunStage.Delivery));

        var decision = LoopRules.AfterTrial(run, ["a.cs"]);

        decision.Outcome.ShouldBe(LoopOutcome.Again);
        AssertStep(decision.Change!.Added.ShouldHaveSingleItem(), "Resolve", RunStepKind.Edit, RunPerformer.Agent, EditAgent, EditModel, null, LL, 3);
    }

    // After an answer.

    [Fact]
    public void AfterAnswer_ContinueWithFeedbackAtADecisionAFixRaised_DropsTheWaitingReviewAndAddsTheNextRound()
    {
        // Kept, the Review queued behind the flagging Fix would judge the round twice.
        var run = Around(ReviewStep(W, null), Fix(RL, 1), Decision(RL, 1, RunStage.Review), ReviewStep(RL, 1), CheckStep(W, null));

        var decision = LoopRules.AfterAnswer(run, 5, DecideAnswer.ContinueWithFeedback);

        decision.Loop.ShouldBe(RL);
        decision.Outcome.ShouldBe(LoopOutcome.Again);
        AssertChange(decision.Change, 5, 9, RunStepKind.Approve, RunStage.Review, added: 2);
        decision.Change!.Answer.ShouldBe(DecideAnswer.ContinueWithFeedback);
        decision.Change.DropsTheLoopsWaitingSteps.ShouldBeTrue();
        decision.Change.AddsADecision.ShouldBeFalse();
        AssertStep(decision.Change.Added[0], "Fix", RunStepKind.Edit, RunPerformer.Agent, EditAgent, EditModel, null, RL, 2);
        AssertStep(decision.Change.Added[1], "Review", RunStepKind.Review, RunPerformer.Agent, ReviewAgent, ReviewModel, 2, RL, 2);
    }

    [Fact]
    public void AfterAnswer_ContinueWithFeedbackAtADecisionAFixRaised_GivesTodaysList()
    {
        // The code before #268 inserted a Fix before the waiting Review and renumbered that Review.
        // The list written out here is what it built, and what one rule must still build.
        var run = Around(ReviewStep(W, null), Fix(RL, 1), Decision(RL, 1, RunStage.Review), ReviewStep(RL, 1), CheckStep(W, null));

        var applied = run.Applying(LoopRules.AfterAnswer(run, 5, DecideAnswer.ContinueWithFeedback).Change!);

        Marks(applied).ShouldBe([
                ("Prepare", W, null), ("Plan", W, null), ("Edit", W, null), ("Review", W, null),
                ("Fix", RL, 1), ("Decide", RL, 1),
                ("Fix", RL, 2), ("Review", RL, 2),
                ("Check", W, null), ("Land", W, null),
            ]);
        applied.Steps[5].Decision.ShouldBe(DecideAnswer.ContinueWithFeedback);
    }

    [Fact]
    public void AfterAnswer_ContinueWithFeedbackAtAnyOtherReviewDecision_AddsAFixAndAReview()
    {
        // A review decision no Fix raised has nothing waiting behind it, so Continue with feedback
        // only adds the next round.
        var run = Around(ReviewStep(W, null), Decision(RL, 0, RunStage.Review), ReviewStep(W, null) with { Name = "Second" });

        var decision = LoopRules.AfterAnswer(run, 4, DecideAnswer.ContinueWithFeedback);

        AssertChange(decision.Change, 4, 7, RunStepKind.Approve, RunStage.Review, added: 2);
        decision.Change!.Answer.ShouldBe(DecideAnswer.ContinueWithFeedback);
        AssertStep(decision.Change.Added[0], "Fix", RunStepKind.Edit, RunPerformer.Agent, EditAgent, EditModel, null, RL, 1);
        AssertStep(decision.Change.Added[1], "Review", RunStepKind.Review, RunPerformer.Agent, ReviewAgent, ReviewModel, 2, RL, 1);
    }

    [Fact]
    public void AfterAnswer_ContinueWithoutResolutionAtAReviewDecision_RecordsTheAnswerAndDropsOnly()
    {
        // Continuing without resolution takes the review as it is, so no round the loop had queued may run.
        var run = Around(ReviewStep(W, null), Decision(RL, 0, RunStage.Review), CheckStep(W, null));

        var decision = LoopRules.AfterAnswer(run, 4, DecideAnswer.ContinueWithoutResolution);

        decision.Loop.ShouldBe(RL);
        decision.Outcome.ShouldBe(LoopOutcome.Passes);
        AssertChange(decision.Change, 4, 7, RunStepKind.Approve, RunStage.Review, added: 0);
        decision.Change!.Answer.ShouldBe(DecideAnswer.ContinueWithoutResolution);
        decision.Change.DropsTheLoopsWaitingSteps.ShouldBeTrue();
    }

    [Fact]
    public void AfterAnswer_ContinueWithoutResolutionAtADecisionAFixRaised_DropsTheWaitingReview()
    {
        // A Review left waiting after continuing without resolution would judge the change again,
        // and could ask again.
        var run = Around(ReviewStep(W, null), Fix(RL, 1), Decision(RL, 1, RunStage.Review), ReviewStep(RL, 1), CheckStep(W, null));

        var applied = run.Applying(LoopRules.AfterAnswer(run, 5, DecideAnswer.ContinueWithoutResolution).Change!);

        Marks(applied).ShouldBe([
                ("Prepare", W, null), ("Plan", W, null), ("Edit", W, null), ("Review", W, null),
                ("Fix", RL, 1), ("Decide", RL, 1),
                ("Check", W, null), ("Land", W, null),
            ]);
        applied.Steps[5].Decision.ShouldBe(DecideAnswer.ContinueWithoutResolution);
    }

    [Fact]
    public void AfterAnswer_ContinueWithFeedbackAtACheckDecisionAfterFail_AddsAFixAndACheck()
    {
        // Continue with feedback grants a fresh three, so the next round follows on from the decision's.
        var run = Around(
            ReviewStep(W, null),
            CheckStep(W, null, CheckAgent, CheckModel, RunStage.Review) with { CheckVerdict = CheckVerdict.Fail },
            Decision(CL, 3, RunStage.Review));

        var decision = LoopRules.AfterAnswer(run, 5, DecideAnswer.ContinueWithFeedback);

        decision.Loop.ShouldBe(CL);
        decision.Outcome.ShouldBe(LoopOutcome.Again);
        AssertChange(decision.Change, 5, 7, RunStepKind.Approve, RunStage.Review, added: 2);
        decision.Change!.Answer.ShouldBe(DecideAnswer.ContinueWithFeedback);
        decision.Change.DropsTheLoopsWaitingSteps.ShouldBeTrue();
        AssertStep(decision.Change.Added[0], "Fix", RunStepKind.Edit, RunPerformer.Agent, EditAgent, EditModel, null, CL, 4);
        AssertStep(decision.Change.Added[1], "Check", RunStepKind.Check, RunPerformer.Agent, CheckAgent, CheckModel, null, CL, 4);
    }

    [Fact]
    public void AfterAnswer_ContinueWithFeedbackAtACheckDecisionAfterBlocked_AddsTheCheckAlone()
    {
        // No Fix, and the Check keeps the decision's round: the bound counts from the decision (#173).
        var run = Around(
            ReviewStep(W, null),
            CheckStep(W, null, CheckAgent, CheckModel, RunStage.Review) with { CheckVerdict = CheckVerdict.Blocked },
            Decision(CL, 2, RunStage.Review));

        var decision = LoopRules.AfterAnswer(run, 5, DecideAnswer.ContinueWithFeedback);

        AssertChange(decision.Change, 5, 7, RunStepKind.Approve, RunStage.Review, added: 1);
        AssertStep(decision.Change!.Added[0], "Check", RunStepKind.Check, RunPerformer.Agent, CheckAgent, CheckModel, null, CL, 2);
    }

    [Fact]
    public void AfterAnswer_ContinueWithFeedbackAtACheckDecision_AddsTheStepsInTheChecksStage()
    {
        // A loop lives only inside its stage (ADR-008), so its round is drawn where its Check is.
        var run = Around(
            CheckStep(W, null, stage: RunStage.Implementation) with { CheckVerdict = CheckVerdict.Fail },
            Decision(CL, 0, RunStage.Implementation));

        var decision = LoopRules.AfterAnswer(run, 4, DecideAnswer.ContinueWithFeedback);

        decision.Change!.Stage.ShouldBe(RunStage.Implementation);
    }

    [Fact]
    public void AfterAnswer_ContinueWithoutResolutionAtACheckDecision_RecordsTheAnswerAndDropsOnly()
    {
        // Continuing without resolution goes on without a passing Check, so no Fix or Check may follow.
        var run = Around(
            ReviewStep(W, null),
            CheckStep(W, null, stage: RunStage.Review) with { CheckVerdict = CheckVerdict.Fail },
            Decision(CL, 0, RunStage.Review));

        var decision = LoopRules.AfterAnswer(run, 5, DecideAnswer.ContinueWithoutResolution);

        decision.Loop.ShouldBe(CL);
        decision.Outcome.ShouldBe(LoopOutcome.Passes);
        AssertChange(decision.Change, 5, 7, RunStepKind.Approve, RunStage.Review, added: 0);
        decision.Change!.Answer.ShouldBe(DecideAnswer.ContinueWithoutResolution);
        decision.Change.DropsTheLoopsWaitingSteps.ShouldBeTrue();
    }

    [Fact]
    public void AfterAnswer_ContinueWithFeedbackAtALandDecision_AddsAResolveOfTheNextRound()
    {
        // The Resolve carries the next round, so the fresh three count from the decision.
        var run = AfterThreeResolves(withDecision: true);

        var decision = LoopRules.AfterAnswer(run, 11, DecideAnswer.ContinueWithFeedback);

        decision.Loop.ShouldBe(LL);
        decision.Outcome.ShouldBe(LoopOutcome.Again);
        AssertChange(decision.Change, 11, 13, RunStepKind.Approve, RunStage.Delivery, added: 1);
        decision.Change!.Answer.ShouldBe(DecideAnswer.ContinueWithFeedback);
        decision.Change.DropsTheLoopsWaitingSteps.ShouldBeTrue();
        AssertStep(decision.Change.Added[0], "Resolve", RunStepKind.Edit, RunPerformer.Agent, EditAgent, EditModel, null, LL, 4);
    }

    [Fact]
    public void AfterAnswer_ContinueWithFeedbackAtALandCheckDecision_AddsAFixAndACheckAtTheResolvesRound()
    {
        // The answer grants a fresh fix bound, and the round stays the Resolve's so the conflict
        // bound does not count the Fixes.
        var run = Around(
            ReviewStep(W, null),
            CheckStep(W, null, CheckAgent, CheckModel, RunStage.Review),
            Resolve(1),
            CheckStep(LL, 1, CheckAgent, CheckModel, RunStage.Delivery) with { CheckVerdict = CheckVerdict.Fail },
            Decision(LL, 1, RunStage.Delivery) with { ForACheck = true });

        var decision = LoopRules.AfterAnswer(run, 7, DecideAnswer.ContinueWithFeedback);

        decision.Loop.ShouldBe(LL);
        decision.Outcome.ShouldBe(LoopOutcome.Again);
        decision.Change!.Added.Count.ShouldBe(2);
        AssertStep(decision.Change.Added[0], "Fix", RunStepKind.Edit, RunPerformer.Agent, EditAgent, EditModel, null, LL, 1);
        decision.Change.Added[0].ForACheck.ShouldBe(true);
        AssertStep(decision.Change.Added[1], "Check", RunStepKind.Check, RunPerformer.Agent, CheckAgent, CheckModel, null, LL, 1);
    }

    [Fact]
    public void AfterAnswer_ContinueWithFeedbackAtALandCheckDecisionAfterBlocked_AddsTheCheckAlone()
    {
        // No Fix, because the agent cannot fix the machine; the Check keeps the Resolve's round.
        var run = Around(
            ReviewStep(W, null),
            CheckStep(W, null, CheckAgent, CheckModel, RunStage.Review),
            Resolve(1),
            CheckStep(LL, 1, CheckAgent, CheckModel, RunStage.Delivery) with { CheckVerdict = CheckVerdict.Blocked },
            Decision(LL, 1, RunStage.Delivery) with { ForACheck = true });

        var decision = LoopRules.AfterAnswer(run, 7, DecideAnswer.ContinueWithFeedback);

        AssertStep(decision.Change!.Added.ShouldHaveSingleItem(), "Check", RunStepKind.Check, RunPerformer.Agent, CheckAgent, CheckModel, null, LL, 1);
    }

    [Fact]
    public void AfterAnswer_ContinueWithFeedbackAtALandCheckDecisionAfterBlockedAtAnotherRound_AddsTheCheckAtTheResolvesRound()
    {
        // The round decides which conflict count the Check belongs to, so it follows the Resolve.
        var run = Around(
            ReviewStep(W, null),
            CheckStep(W, null, CheckAgent, CheckModel, RunStage.Review),
            Resolve(2),
            CheckStep(LL, 1, CheckAgent, CheckModel, RunStage.Delivery) with
            {
                CheckVerdict = CheckVerdict.Blocked,
                MaxFixes = 2,
            },
            Decision(LL, 1, RunStage.Delivery) with { ForACheck = true });

        var decision = LoopRules.AfterAnswer(run, 7, DecideAnswer.ContinueWithFeedback);

        AssertStep(
            decision.Change!.Added.ShouldHaveSingleItem(),
            "Check",
            RunStepKind.Check,
            RunPerformer.Agent,
            CheckAgent,
            CheckModel,
            2,
            LL,
            2);
    }

    [Fact]
    public void AfterAnswer_ContinueWithFeedbackAtAConflictDecision_AddsAResolveCarryingTheFiles()
    {
        // The person chose another round, so the Resolve carries the files the trial named and a
        // later trial can tell the same conflict coming back.
        var run = Around(
            ReviewStep(W, null),
            CheckStep(W, null, stage: RunStage.Review),
            Resolve(1) with { ConflictedFiles = ["a.cs"] },
            CheckStep(LL, 1, stage: RunStage.Delivery),
            Decision(LL, 1, RunStage.Delivery) with { ConflictedFiles = ["a.cs", "b.cs"] }) with { BaseBranch = "main" };

        var decision = LoopRules.AfterAnswer(run, 7, DecideAnswer.ContinueWithFeedback);
        var added = decision.Change!.Added.ShouldHaveSingleItem();

        AssertStep(added, "Resolve", RunStepKind.Edit, RunPerformer.Agent, EditAgent, EditModel, null, LL, 2);
        added.ConflictedFiles.ShouldBe(["a.cs", "b.cs"]);

        var applied = run.Applying(decision.Change);

        LoopRules.AfterTrial(applied, ["a.cs"]).Outcome.ShouldBe(LoopOutcome.AskThePerson);
    }

    [Fact]
    public void AfterAnswer_ContinueWithoutResolutionAtALandDecision_RecordsTheAnswerAndAddsNothing()
    {
        // The recorded answer stops the next trial merge; unrecorded, Land would go round again.
        var run = AfterThreeResolves(withDecision: true);

        var decision = LoopRules.AfterAnswer(run, 11, DecideAnswer.ContinueWithoutResolution);

        decision.Loop.ShouldBe(LL);
        decision.Outcome.ShouldBe(LoopOutcome.Passes);
        AssertChange(decision.Change, 11, 13, RunStepKind.Approve, RunStage.Delivery, added: 0);
        decision.Change!.Answer.ShouldBe(DecideAnswer.ContinueWithoutResolution);
        decision.Change.DropsTheLoopsWaitingSteps.ShouldBeTrue();
    }

    [Fact]
    public void AfterAnswer_ContinueWithoutResolutionAtALandDecision_LeavesLandPublishingWithoutTheBaseMergedIn()
    {
        // A fresh trial after continuing without resolution would conflict again and bring back the
        // decision just answered.
        var run = AfterThreeResolves(withDecision: true);

        var applied = run.Applying(LoopRules.AfterAnswer(run, 11, DecideAnswer.ContinueWithoutResolution).Change!);

        applied.Steps.Count.ShouldBe(run.Steps.Count);
        LoopRules.LandContinuedWithoutResolution(applied).ShouldBeTrue();
        LoopRules.TriesBeforeLand(applied).ShouldBeFalse();
    }

    [Fact]
    public void AfterAnswer_ContinueWithoutResolutionAtACheckDecisionWithNoCheckBefore_IsNotTaken()
    {
        // Nothing a step's answer reaches should crash the run, so a malformed run is left alone.
        var run = Around(ReviewStep(W, null), Decision(CL, 0, RunStage.Review));

        var decision = LoopRules.AfterAnswer(run, 4, DecideAnswer.ContinueWithoutResolution);

        decision.NotTakenWarning.ShouldBe("Run {RunId} carried on from a check decision with no check before it to answer.");
        decision.Change.ShouldBeNull();
        decision.Outcome.ShouldBe(LoopOutcome.Passes);
    }

    [Fact]
    public void AfterAnswer_ContinueWithFeedbackAtACheckDecisionWithNoCheckBefore_IsNotTaken()
    {
        // With no Check to copy, adding a round would throw inside the answer.
        var run = Around(ReviewStep(W, null), Decision(CL, 0, RunStage.Review));

        var decision = LoopRules.AfterAnswer(run, 4, DecideAnswer.ContinueWithFeedback);

        decision.NotTakenWarning.ShouldBe("Run {RunId} carried on from a check decision with no check before it to answer.");
        decision.Change.ShouldBeNull();
    }

    [Fact]
    public void AfterAnswer_ContinueWithFeedbackAtAReviewDecisionWithNoReviewBefore_IsNotTaken()
    {
        // With no Review to copy, adding a round would throw inside the answer.
        var run = Around(Decision(RL, 0, RunStage.Review));

        var decision = LoopRules.AfterAnswer(run, 3, DecideAnswer.ContinueWithFeedback);

        decision.NotTakenWarning.ShouldBe("Run {RunId} carried on from a decision with no review before it to answer.");
        decision.Change.ShouldBeNull();
        decision.Outcome.ShouldBe(LoopOutcome.Passes);
    }

    [Fact]
    public void AfterAnswer_ContinueWithoutResolutionAtAReviewDecisionWithNoReviewBefore_IsTaken()
    {
        // Continuing without resolution copies nothing, so a run that could not go on can still go on.
        var run = Around(Decision(RL, 0, RunStage.Review));

        var decision = LoopRules.AfterAnswer(run, 3, DecideAnswer.ContinueWithoutResolution);

        decision.NotTakenWarning.ShouldBeNull();
        decision.Change!.Answer.ShouldBe(DecideAnswer.ContinueWithoutResolution);
    }

    [Fact]
    public void AfterAnswer_Pause_HasNothingToDo()
    {
        // Pause rests the run and never reaches a loop.
        var run = Around(ReviewStep(W, null), Decision(RL, 0, RunStage.Review));

        LoopRules.AfterAnswer(run, 4, DecideAnswer.Pause).ShouldBeSameAs(LoopDecision.NothingToDo);
    }

    [Fact]
    public void AfterAnswer_StepThatIsNotADecision_HasNothingToDo()
    {
        // A person's own approve step has no loop behind it, so its answer must not add a round.
        var run = Around(ReviewStep(W, null), Decision(W, 0, RunStage.PlanReview));

        LoopRules.AfterAnswer(run, 4, DecideAnswer.ContinueWithFeedback).ShouldBeSameAs(LoopDecision.NothingToDo);
    }

    // Pause facts.

    [Fact]
    public void PausesOf_RunWithNoDecision_ReturnsNothing()
    {
        // A workflow's own approve step is answered with words alone, so it is no pause.
        LoopRules.PausesOf(Run(ReviewStep(W, null), Decision(W, 0, RunStage.PlanReview), CheckStep(W, null))).ShouldBeEmpty();
    }

    [Fact]
    public void PausesOf_ReviewCheckAndLandDecisions_ReadEachLoopsFacts()
    {
        // Every loop's decision is read the same way, whichever loop inserted it.
        var run = Around(
            ReviewStep(W, null),
            Decision(RL, 1, RunStage.Review) with { Detail = "scope: Is this too broad?" },
            CheckStep(W, null, stage: RunStage.Review),
            Decision(CL, 3, RunStage.Review) with { Detail = "Three rounds of fixes did not make the check pass." },
            Resolve(1), CheckStep(LL, 1, stage: RunStage.Delivery),
            Decision(LL, 1, RunStage.Delivery) with { Detail = "The branch still conflicts with main." });

        var pauses = LoopRules.PausesOf(run);

        pauses.Select(pause => pause.Position).ShouldBe([4, 6, 9]);
        pauses.Select(pause => pause.Loop).ShouldBe([RL, CL, LL]);
        pauses.Select(pause => pause.Round).ShouldBe([1, 3, 1]);
        pauses.Select(pause => pause.Reason).ShouldBe([
                "scope: Is this too broad?",
                "Three rounds of fixes did not make the check pass.",
                "The branch still conflicts with main.",
            ]);
        foreach (var pause in pauses)
        {
            pause.Choices.ShouldBe([DecideAnswer.ContinueWithFeedback, DecideAnswer.ContinueWithoutResolution, DecideAnswer.Pause]);
        }
    }

    [Theory]
    [InlineData(RL, RunStepState.Waiting)]
    [InlineData(CL, RunStepState.Waiting)]
    [InlineData(LL, RunStepState.Waiting)]
    [InlineData(RL, RunStepState.Paused)]
    [InlineData(CL, RunStepState.Paused)]
    [InlineData(LL, RunStepState.Paused)]
    public void PausesOf_DecisionTheRunIsSittingAt_IsWaiting(RunStepOrigin loop, RunStepState state)
    {
        // A paused decision is still the one the run stands at, so it counts as waiting too.
        var pause = LoopRules.PausesOf(Run(Decision(loop, 0, RunStage.Review) with { State = state })).ShouldHaveSingleItem();

        pause.Waiting.ShouldBeTrue();
    }

    [Fact]
    public void PausesOf_DecisionTheRunHasNotReachedOrHasPassed_IsNotWaiting()
    {
        var notReached = LoopRules.PausesOf(Run(
            ReviewStep(W, null), Decision(CL, 0, RunStage.Review), Decision(LL, 0, RunStage.Delivery)));
        var passed = LoopRules.PausesOf(Run(Decision(RL, 0, RunStage.Review, DecideAnswer.ContinueWithFeedback))).ShouldHaveSingleItem();

        notReached.ShouldAllBe(pause => !pause.Waiting);
        passed.Waiting.ShouldBeFalse();
    }

    [Fact]
    public void PausesOf_AnsweredDecision_CarriesItsAnswerAndKeepsTheReason()
    {
        // The reason is read apart from the choice, so a reader never repeats the choice.
        var run = Run(Decision(RL, 0, RunStage.Review, DecideAnswer.ContinueWithoutResolution) with
        {
            Detail = LoopRules.AnsweredSentence(
                "Three rounds of review did not reach a clean review.", DecideAnswer.ContinueWithoutResolution),
        });

        var pause = LoopRules.PausesOf(run).ShouldHaveSingleItem();

        pause.Answer.ShouldBe(DecideAnswer.ContinueWithoutResolution);
        pause.Reason.ShouldBe("Three rounds of review did not reach a clean review.");
    }

    [Fact]
    public void PausesOf_ReasonContainingADash_IsKeptWhole()
    {
        // Only an exact trailing match is removed, so a reason that itself holds " — " survives.
        var run = Run(Decision(RL, 0, RunStage.Review, DecideAnswer.ContinueWithFeedback) with
        {
            Detail = LoopRules.AnsweredSentence(
                "conflict: which wins — left or right?", DecideAnswer.ContinueWithFeedback),
        });

        LoopRules.PausesOf(run).ShouldHaveSingleItem().Reason.ShouldBe("conflict: which wins — left or right?");
    }

    [Fact]
    public void PausesOf_UnansweredReasonEndingLikeAnAnswer_IsKeptWhole()
    {
        // Only the recorded answer's own ending is removed, never one that merely looks like it.
        const string reason = "The last round said: Accepted — Continued with feedback.";

        LoopRules.PausesOf(Run(Decision(RL, 0, RunStage.Review) with { Detail = reason })).ShouldHaveSingleItem().Reason.ShouldBe(reason);
    }

    [Fact]
    public void AnsweredSentence_ContinueWithFeedback_AppendsItsEnding()
    {
        LoopRules.AnsweredSentence("A flag.", DecideAnswer.ContinueWithFeedback).ShouldBe("A flag. — Continued with feedback.");
    }

    [Fact]
    public void AnsweredSentence_ContinueWithoutResolution_AppendsItsEnding()
    {
        LoopRules.AnsweredSentence("A flag.", DecideAnswer.ContinueWithoutResolution).ShouldBe("A flag. — Continued without resolution.");
    }

    [Fact]
    public void AnsweredSentence_Pause_ReturnsTheReasonUnchanged()
    {
        // Pause rests the run instead of answering a loop, so it adds no ending.
        LoopRules.AnsweredSentence("A flag.", DecideAnswer.Pause).ShouldBe("A flag.");
    }

    // Reading the answer.

    [Fact]
    public void AnswerAt_DecisionWithAnAnswer_ReturnsIt()
    {
        // The stored word is the only source of the answer, so each word reads back as itself.
        var decision = Decision(RL, 1, RunStage.Review, DecideAnswer.ContinueWithFeedback);

        LoopRules.AnswerAt(decision).ShouldBe(DecideAnswer.ContinueWithFeedback);
        LoopRules.AnswerAt(decision with { Decision = DecideAnswer.ContinueWithoutResolution }).ShouldBe(DecideAnswer.ContinueWithoutResolution);
    }

    [Fact]
    public void AnswerAt_DecisionNotYetAnswered_ReturnsNull()
    {
        // A waiting decision read as answered would let the run walk past it.
        LoopRules.AnswerAt(Decision(RL, 1, RunStage.Review)).ShouldBeNull();
    }

    [Fact]
    public void AnswerAt_WorkflowApproveStep_ReturnsNull()
    {
        // A person's own approve step is answered with words and records no choice, so there is none to read.
        LoopRules.AnswerAt(Decision(W, 0, RunStage.PlanReview) with { State = RunStepState.Succeeded }).ShouldBeNull();
    }

    [Fact]
    public void LandContinuedWithoutResolution_DecisionWithContinueWithoutResolutionRecorded_ReturnsTrue()
    {
        // This is what lets Land publish without a trial once the person chose to continue without
        // resolution.
        LoopRules.LandContinuedWithoutResolution(Run(Decision(LL, 2, RunStage.Delivery, DecideAnswer.ContinueWithoutResolution))).ShouldBeTrue();
    }

    [Fact]
    public void LandContinuedWithoutResolution_ResolveAfterTheDecision_ReturnsFalse()
    {
        // Once a Resolve has run the branch has changed, and the earlier choice no longer holds.
        LoopRules.LandContinuedWithoutResolution(
            Run(Decision(LL, 2, RunStage.Delivery, DecideAnswer.ContinueWithoutResolution), Resolve(3))).ShouldBeFalse();
    }

    [Fact]
    public void LandContinuedWithoutResolution_DecisionContinuedWithFeedback_ReturnsFalse()
    {
        // Continue with feedback asked for another round, not for landing unchecked.
        LoopRules.LandContinuedWithoutResolution(Run(Decision(LL, 2, RunStage.Delivery, DecideAnswer.ContinueWithFeedback))).ShouldBeFalse();
    }

    [Fact]
    public void LandContinuedWithoutResolution_NoDecision_ReturnsFalse()
    {
        // A run with no Land decision has no answer to skip the trial on, so it must try the merge.
        LoopRules.LandContinuedWithoutResolution(Run(Resolve(1))).ShouldBeFalse();
    }

    [Fact]
    public void LandContinuedWithoutResolution_ConflictDecisionAfterAPassingLandCheck_ReturnsTrue()
    {
        // The trial can conflict again after a passing Land-loop Check, and only ForACheck tells the
        // conflict decision from a Check decision.
        var run = Around(
            ReviewStep(W, null),
            CheckStep(W, null, stage: RunStage.Review),
            Resolve(1),
            CheckStep(LL, 1, stage: RunStage.Delivery) with { CheckVerdict = CheckVerdict.Pass },
            Decision(LL, 1, RunStage.Delivery, DecideAnswer.ContinueWithoutResolution) with { ConflictedFiles = ["a.cs"] });

        LoopRules.LandContinuedWithoutResolution(run).ShouldBeTrue();
        LoopRules.TriesBeforeLand(run).ShouldBeFalse();
    }

    [Fact]
    public void AfterStepEnded_EditHeldLockedFiles_AddsNoDecisionAfterTheStep()
    {
        var run = Around(ReviewStep(W, null));

        Ended(run, 2, held: ["CLAUDE.md"]).ShouldBeSameAs(LoopDecision.NothingToDo);
    }

    [Fact]
    public void AfterStepEnded_CheckFailsAndHeldLockedFiles_AddsTheRoundWithoutALockedFilesDecision()
    {
        // The held file is asked at the next pause, not before the Fix builds on it.
        var run = Around(ReviewStep(W, null), CheckStep(W, null, CheckAgent, CheckModel, RunStage.Review));

        var decision = Ended(run, 4, check: CheckVerdict.Fail, held: ["docs/ADR-004.md"]);

        decision.Outcome.ShouldBe(LoopOutcome.Again);
        decision.EndsAsFixRequested.ShouldBeTrue();
        decision.Change!.Added.Select(step => step.Origin).ShouldBe([CL, CL]);
    }

    [Fact]
    public void AfterStepEnded_FailedStepHeldLockedFiles_AddsNoDecision()
    {
        // The run ends at the step, and a retry puts its files back.
        var run = Around(ReviewStep(W, null));

        Ended(run, 2, succeeded: false, held: ["CLAUDE.md"]).ShouldBeSameAs(LoopDecision.NothingToDo);
    }

    [Fact]
    public void AfterAnswer_AllowAtALockedFilesDecision_RecordsTheAnswerAndAddsNothing()
    {
        var run = Around(LockedFilesDecision(), ReviewStep(W, null));

        var decision = LoopRules.AfterAnswer(run, 3, DecideAnswer.Allow);

        decision.Outcome.ShouldBe(LoopOutcome.Passes);
        decision.Change!.Answer.ShouldBe(DecideAnswer.Allow);
        decision.Change.Added.ShouldBeEmpty();
        decision.Change.DropsTheLoopsWaitingSteps.ShouldBeFalse();
    }

    [Fact]
    public void AfterAnswer_DropAtALockedFilesDecisionBeforeLand_CheckCarriesTheChecksLimit()
    {
        // The Check a Drop adds before Land restates the nearest Check, the person's fixes a failing
        // Check gets included.
        var run = Around(
            CheckStep(W, null, CheckAgent, CheckModel, RunStage.Review) with { MaxFixes = 2 },
            LockedFilesDecision(RunStage.Delivery));

        var decision = LoopRules.AfterAnswer(run, 4, DecideAnswer.Drop);

        decision.Change!.Added.ShouldHaveSingleItem().MaxFixes.ShouldBe(2);
    }

    [Fact]
    public void AfterAnswer_DropAtAJudgesDecisionBeforeLand_AddsTheCheckBeforeLand()
    {
        var run = Around(ConflictJudgeDecision(RunStage.Delivery));

        var decision = LoopRules.AfterAnswer(
            run,
            3,
            DecideAnswer.ContinueWithFeedback,
            ["CLAUDE.md"],
            []);

        var check = decision.Change!.Added.ShouldHaveSingleItem();

        check.Kind.ShouldBe(RunStepKind.Check);
        check.Origin.ShouldBe(RunStepOrigin.LandLoop);
    }

    [Fact]
    public void AfterAnswer_ContinueWithoutResolutionAfterADrop_StillAddsTheCheckBeforeLand()
    {
        var run = Around(ConflictJudgeDecision(RunStage.Delivery));

        var decision = LoopRules.AfterAnswer(
            run,
            3,
            DecideAnswer.ContinueWithoutResolution,
            ["CLAUDE.md"],
            []);

        decision.Change!.Added.ShouldHaveSingleItem().Kind.ShouldBe(RunStepKind.Check);
    }

    [Fact]
    public void AfterAnswer_DropWithContinueWithFeedbackAtAJudgesDecisionBeforeAResolve_AddsNoCheck()
    {
        // The kept Resolve brings its own Check, so the decision is not directly before Land.
        var run = Around(ConflictJudgeDecision(RunStage.Delivery), Resolve(1));

        var decision = LoopRules.AfterAnswer(
            run,
            3,
            DecideAnswer.ContinueWithFeedback,
            ["CLAUDE.md"],
            []);

        decision.Change!.Added.ShouldBeEmpty();
    }

    [Fact]
    public void AfterAnswer_DropWithContinueWithoutResolutionAtAJudgesDecisionBeforeAResolve_AddsTheCheckBeforeLand()
    {
        // Continue without resolution drops the Resolve, so nothing else checks the restored file.
        var run = Around(ConflictJudgeDecision(RunStage.Delivery), Resolve(1));

        var decision = LoopRules.AfterAnswer(
            run,
            3,
            DecideAnswer.ContinueWithoutResolution,
            ["CLAUDE.md"],
            []);

        decision.Change!.Added.ShouldHaveSingleItem().Kind.ShouldBe(RunStepKind.Check);
    }

    [Fact]
    public void AfterAnswer_DropWithContinueWithoutResolutionAtALandDecisionBeforeLand_AddsTheCheckBeforeLand()
    {
        var run = Around(Decision(LL, 2, RunStage.Delivery));

        var decision = LoopRules.AfterAnswer(
            run,
            3,
            DecideAnswer.ContinueWithoutResolution,
            ["CLAUDE.md"],
            []);

        decision.Change!.Added.ShouldHaveSingleItem().Kind.ShouldBe(RunStepKind.Check);
    }

    [Fact]
    public void AfterAnswer_ContinueWithFeedbackAtAPauseCarryingOnlyHeldFiles_AddsNoRoundAndCountsAsNoRound()
    {
        var run = Run(
            Decision(CL, 3, RunStage.Review, DecideAnswer.ContinueWithFeedback),
            Fix(CL, 4),
            LockedFilesDecision(RunStage.Review) with
            {
                Concerns =
                [
                    new PauseConcern
                    {
                        Id = "3.1",
                        Kind = PauseConcernKind.LockedFiles,
                        Sentence = "`CLAUDE.md` differs from the version you last allowed.",
                        File = "CLAUDE.md",
                    },
                ],
            },
            CheckStep(CL, 4));

        var decision = LoopRules.AfterAnswer(run, 2, DecideAnswer.ContinueWithFeedback);

        decision.Change!.Added.ShouldBeEmpty();
        LoopRules.RoundsSinceLastDecision(run, 3, CL).ShouldBe(1);
        LoopRules.RoundsSinceLastDecision(run.Applying(decision.Change), 3, CL).ShouldBe(1);
    }

    [Fact]
    public void AfterAnswer_ContinueWithFeedbackAtALockedFilesDecision_IsNotTaken()
    {
        var run = Around(LockedFilesDecision(), ReviewStep(W, null));

        var decision = LoopRules.AfterAnswer(run, 3, DecideAnswer.ContinueWithFeedback);

        decision.Change.ShouldBeNull();
        decision.NotTakenWarning.ShouldNotBeNull();
    }

    [Fact]
    public void AfterAnswer_CheckDecisionAfterALockedFilesDecision_ReadsTheCheckBeforeBoth()
    {
        var run = Around(
            CheckStep(W, null, CheckAgent, CheckModel, RunStage.Review) with { CheckVerdict = CheckVerdict.Fail },
            LockedFilesDecision(RunStage.Review),
            Decision(CL, 0, RunStage.Review));

        var decision = LoopRules.AfterAnswer(run, 5, DecideAnswer.ContinueWithFeedback);

        decision.NotTakenWarning.ShouldBeNull();
        decision.Change!.Added.Select(step => step.Kind).ShouldBe([RunStepKind.Edit, RunStepKind.Check]);
    }

    [Fact]
    public void RoundsSinceLastDecision_LockedFilesDecisionBetweenRounds_IsPassedOver()
    {
        // Stopping at it would lose the loop's own decision behind it and ask the person too soon.
        var run = Run(
            Decision(CL, 3, RunStage.Review, DecideAnswer.ContinueWithFeedback),
            Fix(CL, 4),
            LockedFilesDecision(RunStage.Review),
            CheckStep(CL, 4));

        LoopRules.RoundsSinceLastDecision(run, 3, CL).ShouldBe(1);
    }

    [Fact]
    public void RoundsSinceLastDecision_ConflictJudgeDecisionBetweenRounds_IsPassedOver()
    {
        // A judge's pause outside a loop leaves the loop's count and its own decision behind it.
        var run = Run(
            Decision(CL, 3, RunStage.Review, DecideAnswer.ContinueWithFeedback),
            Fix(CL, 4),
            ConflictJudgeDecision(),
            CheckStep(CL, 4));

        LoopRules.RoundsSinceLastDecision(run, 3, CL).ShouldBe(1);
    }

    [Fact]
    public void PausesOf_ReviewFlag_RaisesAReviewersQuestionConcern()
    {
        // A reviewer's flag is the reviewer's question, not the loop's own reason.
        var run = Around(ReviewStep(W, null));

        var decision = Ended(
            run,
            3,
            verdict: ReviewVerdict.Revise,
            flag: new Flag { Category = "scope", Question = "Is this too broad?" });

        var applied = run.Applying(decision.Change!);
        var pause = LoopRules.PausesOf(applied).ShouldHaveSingleItem();

        pause.Concerns.ShouldHaveSingleItem().Kind.ShouldBe(PauseConcernKind.ReviewerQuestion);
    }

    [Fact]
    public void AfterAnswer_DropAtALockedFilesDecisionBeforeAConflictJudgeDecisionAndLand_AddsTheCheck()
    {
        // The judge's decision is passed over, so the Drop still sees Land directly after it.
        var run = Around(
            LockedFilesDecision(RunStage.Delivery),
            ConflictJudgeDecision(RunStage.Delivery));

        var decision = LoopRules.AfterAnswer(run, 3, DecideAnswer.Drop);

        decision.Change!.Added.ShouldHaveSingleItem().Kind.ShouldBe(RunStepKind.Check);
    }

    [Fact]
    public void AfterAnswer_DropAtALockedFilesDecisionBeforeALoopDecisionAndLand_AddsNoCheck()
    {
        // A loop's own decision is not passed over: Land is not directly after the locked files.
        var run = Around(
            LockedFilesDecision(RunStage.Delivery),
            Decision(RL, 0, RunStage.Delivery));

        var decision = LoopRules.AfterAnswer(run, 3, DecideAnswer.Drop);

        decision.Change!.Added.ShouldBeEmpty();
    }

    [Fact]
    public void AfterAnswer_ContinueWithoutResolutionAtAConflictJudgeDecisionBeforeAWorkflowStep_EndsNoLoop()
    {
        var run = Run(
            ReviewStep(W, null),
            ConflictJudgeDecision(),
            CheckStep(W, null));

        var decision = LoopRules.AfterAnswer(run, 1, DecideAnswer.ContinueWithoutResolution);

        decision.Change!.EndedLoop.ShouldBeNull();
        decision.Change.DropsTheLoopsWaitingSteps.ShouldBeFalse();
    }

    [Fact]
    public void AfterAnswer_ContinueWithoutResolutionAtAConflictJudgeDecisionBeforeAReviewLoopFix_EndsTheReviewLoop()
    {
        var run = Run(
            ReviewStep(RL, 1),
            ConflictJudgeDecision(),
            Fix(RL, 1));

        var decision = LoopRules.AfterAnswer(run, 1, DecideAnswer.ContinueWithoutResolution);

        decision.Change!.EndedLoop.ShouldBe(RL);
        decision.Change.DropsTheLoopsWaitingSteps.ShouldBeTrue();
    }

    [Fact]
    public void AfterAnswer_ContinueWithoutResolutionAtAConflictJudgeDecisionBeforeALandLoopFix_MarksItForACheck()
    {
        var run = Run(
            Resolve(1),
            CheckStep(LL, 1, stage: RunStage.Delivery),
            ConflictJudgeDecision(RunStage.Delivery),
            Fix(LL, 1) with { ForACheck = true });

        var decision = LoopRules.AfterAnswer(run, 2, DecideAnswer.ContinueWithoutResolution);

        decision.Change!.EndedLoop.ShouldBe(LL);
        decision.Change.ForACheck.ShouldBe(true);
    }

    [Fact]
    public void AfterAnswer_ContinueWithoutResolutionAtAConflictJudgeDecisionBeforeAResolve_LandsWithoutTheTrial()
    {
        var run = Run(ConflictJudgeDecision(), Resolve(1));

        var decision = LoopRules.AfterAnswer(run, 0, DecideAnswer.ContinueWithoutResolution);

        decision.Change!.EndedLoop.ShouldBe(LL);
        decision.Change.ForACheck.ShouldBeNull();

        var answered = run.Applying(decision.Change);

        answered.Steps.ShouldNotContain(step => LoopRules.IsResolve(step));
        LoopRules.LandContinuedWithoutResolution(answered).ShouldBeTrue();
    }

    [Fact]
    public void AfterAnswer_ContinueWithoutResolutionAtAConflictJudgeDecisionBeforeALandFix_DoesNotClaimLandedWithAConflict()
    {
        var run = Run(
            Resolve(1),
            CheckStep(LL, 1, stage: RunStage.Delivery),
            ConflictJudgeDecision(RunStage.Delivery),
            Fix(LL, 1) with { ForACheck = true });

        var decision = LoopRules.AfterAnswer(run, 2, DecideAnswer.ContinueWithoutResolution);

        var answered = run.Applying(decision.Change!);

        LoopRules.LandContinuedWithoutResolution(answered).ShouldBeFalse();
    }

    [Fact]
    public void IsAskedAgain_ConcernsKeepAnEarlierPausesId_IsTrue()
    {
        LoopRules.IsAskedAgain(AskedAgainDecision(9, "4.2")).ShouldBeTrue();
    }

    [Fact]
    public void IsAskedAgain_ConcernsOfItsOwnId_IsFalse()
    {
        LoopRules.IsAskedAgain(AskedAgainDecision(9, "9.1")).ShouldBeFalse();
    }

    [Fact]
    public void IsAskedAgain_NoStoredConcerns_IsFalse()
    {
        LoopRules.IsAskedAgain(ConflictJudgeDecision() with { Id = 9 }).ShouldBeFalse();
    }

    [Fact]
    public void QuestionsOf_ADecisionWithAReasonAQuestionAndAFile_ListsOnlyTheQuestion()
    {
        var decision = ConflictJudgeDecision() with
        {
            Id = 5,
            Concerns =
            [
                new PauseConcern { Id = "5.1", Kind = PauseConcernKind.LoopReason, Sentence = "A reason." },
                new PauseConcern { Id = "5.2", Kind = PauseConcernKind.JudgeQuestion, Sentence = "Is this allowed?" },
                new PauseConcern { Id = "5.3", Kind = PauseConcernKind.LockedFiles, Sentence = "A file.", File = "A.md" },
                new PauseConcern { Id = "5.4", Kind = PauseConcernKind.ReviewerQuestion, Sentence = "Too broad?" },
            ],
        };

        LoopRules.QuestionsOf(decision).Select(concern => concern.Id).ShouldBe(["5.2", "5.4"]);
    }

    [Fact]
    public void QuestionsOf_ALoopsDecisionWithOnlyItsReason_ListsNothing()
    {
        LoopRules.QuestionsOf(Decision(RL, 1, RunStage.Review)).ShouldBeEmpty();
    }

    [Fact]
    public void AskedAgainFrom_AThirdAsking_NamesTheFirstPauseAndTheAskingBetween()
    {
        var run = Run(
            ReviewStep(W, null) with { Id = 1 },
            Decision(RL, 1, RunStage.Review) with { Id = 2 },
            AskedAgainDecision(3, "2.1"),
            AskedAgainDecision(4, "2.1"),
            CheckStep(W, null) with { Id = 5 });

        LoopRules.AskedAgainFrom(run, 3).ShouldBe([1, 2]);
    }

    [Fact]
    public void AskedAgainFrom_APauseNotAskedAgain_NamesNone()
    {
        var run = Run(ReviewStep(W, null) with { Id = 1 }, ConflictJudgeDecision() with { Id = 2 });

        LoopRules.AskedAgainFrom(run, 1).ShouldBeEmpty();
    }

    [Fact]
    public void AfterAnswer_ContinueWithoutResolutionAtAPauseAskedAgainBeforeAReviewLoopFix_EndsNoLoop()
    {
        var run = Run(
            ReviewStep(RL, 1),
            AskedAgainDecision(2, "1.1"),
            Fix(RL, 1));

        var decision = LoopRules.AfterAnswer(run, 1, DecideAnswer.ContinueWithoutResolution);

        decision.Change!.EndedLoop.ShouldBeNull();
        decision.Change.DropsTheLoopsWaitingSteps.ShouldBeFalse();
        decision.Change.Added.ShouldBeEmpty();
    }

    [Fact]
    public void AfterAnswer_ContinueWithFeedbackAtAPauseAskedAgain_AddsNoRoundAndNothingElse()
    {
        var run = Run(
            ReviewStep(RL, 1),
            AskedAgainDecision(2, "1.1"),
            Fix(RL, 1));

        var decision = LoopRules.AfterAnswer(run, 1, DecideAnswer.ContinueWithFeedback);

        decision.Change!.Added.ShouldBeEmpty();
        decision.Change.EndedLoop.ShouldBeNull();
        decision.Change.DropsTheLoopsWaitingSteps.ShouldBeFalse();
    }

    [Fact]
    public void RoundsSinceLastDecision_APauseAskedAgainBetweenRounds_IsPassedOver()
    {
        var run = Run(
            Decision(CL, 3, RunStage.Review, DecideAnswer.ContinueWithFeedback),
            Fix(CL, 4),
            AskedAgainDecision(9, "1.1"),
            CheckStep(CL, 4));

        LoopRules.RoundsSinceLastDecision(run, 3, CL).ShouldBe(1);
    }

    [Fact]
    public void PausesOf_ConflictJudgeDecision_ListsItsConcerns()
    {
        var run = Run(ConflictJudgeDecision() with
        {
            Detail = "The conflict judge has something to ask the person.",
            Concerns =
            [
                new PauseConcern { Id = "5.1", Kind = PauseConcernKind.LoopReason, Sentence = "A reason." },
                new PauseConcern
                {
                    Id = "5.2",
                    Kind = PauseConcernKind.JudgeQuestion,
                    Sentence = "Is this allowed?",
                    Seen = "The change ignores the card.",
                },
            ],
        });

        var pause = LoopRules.PausesOf(run).ShouldHaveSingleItem();

        pause.Concerns.Select(concern => concern.Id).ShouldBe(["5.1", "5.2"]);
        pause.Concerns[1].Seen.ShouldBe("The change ignores the card.");
    }

    [Fact]
    public void ChoicesAt_LockedFilesDecision_IsAllowDropAndPause()
    {
        LoopRules.ChoicesAt(LockedFilesDecision()).ShouldBe([DecideAnswer.Allow, DecideAnswer.Drop, DecideAnswer.Pause]);
    }

    [Fact]
    public void PausesOf_AllowedLockedFilesDecision_ReadsTheReasonWithoutItsEnding()
    {
        var run = Run(LockedFilesDecision() with
        {
            State = RunStepState.Succeeded,
            Decision = DecideAnswer.Allow,
            Detail = LoopRules.AnsweredSentence("This step changed a locked file: CLAUDE.md.", DecideAnswer.Allow),
        });

        var pause = LoopRules.PausesOf(run).ShouldHaveSingleItem();

        pause.Reason.ShouldBe("This step changed a locked file: CLAUDE.md.");
        pause.Answer.ShouldBe(DecideAnswer.Allow);
    }

    [Fact]
    public void AfterAnswer_DropBeforeLand_AddsTheCheckAResolveAdds()
    {
        // Both places build the Land loop's Check, so they must not drift apart.
        var run = Around(
            ReviewStep(W, null),
            CheckStep(W, null, CheckAgent, CheckModel, RunStage.Review) with { MaxFixes = 2, Effort = "max" },
            Resolve(1),
            LockedFilesDecision(RunStage.Delivery));

        var dropped = LoopRules.AfterAnswer(run, 6, DecideAnswer.Drop);
        var afterResolve = Ended(run, 5);

        dropped.Change!.Added.ShouldHaveSingleItem().ShouldBeEquivalentTo(afterResolve.Change!.Added.ShouldHaveSingleItem());
    }

    [Theory]
    [InlineData(CL)]
    [InlineData(RL)]
    [InlineData(LL)]
    public void AfterStepEnded_CheckBlockedInEachLoop_AsksWithTheSameReason(RunStepOrigin loop)
    {
        var (run, position) = CheckJudgedBy(loop);

        var decision = Ended(run, position, check: CheckVerdict.Blocked);

        decision.Change!.Added.ShouldHaveSingleItem().Detail.ShouldBe(LoopRules.CheckBlockedReason);
    }

    [Theory]
    [InlineData(CL, 3)]
    [InlineData(RL, 1)]
    [InlineData(LL, 1)]
    public void AfterStepEnded_CheckAtItsLimitInEachLoop_AsksWithTheSameReason(RunStepOrigin loop, int limit)
    {
        var (run, position) = CheckJudgedBy(loop);

        var decision = Ended(run, position, check: CheckVerdict.Fail);

        decision.Change!.Added.ShouldHaveSingleItem().Detail.ShouldBe(LoopRules.CheckLimitReason(limit));
    }

    [Theory]
    [InlineData(LoopDecisionKind.AsksThePerson)]
    [InlineData(LoopDecisionKind.FixAndCheckAgain)]
    [InlineData(LoopDecisionKind.CheckAgain)]
    [InlineData(LoopDecisionKind.SecondReviewerSignsOff)]
    [InlineData(LoopDecisionKind.ReviewAgain)]
    [InlineData(LoopDecisionKind.BothReviewersAgain)]
    [InlineData(LoopDecisionKind.FixAndBothReviewers)]
    [InlineData(LoopDecisionKind.FixAndReviewAgain)]
    public void AfterStepEnded_EachDecisionTheLoopsMake_NamesItsKind(LoopDecisionKind kind)
    {
        DecisionOfKind(kind).Kind.ShouldBe(kind);
    }

    [Theory]
    [InlineData(LoopDecisionKind.EndedWithoutAPassingCheck)]
    [InlineData(LoopDecisionKind.CheckAgainAfterBlocked)]
    [InlineData(LoopDecisionKind.FixAndCheckFromTheDecision)]
    [InlineData(LoopDecisionKind.EndedWithOpenFindings)]
    [InlineData(LoopDecisionKind.FixAndReviewFromTheDecision)]
    [InlineData(LoopDecisionKind.FixAndBothReviewersFromTheDecision)]
    [InlineData(LoopDecisionKind.LandedWithoutTheBase)]
    [InlineData(LoopDecisionKind.ResolveAgain)]
    [InlineData(LoopDecisionKind.LockedFilesAnswered)]
    [InlineData(LoopDecisionKind.JudgeContinuedWithoutResolution)]
    [InlineData(LoopDecisionKind.JudgeFeedback)]
    public void AfterAnswer_EachDecisionTheLoopsMake_NamesItsKind(LoopDecisionKind kind)
    {
        AnswerOfKind(kind).Kind.ShouldBe(kind);
    }

    [Fact]
    public void AfterStepEnded_ResolveSucceeds_AddsTheCheckWithNothingToLog()
    {
        // The Check it adds is the Land loop's own, so the Resolve has nothing to say.
        var decision = Ended(Around(Resolve(1)), 3);

        decision.Kind.ShouldBe(LoopDecisionKind.Nothing);
        decision.Change!.Added.ShouldHaveSingleItem().Kind.ShouldBe(RunStepKind.Check);
    }

    [Fact]
    public void AfterTrial_ConflictsWithResolvesLeft_AddsAResolveWithNothingToLog()
    {
        // Nothing logs what the trial merge decides, so the Resolve round it adds claims no Kind a log would read.
        var run = Around(ReviewStep(W, null), CheckStep(W, null, CheckAgent, CheckModel, RunStage.Review));

        var decision = LoopRules.AfterTrial(run, ["a.cs"]);

        decision.Kind.ShouldBe(LoopDecisionKind.Nothing);
        decision.Change!.Added.ShouldHaveSingleItem().Kind.ShouldBe(RunStepKind.Edit);
    }

    [Theory]
    [InlineData(DecideAnswer.ContinueWithFeedback)]
    [InlineData(DecideAnswer.ContinueWithoutResolution)]
    public void AfterAnswer_LockedFilesDecisionWithConcernsContinued_HasNothingToLog(DecideAnswer answer)
    {
        // Only Allow and Drop settle locked files as a whole; a decision with concerns is answered per concern.
        var run = Around(
            LockedFilesDecision() with
            {
                Concerns =
                [
                    new PauseConcern
                    {
                        Id = "3.1",
                        Kind = PauseConcernKind.LockedFiles,
                        Sentence = "`CLAUDE.md` differs from the version you last allowed.",
                        File = "CLAUDE.md",
                    },
                ],
            },
            ReviewStep(W, null));

        var decision = LoopRules.AfterAnswer(run, 3, answer);

        decision.Kind.ShouldBe(LoopDecisionKind.Nothing);
        decision.Change!.Answer.ShouldBe(answer);
    }

    private static (Run Run, int Position) CheckJudgedBy(RunStepOrigin loop) => loop switch
    {
        RunStepOrigin.CheckLoop => (Around(CheckStep(CL, LoopRules.Check.Limit!.Value)), 3),
        RunStepOrigin.ReviewLoop => (Around(
            BlockCheck(W, null, RunStepState.FixRequested) with { MaxFixes = 1 },
            BlockFix(TestsPart, 1),
            BlockCheck(RL, 1) with { MaxFixes = 1 },
            BlockReview(W, null, RunStepState.Waiting)), 5),
        RunStepOrigin.LandLoop => (Around(
            ReviewStep(W, null),
            CheckStep(W, null, stage: RunStage.Review),
            Resolve(1),
            CheckStep(LL, 1, stage: RunStage.Delivery) with
            {
                CheckVerdict = CheckVerdict.Fail,
                MaxFixes = 1,
            },
            Fix(LL, 1) with { ForACheck = true },
            CheckStep(LL, 1, stage: RunStage.Delivery) with { MaxFixes = 1 }), 8),
        _ => throw new ArgumentOutOfRangeException(nameof(loop), loop, null),
    };

    private static LoopDecision DecisionOfKind(LoopDecisionKind kind) => kind switch
    {
        LoopDecisionKind.AsksThePerson => Ended(
            Around(CheckStep(W, null)), 3, check: CheckVerdict.Blocked),
        LoopDecisionKind.FixAndCheckAgain => Ended(
            Around(ReviewStep(W, null), CheckStep(W, null, stage: RunStage.Review)), 4, check: CheckVerdict.Fail),
        LoopDecisionKind.CheckAgain => Ended(
            Around(
                BlockCheck(W, null), BlockReview(W, null), BlockFix(ReviewsPart, 1), BlockReview(RL, 1)),
            6,
            verdict: ReviewVerdict.Pass),
        LoopDecisionKind.SecondReviewerSignsOff => Ended(
            AtLevel(ReviewLevels.BalancedName, BlockCheck(W, null), BlockReview(W, null)),
            4,
            verdict: ReviewVerdict.Pass),
        LoopDecisionKind.ReviewAgain => Ended(
            Around(
                BlockCheck(W, null), BlockReview(W, null), BlockFix(ReviewsPart, 1), BlockReview(RL, 1),
                BlockCheck(RL, 1, RunStepState.FixRequested), BlockFix(TestsPart, 2), BlockCheck(RL, 2)),
            9,
            check: CheckVerdict.Pass),
        LoopDecisionKind.BothReviewersAgain => Ended(
            AtLevel(
                ReviewLevels.BalancedName,
                BlockCheck(W, null), BlockReview(W, null), BlockFix(ReviewsPart, 1), BlockReview(RL, 1),
                SecondReview(1), BlockCheck(RL, 1, RunStepState.FixRequested), BlockFix(TestsPart, 2),
                BlockCheck(RL, 2)),
            10,
            check: CheckVerdict.Pass),
        LoopDecisionKind.FixAndBothReviewers => Ended(
            AtLevel(
                ReviewLevels.BalancedName,
                BlockCheck(W, null), BlockReview(W, null) with { ReviewVerdict = ReviewVerdict.Pass }, SecondReview(0)),
            5,
            verdict: ReviewVerdict.Revise),
        LoopDecisionKind.FixAndReviewAgain => Ended(
            Around(ReviewStep(W, null), CheckStep(W, null, stage: RunStage.Review)), 3, verdict: ReviewVerdict.Revise),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    private static LoopDecision AnswerOfKind(LoopDecisionKind kind) => kind switch
    {
        LoopDecisionKind.EndedWithoutAPassingCheck => LoopRules.AfterAnswer(
            Around(
                ReviewStep(W, null),
                CheckStep(W, null, stage: RunStage.Review) with { CheckVerdict = CheckVerdict.Fail },
                Decision(CL, 0, RunStage.Review)),
            5,
            DecideAnswer.ContinueWithoutResolution),
        LoopDecisionKind.CheckAgainAfterBlocked => LoopRules.AfterAnswer(
            Around(
                ReviewStep(W, null),
                CheckStep(W, null, CheckAgent, CheckModel, RunStage.Review) with { CheckVerdict = CheckVerdict.Blocked },
                Decision(CL, 2, RunStage.Review)),
            5,
            DecideAnswer.ContinueWithFeedback),
        LoopDecisionKind.FixAndCheckFromTheDecision => LoopRules.AfterAnswer(
            Around(
                ReviewStep(W, null),
                CheckStep(W, null, CheckAgent, CheckModel, RunStage.Review) with { CheckVerdict = CheckVerdict.Fail },
                Decision(CL, 3, RunStage.Review)),
            5,
            DecideAnswer.ContinueWithFeedback),
        LoopDecisionKind.EndedWithOpenFindings => LoopRules.AfterAnswer(
            Around(ReviewStep(W, null), Decision(RL, 0, RunStage.Review), CheckStep(W, null)),
            4,
            DecideAnswer.ContinueWithoutResolution),
        LoopDecisionKind.FixAndReviewFromTheDecision => LoopRules.AfterAnswer(
            Around(ReviewStep(W, null), Decision(RL, 0, RunStage.Review), ReviewStep(W, null) with { Name = "Second" }),
            4,
            DecideAnswer.ContinueWithFeedback),
        LoopDecisionKind.FixAndBothReviewersFromTheDecision => LoopRules.AfterAnswer(
            AtLevel(
                ReviewLevels.StrictName,
                BlockCheck(W, null), BlockReview(W, null),
                BlockFix(ReviewsPart, 1), BlockReview(RL, 1),
                BlockFix(ReviewsPart, 2), BlockReview(RL, 2), BlockDecision(ReviewsPart, 2)),
            9,
            DecideAnswer.ContinueWithFeedback),
        LoopDecisionKind.LandedWithoutTheBase => LoopRules.AfterAnswer(
            AfterThreeResolves(withDecision: true), 11, DecideAnswer.ContinueWithoutResolution),
        LoopDecisionKind.ResolveAgain => LoopRules.AfterAnswer(
            AfterThreeResolves(withDecision: true), 11, DecideAnswer.ContinueWithFeedback),
        LoopDecisionKind.LockedFilesAnswered => LoopRules.AfterAnswer(
            Around(LockedFilesDecision(), ReviewStep(W, null)), 3, DecideAnswer.Allow),
        LoopDecisionKind.JudgeContinuedWithoutResolution => LoopRules.AfterAnswer(
            Around(ConflictJudgeDecision(RunStage.Delivery)), 3, DecideAnswer.ContinueWithoutResolution),
        LoopDecisionKind.JudgeFeedback => LoopRules.AfterAnswer(
            Around(ConflictJudgeDecision(RunStage.Delivery)), 3, DecideAnswer.ContinueWithFeedback),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    /// <summary>A judge's decision asking one question again, under the id its first pause gave it.</summary>
    private static RunStep AskedAgainDecision(int id, string concern) =>
        ConflictJudgeDecision() with
        {
            Id = id,
            Concerns =
            [
                new PauseConcern
                {
                    Id = concern,
                    Kind = PauseConcernKind.JudgeQuestion,
                    Sentence = "Is this allowed?",
                    Missing = "Say why.",
                },
            ],
        };

    private static RunStep ConflictJudgeDecision(RunStage stage = RunStage.Implementation) =>
        StepBuilder.Decide(RunStepOrigin.ConflictJudge).InStage(stage).Build() with
        {
            Detail = "The conflict judge has something to ask the person.",
        };

    private static RunStep LockedFilesDecision(RunStage stage = RunStage.Implementation) =>
        StepBuilder.Decide(RunStepOrigin.LockedFiles).InStage(stage).Build() with
        {
            Detail = "This step changed a locked file: CLAUDE.md.",
        };

    private static LoopDecision Ended(
        Run run,
        int position,
        bool succeeded = true,
        CheckVerdict? check = null,
        ReviewVerdict? verdict = null,
        Flag? flag = null,
        bool noProgress = false,
        IReadOnlyList<string>? held = null,
        StepFindings? findings = null) =>
        LoopRules.AfterStepEnded(
            run,
            position,
            new AgentStepResult
            {
                Succeeded = succeeded && check is not (CheckVerdict.Fail or CheckVerdict.Blocked),
                Detail = "",
                CheckVerdict = check,
                Verdict = verdict,
                Flag = flag,
                HadNoProgress = noProgress,
                Held = held ?? [],
                Findings = findings,
            });

    private static StepFindings Failures(int count) => new()
    {
        Reports = [.. Enumerable.Range(0, count).Select(index => new FindingReport
        {
            Bucket = FindingBucket.MustFix,
            What = $"Failure {index}.",
            Failure = $"Test{index}",
        })],
    };

    private static StepFindings UnnamedFailure() => new()
    {
        Reports =
        [
            new FindingReport
            {
                Bucket = FindingBucket.MustFix,
                What = "The check failed.",
                Failure = "unnamed failure",
            },
        ],
    };

    private static int LastCount(Run run) =>
        LoopRules.RoundsSinceLastDecision(run, run.Steps.Count - 1, LL);

    private static string Described(StepMatch match) =>
        $"{match.Kind}/{match.Stage?.ToString() ?? "any"}/"
        + (match.Origins.Count == 0 ? "any" : string.Join("+", match.Origins))
        + match.InBlock switch
        {
            true => "/in the block",
            false => "/outside the block",
            null => "",
        };

    private static void AssertChange(
        LoopChange? change,
        int insertAfter,
        int countWhenDecided,
        RunStepKind kindAtInsert,
        RunStage stage,
        int added)
    {
        change.ShouldNotBeNull();
        change.InsertAfterPosition.ShouldBe(insertAfter);
        change.StepCountWhenDecided.ShouldBe(countWhenDecided);
        change.KindAtInsertPosition.ShouldBe(kindAtInsert);
        change.Stage.ShouldBe(stage);
        change.Added.Count.ShouldBe(added);
    }

    /// <summary>Compared field by field: <c>Added</c> is a list, and two lists of equal steps are not equal by reference.</summary>
    private static void AssertStep(
        RunStep step,
        string name,
        RunStepKind kind,
        RunPerformer performer,
        string? agent,
        string? model,
        int? maxFixes,
        RunStepOrigin origin,
        int? round)
    {
        step.Name.ShouldBe(name);
        step.Kind.ShouldBe(kind);
        step.Performer.ShouldBe(performer);
        step.Agent.ShouldBe(agent);
        step.Model.ShouldBe(model);
        step.MaxFixes.ShouldBe(maxFixes);
        step.Origin.ShouldBe(origin);
        step.Round.ShouldBe(round);
        step.State.ShouldBe(RunStepState.Waiting);
        step.StartedAt.ShouldBeNull();
        step.Commit.ShouldBeNull();
        step.Detail.ShouldBeNull();
    }

    private static void AssertDecision(RunStep step, RunStepOrigin loop, int round, string reason)
    {
        step.Name.ShouldBe("Decide");
        step.Kind.ShouldBe(RunStepKind.Approve);
        step.Performer.ShouldBe(RunPerformer.Person);
        step.Agent.ShouldBeNull();
        step.Model.ShouldBeNull();
        step.MaxFixes.ShouldBeNull();
        step.Origin.ShouldBe(loop);
        step.Round.ShouldBe(round);
        step.Detail.ShouldBe(reason);
    }

    private static List<(string Name, RunStepOrigin Origin, int? Round)> Marks(Run run) =>
        [.. run.Steps.Select(step => (step.Name, step.Origin, step.Round))];

    private static RunStep EditStep() =>
        StepBuilder.Edit().ByAgent(EditAgent).UsingModel(EditModel).Build();

    private static RunStep ReviewStep(RunStepOrigin origin, int? round) =>
        StepBuilder.Review()
            .InStage(RunStage.Review)
            .ByAgent(ReviewAgent)
            .UsingModel(ReviewModel)
            .AllowingFixes(2)
            .InsertedBy(origin, round)
            .Build();

    private static RunStep CheckStep(
        RunStepOrigin origin,
        int? round,
        string? agent = null,
        string? model = null,
        RunStage stage = RunStage.Implementation)
    {
        var step = StepBuilder.Check().InStage(stage).InsertedBy(origin, round);

        if (agent is not null)
        {
            step = step.ByAgent(agent);
        }

        if (model is not null)
        {
            step = step.UsingModel(model);
        }

        return step.Build();
    }

    private static RunStep Fix(RunStepOrigin origin, int round) =>
        StepBuilder.Edit()
            .Named("Fix")
            .InStage(RunStage.Review)
            .ByAgent(EditAgent)
            .UsingModel(EditModel)
            .InsertedBy(origin, round)
            .Build();

    private static RunStep Resolve(int round) =>
        StepBuilder.Edit()
            .Named("Resolve")
            .InStage(RunStage.Delivery)
            .ByAgent(EditAgent)
            .UsingModel(EditModel)
            .InsertedBy(LL, round)
            .Build();

    // A decision carries an answer and a state the builder does not set, so it is described here.
    private static RunStep Decision(RunStepOrigin origin, int round, RunStage stage, DecideAnswer? answer = null) => new()
    {
        Name = "Decide",
        Kind = RunStepKind.Approve,
        Performer = RunPerformer.Person,
        Stage = stage,
        Origin = origin,
        Round = round,
        Decision = answer,
        State = answer is null ? RunStepState.Waiting : RunStepState.Succeeded,
    };

    /// <summary>Prepare 0, Plan 1 and Edit 2, then the steps given from position 3, then Land.</summary>
    private static Run Around(params RunStep[] steps) => Run(
    [
        StepBuilder.Prepare().Build(),
        StepBuilder.Plan().Build(),
        EditStep(),
        .. steps,
        StepBuilder.Land().Build(),
    ]);

    /// <summary>
    /// The Land loop's three Resolves, each followed by its Check, with a Land decision after them
    /// when one is asked for: Review 3, Check 4, then Resolve 5, Check 6, Resolve 7, Check 8, Resolve 9,
    /// Check 10, the decision at 11 and Land.
    /// </summary>
    private static Run AfterThreeResolves(bool withDecision = false)
    {
        var steps = new List<RunStep>
        {
            ReviewStep(W, null),
            CheckStep(W, null, stage: RunStage.Review),
            Resolve(1), CheckStep(LL, 1, stage: RunStage.Delivery),
            Resolve(2), CheckStep(LL, 2, stage: RunStage.Delivery),
            Resolve(3), CheckStep(LL, 3, stage: RunStage.Delivery),
        };

        if (withDecision)
        {
            steps.Add(Decision(LL, 3, RunStage.Delivery));
        }

        return Around([.. steps]) with { BaseBranch = "main" };
    }

    [Theory]
    [InlineData(RunStepKind.Check, RunStepOrigin.Workflow, false, true)]
    [InlineData(RunStepKind.Check, RunStepOrigin.CheckLoop, false, true)]
    [InlineData(RunStepKind.Review, RunStepOrigin.Workflow, false, false)]
    [InlineData(RunStepKind.Review, RunStepOrigin.Workflow, true, true)]
    [InlineData(RunStepKind.Review, RunStepOrigin.ReviewLoop, false, true)]
    [InlineData(RunStepKind.Edit, RunStepOrigin.ReviewLoop, false, false)]
    [InlineData(RunStepKind.Plan, RunStepOrigin.Workflow, false, false)]
    public void EndsARound_EachKindAndOrigin_IsTheLoopsRoundEnd(
        RunStepKind kind,
        RunStepOrigin origin,
        bool withLimit,
        bool expected)
    {
        var step = StepBuilder.Of(kind).Named(kind.ToString()).InsertedBy(origin);

        if (withLimit)
        {
            step = step.AllowingFixes(3);
        }

        LoopRules.EndsARound(Around(step.Build()), 3).ShouldBe(expected);
    }

    /// <summary>The run these steps make, under a fixed id.</summary>
    /// <remarks>
    /// It takes steps already built, some carrying a decision's answer and state the builders set
    /// neither of, so the run is assembled around them.
    /// </remarks>
    private static Run Run(params RunStep[] steps) => new()
    {
        Id = "aaaaaaaa",
        Repository = "someone/some-repo",
        CardTitle = "The loops are decided in one place",
        StartedAt = DateTimeOffset.UtcNow,
        Steps = steps,
    };
}
