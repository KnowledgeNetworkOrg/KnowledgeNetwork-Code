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
    public async Task StartAsync_EveryStepSucceeds_FinishesWithPullRequest()
    {
        var steps = new PretendSteps(PretendSteps.Fine);
        var landing = new PretendLanding();
        var run = await RunToCompletion(steps, landing);

        Assert.Equal(
            ["Plan", "Edit", "Review", "Check"],
            steps.Ran.ToArray());

        // Everything between prepare, the first step, and land, the last.
        Assert.Equal([1, 2, 3, 4], steps.RanAt.ToArray());

        foreach (var step in run.Steps)
        {
            Assert.Equal(RunStepState.Succeeded, step.State);
        }

        Assert.True(landing.WasAsked);
        Assert.Equal(RunState.Finished, run.State);
        Assert.Null(run.CurrentStep);

        // The pull request is kept on the run rather than only in a sentence, because a link is
        // the one thing a person wants from a finished run and reading it out of prose is silly.
        Assert.Equal(50, run.PullRequestNumber);
        Assert.Equal("https://github.com/someone/some-repo/pull/50", run.PullRequestUrl);

        Assert.Equal("run/31-the-agent-steps-0badcafe", run.Branch);

        // Landing has to know which branch to ask GitHub to merge into, so prepare records it.
        Assert.Equal("main", run.BaseBranch);

        // Land records the commit the branch ended at, asked of the working copy rather than
        // taken from anything landing said, and no session id because it is the tool's own step.
        Assert.Equal(PretendCommits.Head, Step(run, "Land").Commit);
        Assert.Null(Step(run, "Land").SessionId);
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
            using var coordinator = Coordinated(
                store, new PretendSteps(PretendSteps.Fine), new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), new DefaultWorkflowSource(), reporter: reporter);

            var started = await coordinator.StartAsync(Request());
            var failed = await WaitUntil(store, started.Id, run => run.State == RunState.Failed);

            Assert.Equal(RunStepState.Failed, failed.Steps[0].State);
            Assert.Contains("The run failed between its steps", failed.Steps[0].Detail ?? "");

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
            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), new DefaultWorkflowSource(), logger: logger);

            var started = await coordinator.StartAsync(Request());
            var failed = await WaitUntil(store, started.Id, run => run.State == RunState.Failed);

            var stoppedAt = failed.CurrentPosition!.Value;

            Assert.Equal(("Fix", RunStepState.Failed), (failed.Steps[stoppedAt].Name, failed.Steps[stoppedAt].State));
            Assert.Contains("The run failed between its steps", failed.Steps[stoppedAt].Detail ?? "");

            Assert.True((await coordinator.RetryAsync(started.Id))!.Succeeded);

            var finished = await WaitUntil(store, started.Id, run => run.State is RunState.Finished or RunState.Failed);

            Assert.Equal(RunState.Finished, finished.State);
            Assert.Equal(["Plan", "Edit", "Review", "Fix", "Review", "Check"], steps.Ran.ToArray());

            await coordinator.DiscardAsync(started.Id);
        });
    }

    /// <summary>A logger that throws the first time a message containing the given words is logged.</summary>
    private sealed class ThrowingOnceLogger(string words) : ILogger<RunCoordinator>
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
        var run = await RunToCompletion(new PretendSteps(PretendSteps.Fine), landing, workflows: NoReviewList());

        Assert.Equal(RunStepState.Failed, State(run, "Land"));
        Assert.Equal(RunState.Failed, run.State);
        Assert.Null(run.PullRequestUrl);
        Assert.Contains("could not be pushed", Step(run, "Land").Detail);
    }

    [Fact]
    public async Task StartAsync_StepSucceeds_RecordsCommitAndSession()
    {
        var run = await RunToCompletion(new PretendSteps(PretendSteps.Fine));

        var understand = Step(run, "Plan");

        Assert.Equal("abcdef1234567890", understand.Commit);
        Assert.Equal("sess-Plan", understand.SessionId);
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

        Assert.Equal("1234567890abcdef", change.Commit);
        Assert.Equal("sess-failed", change.SessionId);
    }

    [Fact]
    public async Task StartAsync_StepThrows_MarksStepFailed()
    {
        // Recorded as a failed step rather than letting the exception lose the run.
        var steps = new PretendSteps(step => step == "Plan"
            ? throw new InvalidOperationException("something unexpected")
            : PretendSteps.Fine(step));

        var run = await RunToCompletion(steps);

        Assert.Equal(RunStepState.Failed, State(run, "Plan"));
        Assert.Contains("something unexpected", Step(run, "Plan").Detail);
    }

    [Fact]
    public async Task StartAsync_RunLands_ReportsStartedThenPullRequestOpened()
    {
        var reporter = new PretendReporter();

        await RunToCompletion(new PretendSteps(PretendSteps.Fine), new PretendLanding(), reporter);

        // The two moments a person reading the project board cares about. Nothing says Done:
        // merging the pull request closes the issue and GitHub's own automation moves it.
        Assert.Equal([RunMoment.Started, RunMoment.PullRequestOpened], reporter.Told);
    }

    [Fact]
    public async Task StartAsync_StepFails_ReportsStartedThenFailed()
    {
        var reporter = new PretendReporter();

        var steps = new PretendSteps(step => step == "Edit"
            ? new AgentStepResult { Succeeded = false, Detail = "The change step failed." }
            : PretendSteps.Fine(step));

        await RunToCompletion(steps, new PretendLanding(), reporter);

        Assert.Equal([RunMoment.Started, RunMoment.Failed], reporter.Told);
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
        Assert.Equal([RunMoment.Started], reporter.Told);
    }

    [Fact]
    public async Task StartAsync_RunFinishes_ClosesEventHub()
    {
        // So a browser tab watching this run's transcript is told the story is over, rather than
        // left waiting on a live tail that will now never arrive.
        var hub = new PretendEventHub();

        var run = await RunToCompletion(new PretendSteps(PretendSteps.Fine), events: hub);

        Assert.Contains(run.Id, hub.Closed);
    }

    [Fact]
    public async Task StartAsync_RunFails_ClosesEventHub()
    {
        var hub = new PretendEventHub();

        var steps = new PretendSteps(step => step == "Edit"
            ? new AgentStepResult { Succeeded = false, Detail = "The change step failed." }
            : PretendSteps.Fine(step));

        var run = await RunToCompletion(steps, events: hub);

        Assert.Contains(run.Id, hub.Closed);
    }

    [Fact]
    public async Task StartAsync_DefaultWorkflow_CarriesDefaultList()
    {
        var run = await RunToCompletion(new PretendSteps(PretendSteps.Fine));

        Assert.Equal(
            Workflow.Default.Steps.Select(step => (step.Kind, step.Name, step.Performer)),
            run.Steps.Select(step => (step.Kind, step.Name, step.Performer)));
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

        Assert.Equal("opencode", run.Agent);
        Assert.Equal(("claude", "opus"), AskedFor(run, "Review"));

        foreach (var name in new[] { "Plan", "Edit", "Check" })
        {
            Assert.Equal(("opencode", "anthropic/claude-sonnet-4-5"), AskedFor(run, name));
        }

        // Tool steps are not the agent's, so the choice is not written on them.
        Assert.Equal((null, null), AskedFor(run, "Prepare"));
        Assert.Equal((null, null), AskedFor(run, "Land"));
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

            using var coordinator = Coordinated(
                store, steps, person, landing, workspaces, ApproveList());

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitUntil(
                store, started.Id, run => Step(run, "Approve").StartedAt is not null);

            Assert.Equal(RunState.Idle, waiting.State);
            Assert.Equal(RunStepState.Waiting, State(waiting, "Approve"));
            Assert.NotNull(Step(waiting, "Approve").StartedAt);

            // Nothing after the gate has run, and the machine never answers it itself.
            Assert.Equal(["Plan"], steps.Ran.ToArray());
            Assert.False(landing.WasAsked);
            Assert.Empty(person.Answered);
            Assert.Equal(RunStepState.Waiting, State(waiting, "Edit"));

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

        Assert.Equal("In progress", run.StartedFromStatus);

        await WithFreshStore(store =>
        {
            var stored = StoredRuns.AddWithMoves(store, NewStoredRun().Failed(0, "The repository could not be copied."));

            Assert.Null(store.Find(stored.Id)!.StartedFromStatus);

            return Task.CompletedTask;
        });
    }
}
