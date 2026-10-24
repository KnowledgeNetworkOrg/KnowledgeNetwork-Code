using KnowledgeNetwork.Orchestration.Runs.BranchRecord;
using KnowledgeNetwork.Orchestration.Runs.Coordination;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.Runs.Storage;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.IntegrationTests.Runs.Coordination;

/// <summary>
/// Runs stored before the review block: their old order and their second workflow Review finish
/// under the rules they started with (ADR-013 §1). A run started today gets the block, so these are
/// stored by hand, with no step carrying a part, and answered at a pause.
/// </summary>
public sealed class RunCoordinatorStoredBeforeTheBlockTests : RunCoordinatorTestsBase
{
    [Fact]
    public async Task AnswerAsync_StoredContinueWithoutResolutionBeforeASecondWorkflowReview_KeepsThatReview()
    {
        // Continue without resolution drops only the loop's own queued steps, and the decision
        // directly before the second Review has none: the workflow's second Review still runs
        // (#183 §4).
        await WithFreshStore(async store =>
        {
            var steps = new PretendSteps(PretendSteps.Fine);
            var landing = new PretendLanding();
            var run = TwoReviewsStoredBeforeTheBlock();

            using var coordinator = await ReachedAsync(store, run, steps, landing);

            var answer = await coordinator.AnswerAsync(run.Id, "", DecideAnswer.ContinueWithoutResolution);
            answer!.Succeeded.ShouldBeTrue(answer.Detail);

            var finished = await WaitForEnd(store, run.Id);

            finished.State.ShouldBe(RunState.Finished);
            Marks(finished).ShouldBe([
                    ("Review", W, null), ("Decide", RL, 0), ("Review", W, null),
                    ("Land", W, null),
                ]);
            finished.Steps.ShouldAllBe(step => step.BlockPart == null);
            steps.Ran.ToArray().ShouldBe(["Review"]);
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
                    ("Review", W, null), ("Land", W, null),
                ]);
            finished.Steps.ShouldAllBe(step => step.BlockPart == null);
            steps.Ran.ToArray().ShouldBe(["Fix", "Review", "Review"]);
            landing.WasAsked.ShouldBeTrue();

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

    /// <summary>A flagged first Review, its loop's decision, then the workflow's second Review.</summary>
    private static Run TwoReviewsStoredBeforeTheBlock() =>
        StoredBeforeTheBlock(
                StepBuilder.Review().AllowingFixes(Workflow.DefaultMaxFixes),
                OldDecision(RunStepOrigin.ReviewLoop),
                StepBuilder.Review())
            .Succeeded(3, "Reviewed the change: FLAG.");

    private static StepBuilder OldDecision(RunStepOrigin loop) =>
        StepBuilder.Decide(loop, 0).InStage(RunStage.Review);

    /// <summary>
    /// Stores the run as a stop left it and lets the visit at start mark its decision reached, so it
    /// can be answered (#194).
    /// </summary>
    private static async Task<RunCoordinator> ReachedAsync(
        WatchedRunStore store,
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
