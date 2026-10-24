using System.Collections.Concurrent;
using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.GitHub;
using KnowledgeNetwork.Orchestration.Power;
using KnowledgeNetwork.Orchestration.Processes;
using KnowledgeNetwork.Orchestration.Runs.Coordination;
using KnowledgeNetwork.Orchestration.Runs.LiveUpdates;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.Runs.StepRunning;
using KnowledgeNetwork.Orchestration.Runs.Storage;
using KnowledgeNetwork.Orchestration.Workspaces;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.IntegrationTests.Runs.Coordination;

public sealed class RunCoordinatorStartAsyncWalkTests : RunCoordinatorTestsBase
{
    [Fact]
    public async Task StartAsync_EveryStepSucceeds_FinishesWithPullRequest()
    {
        var steps = new PretendSteps(PretendSteps.Fine);
        var landing = new PretendLanding();
        var run = await RunToCompletion(steps, landing);

        steps.Ran.ToArray().ShouldBe(["Plan", "Edit", "Check", "Review"]);

        // Everything between prepare, the first step, and land, the last.
        steps.RanAt.ToArray().ShouldBe([1, 2, 3, 4]);

        foreach (var step in run.Steps)
        {
            step.State.ShouldBe(RunStepState.Succeeded);
        }

        landing.WasAsked.ShouldBeTrue();
        run.State.ShouldBe(RunState.Finished);
        run.CurrentStep.ShouldBeNull();

        // The pull request is kept on the run rather than only in a sentence, because a link is
        // the one thing a person wants from a finished run and reading it out of prose is silly.
        run.PullRequestNumber.ShouldBe(50);
        run.PullRequestUrl.ShouldBe("https://github.com/someone/some-repo/pull/50");

        run.Branch.ShouldBe("run/31-the-agent-steps-0badcafe");

        // Landing has to know which branch to ask GitHub to merge into, so prepare records it.
        run.BaseBranch.ShouldBe("main");

        // Land records the commit the branch ended at, asked of the working copy rather than
        // taken from anything landing said, and no session id because it is the tool's own step.
        Step(run, "Land").Commit.ShouldBe(PretendCommits.Head);
        Step(run, "Land").SessionId.ShouldBeNull();
    }

    [Fact]
    public async Task StartAsync_WorkThrowsOutsideAStep_FailsTheStepItRestsOn()
    {
        // A failure in a run's background work outside any step used to leave it resting between two
        // steps with nothing running and nothing to answer. It now fails the step the run stands at,
        // so the board shows where it stopped and a retry can pick it up.
        var reporter = new PretendReporter
        {
            WhenTold = moment =>
            {
                if (moment == RunMoment.Started)
                {
                    throw new InvalidOperationException("The board could not be told.");
                }

                return Task.CompletedTask;
            },
        };

        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithReporter(reporter)
                .Build();

            var started = await coordinator.StartAsync(Request());
            var failed = await WaitUntil(store, started.Id, run => run.State == RunState.Failed);

            failed.Steps[0].State.ShouldBe(RunStepState.Failed);
            (failed.Steps[0].Detail ?? "").ShouldContain("The run failed between its steps", Case.Sensitive);

            await Discarded(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_WorkThrowsAfterAReviseIsWritten_RetryRunsTheFix()
    {
        // A throw after a REVISE's write fails the Fix the loop added, not the Check after it: the
        // ending and its Fix and Review are one write (#194), so a retry fixes and reviews again
        // rather than walking past the findings to Land.
        var logger = new ThrowingOnceLogger("adds a Fix and another review");
        var steps = Reviewing(ReviewVerdict.Revise, ReviewVerdict.Pass);

        await WithFreshStore(async store =>
        {
            var factory = new RecordingLoggerFactory();
            factory.Use<LoopDecisionLog>(logger);

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithLoggerFactory(factory)
                .Build();

            var started = await coordinator.StartAsync(Request());
            var failed = await WaitUntil(store, started.Id, run => run.State == RunState.Failed);

            var stoppedAt = failed.CurrentPosition!.Value;

            (failed.Steps[stoppedAt].Name, failed.Steps[stoppedAt].State).ShouldBe(("Fix", RunStepState.Failed));
            (failed.Steps[stoppedAt].Detail ?? "").ShouldContain("The run failed between its steps", Case.Sensitive);

            (await coordinator.RetryAsync(started.Id))!.Succeeded.ShouldBeTrue();

            var finished = await WaitForEnd(store, started.Id);

            finished.State.ShouldBe(RunState.Finished);
            steps.Ran.ToArray().ShouldBe(["Plan", "Edit", "Check", "Review", "Fix", "Review", "Check"]);

            await coordinator.DiscardAsync(started.Id);
        });
    }

    [Theory]
    [InlineData(true, CheckVerdict.Fail, DecideAnswer.ContinueWithoutResolution, "without a passing check")]
    [InlineData(true, CheckVerdict.Blocked, DecideAnswer.ContinueWithFeedback, "checks again after a blocked check")]
    [InlineData(true, CheckVerdict.Fail, DecideAnswer.ContinueWithFeedback, "with a Fix and a Check")]
    [InlineData(false, null, DecideAnswer.ContinueWithoutResolution, "landing without the base merged in")]
    [InlineData(false, null, DecideAnswer.ContinueWithFeedback, "resolves its conflict again")]
    public async Task AnswerAsync_AtALandDecision_LogsWhatTheAnswerDid(
        bool forACheck, CheckVerdict? check, DecideAnswer answer, string sentence)
    {
        await WithFreshStore(async store =>
        {
            var logger = new RecordingLogger<LoopDecisionLog>();
            var factory = new RecordingLoggerFactory();
            factory.Use<LoopDecisionLog>(logger);

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithLoggerFactory(factory)
                .Build();

            var waiting = AtALandDecision(store, forACheck, check);

            var answered = await coordinator.AnswerAsync(waiting.Id, "Go on.", answer);

            answered.ShouldNotBeNull();
            answered.Succeeded.ShouldBeTrue();
            logger.Entries.ShouldContain(entry => entry.Message.Contains(sentence, StringComparison.Ordinal));

            await WaitForEnd(store, waiting.Id);
            await coordinator.DiscardAsync(waiting.Id);
        });
    }

    /// <summary>
    /// A stored run walked to a Land loop's decision at position 4, reached and unanswered, so a
    /// test can answer it through the coordinator. The Check keeps its Succeeded state because
    /// only its verdict is read.
    /// </summary>
    private static Run AtALandDecision(WatchedRunStore store, bool forACheck, CheckVerdict? check)
    {
        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                StepBuilder.Check().InStage(RunStage.Delivery).InsertedBy(RunStepOrigin.LandLoop, 1),
                StepBuilder.Decide(RunStepOrigin.LandLoop, 1).InStage(RunStage.Delivery),
                StepBuilder.Land())
            .InDirectory(@"C:\work\a3f21b9c")
            .OnBranch("run/31-the-agent-steps-aaaaaaaa")
            .CutFrom("main", PretendCommits.Head)
            .Build();

        var walked = run
            .Succeeded(0, "Copied the repository and cut a branch.")
            .Succeeded(1, "Wrote a plan.")
            .Succeeded(2, "Edited the change.")
            .Succeeded(3, "Checked the change.");

        var stored = StoredRuns.AddWithMoves(store, walked);

        store.Update(stored.Id, current => current
            .WithStep(3, step => step with { CheckVerdict = check })
            .WithStep(4, step => step with
            {
                ForACheck = forACheck ? true : null,
                ConflictedFiles = forACheck ? null : ["a.cs"],
            })
            .Waiting(4, DateTimeOffset.UtcNow));

        return store.Find(stored.Id)!;
    }

    /// <summary>A logger that throws the first time a message containing the given words is logged.</summary>
    private sealed class ThrowingOnceLogger(string words) : ILogger
    {
        private int _thrown;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (formatter(state, exception).Contains(words, StringComparison.Ordinal)
                && Interlocked.Exchange(ref _thrown, 1) == 0)
            {
                throw new InvalidOperationException("The log could not be written.");
            }
        }
    }

    [Fact]
    public async Task StartAsync_LandingFails_FailsRun()
    {
        // Failed rather than finished: calling the run finished would hide that nothing was
        // published.
        var landing = new PretendLanding(new LandingResult
        {
            Succeeded = false,
            Detail = "The branch could not be pushed to GitHub, so nothing was published.",
        });

        // A list with no review, so no draft was opened on the way and any pull request on the run
        // could only have come from landing.
        var run = await RunToCompletion(new PretendSteps(PretendSteps.Fine), landing, workflows: NoBlockList());

        State(run, "Land").ShouldBe(RunStepState.Failed);
        run.State.ShouldBe(RunState.Failed);
        run.PullRequestUrl.ShouldBeNull();
        Step(run, "Land").Detail.ShouldNotBeNull().ShouldContain("could not be pushed", Case.Sensitive);
    }

    [Fact]
    public async Task StartAsync_StepSucceeds_RecordsCommitAndSession()
    {
        var run = await RunToCompletion(new PretendSteps(PretendSteps.Fine));

        var understand = Step(run, "Plan");

        understand.Commit.ShouldBe("abcdef1234567890");
        understand.SessionId.ShouldBe("sess-Plan");
    }

    [Fact]
    public async Task StartAsync_StepFails_RecordsCommitAndSession()
    {
        var steps = new PretendSteps(step => step == "Edit"
            ? new AgentStepResult
            {
                Succeeded = false,
                Detail = "The change step failed: the agent finished but changed no files.",
                Commit = "1234567890abcdef",
                SessionId = "sess-failed",
            }
            : PretendSteps.Fine(step));

        var run = await RunToCompletion(steps);

        var change = Step(run, "Edit");

        change.Commit.ShouldBe("1234567890abcdef");
        change.SessionId.ShouldBe("sess-failed");
    }

    [Fact]
    public async Task StartAsync_StepThrows_MarksStepFailed()
    {
        // Recorded as a failed step rather than letting the exception lose the run.
        var steps = new PretendSteps(step => step == "Plan"
            ? throw new InvalidOperationException("something unexpected")
            : PretendSteps.Fine(step));

        var run = await RunToCompletion(steps);

        State(run, "Plan").ShouldBe(RunStepState.Failed);
        Step(run, "Plan").Detail.ShouldNotBeNull().ShouldContain("something unexpected", Case.Sensitive);
    }

    [Fact]
    public async Task StartAsync_RunLands_ReportsStartedThenPullRequestOpened()
    {
        var reporter = new PretendReporter();

        await RunToCompletion(new PretendSteps(PretendSteps.Fine), new PretendLanding(), reporter);

        // The two moments a person reading the project board cares about. Nothing says Done:
        // merging the pull request closes the issue and GitHub's own automation moves it.
        reporter.Told.ShouldBe([RunMoment.Started, RunMoment.PullRequestOpened]);
    }

    [Fact]
    public async Task StartAsync_StepFails_ReportsStartedThenFailed()
    {
        var reporter = new PretendReporter();

        var steps = new PretendSteps(step => step == "Edit"
            ? new AgentStepResult { Succeeded = false, Detail = "The change step failed." }
            : PretendSteps.Fine(step));

        await RunToCompletion(steps, new PretendLanding(), reporter);

        reporter.Told.ShouldBe([RunMoment.Started, RunMoment.Failed]);
    }

    [Fact]
    public async Task StartAsync_NoPullRequestOpened_ReportsOnlyStarted()
    {
        var reporter = new PretendReporter();

        var landing = new PretendLanding(new LandingResult
        {
            Succeeded = true,
            Detail = "No pull request was opened, because the run ended where it started.",
        });

        await RunToCompletion(new PretendSteps(PretendSteps.Fine), landing, reporter);

        // The run finished correctly and produced nothing to read. Moving the card to a review
        // column would be an invitation to look at something that does not exist.
        reporter.Told.ShouldBe([RunMoment.Started]);
    }

    [Fact]
    public async Task StartAsync_RunFinishes_ClosesEventHub()
    {
        // So a browser tab watching this run's transcript is told the story is over, rather than
        // left waiting on a live tail that will now never arrive.
        var hub = new PretendEventHub();

        var run = await RunToCompletion(new PretendSteps(PretendSteps.Fine), events: hub);

        hub.Closed.ShouldContain(run.Id);
    }

    [Fact]
    public async Task StartAsync_RunFails_ClosesEventHub()
    {
        var hub = new PretendEventHub();

        var steps = new PretendSteps(step => step == "Edit"
            ? new AgentStepResult { Succeeded = false, Detail = "The change step failed." }
            : PretendSteps.Fine(step));

        var run = await RunToCompletion(steps, events: hub);

        hub.Closed.ShouldContain(run.Id);
    }

    [Fact]
    public async Task StartAsync_DefaultWorkflow_CarriesDefaultList()
    {
        var run = await RunToCompletion(new PretendSteps(PretendSteps.Fine));

        run.Steps.Select(step => (step.Kind, step.Name, step.Performer)).ShouldBe(Workflow.Default.Steps.Select(step => (step.Kind, step.Name, step.Performer)));
    }

    [Fact]
    public async Task StartAsync_ExplicitChoice_StampedAsGiven()
    {
        // What "Done when" asks for: opencode and one of its models write, Claude Code with opus
        // reviews, and each step says so.
        var run = await RunToCompletion(
            new PretendSteps(PretendSteps.Fine),
            request: Request() with
            {
                Agent = "opencode",
                Model = "anthropic/claude-sonnet-4-5",
                Reviewer = "claude",
                ReviewerModel = "opus",
            },
            agents: BothAgents(),
            agentModels: BothListed());

        run.Agent.ShouldBe("opencode");
        AskedFor(run, "Review").ShouldBe(("claude", "opus"));

        foreach (var name in new[] { "Plan", "Edit", "Check" })
        {
            AskedFor(run, name).ShouldBe(("opencode", "anthropic/claude-sonnet-4-5"));
        }

        // Tool steps are not the agent's, so the choice is not written on them.
        AskedFor(run, "Prepare").ShouldBe((null, null));
        AskedFor(run, "Land").ShouldBe((null, null));
    }

    /// <summary>
    /// A run with an approve step stops where it is: the step waits, the run is idle, and nothing
    /// after it has happened. Only an answer moves it.
    /// </summary>
    [Fact]
    public async Task StartAsync_ListWithAnApprove_StopsThereWaitingAndIdle()
    {
        await WithFreshStore(async store =>
        {
            var steps = new PretendSteps(PretendSteps.Fine);
            var person = new PretendPersonSteps();
            var landing = new PretendLanding();
            var workspaces = new PretendWorkspaces();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithPersonSteps(person)
                .WithLanding(landing)
                .WithWorkspaces(workspaces)
                .WithWorkflows(ApproveList())
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForApprove(store, started.Id);

            waiting.State.ShouldBe(RunState.Idle);
            State(waiting, "Approve").ShouldBe(RunStepState.Waiting);
            Step(waiting, "Approve").StartedAt.ShouldNotBeNull();

            // Nothing after the gate has run, and the machine never answers it itself.
            steps.Ran.ToArray().ShouldBe(["Plan"]);
            landing.WasAsked.ShouldBeFalse();
            person.Answered.ShouldBeEmpty();
            State(waiting, "Edit").ShouldBe(RunStepState.Waiting);

            await Cleared(coordinator, started.Id);
        });
    }

    /// <summary>
    /// The column a card started from is recorded at start, and a run stored without it reads as
    /// none, so its card is never moved.
    /// </summary>
    [Fact]
    public async Task StartAsync_RequestNamesTheStartingColumn_CopiesItOntoTheRun()
    {
        var run = await RunToCompletion(
            new PretendSteps(PretendSteps.Fine),
            request: Request() with { StartedFromStatus = "In progress" });

        run.StartedFromStatus.ShouldBe("In progress");

        await WithFreshStore(store =>
        {
            var stored = StoredRuns.AddWithMoves(store, RunBuilder.Usual().Build().Failed(0, "The repository could not be copied."));

            store.Find(stored.Id)!.StartedFromStatus.ShouldBeNull();

            return Task.CompletedTask;
        });
    }
}
