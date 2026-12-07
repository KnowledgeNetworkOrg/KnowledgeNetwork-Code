using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Runs.RunModel;

/// <summary>What a waiting pause says continue anyway would end and what comes next.</summary>
public sealed partial class LoopRulesTests
{
    [Fact]
    public void PausesOf_WaitingTestsDecisionOfTheBlock_SaysTheTestsEndAndTheReviewsFollow()
    {
        var sentence = SentenceOf(Shape.Tests);

        sentence.ShouldContain("The tests end here", Case.Sensitive);
        sentence.ShouldContain("The reviews come next", Case.Sensitive);
    }

    [Fact]
    public void PausesOf_WaitingTestsDecisionAfterTheReviewsEnded_SaysTheTestsEndAndTheRunGoesOnPastTheBlock()
    {
        var sentence = SentenceOf(Shape.TestsAfterReviewsEnded);

        sentence.ShouldContain("The tests end here", Case.Sensitive);
        sentence.ShouldContain("The run goes on past the review block", Case.Sensitive);
    }

    [Fact]
    public void PausesOf_WaitingReviewsDecisionWithAFixSinceTheCheckPassed_SaysTheOpenFindingsAreLeftAndTheTestsRunOnce()
    {
        var sentence = SentenceOf(Shape.ReviewsWithFix);

        sentence.ShouldContain("open findings are left", Case.Sensitive);
        sentence.ShouldContain("The tests run once more first", Case.Sensitive);
    }

    [Fact]
    public void PausesOf_WaitingReviewsDecisionWithNoFixSinceTheCheckPassed_SaysTheOpenFindingsAreLeftAndTheRunGoesOn()
    {
        var sentence = SentenceOf(Shape.ReviewsWithoutFix);

        sentence.ShouldContain("open findings are left", Case.Sensitive);
        sentence.ShouldContain("The run goes on", Case.Sensitive);
    }

    [Fact]
    public void PausesOf_WaitingJudgesDecisionBeforeAReviewTheLoopAdded_SaysTheReviewEnds()
    {
        SentenceOf(Shape.JudgeBeforeReview).ShouldContain("The review ends here", Case.Sensitive);
    }

    [Fact]
    public void PausesOf_WaitingLandCheckDecision_SaysTheRunLandsWithoutAPassingCheck()
    {
        SentenceOf(Shape.LandCheck).ShouldContain("lands without a passing check", Case.Sensitive);
    }

    [Fact]
    public void PausesOf_WaitingLandConflictDecision_SaysTheRunLandsWithoutTheBaseMergedIn()
    {
        SentenceOf(Shape.LandConflict).ShouldContain("lands without the base branch merged in", Case.Sensitive);
    }

    [Fact]
    public void PausesOf_WaitingJudgesDecisionBeforeAWorkflowStep_SaysNothingIsSkipped()
    {
        SentenceOf(Shape.JudgeBeforeWorkflowStep).ShouldContain("Nothing is skipped", Case.Sensitive);
    }

    [Theory]
    [InlineData(RunStepKind.Check, "The tests come next.")]
    [InlineData(RunStepKind.Land, "The run goes on to land.")]
    [InlineData(RunStepKind.Edit, "A fix comes next.")]
    [InlineData(RunStepKind.Plan, "The plan comes next.")]
    [InlineData(RunStepKind.Prepare, "Preparation comes next.")]
    [InlineData(RunStepKind.Approve, "Another pause comes next.")]
    public void PausesOf_WaitingJudgesDecisionBeforeAStep_NamesWhatComesNext(RunStepKind kind, string sentence)
    {
        // A judge's pause that ends no loop says where the run carries on, whichever step follows.
        var run = kind == RunStepKind.Edit
            ? RunOf(Shape.JudgeAskedAgain)
            : WaitingAt(ConflictJudgeDecision(), StepBuilder.Of(kind).Build());

        LoopRules.PausesOf(run).Single(pause => pause.Waiting)
            .IfContinuedWithoutResolution.ShouldNotBeNull()
            .ShouldContain(sentence, Case.Sensitive);
    }

    [Fact]
    public void PausesOf_WaitingLockedFilesDecision_SaysNoLoopEnds()
    {
        SentenceOf(Shape.LockedFiles).ShouldContain("no loop ends", Case.Sensitive);
    }

    [Fact]
    public void PausesOf_WaitingDecisionWithAHeldFileUnanswered_SaysTheChoiceIsRefusedUntilEachFileIsAnswered()
    {
        SentenceOf(Shape.HeldFileUnanswered)
            .ShouldContain(
                "Continue anyway is refused until each held file has its Allow or Drop.",
                Case.Sensitive);
    }

    [Fact]
    public void PausesOf_WaitingOutsideCardDecision_SaysTheChoiceIsRefusedUntilTheCardIsAnswered()
    {
        SentenceOf(Shape.OutsideCardUnanswered)
            .ShouldContain(
                "Continue anyway is refused until the card written by someone outside the repository has its Allow or Drop.",
                Case.Sensitive);
    }

    [Fact]
    public void PausesOf_WaitingReviewLoopOutsideTheBlock_SaysTheReviewEndsAndTheRunGoesOn()
    {
        var sentence = SentenceOf(Shape.ReviewOutsideTheBlock);

        sentence.ShouldContain("The review ends here", Case.Sensitive);
        sentence.ShouldContain("The run goes on", Case.Sensitive);
    }

    [Fact]
    public void PausesOf_WaitingDecisionWithOpenQuestions_SaysTheyAreRecordedAsLeftOpen()
    {
        SentenceOf(Shape.OpenQuestions)
            .ShouldContain("recorded on the pull request as left open", Case.Sensitive);
    }

    [Fact]
    public void PausesOf_AnsweredDecision_HasNoSentence()
    {
        LoopRules.PausesOf(RunOf(Shape.Answered)).ShouldHaveSingleItem()
            .IfContinuedWithoutResolution.ShouldBeNull();
    }

    [Fact]
    public void PausesOf_DecisionTheRunHasNotReached_HasNoSentence()
    {
        LoopRules.PausesOf(RunOf(Shape.NotReached))
            .Single(pause => pause.Position == 1)
            .IfContinuedWithoutResolution.ShouldBeNull();
    }

    [Theory]
    [InlineData(Shape.Tests)]
    [InlineData(Shape.JudgeBeforeTestFix)]
    [InlineData(Shape.TestsAfterReviewsEnded)]
    [InlineData(Shape.ReviewsWithFix)]
    [InlineData(Shape.ReviewsWithoutFix)]
    [InlineData(Shape.JudgeBeforeReview)]
    [InlineData(Shape.LandCheck)]
    [InlineData(Shape.LandConflict)]
    [InlineData(Shape.JudgeBeforeLandFix)]
    [InlineData(Shape.JudgeBeforeResolve)]
    [InlineData(Shape.JudgeBeforeWorkflowStep)]
    [InlineData(Shape.JudgeAskedAgain)]
    [InlineData(Shape.LockedFiles)]
    [InlineData(Shape.HeldFileUnanswered)]
    [InlineData(Shape.OutsideCardUnanswered)]
    [InlineData(Shape.OpenQuestions)]
    [InlineData(Shape.ReviewOutsideTheBlock)]
    public void PausesOf_EachWaitingShape_SentenceNamesWhatAfterAnswerDoesForContinueWithoutResolution(Shape shape)
    {
        var run = RunOf(shape);
        var pause = LoopRules.PausesOf(run).Single(one => one.Waiting);
        pause.Waiting.ShouldBeTrue();
        var sentence = pause.IfContinuedWithoutResolution.ShouldNotBeNull();

        var decided = LoopRules.AfterAnswer(run, pause.Position, DecideAnswer.ContinueWithoutResolution);
        decided.NotTakenWarning.ShouldBeNull();
        var applied = decided.Change is null ? run : run.Applying(decided.Change);
        var endedPart = LoopRules.PartEndedBy(applied.Steps[pause.Position]);
        var endedLoop = decided.Change?.EndedLoop;
        var next = applied.Steps.Skip(pause.Position + 1).FirstOrDefault(step => !step.State.IsDone());
        var endedTheReviews = decided.Kind == LoopDecisionKind.EndedWithOpenFindings;
        var landed = decided.Kind == LoopDecisionKind.LandedWithoutTheBase
            || (decided.Kind == LoopDecisionKind.EndedWithoutAPassingCheck
                && decided.Loop == RunStepOrigin.LandLoop);
        var judgeLanded = decided.Kind == LoopDecisionKind.JudgeContinuedWithoutResolution
            && endedLoop == RunStepOrigin.LandLoop;
        var endedSomething = decided.Kind is LoopDecisionKind.EndedWithoutAPassingCheck
                or LoopDecisionKind.EndedWithOpenFindings
                or LoopDecisionKind.LandedWithoutTheBase
            || endedLoop is not null;

        if (endedPart == RunStepBlockPart.Tests)
        {
            sentence.ShouldContain("The tests end here", Case.Sensitive);

            if (next?.Kind == RunStepKind.Review)
            {
                sentence.ShouldContain("The reviews come next", Case.Sensitive);
            }
        }

        if (endedPart == RunStepBlockPart.Reviews || endedTheReviews)
        {
            sentence.ShouldContain("review ends here", Case.Sensitive);
        }

        if (landed || judgeLanded)
        {
            var withoutAPassingCheck = decided.Kind == LoopDecisionKind.EndedWithoutAPassingCheck
                || (judgeLanded && decided.Change?.ForACheck == true);

            sentence.ShouldContain(
                withoutAPassingCheck
                    ? "lands without a passing check"
                    : "lands without the base branch merged in",
                Case.Sensitive);
        }

        if (!endedSomething)
        {
            sentence.ShouldContain("Nothing is skipped", Case.Sensitive);
        }

        if (next?.Kind == RunStepKind.Review)
        {
            sentence.ShouldContain("reviews", Case.Sensitive);
        }

        if (next?.Kind == RunStepKind.Check)
        {
            sentence.ShouldContain("tests", Case.Sensitive);
        }

        if (next?.Kind == RunStepKind.Land && endedSomething && !landed && !judgeLanded)
        {
            sentence.ShouldContain("run goes on", Case.Sensitive);
        }

        if (shape == Shape.JudgeBeforeTestFix)
        {
            applied.Steps.Skip(pause.Position + 1)
                .TakeWhile(step => step.Kind != RunStepKind.Review)
                .ShouldNotContain(step => step.Origin == RunStepOrigin.ReviewLoop);
        }
    }

    private static string SentenceOf(Shape shape) =>
        LoopRules.PausesOf(RunOf(shape)).Single(pause => pause.Waiting)
            .IfContinuedWithoutResolution.ShouldNotBeNull();

    /// <summary>Prepare, Plan and Edit done, the steps given, and Land still to come.</summary>
    private static Run WaitingAt(params RunStep[] steps) => Run(
    [
        StepBuilder.Prepare().Build() with { State = RunStepState.Succeeded },
        StepBuilder.Plan().Build() with { State = RunStepState.Succeeded },
        EditStep() with { State = RunStepState.Succeeded },
        .. steps,
        StepBuilder.Land().Build(),
    ]);

    private static Run RunOf(Shape shape) => shape switch
    {
        Shape.Tests => WaitingAt(
            BlockCheck(W, null, RunStepState.FixRequested, CheckVerdict.Fail),
            BlockDecision(RunStepBlockPart.Tests, 0),
            BlockReview(W, null, RunStepState.Waiting)),

        Shape.JudgeBeforeTestFix => WaitingAt(
            BlockCheck(W, null, RunStepState.FixRequested, CheckVerdict.Fail),
            BlockFix(RunStepBlockPart.Tests, 1),
            BlockCheck(RL, 1, RunStepState.FixRequested, CheckVerdict.Fail),
            BlockJudgeDecision(RunStepBlockPart.Tests),
            BlockFix(RunStepBlockPart.Tests, 2, RunStepState.Waiting),
            BlockCheck(RL, 2, RunStepState.Waiting),
            BlockReview(W, null, RunStepState.Waiting)),

        Shape.TestsAfterReviewsEnded => WaitingAt(
            BlockCheck(W, null, RunStepState.FixRequested, CheckVerdict.Fail),
            BlockReview(W, null),
            BlockDecision(RunStepBlockPart.Reviews, 0, DecideAnswer.ContinueWithoutResolution),
            BlockFix(RunStepBlockPart.Tests, 1),
            BlockCheck(RL, 1, RunStepState.FixRequested, CheckVerdict.Fail),
            BlockDecision(RunStepBlockPart.Tests, 1)),

        Shape.ReviewsWithFix => WaitingAt(
            BlockCheck(W, null, RunStepState.Succeeded, CheckVerdict.Pass),
            BlockReview(W, null),
            BlockFix(RunStepBlockPart.Reviews, 1),
            BlockDecision(RunStepBlockPart.Reviews, 1)),

        Shape.ReviewsWithoutFix => WaitingAt(
            BlockCheck(W, null, RunStepState.Succeeded, CheckVerdict.Pass),
            BlockReview(W, null),
            BlockDecision(RunStepBlockPart.Reviews, 1)),

        Shape.JudgeBeforeReview => WaitingAt(
            BlockCheck(W, null, RunStepState.Succeeded, CheckVerdict.Pass),
            BlockReview(W, null),
            BlockFix(RunStepBlockPart.Reviews, 1),
            BlockJudgeDecision(RunStepBlockPart.Reviews),
            BlockReview(RL, 1, RunStepState.Waiting)),

        Shape.LandCheck => WaitingAt(
            Resolve(1) with { State = RunStepState.Succeeded },
            CheckStep(LL, 1, stage: RunStage.Delivery) with
            {
                State = RunStepState.FixRequested,
                CheckVerdict = CheckVerdict.Fail,
            },
            Decision(LL, 1, RunStage.Delivery) with { ForACheck = true }),

        Shape.LandConflict => WaitingAt(
            Resolve(1) with { State = RunStepState.Succeeded },
            CheckStep(LL, 1, stage: RunStage.Delivery) with { State = RunStepState.Succeeded },
            Decision(LL, 1, RunStage.Delivery)),

        Shape.JudgeBeforeLandFix => WaitingAt(
            Resolve(1) with { State = RunStepState.Succeeded },
            CheckStep(LL, 1, stage: RunStage.Delivery) with
            {
                State = RunStepState.FixRequested,
                CheckVerdict = CheckVerdict.Fail,
            },
            ConflictJudgeDecision(RunStage.Delivery),
            Fix(LL, 1) with { ForACheck = true, State = RunStepState.Waiting },
            CheckStep(LL, 1, stage: RunStage.Delivery)),

        Shape.JudgeBeforeResolve => WaitingAt(
            ConflictJudgeDecision(RunStage.Delivery),
            Resolve(1) with { State = RunStepState.Waiting }),

        Shape.JudgeBeforeWorkflowStep => WaitingAt(
            ConflictJudgeDecision(),
            BlockReview(W, null, RunStepState.Waiting)),

        Shape.JudgeAskedAgain => WaitingAt(
            ConflictJudgeDecision() with
            {
                Id = 9,
                Concerns =
                [
                    new PauseConcern
                    {
                        Id = "2.1",
                        Kind = PauseConcernKind.JudgeQuestion,
                        Sentence = "Is this allowed?",
                        Missing = "Say why.",
                    },
                ],
            },
            BlockFix(RunStepBlockPart.Tests, 1, RunStepState.Waiting)),

        Shape.LockedFiles => WaitingAt(LockedFilesDecision() with { Concerns = [] }),

        Shape.HeldFileUnanswered => WaitingAt(LockedFilesDecision()),

        Shape.OutsideCardUnanswered => WaitingAt(OutsideCardDecision()),

        Shape.ReviewOutsideTheBlock => WaitingAt(
            ReviewStep(W, null) with { State = RunStepState.Succeeded },
            Decision(RL, 0, RunStage.Review)),

        Shape.OpenQuestions => WaitingAt(
            ConflictJudgeDecision() with
            {
                Concerns =
                [
                    new PauseConcern
                    {
                        Id = "4.1",
                        Kind = PauseConcernKind.JudgeQuestion,
                        Sentence = "Is this allowed?",
                    },
                ],
            },
            BlockReview(W, null, RunStepState.Waiting)),

        Shape.Answered => Run(Decision(RL, 0, RunStage.Review, DecideAnswer.ContinueWithFeedback)),

        Shape.NotReached => Run(
            ReviewStep(W, null),
            Decision(RL, 0, RunStage.Review)),

        _ => throw new ArgumentOutOfRangeException(nameof(shape), shape, null),
    };

    private static RunStep OutsideCardDecision() =>
        StepBuilder.Decide(RunStepOrigin.OutsideCard).Build() with
        {
            Detail = "A card written outside the repository asks to be run.",
            Concerns =
            [
                new PauseConcern
                {
                    Id = "1.1",
                    Kind = PauseConcernKind.OutsideCard,
                    Sentence = "May this card be run as it reads?",
                    CardVersion = "abc123",
                    CardText = "Do the thing.",
                },
            ],
        };

    public enum Shape
    {
        Tests,
        JudgeBeforeTestFix,
        TestsAfterReviewsEnded,
        ReviewsWithFix,
        ReviewsWithoutFix,
        JudgeBeforeReview,
        LandCheck,
        LandConflict,
        JudgeBeforeLandFix,
        JudgeBeforeResolve,
        JudgeBeforeWorkflowStep,
        JudgeAskedAgain,
        LockedFiles,
        HeldFileUnanswered,
        OutsideCardUnanswered,
        OpenQuestions,
        ReviewOutsideTheBlock,
        Answered,
        NotReached,
    }
}
