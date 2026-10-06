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
    public void PauseName_Always_IsDecide()
    {
        // The board shows every pause by this name, and runs already stored carry it.
        Assert.Equal("Decide", LoopRules.PauseName);
    }

    [Fact]
    public void IsPause_ApproveStepOfALoop_IsAPause()
    {
        // A pause is known by its origin, so its answer reaches the loop whatever it is called.
        Assert.True(LoopRules.IsPause(Pause(RL, 0, RunStage.Review)));
    }

    [Fact]
    public void IsPause_ApproveStepOfTheWorkflow_IsNotAPause()
    {
        // A person's own approve step is answered with words; read as a pause, it would refuse them
        // and demand Continue, Accept or Stop.
        Assert.False(LoopRules.IsPause(Pause(W, 0, RunStage.PlanReview)));
    }

    [Fact]
    public void IsPause_LoopStepThatIsNotApprove_IsNotAPause()
    {
        // Read as a pause, a loop's Fix that succeeded would read as a person's Continue wherever an
        // answer is looked up.
        Assert.False(LoopRules.IsPause(Fix(RL, 1)));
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
        // The card's own Edit is the run's work, not a loop's round, so no loop adds a Fix or a pause after it.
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
        // A Fix that answers a review may raise a flag, and only the review loop pauses on it.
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
    public void RoundsSinceLastPause_EmptyRun_ReturnsZero()
    {
        // The walk starts at the last step when the position is past it; on an empty list that is
        // -1, which must read as no rounds, not an index error.
        Assert.Equal(0, LoopRules.RoundsSinceLastPause(Run(), -1, LL));
    }

    [Fact]
    public void RoundsSinceLastPause_PositionBelowZero_ReturnsZero()
    {
        // The Land loop counts from the step before Land, which is -1 when Land is the only step.
        Assert.Equal(0, LoopRules.RoundsSinceLastPause(Run(Resolve(1)), -1, LL));
    }

    [Fact]
    public void RoundsSinceLastPause_OtherLoopsPause_IsNotCounted()
    {
        // Only the loop's own pause resets its count: a review-loop pause between two check-loop
        // checks is not the check loop's, so it is not counted.
        var run = Run(CheckStep(CL, 0), Pause(RL, 4, RunStage.Review), CheckStep(CL, 2));

        Assert.Equal(2, LoopRules.RoundsSinceLastPause(run, 2, CL));
    }

    [Fact]
    public void RoundsSinceLastPause_CheckAfterAPause_CountsFromThePause()
    {
        // Counted from the start, every Check after a Continue would be past the bound, and the
        // person's Continue would grant no round at all.
        var run = Run(Pause(CL, 3, RunStage.Review), CheckStep(CL, 4));

        Assert.Equal(1, LoopRules.RoundsSinceLastPause(run, 1, CL));
    }

    [Fact]
    public void RoundsSinceLastPause_WorkflowCheck_ReturnsZero()
    {
        // The workflow's own Check carries no round, so its loop starts with the whole bound ahead.
        Assert.Equal(0, LoopRules.RoundsSinceLastPause(Run(CheckStep(W, null)), 0, CL));
    }

    [Fact]
    public void RoundsSinceLastPause_NoResolves_ReturnsZero()
    {
        // A first conflict must be resolved, not read as a loop already used up.
        Assert.Equal(0, LastCount(Run(EditStep())));
    }

    [Fact]
    public void RoundsSinceLastPause_TwoResolves_ReturnsTwo()
    {
        // The count decides when Land asks the person: off by one, it asks a round late or early.
        Assert.Equal(2, LastCount(Run(Resolve(1), Resolve(2))));
    }

    [Fact]
    public void RoundsSinceLastPause_ResolvesAfterALandPause_CountsFromThePause()
    {
        // A Continue at the pause grants a fresh three; counted from the start, it pauses at once.
        Assert.Equal(1, LastCount(Run(Resolve(1), Resolve(2), Pause(LL, 2, RunStage.Delivery), Resolve(3))));
    }

    [Fact]
    public void RoundsSinceLastPause_CheckLoopStepsBetweenResolves_StillCounts()
    {
        // When the Check after a Resolve fails, the check loop's Fix and Check sit between Resolves;
        // they run inside the Land loop and must not stop its count.
        Assert.Equal(2, LastCount(Run(Resolve(1), CheckStep(CL, 1), Resolve(2))));
    }

    [Fact]
    public void RoundsSinceLastPause_CheckLoopPauseBetweenTwoResolves_StillCounts()
    {
        // A check-loop pause inside the Land loop is not the Land loop's pause, so it does not reset
        // the Land loop's count.
        var run = Run(Resolve(1), CheckStep(CL, 1), Pause(CL, 1, RunStage.Delivery), Resolve(2));

        Assert.Equal(2, LastCount(run));
    }

    [Fact]
    public void RoundsSinceLastPause_LandLoopCheckBetweenResolves_StillCounts()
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
    public void AfterStepEnded_CheckAfterAPause_CountsFromThePause()
    {
        // A Continue at a check pause grants a fresh three; counted from the start, it pauses at
        // once.
        var run = Run(
            Pause(CL, LoopRules.Check.Limit!.Value, RunStage.Review),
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
        // Reaching the bound pauses rather than fails the run, so the draft stays open (#195).
        var run = Run(CheckStep(CL, LoopRules.Check.Limit!.Value));

        Assert.Equal(LoopOutcome.AskThePerson, Ended(run, 0, check: CheckVerdict.Fail).Outcome);
    }

    [Fact]
    public void AfterStepEnded_CheckBelowItsBound_DoesNotAskThePerson()
    {
        // A pause before the bound would stop a run the tool could still fix.
        var run = Run(CheckStep(CL, LoopRules.Check.Limit!.Value - 1));

        Assert.NotEqual(LoopOutcome.AskThePerson, Ended(run, 0, check: CheckVerdict.Fail).Outcome);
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
        // A Fix or a pause after a PASS would hold back a change that is ready to land.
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
        Assert.False(decision.Change!.AddsAPause);
        AssertChange(decision.Change, 4, 6, RunStepKind.Check, RunStage.Review, added: 2);
        AssertStep(decision.Change.Added[0], "Fix", RunStepKind.Edit, RunPerformer.Agent, EditAgent, EditModel, null, CL, 1);
        AssertStep(decision.Change.Added[1], "Check", RunStepKind.Check, RunPerformer.Agent, CheckAgent, CheckModel, null, CL, 1);
    }

    [Fact]
    public void AfterStepEnded_CheckFailsWithNoRoundsLeft_AsksThePerson()
    {
        // The pause carries the loop's round, so a Continue counts its fresh three from it. Three
        // Fixes have answered the Check: Check 4, Fix 5, Check 6, Fix 7, Check 8, Fix 9, Check 10.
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
        Assert.True(decision.Change!.AddsAPause);
        AssertPause(decision.Change.Added[0], CL, 3, "Three rounds of fixes did not make the check pass.");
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
        AssertPause(
            decision.Change!.Added[0],
            CL,
            0,
            "The check was blocked by something outside the change, so no fix was tried.");
    }

    [Fact]
    public void AfterStepEnded_ReviewStageStepRaisesAFlag_AsksThePerson()
    {
        // A flag is a question only the person can answer, so the loop pauses rather than guesses.
        // A Review here, though a Fix that answers a review may raise one too.
        var run = Around(ReviewStep(W, null), CheckStep(W, null, stage: RunStage.Review));
        var flag = new Flag { Category = "scope", Question = "Is this inside the card?" };

        var decision = Ended(run, 3, flag: flag);

        Assert.Equal(RL, decision.Loop);
        Assert.Equal(LoopOutcome.AskThePerson, decision.Outcome);
        Assert.False(decision.EndsAsFixRequested);
        Assert.Null(decision.SentenceAdded);
        AssertChange(decision.Change, 3, 6, RunStepKind.Review, RunStage.Review, added: 1);
        Assert.True(decision.Change!.AddsAPause);
        AssertPause(decision.Change.Added[0], RL, 0, "scope: Is this inside the card?");
    }

    [Fact]
    public void AfterStepEnded_FixRaisesAFlag_PausesAtTheFixsRound()
    {
        // The Fix that answered a review raised it, so the pause carries the Fix's own round.
        var run = Around(ReviewStep(W, null), Fix(RL, 1), ReviewStep(RL, 1), CheckStep(W, null));
        var flag = new Flag { Category = "risky", Question = "May I delete the table?" };

        var decision = Ended(run, 4, flag: flag);

        Assert.Equal(LoopOutcome.AskThePerson, decision.Outcome);
        AssertChange(decision.Change, 4, 8, RunStepKind.Edit, RunStage.Review, added: 1);
        AssertPause(decision.Change!.Added[0], RL, 1, "risky: May I delete the table?");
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
        AssertPause(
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
        Assert.False(decision.Change!.AddsAPause);
        AssertChange(decision.Change, 3, 6, RunStepKind.Review, RunStage.Review, added: 2);
        AssertStep(decision.Change.Added[0], "Fix", RunStepKind.Edit, RunPerformer.Agent, EditAgent, EditModel, null, RL, 1);
        AssertStep(decision.Change.Added[1], "Review", RunStepKind.Review, RunPerformer.Agent, ReviewAgent, ReviewModel, 2, RL, 1);
    }

    [Fact]
    public void AfterStepEnded_ReviseWithNoRoundsLeft_AsksThePerson()
    {
        // Reaching the bound pauses rather than fails the run, so the draft stays open (#165). Two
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
        AssertPause(decision.Change!.Added[0], RL, 2, "Two rounds of review did not reach a clean review.");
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
        Assert.False(decision.Change!.AddsAPause);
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
    public void AfterStepEnded_FlagWithRevise_PausesWithTheFlagsReason()
    {
        // A flag is a question only the person can answer; another round would guess at it.
        var run = Around(ReviewStep(W, null), CheckStep(W, null, stage: RunStage.Review));
        var flag = new Flag { Category = "conflict", Question = "Which wins?" };

        var decision = Ended(run, 3, verdict: ReviewVerdict.Revise, flag: flag);

        Assert.Equal(LoopOutcome.AskThePerson, decision.Outcome);
        Assert.Equal("conflict: Which wins?", decision.Change!.Added[0].Detail);
    }

    [Fact]
    public void AfterStepEnded_FlagWithAFindingMarkedAgain_PausesWithTheFlagsReason()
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
        // pause (#173).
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
    public void TriesBeforeLand_LandAlreadyRunning_ReturnsFalse()
    {
        // A resumed Land lands as it stands until its outside work is safe to repeat (#270).
        var run = Around(CheckStep(W, null));
        run = run.WithStep(run.Steps.Count - 1, land => land with { State = RunStepState.Running });

        Assert.False(LoopRules.TriesBeforeLand(run));
    }

    [Fact]
    public void TriesBeforeLand_LandPauseAccepted_ReturnsFalse()
    {
        // The person accepted landing without the base merged in; a trial brings the pause back.
        Assert.False(LoopRules.TriesBeforeLand(Around(CheckStep(W, null), Pause(LL, 0, RunStage.Delivery, DecideAnswer.Accept))));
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
        Assert.True(decision.Change!.AddsAPause);
        AssertPause(
            decision.Change.Added[0],
            LL,
            3,
            "The branch still conflicts with main after three rounds of resolving it: a.cs, b.cs.");
    }

    [Fact]
    public void AfterTrial_ConflictsWithNoResolvesLeft_PausesInTheStageOfTheStepBeforeLand()
    {
        // Only the Resolve and its Check go into Delivery after a step of another stage; the pause
        // keeps the stage of the step before it (ADR-009, addendum of 2026-10-06).
        var run = AfterThreeResolves();
        run = run.WithStep(10, step => step with { Stage = RunStage.Review });

        var decision = LoopRules.AfterTrial(run, ["a.cs"]);

        Assert.Equal(RunStage.Review, decision.Change!.Stage);
    }

    [Fact]
    public void AfterTrial_ConflictsInManyFiles_NamesFiveAndCountsTheRest()
    {
        // The pause's reason is read on the board, where a long list of files would bury it.
        var run = AfterThreeResolves();

        var decision = LoopRules.AfterTrial(run, ["a", "b", "c", "d", "e", "f", "g"]);

        Assert.EndsWith("a, b, c, d, e, and 2 more.", decision.Change!.Added[0].Detail);
    }

    [Fact]
    public void AfterTrial_ConflictsAfterALandPause_CountsFromThePause()
    {
        // A Continue at the pause grants a fresh three: one Resolve has run since it, so the next is round 5.
        var run = Around(
            ReviewStep(W, null),
            CheckStep(W, null, stage: RunStage.Review),
            Resolve(1), CheckStep(LL, 1, stage: RunStage.Delivery),
            Resolve(2), CheckStep(LL, 2, stage: RunStage.Delivery),
            Resolve(3), CheckStep(LL, 3, stage: RunStage.Delivery),
            Pause(LL, 3, RunStage.Delivery, DecideAnswer.Continue),
            Resolve(4), CheckStep(LL, 4, stage: RunStage.Delivery));

        var decision = LoopRules.AfterTrial(run, ["a.cs"]);

        Assert.Equal(LoopOutcome.Again, decision.Outcome);
        Assert.Equal(5, decision.Change!.Added[0].Round);
    }

    // After an answer.

    [Fact]
    public void AfterAnswer_ContinueAtAPauseAFixRaised_DropsTheWaitingReviewAndAddsTheNextRound()
    {
        // Kept, the Review queued behind the flagging Fix would judge the round twice.
        var run = Around(ReviewStep(W, null), Fix(RL, 1), Pause(RL, 1, RunStage.Review), ReviewStep(RL, 1), CheckStep(W, null));

        var decision = LoopRules.AfterAnswer(run, 5, DecideAnswer.Continue);

        Assert.Equal(RL, decision.Loop);
        Assert.Equal(LoopOutcome.Again, decision.Outcome);
        AssertChange(decision.Change, 5, 9, RunStepKind.Approve, RunStage.Review, added: 2);
        Assert.Equal(DecideAnswer.Continue, decision.Change!.Answer);
        Assert.True(decision.Change.DropsTheLoopsWaitingSteps);
        Assert.False(decision.Change.AddsAPause);
        AssertStep(decision.Change.Added[0], "Fix", RunStepKind.Edit, RunPerformer.Agent, EditAgent, EditModel, null, RL, 2);
        AssertStep(decision.Change.Added[1], "Review", RunStepKind.Review, RunPerformer.Agent, ReviewAgent, ReviewModel, 2, RL, 2);
    }

    [Fact]
    public void AfterAnswer_ContinueAtAPauseAFixRaised_GivesTodaysList()
    {
        // The code before #268 inserted a Fix before the waiting Review and renumbered that Review.
        // The list written out here is what it built, and what one rule must still build.
        var run = Around(ReviewStep(W, null), Fix(RL, 1), Pause(RL, 1, RunStage.Review), ReviewStep(RL, 1), CheckStep(W, null));

        var applied = run.Applying(LoopRules.AfterAnswer(run, 5, DecideAnswer.Continue).Change!);

        Assert.Equal(
            [
                ("Prepare", W, null), ("Plan", W, null), ("Edit", W, null), ("Review", W, null),
                ("Fix", RL, 1), ("Decide", RL, 1),
                ("Fix", RL, 2), ("Review", RL, 2),
                ("Check", W, null), ("Land", W, null),
            ],
            Marks(applied));
        Assert.Equal(DecideAnswer.Continue, applied.Steps[5].PauseAnswer);
    }

    [Fact]
    public void AfterAnswer_ContinueAtAnyOtherReviewPause_AddsAFixAndAReview()
    {
        // A review pause no Fix raised has nothing waiting behind it, so Continue only adds the next round.
        var run = Around(ReviewStep(W, null), Pause(RL, 0, RunStage.Review), ReviewStep(W, null) with { Name = "Second" });

        var decision = LoopRules.AfterAnswer(run, 4, DecideAnswer.Continue);

        AssertChange(decision.Change, 4, 7, RunStepKind.Approve, RunStage.Review, added: 2);
        Assert.Equal(DecideAnswer.Continue, decision.Change!.Answer);
        AssertStep(decision.Change.Added[0], "Fix", RunStepKind.Edit, RunPerformer.Agent, EditAgent, EditModel, null, RL, 1);
        AssertStep(decision.Change.Added[1], "Review", RunStepKind.Review, RunPerformer.Agent, ReviewAgent, ReviewModel, 2, RL, 1);
    }

    [Fact]
    public void AfterAnswer_AcceptAtAReviewPause_RecordsTheAnswerAndDropsOnly()
    {
        // Accept takes the review as it is, so no round the loop had queued may run.
        var run = Around(ReviewStep(W, null), Pause(RL, 0, RunStage.Review), CheckStep(W, null));

        var decision = LoopRules.AfterAnswer(run, 4, DecideAnswer.Accept);

        Assert.Equal(RL, decision.Loop);
        Assert.Equal(LoopOutcome.Passes, decision.Outcome);
        AssertChange(decision.Change, 4, 7, RunStepKind.Approve, RunStage.Review, added: 0);
        Assert.Equal(DecideAnswer.Accept, decision.Change!.Answer);
        Assert.True(decision.Change.DropsTheLoopsWaitingSteps);
    }

    [Fact]
    public void AfterAnswer_AcceptAtAPauseAFixRaised_DropsTheWaitingReview()
    {
        // A Review left waiting after Accept would judge the change again, and could pause again.
        var run = Around(ReviewStep(W, null), Fix(RL, 1), Pause(RL, 1, RunStage.Review), ReviewStep(RL, 1), CheckStep(W, null));

        var applied = run.Applying(LoopRules.AfterAnswer(run, 5, DecideAnswer.Accept).Change!);

        Assert.Equal(
            [
                ("Prepare", W, null), ("Plan", W, null), ("Edit", W, null), ("Review", W, null),
                ("Fix", RL, 1), ("Decide", RL, 1),
                ("Check", W, null), ("Land", W, null),
            ],
            Marks(applied));
        Assert.Equal(DecideAnswer.Accept, applied.Steps[5].PauseAnswer);
    }

    [Fact]
    public void AfterAnswer_ContinueAtACheckPauseAfterFail_AddsAFixAndACheck()
    {
        // A Continue grants a fresh three, so the next round follows on from the pause's.
        var run = Around(
            ReviewStep(W, null),
            CheckStep(W, null, CheckAgent, CheckModel, RunStage.Review) with { CheckVerdict = CheckVerdict.Fail },
            Pause(CL, 3, RunStage.Review));

        var decision = LoopRules.AfterAnswer(run, 5, DecideAnswer.Continue);

        Assert.Equal(CL, decision.Loop);
        Assert.Equal(LoopOutcome.Again, decision.Outcome);
        AssertChange(decision.Change, 5, 7, RunStepKind.Approve, RunStage.Review, added: 2);
        Assert.Equal(DecideAnswer.Continue, decision.Change!.Answer);
        Assert.True(decision.Change.DropsTheLoopsWaitingSteps);
        AssertStep(decision.Change.Added[0], "Fix", RunStepKind.Edit, RunPerformer.Agent, EditAgent, EditModel, null, CL, 4);
        AssertStep(decision.Change.Added[1], "Check", RunStepKind.Check, RunPerformer.Agent, CheckAgent, CheckModel, null, CL, 4);
    }

    [Fact]
    public void AfterAnswer_ContinueAtACheckPauseAfterBlocked_AddsTheCheckAlone()
    {
        // No Fix, and the Check keeps the pause's round: the bound counts from the pause (#173).
        var run = Around(
            ReviewStep(W, null),
            CheckStep(W, null, CheckAgent, CheckModel, RunStage.Review) with { CheckVerdict = CheckVerdict.Blocked },
            Pause(CL, 2, RunStage.Review));

        var decision = LoopRules.AfterAnswer(run, 5, DecideAnswer.Continue);

        AssertChange(decision.Change, 5, 7, RunStepKind.Approve, RunStage.Review, added: 1);
        AssertStep(decision.Change!.Added[0], "Check", RunStepKind.Check, RunPerformer.Agent, CheckAgent, CheckModel, null, CL, 2);
    }

    [Fact]
    public void AfterAnswer_ContinueAtACheckPause_AddsTheStepsInTheChecksStage()
    {
        // A loop lives only inside its stage (ADR-008), so its round is drawn where its Check is.
        var run = Around(
            CheckStep(W, null, stage: RunStage.Implementation) with { CheckVerdict = CheckVerdict.Fail },
            Pause(CL, 0, RunStage.Implementation));

        var decision = LoopRules.AfterAnswer(run, 4, DecideAnswer.Continue);

        Assert.Equal(RunStage.Implementation, decision.Change!.Stage);
    }

    [Fact]
    public void AfterAnswer_AcceptAtACheckPause_RecordsTheAnswerAndDropsOnly()
    {
        // Accept goes on without a passing Check, so no Fix or Check may follow.
        var run = Around(
            ReviewStep(W, null),
            CheckStep(W, null, stage: RunStage.Review) with { CheckVerdict = CheckVerdict.Fail },
            Pause(CL, 0, RunStage.Review));

        var decision = LoopRules.AfterAnswer(run, 5, DecideAnswer.Accept);

        Assert.Equal(CL, decision.Loop);
        Assert.Equal(LoopOutcome.Passes, decision.Outcome);
        AssertChange(decision.Change, 5, 7, RunStepKind.Approve, RunStage.Review, added: 0);
        Assert.Equal(DecideAnswer.Accept, decision.Change!.Answer);
        Assert.True(decision.Change.DropsTheLoopsWaitingSteps);
    }

    [Fact]
    public void AfterAnswer_ContinueAtALandPause_AddsAResolveOfTheNextRound()
    {
        // The Resolve carries the next round, so the fresh three count from the pause.
        var run = AfterThreeResolves(withPause: true);

        var decision = LoopRules.AfterAnswer(run, 11, DecideAnswer.Continue);

        Assert.Equal(LL, decision.Loop);
        Assert.Equal(LoopOutcome.Again, decision.Outcome);
        AssertChange(decision.Change, 11, 13, RunStepKind.Approve, RunStage.Delivery, added: 1);
        Assert.Equal(DecideAnswer.Continue, decision.Change!.Answer);
        Assert.True(decision.Change.DropsTheLoopsWaitingSteps);
        AssertStep(decision.Change.Added[0], "Resolve", RunStepKind.Edit, RunPerformer.Agent, EditAgent, EditModel, null, LL, 4);
    }

    [Fact]
    public void AfterAnswer_AcceptAtALandPause_RecordsTheAnswerAndAddsNothing()
    {
        // The recorded answer stops the next trial merge; unrecorded, Land would go round again.
        var run = AfterThreeResolves(withPause: true);

        var decision = LoopRules.AfterAnswer(run, 11, DecideAnswer.Accept);

        Assert.Equal(LL, decision.Loop);
        Assert.Equal(LoopOutcome.Passes, decision.Outcome);
        AssertChange(decision.Change, 11, 13, RunStepKind.Approve, RunStage.Delivery, added: 0);
        Assert.Equal(DecideAnswer.Accept, decision.Change!.Answer);
        Assert.True(decision.Change.DropsTheLoopsWaitingSteps);
    }

    [Fact]
    public void AfterAnswer_AcceptAtALandPause_LeavesLandPublishingWithoutTheBaseMergedIn()
    {
        // A fresh trial after Accept would conflict again and bring back the pause just answered.
        var run = AfterThreeResolves(withPause: true);

        var applied = run.Applying(LoopRules.AfterAnswer(run, 11, DecideAnswer.Accept).Change!);

        Assert.Equal(run.Steps.Count, applied.Steps.Count);
        Assert.True(LoopRules.LandPauseAccepted(applied));
        Assert.False(LoopRules.TriesBeforeLand(applied));
    }

    [Fact]
    public void AfterAnswer_AcceptAtACheckPauseWithNoCheckBefore_IsNotTaken()
    {
        // Nothing a step's answer reaches should crash the run, so a malformed run is left alone.
        var run = Around(ReviewStep(W, null), Pause(CL, 0, RunStage.Review));

        var decision = LoopRules.AfterAnswer(run, 4, DecideAnswer.Accept);

        Assert.Equal("Run {RunId} carried on from a check pause with no check before it to answer.", decision.NotTakenWarning);
        Assert.Null(decision.Change);
        Assert.Equal(LoopOutcome.Passes, decision.Outcome);
    }

    [Fact]
    public void AfterAnswer_ContinueAtACheckPauseWithNoCheckBefore_IsNotTaken()
    {
        // With no Check to copy, adding a round would throw inside the answer.
        var run = Around(ReviewStep(W, null), Pause(CL, 0, RunStage.Review));

        var decision = LoopRules.AfterAnswer(run, 4, DecideAnswer.Continue);

        Assert.Equal("Run {RunId} carried on from a check pause with no check before it to answer.", decision.NotTakenWarning);
        Assert.Null(decision.Change);
    }

    [Fact]
    public void AfterAnswer_ContinueAtAReviewPauseWithNoReviewBefore_IsNotTaken()
    {
        // With no Review to copy, adding a round would throw inside the answer.
        var run = Around(Pause(RL, 0, RunStage.Review));

        var decision = LoopRules.AfterAnswer(run, 3, DecideAnswer.Continue);

        Assert.Equal("Run {RunId} carried on from a pause with no review before it to answer.", decision.NotTakenWarning);
        Assert.Null(decision.Change);
        Assert.Equal(LoopOutcome.Passes, decision.Outcome);
    }

    [Fact]
    public void AfterAnswer_AcceptAtAReviewPauseWithNoReviewBefore_IsTaken()
    {
        // Accept copies nothing, so a run that could not go on can still be accepted.
        var run = Around(Pause(RL, 0, RunStage.Review));

        var decision = LoopRules.AfterAnswer(run, 3, DecideAnswer.Accept);

        Assert.Null(decision.NotTakenWarning);
        Assert.Equal(DecideAnswer.Accept, decision.Change!.Answer);
    }

    [Fact]
    public void AfterAnswer_Stop_HasNothingToDo()
    {
        // Stop is a cancel and never reaches a loop.
        var run = Around(ReviewStep(W, null), Pause(RL, 0, RunStage.Review));

        Assert.Same(LoopDecision.NothingToDo, LoopRules.AfterAnswer(run, 4, DecideAnswer.Stop));
    }

    [Fact]
    public void AfterAnswer_StepThatIsNotAPause_HasNothingToDo()
    {
        // A person's own approve step has no loop behind it, so its answer must not add a round.
        var run = Around(ReviewStep(W, null), Pause(W, 0, RunStage.PlanReview));

        Assert.Same(LoopDecision.NothingToDo, LoopRules.AfterAnswer(run, 4, DecideAnswer.Continue));
    }

    // Reading the answer.

    [Fact]
    public void AnswerAt_PauseWithAnAnswer_ReturnsIt()
    {
        // The recorded word wins, so a new run never falls back to the older flag.
        var pause = Pause(RL, 1, RunStage.Review, DecideAnswer.Continue) with { AcceptedOpenFindings = true };

        Assert.Equal(DecideAnswer.Continue, LoopRules.AnswerAt(pause));
        Assert.Equal(DecideAnswer.Accept, LoopRules.AnswerAt(pause with { PauseAnswer = DecideAnswer.Accept }));
    }

    [Fact]
    public void AnswerAt_OlderPauseThatWasAccepted_ReturnsAccept()
    {
        // Runs stored before PauseAnswer kept Accept only as this flag, and resume as accepted.
        var pause = Pause(RL, 1, RunStage.Review) with { State = RunStepState.Succeeded, AcceptedOpenFindings = true };

        Assert.Equal(DecideAnswer.Accept, LoopRules.AnswerAt(pause));
    }

    [Fact]
    public void AnswerAt_ReviewMarkedAccepted_ReturnsAccept()
    {
        // The flag was read off any step before PauseAnswer existed, so it still is.
        var review = ReviewStep(W, null) with { AcceptedOpenFindings = true };

        Assert.Equal(DecideAnswer.Accept, LoopRules.AnswerAt(review));
    }

    [Fact]
    public void AnswerAt_OlderAnsweredPauseWithoutTheFlag_ReturnsContinue()
    {
        // An older pause answered without the flag was continued from, not left unanswered.
        var pause = Pause(RL, 1, RunStage.Review) with { State = RunStepState.Succeeded };

        Assert.Equal(DecideAnswer.Continue, LoopRules.AnswerAt(pause));
    }

    [Fact]
    public void AnswerAt_PauseNotYetAnswered_ReturnsNull()
    {
        // A waiting pause read as answered would let the run walk past it.
        Assert.Null(LoopRules.AnswerAt(Pause(RL, 1, RunStage.Review)));
    }

    [Fact]
    public void AnswerAt_WorkflowApproveStep_ReturnsNull()
    {
        // A person's own approve step is not a loop's pause, so passing it is no Continue.
        Assert.Null(LoopRules.AnswerAt(Pause(W, 0, RunStage.PlanReview) with { State = RunStepState.Succeeded }));
    }

    [Fact]
    public void LandPauseAccepted_PauseWithAcceptRecorded_ReturnsTrue()
    {
        // This is what lets Land publish without a trial once the person has accepted.
        Assert.True(LoopRules.LandPauseAccepted(Run(Pause(LL, 2, RunStage.Delivery, DecideAnswer.Accept))));
    }

    [Fact]
    public void LandPauseAccepted_OlderAcceptedPause_ReturnsTrue()
    {
        // A run stored before PauseAnswer and accepted at Land must not try the merge on resume.
        Assert.True(LoopRules.LandPauseAccepted(
            Run(Pause(LL, 2, RunStage.Delivery) with { AcceptedOpenFindings = true })));
    }

    [Fact]
    public void LandPauseAccepted_ResolveAfterThePause_ReturnsFalse()
    {
        // Once a Resolve has run the branch has changed, and the earlier Accept no longer holds.
        Assert.False(LoopRules.LandPauseAccepted(
            Run(Pause(LL, 2, RunStage.Delivery, DecideAnswer.Accept), Resolve(3))));
    }

    [Fact]
    public void LandPauseAccepted_PauseContinuedFrom_ReturnsFalse()
    {
        // Continue asked for another round, not for landing unchecked.
        Assert.False(LoopRules.LandPauseAccepted(Run(Pause(LL, 2, RunStage.Delivery, DecideAnswer.Continue))));
    }

    [Fact]
    public void LandPauseAccepted_NoPause_ReturnsFalse()
    {
        // A run never paused at Land has accepted nothing, so it must try the merge.
        Assert.False(LoopRules.LandPauseAccepted(Run(Resolve(1))));
    }

    private static LoopDecision Ended(
        Run run,
        int position,
        bool succeeded = true,
        CheckVerdict? check = null,
        ReviewVerdict? verdict = null,
        Flag? flag = null,
        bool noProgress = false) =>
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
            });

    private static int LastCount(Run run) =>
        LoopRules.RoundsSinceLastPause(run, run.Steps.Count - 1, LL);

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

    private static void AssertPause(RunStep step, RunStepOrigin loop, int round, string reason)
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

    private static RunStep Pause(RunStepOrigin origin, int round, RunStage stage, DecideAnswer? answer = null) => new()
    {
        Name = "Decide",
        Kind = RunStepKind.Approve,
        Performer = RunPerformer.Person,
        Stage = stage,
        Origin = origin,
        Round = round,
        PauseAnswer = answer,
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
    /// The Land loop's three Resolves, each followed by its Check, with a Land pause after them
    /// when one is asked for: Review 3, Check 4, then Resolve 5, Check 6, Resolve 7, Check 8, Resolve 9,
    /// Check 10, the pause at 11 and Land.
    /// </summary>
    private static Run AfterThreeResolves(bool withPause = false)
    {
        var steps = new List<RunStep>
        {
            ReviewStep(W, null),
            CheckStep(W, null, stage: RunStage.Review),
            Resolve(1), CheckStep(LL, 1, stage: RunStage.Delivery),
            Resolve(2), CheckStep(LL, 2, stage: RunStage.Delivery),
            Resolve(3), CheckStep(LL, 3, stage: RunStage.Delivery),
        };

        if (withPause)
        {
            steps.Add(Pause(LL, 3, RunStage.Delivery));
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
