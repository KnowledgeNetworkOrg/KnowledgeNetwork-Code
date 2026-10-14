using KnowledgeNetwork.Orchestration.Runs;

namespace KnowledgeNetwork.Orchestration.Tests;

/// <summary>
/// The three loops decided in one place: who owns a step's ending, what each loop adds or asks after
/// a result, and what each does with a person's answer (<c>ADR-008</c> §3).
/// </summary>
public sealed class LoopRulesTests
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
                    var step = new RunStep
                    {
                        Name = "Any",
                        Kind = kind,
                        Performer = RunPerformer.Agent,
                        Stage = stage,
                        Origin = origin,
                    };

                    if (LoopRules.Forms.Count(form => form.Owns.Any(match => match.Matches(step))) > 1)
                    {
                        shared.Add($"{kind} in {stage} of {origin}");
                    }
                }
            }
        }

        Assert.Empty(shared);
    }

    [Fact]
    public void Forms_Always_AreReviewCheckAndLandInThatOrder()
    {
        // Declared above the three forms, the list would hold nulls, and OwnerOf would throw on every step.
        Assert.Equal(
            [RunStepOrigin.ReviewLoop, RunStepOrigin.CheckLoop, RunStepOrigin.LandLoop],
            LoopRules.Forms.Select(form => form.Name));
        Assert.Same(LoopRules.Review, LoopRules.Forms[0]);
        Assert.Same(LoopRules.Check, LoopRules.Forms[1]);
        Assert.Same(LoopRules.Land, LoopRules.Forms[2]);
    }

    [Fact]
    public void Forms_Always_HoldEachLoopsLimitAndTheLoopsInsideIt()
    {
        // The bounds decide when a run asks the person (ADR-008 §3), and the Land loop's count walks
        // over the check loop's steps (ADR-009, addendum of 2026-10-06): a change to either changes the rule.
        Assert.Null(LoopRules.Review.Limit);
        Assert.Equal(3, LoopRules.Check.Limit);
        Assert.Equal(3, LoopRules.Land.Limit);
        Assert.Empty(LoopRules.Review.LoopsRunningInsideIt);
        Assert.Empty(LoopRules.Check.LoopsRunningInsideIt);
        Assert.Equal([RunStepOrigin.CheckLoop], LoopRules.Land.LoopsRunningInsideIt);
    }

    [Fact]
    public void Forms_Always_OwnExactlyTheStepsEachLoopDecides()
    {
        // A step no loop owns has no one to decide its ending: a FAIL or REVISE goes unanswered.
        Assert.Equal(
            ["Review/Review/any", "Edit/Review/Workflow+ReviewLoop"],
            LoopRules.Review.Owns.Select(Described));
        Assert.Equal(["Check/any/any", "Edit/any/CheckLoop"], LoopRules.Check.Owns.Select(Described));
        Assert.Equal(["Edit/any/LandLoop"], LoopRules.Land.Owns.Select(Described));
    }

    [Fact]
    public void DecisionName_Always_IsDecide()
    {
        // The board shows every decision by this name, and runs already stored carry it.
        Assert.Equal("Decide", LoopRules.DecisionName);
    }

    [Fact]
    public void IsDecision_ApproveStepOfALoop_IsADecision()
    {
        // A decision is known by its origin, so its answer reaches the loop whatever it is called.
        Assert.True(LoopRules.IsDecision(Decision(RL, 0, RunStage.Review)));
    }

    [Fact]
    public void IsDecision_ApproveStepOfTheWorkflow_IsNotADecision()
    {
        // A person's own approve step is answered with words; read as a decision, it would refuse
        // them and demand one of the three choices.
        Assert.False(LoopRules.IsDecision(Decision(W, 0, RunStage.PlanReview)));
    }

    [Fact]
    public void IsDecision_LoopStepThatIsNotApprove_IsNotADecision()
    {
        // A decision demands a choice instead of words, so a loop's Fix must not read as one.
        Assert.False(LoopRules.IsDecision(Fix(RL, 1)));
    }

    [Fact]
    public void OwnerOf_CheckInTheReviewStage_IsTheCheckLoop()
    {
        // Ownership is by step, not stage: a Check in the review stage is not judged as a review.
        Assert.Same(LoopRules.Check, LoopRules.OwnerOf(CheckStep(W, null, stage: RunStage.Review)));
    }

    [Fact]
    public void OwnerOf_CheckTheLandLoopAdded_IsTheCheckLoop()
    {
        // The Check after a Resolve takes its FAIL or BLOCKED by the same rule as every Check.
        Assert.Same(LoopRules.Check, LoopRules.OwnerOf(CheckStep(LL, 1, stage: RunStage.Delivery)));
    }

    [Fact]
    public void OwnerOf_WorkflowReviewInTheReviewStage_IsTheReviewLoop()
    {
        // A Review the person wrote carries no loop name, yet its REVISE must start the loop.
        Assert.Same(LoopRules.Review, LoopRules.OwnerOf(ReviewStep(W, null)));
    }

    [Fact]
    public void OwnerOf_ReviewInThePlanReviewStage_IsNone()
    {
        // No loop is decided for PlanReview yet, so a REVISE there must not start one.
        Assert.Null(LoopRules.OwnerOf(ReviewStep(W, null) with { Stage = RunStage.PlanReview }));
    }

    [Fact]
    public void OwnerOf_WorkflowEditInTheImplementationStage_IsNone()
    {
        // The card's own Edit is the run's work, not a loop's round, so no loop adds a Fix or a
        // decision after it.
        Assert.Null(LoopRules.OwnerOf(EditStep()));
    }

    [Fact]
    public void OwnerOf_Resolve_IsTheLandLoop()
    {
        // A Resolve's success adds the Check before Land; unowned, it would land unchecked.
        Assert.Same(LoopRules.Land, LoopRules.OwnerOf(Resolve(1)));
    }

    [Fact]
    public void OwnerOf_FixTheReviewLoopAdded_IsTheReviewLoop()
    {
        // A Fix that answers a review may raise a flag, and only the review loop asks the person about it.
        Assert.Same(LoopRules.Review, LoopRules.OwnerOf(Fix(RL, 1)));
    }

    [Fact]
    public void OwnerOf_FixTheCheckLoopAdded_IsTheCheckLoop()
    {
        // A Fix is owned by its origin, so a check-loop Fix in the review stage is not a review's.
        Assert.Same(LoopRules.Check, LoopRules.OwnerOf(Fix(CL, 1) with { Stage = RunStage.Review }));
    }

    [Fact]
    public void OwnerOf_FixInAnotherStageThanTheReview_IsNotTheReviewLoops()
    {
        // A loop lives only inside its stage (ADR-008), so a Fix outside it is not the loop's.
        Assert.Null(LoopRules.OwnerOf(Fix(RL, 1) with { Stage = RunStage.Implementation }));
    }

    // Counting rounds.

    [Fact]
    public void RoundsSinceLastDecision_EmptyRun_ReturnsZero()
    {
        // The walk starts at the last step when the position is past it; on an empty list that is
        // -1, which must read as no rounds, not an index error.
        Assert.Equal(0, LoopRules.RoundsSinceLastDecision(Run(), -1, LL));
    }

    [Fact]
    public void RoundsSinceLastDecision_PositionBelowZero_ReturnsZero()
    {
        // The Land loop counts from the step before Land, which is -1 when Land is the only step.
        Assert.Equal(0, LoopRules.RoundsSinceLastDecision(Run(Resolve(1)), -1, LL));
    }

    [Fact]
    public void RoundsSinceLastDecision_OtherLoopsDecision_IsNotCounted()
    {
        // Only the loop's own decision resets its count: a review-loop decision between two check-loop
        // checks is not the check loop's, so it is not counted.
        var run = Run(CheckStep(CL, 0), Decision(RL, 4, RunStage.Review), CheckStep(CL, 2));

        Assert.Equal(2, LoopRules.RoundsSinceLastDecision(run, 2, CL));
    }

    [Fact]
    public void RoundsSinceLastDecision_CheckAfterADecision_CountsFromTheDecision()
    {
        // Counted from the start, every Check after a Continue with feedback would be past the bound,
        // and the person's Continue with feedback would grant no round at all.
        var run = Run(Decision(CL, 3, RunStage.Review), CheckStep(CL, 4));

        Assert.Equal(1, LoopRules.RoundsSinceLastDecision(run, 1, CL));
    }

    [Fact]
    public void RoundsSinceLastDecision_WorkflowCheck_ReturnsZero()
    {
        // The workflow's own Check carries no round, so its loop starts with the whole bound ahead.
        Assert.Equal(0, LoopRules.RoundsSinceLastDecision(Run(CheckStep(W, null)), 0, CL));
    }

    [Fact]
    public void RoundsSinceLastDecision_NoResolves_ReturnsZero()
    {
        // A first conflict must be resolved, not read as a loop already used up.
        Assert.Equal(0, LastCount(Run(EditStep())));
    }

    [Fact]
    public void RoundsSinceLastDecision_TwoResolves_ReturnsTwo()
    {
        // The count decides when Land asks the person: off by one, it asks a round late or early.
        Assert.Equal(2, LastCount(Run(Resolve(1), Resolve(2))));
    }

    [Fact]
    public void RoundsSinceLastDecision_ResolvesAfterALandDecision_CountsFromTheDecision()
    {
        // Continue with feedback grants a fresh three; counted from the start, the loop would ask
        // again at once.
        Assert.Equal(1, LastCount(Run(Resolve(1), Resolve(2), Decision(LL, 2, RunStage.Delivery), Resolve(3))));
    }

    [Fact]
    public void RoundsSinceLastDecision_CheckLoopStepsBetweenResolves_StillCounts()
    {
        // When the Check after a Resolve fails, the check loop's Fix and Check sit between Resolves;
        // they run inside the Land loop and must not stop its count.
        Assert.Equal(2, LastCount(Run(Resolve(1), CheckStep(CL, 1), Resolve(2))));
    }

    [Fact]
    public void RoundsSinceLastDecision_CheckLoopDecisionBetweenTwoResolves_StillCounts()
    {
        // A check-loop decision inside the Land loop is not the Land loop's decision, so it does not
        // reset the Land loop's count.
        var run = Run(Resolve(1), CheckStep(CL, 1), Decision(CL, 1, RunStage.Delivery), Resolve(2));

        Assert.Equal(2, LastCount(run));
    }

    [Fact]
    public void RoundsSinceLastDecision_LandLoopCheckBetweenResolves_StillCounts()
    {
        // The Check after each Resolve carries the Land loop's name, and must not stop the walk.
        Assert.Equal(2, LastCount(Run(Resolve(1), CheckStep(LL, 1, stage: RunStage.Delivery), Resolve(2))));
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

        Assert.Equal(expected, LoopRules.EndsAsFixRequested(step, verdict));
    }

    [Fact]
    public void AfterStepEnded_WorkflowCheckFails_IsAgain()
    {
        // The workflow's own Check is round 0, so it has the whole bound ahead of it.
        var run = Run(CheckStep(W, null));

        Assert.Equal(LoopOutcome.Again, Ended(run, 0, check: CheckVerdict.Fail).Outcome);
    }

    [Fact]
    public void AfterStepEnded_CheckLoopCheckBelowItsBound_IsAgain()
    {
        // While rounds are left a FAIL is the tool's to fix, and the person is not asked.
        var run = Run(CheckStep(CL, LoopRules.Check.Limit!.Value - 1));

        Assert.Equal(LoopOutcome.Again, Ended(run, 0, check: CheckVerdict.Fail).Outcome);
    }

    [Fact]
    public void AfterStepEnded_CheckAfterADecision_CountsFromTheDecision()
    {
        // Continue with feedback at a check decision grants a fresh three; counted from the start,
        // the loop would ask again at once.
        var run = Run(
            Decision(CL, LoopRules.Check.Limit!.Value, RunStage.Review),
            CheckStep(CL, LoopRules.Check.Limit!.Value + 1));

        Assert.Equal(LoopOutcome.Again, Ended(run, 1, check: CheckVerdict.Fail).Outcome);
    }

    [Fact]
    public void AfterStepEnded_CheckLoopCheckAtItsBound_IsNotAgain()
    {
        // Round 3 is the fourth Check: three Fixes have answered, so its FAIL asks the person.
        var run = Run(CheckStep(CL, LoopRules.Check.Limit!.Value));

        Assert.NotEqual(LoopOutcome.Again, Ended(run, 0, check: CheckVerdict.Fail).Outcome);
    }

    [Fact]
    public void AfterStepEnded_CheckLoopCheckAtItsBound_AsksThePerson()
    {
        // Reaching the bound asks the person rather than failing the run, so the draft stays open (#195).
        var run = Run(CheckStep(CL, LoopRules.Check.Limit!.Value));

        Assert.Equal(LoopOutcome.AskThePerson, Ended(run, 0, check: CheckVerdict.Fail).Outcome);
    }

    [Fact]
    public void AfterStepEnded_CheckBelowItsBound_DoesNotAskThePerson()
    {
        // A decision before the bound would hold up a run the tool could still fix.
        var run = Run(CheckStep(CL, LoopRules.Check.Limit!.Value - 1));

        Assert.NotEqual(LoopOutcome.AskThePerson, Ended(run, 0, check: CheckVerdict.Fail).Outcome);
    }

    [Fact]
    public void AfterStepEnded_CheckCarryingItsOwnLimit_AsksAtThatLimit()
    {
        // The limit is the person's setting the run copied onto its Check, not the default of three.
        var run = Run(CheckStep(CL, 1) with { MaxFixes = 1 });

        Assert.Equal(LoopOutcome.AskThePerson, Ended(run, 0, check: CheckVerdict.Fail).Outcome);
    }

    [Fact]
    public void AfterStepEnded_CheckLoopAddsACheck_CarriesTheJudgedChecksLimit()
    {
        // Each round's Check restates the one it follows, limit included, or the second round would
        // fall back to the default.
        var run = Run(CheckStep(W, null) with { MaxFixes = 5 });

        var decision = Ended(run, 0, check: CheckVerdict.Fail);

        Assert.Equal(LoopOutcome.Again, decision.Outcome);
        Assert.Equal(5, decision.Change!.Added.Single(step => step.Kind == RunStepKind.Check).MaxFixes);
    }

    [Fact]
    public void AfterStepEnded_CheckSaidNothing_Passes()
    {
        // Only a FAIL or a BLOCKED is taken: a Check that gave no verdict did not succeed, and the
        // run stops on it.
        var decision = Ended(Run(CheckStep(W, null)), 0, succeeded: false, check: null);

        Assert.Equal(LoopOutcome.Passes, decision.Outcome);
        Assert.Null(decision.Change);
        Assert.False(decision.EndsAsFixRequested);
    }

    [Fact]
    public void AfterStepEnded_CheckSaysBlocked_AsksThePersonAtRoundZero()
    {
        // Nothing outside the change can be fixed, so a blocked Check asks at once, whatever its
        // round and however many fixes its loop had left.
        Assert.Equal(LoopOutcome.AskThePerson, Ended(Run(CheckStep(W, null)), 0, check: CheckVerdict.Blocked).Outcome);
    }

    [Fact]
    public void AfterStepEnded_CheckSaysBlockedAfterAFix_AsksThePerson()
    {
        // A block is the machine's, not the change's, so it asks at once in any round (#173).
        var decision = Ended(Run(CheckStep(CL, 1)), 0, check: CheckVerdict.Blocked);

        Assert.Equal(LoopOutcome.AskThePerson, decision.Outcome);
    }

    [Fact]
    public void AfterStepEnded_CheckPasses_Passes()
    {
        // A Fix or a decision after a PASS would hold back a change that is ready to land.
        Assert.Equal(LoopOutcome.Passes, Ended(Run(CheckStep(W, null)), 0, check: CheckVerdict.Pass).Outcome);
    }

    [Fact]
    public void AfterStepEnded_StepIsNotACheck_IsNotAgain()
    {
        // A verdict counts only from a Check; FAIL in another step's words must not start a Fix.
        var run = Run(EditStep());

        Assert.Equal(LoopOutcome.Passes, Ended(run, 0, check: CheckVerdict.Fail).Outcome);
    }

    [Fact]
    public void AfterStepEnded_CheckAddedByTheReviewLoop_ReadsItAsRoundZero()
    {
        // A loop reads only its own rounds: a round the review loop gave a step means nothing here.
        var run = Run(CheckStep(RL, 9));

        Assert.Equal(LoopOutcome.Again, Ended(run, 0, check: CheckVerdict.Fail).Outcome);
    }

    [Fact]
    public void AfterStepEnded_CheckFailsWithRoundsLeft_AddsAFixAndACheck()
    {
        // Each added step copies the agent of its kind before it, so the chosen agents keep their
        // jobs (ADR-006). Positions: Prepare 0, Plan 1, Edit 2, Review 3, Check 4, Land 5.
        var run = Around(ReviewStep(W, null), CheckStep(W, null, CheckAgent, CheckModel, RunStage.Review));

        var decision = Ended(run, 4, check: CheckVerdict.Fail);

        Assert.Equal(CL, decision.Loop);
        Assert.Equal(LoopOutcome.Again, decision.Outcome);
        Assert.True(decision.EndsAsFixRequested);
        Assert.Equal("A fix and another check follow.", decision.SentenceAdded);
        Assert.False(decision.Change!.AddsADecision);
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

        Assert.Equal(CL, decision.Loop);
        Assert.Equal(LoopOutcome.AskThePerson, decision.Outcome);
        Assert.True(decision.EndsAsFixRequested);
        Assert.Equal("A person decides how to go on.", decision.SentenceAdded);
        AssertChange(decision.Change, 10, 12, RunStepKind.Check, RunStage.Review, added: 1);
        Assert.True(decision.Change!.AddsADecision);
        AssertDecision(decision.Change.Added[0], CL, 3, "Three rounds of fixes did not make the check pass.");
    }

    [Fact]
    public void AfterStepEnded_CheckSaysBlocked_AsksThePersonWithNoFix()
    {
        // The agent cannot fix the machine, so a Fix would only spend a round (#173).
        var run = Around(ReviewStep(W, null), CheckStep(W, null, CheckAgent, CheckModel, RunStage.Review));

        var decision = Ended(run, 4, check: CheckVerdict.Blocked);

        Assert.Equal(CL, decision.Loop);
        Assert.Equal(LoopOutcome.AskThePerson, decision.Outcome);
        Assert.True(decision.EndsAsFixRequested);
        Assert.Equal("A person decides how to go on.", decision.SentenceAdded);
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

        Assert.Equal(RL, decision.Loop);
        Assert.Equal(LoopOutcome.AskThePerson, decision.Outcome);
        Assert.False(decision.EndsAsFixRequested);
        Assert.Null(decision.SentenceAdded);
        AssertChange(decision.Change, 3, 6, RunStepKind.Review, RunStage.Review, added: 1);
        Assert.True(decision.Change!.AddsADecision);
        AssertDecision(decision.Change.Added[0], RL, 0, "scope: Is this inside the card?");
    }

    [Fact]
    public void AfterStepEnded_FixRaisesAFlag_AsksThePersonAtTheFixsRound()
    {
        // The Fix that answered a review raised it, so the decision carries the Fix's own round.
        var run = Around(ReviewStep(W, null), Fix(RL, 1), ReviewStep(RL, 1), CheckStep(W, null));
        var flag = new Flag { Category = "risky", Question = "May I delete the table?" };

        var decision = Ended(run, 4, flag: flag);

        Assert.Equal(LoopOutcome.AskThePerson, decision.Outcome);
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

        Assert.Equal(LoopOutcome.Passes, decision.Outcome);
        Assert.Null(decision.Change);
    }

    [Fact]
    public void AfterStepEnded_ReviewMarksAFindingAgain_AsksThePerson()
    {
        // A repeated finding won't change in another round, so going again only spends the bound.
        var run = Around(ReviewStep(W, null), CheckStep(W, null, stage: RunStage.Review));

        var decision = Ended(run, 3, verdict: ReviewVerdict.Revise, noProgress: true);

        Assert.Equal(RL, decision.Loop);
        Assert.Equal(LoopOutcome.AskThePerson, decision.Outcome);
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

        Assert.Equal(RL, decision.Loop);
        Assert.Equal(LoopOutcome.Again, decision.Outcome);
        Assert.False(decision.EndsAsFixRequested);
        Assert.Null(decision.SentenceAdded);
        Assert.False(decision.Change!.AddsADecision);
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

        Assert.Equal(RL, decision.Loop);
        Assert.Equal(LoopOutcome.AskThePerson, decision.Outcome);
        AssertChange(decision.Change, 7, 10, RunStepKind.Review, RunStage.Review, added: 1);
        AssertDecision(decision.Change!.Added[0], RL, 2, "Two rounds of review did not reach a clean review.");
    }

    [Fact]
    public void AfterStepEnded_ReviseWithNoBound_Passes()
    {
        // A Review with no MaxFixes reports and does not loop, so its REVISE adds no round.
        var run = Around(ReviewStep(W, null) with { MaxFixes = null }, CheckStep(W, null, stage: RunStage.Review));

        var decision = Ended(run, 3, verdict: ReviewVerdict.Revise);

        Assert.Equal(LoopOutcome.Passes, decision.Outcome);
        Assert.Null(decision.Change);
    }

    [Fact]
    public void AfterStepEnded_NoBoundReviewRaisesAFlag_DoesNotAskThePerson()
    {
        // A Review with no MaxFixes starts no loop, so a flag from it is the run's own business and
        // must not pause a run that has nothing to go round with.
        var run = Around(ReviewStep(W, null) with { MaxFixes = null }, CheckStep(W, null, stage: RunStage.Review));
        var flag = new Flag { Category = "scope", Question = "Is this inside the card?" };

        var decision = Ended(run, 3, flag: flag);

        Assert.Equal(LoopOutcome.Passes, decision.Outcome);
        Assert.Null(decision.Change);
    }

    [Fact]
    public void AfterStepEnded_NoBoundReviewMarksAFindingAgain_DoesNotAskThePerson()
    {
        // The same rule for an (again) mark: with no loop to send round, there is no no-progress to act on.
        var run = Around(ReviewStep(W, null) with { MaxFixes = null }, CheckStep(W, null, stage: RunStage.Review));

        var decision = Ended(run, 3, verdict: ReviewVerdict.Revise, noProgress: true);

        Assert.Equal(LoopOutcome.Passes, decision.Outcome);
        Assert.Null(decision.Change);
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

        Assert.Equal(LoopOutcome.Passes, decision.Outcome);
        Assert.Null(decision.Change);
    }

    [Fact]
    public void AfterStepEnded_ReviewPasses_Passes()
    {
        // A Fix after a clean review would send the agent looking for findings that are not there.
        var run = Around(ReviewStep(W, null), CheckStep(W, null, stage: RunStage.Review));

        var decision = Ended(run, 3, verdict: ReviewVerdict.Pass);

        Assert.Equal(LoopOutcome.Passes, decision.Outcome);
        Assert.Null(decision.Change);
    }

    [Fact]
    public void AfterStepEnded_ReviewInThePlanReviewStage_HasNothingToDo()
    {
        // A loop in PlanReview is not decided yet, so a REVISE there starts none.
        var run = Around(ReviewStep(W, null) with { Stage = RunStage.PlanReview });

        Assert.Same(LoopDecision.NothingToDo, Ended(run, 3, verdict: ReviewVerdict.Revise));
    }

    [Fact]
    public void AfterStepEnded_StepNoLoopOwns_HasNothingToDo()
    {
        // A step outside every loop ends as the run's own, and no loop may add steps after it.
        var run = Run(new RunStep { Name = "Plan", Kind = RunStepKind.Plan, Performer = RunPerformer.Agent });

        Assert.Same(LoopDecision.NothingToDo, Ended(run, 0));
    }

    [Fact]
    public void AfterStepEnded_FixTheCheckLoopAdded_HasNothingToDo()
    {
        // The Check after the Fix judges it; deciding at the Fix as well would add a second round.
        var run = Run(CheckStep(W, null), Fix(CL, 1) with { Stage = RunStage.Review });

        Assert.Same(LoopDecision.NothingToDo, Ended(run, 1));
    }

    [Fact]
    public void AfterStepEnded_ResolveSucceeds_AddsACheckAfterIt()
    {
        // A Resolve edits code, so Land must not publish it before a Check has run. The Check
        // copies the nearest earlier Check, and carries the Resolve's round.
        var run = Around(
            ReviewStep(W, null),
            CheckStep(W, null, CheckAgent, CheckModel, RunStage.Review),
            Resolve(1));

        var decision = Ended(run, 5);

        Assert.Equal(LL, decision.Loop);
        Assert.Equal(LoopOutcome.Passes, decision.Outcome);
        Assert.False(decision.EndsAsFixRequested);
        AssertChange(decision.Change, 5, 7, RunStepKind.Edit, RunStage.Delivery, added: 1);
        Assert.False(decision.Change!.AddsADecision);
        AssertStep(decision.Change.Added[0], "Check", RunStepKind.Check, RunPerformer.Agent, CheckAgent, CheckModel, null, LL, 1);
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

        Assert.Equal(LoopOutcome.Passes, decision.Outcome);
        Assert.Null(decision.Change);
    }

    [Fact]
    public void AfterStepEnded_FlagWithRevise_AsksWithTheFlagsReason()
    {
        // A flag is a question only the person can answer; another round would guess at it.
        var run = Around(ReviewStep(W, null), CheckStep(W, null, stage: RunStage.Review));
        var flag = new Flag { Category = "conflict", Question = "Which wins?" };

        var decision = Ended(run, 3, verdict: ReviewVerdict.Revise, flag: flag);

        Assert.Equal(LoopOutcome.AskThePerson, decision.Outcome);
        Assert.Equal("conflict: Which wins?", decision.Change!.Added[0].Detail);
    }

    [Fact]
    public void AfterStepEnded_FlagWithAFindingMarkedAgain_AsksWithTheFlagsReason()
    {
        // The flag is the person's question; the repeated-finding reason would hide it.
        var run = Around(ReviewStep(W, null), CheckStep(W, null, stage: RunStage.Review));
        var flag = new Flag { Category = "conflict", Question = "Which wins?" };

        var decision = Ended(run, 3, verdict: ReviewVerdict.Revise, flag: flag, noProgress: true);

        Assert.Equal("conflict: Which wins?", decision.Change!.Added[0].Detail);
    }

    [Fact]
    public void AfterStepEnded_StepFailedThatIsNotAFailingCheck_PassesWithNoChange()
    {
        // The coordinator stops a run only on a failed step its loop passes; a loop that answered
        // one would have it moved as finished, and the run would walk past the failure.
        var run = Around(ReviewStep(W, null), CheckStep(W, null, stage: RunStage.Review));
        var flag = new Flag { Category = "scope", Question = "Is this inside the card?" };

        var decision = Ended(run, 3, succeeded: false, verdict: ReviewVerdict.Revise, flag: flag, noProgress: true);

        Assert.Equal(LoopOutcome.Passes, decision.Outcome);
        Assert.Null(decision.Change);
        Assert.Null(decision.SentenceAdded);
    }

    // Adding some steps.

    [Fact]
    public void AddSomeSteps_ZeroOnTheCheckLoop_GivesTheCheckAloneInTheSameRound()
    {
        // After a block there is nothing to fix, and the round stays so the bound counts from the
        // decision (#173).
        var run = Around(ReviewStep(W, null), CheckStep(W, null, CheckAgent, CheckModel, RunStage.Review));

        var added = LoopRules.AddSomeSteps(run, CL, 4, 2, 0);

        var check = Assert.Single(added);
        AssertStep(check, "Check", RunStepKind.Check, RunPerformer.Agent, CheckAgent, CheckModel, null, CL, 2);
    }

    [Theory]
    [InlineData(RunStepOrigin.ReviewLoop)]
    [InlineData(RunStepOrigin.LandLoop)]
    public void AddSomeSteps_ZeroOnAnotherLoop_Throws(RunStepOrigin loop)
    {
        // Only a Check is run again without a Fix; any other loop would go round changing nothing.
        var run = Around(ReviewStep(W, null), CheckStep(W, null));

        Assert.Throws<ArgumentOutOfRangeException>(() => LoopRules.AddSomeSteps(run, loop, 4, 0, 0));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(-1)]
    public void AddSomeSteps_KOtherThanZeroOrOne_Throws(int k)
    {
        // Rounds are added one at a time; any other k would skip or repeat a counted round.
        var run = Around(ReviewStep(W, null), CheckStep(W, null));

        Assert.Throws<ArgumentOutOfRangeException>(() => LoopRules.AddSomeSteps(run, CL, 4, 0, k));
    }

    [Fact]
    public void AddSomeSteps_OneOnTheLandLoop_GivesOneResolve()
    {
        // The Land loop's Check is added only once its Resolve succeeds, so a round is one Resolve.
        var run = Around(ReviewStep(W, null), CheckStep(W, null));

        var added = LoopRules.AddSomeSteps(run, LL, 5, 0, 1);

        AssertStep(Assert.Single(added), "Resolve", RunStepKind.Edit, RunPerformer.Agent, EditAgent, EditModel, null, LL, 1);
    }

    [Fact]
    public void AddSomeSteps_NoReviewToCopy_Throws()
    {
        // A Review made up from nothing would have no agent, model or bound to run with.
        var run = Around(CheckStep(W, null));

        Assert.Throws<InvalidOperationException>(() => LoopRules.AddSomeSteps(run, RL, 3, 0, 1));
    }

    [Fact]
    public void AddSomeSteps_NoCheckToCopy_Throws()
    {
        // A Check made up from nothing would have no agent or model to run with.
        var run = Around(ReviewStep(W, null));

        Assert.Throws<InvalidOperationException>(() => LoopRules.AddSomeSteps(run, CL, 3, 0, 1));
    }

    // Before Land.

    [Fact]
    public void TriesBeforeLand_FreshLand_ReturnsTrue()
    {
        // Landing without a trial merge could publish a branch that conflicts with the base.
        Assert.True(LoopRules.TriesBeforeLand(Around(CheckStep(W, null))));
    }

    [Fact]
    public void TriesBeforeLand_LandContinuedWithoutResolution_ReturnsFalse()
    {
        // The person continued without resolution, landing without the base merged in; a trial would
        // bring the decision back.
        Assert.False(LoopRules.TriesBeforeLand(Around(CheckStep(W, null), Decision(LL, 0, RunStage.Delivery, DecideAnswer.ContinueWithoutResolution))));
    }

    [Fact]
    public void AfterTrial_NothingConflicts_PassesWithNoChange()
    {
        // A clean branch lands at once, with no Resolve to spend an agent on.
        var decision = LoopRules.AfterTrial(Around(CheckStep(W, null)), []);

        Assert.Equal(LoopOutcome.Passes, decision.Outcome);
        Assert.Null(decision.Change);
    }

    [Fact]
    public void AfterTrial_ConflictsWithResolvesLeft_AddsAResolveBeforeLand()
    {
        // A conflict is the tool's to resolve while rounds are left. Land is last, at 5, and the
        // Resolve goes after the step before it.
        var run = Around(ReviewStep(W, null), CheckStep(W, null, CheckAgent, CheckModel, RunStage.Review));

        var decision = LoopRules.AfterTrial(run, ["a.cs"]);

        Assert.Equal(LL, decision.Loop);
        Assert.Equal(LoopOutcome.Again, decision.Outcome);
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

        AssertStep(Assert.Single(decision.Change!.Added), "Resolve", RunStepKind.Edit, RunPerformer.Agent, EditAgent, EditModel, null, LL, 2);
    }

    [Fact]
    public void AfterTrial_ConflictsWithNoResolvesLeft_AsksThePerson()
    {
        // Resolving without end would spend agents for nothing, so the person decides at the bound
        // (#167). Three Resolves have been tried, each followed by its Check.
        var run = AfterThreeResolves();

        var decision = LoopRules.AfterTrial(run, ["a.cs", "b.cs"]);

        Assert.Equal(LL, decision.Loop);
        Assert.Equal(LoopOutcome.AskThePerson, decision.Outcome);
        AssertChange(decision.Change, 10, 12, RunStepKind.Check, RunStage.Delivery, added: 1);
        Assert.True(decision.Change!.AddsADecision);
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

        Assert.Equal(LoopOutcome.AskThePerson, LoopRules.AfterTrial(run, ["a.cs"]).Outcome);
    }

    [Fact]
    public void AfterTrial_ConflictsWithNoResolvesLeft_AsksInTheStageOfTheStepBeforeLand()
    {
        // Only the Resolve and its Check go into Delivery after a step of another stage; the decision
        // keeps the stage of the step before it (ADR-009, addendum of 2026-10-06).
        var run = AfterThreeResolves();
        run = run.WithStep(10, step => step with { Stage = RunStage.Review });

        var decision = LoopRules.AfterTrial(run, ["a.cs"]);

        Assert.Equal(RunStage.Review, decision.Change!.Stage);
    }

    [Fact]
    public void AfterTrial_ConflictsInManyFiles_NamesFiveAndCountsTheRest()
    {
        // The decision's reason is read on the board, where a long list of files would bury it.
        var run = AfterThreeResolves();

        var decision = LoopRules.AfterTrial(run, ["a", "b", "c", "d", "e", "f", "g"]);

        Assert.EndsWith("a, b, c, d, e, and 2 more.", decision.Change!.Added[0].Detail);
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

        Assert.Equal(LoopOutcome.Again, decision.Outcome);
        Assert.Equal(5, decision.Change!.Added[0].Round);
    }

    // After an answer.

    [Fact]
    public void AfterAnswer_ContinueWithFeedbackAtADecisionAFixRaised_DropsTheWaitingReviewAndAddsTheNextRound()
    {
        // Kept, the Review queued behind the flagging Fix would judge the round twice.
        var run = Around(ReviewStep(W, null), Fix(RL, 1), Decision(RL, 1, RunStage.Review), ReviewStep(RL, 1), CheckStep(W, null));

        var decision = LoopRules.AfterAnswer(run, 5, DecideAnswer.ContinueWithFeedback);

        Assert.Equal(RL, decision.Loop);
        Assert.Equal(LoopOutcome.Again, decision.Outcome);
        AssertChange(decision.Change, 5, 9, RunStepKind.Approve, RunStage.Review, added: 2);
        Assert.Equal(DecideAnswer.ContinueWithFeedback, decision.Change!.Answer);
        Assert.True(decision.Change.DropsTheLoopsWaitingSteps);
        Assert.False(decision.Change.AddsADecision);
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

        Assert.Equal(
            [
                ("Prepare", W, null), ("Plan", W, null), ("Edit", W, null), ("Review", W, null),
                ("Fix", RL, 1), ("Decide", RL, 1),
                ("Fix", RL, 2), ("Review", RL, 2),
                ("Check", W, null), ("Land", W, null),
            ],
            Marks(applied));
        Assert.Equal(DecideAnswer.ContinueWithFeedback, applied.Steps[5].Decision);
    }

    [Fact]
    public void AfterAnswer_ContinueWithFeedbackAtAnyOtherReviewDecision_AddsAFixAndAReview()
    {
        // A review decision no Fix raised has nothing waiting behind it, so Continue with feedback
        // only adds the next round.
        var run = Around(ReviewStep(W, null), Decision(RL, 0, RunStage.Review), ReviewStep(W, null) with { Name = "Second" });

        var decision = LoopRules.AfterAnswer(run, 4, DecideAnswer.ContinueWithFeedback);

        AssertChange(decision.Change, 4, 7, RunStepKind.Approve, RunStage.Review, added: 2);
        Assert.Equal(DecideAnswer.ContinueWithFeedback, decision.Change!.Answer);
        AssertStep(decision.Change.Added[0], "Fix", RunStepKind.Edit, RunPerformer.Agent, EditAgent, EditModel, null, RL, 1);
        AssertStep(decision.Change.Added[1], "Review", RunStepKind.Review, RunPerformer.Agent, ReviewAgent, ReviewModel, 2, RL, 1);
    }

    [Fact]
    public void AfterAnswer_ContinueWithoutResolutionAtAReviewDecision_RecordsTheAnswerAndDropsOnly()
    {
        // Continuing without resolution takes the review as it is, so no round the loop had queued may run.
        var run = Around(ReviewStep(W, null), Decision(RL, 0, RunStage.Review), CheckStep(W, null));

        var decision = LoopRules.AfterAnswer(run, 4, DecideAnswer.ContinueWithoutResolution);

        Assert.Equal(RL, decision.Loop);
        Assert.Equal(LoopOutcome.Passes, decision.Outcome);
        AssertChange(decision.Change, 4, 7, RunStepKind.Approve, RunStage.Review, added: 0);
        Assert.Equal(DecideAnswer.ContinueWithoutResolution, decision.Change!.Answer);
        Assert.True(decision.Change.DropsTheLoopsWaitingSteps);
    }

    [Fact]
    public void AfterAnswer_ContinueWithoutResolutionAtADecisionAFixRaised_DropsTheWaitingReview()
    {
        // A Review left waiting after continuing without resolution would judge the change again,
        // and could ask again.
        var run = Around(ReviewStep(W, null), Fix(RL, 1), Decision(RL, 1, RunStage.Review), ReviewStep(RL, 1), CheckStep(W, null));

        var applied = run.Applying(LoopRules.AfterAnswer(run, 5, DecideAnswer.ContinueWithoutResolution).Change!);

        Assert.Equal(
            [
                ("Prepare", W, null), ("Plan", W, null), ("Edit", W, null), ("Review", W, null),
                ("Fix", RL, 1), ("Decide", RL, 1),
                ("Check", W, null), ("Land", W, null),
            ],
            Marks(applied));
        Assert.Equal(DecideAnswer.ContinueWithoutResolution, applied.Steps[5].Decision);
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

        Assert.Equal(CL, decision.Loop);
        Assert.Equal(LoopOutcome.Again, decision.Outcome);
        AssertChange(decision.Change, 5, 7, RunStepKind.Approve, RunStage.Review, added: 2);
        Assert.Equal(DecideAnswer.ContinueWithFeedback, decision.Change!.Answer);
        Assert.True(decision.Change.DropsTheLoopsWaitingSteps);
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

        Assert.Equal(RunStage.Implementation, decision.Change!.Stage);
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

        Assert.Equal(CL, decision.Loop);
        Assert.Equal(LoopOutcome.Passes, decision.Outcome);
        AssertChange(decision.Change, 5, 7, RunStepKind.Approve, RunStage.Review, added: 0);
        Assert.Equal(DecideAnswer.ContinueWithoutResolution, decision.Change!.Answer);
        Assert.True(decision.Change.DropsTheLoopsWaitingSteps);
    }

    [Fact]
    public void AfterAnswer_ContinueWithFeedbackAtALandDecision_AddsAResolveOfTheNextRound()
    {
        // The Resolve carries the next round, so the fresh three count from the decision.
        var run = AfterThreeResolves(withDecision: true);

        var decision = LoopRules.AfterAnswer(run, 11, DecideAnswer.ContinueWithFeedback);

        Assert.Equal(LL, decision.Loop);
        Assert.Equal(LoopOutcome.Again, decision.Outcome);
        AssertChange(decision.Change, 11, 13, RunStepKind.Approve, RunStage.Delivery, added: 1);
        Assert.Equal(DecideAnswer.ContinueWithFeedback, decision.Change!.Answer);
        Assert.True(decision.Change.DropsTheLoopsWaitingSteps);
        AssertStep(decision.Change.Added[0], "Resolve", RunStepKind.Edit, RunPerformer.Agent, EditAgent, EditModel, null, LL, 4);
    }

    [Fact]
    public void AfterAnswer_ContinueWithoutResolutionAtALandDecision_RecordsTheAnswerAndAddsNothing()
    {
        // The recorded answer stops the next trial merge; unrecorded, Land would go round again.
        var run = AfterThreeResolves(withDecision: true);

        var decision = LoopRules.AfterAnswer(run, 11, DecideAnswer.ContinueWithoutResolution);

        Assert.Equal(LL, decision.Loop);
        Assert.Equal(LoopOutcome.Passes, decision.Outcome);
        AssertChange(decision.Change, 11, 13, RunStepKind.Approve, RunStage.Delivery, added: 0);
        Assert.Equal(DecideAnswer.ContinueWithoutResolution, decision.Change!.Answer);
        Assert.True(decision.Change.DropsTheLoopsWaitingSteps);
    }

    [Fact]
    public void AfterAnswer_ContinueWithoutResolutionAtALandDecision_LeavesLandPublishingWithoutTheBaseMergedIn()
    {
        // A fresh trial after continuing without resolution would conflict again and bring back the
        // decision just answered.
        var run = AfterThreeResolves(withDecision: true);

        var applied = run.Applying(LoopRules.AfterAnswer(run, 11, DecideAnswer.ContinueWithoutResolution).Change!);

        Assert.Equal(run.Steps.Count, applied.Steps.Count);
        Assert.True(LoopRules.LandContinuedWithoutResolution(applied));
        Assert.False(LoopRules.TriesBeforeLand(applied));
    }

    [Fact]
    public void AfterAnswer_ContinueWithoutResolutionAtACheckDecisionWithNoCheckBefore_IsNotTaken()
    {
        // Nothing a step's answer reaches should crash the run, so a malformed run is left alone.
        var run = Around(ReviewStep(W, null), Decision(CL, 0, RunStage.Review));

        var decision = LoopRules.AfterAnswer(run, 4, DecideAnswer.ContinueWithoutResolution);

        Assert.Equal("Run {RunId} carried on from a check decision with no check before it to answer.", decision.NotTakenWarning);
        Assert.Null(decision.Change);
        Assert.Equal(LoopOutcome.Passes, decision.Outcome);
    }

    [Fact]
    public void AfterAnswer_ContinueWithFeedbackAtACheckDecisionWithNoCheckBefore_IsNotTaken()
    {
        // With no Check to copy, adding a round would throw inside the answer.
        var run = Around(ReviewStep(W, null), Decision(CL, 0, RunStage.Review));

        var decision = LoopRules.AfterAnswer(run, 4, DecideAnswer.ContinueWithFeedback);

        Assert.Equal("Run {RunId} carried on from a check decision with no check before it to answer.", decision.NotTakenWarning);
        Assert.Null(decision.Change);
    }

    [Fact]
    public void AfterAnswer_ContinueWithFeedbackAtAReviewDecisionWithNoReviewBefore_IsNotTaken()
    {
        // With no Review to copy, adding a round would throw inside the answer.
        var run = Around(Decision(RL, 0, RunStage.Review));

        var decision = LoopRules.AfterAnswer(run, 3, DecideAnswer.ContinueWithFeedback);

        Assert.Equal("Run {RunId} carried on from a decision with no review before it to answer.", decision.NotTakenWarning);
        Assert.Null(decision.Change);
        Assert.Equal(LoopOutcome.Passes, decision.Outcome);
    }

    [Fact]
    public void AfterAnswer_ContinueWithoutResolutionAtAReviewDecisionWithNoReviewBefore_IsTaken()
    {
        // Continuing without resolution copies nothing, so a run that could not go on can still go on.
        var run = Around(Decision(RL, 0, RunStage.Review));

        var decision = LoopRules.AfterAnswer(run, 3, DecideAnswer.ContinueWithoutResolution);

        Assert.Null(decision.NotTakenWarning);
        Assert.Equal(DecideAnswer.ContinueWithoutResolution, decision.Change!.Answer);
    }

    [Fact]
    public void AfterAnswer_Pause_HasNothingToDo()
    {
        // Pause rests the run and never reaches a loop.
        var run = Around(ReviewStep(W, null), Decision(RL, 0, RunStage.Review));

        Assert.Same(LoopDecision.NothingToDo, LoopRules.AfterAnswer(run, 4, DecideAnswer.Pause));
    }

    [Fact]
    public void AfterAnswer_StepThatIsNotADecision_HasNothingToDo()
    {
        // A person's own approve step has no loop behind it, so its answer must not add a round.
        var run = Around(ReviewStep(W, null), Decision(W, 0, RunStage.PlanReview));

        Assert.Same(LoopDecision.NothingToDo, LoopRules.AfterAnswer(run, 4, DecideAnswer.ContinueWithFeedback));
    }

    // Pause facts.

    [Fact]
    public void PausesOf_RunWithNoDecision_ReturnsNothing()
    {
        // A workflow's own approve step is answered with words alone, so it is no pause.
        Assert.Empty(LoopRules.PausesOf(Run(ReviewStep(W, null), Decision(W, 0, RunStage.PlanReview), CheckStep(W, null))));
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

        Assert.Equal([4, 6, 9], pauses.Select(pause => pause.Position));
        Assert.Equal([RL, CL, LL], pauses.Select(pause => pause.Loop));
        Assert.Equal([1, 3, 1], pauses.Select(pause => pause.Round));
        Assert.Equal(
            [
                "scope: Is this too broad?",
                "Three rounds of fixes did not make the check pass.",
                "The branch still conflicts with main.",
            ],
            pauses.Select(pause => pause.Reason));
        Assert.All(pauses, pause => Assert.Equal(
            [DecideAnswer.ContinueWithFeedback, DecideAnswer.ContinueWithoutResolution, DecideAnswer.Pause],
            pause.Choices));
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
        var pause = Assert.Single(LoopRules.PausesOf(Run(Decision(loop, 0, RunStage.Review) with { State = state })));

        Assert.True(pause.Waiting);
    }

    [Fact]
    public void PausesOf_DecisionTheRunHasNotReachedOrHasPassed_IsNotWaiting()
    {
        var notReached = LoopRules.PausesOf(Run(
            ReviewStep(W, null), Decision(CL, 0, RunStage.Review), Decision(LL, 0, RunStage.Delivery)));
        var passed = Assert.Single(
            LoopRules.PausesOf(Run(Decision(RL, 0, RunStage.Review, DecideAnswer.ContinueWithFeedback))));

        Assert.All(notReached, pause => Assert.False(pause.Waiting));
        Assert.False(passed.Waiting);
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

        var pause = Assert.Single(LoopRules.PausesOf(run));

        Assert.Equal(DecideAnswer.ContinueWithoutResolution, pause.Answer);
        Assert.Equal("Three rounds of review did not reach a clean review.", pause.Reason);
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

        Assert.Equal("conflict: which wins — left or right?", Assert.Single(LoopRules.PausesOf(run)).Reason);
    }

    [Fact]
    public void PausesOf_UnansweredReasonEndingLikeAnAnswer_IsKeptWhole()
    {
        // Only the recorded answer's own ending is removed, never one that merely looks like it.
        const string reason = "The last round said: Accepted — Continued with feedback.";

        Assert.Equal(
            reason,
            Assert.Single(LoopRules.PausesOf(Run(Decision(RL, 0, RunStage.Review) with { Detail = reason }))).Reason);
    }

    [Fact]
    public void AnsweredSentence_ContinueWithFeedback_AppendsItsEnding()
    {
        Assert.Equal(
            "A flag. — Continued with feedback.",
            LoopRules.AnsweredSentence("A flag.", DecideAnswer.ContinueWithFeedback));
    }

    [Fact]
    public void AnsweredSentence_ContinueWithoutResolution_AppendsItsEnding()
    {
        Assert.Equal(
            "A flag. — Continued without resolution.",
            LoopRules.AnsweredSentence("A flag.", DecideAnswer.ContinueWithoutResolution));
    }

    [Fact]
    public void AnsweredSentence_Pause_ReturnsTheReasonUnchanged()
    {
        // Pause rests the run instead of answering a loop, so it adds no ending.
        Assert.Equal("A flag.", LoopRules.AnsweredSentence("A flag.", DecideAnswer.Pause));
    }

    // Reading the answer.

    [Fact]
    public void AnswerAt_DecisionWithAnAnswer_ReturnsIt()
    {
        // The stored word is the only source of the answer, so each word reads back as itself.
        var decision = Decision(RL, 1, RunStage.Review, DecideAnswer.ContinueWithFeedback);

        Assert.Equal(DecideAnswer.ContinueWithFeedback, LoopRules.AnswerAt(decision));
        Assert.Equal(DecideAnswer.ContinueWithoutResolution, LoopRules.AnswerAt(decision with { Decision = DecideAnswer.ContinueWithoutResolution }));
    }

    [Fact]
    public void AnswerAt_DecisionNotYetAnswered_ReturnsNull()
    {
        // A waiting decision read as answered would let the run walk past it.
        Assert.Null(LoopRules.AnswerAt(Decision(RL, 1, RunStage.Review)));
    }

    [Fact]
    public void AnswerAt_WorkflowApproveStep_ReturnsNull()
    {
        // A person's own approve step is answered with words and records no choice, so there is none to read.
        Assert.Null(LoopRules.AnswerAt(Decision(W, 0, RunStage.PlanReview) with { State = RunStepState.Succeeded }));
    }

    [Fact]
    public void LandContinuedWithoutResolution_DecisionWithContinueWithoutResolutionRecorded_ReturnsTrue()
    {
        // This is what lets Land publish without a trial once the person chose to continue without
        // resolution.
        Assert.True(LoopRules.LandContinuedWithoutResolution(Run(Decision(LL, 2, RunStage.Delivery, DecideAnswer.ContinueWithoutResolution))));
    }

    [Fact]
    public void LandContinuedWithoutResolution_ResolveAfterTheDecision_ReturnsFalse()
    {
        // Once a Resolve has run the branch has changed, and the earlier choice no longer holds.
        Assert.False(LoopRules.LandContinuedWithoutResolution(
            Run(Decision(LL, 2, RunStage.Delivery, DecideAnswer.ContinueWithoutResolution), Resolve(3))));
    }

    [Fact]
    public void LandContinuedWithoutResolution_DecisionContinuedWithFeedback_ReturnsFalse()
    {
        // Continue with feedback asked for another round, not for landing unchecked.
        Assert.False(LoopRules.LandContinuedWithoutResolution(Run(Decision(LL, 2, RunStage.Delivery, DecideAnswer.ContinueWithFeedback))));
    }

    [Fact]
    public void LandContinuedWithoutResolution_NoDecision_ReturnsFalse()
    {
        // A run with no Land decision has no answer to skip the trial on, so it must try the merge.
        Assert.False(LoopRules.LandContinuedWithoutResolution(Run(Resolve(1))));
    }

    [Fact]
    public void AfterStepEnded_EditHeldLockedFiles_AsksThePersonAtALockedFilesDecision()
    {
        var run = Around(ReviewStep(W, null));

        var decision = Ended(run, 2, held: ["CLAUDE.md"]);

        Assert.Equal(LoopOutcome.AskThePerson, decision.Outcome);
        AssertChange(decision.Change, 2, 5, RunStepKind.Edit, RunStage.Implementation, added: 1);
        Assert.True(decision.Change!.AddsADecision);
        Assert.Equal(RunStepOrigin.LockedFiles, decision.Change.Added[0].Origin);
        Assert.Equal(RunStepKind.Approve, decision.Change.Added[0].Kind);
        Assert.StartsWith("This step changed a locked file: CLAUDE.md.", decision.Change.Added[0].Detail);
    }

    [Fact]
    public void AfterStepEnded_CheckFailsAndHeldLockedFiles_PutsTheLockedFilesDecisionBeforeTheRound()
    {
        // The person allows or drops the change before a Fix builds on it.
        var run = Around(ReviewStep(W, null), CheckStep(W, null, CheckAgent, CheckModel, RunStage.Review));

        var decision = Ended(run, 4, check: CheckVerdict.Fail, held: ["docs/ADR-004.md"]);

        Assert.Equal(LoopOutcome.AskThePerson, decision.Outcome);
        Assert.True(decision.EndsAsFixRequested);
        Assert.Equal(
            [RunStepOrigin.LockedFiles, CL, CL],
            decision.Change!.Added.Select(step => step.Origin));
    }

    [Fact]
    public void AfterStepEnded_FailedStepHeldLockedFiles_AddsNoDecision()
    {
        // The run ends at the step, and a retry puts its files back.
        var run = Around(ReviewStep(W, null));

        Assert.Same(LoopDecision.NothingToDo, Ended(run, 2, succeeded: false, held: ["CLAUDE.md"]));
    }

    [Fact]
    public void AfterAnswer_AllowAtALockedFilesDecision_RecordsTheAnswerAndAddsNothing()
    {
        var run = Around(LockedFilesDecision(), ReviewStep(W, null));

        var decision = LoopRules.AfterAnswer(run, 3, DecideAnswer.Allow);

        Assert.Equal(LoopOutcome.Passes, decision.Outcome);
        Assert.Equal(DecideAnswer.Allow, decision.Change!.Answer);
        Assert.Empty(decision.Change.Added);
        Assert.False(decision.Change.DropsTheLoopsWaitingSteps);
    }

    [Fact]
    public void AfterAnswer_ContinueWithFeedbackAtALockedFilesDecision_IsNotTaken()
    {
        var run = Around(LockedFilesDecision(), ReviewStep(W, null));

        var decision = LoopRules.AfterAnswer(run, 3, DecideAnswer.ContinueWithFeedback);

        Assert.Null(decision.Change);
        Assert.NotNull(decision.NotTakenWarning);
    }

    [Fact]
    public void AfterAnswer_CheckDecisionAfterALockedFilesDecision_ReadsTheCheckBeforeBoth()
    {
        var run = Around(
            CheckStep(W, null, CheckAgent, CheckModel, RunStage.Review) with { CheckVerdict = CheckVerdict.Fail },
            LockedFilesDecision(RunStage.Review),
            Decision(CL, 0, RunStage.Review));

        var decision = LoopRules.AfterAnswer(run, 5, DecideAnswer.ContinueWithFeedback);

        Assert.Null(decision.NotTakenWarning);
        Assert.Equal([RunStepKind.Edit, RunStepKind.Check], decision.Change!.Added.Select(step => step.Kind));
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

        Assert.Equal(1, LoopRules.RoundsSinceLastDecision(run, 3, CL));
    }

    [Fact]
    public void ChoicesAt_LockedFilesDecision_IsAllowDropAndPause()
    {
        Assert.Equal(
            [DecideAnswer.Allow, DecideAnswer.Drop, DecideAnswer.Pause],
            LoopRules.ChoicesAt(LockedFilesDecision()));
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

        var pause = Assert.Single(LoopRules.PausesOf(run));

        Assert.Equal("This step changed a locked file: CLAUDE.md.", pause.Reason);
        Assert.Equal(DecideAnswer.Allow, pause.Answer);
    }

    private static RunStep LockedFilesDecision(RunStage stage = RunStage.Implementation) => new()
    {
        Name = "Decide",
        Kind = RunStepKind.Approve,
        Performer = RunPerformer.Person,
        Stage = stage,
        Origin = RunStepOrigin.LockedFiles,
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
        IReadOnlyList<string>? held = null) =>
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
            });

    private static int LastCount(Run run) =>
        LoopRules.RoundsSinceLastDecision(run, run.Steps.Count - 1, LL);

    private static string Described(StepMatch match) =>
        $"{match.Kind}/{match.Stage?.ToString() ?? "any"}/"
        + (match.Origins.Count == 0 ? "any" : string.Join("+", match.Origins));

    private static void AssertChange(
        LoopChange? change,
        int insertAfter,
        int countWhenDecided,
        RunStepKind kindAtInsert,
        RunStage stage,
        int added)
    {
        Assert.NotNull(change);
        Assert.Equal(insertAfter, change.InsertAfterPosition);
        Assert.Equal(countWhenDecided, change.StepCountWhenDecided);
        Assert.Equal(kindAtInsert, change.KindAtInsertPosition);
        Assert.Equal(stage, change.Stage);
        Assert.Equal(added, change.Added.Count);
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
        Assert.Equal(name, step.Name);
        Assert.Equal(kind, step.Kind);
        Assert.Equal(performer, step.Performer);
        Assert.Equal(agent, step.Agent);
        Assert.Equal(model, step.Model);
        Assert.Equal(maxFixes, step.MaxFixes);
        Assert.Equal(origin, step.Origin);
        Assert.Equal(round, step.Round);
        Assert.Equal(RunStepState.Waiting, step.State);
        Assert.Null(step.StartedAt);
        Assert.Null(step.Commit);
        Assert.Null(step.Detail);
    }

    private static void AssertDecision(RunStep step, RunStepOrigin loop, int round, string reason)
    {
        Assert.Equal("Decide", step.Name);
        Assert.Equal(RunStepKind.Approve, step.Kind);
        Assert.Equal(RunPerformer.Person, step.Performer);
        Assert.Null(step.Agent);
        Assert.Null(step.Model);
        Assert.Null(step.MaxFixes);
        Assert.Equal(loop, step.Origin);
        Assert.Equal(round, step.Round);
        Assert.Equal(reason, step.Detail);
    }

    private static List<(string Name, RunStepOrigin Origin, int? Round)> Marks(Run run) =>
        [.. run.Steps.Select(step => (step.Name, step.Origin, step.Round))];

    private static RunStep EditStep() => new()
    {
        Name = "Edit",
        Kind = RunStepKind.Edit,
        Performer = RunPerformer.Agent,
        Stage = RunStage.Implementation,
        Agent = EditAgent,
        Model = EditModel,
    };

    private static RunStep ReviewStep(RunStepOrigin origin, int? round) => new()
    {
        Name = "Review",
        Kind = RunStepKind.Review,
        Performer = RunPerformer.Agent,
        Stage = RunStage.Review,
        Agent = ReviewAgent,
        Model = ReviewModel,
        MaxFixes = 2,
        Origin = origin,
        Round = round,
    };

    private static RunStep CheckStep(
        RunStepOrigin origin,
        int? round,
        string? agent = null,
        string? model = null,
        RunStage stage = RunStage.Implementation) => new()
    {
        Name = "Check",
        Kind = RunStepKind.Check,
        Performer = RunPerformer.Agent,
        Stage = stage,
        Agent = agent,
        Model = model,
        Origin = origin,
        Round = round,
    };

    private static RunStep Fix(RunStepOrigin origin, int round) => new()
    {
        Name = "Fix",
        Kind = RunStepKind.Edit,
        Performer = RunPerformer.Agent,
        Stage = RunStage.Review,
        Agent = EditAgent,
        Model = EditModel,
        Origin = origin,
        Round = round,
    };

    private static RunStep Resolve(int round) => new()
    {
        Name = "Resolve",
        Kind = RunStepKind.Edit,
        Performer = RunPerformer.Agent,
        Stage = RunStage.Delivery,
        Agent = EditAgent,
        Model = EditModel,
        Origin = LL,
        Round = round,
    };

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
        new RunStep { Name = "Prepare", Kind = RunStepKind.Prepare, Performer = RunPerformer.Tool, Stage = RunStage.Plan },
        new RunStep { Name = "Plan", Kind = RunStepKind.Plan, Performer = RunPerformer.Agent, Stage = RunStage.Plan },
        EditStep(),
        .. steps,
        new RunStep { Name = "Land", Kind = RunStepKind.Land, Performer = RunPerformer.Tool, Stage = RunStage.Delivery },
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

    private static Run Run(params RunStep[] steps) => new()
    {
        Id = "aaaaaaaa",
        Repository = "someone/some-repo",
        CardTitle = "The loops are decided in one place",
        StartedAt = DateTimeOffset.UtcNow,
        Steps = steps,
    };
}
