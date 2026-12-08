using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Runs.RunModel;

public sealed class FindingsLedgerTests
{
    [Fact]
    public void NextNumber_TwoReviewersInOneRound_GiveEveryFindingADifferentId()
    {
        var run = RunBuilder.WithSteps(
                StepBuilder.Review().InsertedBy(RunStepOrigin.ReviewLoop, 3),
                StepBuilder.Review().InsertedBy(RunStepOrigin.ReviewLoop, 3))
            .Build();

        var first = run.Recording(0, null, null, findings: Reported(Report(), Report()));
        var both = first.Recording(1, null, null, findings: Reported(Report()));

        var ids = both.Steps.SelectMany(step => step.Findings!.Reports)
            .Select(report => report.Id)
            .ToList();

        ids.ShouldBe(["R3-1", "R3-2", "R3-3"]);
        ids.Distinct().Count().ShouldBe(3);
    }

    [Fact]
    public void NextNumber_AfterADroppedStepHeldFindings_NeverGivesItsNumbersAgain()
    {
        var dropped = StepBuilder.Review().Build() with
        {
            Id = 9,
            Findings = Reported(Report("R3-5")),
        };
        var run = RunBuilder.Usual().Build() with { DroppedSteps = [dropped] };

        FindingsLedger.NextNumber(run).ShouldBe(6);
    }

    [Fact]
    public void Of_WorkflowReviewFinding_IsRoundZero()
    {
        var run = RunBuilder.WithSteps(StepBuilder.Review()).Build()
            .Recording(0, null, null, findings: Reported(Report()));

        run.Findings.ShouldHaveSingleItem().Id.ShouldBe("R0-1");
    }

    [Fact]
    public void Of_FixSaysFixed_LeavesTheFindingClaimedFixed()
    {
        var run = ReviewAndFix(
            Reported(Report("R1-1")),
            Answered(AnswerAt("R1-1", FindingAnswerKind.Fixed, "changed it")));

        run.Findings.Single(finding => finding.Id == "R1-1").Status.ShouldBe(FindingStatus.ClaimedFixed);
    }

    [Fact]
    public void Of_ReviewerSaysFixedAfterTheFix_ClosesIt()
    {
        var run = ReviewFixReview(
            Reported(Report("R1-1")),
            Answered(AnswerAt("R1-1", FindingAnswerKind.Fixed, "changed it")),
            Answered(AnswerAt("R1-1", FindingAnswerKind.Fixed)));

        run.Findings.Single(finding => finding.Id == "R1-1").Status.ShouldBe(FindingStatus.Fixed);
    }

    [Fact]
    public void Of_ReviewerSaysStillOpenAfterTheFix_ReopensIt()
    {
        var run = ReviewFixReview(
            Reported(Report("R1-1")),
            Answered(AnswerAt("R1-1", FindingAnswerKind.Fixed, "changed it")),
            Answered(AnswerAt("R1-1", FindingAnswerKind.StillOpen)));

        run.Findings.Single(finding => finding.Id == "R1-1").Status.ShouldBe(FindingStatus.Open);
    }

    [Fact]
    public void Of_ReviewerDrops_KeepsTheReasonItAccepted()
    {
        var run = ReviewFixReview(
            Reported(Report("R1-1")),
            Answered(AnswerAt("R1-1", FindingAnswerKind.NotFixed, "the files are tiny")),
            Answered(AnswerAt("R1-1", FindingAnswerKind.Dropped, "the files are tiny")));

        var finding = run.Findings.Single(finding => finding.Id == "R1-1");

        finding.Status.ShouldBe(FindingStatus.Dropped);
        finding.History[^1].Answer!.Because.ShouldBe("the files are tiny");
    }

    [Fact]
    public void Of_FixSaysNotFixed_KeepsItOpenWithTheReason()
    {
        var run = ReviewAndFix(
            Reported(Report("R1-1")),
            Answered(AnswerAt("R1-1", FindingAnswerKind.NotFixed, "src/Reader.cs:2 is fine")));

        var finding = run.Findings.Single(finding => finding.Id == "R1-1");

        finding.Status.ShouldBe(FindingStatus.Open);
        finding.History[^1].Answer!.Answer.ShouldBe(FindingAnswerKind.NotFixed);
        finding.History[^1].Answer!.Because.ShouldBe("src/Reader.cs:2 is fine");
    }

    [Fact]
    public void Of_ReviewRaisesAgainByItsId_ReopensWithTheNewBucket()
    {
        var run = ReviewFixReview(
            Reported(Report("R1-2", FindingBucket.Optional)),
            Answered(),
            Reported(Report("R1-2", FindingBucket.MustFix, again: true)));

        var finding = run.Findings.Single();

        finding.Id.ShouldBe("R1-2");
        finding.Bucket.ShouldBe(FindingBucket.MustFix);
        finding.Status.ShouldBe(FindingStatus.Open);
    }

    [Fact]
    public void Of_FixMarksADuplicate_MergesItIntoTheOther()
    {
        var run = ReviewAndFix(
            Reported(Report("R1-1"), Report("R1-2")),
            Answered(AnswerAt("R1-2", FindingAnswerKind.Duplicate, duplicateOf: "R1-1")));

        run.Findings.Single(finding => finding.Id == "R1-2").Status.ShouldBe(FindingStatus.Duplicate);
        run.Findings.Single(finding => finding.Id == "R1-1").Status.ShouldBe(FindingStatus.Open);
    }

    [Fact]
    public void Of_CheckFailure_IsAMustFixNamedByItsFailure()
    {
        var run = RunBuilder.WithSteps(StepBuilder.Check()).Build()
            .WithStep(0, step => step with
            {
                CheckVerdict = CheckVerdict.Fail,
                Findings = Reported(Report("C1-2", failure: "ReaderTests.Buffers")),
            });

        var finding = run.Findings.ShouldHaveSingleItem();

        finding.Bucket.ShouldBe(FindingBucket.MustFix);
        finding.Failure.ShouldBe("ReaderTests.Buffers");
    }

    [Fact]
    public void Of_NextCheckDoesNotReportAFailure_ClosesIt()
    {
        var run = TwoChecks(
            Reported(Report("C1-2", failure: "ReaderTests.Buffers")),
            new StepFindings());

        run.Findings.Single(finding => finding.Id == "C1-2").Status.ShouldBe(FindingStatus.Fixed);
    }

    [Fact]
    public void Of_NextCheckReportsAFailureAgain_ReopensItUnderItsFirstId()
    {
        // The middle Check does not report it, so it is closed before the last one reopens it.
        var run = RunBuilder.WithSteps(StepBuilder.Check(), StepBuilder.Check(), StepBuilder.Check()).Build();
        run = run.WithStep(0, step => step with
            {
                CheckVerdict = CheckVerdict.Fail,
                Findings = Reported(Report("C1-2", failure: "ReaderTests.Buffers")),
            })
            .WithStep(1, step => step with { CheckVerdict = CheckVerdict.Pass, Findings = new StepFindings() });

        run.Findings.Single().Status.ShouldBe(FindingStatus.Fixed);

        run = run.WithStep(2, step => step with
        {
            CheckVerdict = CheckVerdict.Fail,
            Findings = Reported(Report(failure: "  ReaderTests.Buffers  ")),
        });

        var finding = run.Findings.ShouldHaveSingleItem();

        finding.Id.ShouldBe("C1-2");
        finding.Status.ShouldBe(FindingStatus.Open);
    }

    [Fact]
    public void Of_FixClaimedACheckFailureFixed_StaysClaimedFixedUntilACheckReportsItAgain()
    {
        var run = RunBuilder.WithSteps(StepBuilder.Check(), StepBuilder.Edit(), StepBuilder.Check()).Build();
        run = run.WithStep(0, step => step with
        {
            CheckVerdict = CheckVerdict.Fail,
            Findings = Reported(Report("C1-1", failure: "ReaderTests.Buffers")),
        });
        run = run.WithStep(1, step => step with
        {
            Findings = Answered(AnswerAt("C1-1", FindingAnswerKind.Fixed, "changed it")),
        });

        run.Findings.Single().Status.ShouldBe(FindingStatus.ClaimedFixed);

        run = run.WithStep(2, step => step with
        {
            CheckVerdict = CheckVerdict.Fail,
            Findings = Reported(Report(failure: "ReaderTests.Buffers")),
        });

        run.Findings.Single().Status.ShouldBe(FindingStatus.Open);
    }

    [Fact]
    public void Of_BlockedCheck_ClosesNothing()
    {
        var run = RunBuilder.WithSteps(StepBuilder.Check(), StepBuilder.Check()).Build();
        run = run.WithStep(0, step => step with
        {
            CheckVerdict = CheckVerdict.Fail,
            Findings = Reported(Report("C1-1", failure: "ReaderTests.Buffers")),
        });
        run = run.WithStep(1, step => step with
        {
            CheckVerdict = CheckVerdict.Blocked,
            Findings = new StepFindings(),
        });

        run.Findings.Single().Status.ShouldBe(FindingStatus.Open);
    }

    [Fact]
    public void Of_ContinueWithoutResolution_LeavesWhatWasOpenInThatLoop()
    {
        var run = RunBuilder.WithSteps(
                StepBuilder.Review().InStage(RunStage.Review),
                StepBuilder.Decide(RunStepOrigin.ReviewLoop))
            .Build();
        run = run.WithStep(0, step => step with { Findings = Reported(Report("R0-1")) });
        run = run.WithStep(1, step => step with { Decision = DecideAnswer.ContinueWithoutResolution });

        run.Findings.Single().Status.ShouldBe(FindingStatus.Left);
    }

    [Fact]
    public void Of_ContinueWithoutResolutionAtALandCheckDecision_LeavesTheChecksFailures()
    {
        // The Land loop owns the Check after a Resolve, so its decision leaves that Check's failures.
        var run = RunBuilder.WithSteps(
                StepBuilder.Check().InsertedBy(RunStepOrigin.LandLoop, 1),
                StepBuilder.Decide(RunStepOrigin.LandLoop))
            .Build();
        run = run.WithStep(0, step => step with
        {
            CheckVerdict = CheckVerdict.Fail,
            Findings = Reported(Report("C1-1", failure: "ReaderTests.Buffers")),
        });
        run = run.WithStep(1, step => step with
        {
            ForACheck = true,
            Decision = DecideAnswer.ContinueWithoutResolution,
        });

        run.Findings.Single().Status.ShouldBe(FindingStatus.Left);
    }

    [Fact]
    public void Of_ContinueWithoutResolutionAtATestsDecision_LeavesTheChecksFailuresAndKeepsTheReviewsOpen()
    {
        // The block ends one part, not both, so the reviewers' open findings still stand.
        var run = BlockWithOpenCheckFailureAndReviewFinding(RunStepBlockPart.Tests);

        run.Findings.Select(finding => (finding.Id, finding.Status)).ShouldBe(
            [("C0-1", FindingStatus.Left), ("R0-2", FindingStatus.Open)]);
    }

    [Fact]
    public void Of_ContinueWithoutResolutionAtAReviewsDecision_LeavesTheReviewsFindingsAndKeepsTheChecksOpen()
    {
        var run = BlockWithOpenCheckFailureAndReviewFinding(RunStepBlockPart.Reviews);

        run.Findings.Select(finding => (finding.Id, finding.Status)).ShouldBe(
            [("C0-1", FindingStatus.Open), ("R0-2", FindingStatus.Left)]);
    }

    [Fact]
    public void Of_ContinueWithoutResolutionAtADecisionThatEndedNoPart_LeavesNothing()
    {
        // A judge's decision before a step the workflow placed ends no part, so no finding is left.
        var run = BlockWithOpenCheckFailureAndReviewFinding(null);

        run.Findings.Select(finding => finding.Status).ShouldBe([FindingStatus.Open, FindingStatus.Open]);
    }

    [Fact]
    public void Of_ReviewLoopEndedWithNoPartInABlockRun_LeavesNothing()
    {
        // In a block run the review loop's findings are left by part, so a decision that ended the
        // loop but carries no part leaves none, rather than every finding the loop owns.
        var run = BlockWithOpenCheckFailureAndReviewFinding(null)
            .WithStep(2, step => step with { EndedLoop = RunStepOrigin.ReviewLoop });

        run.Findings.Select(finding => finding.Status).ShouldBe([FindingStatus.Open, FindingStatus.Open]);
    }

    [Fact]
    public void Of_ReviewEndedAtTheNitCutoff_LeavesTheOpenNitsWithTheReason()
    {
        // The cutoff is a pass, so the Nits it leaves are answered NOT_FIXED with the cutoff's
        // reason, which the pull request lists. A Must fix stays open.
        var run = RunBuilder.WithSteps(
                StepBuilder.Review().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Reviews))
            .AtLevel(ReviewLevels.ExhaustiveName)
            .Build()
            .WithStep(0, step => step with
            {
                EndedAtNitCutoff = true,
                Findings = Reported(
                    Report("R1-1", FindingBucket.Nit),
                    Report("R1-2", FindingBucket.MustFix)),
            });

        var findings = FindingsLedger.Of(run);
        var nit = findings.Single(finding => finding.Id == "R1-1");

        nit.Status.ShouldBe(FindingStatus.Left);
        nit.History.Last().Answer!.Answer.ShouldBe(FindingAnswerKind.NotFixed);
        nit.History.Last().Answer!.Because.ShouldBe(FindingsLedger.NitCutoffReason);
        findings.Single(finding => finding.Id == "R1-2").Status.ShouldBe(FindingStatus.Open);
    }

    [Fact]
    public void Of_ReviewEndedAtTheNitCutoff_LeavesAClaimedFixedNitWithTheReason()
    {
        // The cutoff leaves a Nit a Fix claimed fixed too: only the reviewer's word closes it, so
        // without the cutoff it would still be open, and the pull request lists it.
        var run = RunBuilder.WithSteps(
                StepBuilder.Review().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Reviews)
                    .InsertedBy(RunStepOrigin.ReviewLoop, 1),
                StepBuilder.Edit().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Reviews)
                    .InsertedBy(RunStepOrigin.ReviewLoop, 1),
                StepBuilder.Review().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Reviews)
                    .InsertedBy(RunStepOrigin.ReviewLoop, 2))
            .AtLevel(ReviewLevels.ExhaustiveName)
            .Build()
            .WithStep(0, step => step with { Findings = Reported(Report("R1-1", FindingBucket.Nit)) })
            .WithStep(1, step => step with
            {
                Findings = Answered(AnswerAt("R1-1", FindingAnswerKind.Fixed, "renamed it")),
            });

        FindingsLedger.Of(run).Single(finding => finding.Id == "R1-1").Status
            .ShouldBe(FindingStatus.ClaimedFixed);

        var nit = FindingsLedger.Of(run.WithStep(2, step => step with { EndedAtNitCutoff = true }))
            .Single(finding => finding.Id == "R1-1");

        nit.Status.ShouldBe(FindingStatus.Left);
        nit.History.Last().Answer!.Because.ShouldBe(FindingsLedger.NitCutoffReason);
    }

    [Fact]
    public void RequiredOpen_AtEachRoundEnd_CountsWhatTheLevelRequires()
    {
        var run = RunBuilder.WithSteps(
                StepBuilder.Check().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Tests),
                StepBuilder.Review().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Reviews)
                    .InsertedBy(RunStepOrigin.ReviewLoop, 1))
            .AtLevel(ReviewLevels.BalancedName)
            .Build()
            .WithStep(0, step => step with
            {
                CheckVerdict = CheckVerdict.Fail,
                Findings = Reported(Report("C1-1")),
            })
            .WithStep(1, step => step with { Findings = Reported(Report("R1-2", FindingBucket.Optional)) });

        var (open, low) = FindingsLedger.RequiredOpen(run);

        open.ShouldBe(2);
        low.ShouldBe(1);
    }

    [Fact]
    public void RequiredOpen_ContinueWithFeedbackAtABlockDecision_StartsTheLowAgain()
    {
        // The low is the lowest count since the last time the person sent the block round, not
        // since the run began, so a count of two after the answer makes the low two.
        var run = RunBuilder.WithSteps(
                StepBuilder.Check().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Tests),
                StepBuilder.Decide(RunStepOrigin.ReviewLoop)
                    .InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Reviews),
                StepBuilder.Review().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Reviews)
                    .InsertedBy(RunStepOrigin.ReviewLoop, 1))
            .Build()
            .WithStep(0, step => step with
            {
                CheckVerdict = CheckVerdict.Fail,
                Findings = Reported(Report("C1-1")),
            })
            .WithStep(1, step => step with { Decision = DecideAnswer.ContinueWithFeedback })
            .WithStep(2, step => step with { Findings = Reported(Report("R1-2")) });

        var (open, low) = FindingsLedger.RequiredOpen(run);

        open.ShouldBe(2);
        low.ShouldBe(2);
    }

    [Fact]
    public void RequiredOpen_HeldFilesPause_DoesNotStartTheLowAgain()
    {
        // A held-files pause carries no part and sends the block nowhere, so the low before it stands.
        var run = RunBuilder.WithSteps(
                StepBuilder.Check().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Tests),
                StepBuilder.Decide(RunStepOrigin.LockedFiles).InStage(RunStage.Review),
                StepBuilder.Review().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Reviews)
                    .InsertedBy(RunStepOrigin.ReviewLoop, 1))
            .Build()
            .WithStep(0, step => step with
            {
                CheckVerdict = CheckVerdict.Fail,
                Findings = Reported(Report("C1-1")),
            })
            .WithStep(1, step => step with { Decision = DecideAnswer.ContinueWithFeedback })
            .WithStep(2, step => step with { Findings = Reported(Report("R1-2")) });

        var (open, low) = FindingsLedger.RequiredOpen(run);

        open.ShouldBe(2);
        low.ShouldBe(1);
    }

    [Fact]
    public void RequiredOpen_AFixClaimedFixed_CountsTheFindingAsStillOpen()
    {
        // A Fix's own claim is not the reviewer's word: until a Review accepts it the finding counts
        // as open, or the limit would stop on a clean-looking count.
        var run = ReviewAndFix(
            Reported(Report("R1-1")),
            Answered(AnswerAt("R1-1", FindingAnswerKind.Fixed, "changed it")));

        FindingsLedger.Of(run).Single(finding => finding.Id == "R1-1").Status.ShouldBe(FindingStatus.ClaimedFixed);

        var (open, _) = FindingsLedger.RequiredOpen(run);

        open.ShouldBe(1);
    }

    [Fact]
    public void RequiredOpen_ContinueWithFeedbackAskedAgain_DoesNotStartTheLowAgain()
    {
        // A pause asked again carries the first pause's concern, so its Continue with feedback starts
        // nothing: the low before it stands.
        var run = RunBuilder.WithSteps(
                StepBuilder.Check().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Tests),
                StepBuilder.Decide(RunStepOrigin.ReviewLoop)
                    .InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Reviews),
                StepBuilder.Review().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Reviews)
                    .InsertedBy(RunStepOrigin.ReviewLoop, 1))
            .Build()
            .WithStep(0, step => step with
            {
                CheckVerdict = CheckVerdict.Fail,
                Findings = Reported(Report("C1-1")),
            })
            .WithStep(1, step => step with
            {
                Decision = DecideAnswer.ContinueWithFeedback,
                Concerns =
                [
                    new PauseConcern
                    {
                        Id = "1.1",
                        Kind = PauseConcernKind.LoopReason,
                        Sentence = "The tests keep failing.",
                    },
                ],
            })
            .WithStep(2, step => step with { Findings = Reported(Report("R1-2")) });

        var (open, low) = FindingsLedger.RequiredOpen(run);

        open.ShouldBe(2);
        low.ShouldBe(1);
    }

    [Fact]
    public void Of_StepStoredBeforeFindings_AddsNothing()
    {
        RunBuilder.Usual().Build().Findings.ShouldBeEmpty();
    }

    [Fact]
    public void ForStep_Review_OwnsOnlyFindingsAReviewRaised()
    {
        var run = RunBuilder.WithSteps(
                StepBuilder.Review().InStage(RunStage.Review),
                StepBuilder.Check(),
                StepBuilder.Review().InsertedBy(RunStepOrigin.ReviewLoop, 1))
            .Build();
        run = run.WithStep(0, step => step with { Findings = Reported(Report("R0-1")) });
        run = run.WithStep(1, step => step with
        {
            CheckVerdict = CheckVerdict.Fail,
            Findings = Reported(Report("C1-1", failure: "ReaderTests.Buffers")),
        });

        var handed = FindingsLedger.ForStep(run, 2);

        handed.ToAnswer.Select(finding => finding.Id).ShouldBe(["R0-1"]);
    }

    [Fact]
    public void ForStep_Fix_MustAnswerTheOpenMustFixFindings()
    {
        var run = ReviewAndFix(
            Reported(Report("R1-1"), Report("R1-2", FindingBucket.Optional)),
            new StepFindings());

        var handed = FindingsLedger.ForStep(run, 1);

        handed.MustAnswer.Select(finding => finding.Id).ShouldBe(["R1-1"]);
        handed.ToAnswer.Select(finding => finding.Id).ShouldBe(["R1-1", "R1-2"]);
    }

    [Fact]
    public void ForStep_FixAtBalanced_MustAnswerTheOpenOptionalFindingsToo()
    {
        var run = ReviewAndFix(
            Reported(Report("R1-1"), Report("R1-2", FindingBucket.Optional)),
            new StepFindings(),
            ReviewLevels.BalancedName);

        var handed = FindingsLedger.ForStep(run, 1);

        handed.MustAnswer.Select(finding => finding.Id).ShouldBe(["R1-1", "R1-2"]);
    }

    [Fact]
    public void Of_BalancedFixLeavingOptionalUnanswered_ReadsAsMissed()
    {
        var run = ReviewAndFix(
            Reported(Report("R1-2", FindingBucket.Optional)),
            new StepFindings(),
            ReviewLevels.BalancedName);

        var finding = run.Findings.Single();

        finding.Status.ShouldBe(FindingStatus.Open);
        finding.History.ShouldHaveSingleItem().Missed.ShouldBeTrue();
    }

    [Fact]
    public void Of_MinimalFixLeavingOptionalUnanswered_DoesNotReadAsMissed()
    {
        var run = ReviewAndFix(
            Reported(Report("R1-2", FindingBucket.Optional)),
            new StepFindings(),
            ReviewLevels.MinimalName);

        var finding = run.Findings.Single();

        finding.Status.ShouldBe(FindingStatus.Open);
        finding.History.ShouldBeEmpty();
    }

    [Fact]
    public void Of_ReviewerLeavesItsFindingUnanswered_KeepsItOpen()
    {
        var run = ReviewFixReview(
            Reported(Report("R1-1")),
            Answered(),
            new StepFindings());

        var finding = run.Findings.Single();

        finding.Status.ShouldBe(FindingStatus.Open);
        finding.History[^1].Answer!.Answer.ShouldBe(FindingAnswerKind.StillOpen);
        finding.History[^1].Missed.ShouldBeTrue();
    }

    [Fact]
    public void Of_FixLeavesAFindingUnanswered_ReadsAsNotFixedWithNoReason()
    {
        var run = ReviewAndFix(Reported(Report("R1-1")), new StepFindings());

        var finding = run.Findings.Single();

        finding.Status.ShouldBe(FindingStatus.Open);
        finding.History[^1].Answer!.Answer.ShouldBe(FindingAnswerKind.NotFixed);
        finding.History[^1].Answer!.Because.ShouldBeNull();
        finding.History[^1].Missed.ShouldBeTrue();
    }

    [Fact]
    public void Of_StepPressedTheAnswer_IsNotMissed()
    {
        var run = ReviewAndFix(
            Reported(Report("R1-1")),
            Answered(AnswerAt("R1-1", FindingAnswerKind.NotFixed, "src/Reader.cs:2 is fine")));

        run.Findings.Single().History.ShouldHaveSingleItem().Missed.ShouldBeFalse();
    }

    [Fact]
    public void ForStep_FixAfterACheck_IsHandedOnlyTheChecksFailures()
    {
        var run = ReviewCheckAndFix(
            Reported(Report("R0-1")),
            Reported(Report("C1-2", failure: "ReaderTests.Buffers")),
            new StepFindings());

        var handed = FindingsLedger.ForStep(run, 2);

        handed.Open.Select(finding => finding.Id).ShouldBe(["C1-2"]);
        handed.ToAnswer.Select(finding => finding.Id).ShouldBe(["C1-2"]);
        handed.MustAnswer.Select(finding => finding.Id).ShouldBe(["C1-2"]);
        handed.Known.Select(finding => finding.Id).ShouldBe(["C1-2"]);
    }

    [Fact]
    public void Of_FixAfterACheckAnsweringOnlyItsFailures_DoesNotMissTheOpenReviewFinding()
    {
        var run = ReviewCheckAndFix(
            Reported(Report("R0-1")),
            Reported(Report("C1-2", failure: "ReaderTests.Buffers")),
            Answered(AnswerAt("C1-2", FindingAnswerKind.Fixed, "the buffer is flushed")));

        var review = run.Findings.Single(finding => finding.Id == "R0-1");

        review.Status.ShouldBe(FindingStatus.Open);
        review.History.ShouldBeEmpty();
    }

    [Fact]
    public void Of_FixAfterACheckLeavingAFailureUnanswered_ReadsAsMissed()
    {
        var run = ReviewCheckAndFix(
            Reported(Report("R0-1")),
            Reported(Report("C1-2", failure: "ReaderTests.Buffers")),
            new StepFindings());

        var failure = run.Findings.Single(finding => finding.Id == "C1-2");

        failure.Status.ShouldBe(FindingStatus.Open);
        failure.History[^1].Answer!.Answer.ShouldBe(FindingAnswerKind.NotFixed);
        failure.History[^1].Missed.ShouldBeTrue();
    }

    [Fact]
    public void Of_NextCheckPassesAfterTheUnnamedFailure_ClosesIt()
    {
        // The unnamed failure is stored as a press like any other, so the ledger needs nothing of
        // its own for it: the next Check not reporting it closes it (#420).
        var run = TwoChecks(Reported(Report("C0-1", failure: "unnamed failure")), new StepFindings());

        run.Findings.ShouldHaveSingleItem().Status.ShouldBe(FindingStatus.Fixed);
    }

    [Fact]
    public void ForStep_ResolveAfterAReview_IsNotAFix()
    {
        var run = RunBuilder.WithSteps(
                StepBuilder.Review().InStage(RunStage.Review).InsertedBy(RunStepOrigin.ReviewLoop, 1),
                StepBuilder.Edit().InsertedBy(RunStepOrigin.LandLoop, 1))
            .Build();
        run = run.WithStep(0, step => step with { Findings = Reported(Report("R1-1")) });

        var handed = FindingsLedger.ForStep(run, 1);

        handed.ToAnswer.ShouldBeEmpty();
        handed.MustAnswer.ShouldBeEmpty();
    }

    [Fact]
    public void ForStep_LandLoopFixAfterTheReviewers_MustAnswerEveryOpenBucketTheLevelFixes()
    {
        var run = RunBuilder.WithSteps(
                StepBuilder.Review().InStage(RunStage.Delivery).InsertedBy(RunStepOrigin.LandLoop, 1),
                StepBuilder.Review().InStage(RunStage.Delivery)
                    .InsertedBy(RunStepOrigin.LandLoop, 1).AsReviewer(ReviewerRole.Second),
                StepBuilder.Edit().Named("Fix").InStage(RunStage.Delivery)
                    .InsertedBy(RunStepOrigin.LandLoop, 1))
            .AtLevel(ReviewLevels.ExhaustiveName)
            .Build();
        run = run
            .WithStep(0, step => step with
            {
                State = RunStepState.Succeeded,
                Findings = Reported(
                    Report("R1-1", FindingBucket.MustFix),
                    Report("R1-2", FindingBucket.Optional),
                    Report("R1-3", FindingBucket.Nit)),
            })
            .WithStep(1, step => step with { State = RunStepState.Succeeded })
            .WithStep(2, step => step with { ForTheLandReview = true });

        var handed = FindingsLedger.ForStep(run, 2);

        handed.MustAnswer.Select(finding => finding.Id).ShouldBe(["R1-1", "R1-2", "R1-3"]);
    }

    [Fact]
    public void ForStep_LandFixAfterACheck_IsHandedTheChecksFailures()
    {
        // A Land-loop Fix answers a Check, so it must not be read as a Resolve and miss the failures.
        var run = RunBuilder.WithSteps(
                StepBuilder.Check(),
                StepBuilder.Edit().Named("Fix").InsertedBy(RunStepOrigin.LandLoop, 1))
            .Build();
        run = run
            .WithStep(0, step => step with
            {
                CheckVerdict = CheckVerdict.Fail,
                Findings = Reported(Report("C1-1", failure: "ReaderTests.Buffers")),
            })
            .WithStep(1, step => step with { ForACheck = true });

        var handed = FindingsLedger.ForStep(run, 1);

        handed.Open.Select(finding => finding.Id).ShouldBe(["C1-1"]);
        handed.ToAnswer.Select(finding => finding.Id).ShouldBe(["C1-1"]);
    }

    [Fact]
    public void ForStep_SecondReviewer_FindsOnlyTheSecondReviewersOpenFindings()
    {
        var run = TwoReviewersWithAFindingEach();

        var handed = FindingsLedger.ForStep(run, 2);

        handed.Open.Select(finding => finding.Id).ShouldBe(["R1-1", "R1-2"]);
        handed.ToAnswer.Select(finding => finding.Id).ShouldBe(["R1-2"]);
    }

    [Fact]
    public void ForStep_JourneyReviewer_FindsOnlyTheJourneyReviewersOpenFindings()
    {
        var run = TwoReviewersWithAFindingEach();

        var handed = FindingsLedger.ForStep(run, 3);

        handed.ToAnswer.Select(finding => finding.Id).ShouldBe(["R1-1"]);
    }

    [Fact]
    public void Of_SecondReviewerDropsAJourneyFinding_LeavesItOpen()
    {
        var run = RunBuilder.WithSteps(
                StepBuilder.Review().InStage(RunStage.Review).InsertedBy(RunStepOrigin.ReviewLoop, 1),
                StepBuilder.Review().InStage(RunStage.Review).InsertedBy(RunStepOrigin.ReviewLoop, 1)
                    .AsReviewer(ReviewerRole.Second))
            .Build()
            .WithStep(0, step => step with { Findings = Reported(Report("R1-1")) })
            .WithStep(1, step => step with
            {
                Findings = Answered(AnswerAt("R1-1", FindingAnswerKind.Dropped, "not mine")),
            });

        run.Findings.Single(finding => finding.Id == "R1-1").Status.ShouldBe(FindingStatus.Open);
    }

    [Fact]
    public void Of_SecondReviewerLeavesAJourneyFindingUnanswered_DoesNotMarkItMissed()
    {
        var run = RunBuilder.WithSteps(
                StepBuilder.Review().InStage(RunStage.Review).InsertedBy(RunStepOrigin.ReviewLoop, 1),
                StepBuilder.Review().InStage(RunStage.Review).InsertedBy(RunStepOrigin.ReviewLoop, 1)
                    .AsReviewer(ReviewerRole.Second))
            .Build()
            .WithStep(0, step => step with { Findings = Reported(Report("R1-1")) })
            .WithStep(1, step => step with { Findings = new StepFindings() });

        var finding = run.Findings.Single(finding => finding.Id == "R1-1");

        finding.Status.ShouldBe(FindingStatus.Open);
        finding.History.ShouldNotContain(entry => entry.Step == run.Steps[1].Id && entry.Missed);
    }

    [Fact]
    public void Of_LandReviewerLeavesABlockFindingUnanswered_DoesNotMarkItMissed()
    {
        // A Land reviewer answers only the Land loop's findings, so the block's are not its to miss.
        var run = RunBuilder.WithSteps(
                StepBuilder.Review().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Reviews)
                    .InsertedBy(RunStepOrigin.ReviewLoop, 1),
                StepBuilder.Review().InStage(RunStage.Delivery).InsertedBy(RunStepOrigin.LandLoop, 1))
            .AtLevel(ReviewLevels.ExhaustiveName)
            .Build()
            .WithStep(0, step => step with { Findings = Reported(Report("R1-1")) })
            .WithStep(1, step => step with { Findings = new StepFindings() });

        var finding = run.Findings.Single(finding => finding.Id == "R1-1");

        finding.Status.ShouldBe(FindingStatus.Open);
        finding.History.ShouldNotContain(entry => entry.Step == run.Steps[1].Id && entry.Missed);
    }

    [Fact]
    public void Of_LandFixLeavesABlockFindingUnanswered_DoesNotMarkItMissed()
    {
        // The Fix answers the Land reviewers' findings, not anything the block's reviewers raised.
        var run = RunBuilder.WithSteps(
                StepBuilder.Review().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Reviews)
                    .InsertedBy(RunStepOrigin.ReviewLoop, 1),
                StepBuilder.Review().InStage(RunStage.Delivery).InsertedBy(RunStepOrigin.LandLoop, 1),
                StepBuilder.Review().InStage(RunStage.Delivery).InsertedBy(RunStepOrigin.LandLoop, 1)
                    .AsReviewer(ReviewerRole.Second),
                StepBuilder.Edit().Named("Fix").InStage(RunStage.Delivery)
                    .InsertedBy(RunStepOrigin.LandLoop, 1))
            .AtLevel(ReviewLevels.ExhaustiveName)
            .Build()
            .WithStep(0, step => step with { Findings = Reported(Report("R1-1")) })
            .WithStep(3, step => step with { ForTheLandReview = true, Findings = new StepFindings() });

        var finding = run.Findings.Single(finding => finding.Id == "R1-1");

        finding.Status.ShouldBe(FindingStatus.Open);
        finding.History.ShouldNotContain(entry => entry.Step == run.Steps[3].Id && entry.Missed);
    }

    [Fact]
    public void ForStep_SecondReviewer_LeavesOutItsPartnersReportsAndAnswers()
    {
        var run = SecondReviewerAfterItsPartner();

        var handed = FindingsLedger.ForStep(run, 3);

        // R2-2 is what the partner raised in the same round, and the partner's FIXED on R1-1 is not
        // counted: the Fix's claim is all the second reviewer is to check against the code.
        handed.Known.Select(finding => finding.Id).ShouldBe(["R1-1"]);
        handed.Known.Single().Status.ShouldBe(FindingStatus.ClaimedFixed);
        handed.Open.Select(finding => finding.Id).ShouldBe(["R1-1"]);
    }

    [Fact]
    public void ForStep_SecondReviewer_KeepsAnEarlierRoundsFindingWithTheFixsAnswer()
    {
        var run = SecondReviewerAfterItsPartner();

        var history = FindingsLedger.ForStep(run, 3).Known.Single().History;

        var answer = history.ShouldHaveSingleItem();

        answer.Step.ShouldBe(run.Steps[1].Id);
        answer.Answer!.Answer.ShouldBe(FindingAnswerKind.Fixed);
        answer.Answer.Because.ShouldBe("buffered");
    }

    [Fact]
    public void ForStep_SecondReviewerWithNoPartnerBeforeIt_SeesEveryEarlierStep()
    {
        // A Fix between the two reviews makes them partners of no one (a new round), so nothing is cut.
        var run = RunBuilder.WithSteps(
                StepBuilder.Review().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Reviews),
                StepBuilder.Edit().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Reviews)
                    .InsertedBy(RunStepOrigin.ReviewLoop, 1),
                StepBuilder.Review().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Reviews)
                    .InsertedBy(RunStepOrigin.ReviewLoop, 1).AsReviewer(ReviewerRole.Second))
            .Build()
            .WithStep(0, step => step with { Findings = Reported(Report("R1-1")) })
            .WithStep(1, step => step with { Findings = Answered(AnswerAt("R1-1", FindingAnswerKind.Fixed, "buffered")) });

        FindingsLedger.ForStep(run, 2).Known.Select(finding => finding.Id).ShouldBe(["R1-1"]);
    }

    [Fact]
    public void After_JourneyReviewOfARoundWithTwoReviewers_LeavesOutTheSecondReviewersPresses()
    {
        // The journey reviewer's cleanness is read where its own review left the ledger, before the
        // second reviewer's presses.
        var run = SecondReviewerAfterItsPartner()
            .WithStep(3, step => step with { Findings = Reported(Report("R2-3")) });

        FindingsLedger.After(run, 2).Select(finding => finding.Id).ShouldBe(["R1-1", "R2-2"]);
        FindingsLedger.After(run, 3).Select(finding => finding.Id).ShouldBe(["R1-1", "R2-2", "R2-3"]);
    }

    [Fact]
    public void After_APosition_AppliesTheStepsUpToAndIncludingIt()
    {
        var run = ReviewFixReview(
            Reported(Report("R1-1")),
            Answered(AnswerAt("R1-1", FindingAnswerKind.Fixed, "changed it")),
            Answered(AnswerAt("R1-1", FindingAnswerKind.Fixed)));

        FindingsLedger.After(run, 0).Single().Status.ShouldBe(FindingStatus.Open);
        FindingsLedger.After(run, 1).Single().Status.ShouldBe(FindingStatus.ClaimedFixed);
        FindingsLedger.After(run, 2).Single().Status.ShouldBe(FindingStatus.Fixed);
    }

    [Fact]
    public void After_SecondReviewersPosition_KeepsWhatItsPartnerRaisedAndAnswered()
    {
        // Unlike what a second reviewer is handed, nothing is left out.
        var run = SecondReviewerAfterItsPartner();

        FindingsLedger.After(run, 3).Select(finding => finding.Id).ShouldBe(["R1-1", "R2-2"]);
        FindingsLedger.After(run, 3).Single(finding => finding.Id == "R1-1").Status.ShouldBe(FindingStatus.Fixed);
    }

    [Fact]
    public void After_JourneyDropsASecondReviewersFinding_LeavesItOpen()
    {
        // The objection stands until the reviewer that raised it accepts the reason, so the journey
        // reviewer's drop leaves the finding open and the round is not clean.
        var run = RunBuilder.WithSteps(
                StepBuilder.Review().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Reviews),
                StepBuilder.Review().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Reviews)
                    .InsertedBy(RunStepOrigin.ReviewLoop, 0).AsReviewer(ReviewerRole.Second),
                StepBuilder.Edit().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Reviews)
                    .InsertedBy(RunStepOrigin.ReviewLoop, 1),
                StepBuilder.Review().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Reviews)
                    .InsertedBy(RunStepOrigin.ReviewLoop, 1))
            .Build()
            .WithStep(1, step => step with { Findings = Reported(Report("R0-1")) })
            .WithStep(2, step => step with
            {
                Findings = Answered(AnswerAt("R0-1", FindingAnswerKind.NotFixed, "src/Reader.cs:2 is fine")),
            })
            .WithStep(3, step => step with
            {
                Findings = Answered(AnswerAt("R0-1", FindingAnswerKind.Dropped, "src/Reader.cs:2 is fine")),
            });

        FindingsLedger.After(run, 3).Single().Status.ShouldBe(FindingStatus.Open);
    }

    [Fact]
    public void Of_SecondReviewersPartner_StillKeepsWhatThePartnerRaised()
    {
        // The cut is only for what the second reviewer is handed; the run's own ledger holds both.
        var run = SecondReviewerAfterItsPartner();

        run.Findings.Select(finding => finding.Id).ShouldBe(["R1-1", "R2-2"]);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void EarlierFor_LandLoopStepsThatReadTheReviews_HandsEveryFindingRaisedBeforeTheLandLoopExceptDuplicates(
        int position)
    {
        var run = LandLoopWithEarlierFindings();

        FindingsLedger.EarlierFor(run, position)
            .Select(earlier => earlier.Finding.Id)
            .ShouldBe(["R1-1"]);
    }

    [Fact]
    public void EarlierFor_ALandReviewWithFindingsOfItsOwn_LeavesThemOut()
    {
        var run = LandLoopWithEarlierFindings();

        FindingsLedger.EarlierFor(run, 4)
            .Select(earlier => earlier.Finding.Id)
            .ShouldNotContain("R2-3");
    }

    [Fact]
    public void EarlierFor_Resolve_HandsEveryFindingExceptDuplicatesTheLandReviewsIncluded()
    {
        var run = LandLoopWithEarlierFindings();

        FindingsLedger.EarlierFor(run, 5)
            .Select(earlier => earlier.Finding.Id)
            .ShouldBe(["R1-1", "R2-3"]);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void EarlierFor_Finding_CarriesTheStepThatRaisedItAsStepNamingNamesIt(int raiser)
    {
        // A dropped step's press never reaches the ledger, so StepNaming's own test proves it is
        // still named there; every finding the ledger does hold is named once, here.
        var run = RunBuilder.WithSteps(
                StepBuilder.Check(),
                StepBuilder.Review().InStage(RunStage.Review).InsertedBy(RunStepOrigin.ReviewLoop, 1),
                StepBuilder.Review().InStage(RunStage.Review).InsertedBy(RunStepOrigin.ReviewLoop, 1)
                    .AsReviewer(ReviewerRole.Second),
                StepBuilder.Review().InStage(RunStage.Delivery).InsertedBy(RunStepOrigin.LandLoop, 1),
                StepBuilder.Edit().Named("Resolve").InStage(RunStage.Delivery)
                    .InsertedBy(RunStepOrigin.LandLoop, 2),
                StepBuilder.Land())
            .Build();

        run = run
            .WithStep(0, step => step with
            {
                CheckVerdict = CheckVerdict.Fail,
                Findings = Reported(Report("C0-1", failure: "ReaderTests.Buffers")),
            })
            .WithStep(1, step => step with { Findings = Reported(Report("R1-2")) })
            .WithStep(2, step => step with { Findings = Reported(Report("R1-3")) })
            .WithStep(3, step => step with { Findings = Reported(Report("R1-4")) });

        var earlier = FindingsLedger.EarlierFor(run, 4);
        var finding = earlier.Single(entry => entry.Finding.RaisedBy == run.Steps[raiser].Id);

        finding.RaisedBy.ShouldBe(StepNaming.Of(run, finding.Finding.RaisedBy));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    public void EarlierFor_StepsThatAreNotTheLandLoopsToRead_HandsNothing(int position)
    {
        // Position 0 raises a finding, so every row after it has one before it to hand over.
        var run = RunBuilder.WithSteps(
                StepBuilder.Review().InStage(RunStage.Review).InsertedBy(RunStepOrigin.ReviewLoop, 1),
                StepBuilder.Edit().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Reviews)
                    .InsertedBy(RunStepOrigin.ReviewLoop, 1),
                StepBuilder.Review().InStage(RunStage.Review).InsertedBy(RunStepOrigin.ReviewLoop, 2),
                StepBuilder.Check(),
                StepBuilder.Edit(),
                StepBuilder.Check().InStage(RunStage.Delivery).InsertedBy(RunStepOrigin.LandLoop, 1),
                StepBuilder.Edit().Named("Fix").InStage(RunStage.Delivery).InsertedBy(RunStepOrigin.LandLoop, 1))
            .Build();

        run = run
            .WithStep(0, step => step with { Findings = Reported(Report("R1-1")) })
            .WithStep(4, step => step with { ForACheck = true })
            .WithStep(6, step => step with { ForACheck = true });

        FindingsLedger.EarlierFor(run, position).ShouldBeEmpty();
    }

    [Fact]
    public void ForStep_LandLoopReview_NamesNoEarlierFindingToAnswerRaiseOrDuplicate()
    {
        var run = RunBuilder.WithSteps(
                StepBuilder.Review().InStage(RunStage.Review).InsertedBy(RunStepOrigin.ReviewLoop, 1),
                StepBuilder.Review().InStage(RunStage.Delivery).InsertedBy(RunStepOrigin.LandLoop, 1),
                StepBuilder.Review().InStage(RunStage.Delivery).InsertedBy(RunStepOrigin.LandLoop, 1)
                    .AsReviewer(ReviewerRole.Second),
                StepBuilder.Edit().Named("Fix").InStage(RunStage.Delivery)
                    .InsertedBy(RunStepOrigin.LandLoop, 1))
            .AtLevel(ReviewLevels.ExhaustiveName)
            .Build();

        run = run
            .WithStep(0, step => step with { Findings = Reported(Report("R1-1")) })
            .WithStep(3, step => step with { ForTheLandReview = true });

        var handed = FindingsLedger.ForStep(run, 1);

        handed.Open.ShouldBeEmpty();
        handed.ToAnswer.ShouldBeEmpty();
        handed.MustAnswer.ShouldBeEmpty();
        handed.RaisableAgain.ShouldBeEmpty();
        handed.Known.ShouldBeEmpty();
    }

    /// <summary>
    /// A block review that raised a finding and a duplicate, then the Land loop's two reviewers and
    /// its Fix, and a Resolve after them.
    /// </summary>
    private static Run LandLoopWithEarlierFindings()
    {
        var run = RunBuilder.WithSteps(
                StepBuilder.Review().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Reviews)
                    .InsertedBy(RunStepOrigin.ReviewLoop, 1),
                StepBuilder.Edit().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Reviews)
                    .InsertedBy(RunStepOrigin.ReviewLoop, 1),
                StepBuilder.Review().InStage(RunStage.Delivery).InsertedBy(RunStepOrigin.LandLoop, 1),
                StepBuilder.Review().InStage(RunStage.Delivery).InsertedBy(RunStepOrigin.LandLoop, 1)
                    .AsReviewer(ReviewerRole.Second),
                StepBuilder.Edit().Named("Fix").InStage(RunStage.Delivery)
                    .InsertedBy(RunStepOrigin.LandLoop, 1),
                StepBuilder.Edit().Named("Resolve").InStage(RunStage.Delivery)
                    .InsertedBy(RunStepOrigin.LandLoop, 2),
                StepBuilder.Land())
            .AtLevel(ReviewLevels.ExhaustiveName)
            .Build();

        return run
            .WithStep(0, step => step with
            {
                Findings = Reported(
                    Report("R1-1"),
                    Report("R1-2", FindingBucket.Optional)),
            })
            .WithStep(1, step => step with
            {
                Findings = Answered(AnswerAt("R1-2", FindingAnswerKind.Duplicate, duplicateOf: "R1-1")),
            })
            .WithStep(2, step => step with { Findings = Reported(Report("R2-3")) })
            .WithStep(4, step => step with { ForTheLandReview = true });
    }

    /// <summary>
    /// A journey Review that raised R1-1, the Fix that answered it, the journey reviewer's next review
    /// — which answered R1-1 FIXED and raised R2-2 — and the second reviewer right after it.
    /// </summary>
    private static Run SecondReviewerAfterItsPartner() =>
        RunBuilder.WithSteps(
                StepBuilder.Review().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Reviews),
                StepBuilder.Edit().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Reviews)
                    .InsertedBy(RunStepOrigin.ReviewLoop, 1),
                StepBuilder.Review().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Reviews)
                    .InsertedBy(RunStepOrigin.ReviewLoop, 1),
                StepBuilder.Review().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Reviews)
                    .InsertedBy(RunStepOrigin.ReviewLoop, 1).AsReviewer(ReviewerRole.Second))
            .Build()
            .WithStep(0, step => step with { Findings = Reported(Report("R1-1")) })
            .WithStep(1, step => step with { Findings = Answered(AnswerAt("R1-1", FindingAnswerKind.Fixed, "buffered")) })
            .WithStep(2, step => step with
            {
                Findings = new StepFindings
                {
                    Reports = [Report("R2-2")],
                    Answers = [AnswerAt("R1-1", FindingAnswerKind.Fixed)],
                },
            });

    private static Run TwoReviewersWithAFindingEach()
    {
        var run = RunBuilder.WithSteps(
                StepBuilder.Review().InStage(RunStage.Review).InsertedBy(RunStepOrigin.ReviewLoop, 1),
                StepBuilder.Review().InStage(RunStage.Review).InsertedBy(RunStepOrigin.ReviewLoop, 1)
                    .AsReviewer(ReviewerRole.Second),
                StepBuilder.Review().InStage(RunStage.Review).InsertedBy(RunStepOrigin.ReviewLoop, 2)
                    .AsReviewer(ReviewerRole.Second),
                StepBuilder.Review().InStage(RunStage.Review).InsertedBy(RunStepOrigin.ReviewLoop, 2))
            .Build();

        return run
            .WithStep(0, step => step with { Findings = Reported(Report("R1-1")) })
            .WithStep(1, step => step with { Findings = Reported(Report("R1-2")) });
    }

    /// <summary>
    /// A block run with a Check's failure and a Review's finding both open, then a decision of the
    /// part given answered Continue without resolution; a null part is a judge's decision that ended none.
    /// </summary>
    private static Run BlockWithOpenCheckFailureAndReviewFinding(RunStepBlockPart? decisionPart)
    {
        var decision = StepBuilder.Decide(
                decisionPart is null ? RunStepOrigin.ConflictJudge : RunStepOrigin.ReviewLoop)
            .InStage(RunStage.Review);

        var run = RunBuilder.WithSteps(
                StepBuilder.Check().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Tests),
                StepBuilder.Review().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Reviews),
                decisionPart is { } part ? decision.InTheBlock(part) : decision)
            .Build();

        return run
            .WithStep(0, step => step with
            {
                CheckVerdict = CheckVerdict.Fail,
                Findings = Reported(Report("C0-1", failure: "ReaderTests.Buffers")),
            })
            .WithStep(1, step => step with { Findings = Reported(Report("R0-2")) })
            .WithStep(2, step => step with { Decision = DecideAnswer.ContinueWithoutResolution });
    }

    private static Run ReviewAndFix(
        StepFindings review,
        StepFindings fix,
        string level = ReviewLevels.MinimalName)
    {
        var run = RunBuilder.WithSteps(
                StepBuilder.Review().InStage(RunStage.Review).InsertedBy(RunStepOrigin.ReviewLoop, 1),
                StepBuilder.Edit().InsertedBy(RunStepOrigin.ReviewLoop, 1))
            .AtLevel(level)
            .Build();

        return run.WithStep(0, step => step with { Findings = review })
            .WithStep(1, step => step with { Findings = fix });
    }

    private static Run ReviewFixReview(StepFindings review, StepFindings fix, StepFindings later)
    {
        var run = RunBuilder.WithSteps(
                StepBuilder.Review().InStage(RunStage.Review).InsertedBy(RunStepOrigin.ReviewLoop, 1),
                StepBuilder.Edit().InsertedBy(RunStepOrigin.ReviewLoop, 1),
                StepBuilder.Review().InsertedBy(RunStepOrigin.ReviewLoop, 2))
            .Build();

        return run.WithStep(0, step => step with { Findings = review })
            .WithStep(1, step => step with { Findings = fix })
            .WithStep(2, step => step with { Findings = later });
    }

    private static Run ReviewCheckAndFix(StepFindings review, StepFindings check, StepFindings fix)
    {
        var run = RunBuilder.WithSteps(
                StepBuilder.Review().InStage(RunStage.Review).InsertedBy(RunStepOrigin.ReviewLoop, 1),
                StepBuilder.Check(),
                StepBuilder.Edit())
            .Build();

        return run.WithStep(0, step => step with { Findings = review })
            .WithStep(1, step => step with { CheckVerdict = CheckVerdict.Fail, Findings = check })
            .WithStep(2, step => step with { Findings = fix });
    }

    private static Run TwoChecks(StepFindings first, StepFindings second)
    {
        var run = RunBuilder.WithSteps(StepBuilder.Check(), StepBuilder.Check()).Build();

        return run.WithStep(0, step => step with { CheckVerdict = CheckVerdict.Fail, Findings = first })
            .WithStep(1, step => step with { CheckVerdict = CheckVerdict.Pass, Findings = second });
    }

    private static StepFindings Reported(params FindingReport[] reports) => new() { Reports = reports };

    private static StepFindings Answered(params FindingAnswer[] answers) => new() { Answers = answers };

    private static FindingReport Report(
        string? id = null,
        FindingBucket bucket = FindingBucket.MustFix,
        bool again = false,
        string? failure = null) => new()
        {
            Id = id,
            RaisedAgain = again,
            Bucket = bucket,
            What = "something is wrong",
            File = failure is null ? "src/Reader.cs" : null,
            Line = failure is null ? 2 : null,
            Breaks = failure is null ? "the card says so" : null,
            Failure = failure,
        };

    private static FindingAnswer AnswerAt(
        string id,
        FindingAnswerKind answer,
        string? because = null,
        string? duplicateOf = null) => new()
        {
            Id = id,
            Answer = answer,
            Because = because,
            DuplicateOf = duplicateOf,
        };
}
