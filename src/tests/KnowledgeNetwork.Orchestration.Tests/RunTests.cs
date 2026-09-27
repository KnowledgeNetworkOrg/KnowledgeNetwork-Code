using KnowledgeNetwork.Orchestration.Runs;

namespace KnowledgeNetwork.Orchestration.Tests;

/// <summary>
/// What a run can say about itself from its own steps.
/// </summary>
public sealed class RunTests
{
    [Fact]
    public void CurrentPosition_Always_FirstStepNotSucceeded()
    {
        var fresh = NewRun();

        Assert.Equal(0, fresh.CurrentPosition);

        var fiveDone = fresh.Succeeded(0, "a").Succeeded(1, "b").Succeeded(2, "c").Succeeded(3, "d").Succeeded(4, "e");

        Assert.Equal(5, fiveDone.CurrentPosition);
        Assert.Null(fiveDone.Succeeded(5, "f").CurrentPosition);
    }

    [Fact]
    public void State_StepCancelled_IsCancelled()
    {
        // Asked before every other rule, so a person's decision is never read as a fault — even on
        // a run that also carries a failed step.
        var cancelled = NewRun().Succeeded(0, "a").Cancelled(1, RunEdits.CancelledByAPerson);

        Assert.Equal(RunState.Cancelled, cancelled.State);
        Assert.Equal(RunState.Cancelled, cancelled.Failed(2, "b").State);
    }

    [Fact]
    public void State_StepInterrupted_IsInterrupted()
    {
        // The tool stopping is an ending of its own, never read as the run failing.
        var interrupted = NewRun().Succeeded(0, "a").Interrupted(1, "The tool was stopped before this step finished.");

        Assert.Equal(RunState.Interrupted, interrupted.State);
    }

    [Fact]
    public void FinishedAt_StepInterrupted_IsWhenItWasInterrupted()
    {
        // An interrupted run has ended, like a failed one.
        var interrupted = NewRun().Succeeded(0, "a").Interrupted(1, "The tool was stopped before this step finished.");

        Assert.Equal(interrupted.Steps[1].FinishedAt, interrupted.FinishedAt);
    }

    [Fact]
    public void State_FixRequestedAndEveryOtherStepSucceeded_IsFinished()
    {
        // A Check that asked for a fix is done: the run moved past it, and it never fails the run.
        var run = NewRun()
            .Succeeded(0, "a").Succeeded(1, "b").Succeeded(2, "c").Succeeded(3, "d")
            .FixRequested(4, "e").Succeeded(5, "f");

        Assert.Equal(RunState.Finished, run.State);
    }

    [Fact]
    public void FinishedAt_StepCancelled_IsWhenItWasCancelled()
    {
        // A cancel is an ending like any other, so a cancelled run has finished.
        var cancelled = NewRun().Succeeded(0, "a").Cancelled(1, RunEdits.CancelledByAPerson);

        Assert.Equal(cancelled.Steps[1].FinishedAt, cancelled.FinishedAt);
    }

    private static Run NewRun() => new()
    {
        Id = "aaaaaaaa",
        Repository = "someone/some-repo",
        CardNumber = 31,
        CardTitle = "The agent steps",
        StartedAt = DateTimeOffset.UtcNow,
        Steps = Workflow.Default.NewSteps(),
    };
}
