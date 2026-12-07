using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Runs.RunModel;

/// <summary>
/// What a run can say about itself from its own steps.
/// </summary>
public sealed class RunTests
{
    [Fact]
    public void CurrentPosition_Always_FirstStepNotSucceeded()
    {
        var fresh = RunBuilder.Usual().Build();

        fresh.CurrentPosition.ShouldBe(0);

        var fiveDone = fresh.Succeeded(0, "a").Succeeded(1, "b").Succeeded(2, "c").Succeeded(3, "d").Succeeded(4, "e");

        fiveDone.CurrentPosition.ShouldBe(5);
        fiveDone.Succeeded(5, "f").CurrentPosition.ShouldBeNull();
    }

    [Fact]
    public void State_StepCancelled_IsCancelled()
    {
        // Asked before every other rule, so a person's decision is never read as a fault — even on
        // a run that also carries a failed step.
        var cancelled = RunBuilder.Usual().Build().Succeeded(0, "a").Cancelled(1, RunEdits.CancelledByAPerson, DateTimeOffset.UtcNow);

        cancelled.State.ShouldBe(RunState.Cancelled);
        cancelled.Failed(2, "b").State.ShouldBe(RunState.Cancelled);
    }

    [Fact]
    public void State_StepInterrupted_IsInterrupted()
    {
        // The tool stopping is an ending of its own, never read as the run failing.
        var interrupted = RunBuilder.Usual().Build().Succeeded(0, "a").Interrupted(1, "The tool was stopped before this step finished.");

        interrupted.State.ShouldBe(RunState.Interrupted);
    }

    [Fact]
    public void State_StepPaused_IsPausedAndNotEnded()
    {
        // A paused run rests and is still live: a Resume moves it, and Discard refuses it.
        var paused = RunBuilder.Usual().Build().Succeeded(0, "a").Paused(1);

        paused.State.ShouldBe(RunState.Paused);
        paused.State.IsEnded().ShouldBeFalse();
    }

    [Fact]
    public void FinishedAt_StepInterrupted_IsWhenItWasInterrupted()
    {
        // An interrupted run has ended, like a failed one.
        var interrupted = RunBuilder.Usual().Build().Succeeded(0, "a").Interrupted(1, "The tool was stopped before this step finished.");

        interrupted.FinishedAt.ShouldBe(interrupted.Steps[1].FinishedAt);
    }

    [Fact]
    public void State_FixRequestedAndEveryOtherStepSucceeded_IsFinished()
    {
        // A Check that asked for a fix is done: the run moved past it, and it never fails the run.
        var run = RunBuilder.Usual().Build()
            .Succeeded(0, "a").Succeeded(1, "b").Succeeded(2, "c").Succeeded(3, "d")
            .FixRequested(4, "e").Succeeded(5, "f");

        run.State.ShouldBe(RunState.Finished);
    }

    [Fact]
    public void State_EarlierReviewerFailedAndLaterInterrupted_IsFailed()
    {
        // A round's two reviewers may hold an ending each, and the first in list order decides.
        var run = RunBuilder.WithSteps(
            StepBuilder.Edit(),
            StepBuilder.Review().InTheBlock(RunStepBlockPart.Reviews).InsertedBy(RunStepOrigin.ReviewLoop, 1),
            StepBuilder.Review().InTheBlock(RunStepBlockPart.Reviews)
                .InsertedBy(RunStepOrigin.ReviewLoop, 1).AsReviewer(ReviewerRole.Second),
            StepBuilder.Land())
            .Build()
            .Succeeded(0, "Edited.")
            .Failed(1, "The reviewer failed.")
            .Interrupted(2, "The tool stopped.");

        run.State.ShouldBe(RunState.Failed);
    }

    [Fact]
    public void State_EarlierReviewerInterruptedAndLaterFailed_IsInterrupted()
    {
        var run = RunBuilder.WithSteps(
            StepBuilder.Edit(),
            StepBuilder.Review().InTheBlock(RunStepBlockPart.Reviews).InsertedBy(RunStepOrigin.ReviewLoop, 1),
            StepBuilder.Review().InTheBlock(RunStepBlockPart.Reviews)
                .InsertedBy(RunStepOrigin.ReviewLoop, 1).AsReviewer(ReviewerRole.Second),
            StepBuilder.Land())
            .Build()
            .Succeeded(0, "Edited.")
            .Interrupted(1, "The tool stopped.")
            .Failed(2, "The reviewer failed.");

        run.State.ShouldBe(RunState.Interrupted);
    }

    [Fact]
    public void State_PrepareWaiting_IsQueued()
    {
        // A run stored and not started has made no move, so every step waits. Idle is a run between
        // steps, which has begun; this one has not.
        RunBuilder.Usual().Build().State.ShouldBe(RunState.Queued);
    }

    [Fact]
    public void State_PrepareCancelledBeforeItStarted_IsCancelled()
    {
        // A queued run that a person cancels keeps every step after Prepare waiting, so the rule for
        // a run not begun must not be asked before the cancel is.
        var cancelled = RunBuilder.Usual().Build().Cancelled(0, RunEdits.CancelledBeforeItStarted, DateTimeOffset.UtcNow);

        cancelled.State.ShouldBe(RunState.Cancelled);
    }

    [Fact]
    public void FinishedAt_StepCancelled_IsWhenItWasCancelled()
    {
        // A cancel is an ending like any other, so a cancelled run has finished.
        var cancelled = RunBuilder.Usual().Build().Succeeded(0, "a").Cancelled(1, RunEdits.CancelledByAPerson, DateTimeOffset.UtcNow);

        cancelled.FinishedAt.ShouldBe(cancelled.Steps[1].FinishedAt);
    }
}
