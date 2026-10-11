using System.Collections.Concurrent;
using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.GitHub;
using KnowledgeNetwork.Orchestration.Power;
using KnowledgeNetwork.Orchestration.Processes;
using KnowledgeNetwork.Orchestration.Runs;
using KnowledgeNetwork.Orchestration.Workspaces;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace KnowledgeNetwork.Orchestration.Tests;

public sealed partial class RunCoordinatorTests
{
    [Fact]
    public async Task CancelAsync_PausedRun_CancelsFromPausedAndClosesTheDraft()
    {
        // A paused run is still live, so Cancel ends it as any other cancel does (D8): the draft closes.
        await WithFreshStore(async store =>
        {
            var steps = FlaggingOnce();
            var pullRequests = new PretendPullRequests();

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), new DefaultWorkflowSource(), pullRequests: pullRequests);

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide" && step.StartedAt is not null));

            Assert.True((await coordinator.AnswerAsync(started.Id, "", DecideAnswer.Pause))!.Succeeded);
            Assert.Equal(RunState.Paused, store.Find(started.Id)!.State);

            var decideAt = waiting.Steps.ToList().FindIndex(step => step.Name == "Decide");
            var result = await coordinator.CancelAsync(started.Id);
            var run = store.Find(started.Id)!;

            Assert.True(result!.Succeeded);
            Assert.Equal(RunState.Cancelled, run.State);
            Assert.Equal(
                (decideAt, RunStepState.Paused, StepEvent.Cancel, RunStepState.Cancelled),
                Tuples(store.Moves(run.Id))[^1]);
            Assert.NotNull(pullRequests.Closed);

            await coordinator.DiscardAsync(run.Id);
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

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), new PretendLanding(),
                workspaces, new DefaultWorkflowSource(), events: events, pullRequests: pullRequests);

            var started = await coordinator.StartAsync(Request());
            await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide" && step.StartedAt is not null));

            var result = await coordinator.CancelAsync(started.Id);

            Assert.NotNull(result);
            Assert.True(result.Succeeded);

            var cancelled = store.Find(started.Id)!;

            Assert.Equal(RunState.Cancelled, cancelled.State);
            Assert.Equal(RunStepState.Cancelled, State(cancelled, "Decide"));
            Assert.Empty(steps.CancelledAt);
            Assert.Empty(workspaces.Released);
            Assert.Equal(("someone/some-repo", 50), pullRequests.Closed);
            Assert.Contains(started.Id, events.Closed);

            // Nothing answers a cancelled decision afterwards.
            var answer = await coordinator.AnswerAsync(started.Id, "Go on.", DecideAnswer.ContinueWithFeedback);

            Assert.NotNull(answer);
            Assert.False(answer.Succeeded);

            await coordinator.DiscardAsync(started.Id);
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

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), landing, workspaces,
                new DefaultWorkflowSource(), events: events);

            var (run, result) = await CancelDuringEdit(store, coordinator, steps);

            Assert.NotNull(result);
            Assert.True(result.Succeeded);

            Assert.Equal(RunState.Cancelled, run.State);
            Assert.NotNull(run.FinishedAt);
            Assert.Equal(RunStepState.Succeeded, State(run, "Plan"));
            Assert.Equal(RunStepState.Cancelled, State(run, "Edit"));
            Assert.Equal(RunEdits.CancelledByAPerson, Step(run, "Edit").Detail);
            Assert.Equal(RunStepState.Waiting, State(run, "Review"));
            Assert.Equal(RunStepState.Waiting, State(run, "Check"));
            Assert.Equal(RunStepState.Waiting, State(run, "Land"));

            Assert.False(landing.WasAsked);
            Assert.Empty(workspaces.Released);
            Assert.Contains(run.Id, events.Closed);

            // D1: the cancel is the last move, and its commit is where the attempt ended.
            Assert.Equal(
                (2, RunStepState.Running, StepEvent.Cancel, RunStepState.Cancelled),
                Tuples(store.Moves(run.Id))[^1]);
            Assert.Equal(WaitingSteps.CancelCommit, store.Moves(run.Id)[^1].BranchCommit);

            await coordinator.DiscardAsync(run.Id);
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

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), new PretendLanding(), new PretendWorkspaces(),
                new DefaultWorkflowSource());

            var (run, _) = await CancelDuringEdit(store, coordinator, steps);

            Assert.True(steps.Handed.IsCancellationRequested);
            Assert.True(steps.Rested);

            await coordinator.DiscardAsync(run.Id);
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

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), new PretendLanding(), new PretendWorkspaces(),
                new DefaultWorkflowSource());

            var (run, _) = await CancelDuringEdit(store, coordinator, steps);

            Assert.Equal(RunStepState.Running, steps.StoredWhileUnwinding);
            Assert.True(steps.RestedWhenAskedToRecord);
            Assert.Equal(RunStepState.Cancelled, State(run, "Edit"));

            await coordinator.DiscardAsync(run.Id);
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

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), new PretendLanding(), new PretendWorkspaces(),
                new DefaultWorkflowSource());

            var (run, _) = await CancelDuringEdit(store, coordinator, steps);

            Assert.Equal([2], steps.CancelledAt.ToArray());
            Assert.Equal(RunStepState.Running, steps.StoredWhenAskedToRecord);
            Assert.Equal(WaitingSteps.CancelCommit, Step(run, "Edit").Commit);

            await coordinator.DiscardAsync(run.Id);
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

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), new PretendLanding(), new PretendWorkspaces(),
                new DefaultWorkflowSource(), reporter);

            var (run, _) = await CancelDuringEdit(store, coordinator, steps);

            Assert.Equal([RunMoment.Started], reporter.Told);

            await coordinator.DiscardAsync(run.Id);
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

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), new PretendLanding(), new PretendWorkspaces(),
                new ListSource(AgentStepRunnerTests.Kinds(
                    RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Review, RunStepKind.Edit, RunStepKind.Land)),
                pullRequests: pullRequests);

            var (run, _) = await CancelDuringEdit(store, coordinator, steps);

            Assert.Equal(("someone/some-repo", 50), pullRequests.Closed);
            Assert.DoesNotContain("ready", pullRequests.Calls);
            Assert.Equal(RunStepState.Cancelled, State(run, "Edit"));
            Assert.Contains("The draft pull request was closed.", Step(run, "Edit").Detail);

            await coordinator.DiscardAsync(run.Id);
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

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), new PretendLanding(), new PretendWorkspaces(),
                new ListSource(AgentStepRunnerTests.Kinds(
                    RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Review, RunStepKind.Edit, RunStepKind.Land)),
                pullRequests: pullRequests);

            var started = await coordinator.StartAsync(Request());

            await opening.Task.WaitAsync(TimeSpan.FromSeconds(10));

            // Cancels the run's token before it returns, then waits for the work.
            var cancelling = coordinator.CancelAsync(started.Id);

            Assert.False(pullRequests.OpenedWith.IsCancellationRequested);

            release.SetResult();

            var result = await cancelling;
            var run = store.Find(started.Id)!;

            Assert.True(result!.Succeeded);
            Assert.Equal(50, run.PullRequestNumber);
            Assert.Equal(("someone/some-repo", 50), pullRequests.Closed);
            Assert.Equal(RunStepState.Succeeded, State(run, "Plan"));
            Assert.Equal(RunStepState.Cancelled, State(run, "Review"));
            Assert.StartsWith(RunEdits.CancelledBeforeItStarted, Step(run, "Review").Detail);
            Assert.Empty(steps.CancelledAt);

            await coordinator.DiscardAsync(run.Id);
        });
    }

    [Fact]
    public async Task CancelAsync_AfterTheAgentFinished_KeepsTheStepsResultAndCancelsTheNextStep()
    {
        await WithFreshStore(async store =>
        {
            var steps = new FinishingSteps("Edit");

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), new PretendLanding(), new PretendWorkspaces(),
                new ListSource(AgentStepRunnerTests.Kinds(
                    RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Edit, RunStepKind.Check, RunStepKind.Land)));

            var started = await coordinator.StartAsync(Request());

            await steps.AgentFinished.WaitAsync(TimeSpan.FromSeconds(10));

            var result = await coordinator.CancelAsync(started.Id);
            var run = store.Find(started.Id)!;

            Assert.True(result!.Succeeded);
            Assert.False(steps.StoppingCancelled);
            Assert.Equal(RunState.Cancelled, run.State);
            Assert.Equal(RunStepState.Succeeded, State(run, "Edit"));
            Assert.Equal(PretendSteps.Fine("Edit").Detail, Step(run, "Edit").Detail);
            Assert.Equal(RunStepState.Cancelled, State(run, "Check"));
            Assert.Equal(RunEdits.CancelledBeforeItStarted, Step(run, "Check").Detail);
            Assert.Equal(RunStepState.Waiting, State(run, "Land"));
            Assert.Empty(steps.CancelledAt);

            await coordinator.DiscardAsync(run.Id);
        });
    }

    [Fact]
    public async Task CancelAsync_WaitingAtAnApprove_CancelsTheGate()
    {
        await WithFreshStore(async store =>
        {
            var steps = new PretendSteps(PretendSteps.Fine);
            var pullRequests = new PretendPullRequests();

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), new PretendLanding(), new PretendWorkspaces(),
                ApproveList(), pullRequests: pullRequests);

            var started = await coordinator.StartAsync(Request());
            await WaitUntil(store, started.Id, run => Step(run, "Approve").StartedAt is not null);

            var result = await coordinator.CancelAsync(started.Id);
            var run = store.Find(started.Id)!;

            Assert.True(result!.Succeeded);
            Assert.Equal(RunState.Cancelled, run.State);
            Assert.Equal(RunStepState.Cancelled, State(run, "Approve"));
            Assert.StartsWith(RunEdits.CancelledByAPerson, Step(run, "Approve").Detail);
            Assert.Equal(RunStepState.Waiting, State(run, "Edit"));
            Assert.Empty(steps.CancelledAt);
            Assert.Equal(("someone/some-repo", 50), pullRequests.Closed);

            await coordinator.DiscardAsync(run.Id);
        });
    }

    [Fact]
    public async Task CancelAsync_DuringAStepAfterAnAnswer_EndsThatStepsAgent()
    {
        await WithFreshStore(async store =>
        {
            var steps = new WaitingSteps(store, "Edit");

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), new PretendLanding(), new PretendWorkspaces(),
                ApproveList());

            var started = await coordinator.StartAsync(Request());
            await WaitUntil(store, started.Id, run => Step(run, "Approve").StartedAt is not null);

            var answer = await coordinator.AnswerAsync(started.Id, "Go ahead.");

            Assert.True(answer!.Succeeded);

            await steps.Waiting.WaitAsync(TimeSpan.FromSeconds(10));

            var result = await coordinator.CancelAsync(started.Id);
            var run = store.Find(started.Id)!;

            Assert.True(result!.Succeeded);
            Assert.True(steps.Handed.IsCancellationRequested);
            Assert.Equal(RunStepState.Succeeded, State(run, "Approve"));
            Assert.Equal(RunStepState.Cancelled, State(run, "Edit"));
            Assert.StartsWith(RunEdits.CancelledByAPerson, Step(run, "Edit").Detail);
            Assert.Equal([3], steps.CancelledAt.ToArray());

            await coordinator.DiscardAsync(run.Id);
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

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), new PretendLanding(), workspaces,
                new DefaultWorkflowSource());

            var started = await coordinator.StartAsync(Request());

            await workspaces.Creating.WaitAsync(TimeSpan.FromSeconds(10));

            var cancelling = coordinator.CancelAsync(started.Id);

            Assert.False(workspaces.Handed.IsCancellationRequested);

            workspaces.Release();

            var result = await cancelling;
            var run = store.Find(started.Id)!;

            Assert.True(result!.Succeeded);
            Assert.Equal(RunState.Cancelled, run.State);
            Assert.Equal(RunStepState.Succeeded, run.Steps[0].State);
            Assert.Equal(RunStepState.Cancelled, State(run, "Plan"));
            Assert.Equal(RunEdits.CancelledBeforeItStarted, Step(run, "Plan").Detail);
            Assert.All(run.Steps.Skip(2), step => Assert.Equal(RunStepState.Waiting, step.State));
            Assert.Empty(steps.Ran);
            Assert.Empty(steps.CancelledAt);
            Assert.Empty(workspaces.Released);

            await coordinator.DiscardAsync(run.Id);
        });
    }

    [Fact]
    public async Task CancelAsync_CancelAlreadyUnderWay_RefusesTheSecond()
    {
        await WithFreshStore(async store =>
        {
            var steps = new WaitingSteps(store, "Edit");

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), new PretendLanding(), new PretendWorkspaces(),
                new DefaultWorkflowSource());

            var started = await coordinator.StartAsync(Request());

            await steps.Waiting.WaitAsync(TimeSpan.FromSeconds(10));

            var first = coordinator.CancelAsync(started.Id);
            var second = await coordinator.CancelAsync(started.Id);

            Assert.NotNull(second);
            Assert.False(second.Succeeded);
            Assert.Contains("already being answered or cancelled", second.Detail);

            Assert.True((await first)!.Succeeded);
            Assert.Equal([2], steps.CancelledAt.ToArray());
            Assert.Equal(RunState.Cancelled, store.Find(started.Id)!.State);

            await coordinator.DiscardAsync(started.Id);
        });
    }

    [Fact]
    public async Task CancelAsync_NoSuchRun_ReturnsNull()
    {
        await WithFreshStore(async store =>
        {
            using var coordinator = NewCoordinator(store);

            Assert.Null(await coordinator.CancelAsync("nope"));
        });
    }

    [Fact]
    public async Task CancelAsync_FinishedRun_Refused()
    {
        await WithFreshStore(async store =>
        {
            using var coordinator = NewCoordinator(store);

            var run = FinishedRun();
            StoredRuns.AddWithMoves(store, run);

            var before = store.Moves(run.Id).Count;
            var result = await coordinator.CancelAsync(run.Id);

            Assert.NotNull(result);
            Assert.False(result.Succeeded);
            Assert.Contains("already ended", result.Detail);
            Assert.Equal(RunState.Finished, store.Find(run.Id)!.State);

            // D6: refused, so no move.
            Assert.Equal(before, store.Moves(run.Id).Count);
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

                token.WaitHandle.WaitOne(TimeSpan.FromSeconds(10));

                return new AgentStepResult { Succeeded = false, Detail = "The change step failed." };
            });

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), NoReviewList(), events: events);

            var started = await coordinator.StartAsync(Request());
            await WaitUntil(store, started.Id, run => State(run, "Edit") == RunStepState.Running);

            var result = await coordinator.CancelAsync(started.Id);

            Assert.NotNull(result);
            Assert.False(result.Succeeded);
            Assert.Equal("This run ended by itself before it could be cancelled.", result.Detail);

            var ended = store.Find(started.Id)!;

            Assert.Equal(RunState.Failed, ended.State);
            Assert.Equal(
                (2, RunStepState.Running, StepEvent.Fail, RunStepState.Failed), Tuples(store.Moves(started.Id))[^1]);
            Assert.DoesNotContain(store.Moves(started.Id), move => move.Event == StepEvent.Cancel);
        });
    }

    [Fact]
    public async Task CancelAsync_LandStarted_Refused()
    {
        // Publishing is short, and publishing half the work is worse than finishing it.
        await WithFreshStore(async store =>
        {
            using var coordinator = NewCoordinator(store);

            var landing = NewStoredRun()
                .Succeeded(0, "Copied the repository and cut a branch.")
                .Succeeded(1, "Wrote a plan.")
                .Succeeded(2, "Made the change.")
                .Succeeded(3, "Reviewed the change: PASS.")
                .Succeeded(4, "The checks passed.")
                .Starting(5);

            StoredRuns.AddWithMoves(store, landing);

            var before = store.Moves(landing.Id).Count;
            var result = await coordinator.CancelAsync(landing.Id);

            Assert.NotNull(result);
            Assert.False(result.Succeeded);
            Assert.Contains("publishing", result.Detail);

            var after = store.Find(landing.Id)!;

            Assert.Equal(RunState.Working, after.State);
            Assert.Equal(RunStepState.Running, State(after, "Land"));

            // D5: refused, so no move.
            Assert.Equal(before, store.Moves(landing.Id).Count);
        });
    }

    [NeedsGitFact]
    public async Task CancelAsync_ResumedLandWaitingAtItsTrial_CancelsAndClosesThePullRequest()
    {
        // A Land that started, failed and was retried waits while its trial runs, so it looks as it
        // did before it started: a cancel is accepted and closes the run's pull request.
        using var repository = await TempRepository.NewAsync();

        var start = await RevAsync(repository, "HEAD");
        var run = FailedLand(repository, start) with
        {
            PullRequestNumber = 50,
            PullRequestUrl = "https://github.com/someone/some-repo/pull/50",
        };

        await WithFreshStore(async store =>
        {
            StoredRuns.AddWithMoves(store, run);

            var baseMerge = new HeldBaseMerge();
            var pullRequests = new PretendPullRequests();

            using var coordinator = Coordinated(
                store, new PretendSteps(PretendSteps.Fine), new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), new DefaultWorkflowSource(),
                commits: repository.Commits, baseMerge: baseMerge, pullRequests: pullRequests);

            Assert.True((await coordinator.RetryAsync(run.Id))!.Succeeded);

            await baseMerge.Trying.WaitAsync(TimeSpan.FromSeconds(10));

            Assert.Equal(RunStepState.Waiting, State(store.Find(run.Id)!, "Land"));

            var cancelling = coordinator.CancelAsync(run.Id);

            baseMerge.Release();

            var result = await cancelling;

            Assert.True(result!.Succeeded);
            Assert.Equal(("someone/some-repo", 50), pullRequests.Closed);
            Assert.Equal(RunStepState.Cancelled, State(store.Find(run.Id)!, "Land"));

            await Cleared(coordinator, run.Id);
        });
    }

    [NeedsGitFact]
    public async Task CancelAsync_ResumedLandWithAnUnrecordedPullRequest_FindsItByBranchAndClosesIt()
    {
        // gh failed after GitHub had opened the pull request, so its number was never written down.
        // A retry that went on would adopt it, so the cancel looks for it rather than leaving it open.
        var pullRequests = new PretendPullRequests
        {
            Found = new PullRequest(51, "https://github.com/someone/some-repo/pull/51"),
        };

        var cancelled = await CancelledAtResumedLand(pullRequests);

        Assert.Equal(("someone/some-repo", "run/31-the-agent-steps-0badcafe"), pullRequests.FindAsked);
        Assert.Equal(("someone/some-repo", 51), pullRequests.Closed);
        Assert.Equal(51, cancelled.PullRequestNumber);
    }

    [NeedsGitFact]
    public async Task CancelAsync_ResumedLandAndTheLookupRefused_CancelsAndSaysItCouldNotCheck()
    {
        // A cancel never refuses over GitHub: what could not be checked is said in words.
        var pullRequests = new PretendPullRequests { RefuseFind = "gh: could not reach GitHub" };

        var cancelled = await CancelledAtResumedLand(pullRequests);

        Assert.Null(pullRequests.Closed);
        Assert.Equal(RunStepState.Cancelled, cancelled.Steps[^1].State);
        Assert.Contains("could not be checked", cancelled.Steps[^1].Detail);
    }

    [NeedsGitFact]
    public async Task CancelAsync_ResolveInFrontOfAResumedLand_FindsTheUnrecordedPullRequestAndClosesIt()
    {
        // The resumed Land's trial conflicts and puts a Resolve in front of it: a cancel there ends
        // the same run, so it looks for the pull request the failed Land never wrote down too.
        using var repository = await TempRepository.NewAsync();

        var start = await RevAsync(repository, "HEAD");
        var failed = FailedLand(repository, start);
        var run = failed with { Steps = [.. failed.Steps.Where(step => step.Kind != RunStepKind.Review)] };

        await WithFreshStore(async store =>
        {
            StoredRuns.AddWithMoves(store, run);

            var steps = new WaitingSteps(store, "Resolve");
            var pullRequests = new PretendPullRequests
            {
                Found = new PullRequest(51, "https://github.com/someone/some-repo/pull/51"),
            };

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), new DefaultWorkflowSource(),
                commits: repository.Commits, baseMerge: new PretendBaseMerge(["README.md"]),
                pullRequests: pullRequests);

            Assert.True((await coordinator.RetryAsync(run.Id))!.Succeeded);

            await steps.Waiting.WaitAsync(TimeSpan.FromSeconds(10));

            Assert.True((await coordinator.CancelAsync(run.Id))!.Succeeded);

            Assert.Equal(("someone/some-repo", 51), pullRequests.Closed);
            Assert.Equal(51, store.Find(run.Id)!.PullRequestNumber);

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
        using var repository = await TempRepository.NewAsync();

        var start = await RevAsync(repository, "HEAD");
        var failed = FailedLand(repository, start);
        var run = failed with { Steps = [.. failed.Steps.Where(step => step.Kind != RunStepKind.Review)] };
        Run? cancelled = null;

        await WithFreshStore(async store =>
        {
            StoredRuns.AddWithMoves(store, run);

            var baseMerge = new HeldBaseMerge();

            using var coordinator = Coordinated(
                store, new PretendSteps(PretendSteps.Fine), new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), new DefaultWorkflowSource(),
                commits: repository.Commits, baseMerge: baseMerge, pullRequests: pullRequests);

            Assert.True((await coordinator.RetryAsync(run.Id))!.Succeeded);

            await baseMerge.Trying.WaitAsync(TimeSpan.FromSeconds(10));

            var cancelling = coordinator.CancelAsync(run.Id);

            baseMerge.Release();

            Assert.True((await cancelling)!.Succeeded);

            cancelled = store.Find(run.Id)!;

            await Cleared(coordinator, run.Id);
        });

        return cancelled!;
    }

    /// <summary>
    /// Starts a run whose Edit waits on its token, and cancels it once Edit is under way.
    /// </summary>
    /// <returns>The run as stored after the cancel, and what the cancel said.</returns>
    private static async Task<(Run Run, CancelResult? Result)> CancelDuringEdit(
        SqliteRunStore store,
        RunCoordinator coordinator,
        WaitingSteps steps)
    {
        var started = await coordinator.StartAsync(Request());

        await steps.Waiting.WaitAsync(TimeSpan.FromSeconds(10));

        var result = await coordinator.CancelAsync(started.Id);

        return (store.Find(started.Id)!, result);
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
            using var coordinator = NewCoordinator(store);

            var stuck = NewStoredRun().Succeeded(0, "Copied the repository and cut a branch.") with
            {
                Branch = "run/31-the-agent-steps-aaaaaaaa",
                Directory = Path.Combine(Path.GetTempPath(), "kn-discard-stuck"),
                BaseBranch = "main",
                BaseCommit = PretendCommits.Head,
            };

            StoredRuns.AddWithMoves(store, stuck);

            Assert.Equal(RunState.Idle, store.Find(stuck.Id)!.State);
            Assert.False((await coordinator.DiscardAsync(stuck.Id))!.Succeeded);

            Assert.True((await coordinator.CancelAsync(stuck.Id))!.Succeeded);
            Assert.True((await coordinator.DiscardAsync(stuck.Id))!.Succeeded);
            Assert.Null(store.Find(stuck.Id));
        });
    }

    [Fact]
    public async Task CancelAsync_BetweenTwoSteps_RecordsCancelFromWaiting()
    {
        // D2: charged to the step the run was about to take.
        await WithFreshStore(async store =>
        {
            var steps = new FinishingSteps("Edit");

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), new PretendLanding(), new PretendWorkspaces(), NoReviewList());

            var started = await coordinator.StartAsync(Request());

            await steps.AgentFinished.WaitAsync(TimeSpan.FromSeconds(10));

            var result = await coordinator.CancelAsync(started.Id);
            var run = store.Find(started.Id)!;

            Assert.True(result!.Succeeded);
            Assert.Equal(RunEdits.CancelledBeforeItStarted, Step(run, "Check").Detail);
            Assert.Equal(
                (3, RunStepState.Waiting, StepEvent.Cancel, RunStepState.Cancelled),
                Tuples(store.Moves(run.Id))[^1]);

            await coordinator.DiscardAsync(run.Id);
        });
    }

    [Fact]
    public async Task CancelAsync_WaitingAtAnApprove_RecordsCancelFromWaiting()
    {
        // D3: reaching the gate recorded a time, so the sentence says it had begun.
        await WithFreshStore(async store =>
        {
            using var coordinator = Coordinated(
                store, new PretendSteps(PretendSteps.Fine), new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), ApproveList());

            var started = await coordinator.StartAsync(Request());
            await WaitUntil(store, started.Id, run => Step(run, "Approve").StartedAt is not null);

            var result = await coordinator.CancelAsync(started.Id);
            var run = store.Find(started.Id)!;

            Assert.True(result!.Succeeded);
            Assert.StartsWith(RunEdits.CancelledByAPerson, Step(run, "Approve").Detail);
            Assert.Equal(
                (2, RunStepState.Waiting, StepEvent.Cancel, RunStepState.Cancelled),
                Tuples(store.Moves(run.Id))[^1]);

            await coordinator.DiscardAsync(run.Id);
        });
    }

    [Fact]
    public async Task CancelAsync_QueuedRun_NeverStartsIt()
    {
        await WithFreshStore(async store =>
        {
            var steps = new HeldSteps("Plan");
            var events = new PretendEventHub();

            using var coordinator = Limited(store, steps, Limit(1), events: events);

            var first = await coordinator.StartAsync(Request());
            await steps.Holding.WaitAsync(TimeSpan.FromSeconds(10));

            var second = await coordinator.StartAsync(Request());

            var result = await coordinator.CancelAsync(second.Id);

            Assert.NotNull(result);
            Assert.True(result.Succeeded);

            var cancelled = store.Find(second.Id)!;

            // D7: cancelled from waiting, before Prepare began.
            Assert.Equal(RunState.Cancelled, cancelled.State);
            Assert.Equal(RunStepState.Cancelled, cancelled.Steps[0].State);
            Assert.Equal(RunEdits.CancelledBeforeItStarted, cancelled.Steps[0].Detail);
            Assert.Equal(
                (0, RunStepState.Waiting, StepEvent.Cancel, RunStepState.Cancelled),
                Assert.Single(Tuples(store.Moves(second.Id))));
            Assert.DoesNotContain(second.Id, steps.RanFor);

            steps.Release();
            await WaitUntil(store, first.Id, run => run.State.IsEnded());
            await WaitUntilNoneWorking(coordinator);

            // Cancelled, not waiting: the first run ending has nobody to hand its slot to.
            Assert.Equal(RunState.Cancelled, store.Find(second.Id)!.State);
            Assert.DoesNotContain(store.Moves(second.Id), move => move.Event == StepEvent.Start);
            Assert.DoesNotContain(second.Id, steps.RanFor);

            await EndedAndDiscarded(coordinator, store, first.Id, second.Id);
        });
    }
}
