using KnowledgeNetwork.Orchestration.Runs.BranchRecord;
using KnowledgeNetwork.Orchestration.Runs.Coordination;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.Runs.Storage;
using KnowledgeNetwork.Orchestration.Tests.Support.Builders;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.Tests.Runs.Coordination;

/// <summary>
/// Runs stored before the review block: their old order, their check loop and their second
/// workflow Review finish under the rules they started with (ADR-013 §1). A run started today gets
/// the block, so these are stored by hand, with no step carrying a part, and answered at a pause.
/// </summary>
public sealed partial class RunCoordinatorTests
{
    [Fact]
    public async Task AnswerAsync_StoredCheckLoopDecision_FinishesUnderTheCheckLoop()
    {
        // The old order, Review then Check: the check loop's Fix and Check follow the answer, and
        // none of them joins a block.
        await WithFreshStore(async store =>
        {
            var steps = new PretendSteps(PretendSteps.Fine);
            var landing = new PretendLanding();

            var run = StoredBeforeTheBlock(
                    StepBuilder.Review().AllowingFixes(Workflow.DefaultMaxFixes),
                    StepBuilder.Check().AllowingFixes(LoopRules.DefaultLimit),
                    OldDecision(RunStepOrigin.CheckLoop))
                .Succeeded(3, "Reviewed the change: PASS.")
                .FixRequested(4, "The check step failed: ReaderTests fails.")
                .WithStep(4, step => step with { CheckVerdict = CheckVerdict.Fail });

            using var coordinator = await ReachedAsync(store, run, steps, landing);

            var answer = await coordinator.AnswerAsync(run.Id, "Fix the reader.", DecideAnswer.ContinueWithFeedback);
            answer!.Succeeded.ShouldBeTrue(answer.Detail);

            var finished = await WaitForEnd(store, run.Id);

            finished.State.ShouldBe(RunState.Finished);
            Marks(finished).ShouldBe([
                    ("Review", W, null), ("Check", W, null),
                    ("Decide", CL, 0),
                    ("Fix", CL, 1), ("Check", CL, 1),
                    ("Land", W, null),
                ]);
            finished.Steps.ShouldAllBe(step => step.BlockPart == null);
            steps.Ran.ToArray().ShouldBe(["Fix", "Check"]);
            landing.WasAsked.ShouldBeTrue();

            await coordinator.DiscardAsync(run.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_StoredContinueWithoutResolutionBeforeASecondWorkflowReview_KeepsThatReview()
    {
        // Continue without resolution drops only the loop's own queued steps, and the decision
        // directly before the second Review has none: the workflow's second Review still runs
        // (#183 §4). Its workflow Check, which sits in the Review stage, fails once and is still the
        // check loop's to fix.
        await WithFreshStore(async store =>
        {
            var steps = Checking(CheckVerdict.Fail, CheckVerdict.Pass);
            var landing = new PretendLanding();
            var run = TwoReviewsStoredBeforeTheBlock();

            using var coordinator = await ReachedAsync(store, run, steps, landing);

            var answer = await coordinator.AnswerAsync(run.Id, "", DecideAnswer.ContinueWithoutResolution);
            answer!.Succeeded.ShouldBeTrue(answer.Detail);

            var finished = await WaitForEnd(store, run.Id);

            finished.State.ShouldBe(RunState.Finished);
            Marks(finished).ShouldBe([
                    ("Review", W, null), ("Decide", RL, 0), ("Review", W, null), ("Check", W, null),
                    ("Fix", CL, 1), ("Check", CL, 1),
                    ("Land", W, null),
                ]);
            finished.Steps.ShouldAllBe(step => step.BlockPart == null);
            steps.Ran.ToArray().ShouldBe(["Review", "Check", "Fix", "Check"]);
            landing.WasAsked.ShouldBeTrue();

            await coordinator.DiscardAsync(run.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_StoredContinueWithFeedbackBeforeASecondWorkflowReview_InsertsAFullRound()
    {
        // A workflow Review directly after the decision is not the loop's queued Review, so Continue
        // with feedback starts a full new round after the decision rather than inserting only a Fix
        // before it (#183 §4).
        await WithFreshStore(async store =>
        {
            var steps = new PretendSteps(PretendSteps.Fine);
            var landing = new PretendLanding();
            var run = TwoReviewsStoredBeforeTheBlock();

            using var coordinator = await ReachedAsync(store, run, steps, landing);

            var answer = await coordinator.AnswerAsync(run.Id, "Go on.", DecideAnswer.ContinueWithFeedback);
            answer!.Succeeded.ShouldBeTrue(answer.Detail);

            var finished = await WaitForEnd(store, run.Id);

            finished.State.ShouldBe(RunState.Finished);
            Marks(finished).ShouldBe([
                    ("Review", W, null), ("Decide", RL, 0),
                    ("Fix", RL, 1), ("Review", RL, 1),
                    ("Review", W, null), ("Check", W, null), ("Land", W, null),
                ]);
            finished.Steps.ShouldAllBe(step => step.BlockPart == null);
            steps.Ran.ToArray().ShouldBe(["Fix", "Review", "Review", "Check"]);
            landing.WasAsked.ShouldBeTrue();

            await coordinator.DiscardAsync(run.Id);
        });
    }

    [Theory]
    [InlineData(DecideAnswer.Allow)]
    [InlineData(DecideAnswer.Drop)]
    public async Task AnswerAsync_AStoredLockedFilesDecision_IsAnsweredAllowOrDrop(DecideAnswer answer)
    {
        await WithFreshStore(async store =>
        {
            var steps = new PretendSteps(PretendSteps.Fine);
            var landing = new PretendLanding();
            var locked = new UnallowedFiles([]);
            var run = StoredBeforeTheBlock(OldDecision(RunStepOrigin.LockedFiles))
                .WithStep(3, step => step with
                {
                    HeldFiles = ["CLAUDE.md"],
                    Detail = "This step changed a locked file: CLAUDE.md.",
                });

            using var coordinator = await ReachedAsync(store, run, steps, landing, locked);

            var answered = await coordinator.AnswerAsync(run.Id, "", answer);
            answered!.Succeeded.ShouldBeTrue(answered.Detail);

            var finished = await WaitForEnd(store, run.Id);

            finished.State.ShouldBe(RunState.Finished);
            finished.Steps.Single(step => step.Name == "Decide").Decision.ShouldBe(answer);

            await coordinator.DiscardAsync(run.Id);
        });
    }

    /// <summary>
    /// Prepare, Plan and Edit done, then <paramref name="middle"/>, then Land: a list in an order the
    /// block no longer allows, which only a run stored before it can hold.
    /// </summary>
    private static Run StoredBeforeTheBlock(params StepBuilder[] middle) =>
        RunBuilder.WithSteps([
                StepBuilder.Prepare(), StepBuilder.Plan(), StepBuilder.Edit(),
                .. middle.Select(step => step.InStage(RunStage.Review)),
                StepBuilder.Land(),
            ])
            .Build()
            .Succeeded(0, "Copied.")
            .Succeeded(1, "Wrote a plan.")
            .Succeeded(2, "Made the change.");

    /// <summary>A flagged first Review, its loop's decision, then the workflow's second Review and its Check.</summary>
    private static Run TwoReviewsStoredBeforeTheBlock() =>
        StoredBeforeTheBlock(
                StepBuilder.Review().AllowingFixes(Workflow.DefaultMaxFixes),
                OldDecision(RunStepOrigin.ReviewLoop),
                StepBuilder.Review(),
                StepBuilder.Check())
            .Succeeded(3, "Reviewed the change: FLAG.");

    private static StepBuilder OldDecision(RunStepOrigin loop) =>
        StepBuilder.Decide(loop, 0).InStage(RunStage.Review);

    /// <summary>
    /// Stores the run as a stop left it and lets the visit at start mark its decision reached, so it
    /// can be answered (#194).
    /// </summary>
    private static async Task<RunCoordinator> ReachedAsync(
        SqliteRunStore store,
        Run run,
        PretendSteps steps,
        PretendLanding landing,
        ILockedFilesGuard? lockedFiles = null)
    {
        StoredRuns.AddWithMoves(store, run);

        var builder = new RunCoordinatorBuilder(store)
            .WithAgentSteps(steps)
            .WithPersonSteps(new PretendPersonSteps())
            .WithLanding(landing);

        if (lockedFiles is not null)
        {
            builder = builder.WithLockedFiles(lockedFiles);
        }

        var coordinator = builder.Build();

        await coordinator.EndInterruptedRunsAsync();

        store.Find(run.Id)!.Steps.Single(step => step.Name == "Decide").StartedAt.ShouldNotBeNull();

        return coordinator;
    }
}
