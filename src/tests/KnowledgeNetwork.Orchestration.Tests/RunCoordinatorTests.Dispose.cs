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
    public async Task Dispose_StepWaitingOnItsToken_InterruptsWithTheStoppingSentence()
    {
        // The tool stopping is not a person's decision about a run: the step it cut off is
        // interrupted, with the sentence it always had, and no cancel is recorded.
        await WithFreshStore(async store =>
        {
            var steps = new WaitingSteps(store, "Edit");
            var events = new PretendEventHub();

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), new PretendLanding(), new PretendWorkspaces(),
                new DefaultWorkflowSource(), events: events);

            var started = await coordinator.StartAsync(Request());

            await steps.Waiting.WaitAsync(TimeSpan.FromSeconds(10));

            coordinator.Dispose();

            var stopped = await WaitUntil(store, started.Id, run => events.Closed.Contains(run.Id));

            Assert.Equal(RunState.Interrupted, stopped.State);
            Assert.Equal("The application stopped before the step finished.", Step(stopped, "Edit").Detail);
            Assert.Empty(steps.CancelledAt);

            await coordinator.DiscardAsync(started.Id);
        });
    }

    [Fact]
    public async Task Dispose_StepFinishesAfterIt_InterruptsTheNextBeforeItBegins()
    {
        // A step that finishes after the tool began stopping hands on to the next one. Disposing
        // the source made reading its token throw, and the run was failed with an
        // ObjectDisposedException's words instead of the stopping sentence (#160). The next step
        // now never starts: the tool stopping is found before it does (STEP_MOVES_SPEC.md §4, C3).
        await WithFreshStore(async store =>
        {
            var events = new PretendEventHub();

            RunCoordinator? coordinator = null;

            var steps = new CancellableSteps((step, token) =>
            {
                if (step == "Edit")
                {
                    coordinator!.Dispose();

                    return PretendSteps.Fine(step);
                }

                token.ThrowIfCancellationRequested();

                return PretendSteps.Fine(step);
            });

            coordinator = Coordinated(
                store,
                steps,
                new PretendPersonSteps(),
                new PretendLanding(),
                new PretendWorkspaces(),
                new DefaultWorkflowSource(),
                events: events);

            var started = await coordinator.StartAsync(Request());

            var stopped = await WaitUntil(store, started.Id, run => events.Closed.Contains(run.Id));

            // The default list's Review follows Edit (ADR-008). The draft it opened is left open
            // while the tool stops, and the sentence says so after the stopping sentence.
            Assert.Equal(RunStepState.Succeeded, State(stopped, "Edit"));
            Assert.Equal(RunStepState.Interrupted, State(stopped, "Review"));
            Assert.StartsWith("The tool stopped before this step began.", Step(stopped, "Review").Detail);
            Assert.Null(Step(stopped, "Review").StartedAt);
            Assert.DoesNotContain(store.Moves(started.Id), move => move.PositionWhenWritten == 3 && move.Event == StepEvent.Start);
        });
    }

    [Fact]
    public async Task Dispose_StepInFlight_InterruptsRunWithoutReportingIt()
    {
        await WithFreshStore(async store =>
        {
            var reporter = new PretendReporter();
            var events = new PretendEventHub();
            var logger = new RecordingLogger<RunCoordinator>();

            RunCoordinator? coordinator = null;

            var steps = new PretendSteps(step =>
            {
                if (step == "Edit")
                {
                    coordinator!.Dispose();

                    throw new OperationCanceledException();
                }

                return PretendSteps.Fine(step);
            });

            coordinator = Coordinated(
                store,
                steps,
                new PretendPersonSteps(),
                new PretendLanding(),
                new PretendWorkspaces(),
                new DefaultWorkflowSource(),
                reporter,
                events,
                logger: logger);

            var started = await coordinator.StartAsync(Request());

            // Closed last, after the interrupt is recorded and the report is decided, so reaching it
            // also says nothing threw on the way there.
            var stopped = await WaitUntil(store, started.Id, run => events.Closed.Contains(run.Id));

            // C1: the tool shutting down while a step works is an interrupt, not a failure.
            Assert.Equal(RunState.Interrupted, stopped.State);
            Assert.Equal(RunStepState.Interrupted, State(stopped, "Edit"));
            Assert.Equal("The application stopped before the step finished.", Step(stopped, "Edit").Detail);
            Assert.Equal(
                (2, RunStepState.Running, StepEvent.Interrupt, RunStepState.Interrupted),
                Tuples(store.Moves(started.Id))[^1]);

            // A machine stopping is not the person's run failing, and a report sent with a
            // cancelled token could only be cancelled on its way to GitHub.
            Assert.DoesNotContain(RunMoment.Failed, reporter.Told);
            Assert.Contains(logger.Entries, entry => entry.Message.Contains("so the board was not told"));
        });
    }

    [Fact]
    public async Task Dispose_LandingInFlight_InterruptsRunWithoutReportingIt()
    {
        await WithFreshStore(async store =>
        {
            var reporter = new PretendReporter();
            var events = new PretendEventHub();
            var logger = new RecordingLogger<RunCoordinator>();

            RunCoordinator? coordinator = null;

            coordinator = Coordinated(
                store,
                new PretendSteps(PretendSteps.Fine),
                new PretendPersonSteps(),
                new StoppingLanding(() => coordinator!.Dispose()),
                new PretendWorkspaces(),
                new DefaultWorkflowSource(),
                reporter,
                events,
                logger: logger);

            var started = await coordinator.StartAsync(Request());

            var stopped = await WaitUntil(store, started.Id, run => events.Closed.Contains(run.Id));

            Assert.Equal(RunState.Interrupted, stopped.State);
            Assert.Equal(
                "The application stopped before the work could be published.", Step(stopped, "Land").Detail);
            Assert.Equal(
                (stopped.Steps.Count - 1, RunStepState.Running, StepEvent.Interrupt, RunStepState.Interrupted),
                Tuples(store.Moves(started.Id))[^1]);

            Assert.DoesNotContain(RunMoment.Failed, reporter.Told);
            Assert.Contains(logger.Entries, entry => entry.Message.Contains("so the board was not told"));
        });
    }

    [Fact]
    public async Task Dispose_TrialInFlight_InterruptsLandWithoutReportingIt()
    {
        // The tool stopping while the trial runs records Land as interrupted, so the run stays
        // retryable rather than sitting as an idle run nothing can pick up.
        await WithFreshStore(async store =>
        {
            var reporter = new PretendReporter();
            var events = new PretendEventHub();
            var logger = new RecordingLogger<RunCoordinator>();

            RunCoordinator? coordinator = null;

            coordinator = Coordinated(
                store,
                new PretendSteps(PretendSteps.Fine),
                new PretendPersonSteps(),
                new PretendLanding(),
                new PretendWorkspaces(),
                new DefaultWorkflowSource(),
                reporter,
                events,
                logger: logger,
                baseMerge: new StoppingBaseMerge(() => coordinator!.Dispose()));

            var started = await coordinator.StartAsync(Request());

            var stopped = await WaitUntil(store, started.Id, run => events.Closed.Contains(run.Id));

            Assert.Equal(RunState.Interrupted, stopped.State);
            Assert.Equal(RunStepState.Interrupted, State(stopped, "Land"));
            Assert.Equal(
                (stopped.Steps.Count - 1, RunStepState.Waiting, StepEvent.Interrupt, RunStepState.Interrupted),
                Tuples(store.Moves(started.Id))[^1]);

            Assert.DoesNotContain(RunMoment.Failed, reporter.Told);
            Assert.Contains(logger.Entries, entry => entry.Message.Contains("so the board was not told"));
        });
    }

    [Fact]
    public async Task Dispose_TrialInFlight_RetryRunsTheTrialAgainAndLands()
    {
        // A Land stopped mid-trial never started, so a retry sends it back to waiting and the trial
        // runs again before anything is published (#269).
        await WithFreshStore(async store =>
        {
            var events = new PretendEventHub();
            var landing = new PretendLanding();

            RunCoordinator? coordinator = null;

            coordinator = Coordinated(
                store, new PretendSteps(PretendSteps.Fine), new PretendPersonSteps(), landing,
                new PretendWorkspaces(), new DefaultWorkflowSource(), events: events,
                baseMerge: new StoppingBaseMerge(() => coordinator!.Dispose()));

            var started = await coordinator.StartAsync(Request());
            var stopped = await WaitUntil(store, started.Id, run => events.Closed.Contains(run.Id));

            Assert.Null(stopped.Steps[^1].StartedAt);
            Assert.False(landing.WasAsked);

            var baseMerge = new PretendBaseMerge([]);

            using var after = Coordinated(
                store, new PretendSteps(PretendSteps.Fine), new PretendPersonSteps(), landing,
                new PretendWorkspaces(), new DefaultWorkflowSource(), baseMerge: baseMerge);

            Assert.True((await after.RetryAsync(started.Id))!.Succeeded);

            var finished = await WaitUntil(store, started.Id, run => run.State.IsEnded());

            Assert.Equal(RunState.Finished, finished.State);
            Assert.Equal(1, baseMerge.Trials);
            Assert.True(landing.WasAsked);

            await Cleared(after, started.Id);
        });
    }

    [Fact]
    public async Task Dispose_WhilePrepareCopies_RecordsInterruptOnThePrepareStep()
    {
        // C1 on Prepare: already running when the run is created, so its interrupt is its one move.
        await WithFreshStore(async store =>
        {
            var reporter = new PretendReporter();
            var events = new PretendEventHub();

            RunCoordinator? coordinator = null;

            coordinator = Coordinated(
                store, new PretendSteps(PretendSteps.Fine), new PretendPersonSteps(), new PretendLanding(),
                new StoppingWorkspaces(() => coordinator!.Dispose()), NoReviewList(), reporter, events);

            var started = await coordinator.StartAsync(Request());
            var stopped = await WaitUntil(store, started.Id, run => events.Closed.Contains(run.Id));

            Assert.Equal(RunState.Interrupted, stopped.State);
            Assert.Equal("The application stopped before the copy finished.", stopped.Steps[0].Detail);
            Assert.Equal(
                [
                    (0, RunStepState.Waiting, StepEvent.Start, RunStepState.Running),
                    (0, RunStepState.Running, StepEvent.Interrupt, RunStepState.Interrupted),
                ],
                Tuples(store.Moves(started.Id)));

            Assert.DoesNotContain(RunMoment.Failed, reporter.Told);
        });
    }

    [Fact]
    public async Task Dispose_WhileTheBriefIsBuiltBeforeAnAgentsStep_InterruptsItBeforeItBegan()
    {
        // C3: the tool stopping while the brief is built is an interrupt, not an unreadable card.
        await WithFreshStore(async store =>
        {
            var reporter = new PretendReporter();
            var events = new PretendEventHub();

            RunCoordinator? coordinator = null;

            coordinator = Coordinated(
                store, new PretendSteps(PretendSteps.Fine), new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), NoReviewList(), reporter, events,
                briefs: new ThrowingBriefs(() =>
                {
                    coordinator!.Dispose();

                    throw new OperationCanceledException();
                }));

            var started = await coordinator.StartAsync(Request());
            var stopped = await WaitUntil(store, started.Id, run => events.Closed.Contains(run.Id));

            Assert.Equal(RunState.Interrupted, stopped.State);
            Assert.Equal(RunStepState.Interrupted, State(stopped, "Plan"));
            Assert.Equal("The tool stopped before this step began.", Step(stopped, "Plan").Detail);
            Assert.Equal(
                [(1, RunStepState.Waiting, StepEvent.Interrupt, RunStepState.Interrupted)],
                Tuples(store.Moves(started.Id)).Where(move => move.PositionWhenWritten == 1));
            Assert.DoesNotContain(store.Moves(started.Id), move => move.PositionWhenWritten > 1);

            Assert.DoesNotContain(RunMoment.Failed, reporter.Told);
        });
    }

    [Theory]
    [InlineData(2, "Edit")]
    [InlineData(4, "Land")]
    public async Task Dispose_WhileTheStartingPointIsRead_InterruptsTheStepBeforeItBegan(int position, string name)
    {
        // C3 again: the stopping cut the read short, so the step never starts, rather than
        // starting with no starting point and nothing to retry it from.
        await WithFreshStore(async store =>
        {
            var reporter = new PretendReporter();
            var events = new PretendEventHub();

            RunCoordinator? coordinator = null;

            // Prepare reads no starting point, so the read before the step at a position is the
            // position-th one.
            coordinator = Coordinated(
                store, new PretendSteps(PretendSteps.Fine), new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), NoReviewList(), reporter, events,
                commits: new HeadsThatStop(position, () => coordinator!.Dispose()));

            var started = await coordinator.StartAsync(Request());
            var stopped = await WaitUntil(store, started.Id, run => events.Closed.Contains(run.Id));

            Assert.Equal(RunState.Interrupted, stopped.State);
            Assert.Equal(RunStepState.Interrupted, State(stopped, name));
            Assert.Equal("The tool stopped before this step began.", Step(stopped, name).Detail);
            Assert.Null(Step(stopped, name).StartedAt);
            Assert.Equal(
                [(position, RunStepState.Waiting, StepEvent.Interrupt, RunStepState.Interrupted)],
                Tuples(store.Moves(started.Id)).Where(move => move.PositionWhenWritten == position));

            Assert.DoesNotContain(RunMoment.Failed, reporter.Told);
        });
    }

    [Fact]
    public async Task Dispose_JustAfterLanding_RecordsTheLandingAndItsPullRequest()
    {
        // The work is already public, so the tool stopping as landing returns must not lose it:
        // Land ends as it did, with its pull request and the commit it landed at.
        await WithFreshStore(async store =>
        {
            var events = new PretendEventHub();

            RunCoordinator? coordinator = null;

            // Prepare reads no starting point, so after the four at Plan, Edit, Check and Land, the
            // fifth read is the one after landing.
            coordinator = Coordinated(
                store, new PretendSteps(PretendSteps.Fine), new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), NoReviewList(), new PretendReporter(), events,
                commits: new HeadsThatStop(5, () => coordinator!.Dispose()));

            var started = await coordinator.StartAsync(Request());
            var landed = await WaitUntil(store, started.Id, run => events.Closed.Contains(run.Id));

            Assert.Equal(RunState.Finished, landed.State);
            Assert.Equal(50, landed.PullRequestNumber);
            Assert.Equal(PretendCommits.Head, Step(landed, "Land").Commit);

            var moves = store.Moves(started.Id);

            Assert.Equal((4, RunStepState.Running, StepEvent.Finish, RunStepState.Succeeded), Tuples(moves)[^1]);
            Assert.Equal(PretendCommits.Head, moves[^1].BranchCommit);
        });
    }

    [Fact]
    public async Task Dispose_WhileTheBriefIsBuiltBeforeAPersonsStep_MarksItReachedAndAnswerable()
    {
        // C3 at a gate: nothing was lost, so the gate is marked reached, exactly as walking to it
        // would have, and answered after the restart.
        await WithFreshStore(async store =>
        {
            RunCoordinator? coordinator = null;
            var built = 0;

            coordinator = Coordinated(
                store, new PretendSteps(PretendSteps.Fine), new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(),
                new ListSource(AgentStepRunnerTests.Kinds(
                    RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Approve, RunStepKind.Approve,
                    RunStepKind.Edit, RunStepKind.Land)),
                briefs: new ThrowingBriefs(() =>
                {
                    if (Interlocked.Increment(ref built) == 1)
                    {
                        return;
                    }

                    coordinator!.Dispose();

                    throw new OperationCanceledException();
                }));

            var started = await coordinator.StartAsync(Request());
            await WaitUntil(store, started.Id, run => run.Steps[2].StartedAt is not null);

            Assert.True((await coordinator.AnswerAsync(started.Id, "Go ahead."))!.Succeeded);

            var reached = await WaitUntil(store, started.Id, run => run.Steps[3].StartedAt is not null);

            Assert.Equal(RunStepState.Waiting, reached.Steps[3].State);
            Assert.Equal(RunState.Idle, reached.State);
            Assert.DoesNotContain(store.Moves(started.Id), move => move.PositionWhenWritten == 3);

            // A second coordinator on the same store is the tool after its restart.
            using var after = NewCoordinator(store);

            var answer = await after.AnswerAsync(started.Id, "Carry on.");

            Assert.NotNull(answer);
            Assert.True(answer.Succeeded);
            Assert.Contains(
                (3, RunStepState.Waiting, StepEvent.Answer, RunStepState.Succeeded),
                Tuples(store.Moves(started.Id)));

            await WaitUntil(store, started.Id, run => run.State is RunState.Finished);
            await after.DiscardAsync(started.Id);
        });
    }

    [Fact]
    public async Task Dispose_WhileADecisionIsAnswered_AppliesTheChoiceAndInterruptsTheNextStep()
    {
        // The tool stopping as the answer is sealed still lets the work after it begin: the choice
        // is applied, so the Fix it asked for is there, and that Fix is interrupted before it began.
        await WithFreshStore(async store =>
        {
            var events = new PretendEventHub();

            RunCoordinator? coordinator = null;

            coordinator = Coordinated(
                store, FlaggingOnce(), new StoppingPersonSteps(() => coordinator!.Dispose()), new PretendLanding(),
                new PretendWorkspaces(), new DefaultWorkflowSource(), events: events);

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide" && step.StartedAt is not null));
            var decideAt = waiting.Steps.ToList().FindIndex(step => step.Name == "Decide");

            Assert.True((await coordinator.AnswerAsync(started.Id, "Go again.", DecideAnswer.ContinueWithFeedback))!.Succeeded);

            var stopped = await WaitUntil(store, started.Id, run => events.Closed.Contains(run.Id));

            Assert.Equal(RunState.Interrupted, stopped.State);
            Assert.Equal(RunStepState.Succeeded, stopped.Steps[decideAt].State);
            Assert.Equal(("Fix", RunStepState.Interrupted), (stopped.Steps[decideAt + 1].Name, stopped.Steps[decideAt + 1].State));
            Assert.Equal(
                "The tool stopped before this step began. Its draft pull request was left open.",
                stopped.Steps[decideAt + 1].Detail);
            Assert.Equal(
                (decideAt + 1, RunStepState.Waiting, StepEvent.Interrupt, RunStepState.Interrupted),
                Tuples(store.Moves(started.Id))[^1]);
        });
    }
}
