using System.Collections.Concurrent;
using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Git;
using KnowledgeNetworkCode.Orchestration.GitHub;
using KnowledgeNetworkCode.Orchestration.Power;
using KnowledgeNetworkCode.Orchestration.Processes;
using KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;
using KnowledgeNetworkCode.Orchestration.Runs.Coordination;
using KnowledgeNetworkCode.Orchestration.Runs.LiveUpdates;
using KnowledgeNetworkCode.Orchestration.Runs.PullRequestText;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Runs.Storage;
using KnowledgeNetworkCode.Orchestration.Workspaces;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Runs.Coordination;

public sealed class RunCoordinatorCancelAsyncTests : RunCoordinatorTestsBase
{
    [Fact]
    public async Task CancelAsync_PausedRun_CancelsFromPausedAndClosesTheDraft()
    {
        // A paused run is still live, so Cancel ends it as any other cancel does (D8): the draft closes.
        await WithFreshStore(async store =>
        {
            var steps = FlaggingOnce();
            var pullRequests = new PretendPullRequests();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithPullRequests(pullRequests)
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);

            (await coordinator.AnswerAsync(started.Id, "", DecideAnswer.Pause))!.Succeeded.ShouldBeTrue();
            store.Find(started.Id)!.State.ShouldBe(RunState.Paused);

            var decideAt = waiting.Steps.ToList().FindIndex(step => step.Name == "Decide");
            var result = await coordinator.CancelAsync(started.Id);
            var run = store.Find(started.Id)!;

            result!.Succeeded.ShouldBeTrue();
            run.State.ShouldBe(RunState.Cancelled);
            Tuples(store.Moves(run.Id))[^1].ShouldBe((decideAt, RunStepState.Paused, StepEvent.Cancel, RunStepState.Cancelled));
            pullRequests.Closed.ShouldNotBeNull();

            await Cleared(coordinator, run.Id);
        });
    }

    [Fact]
    public async Task CancelAsync_WaitingAtADecide_CancelsTheRun()
    {
        // The decision is a person's step like any gate: Cancel reaches it, and leaves the run
        // cancelled, not failed.
        await WithFreshStore(async store =>
        {
            var steps = FlaggingOnce();
            var workspaces = new PretendWorkspaces();
            var pullRequests = new PretendPullRequests();
            var events = new PretendEventHub();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithWorkspaces(workspaces)
                .WithEvents(events)
                .WithPullRequests(pullRequests)
                .Build();

            var started = await coordinator.StartAsync(Request());
            await WaitForDecide(store, started.Id);

            var result = await coordinator.CancelAsync(started.Id);

            result.ShouldNotBeNull();
            result.Succeeded.ShouldBeTrue();

            var cancelled = store.Find(started.Id)!;

            cancelled.State.ShouldBe(RunState.Cancelled);
            State(cancelled, "Decide").ShouldBe(RunStepState.Cancelled);
            steps.CancelledAt.ShouldBeEmpty();
            workspaces.Released.ShouldBeEmpty();
            pullRequests.Closed.ShouldBe(("someone/some-repo", 50));
            events.Closed.ShouldContain(started.Id);

            // Nothing answers a cancelled decision afterwards.
            var answer = await coordinator.AnswerAsync(started.Id, "Go on.", DecideAnswer.ContinueWithFeedback);

            answer.ShouldNotBeNull();
            answer.Succeeded.ShouldBeFalse();

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task CancelAsync_DuringEdit_CancelsEditAndLeavesTheRestWaiting()
    {
        // A cancel is an ending, not a fault: Edit reads cancelled with its sentence, nothing after
        // it will happen, nothing is published, and the working copy stays for a person to look
        // inside — and for a retry to start from.
        await WithFreshStore(async store =>
        {
            var steps = new WaitingSteps(store, "Edit");
            var landing = new PretendLanding();
            var workspaces = new PretendWorkspaces();
            var events = new PretendEventHub();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithLanding(landing)
                .WithWorkspaces(workspaces)
                .WithEvents(events)
                .Build();

            var (run, result) = await CancelDuringEdit(store, coordinator, steps);

            result.ShouldNotBeNull();
            result.Succeeded.ShouldBeTrue();

            run.State.ShouldBe(RunState.Cancelled);
            run.FinishedAt.ShouldNotBeNull();
            State(run, "Plan").ShouldBe(RunStepState.Succeeded);
            State(run, "Edit").ShouldBe(RunStepState.Cancelled);
            Step(run, "Edit").Detail.ShouldStartWith(RunEdits.CancelledByAPerson, Case.Sensitive);
            State(run, "Review").ShouldBe(RunStepState.Waiting);
            State(run, "Check").ShouldBe(RunStepState.Waiting);
            State(run, "Land").ShouldBe(RunStepState.Waiting);

            landing.WasAsked.ShouldBeFalse();
            workspaces.Released.ShouldBeEmpty();
            events.Closed.ShouldContain(run.Id);

            // D1: the cancel is the last move, and its commit is where the attempt ended.
            Tuples(store.Moves(run.Id))[^1].ShouldBe((2, RunStepState.Running, StepEvent.Cancel, RunStepState.Cancelled));
            store.Moves(run.Id)[^1].BranchCommit.ShouldBe(WaitingSteps.CancelCommit);

            await Cleared(coordinator, run.Id);
        });
    }

    [Fact]
    public async Task CancelAsync_DuringEdit_CancelsTheStepsOwnToken()
    {
        // The cancel reaches the work, not only the record: the token the agent step was handed is
        // the one cancelled, and cancelling it is what kills the agent's process tree.
        await WithFreshStore(async store =>
        {
            var steps = new WaitingSteps(store, "Edit");

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .Build();

            var (run, _) = await CancelDuringEdit(store, coordinator, steps);

            steps.Handed.IsCancellationRequested.ShouldBeTrue();
            steps.Rested.ShouldBeTrue();

            await Cleared(coordinator, run.Id);
        });
    }

    [Fact]
    public async Task CancelAsync_DuringEdit_RecordsOnlyOnceTheWorkIsAtRest()
    {
        // Recorded any earlier, a step still unwinding could write over the cancel, or publish into
        // a transcript that had already been closed.
        await WithFreshStore(async store =>
        {
            var steps = new WaitingSteps(store, "Edit");

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .Build();

            var (run, _) = await CancelDuringEdit(store, coordinator, steps);

            steps.StoredWhileUnwinding.ShouldBe(RunStepState.Running);
            steps.RestedWhenAskedToRecord.ShouldBeTrue();
            State(run, "Edit").ShouldBe(RunStepState.Cancelled);

            await Cleared(coordinator, run.Id);
        });
    }

    [Fact]
    public async Task CancelAsync_DuringEdit_CommitsWhatTheAgentLeftBeforeTheRowRecordsIt()
    {
        // Nothing an attempt did is thrown away (ADR-003): what the agent left is committed before
        // the row says cancelled, and the step keeps that commit as its checkpoint.
        await WithFreshStore(async store =>
        {
            var steps = new WaitingSteps(store, "Edit");

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .Build();

            var (run, _) = await CancelDuringEdit(store, coordinator, steps);

            steps.CancelledAt.ToArray().ShouldBe([2]);
            steps.StoredWhenAskedToRecord.ShouldBe(RunStepState.Running);
            Step(run, "Edit").Commit.ShouldBe(WaitingSteps.CancelCommit);

            await Cleared(coordinator, run.Id);
        });
    }

    [Fact]
    public async Task CancelAsync_DuringEdit_ReportsNoMoment()
    {
        // A cancel is not one of the mapped moments, so the card stays where the run's start put it.
        await WithFreshStore(async store =>
        {
            var steps = new WaitingSteps(store, "Edit");
            var reporter = new PretendReporter();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithReporter(reporter)
                .Build();

            var (run, _) = await CancelDuringEdit(store, coordinator, steps);

            reporter.Told.ShouldBe([RunMoment.Started]);

            await Cleared(coordinator, run.Id);
        });
    }

    [Fact]
    public async Task CancelAsync_DraftOpen_ClosesIt()
    {
        // No pull request is opened by a cancel, and a draft already open is closed the way a
        // failure closes it (#144), rather than left asking to be reviewed.
        await WithFreshStore(async store =>
        {
            var steps = new WaitingSteps(store, "Edit");
            var pullRequests = new PretendPullRequests();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithWorkflows(new ListSource(WorkflowStepsBuilder.OfKinds(
                    RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Review, RunStepKind.Edit, RunStepKind.Land)))
                .WithPullRequests(pullRequests)
                .Build();

            var (run, _) = await CancelDuringEdit(store, coordinator, steps);

            pullRequests.Closed.ShouldBe(("someone/some-repo", 50));
            pullRequests.Calls.ShouldNotContain("ready");
            State(run, "Edit").ShouldBe(RunStepState.Cancelled);
            Step(run, "Edit").Detail.ShouldNotBeNull().ShouldContain("The draft pull request was closed.", Case.Sensitive);
            RunBlockReader.Read(pullRequests.Updated[^1].Body)!.State.ShouldBe("cancelled");

            await Cleared(coordinator, run.Id);
        });
    }

    [Fact]
    public async Task CancelAsync_CancelledAtTheFirstPushedStep_OpensTheDraftThenClosesIt()
    {
        // The plan is the first pushed step, so the cancel's commit is what makes a draft possible:
        // it opens first, then closes with the step's sentence, and its description says cancelled.
        await WithFreshStore(async store =>
        {
            var steps = new WaitingSteps(store, "Plan");
            var pullRequests = new PretendPullRequests();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithWorkflows(new ListSource(WorkflowStepsBuilder.OfKinds(
                    RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Land)))
                .WithPullRequests(pullRequests)
                .Build();

            var started = await coordinator.StartAsync(Request());
            await steps.Waiting.WaitAsync(TestWaits.StuckAfter);

            (await coordinator.CancelAsync(started.Id))!.Succeeded.ShouldBeTrue();

            pullRequests.Asked.ShouldNotBeNull();
            pullRequests.Closed.ShouldBe(("someone/some-repo", 50));
            RunBlockReader.Read(pullRequests.Updated[^1].Body)!.State.ShouldBe("cancelled");

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task CancelAsync_CancelledBeforeTheFirstPushedStep_OpensNoDraft()
    {
        // Prepare pushed nothing and Plan never started, so the cancel wrote no commit: there is
        // nothing for a draft to point at, and nothing to close.
        await WithFreshStore(async store =>
        {
            var pullRequests = new PretendPullRequests();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithPullRequests(pullRequests)
                .Build();

            var stored = StoredRuns.AddWithMoves(
                store, RunBuilder.Usual().Build().Succeeded(0, "Copied the repository and cut a branch."));

            (await coordinator.CancelAsync(stored.Id))!.Succeeded.ShouldBeTrue();

            pullRequests.Asked.ShouldBeNull();
            pullRequests.Calls.ShouldBeEmpty();
            State(store.Find(stored.Id)!, "Plan").ShouldBe(RunStepState.Cancelled);
        });
    }

    [Fact]
    public async Task CancelAsync_WhileTheDraftOpens_LetsItOpenThenClosesIt()
    {
        // gh cut off part-way would open a draft nothing records, so nothing would close it.
        await WithFreshStore(async store =>
        {
            var opening = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var steps = new PretendSteps(PretendSteps.Fine);

            var pullRequests = new PretendPullRequests
            {
                WhenAsked = async () =>
                {
                    opening.TrySetResult();
                    await release.Task;
                },
            };

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithWorkflows(new ListSource(WorkflowStepsBuilder.OfKinds(
                    RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Review, RunStepKind.Edit, RunStepKind.Land)))
                .WithPullRequests(pullRequests)
                .Build();

            var started = await coordinator.StartAsync(Request());

            await opening.Task.WaitAsync(TestWaits.StuckAfter);

            // Cancels the run's token before it returns, then waits for the work.
            var cancelling = coordinator.CancelAsync(started.Id);

            pullRequests.OpenedWith.IsCancellationRequested.ShouldBeFalse();

            release.SetResult();

            var result = await cancelling;
            var run = store.Find(started.Id)!;

            result!.Succeeded.ShouldBeTrue();
            run.PullRequestNumber.ShouldBe(50);
            pullRequests.Closed.ShouldBe(("someone/some-repo", 50));
            State(run, "Plan").ShouldBe(RunStepState.Succeeded);
            State(run, "Review").ShouldBe(RunStepState.Cancelled);
            Step(run, "Review").Detail.ShouldStartWith(RunEdits.CancelledBeforeItStarted, Case.Sensitive);
            steps.CancelledAt.ShouldBeEmpty();

            await Cleared(coordinator, run.Id);
        });
    }

    [Fact]
    public async Task CancelAsync_AfterTheAgentFinished_KeepsTheStepsResultAndCancelsTheNextStep()
    {
        await WithFreshStore(async store =>
        {
            var steps = new FinishingSteps("Edit");

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithWorkflows(new ListSource(WorkflowStepsBuilder.OfKinds(
                    RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Edit, RunStepKind.Check, RunStepKind.Land)))
                .Build();

            var started = await coordinator.StartAsync(Request());

            await steps.AgentFinished.WaitAsync(TestWaits.StuckAfter);

            var result = await coordinator.CancelAsync(started.Id);
            var run = store.Find(started.Id)!;

            result!.Succeeded.ShouldBeTrue();
            steps.StoppingCancelled.ShouldBeFalse();
            run.State.ShouldBe(RunState.Cancelled);
            State(run, "Edit").ShouldBe(RunStepState.Succeeded);
            Step(run, "Edit").Detail.ShouldBe(PretendSteps.Fine("Edit").Detail);
            State(run, "Check").ShouldBe(RunStepState.Cancelled);
            Step(run, "Check").Detail.ShouldStartWith(RunEdits.CancelledBeforeItStarted, Case.Sensitive);
            State(run, "Land").ShouldBe(RunStepState.Waiting);
            steps.CancelledAt.ShouldBeEmpty();

            await Cleared(coordinator, run.Id);
        });
    }

    [Fact]
    public async Task CancelAsync_WaitingAtAnApprove_CancelsTheGate()
    {
        await WithFreshStore(async store =>
        {
            var steps = new PretendSteps(PretendSteps.Fine);
            var pullRequests = new PretendPullRequests();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithWorkflows(ApproveList())
                .WithPullRequests(pullRequests)
                .Build();

            var started = await coordinator.StartAsync(Request());
            await WaitForApprove(store, started.Id);

            var result = await coordinator.CancelAsync(started.Id);
            var run = store.Find(started.Id)!;

            result!.Succeeded.ShouldBeTrue();
            run.State.ShouldBe(RunState.Cancelled);
            State(run, "Approve").ShouldBe(RunStepState.Cancelled);
            Step(run, "Approve").Detail.ShouldStartWith(RunEdits.CancelledByAPerson, Case.Sensitive);
            State(run, "Edit").ShouldBe(RunStepState.Waiting);
            steps.CancelledAt.ShouldBeEmpty();
            pullRequests.Closed.ShouldBe(("someone/some-repo", 50));

            await Cleared(coordinator, run.Id);
        });
    }

    [Fact]
    public async Task CancelAsync_DuringAStepAfterAnAnswer_EndsThatStepsAgent()
    {
        await WithFreshStore(async store =>
        {
            var steps = new WaitingSteps(store, "Edit");

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithWorkflows(ApproveList())
                .Build();

            var started = await coordinator.StartAsync(Request());
            await WaitForApprove(store, started.Id);

            var answer = await coordinator.AnswerAsync(started.Id, "Go ahead.");

            answer!.Succeeded.ShouldBeTrue();

            await steps.Waiting.WaitAsync(TestWaits.StuckAfter);

            var result = await coordinator.CancelAsync(started.Id);
            var run = store.Find(started.Id)!;

            result!.Succeeded.ShouldBeTrue();
            steps.Handed.IsCancellationRequested.ShouldBeTrue();
            State(run, "Approve").ShouldBe(RunStepState.Succeeded);
            State(run, "Edit").ShouldBe(RunStepState.Cancelled);
            Step(run, "Edit").Detail.ShouldStartWith(RunEdits.CancelledByAPerson, Case.Sensitive);
            steps.CancelledAt.ToArray().ShouldBe([3]);

            await Cleared(coordinator, run.Id);
        });
    }

    [Fact]
    public async Task CancelAsync_DuringPrepare_LetsTheCopyFinishThenCancelsBeforePlan()
    {
        // Git cut off part-way through the shared clone would still be running when the next run
        // takes the clone's gate.
        await WithFreshStore(async store =>
        {
            var steps = new PretendSteps(PretendSteps.Fine);
            var workspaces = new HeldWorkspaces();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithWorkspaces(workspaces)
                .Build();

            var started = await coordinator.StartAsync(Request());

            await workspaces.Creating.WaitAsync(TestWaits.StuckAfter);

            var cancelling = coordinator.CancelAsync(started.Id);

            workspaces.Handed.IsCancellationRequested.ShouldBeFalse();

            workspaces.Release();

            var result = await cancelling;
            var run = store.Find(started.Id)!;

            result!.Succeeded.ShouldBeTrue();
            run.State.ShouldBe(RunState.Cancelled);
            run.Steps[0].State.ShouldBe(RunStepState.Succeeded);
            State(run, "Plan").ShouldBe(RunStepState.Cancelled);
            Step(run, "Plan").Detail.ShouldBe(RunEdits.CancelledBeforeItStarted);
            run.Steps.Skip(2).ShouldAllBe(step => step.State == RunStepState.Waiting);
            steps.Ran.ShouldBeEmpty();
            steps.CancelledAt.ShouldBeEmpty();
            workspaces.Released.ShouldBeEmpty();

            await Cleared(coordinator, run.Id);
        });
    }

    [Fact]
    public async Task CancelAsync_CancelAlreadyUnderWay_RefusesTheSecond()
    {
        await WithFreshStore(async store =>
        {
            var steps = new WaitingSteps(store, "Edit");

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .Build();

            var started = await coordinator.StartAsync(Request());

            await steps.Waiting.WaitAsync(TestWaits.StuckAfter);

            var first = coordinator.CancelAsync(started.Id);
            var second = await coordinator.CancelAsync(started.Id);

            second.ShouldNotBeNull();
            second.Succeeded.ShouldBeFalse();
            second.Detail.ShouldContain(PersonActionResult.Busy.Detail, Case.Sensitive);

            (await first)!.Succeeded.ShouldBeTrue();
            steps.CancelledAt.ToArray().ShouldBe([2]);
            store.Find(started.Id)!.State.ShouldBe(RunState.Cancelled);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task CancelAsync_NoSuchRun_ReturnsNull()
    {
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .Build();

            (await coordinator.CancelAsync("nope")).ShouldBeNull();
        });
    }

    [Fact]
    public async Task CancelAsync_FinishedRun_Refused()
    {
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .Build();

            var run = FinishedRun();
            StoredRuns.AddWithMoves(store, run);

            var before = store.Moves(run.Id).Count;
            var result = await coordinator.CancelAsync(run.Id);

            result.ShouldNotBeNull();
            result.Succeeded.ShouldBeFalse();
            result.Detail.ShouldContain("already ended", Case.Sensitive);
            store.Find(run.Id)!.State.ShouldBe(RunState.Finished);

            // D6: refused, so no move.
            store.Moves(run.Id).Count.ShouldBe(before);
        });
    }

    [Fact]
    public async Task CancelAsync_StepFailsWhileTheCancelWaits_RefusedAndKeepsTheFailure()
    {
        // D6 as it happens: the cancel is under way, and the step it waits for ends by failing
        // rather than by being cancelled. That ending is what happened, so the cancel moves nothing.
        await WithFreshStore(async store =>
        {
            var events = new PretendEventHub();

            var steps = new CancellableSteps((step, token) =>
            {
                if (step != "Edit")
                {
                    return PretendSteps.Fine(step);
                }

                token.WaitHandle.WaitOne(TestWaits.StuckAfter);

                return new AgentStepResult { Succeeded = false, Detail = "The change step failed." };
            });

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithWorkflows(NoReviewList())
                .WithEvents(events)
                .Build();

            var started = await coordinator.StartAsync(Request());
            await WaitUntil(store, started.Id, run => State(run, "Edit") == RunStepState.Running);

            var result = await coordinator.CancelAsync(started.Id);

            result.ShouldNotBeNull();
            result.Succeeded.ShouldBeFalse();
            result.Detail.ShouldBe("This run ended by itself before it could be cancelled.");

            var ended = store.Find(started.Id)!;

            ended.State.ShouldBe(RunState.Failed);
            Tuples(store.Moves(started.Id))[^1].ShouldBe((2, RunStepState.Running, StepEvent.Fail, RunStepState.Failed));
            store.Moves(started.Id).ShouldNotContain(move => move.Event == StepEvent.Cancel);

            await Rested(store.AllWorkUnderWay());
        });
    }

    [Fact]
    public async Task CancelAsync_LandStarted_Refused()
    {
        // Publishing is short, and publishing half the work is worse than finishing it.
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .Build();

            var landing = RunBuilder.Usual().Build()
                .Succeeded(0, "Copied the repository and cut a branch.")
                .Succeeded(1, "Wrote a plan.")
                .Succeeded(2, "Made the change.")
                .Succeeded(3, "Reviewed the change: PASS.")
                .Succeeded(4, "The checks passed.")
                .Starting(5);

            StoredRuns.AddWithMoves(store, landing);

            var before = store.Moves(landing.Id).Count;
            var result = await coordinator.CancelAsync(landing.Id);

            result.ShouldNotBeNull();
            result.Succeeded.ShouldBeFalse();
            result.Detail.ShouldContain("publishing", Case.Sensitive);

            var after = store.Find(landing.Id)!;

            after.State.ShouldBe(RunState.Working);
            State(after, "Land").ShouldBe(RunStepState.Running);

            // D5: refused, so no move.
            store.Moves(landing.Id).Count.ShouldBe(before);
        });
    }

    [Fact]
    public async Task CancelAsync_ResumedLandWaitingAtItsTrial_CancelsAndClosesThePullRequest()
    {
        // A Land that started, failed and was retried waits while its trial runs, so it looks as it
        // did before it started: a cancel is accepted and closes the run's pull request.
        using var folder = WorkingCopy();

        var run = FailedLandAt(folder.Path) with
        {
            PullRequestNumber = 50,
            PullRequestUrl = "https://github.com/someone/some-repo/pull/50",
        };

        await WithFreshStore(async store =>
        {
            StoredRuns.AddWithMoves(store, run);

            var baseMerge = new HeldBaseMerge();
            var pullRequests = new PretendPullRequests();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithCommits(new PretendCommits())
                .WithPullRequests(pullRequests)
                .WithBaseMerge(baseMerge)
                .Build();

            (await coordinator.RetryAsync(run.Id))!.Succeeded.ShouldBeTrue();

            await baseMerge.Trying.WaitAsync(TestWaits.StuckAfter);

            State(store.Find(run.Id)!, "Land").ShouldBe(RunStepState.Waiting);

            var cancelling = coordinator.CancelAsync(run.Id);

            baseMerge.Release();

            var result = await cancelling;

            result!.Succeeded.ShouldBeTrue();
            pullRequests.Closed.ShouldBe(("someone/some-repo", 50));
            State(store.Find(run.Id)!, "Land").ShouldBe(RunStepState.Cancelled);

            await Cleared(coordinator, run.Id);
        });
    }

    [Fact]
    public async Task CancelAsync_ResumedLandWithAnUnrecordedPullRequest_FindsItByBranchAndClosesIt()
    {
        // gh failed after GitHub had opened the pull request, so its number was never written down.
        // A retry that went on would adopt it, so the cancel looks for it rather than leaving it open.
        var pullRequests = new PretendPullRequests
        {
            Found = new PullRequest(51, "https://github.com/someone/some-repo/pull/51"),
        };

        var cancelled = await CancelledAtResumedLand(pullRequests);

        pullRequests.FindAsked.ShouldBe(("someone/some-repo", "run/31-the-agent-steps-0badcafe"));
        pullRequests.Closed.ShouldBe(("someone/some-repo", 51));
        cancelled.PullRequestNumber.ShouldBe(51);
    }

    [Fact]
    public async Task CancelAsync_ResumedLandAndTheLookupRefused_CancelsAndSaysItCouldNotCheck()
    {
        // A cancel never refuses over GitHub: what could not be checked is said in words.
        var pullRequests = new PretendPullRequests { RefuseFind = "gh: could not reach GitHub" };

        var cancelled = await CancelledAtResumedLand(pullRequests);

        pullRequests.Closed.ShouldBeNull();
        cancelled.Steps[^1].State.ShouldBe(RunStepState.Cancelled);
        cancelled.Steps[^1].Detail.ShouldNotBeNull().ShouldContain("could not be checked", Case.Sensitive);
    }

    [Fact]
    public async Task CancelAsync_ResolveInFrontOfAResumedLand_FindsTheUnrecordedPullRequestAndClosesIt()
    {
        // The resumed Land's trial conflicts and puts a Resolve in front of it: a cancel there ends
        // the same run, so it looks for the pull request the failed Land never wrote down too.
        using var folder = WorkingCopy();

        var failed = FailedLandAt(folder.Path);
        var run = failed with { Steps = [.. failed.Steps.Where(step => step.Kind != RunStepKind.Review)] };

        await WithFreshStore(async store =>
        {
            StoredRuns.AddWithMoves(store, run);

            var steps = new WaitingSteps(store, "Resolve");
            var pullRequests = new PretendPullRequests
            {
                Found = new PullRequest(51, "https://github.com/someone/some-repo/pull/51"),
            };

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithCommits(new PretendCommits())
                .WithPullRequests(pullRequests)
                .WithBaseMerge(new PretendBaseMerge(["README.md"]))
                .Build();

            (await coordinator.RetryAsync(run.Id))!.Succeeded.ShouldBeTrue();

            await steps.Waiting.WaitAsync(TestWaits.StuckAfter);

            (await coordinator.CancelAsync(run.Id))!.Succeeded.ShouldBeTrue();

            pullRequests.Closed.ShouldBe(("someone/some-repo", 51));
            store.Find(run.Id)!.PullRequestNumber.ShouldBe(51);

            await Cleared(coordinator, run.Id);
        });
    }

    /// <summary>
    /// Retries a Land that started and failed holding no pull request number, and cancels it while
    /// its trial runs.
    /// </summary>
    /// <remarks>
    /// The run has no review step, so it never had a draft and the retry does not look for one:
    /// Land opened the pull request itself, and only the cancel can find it.
    /// </remarks>
    private async Task<Run> CancelledAtResumedLand(PretendPullRequests pullRequests)
    {
        using var folder = WorkingCopy();

        var failed = FailedLandAt(folder.Path);
        var run = failed with { Steps = [.. failed.Steps.Where(step => step.Kind != RunStepKind.Review)] };
        Run? cancelled = null;

        await WithFreshStore(async store =>
        {
            StoredRuns.AddWithMoves(store, run);

            var baseMerge = new HeldBaseMerge();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithCommits(new PretendCommits())
                .WithPullRequests(pullRequests)
                .WithBaseMerge(baseMerge)
                .Build();

            (await coordinator.RetryAsync(run.Id))!.Succeeded.ShouldBeTrue();

            await baseMerge.Trying.WaitAsync(TestWaits.StuckAfter);

            var cancelling = coordinator.CancelAsync(run.Id);

            baseMerge.Release();

            (await cancelling)!.Succeeded.ShouldBeTrue();

            cancelled = store.Find(run.Id)!;

            await Cleared(coordinator, run.Id);
        });

        return cancelled!;
    }

    /// <summary>
    /// Starts a run whose Edit waits on its token, and cancels it once Edit is under way.
    /// </summary>
    /// <returns>The run as stored after the cancel, and what the cancel said.</returns>
    private static async Task<(Run Run, PersonActionResult? Result)> CancelDuringEdit(
        WatchedRunStore store,
        RunCoordinator coordinator,
        WaitingSteps steps)
    {
        var started = await coordinator.StartAsync(Request());

        await steps.Waiting.WaitAsync(TestWaits.StuckAfter);

        var result = await coordinator.CancelAsync(started.Id);

        return (store.Find(started.Id)!, result);
    }

    [Fact]
    public async Task CancelAsync_WhileLockedFilesAreReadAtTheEndOfARound_LogsNoError()
    {
        await WithFreshStore(async store =>
        {
            var guard = new HeldLockedFilesRead();
            var factory = new RecordingLoggerFactory();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithWorkflows(NoReviewList())
                .WithCommits(new UnmeasurableCommits())
                .WithLockedFiles(guard)
                .WithLoggerFactory(factory)
                .Build();

            var started = await coordinator.StartAsync(Request());

            await guard.Started.WaitAsync(TestWaits.StuckAfter);

            (await coordinator.CancelAsync(started.Id))!.Succeeded.ShouldBeTrue();

            var cancelled = await WaitForEnd(store, started.Id);

            cancelled.State.ShouldBe(RunState.Cancelled);
            factory.Entries.ShouldNotContain(entry => entry.Level == LogLevel.Error);
        });
    }

    /// <summary>A folder that only looks like a working copy, for a test that never reads a branch.</summary>
    private static TempFolder WorkingCopy()
    {
        var folder = new TempFolder("kn-cancel-");
        File.WriteAllText(Path.Combine(folder.Path, ".git"), "gitdir: pretend");

        return folder;
    }

    /// <summary>A run whose Land started, failed and kept its starting point.</summary>
    private static Run FailedLandAt(string directory) =>
        (RunBuilder.Usual().Build() with
        {
            Directory = directory,
            Branch = "run/31-the-agent-steps-0badcafe",
            BaseBranch = "main",
            BaseCommit = PretendCommits.Head,
        })
            .Succeeded(0, "Copied the repository and cut a branch.")
            .Succeeded(1, "Wrote a plan.")
            .Succeeded(2, "Made the change.")
            .Succeeded(3, "Reviewed the change: PASS.")
            .Succeeded(4, "The checks passed.")
            .Failed(5, "The work could not be published: GitHub refused.")
            .WithStep(5, step => step with { StartedAt = DateTimeOffset.UtcNow, StartCommit = PretendCommits.Head });

    /// <summary>Commits whose size cannot be measured, so no draft opens before the round ends.</summary>
    private sealed class UnmeasurableCommits : DelegatingStepCommits
    {
        public UnmeasurableCommits() : base(new PretendCommits())
        {
        }

        public override Task<DiffSize> MeasureAsync(
            string directory, string from, string to, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("The size could not be measured.");
    }

    [Fact]
    public async Task CancelAsync_WhileAnAllowedVersionIsReadAtTheEndOfARound_CancelsWithoutCallingItUnreadable()
    {
        await WithFreshStore(async store =>
        {
            var guard = new HeldLockedFilesRead(atTheAllowedVersion: true);
            var factory = new RecordingLoggerFactory();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithWorkflows(NoReviewList())
                .WithCommits(new UnmeasurableCommits())
                .WithLockedFiles(guard)
                .WithLoggerFactory(factory)
                .Build();

            var started = await coordinator.StartAsync(Request());

            await guard.Started.WaitAsync(TestWaits.StuckAfter);

            (await coordinator.CancelAsync(started.Id))!.Succeeded.ShouldBeTrue();

            var cancelled = await WaitForEnd(store, started.Id);

            // A person's cancel is not a failure to read: the read stops rather than reporting the
            // file's allowed version unreadable or pausing without it.
            cancelled.State.ShouldBe(RunState.Cancelled);
            factory.Entries.ShouldNotContain(entry => entry.Level == LogLevel.Error);
            factory.Entries.ShouldNotContain(entry =>
                entry.Message.Contains("could not read the allowed version", StringComparison.Ordinal));
            factory.Entries.ShouldNotContain(entry =>
                entry.Message.Contains("could not read its locked files", StringComparison.Ordinal));
        });
    }

    /// <summary>
    /// A guard that waits inside its read until the run's token cancels it: the unallowed files'
    /// read, or, at the allowed version, the read of <c>CLAUDE.md</c>'s allowed version.
    /// </summary>
    private sealed class HeldLockedFilesRead(bool atTheAllowedVersion = false) : ILockedFilesGuard
    {
        private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Started => _started.Task;

        public Task<IReadOnlyList<string>> HeldAsync(
            string directory,
            Run run,
            string card,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<string>>([]);

        public async Task<AllowedVersion> AllowedVersionAsync(
            string directory,
            Run run,
            string path,
            CancellationToken cancellationToken = default)
        {
            if (atTheAllowedVersion)
            {
                await WaitForTheCancel(cancellationToken);
            }

            return new AllowedVersion(null, false);
        }

        public async Task<IReadOnlyList<string>> UnallowedAsync(
            string directory,
            Run run,
            string card,
            CancellationToken cancellationToken = default)
        {
            if (atTheAllowedVersion)
            {
                return ["CLAUDE.md"];
            }

            await WaitForTheCancel(cancellationToken);

            return [];
        }

        private async Task WaitForTheCancel(CancellationToken cancellationToken)
        {
            _started.TrySetResult();

            await Task.Delay(Timeout.Infinite, cancellationToken);
        }

        public Task RestoreAllowedAsync(
            string directory,
            Run run,
            IReadOnlyList<string> paths,
            CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task<IReadOnlyList<string>> HeldByAsync(
            string directory,
            string commit,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<string>>([]);

        public Task PutBackAsync(
            string directory,
            string revision,
            IReadOnlyList<string> paths,
            CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }

    /// <summary>
    /// A run stuck between two steps (C4) has no person's step to answer and is refused a Discard,
    /// so Cancel is its only way off the board, and the run board offers it on that rule.
    /// </summary>
    [Fact]
    public async Task CancelAsync_RunStuckBetweenSteps_EndsItSoItCanBeDiscarded()
    {
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .Build();

            var stuck = RunBuilder.Usual().Build().Succeeded(0, "Copied the repository and cut a branch.") with
            {
                Branch = "run/31-the-agent-steps-aaaaaaaa",
                Directory = Path.Combine(Path.GetTempPath(), "kn-discard-stuck"),
                BaseBranch = "main",
                BaseCommit = PretendCommits.Head,
            };

            StoredRuns.AddWithMoves(store, stuck);

            store.Find(stuck.Id)!.State.ShouldBe(RunState.Idle);
            (await coordinator.DiscardAsync(stuck.Id))!.Succeeded.ShouldBeFalse();

            (await coordinator.CancelAsync(stuck.Id))!.Succeeded.ShouldBeTrue();
            (await coordinator.DiscardAsync(stuck.Id))!.Succeeded.ShouldBeTrue();
            store.Find(stuck.Id).ShouldBeNull();

            await Rested(store.AllWorkUnderWay());
        });
    }

    [Fact]
    public async Task CancelAsync_BetweenTwoSteps_RecordsCancelFromWaiting()
    {
        // D2: charged to the step the run was about to take.
        await WithFreshStore(async store =>
        {
            var steps = new FinishingSteps("Edit");

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithWorkflows(NoReviewList())
                .Build();

            var started = await coordinator.StartAsync(Request());

            await steps.AgentFinished.WaitAsync(TestWaits.StuckAfter);

            var result = await coordinator.CancelAsync(started.Id);
            var run = store.Find(started.Id)!;

            result!.Succeeded.ShouldBeTrue();
            Step(run, "Check").Detail.ShouldStartWith(RunEdits.CancelledBeforeItStarted, Case.Sensitive);
            Tuples(store.Moves(run.Id))[^1].ShouldBe((3, RunStepState.Waiting, StepEvent.Cancel, RunStepState.Cancelled));

            await Cleared(coordinator, run.Id);
        });
    }

    [Fact]
    public async Task CancelAsync_WaitingAtAnApprove_RecordsCancelFromWaiting()
    {
        // D3: reaching the gate recorded a time, so the sentence says it had begun.
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithWorkflows(ApproveList())
                .Build();

            var started = await coordinator.StartAsync(Request());
            await WaitForApprove(store, started.Id);

            var result = await coordinator.CancelAsync(started.Id);
            var run = store.Find(started.Id)!;

            result!.Succeeded.ShouldBeTrue();
            Step(run, "Approve").Detail.ShouldStartWith(RunEdits.CancelledByAPerson, Case.Sensitive);
            Tuples(store.Moves(run.Id))[^1].ShouldBe((2, RunStepState.Waiting, StepEvent.Cancel, RunStepState.Cancelled));

            await Cleared(coordinator, run.Id);
        });
    }

    [Fact]
    public async Task CancelAsync_QueuedRun_NeverStartsIt()
    {
        await WithFreshStore(async store =>
        {
            var steps = new HeldSteps("Plan");
            var events = new PretendEventHub();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithRunOptions(Limit(1))
                .WithEvents(events)
                .Build();

            var first = await coordinator.StartAsync(Request());
            await steps.Holding.WaitAsync(TestWaits.StuckAfter);

            var second = await coordinator.StartAsync(Request());

            var result = await coordinator.CancelAsync(second.Id);

            result.ShouldNotBeNull();
            result.Succeeded.ShouldBeTrue();

            var cancelled = store.Find(second.Id)!;

            // D7: cancelled from waiting, before Prepare began.
            cancelled.State.ShouldBe(RunState.Cancelled);
            cancelled.Steps[0].State.ShouldBe(RunStepState.Cancelled);
            cancelled.Steps[0].Detail.ShouldBe(RunEdits.CancelledBeforeItStarted);
            Tuples(store.Moves(second.Id)).ShouldHaveSingleItem().ShouldBe((0, RunStepState.Waiting, StepEvent.Cancel, RunStepState.Cancelled));
            steps.RanFor.ShouldNotContain(second.Id);

            steps.Release();
            await WaitForEnd(store, first.Id);
            await WaitUntilNoPassUnderWay(coordinator);

            // Cancelled, not waiting: the first run ending has nobody to hand its slot to.
            store.Find(second.Id)!.State.ShouldBe(RunState.Cancelled);
            store.Moves(second.Id).ShouldNotContain(move => move.Event == StepEvent.Start);
            steps.RanFor.ShouldNotContain(second.Id);

            await EndedAndDiscarded(coordinator, store, first.Id, second.Id);
        });
    }

    [Fact]
    public async Task CancelAsync_WorkStillRunningAfterTheWait_AnswersAtOnceAndCancelsLater()
    {
        // The work a cancel waits for can take minutes, so the request answers within CancelWait and
        // the cancel finishes in the background, ending the run just as a waited cancel would.
        await WithFreshStore(async store =>
        {
            var clock = new FakeTimeProvider();
            var steps = new PretendSteps(PretendSteps.Fine);
            var workspaces = new HeldWorkspaces();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithWorkspaces(workspaces)
                .WithTime(clock)
                .Build();

            var started = await coordinator.StartAsync(Request());

            await workspaces.Creating.WaitAsync(TestWaits.StuckAfter);

            var cancelling = coordinator.CancelAsync(started.Id);

            // Past the wait while the copy is still being made: the request answers, the cancel goes on.
            clock.Advance(TimeSpan.FromSeconds(11));

            // Real time, so a request that waits on the held work fails here rather than hanging.
            var result = await cancelling.WaitAsync(TestWaits.StuckAfter);

            result.ShouldNotBeNull();
            result.Succeeded.ShouldBeTrue();
            result.StillStopping.ShouldBeTrue();
            result.Detail.ShouldContain("being cancelled", Case.Sensitive);
            store.Find(started.Id)!.State.ShouldNotBe(RunState.Cancelled);

            workspaces.Release();

            var run = await WaitUntil(store, started.Id, current => current.State == RunState.Cancelled);

            run.Steps[0].State.ShouldBe(RunStepState.Succeeded);
            State(run, "Plan").ShouldBe(RunStepState.Cancelled);
            Step(run, "Plan").Detail.ShouldBe(RunEdits.CancelledBeforeItStarted);
            steps.Ran.ShouldBeEmpty();
            run.Steps.Skip(2).ShouldAllBe(step => step.State == RunStepState.Waiting);
            steps.CancelledAt.ShouldBeEmpty();
            workspaces.Released.ShouldBeEmpty();
            Tuples(store.Moves(run.Id))[^1].ShouldBe((1, RunStepState.Waiting, StepEvent.Cancel, RunStepState.Cancelled));

            await Cleared(coordinator, run.Id);
        });
    }

    [Fact]
    public async Task CancelAsync_WhileACancelIsFinishing_RefusesTheSecond()
    {
        // The writer guard is held by the background cancel, so a second press is refused as busy
        // and the run records exactly one Cancel move.
        await WithFreshStore(async store =>
        {
            var clock = new FakeTimeProvider();
            var workspaces = new HeldWorkspaces();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithWorkspaces(workspaces)
                .WithTime(clock)
                .Build();

            var started = await coordinator.StartAsync(Request());

            await workspaces.Creating.WaitAsync(TestWaits.StuckAfter);

            var cancelling = coordinator.CancelAsync(started.Id);

            clock.Advance(TimeSpan.FromSeconds(11));
            (await cancelling.WaitAsync(TestWaits.StuckAfter))!.StillStopping.ShouldBeTrue();

            // Real time: a second cancel let through would wait on the held work for ever.
            var second = await coordinator.CancelAsync(started.Id).WaitAsync(TestWaits.StuckAfter);

            second.ShouldNotBeNull();
            second.Succeeded.ShouldBeFalse();
            second.Detail.ShouldContain(PersonActionResult.Busy.Detail, Case.Sensitive);

            workspaces.Release();

            var run = await WaitUntil(store, started.Id, current => current.State == RunState.Cancelled);

            store.Moves(run.Id).Count(move => move.Event == StepEvent.Cancel).ShouldBe(1);

            await Cleared(coordinator, run.Id);
        });
    }

    [Fact]
    public async Task RetryAsync_WhileACancelIsFinishing_Refuses()
    {
        await WithFreshStore(async store =>
        {
            var clock = new FakeTimeProvider();
            var workspaces = new HeldWorkspaces();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithWorkspaces(workspaces)
                .WithTime(clock)
                .Build();

            var started = await coordinator.StartAsync(Request());

            await workspaces.Creating.WaitAsync(TestWaits.StuckAfter);

            var cancelling = coordinator.CancelAsync(started.Id);

            clock.Advance(TimeSpan.FromSeconds(11));
            (await cancelling.WaitAsync(TestWaits.StuckAfter))!.StillStopping.ShouldBeTrue();

            var retry = await coordinator.RetryAsync(started.Id).WaitAsync(TestWaits.StuckAfter);

            retry.ShouldNotBeNull();
            retry.Succeeded.ShouldBeFalse();
            retry.Detail.ShouldContain(PersonActionResult.Busy.Detail, Case.Sensitive);

            workspaces.Release();

            await WaitUntil(store, started.Id, current => current.State == RunState.Cancelled);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task CancelAsync_DraftCannotBeClosedInTime_StillCancels()
    {
        // A close that hangs is ended by the record limit and said in words, and the run is still
        // cancelled: GitHub must never leave a run half-cancelled.
        await WithFreshStore(async store =>
        {
            var clock = new FakeTimeProvider();
            var closing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var closes = 0;
            var steps = new WaitingSteps(store, "Edit");

            var pullRequests = new PretendPullRequests
            {
                // Only the cancel's own close is held; the discard after it must be able to finish.
                WhenClosing = async token =>
                {
                    if (Interlocked.Increment(ref closes) > 1)
                    {
                        return;
                    }

                    closing.TrySetResult();
                    await Task.Delay(Timeout.Infinite, token);
                },
            };

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithWorkflows(new ListSource(WorkflowStepsBuilder.OfKinds(
                    RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Review, RunStepKind.Edit, RunStepKind.Land)))
                .WithPullRequests(pullRequests)
                .WithTime(clock)
                .Build();

            var started = await coordinator.StartAsync(Request());

            await steps.Waiting.WaitAsync(TestWaits.StuckAfter);

            _ = coordinator.CancelAsync(started.Id);

            await closing.Task.WaitAsync(TestWaits.StuckAfter);

            // Past the record limit: the close gives up and the cancel is recorded with its sentence.
            clock.Advance(TimeSpan.FromMinutes(11));

            var run = await WaitUntil(store, started.Id, current => current.State == RunState.Cancelled);

            Step(run, "Edit").Detail.ShouldNotBeNull().ShouldContain("close it on GitHub", Case.Sensitive);

            await Cleared(coordinator, run.Id);
        });
    }
}
