using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Runs.RunModel;

/// <summary>The Land loop's change reviewed once before Land (ADR-013 §10).</summary>
public sealed partial class LoopRulesTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AfterTrial_ExhaustiveCleanTrialAfterAResolveWithAPassingCheck_AddsTheTwoReviewersBeforeLand(bool withFix)
    {
        // One review covers both the Resolve and the Fix, not one each.
        var steps = new List<RunStep>
        {
            BlockCheck(W, null),
            BlockReview(W, null),
            Resolve(1) with { State = RunStepState.Succeeded },
            CheckStep(LL, 1, stage: RunStage.Delivery) with { State = RunStepState.Succeeded },
        };

        if (withFix)
        {
            steps.Add(LandReviewFix(1));
            steps.Add(CheckStep(LL, 1, stage: RunStage.Delivery) with { State = RunStepState.Succeeded });
        }

        var run = AtLevel(ReviewLevels.ExhaustiveName, [.. steps]);
        var land = run.Steps.Count - 1;

        // The block's bound is what the Land reviewers copy, so the round still ends with them.
        run = run.WithStep(4, step => step with { MaxFixes = 3 });

        var decision = LoopRules.AfterTrial(run, []);

        decision.Loop.ShouldBe(LL);
        decision.Kind.ShouldBe(LoopDecisionKind.LandReviewsAdded);
        decision.Outcome.ShouldBe(LoopOutcome.Again);
        AssertChange(decision.Change, land - 1, run.Steps.Count, RunStepKind.Check, RunStage.Delivery, added: 2);

        var journey = decision.Change!.Added[0];
        var second = decision.Change.Added[1];
        var applied = run.Applying(decision.Change);
        var reviews = applied.Steps.Where(step => step.Kind == RunStepKind.Review && step.Origin == LL).ToList();

        reviews.Count.ShouldBe(2);
        reviews.ShouldAllBe(step => step.Stage == RunStage.Delivery);
        reviews.ShouldAllBe(step => step.BlockPart == null);
        reviews.Select(step => step.ReviewerRole).ShouldBe([ReviewerRole.Journey, ReviewerRole.Second]);
        reviews.ShouldAllBe(step => step.Round == 1);
        reviews.ShouldAllBe(step => step.MaxFixes == 3);
        applied.Steps[^1].Kind.ShouldBe(RunStepKind.Land);

        journey.Kind.ShouldBe(RunStepKind.Review);
        journey.Origin.ShouldBe(LL);
        second.Kind.ShouldBe(RunStepKind.Review);
        second.Origin.ShouldBe(LL);
    }

    [Fact]
    public void AfterTrial_CleanTrialWithNoResolveOrFix_AddsNothing()
    {
        var run = AtLevel(ReviewLevels.ExhaustiveName, BlockCheck(W, null), BlockReview(W, null));

        var decision = LoopRules.AfterTrial(run, []);

        decision.Outcome.ShouldBe(LoopOutcome.Passes);
        decision.Change.ShouldBeNull();
    }

    [Theory]
    [InlineData(ReviewLevels.StrictName)]
    [InlineData(ReviewLevels.BalancedName)]
    [InlineData(ReviewLevels.LenientName)]
    [InlineData(ReviewLevels.MinimalName)]
    public void AfterTrial_CleanTrialAtEveryLevelButExhaustive_AddsNothing(string level)
    {
        var run = AtLevel(
            level,
            BlockCheck(W, null),
            BlockReview(W, null),
            Resolve(1) with { State = RunStepState.Succeeded },
            CheckStep(LL, 1, stage: RunStage.Delivery) with { State = RunStepState.Succeeded });

        var decision = LoopRules.AfterTrial(run, []);

        decision.Outcome.ShouldBe(LoopOutcome.Passes);
        decision.Change.ShouldBeNull();
    }

    [Fact]
    public void AfterTrial_ExhaustiveRunWithoutTheReviewBlock_AddsNothing()
    {
        var run = AtLevel(
            ReviewLevels.ExhaustiveName,
            Resolve(1) with { State = RunStepState.Succeeded },
            CheckStep(LL, 1, stage: RunStage.Delivery) with { State = RunStepState.Succeeded });

        LoopRules.AfterTrial(run, []).Change.ShouldBeNull();
    }

    [Fact]
    public void AfterTrial_BlockCheckWithoutAReview_AddsNothing()
    {
        // IsBlockRun is true for a tests-only block, but there is no review to extend and nothing
        // for the added reviewers to copy their agent from.
        var run = AtLevel(
            ReviewLevels.ExhaustiveName,
            BlockCheck(W, null),
            Resolve(1) with { State = RunStepState.Succeeded },
            CheckStep(LL, 1, stage: RunStage.Delivery) with { State = RunStepState.Succeeded });

        LoopRules.AfterTrial(run, []).Change.ShouldBeNull();
    }

    [Fact]
    public void AfterTrial_LandLoopCheckThatDidNotPass_AddsNothing()
    {
        var run = AtLevel(
            ReviewLevels.ExhaustiveName,
            BlockCheck(W, null),
            BlockReview(W, null),
            Resolve(1) with { State = RunStepState.Succeeded },
            CheckStep(LL, 1, stage: RunStage.Delivery) with { State = RunStepState.Waiting });

        LoopRules.AfterTrial(run, []).Change.ShouldBeNull();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AfterTrial_ALandReviewAlreadyRan_AddsNothing(bool afterALaterResolve)
    {
        var steps = new List<RunStep>
        {
            BlockCheck(W, null),
            BlockReview(W, null),
            Resolve(1) with { State = RunStepState.Succeeded },
            CheckStep(LL, 1, stage: RunStage.Delivery) with { State = RunStepState.Succeeded },
            LandReview(1, ReviewerRole.Journey, RunStepState.Succeeded),
            LandReview(1, ReviewerRole.Second, RunStepState.Succeeded),
        };

        if (afterALaterResolve)
        {
            steps.Add(Resolve(2) with { State = RunStepState.Succeeded });
            steps.Add(CheckStep(LL, 2, stage: RunStage.Delivery) with { State = RunStepState.Succeeded });
        }
        else
        {
            steps.Add(LandReviewFix(1));
            steps.Add(CheckStep(LL, 1, stage: RunStage.Delivery) with { State = RunStepState.Succeeded });
        }

        LoopRules.AfterTrial(AtLevel(ReviewLevels.ExhaustiveName, [.. steps]), []).Change.ShouldBeNull();
    }

    [Fact]
    public void AfterTrial_ASkippedLandReview_IsNotAddedAgain()
    {
        // A review the person skipped is gone from Steps but stays in DroppedSteps, and must not come back.
        var run = AtLevel(
            ReviewLevels.ExhaustiveName,
            BlockCheck(W, null),
            BlockReview(W, null),
            Resolve(1) with { State = RunStepState.Succeeded },
            CheckStep(LL, 1, stage: RunStage.Delivery) with { State = RunStepState.Succeeded });

        run = run with
        {
            DroppedSteps =
            [
                LandReview(1, ReviewerRole.Journey, RunStepState.Waiting) with { Id = run.NextStepId },
                LandReview(1, ReviewerRole.Second, RunStepState.Waiting) with { Id = run.NextStepId + 1 },
            ],
            NextStepId = run.NextStepId + 2,
        };

        var decision = LoopRules.AfterTrial(run, []);

        decision.Kind.ShouldBe(LoopDecisionKind.Nothing);
        decision.Outcome.ShouldBe(LoopOutcome.Passes);
        decision.Change.ShouldBeNull();
    }

    [Fact]
    public void ReviewFollows_LandLoopsFixAtExhaustiveBeforeItsReview_IsTrue()
    {
        var run = AtLevel(
            ReviewLevels.ExhaustiveName,
            BlockCheck(W, null),
            BlockReview(W, null),
            Resolve(1) with { State = RunStepState.Succeeded },
            CheckStep(LL, 1, stage: RunStage.Delivery) with { State = RunStepState.FixRequested },
            LandCheckFix(1));

        LoopRules.ReviewFollows(run, run.Steps[^2]).ShouldBeTrue();
    }

    [Fact]
    public void ReviewFollows_LandLoopsFixAtExhaustiveAfterItsReview_IsFalse()
    {
        var run = AtLevel(
            ReviewLevels.ExhaustiveName,
            BlockCheck(W, null),
            BlockReview(W, null),
            Resolve(1) with { State = RunStepState.Succeeded },
            CheckStep(LL, 1, stage: RunStage.Delivery) with { State = RunStepState.Succeeded },
            LandReview(1, ReviewerRole.Journey, RunStepState.Succeeded),
            LandReview(1, ReviewerRole.Second, RunStepState.Succeeded),
            LandReviewFix(1),
            CheckStep(LL, 1, stage: RunStage.Delivery) with { State = RunStepState.FixRequested },
            LandCheckFix(1));

        LoopRules.ReviewFollows(run, run.Steps[^2]).ShouldBeFalse();
    }

    [Fact]
    public void OwnerOf_LandLoopReviewInDelivery_IsTheLandLoop()
    {
        var review = StepBuilder.Review()
            .InStage(RunStage.Delivery)
            .InsertedBy(LL, 1)
            .Build();

        LoopRules.OwnerOf(review).ShouldBeSameAs(LoopRules.Land);
    }

    [Fact]
    public void PartnerOf_LandLoopReviewersOfOneRound_AreEachOthersPartners()
    {
        var run = Around(
            LandReview(1, ReviewerRole.Journey, RunStepState.Succeeded),
            LandReview(1, ReviewerRole.Second, RunStepState.Succeeded));

        LoopRules.PartnerOf(run, 3).ShouldBe(4);
        LoopRules.PartnerOf(run, 4).ShouldBe(3);
    }

    [Fact]
    public void PartnerOf_ABlockReviewAndALandLoopOne_FindNoPartner()
    {
        // A block Review and a Land-loop one are never a pair, even when they sit side by side.
        var run = Around(
            BlockReview(W, null),
            LandReview(1, ReviewerRole.Second, RunStepState.Succeeded));

        LoopRules.PartnerOf(run, 3).ShouldBeNull();
        LoopRules.PartnerOf(run, 4).ShouldBeNull();
    }

    [Fact]
    public void AfterStepEnded_LandReviewersBothClean_AddsNothing()
    {
        var run = Around(
            Resolve(1) with { State = RunStepState.Succeeded },
            CheckStep(LL, 1, stage: RunStage.Delivery) with { State = RunStepState.Succeeded },
            LandReview(1, ReviewerRole.Journey, RunStepState.Succeeded, ReviewVerdict.Pass),
            LandReview(1, ReviewerRole.Second, RunStepState.Succeeded));

        var decision = Ended(run, 6, verdict: ReviewVerdict.Pass);

        decision.Outcome.ShouldBe(LoopOutcome.Passes);
        decision.Change.ShouldBeNull();
    }

    [Theory]
    [InlineData(RunStepState.Waiting)]
    [InlineData(RunStepState.Running)]
    public void AfterStepEnded_LandReviewerWhosePartnerIsStillRunning_Waits(RunStepState partnerState)
    {
        // Without the wait, the reviewer's own finding would add the Fix.
        var run = AtLevel(
            ReviewLevels.ExhaustiveName,
            Resolve(1) with { State = RunStepState.Succeeded },
            CheckStep(LL, 1, stage: RunStage.Delivery) with { State = RunStepState.Succeeded },
            LandReview(1, ReviewerRole.Journey, RunStepState.Running),
            LandReview(1, ReviewerRole.Second, partnerState));

        var findings = new StepFindings
        {
            Reports = [new FindingReport { Bucket = FindingBucket.MustFix, What = "A finding." }],
        };

        var decision = Ended(run, 5, verdict: ReviewVerdict.Revise, findings: findings);

        decision.Kind.ShouldBe(LoopDecisionKind.Nothing);
        decision.Outcome.ShouldBe(LoopOutcome.Passes);
        decision.Change.ShouldBeNull();
    }

    [Fact]
    public void AfterStepEnded_AFailedLandReviewer_DecidesNothing()
    {
        // Its finding and Revise would add the Fix had it not failed.
        var run = AtLevel(
            ReviewLevels.ExhaustiveName,
            Resolve(1) with { State = RunStepState.Succeeded },
            CheckStep(LL, 1, stage: RunStage.Delivery) with { State = RunStepState.Succeeded },
            LandReview(1, ReviewerRole.Journey, RunStepState.Running),
            LandReview(1, ReviewerRole.Second, RunStepState.Succeeded, ReviewVerdict.Pass));

        var findings = new StepFindings
        {
            Reports = [new FindingReport { Bucket = FindingBucket.MustFix, What = "A finding." }],
        };

        var decision = Ended(run, 5, succeeded: false, verdict: ReviewVerdict.Revise, findings: findings);

        decision.Kind.ShouldBe(LoopDecisionKind.Nothing);
        decision.Outcome.ShouldBe(LoopOutcome.Passes);
        decision.Change.ShouldBeNull();
    }

    [Theory]
    [InlineData(FindingBucket.MustFix)]
    [InlineData(FindingBucket.Optional)]
    [InlineData(FindingBucket.Nit)]
    public void AfterStepEnded_LandReviewersWithAFindingInAnyBucket_AddsOneFixAndTheLandLoopsCheck(
        FindingBucket bucket)
    {
        var run = AtLevel(
            ReviewLevels.ExhaustiveName,
            Resolve(1) with { State = RunStepState.Succeeded },
            CheckStep(LL, 1, stage: RunStage.Delivery) with { State = RunStepState.Succeeded },
            LandReview(1, ReviewerRole.Journey, RunStepState.Succeeded, ReviewVerdict.Pass),
            LandReview(1, ReviewerRole.Second, RunStepState.Succeeded));

        var findings = new StepFindings
        {
            Reports = [new FindingReport { Bucket = bucket, What = "A finding." }],
        };

        var decision = Ended(run, 6, verdict: ReviewVerdict.Revise, findings: findings);

        decision.Loop.ShouldBe(LL);
        decision.Kind.ShouldBe(LoopDecisionKind.LandReviewFixAndCheck);
        decision.Outcome.ShouldBe(LoopOutcome.Again);
        decision.Change!.Added.Count.ShouldBe(2);

        var fix = decision.Change.Added[0];

        fix.Kind.ShouldBe(RunStepKind.Edit);
        fix.Origin.ShouldBe(LL);
        fix.ForTheLandReview.ShouldBe(true);
        fix.ForACheck.ShouldBeNull();
        LoopRules.IsResolve(fix).ShouldBeFalse();
        fix.Round.ShouldBe(1);

        decision.Change.Added[1].Kind.ShouldBe(RunStepKind.Check);
        decision.Change.Added[1].Origin.ShouldBe(LL);
        decision.Change.Added[1].Round.ShouldBe(1);
    }

    [Fact]
    public void AfterStepEnded_AFindingOnTheFirstLandReviewerAndTheSecondClean_AddsTheFix()
    {
        // The second reviewer is clean on its own; the finding its partner left is what needs the Fix.
        var run = AtLevel(
            ReviewLevels.ExhaustiveName,
            Resolve(1) with { State = RunStepState.Succeeded },
            CheckStep(LL, 1, stage: RunStage.Delivery) with { State = RunStepState.Succeeded },
            LandReview(1, ReviewerRole.Journey, RunStepState.Succeeded, ReviewVerdict.Pass) with
            {
                Findings = new StepFindings
                {
                    Reports = [new FindingReport { Bucket = FindingBucket.MustFix, What = "A finding." }],
                },
            },
            LandReview(1, ReviewerRole.Second, RunStepState.Succeeded));

        var decision = Ended(run, 6, verdict: ReviewVerdict.Pass);

        decision.Loop.ShouldBe(LL);
        decision.Kind.ShouldBe(LoopDecisionKind.LandReviewFixAndCheck);
        decision.Outcome.ShouldBe(LoopOutcome.Again);
        decision.Change!.Added.Count.ShouldBe(2);
        decision.Change.Added[0].Kind.ShouldBe(RunStepKind.Edit);
        decision.Change.Added[0].ForTheLandReview.ShouldBe(true);
        decision.Change.Added[1].Kind.ShouldBe(RunStepKind.Check);
    }

    [Fact]
    public void AfterStepEnded_LandReviewerFlags_AsksOnceTheOtherHasEnded()
    {
        var journeyFlag = new Flag { Category = "scope", Question = "Is this inside the card?" };
        var secondFlag = new Flag { Category = "conflict", Question = "Which wins?" };
        var run = Around(
            Resolve(1) with { State = RunStepState.Succeeded },
            CheckStep(LL, 1, stage: RunStage.Delivery) with { State = RunStepState.Succeeded },
            LandReview(1, ReviewerRole.Journey, RunStepState.Running, flag: journeyFlag),
            LandReview(1, ReviewerRole.Second, RunStepState.Waiting));

        // The journey reviewer's own ending decides nothing while its partner still runs.
        Ended(run, 5, verdict: ReviewVerdict.Pass).Change.ShouldBeNull();

        run = run.WithStep(5, step => step with { State = RunStepState.Succeeded, ReviewVerdict = ReviewVerdict.Pass });
        run = run.WithStep(6, step => step with { State = RunStepState.Succeeded });

        var decision = Ended(run, 6, verdict: ReviewVerdict.Pass, flag: secondFlag);

        decision.Outcome.ShouldBe(LoopOutcome.AskThePerson);
        decision.Change!.Added.ShouldHaveSingleItem().ForTheLandReview.ShouldBe(true);
        decision.ReviewerQuestions!.Count.ShouldBe(2);
        decision.ReviewerQuestions.Select(question => question.Reviewer)
            .ShouldBe([ReviewerRole.Journey, ReviewerRole.Second]);
    }

    [Fact]
    public void AfterStepEnded_LandCheckFailsAfterTheReviewsFix_StillGivesItsFix()
    {
        // The review's Fix answers the review, not a Check, so a later failing Check gets its own Fix.
        var run = AtLevel(
            ReviewLevels.ExhaustiveName,
            Resolve(1) with { State = RunStepState.Succeeded },
            CheckStep(LL, 1, stage: RunStage.Delivery) with { State = RunStepState.Succeeded },
            LandReview(1, ReviewerRole.Journey, RunStepState.Succeeded, ReviewVerdict.Pass),
            LandReview(1, ReviewerRole.Second, RunStepState.Succeeded, ReviewVerdict.Pass),
            LandReviewFix(1),
            CheckStep(LL, 1, stage: RunStage.Delivery) with { State = RunStepState.Running });

        var decision = Ended(run, 8, check: CheckVerdict.Fail);

        decision.Outcome.ShouldBe(LoopOutcome.Again);
        decision.Change!.Added.Count.ShouldBe(2);
        decision.Change.Added[0].ForACheck.ShouldBe(true);
    }

    [Fact]
    public void AfterAnswer_ContinueWithFeedbackAtALandReviewDecision_AddsAFixAndACheckAndNoReview()
    {
        var run = AtLevel(
            ReviewLevels.ExhaustiveName,
            Resolve(1) with { State = RunStepState.Succeeded },
            CheckStep(LL, 1, stage: RunStage.Delivery) with { State = RunStepState.Succeeded },
            LandReview(1, ReviewerRole.Journey, RunStepState.Succeeded),
            LandReview(1, ReviewerRole.Second, RunStepState.Succeeded),
            Decision(LL, 1, RunStage.Delivery) with { ForTheLandReview = true });

        var decision = LoopRules.AfterAnswer(run, 7, DecideAnswer.ContinueWithFeedback);

        decision.Loop.ShouldBe(LL);
        decision.Kind.ShouldBe(LoopDecisionKind.LandReviewFixAndCheckFromTheDecision);
        decision.Change!.Added.Count.ShouldBe(2);
        decision.Change.Added.ShouldAllBe(step => step.Kind != RunStepKind.Review);
        decision.Change.Added[0].ForTheLandReview.ShouldBe(true);
        decision.Change.Added[0].ForACheck.ShouldBeNull();
        decision.Change.Added[1].Kind.ShouldBe(RunStepKind.Check);
    }

    [Fact]
    public void AfterAnswer_ContinueAnywayAtALandReviewDecision_AddsNothingAndLeavesTheTrial()
    {
        var run = AtLevel(
            ReviewLevels.ExhaustiveName,
            Resolve(1) with { State = RunStepState.Succeeded },
            CheckStep(LL, 1, stage: RunStage.Delivery) with { State = RunStepState.Succeeded },
            LandReview(1, ReviewerRole.Journey, RunStepState.Succeeded),
            LandReview(1, ReviewerRole.Second, RunStepState.Succeeded),
            Decision(LL, 1, RunStage.Delivery) with { ForTheLandReview = true });

        var decision = LoopRules.AfterAnswer(run, 7, DecideAnswer.ContinueWithoutResolution);
        var applied = run.Applying(decision.Change!);

        decision.Kind.ShouldBe(LoopDecisionKind.LandReviewEnded);
        decision.Change!.Added.ShouldBeEmpty();
        decision.Change.Answer.ShouldBe(DecideAnswer.ContinueWithoutResolution);
        LoopRules.LandContinuedWithoutResolution(applied).ShouldBeFalse();
        LoopRules.TriesBeforeLand(applied).ShouldBeTrue();
    }

    [Fact]
    public void LandContinuedWithoutResolution_ALandReviewDecisionContinuedAnyway_IsFalse()
    {
        var run = Around(
            Resolve(1) with { State = RunStepState.Succeeded },
            CheckStep(LL, 1, stage: RunStage.Delivery) with { State = RunStepState.Succeeded },
            LandReview(1, ReviewerRole.Journey, RunStepState.Succeeded),
            LandReview(1, ReviewerRole.Second, RunStepState.Succeeded),
            Decision(LL, 1, RunStage.Delivery, DecideAnswer.ContinueWithoutResolution) with
            {
                ForTheLandReview = true,
            });

        LoopRules.LandContinuedWithoutResolution(run).ShouldBeFalse();
    }

    [Fact]
    public void AfterAnswer_ContinueAnywayAtAJudgesPauseBeforeALandReview_SkipsOnlyTheReview()
    {
        var run = Around(
            Resolve(1) with { State = RunStepState.Succeeded },
            CheckStep(LL, 1, stage: RunStage.Delivery) with { State = RunStepState.Succeeded },
            ConflictJudgeDecision(RunStage.Delivery),
            LandReview(1, ReviewerRole.Journey, RunStepState.Waiting),
            LandReview(1, ReviewerRole.Second, RunStepState.Waiting));

        var decision = LoopRules.AfterAnswer(run, 5, DecideAnswer.ContinueWithoutResolution);
        var applied = run.Applying(decision.Change!);

        var paused = run with
        {
            Steps = [.. run.Steps.Select((step, at) => at < 5 ? step with { State = RunStepState.Succeeded } : step)],
        };

        var sentence = LoopRules.PausesOf(paused).Single(pause => pause.Position == 5)
            .IfContinuedWithoutResolution.ShouldNotBeNull();

        sentence.ShouldContain("The Land loop's review is skipped", Case.Sensitive);
        sentence.ShouldNotContain("open findings are left", Case.Sensitive);
        decision.Change!.EndedLoop.ShouldBe(LL);
        decision.Change.ForTheLandReview.ShouldBe(true);
        decision.Change.Added.ShouldBeEmpty();
        applied.Steps.ShouldNotContain(step => step.Kind == RunStepKind.Review && step.Origin == LL);
        LoopRules.LandContinuedWithoutResolution(applied).ShouldBeFalse();
        LoopRules.TriesBeforeLand(applied).ShouldBeTrue();
        LoopRules.AfterTrial(applied, []).Change.ShouldBeNull();
    }

    [Fact]
    public void AfterAnswer_ContinueAnywayAtAJudgesPauseBeforeTheReviewsFix_KeepsTheTrial()
    {
        var run = Around(
            Resolve(1) with { State = RunStepState.Succeeded },
            CheckStep(LL, 1, stage: RunStage.Delivery) with { State = RunStepState.Succeeded },
            LandReview(1, ReviewerRole.Journey, RunStepState.Succeeded),
            LandReview(1, ReviewerRole.Second, RunStepState.Succeeded),
            ConflictJudgeDecision(RunStage.Delivery),
            LandReviewFix(1),
            CheckStep(LL, 1, stage: RunStage.Delivery) with { State = RunStepState.Succeeded });

        var decision = LoopRules.AfterAnswer(run, 7, DecideAnswer.ContinueWithoutResolution);
        var applied = run.Applying(decision.Change!);

        // The reviews have run here, so their findings are what Continue anyway leaves; the Fix and
        // its Check are what it drops.
        var paused = run with
        {
            Steps =
            [
                .. run.Steps.Select((step, at) => at switch
                {
                    < 7 => step with { State = RunStepState.Succeeded },
                    8 or 9 => step with { State = RunStepState.Waiting },
                    _ => step,
                }),
            ],
        };

        var sentence = LoopRules.PausesOf(paused).Single(pause => pause.Position == 7)
            .IfContinuedWithoutResolution.ShouldNotBeNull();

        sentence.ShouldContain("open findings are left", Case.Sensitive);
        sentence.ShouldNotContain("is skipped", Case.Sensitive);

        applied.Steps[7].ForTheLandReview.ShouldBe(true);
        LoopRules.AfterTrial(applied, []).Change.ShouldBeNull();

        decision.Change!.EndedLoop.ShouldBe(LL);
        decision.Change.ForTheLandReview.ShouldBe(true);
        decision.Change.ForACheck.ShouldBeNull();
        applied.Steps.ShouldNotContain(step =>
            step.Kind == RunStepKind.Edit && step.ForTheLandReview == true);
        applied.Steps.Skip(7).ShouldNotContain(step => step.Kind == RunStepKind.Check);
        LoopRules.LandContinuedWithoutResolution(applied).ShouldBeFalse();
        LoopRules.TriesBeforeLand(applied).ShouldBeTrue();
    }

    [Fact]
    public void PausesOf_ALandReviewDecision_SaysWhatContinueAnywayWouldEnd()
    {
        var run = Around(
            Resolve(1) with { State = RunStepState.Succeeded },
            CheckStep(LL, 1, stage: RunStage.Delivery) with { State = RunStepState.Succeeded },
            LandReview(1, ReviewerRole.Journey, RunStepState.Succeeded),
            LandReview(1, ReviewerRole.Second, RunStepState.Succeeded),
            Decision(LL, 1, RunStage.Delivery) with { ForTheLandReview = true });
        run = run with
        {
            Steps = [.. run.Steps.Select((step, at) => at < 7 ? step with { State = RunStepState.Succeeded } : step)],
        };

        var pause = LoopRules.PausesOf(run).Single(pause => pause.Position == 7);

        pause.IfContinuedWithoutResolution.ShouldNotBeNull();
        pause.IfContinuedWithoutResolution.ShouldContain("Land loop's review ends", Case.Sensitive);
    }

    [Fact]
    public void EndsARound_ALandPair_EndsAtTheSecondReviewer()
    {
        // The conflict judge runs after the pair. If the bound were not copied onto a Land Review,
        // the round would quietly end nowhere.
        var run = Around(
            LandReview(1, ReviewerRole.Journey, RunStepState.Succeeded),
            LandReview(1, ReviewerRole.Second, RunStepState.Succeeded));

        LoopRules.EndsARound(run, 3).ShouldBeFalse();
        LoopRules.EndsARound(run, 4).ShouldBeTrue();
    }

    private static RunStep LandReview(
        int round,
        ReviewerRole role,
        RunStepState state = RunStepState.Succeeded,
        ReviewVerdict? verdict = null,
        Flag? flag = null) =>
        StepBuilder.Review()
            .InStage(RunStage.Delivery)
            .ByAgent(role == ReviewerRole.Second ? "second-agent" : ReviewAgent)
            .UsingModel(role == ReviewerRole.Second ? "second-model" : ReviewModel)
            .AllowingFixes(2)
            .InsertedBy(LL, round)
            .AsReviewer(role)
            .Build() with
        {
            State = state,
            ReviewVerdict = verdict,
            Flag = flag,
        };

    private static RunStep LandReviewFix(int round) =>
        StepBuilder.Edit()
            .Named("Fix")
            .InStage(RunStage.Delivery)
            .ByAgent(EditAgent)
            .UsingModel(EditModel)
            .InsertedBy(LL, round)
            .Build() with
        {
            State = RunStepState.Succeeded,
            ForTheLandReview = true,
        };

    private static RunStep LandCheckFix(int round) =>
        StepBuilder.Edit()
            .Named("Fix")
            .InStage(RunStage.Delivery)
            .ByAgent(EditAgent)
            .UsingModel(EditModel)
            .InsertedBy(LL, round)
            .Build() with
        {
            State = RunStepState.Succeeded,
            ForACheck = true,
        };
}
