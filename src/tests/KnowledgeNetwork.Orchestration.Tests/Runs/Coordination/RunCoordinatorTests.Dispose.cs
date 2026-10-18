using System.Collections.Concurrent;
using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.GitHub;
using KnowledgeNetwork.Orchestration.Power;
using KnowledgeNetwork.Orchestration.Processes;
using KnowledgeNetwork.Orchestration.Runs.Coordination;
using KnowledgeNetwork.Orchestration.Runs.LiveUpdates;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.Workspaces;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.Tests.Runs.Coordination;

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

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithEvents(events)
                .Build();

            var started = await coordinator.StartAsync(Request());

            await steps.Waiting.WaitAsync(TimeSpan.FromSeconds(10));

            coordinator.Dispose();

            var stopped = await WaitUntil(store, started.Id, run => events.Closed.Contains(run.Id));

            stopped.State.ShouldBe(RunState.Interrupted);
            Step(stopped, "Edit").Detail.ShouldBe("The application stopped before the step finished.");
            steps.CancelledAt.ShouldBeEmpty();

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

            coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithEvents(events)
                .Build();

            var started = await coordinator.StartAsync(Request());

            var stopped = await WaitUntil(store, started.Id, run => events.Closed.Contains(run.Id));

            // The default list's Review follows Edit (ADR-008). The draft it opened is left open
            // while the tool stops, and the sentence says so after the stopping sentence.
            State(stopped, "Edit").ShouldBe(RunStepState.Succeeded);
            State(stopped, "Review").ShouldBe(RunStepState.Interrupted);
            Step(stopped, "Review").Detail.ShouldStartWith("The tool stopped before this step began.", Case.Sensitive);
            Step(stopped, "Review").StartedAt.ShouldBeNull();
            store.Moves(started.Id).ShouldNotContain(move => move.PositionWhenWritten == 3 && move.Event == StepEvent.Start);
        });
    }

    [Fact]
    public async Task Dispose_StepInFlight_InterruptsRunWithoutReportingIt()
    {
        await WithFreshStore(async store =>
        {
            var reporter = new PretendReporter();
            var events = new PretendEventHub();
            var factory = new RecordingLoggerFactory();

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

            coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithReporter(reporter)
                .WithEvents(events)
                .WithLoggerFactory(factory)
                .Build();

            var started = await coordinator.StartAsync(Request());

            // Closed last, after the interrupt is recorded and the report is decided, so reaching it
            // also says nothing threw on the way there.
            var stopped = await WaitUntil(store, started.Id, run => events.Closed.Contains(run.Id));

            // C1: the tool shutting down while a step works is an interrupt, not a failure.
            stopped.State.ShouldBe(RunState.Interrupted);
            State(stopped, "Edit").ShouldBe(RunStepState.Interrupted);
            Step(stopped, "Edit").Detail.ShouldBe("The application stopped before the step finished.");
            Tuples(store.Moves(started.Id))[^1].ShouldBe((2, RunStepState.Running, StepEvent.Interrupt, RunStepState.Interrupted));

            // A machine stopping is not the person's run failing, and a report sent with a
            // cancelled token could only be cancelled on its way to GitHub.
            reporter.Told.ShouldNotContain(RunMoment.Failed);
            factory.EntriesOf<StepStopping>().ShouldContain(entry => entry.Message.Contains("so the board was not told"));
        });
    }

    [Fact]
    public async Task Dispose_LandingInFlight_InterruptsRunWithoutReportingIt()
    {
        await WithFreshStore(async store =>
        {
            var reporter = new PretendReporter();
            var events = new PretendEventHub();
            var factory = new RecordingLoggerFactory();

            RunCoordinator? coordinator = null;

            coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithLanding(new StoppingLanding(() => coordinator!.Dispose()))
                .WithReporter(reporter)
                .WithEvents(events)
                .WithLoggerFactory(factory)
                .Build();

            var started = await coordinator.StartAsync(Request());

            var stopped = await WaitUntil(store, started.Id, run => events.Closed.Contains(run.Id));

            stopped.State.ShouldBe(RunState.Interrupted);
            Step(stopped, "Land").Detail.ShouldBe("The application stopped before the work could be published.");
            Tuples(store.Moves(started.Id))[^1].ShouldBe((stopped.Steps.Count - 1, RunStepState.Running, StepEvent.Interrupt, RunStepState.Interrupted));

            reporter.Told.ShouldNotContain(RunMoment.Failed);
            factory.EntriesOf<StepStopping>().ShouldContain(entry => entry.Message.Contains("so the board was not told"));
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
            var factory = new RecordingLoggerFactory();

            RunCoordinator? coordinator = null;

            coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithReporter(reporter)
                .WithEvents(events)
                .WithLoggerFactory(factory)
                .WithBaseMerge(new StoppingBaseMerge(() => coordinator!.Dispose()))
                .Build();

            var started = await coordinator.StartAsync(Request());

            var stopped = await WaitUntil(store, started.Id, run => events.Closed.Contains(run.Id));

            stopped.State.ShouldBe(RunState.Interrupted);
            State(stopped, "Land").ShouldBe(RunStepState.Interrupted);
            Tuples(store.Moves(started.Id))[^1].ShouldBe((stopped.Steps.Count - 1, RunStepState.Waiting, StepEvent.Interrupt, RunStepState.Interrupted));

            reporter.Told.ShouldNotContain(RunMoment.Failed);
            factory.EntriesOf<StepStopping>().ShouldContain(entry => entry.Message.Contains("so the board was not told"));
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

            coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithLanding(landing)
                .WithEvents(events)
                .WithBaseMerge(new StoppingBaseMerge(() => coordinator!.Dispose()))
                .Build();

            var started = await coordinator.StartAsync(Request());
            var stopped = await WaitUntil(store, started.Id, run => events.Closed.Contains(run.Id));

            stopped.Steps[^1].StartedAt.ShouldBeNull();
            landing.WasAsked.ShouldBeFalse();

            var baseMerge = new PretendBaseMerge([]);

            using var after = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithLanding(landing)
                .WithBaseMerge(baseMerge)
                .Build();

            (await after.RetryAsync(started.Id))!.Succeeded.ShouldBeTrue();

            var finished = await WaitForEnd(store, started.Id);

            finished.State.ShouldBe(RunState.Finished);
            baseMerge.Trials.ShouldBe(1);
            landing.WasAsked.ShouldBeTrue();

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

            coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithWorkspaces(new StoppingWorkspaces(() => coordinator!.Dispose()))
                .WithWorkflows(NoReviewList())
                .WithReporter(reporter)
                .WithEvents(events)
                .Build();

            var started = await coordinator.StartAsync(Request());
            var stopped = await WaitUntil(store, started.Id, run => events.Closed.Contains(run.Id));

            stopped.State.ShouldBe(RunState.Interrupted);
            stopped.Steps[0].Detail.ShouldBe("The application stopped before the copy finished.");
            Tuples(store.Moves(started.Id)).ShouldBe([
                    (0, RunStepState.Waiting, StepEvent.Start, RunStepState.Running),
                    (0, RunStepState.Running, StepEvent.Interrupt, RunStepState.Interrupted),
                ]);

            reporter.Told.ShouldNotContain(RunMoment.Failed);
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

            coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithWorkflows(NoReviewList())
                .WithReporter(reporter)
                .WithEvents(events)
                .WithBriefs(new ThrowingBriefs(() =>
                {
                    coordinator!.Dispose();

                    throw new OperationCanceledException();
                }))
                .Build();

            var started = await coordinator.StartAsync(Request());
            var stopped = await WaitUntil(store, started.Id, run => events.Closed.Contains(run.Id));

            stopped.State.ShouldBe(RunState.Interrupted);
            State(stopped, "Plan").ShouldBe(RunStepState.Interrupted);
            Step(stopped, "Plan").Detail.ShouldBe("The tool stopped before this step began.");
            Tuples(store.Moves(started.Id)).Where(move => move.PositionWhenWritten == 1).ShouldBe([(1, RunStepState.Waiting, StepEvent.Interrupt, RunStepState.Interrupted)]);
            store.Moves(started.Id).ShouldNotContain(move => move.PositionWhenWritten > 1);

            reporter.Told.ShouldNotContain(RunMoment.Failed);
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
            coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithWorkflows(NoReviewList())
                .WithReporter(reporter)
                .WithEvents(events)
                .WithCommits(new HeadsThatStop(position, () => coordinator!.Dispose()))
                .Build();

            var started = await coordinator.StartAsync(Request());
            var stopped = await WaitUntil(store, started.Id, run => events.Closed.Contains(run.Id));

            stopped.State.ShouldBe(RunState.Interrupted);
            State(stopped, name).ShouldBe(RunStepState.Interrupted);
            Step(stopped, name).Detail.ShouldBe("The tool stopped before this step began.");
            Step(stopped, name).StartedAt.ShouldBeNull();
            Tuples(store.Moves(started.Id)).Where(move => move.PositionWhenWritten == position).ShouldBe([(position, RunStepState.Waiting, StepEvent.Interrupt, RunStepState.Interrupted)]);

            reporter.Told.ShouldNotContain(RunMoment.Failed);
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
            coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithWorkflows(NoReviewList())
                .WithReporter(new PretendReporter())
                .WithEvents(events)
                .WithCommits(new HeadsThatStop(5, () => coordinator!.Dispose()))
                .Build();

            var started = await coordinator.StartAsync(Request());
            var landed = await WaitUntil(store, started.Id, run => events.Closed.Contains(run.Id));

            landed.State.ShouldBe(RunState.Finished);
            landed.PullRequestNumber.ShouldBe(50);
            Step(landed, "Land").Commit.ShouldBe(PretendCommits.Head);

            var moves = store.Moves(started.Id);

            Tuples(moves)[^1].ShouldBe((4, RunStepState.Running, StepEvent.Finish, RunStepState.Succeeded));
            moves[^1].BranchCommit.ShouldBe(PretendCommits.Head);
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

            coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithWorkflows(new ListSource(WorkflowStepsBuilder.OfKinds(
                    RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Approve, RunStepKind.Approve,
                    RunStepKind.Edit, RunStepKind.Land)))
                .WithBriefs(new ThrowingBriefs(() =>
                {
                    if (Interlocked.Increment(ref built) == 1)
                    {
                        return;
                    }

                    coordinator!.Dispose();

                    throw new OperationCanceledException();
                }))
                .Build();

            var started = await coordinator.StartAsync(Request());
            await WaitUntil(store, started.Id, run => run.Steps[2].StartedAt is not null);

            (await coordinator.AnswerAsync(started.Id, "Go ahead."))!.Succeeded.ShouldBeTrue();

            var reached = await WaitUntil(store, started.Id, run => run.Steps[3].StartedAt is not null);

            reached.Steps[3].State.ShouldBe(RunStepState.Waiting);
            reached.State.ShouldBe(RunState.Idle);
            store.Moves(started.Id).ShouldNotContain(move => move.PositionWhenWritten == 3);

            // A second coordinator on the same store is the tool after its restart.
            using var after = new RunCoordinatorBuilder(store)
                .Build();

            var answer = await after.AnswerAsync(started.Id, "Carry on.");

            answer.ShouldNotBeNull();
            answer.Succeeded.ShouldBeTrue();
            Tuples(store.Moves(started.Id)).ShouldContain((3, RunStepState.Waiting, StepEvent.Answer, RunStepState.Succeeded));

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

            coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(FlaggingOnce())
                .WithPersonSteps(new StoppingPersonSteps(() => coordinator!.Dispose()))
                .WithEvents(events)
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);
            var decideAt = waiting.Steps.ToList().FindIndex(step => step.Name == "Decide");

            (await coordinator.AnswerAsync(started.Id, "Go again.", DecideAnswer.ContinueWithFeedback))!.Succeeded.ShouldBeTrue();

            var stopped = await WaitUntil(store, started.Id, run => events.Closed.Contains(run.Id));

            stopped.State.ShouldBe(RunState.Interrupted);
            stopped.Steps[decideAt].State.ShouldBe(RunStepState.Succeeded);
            (stopped.Steps[decideAt + 1].Name, stopped.Steps[decideAt + 1].State).ShouldBe(("Fix", RunStepState.Interrupted));
            stopped.Steps[decideAt + 1].Detail.ShouldBe("The tool stopped before this step began. Its draft pull request was left open.");
            Tuples(store.Moves(started.Id))[^1].ShouldBe((decideAt + 1, RunStepState.Waiting, StepEvent.Interrupt, RunStepState.Interrupted));
        });
    }
}
