using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.GitHub;
using KnowledgeNetwork.Orchestration.Runs;
using KnowledgeNetwork.Orchestration.Settings;
using KnowledgeNetwork.Orchestration.Workspaces;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;

namespace KnowledgeNetwork.Orchestration.Tests;

/// <summary>
/// How a run walks its five steps.
/// </summary>
/// <remarks>
/// The sequencing is the whole subject here, so everything a step actually does is replaced by
/// something that reports an answer immediately. What must hold is that the steps happen in order,
/// and that a failure stops the run <em>visibly</em>: a step nobody will now reach has to look
/// different from one still coming. What one step hands the next is no longer this class's business
/// — the words travel in files, read by the step runner itself.
/// </remarks>
public sealed class RunCoordinatorTests
{
    [Fact]
    public async Task StartAsync_EveryStepSucceeds_FinishesWithPullRequest()
    {
        var steps = new PretendSteps(PretendSteps.Fine);
        var landing = new PretendLanding();
        var run = await RunToCompletion(steps, landing);

        Assert.Equal(
            ["Plan", "Edit", "Check"],
            steps.Ran.ToArray());

        // Everything between prepare, the first step, and land, the last.
        Assert.Equal([1, 2, 3], steps.RanAt.ToArray());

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
    public async Task StartAsync_LandingFails_FailsRun()
    {
        // Failed rather than finished: calling the run finished would hide that nothing was
        // published.
        var landing = new PretendLanding(new LandingResult
        {
            Succeeded = false,
            Detail = "The branch could not be pushed to GitHub, so nothing was published.",
        });

        var run = await RunToCompletion(new PretendSteps(PretendSteps.Fine), landing);

        Assert.Equal(RunStepState.Failed, State(run, "Land"));
        Assert.Equal(RunState.Failed, run.State);
        Assert.Null(run.PullRequestUrl);
        Assert.Contains("could not be pushed", Step(run, "Land").Detail);
    }

    [Fact]
    public async Task StartAsync_StepFails_SkipsRemainingSteps()
    {
        var steps = new PretendSteps(step => step == "Edit"
            ? new AgentStepResult
            {
                Succeeded = false,
                Detail = "The change step failed: the agent finished but changed no files.",
            }
            : PretendSteps.Fine(step));

        var run = await RunToCompletion(steps);

        Assert.Equal(RunStepState.Succeeded, State(run, "Plan"));
        Assert.Equal(RunStepState.Failed, State(run, "Edit"));

        // "Skipped" and "waiting" look different on purpose: a run that failed at step three must
        // not leave two steps looking like they are still coming.
        Assert.Equal(RunStepState.Skipped, State(run, "Check"));
        Assert.Equal(RunStepState.Skipped, State(run, "Land"));

        Assert.Equal(RunState.Failed, run.State);
        Assert.Contains("changed no files", Step(run, "Edit").Detail);

        // Check never ran, rather than running and being ignored.
        Assert.DoesNotContain("Check", steps.Ran);
    }

    [Fact]
    public async Task StartAsync_CheckFails_NeverAsksLanding()
    {
        var landing = new PretendLanding();

        var steps = new PretendSteps(step => step == "Check"
            ? new AgentStepResult { Succeeded = false, Detail = "The check step failed: two tests fail." }
            : PretendSteps.Fine(step));

        var run = await RunToCompletion(steps, landing);

        // The step that makes work public is never even reached. Landing refuses on its own
        // account as well, but a run that failed should not get as far as asking.
        Assert.False(landing.WasAsked);
        Assert.Equal(RunStepState.Skipped, State(run, "Land"));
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
    public async Task DiscardAsync_FinishedRun_ForgetsEventHub()
    {
        // RunToCompletion always discards the run on its way out, which is what this exercises.
        var hub = new PretendEventHub();

        var run = await RunToCompletion(new PretendSteps(PretendSteps.Fine), events: hub);

        Assert.Contains(run.Id, hub.Forgotten);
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
    public async Task StartAsync_ListWithTwoChecks_RunsCheckAtEachPosition()
    {
        var steps = new PretendSteps(PretendSteps.Fine);

        var run = await RunToCompletion(
            steps,
            workflows: new ListSource(AgentStepRunnerTests.Kinds(
                RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Check, RunStepKind.Check, RunStepKind.Land)));

        Assert.Equal(["Plan", "Check", "Check"], steps.Ran.ToArray());
        Assert.Equal([1, 2, 3], steps.RanAt.ToArray());
        Assert.Equal(RunState.Finished, run.State);
    }

    [Fact]
    public async Task StartAsync_RunWithAReview_RunsItAndLands()
    {
        // The writer/reviewer loop the review rounds build on: a Review step in the list runs like
        // any other agent step and never stops the run by itself — a verdict's effect on the run is
        // the step runner's business, tested there.
        var steps = new PretendSteps(PretendSteps.Fine);

        var landing = new PretendLanding();

        var run = await RunToCompletion(
            steps,
            landing,
            workflows: new ListSource(AgentStepRunnerTests.Kinds(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Check,
                RunStepKind.Land)));

        Assert.Equal(["Plan", "Edit", "Review", "Check"], steps.Ran.ToArray());
        Assert.Equal([1, 2, 3, 4], steps.RanAt.ToArray());
        Assert.Equal(RunState.Finished, run.State);
        Assert.True(landing.WasAsked);
        Assert.All(run.Steps, step => Assert.Equal(RunStepState.Succeeded, step.State));
    }

    [Fact]
    public async Task StartAsync_FixStepChangesNothing_Lands()
    {
        // The second Edit is the fix: it found nothing to fix and changed no files, which the step
        // runner judges a success. The run must carry on to its pull request rather than stop.
        var edits = 0;

        var steps = new PretendSteps(step => step == "Edit" && ++edits == 2
            ? new AgentStepResult
            {
                Succeeded = true,
                Detail = "Nothing to fix. Recorded as abcdef1.",
                Commit = "abcdef1234567890",
            }
            : PretendSteps.Fine(step));

        var landing = new PretendLanding();

        var run = await RunToCompletion(
            steps,
            landing,
            workflows: new ListSource(AgentStepRunnerTests.Kinds(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Check,
                RunStepKind.Review,
                RunStepKind.Edit,
                RunStepKind.Check,
                RunStepKind.Land)));

        Assert.Equal(["Plan", "Edit", "Check", "Review", "Edit", "Check"], steps.Ran.ToArray());
        Assert.Equal([1, 2, 3, 4, 5, 6], steps.RanAt.ToArray());
        Assert.Equal(RunState.Finished, run.State);
        Assert.True(landing.WasAsked);
    }

    [Fact]
    public async Task StartAsync_OneReviewRound_RunsThePairAndLands()
    {
        // A run's list comes from the Review setting the moment it starts, so one round puts five
        // agent steps between prepare and land: the review, then the fix, both before the check
        // that judges the fixed code.
        var steps = new PretendSteps(PretendSteps.Fine);

        var landing = new PretendLanding();

        var run = await RunToCompletion(
            steps,
            landing,
            workflows: new DefaultWorkflowSource(
                new FixedOptions<ReviewOptions>(new ReviewOptions { Rounds = 1 })));

        Assert.Equal(["Plan", "Edit", "Review", "Fix", "Check"], steps.Ran.ToArray());
        Assert.Equal([1, 2, 3, 4, 5], steps.RanAt.ToArray());
        Assert.Equal(RunState.Finished, run.State);
        Assert.True(landing.WasAsked);
    }

    [Fact]
    public async Task StartAsync_TwoReviewRounds_RunsEveryStepAndLands()
    {
        // Two rounds of Review and Fix in one list. To the engine the rounds are ordinary steps,
        // each judged by its kind, and the run lands at the end of the second.
        var steps = new PretendSteps(PretendSteps.Fine);
        var landing = new PretendLanding();

        var run = await RunToCompletion(
            steps,
            landing,
            workflows: new ListSource(
            [
                new() { Kind = RunStepKind.Prepare, Name = "Prepare", Performer = RunPerformer.Tool },
                new() { Kind = RunStepKind.Plan, Name = "Plan", Performer = RunPerformer.Agent },
                new() { Kind = RunStepKind.Edit, Name = "Edit", Performer = RunPerformer.Agent },
                new() { Kind = RunStepKind.Review, Name = "Review", Performer = RunPerformer.Agent },
                new() { Kind = RunStepKind.Edit, Name = "Fix", Performer = RunPerformer.Agent },
                new() { Kind = RunStepKind.Review, Name = "Review", Performer = RunPerformer.Agent },
                new() { Kind = RunStepKind.Edit, Name = "Fix", Performer = RunPerformer.Agent },
                new() { Kind = RunStepKind.Check, Name = "Check", Performer = RunPerformer.Agent },
                new() { Kind = RunStepKind.Land, Name = "Land", Performer = RunPerformer.Tool },
            ]));

        Assert.Equal(["Plan", "Edit", "Review", "Fix", "Review", "Fix", "Check"], steps.Ran.ToArray());
        Assert.Equal([1, 2, 3, 4, 5, 6, 7], steps.RanAt.ToArray());
        Assert.Equal(RunState.Finished, run.State);
        Assert.True(landing.WasAsked);
    }

    public static TheoryData<RunStepKind[]> Unrunnable() => new()
    {
        Array.Empty<RunStepKind>(),
        new[] { RunStepKind.Plan, RunStepKind.Edit, RunStepKind.Land },
        new[] { RunStepKind.Prepare, RunStepKind.Edit, RunStepKind.Check },
        new[] { RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Approve, RunStepKind.Edit, RunStepKind.Land },
    };

    [Theory]
    [MemberData(nameof(Unrunnable))]
    public async Task StartAsync_ListNotRunnable_ThrowsBeforeStoring(RunStepKind[] kinds)
    {
        await WithFreshStore(async store =>
        {
            using var coordinator = NewCoordinator(
                store, workflows: new ListSource(AgentStepRunnerTests.Kinds(kinds)));

            var refused = await Assert.ThrowsAsync<ArgumentException>(() =>
                coordinator.StartAsync(new StartRunRequest { Repository = "someone/some-repo" }));

            // A sentence a person can read, not a parameter name.
            Assert.EndsWith(".", refused.Message);
            Assert.Null(refused.ParamName);
            Assert.Empty(store.All());
        });
    }

    [Fact]
    public async Task StartAsync_UnknownAgent_ThrowsBeforeStoring()
    {
        await WithFreshStore(async store =>
        {
            using var coordinator = NewCoordinator(store);

            var refused = await Assert.ThrowsAsync<ArgumentException>(() =>
                coordinator.StartAsync(new StartRunRequest { Repository = "someone/some-repo", Agent = "codex" }));

            // A sentence a person can read, naming what they asked for and what there is.
            Assert.Contains("codex", refused.Message);
            Assert.Contains("claude", refused.Message);
            Assert.Null(refused.ParamName);
            Assert.Empty(store.All());
        });
    }

    [Fact]
    public async Task StartAsync_StepNamesUnknownAgent_RefusedBeforeAnyRunExists()
    {
        // A step may name its own agent (ADR-006). It has to be one this tool can run, checked at
        // start in the same sentence as the run's own, before any run exists.
        await WithFreshStore(async store =>
        {
            var list = new List<WorkflowStep>
            {
                new() { Kind = RunStepKind.Prepare, Name = "Prepare", Performer = RunPerformer.Tool },
                new() { Kind = RunStepKind.Plan, Name = "Plan", Performer = RunPerformer.Agent, Agent = "codex" },
                new() { Kind = RunStepKind.Land, Name = "Land", Performer = RunPerformer.Tool },
            };

            using var coordinator = NewCoordinator(store, workflows: new ListSource(list));

            var refused = await Assert.ThrowsAsync<ArgumentException>(() =>
                coordinator.StartAsync(new StartRunRequest { Repository = "someone/some-repo" }));

            Assert.Contains("codex", refused.Message);
            Assert.Contains("claude", refused.Message);
            Assert.Null(refused.ParamName);
            Assert.Empty(store.All());
        });
    }

    [Fact]
    public async Task StartAsync_StagesGoBackwards_ThrowsBeforeStoring()
    {
        await WithFreshStore(async store =>
        {
            var kinds = AgentStepRunnerTests.Kinds(
                RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Edit, RunStepKind.Check, RunStepKind.Land);

            var backwards = kinds
                .Select((step, index) => index switch
                {
                    2 => step with { Stage = RunStage.Review },
                    3 => step with { Stage = RunStage.Implementation },
                    _ => step,
                })
                .ToList();

            using var coordinator = NewCoordinator(store, workflows: new ListSource(backwards));

            var refused = await Assert.ThrowsAsync<ArgumentException>(() =>
                coordinator.StartAsync(new StartRunRequest { Repository = "someone/some-repo" }));

            Assert.EndsWith(".", refused.Message);
            Assert.Empty(store.All());
        });
    }

    [Fact]
    public async Task StartAsync_LastStepNotInLandStage_ThrowsBeforeStoring()
    {
        await WithFreshStore(async store =>
        {
            var kinds = AgentStepRunnerTests.Kinds(
                RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Edit, RunStepKind.Check, RunStepKind.Land);

            var landOutOfStage = kinds
                .Select((step, index) => index == 4 ? step with { Stage = RunStage.Review } : step)
                .ToList();

            using var coordinator = NewCoordinator(store, workflows: new ListSource(landOutOfStage));

            var refused = await Assert.ThrowsAsync<ArgumentException>(() =>
                coordinator.StartAsync(new StartRunRequest { Repository = "someone/some-repo" }));

            Assert.EndsWith(".", refused.Message);
            Assert.Empty(store.All());
        });
    }

    /// <summary>
    /// A restart loses every working-copy handle held in memory, while the folders stay on disk.
    /// Discard has to give those folders back all the same.
    /// </summary>
    [Fact]
    public async Task DiscardAsync_AfterRestart_ReleasesStoredWorkingCopy()
    {
        var folder = Directory.CreateTempSubdirectory("kn-coordinator-").FullName;
        var database = Path.Combine(folder, "runs.db");

        try
        {
            var run = NewStoredRun()
                .Succeeded(0, "Copied the repository and cut a branch.")
                with
                {
                    Directory = Path.Combine(folder, "runs", "31-aaaaaaaa"),
                    Branch = "run/31-the-agent-steps-aaaaaaaa",
                    BaseBranch = "main",
                    BaseCommit = PretendCommits.Head,
                };

            var first = new SqliteRunStore(database, NullLogger<SqliteRunStore>.Instance);

            using (NewCoordinator(first))
            {
                first.Add(run);
            }

            // A second coordinator on the same file is what the tool looks like after a restart:
            // the run is stored, but no handle to its working copy is held anywhere.
            var store = new SqliteRunStore(database, NullLogger<SqliteRunStore>.Instance);
            var workspaces = new PretendWorkspaces();

            using var after = NewCoordinator(store, workspaces: workspaces);

            Assert.True(await after.DiscardAsync(run.Id));

            var released = Assert.Single(workspaces.Released);

            Assert.Equal(run.Directory, released.Directory);
            Assert.Equal(run.Branch, released.Branch);
            Assert.Equal(run.BaseCommit, released.BaseCommit);
            Assert.Null(store.Find(run.Id));
        }
        finally
        {
            SqliteConnection.ClearAllPools();

            try
            {
                Directory.Delete(folder, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    [Fact]
    public async Task DiscardAsync_NoWorkingCopy_ReleasesNothing()
    {
        await WithFreshStore(async store =>
        {
            var workspaces = new PretendWorkspaces();

            using var coordinator = NewCoordinator(store, workspaces: workspaces);

            var run = NewStoredRun().Failed(0, "The repository could not be copied.");

            store.Add(run);

            Assert.True(await coordinator.DiscardAsync(run.Id));

            Assert.Empty(workspaces.Released);
            Assert.Null(store.Find(run.Id));
        });
    }

    /// <summary>
    /// The startup visit that ends whatever a restart left mid-step. No agent survives a
    /// restart, so a run left "running" would otherwise sit that way forever.
    /// </summary>
    [Fact]
    public async Task EndInterruptedRunsAsync_StepRunning_FailsItAndSkipsRest()
    {
        await WithFreshStore(async store =>
        {
            var reporter = new PretendReporter();

            using var coordinator = NewCoordinator(store, reporter);

            var run = NewStoredRun()
                .Succeeded(0, "Copied the repository and cut a branch.")
                .Starting(1);

            store.Add(run);

            await coordinator.EndInterruptedRunsAsync();

            var after = store.Find(run.Id)!;

            Assert.Equal(RunStepState.Succeeded, State(after, "Prepare"));
            Assert.Equal(RunStepState.Failed, State(after, "Plan"));
            Assert.Equal(
                "The tool was stopped before this step finished.",
                Step(after, "Plan").Detail);

            // "Skipped" and "waiting" look different on purpose: a step nobody will now reach
            // must not look like it is still coming.
            Assert.Equal(RunStepState.Skipped, State(after, "Edit"));
            Assert.Equal(RunStepState.Skipped, State(after, "Check"));
            Assert.Equal(RunStepState.Skipped, State(after, "Land"));

            // Moving a card because a machine had a bad minute is worse than leaving it where its
            // owner put it, so the board is never told about this.
            Assert.Empty(reporter.Told);
        });
    }

    [Fact]
    public async Task EndInterruptedRunsAsync_FinishedRun_LeavesItUnchanged()
    {
        await WithFreshStore(async store =>
        {
            var reporter = new PretendReporter();

            using var coordinator = NewCoordinator(store, reporter);

            var finished = NewStoredRun()
                .Succeeded(0, "Copied the repository and cut a branch.")
                .Succeeded(1, "Wrote a plan.")
                .Succeeded(2, "Made the change.")
                .Succeeded(3, "The checks passed.")
                .Succeeded(4, "Pushed the branch and opened pull request #50.") with
            {
                PullRequestNumber = 50,
                PullRequestUrl = "https://github.com/someone/some-repo/pull/50",
            };

            store.Add(finished);

            await coordinator.EndInterruptedRunsAsync();

            var after = store.Find(finished.Id)!;

            Assert.Equal(RunState.Finished, after.State);
            Assert.Equal(50, after.PullRequestNumber);
            Assert.Equal("https://github.com/someone/some-repo/pull/50", after.PullRequestUrl);

            foreach (var step in after.Steps)
            {
                Assert.Equal(RunStepState.Succeeded, step.State);
            }

            Assert.Empty(reporter.Told);
        });
    }

    [Fact]
    public async Task EndInterruptedRunsAsync_Always_ClosesEveryTranscript()
    {
        await WithFreshStore(async store =>
        {
            var hub = new PretendEventHub();

            using var coordinator = NewCoordinator(store, events: hub);

            var running = NewStoredRun("aaaaaaaa").Starting(1);
            var finished = NewStoredRun("bbbbbbbb")
                .Succeeded(0, "Copied the repository and cut a branch.")
                .Succeeded(1, "Wrote a plan.")
                .Succeeded(2, "Made the change.")
                .Succeeded(3, "The checks passed.")
                .Succeeded(4, "Pushed the branch and opened pull request #50.");

            store.Add(running);
            store.Add(finished);

            await coordinator.EndInterruptedRunsAsync();

            Assert.Contains(running.Id, hub.Closed);
            Assert.Contains(finished.Id, hub.Closed);
        });
    }

    [Fact]
    public async Task EndInterruptedRunsAsync_EmptyStore_DoesNothing()
    {
        await WithFreshStore(async store =>
        {
            var reporter = new PretendReporter();

            using var coordinator = NewCoordinator(store, reporter);

            await coordinator.EndInterruptedRunsAsync();

            Assert.Empty(store.All());
            Assert.Empty(reporter.Told);
        });
    }

    /// <summary>
    /// Merging is the last thing a person does with a run, and the only act here they trigger
    /// rather than watch. The pull request is merged, the card may move, and the run goes.
    /// </summary>
    [Fact]
    public async Task MergeAsync_FinishedRun_MergesReportsAndDiscards()
    {
        await WithFreshStore(async store =>
        {
            var pullRequests = new PretendPullRequests();
            var reporter = new PretendReporter();

            using var coordinator = NewCoordinator(store, reporter, pullRequests: pullRequests);

            var run = FinishedRun();
            store.Add(run);

            var result = await coordinator.MergeAsync(run.Id);

            Assert.NotNull(result);
            Assert.True(result.Succeeded);

            // The merge names the repository and the pull request, and nothing else.
            Assert.Equal(("someone/some-repo", 50), pullRequests.Merged);

            // The one moment the tool writes because a person chose it: the card is done.
            Assert.Equal([RunMoment.PullRequestMerged], reporter.Told);

            // Nothing is left on the run board. The pull request it was waiting on is merged.
            Assert.Null(store.Find(run.Id));
        });
    }

    [Fact]
    public async Task MergeAsync_RunWithoutPullRequest_RefusesAndKeepsRun()
    {
        await WithFreshStore(async store =>
        {
            var pullRequests = new PretendPullRequests();

            using var coordinator = NewCoordinator(store, pullRequests: pullRequests);

            var run = NewStoredRun();
            store.Add(run);

            var result = await coordinator.MergeAsync(run.Id);

            Assert.NotNull(result);
            Assert.False(result.Succeeded);
            Assert.Contains("no pull request", result.Detail);

            // GitHub was never asked, and the run is still there.
            Assert.Null(pullRequests.Merged);
            Assert.NotNull(store.Find(run.Id));
        });
    }

    [Fact]
    public async Task MergeAsync_GitHubRefuses_LeavesRunAlone()
    {
        await WithFreshStore(async store =>
        {
            var pullRequests = new PretendPullRequests { RefuseMerge = "Pull request is not mergeable." };
            var reporter = new PretendReporter();

            using var coordinator = NewCoordinator(store, reporter, pullRequests: pullRequests);

            var run = FinishedRun();
            store.Add(run);

            await Assert.ThrowsAsync<GitHubCliException>(() => coordinator.MergeAsync(run.Id));

            // A refused merge changes nothing: the card is not moved and the run is not forgotten,
            // so the person can see why and try again.
            Assert.Empty(reporter.Told);
            Assert.NotNull(store.Find(run.Id));
        });
    }

    [Fact]
    public async Task MergeAsync_NoSuchRun_ReturnsNull()
    {
        await WithFreshStore(async store =>
        {
            using var coordinator = NewCoordinator(store);

            Assert.Null(await coordinator.MergeAsync("nope"));
        });
    }

    private static async Task<Run> RunToCompletion(
        IAgentStepRunner steps,
        ILandingStep? landing = null,
        IRunStatusReporter? reporter = null,
        IRunEventHub? events = null,
        IStepCommits? commits = null,
        IWorkflowSource? workflows = null)
    {
        return await WithFreshStore(async store =>
        {
            var workspaces = new PretendWorkspaces();

            using var coordinator = new RunCoordinator(
                store,
                workspaces,
                new PretendBriefs(),
                steps,
                new TestAgentRegistry(ScriptedAgent.Saying("")),
                landing ?? new PretendLanding(),
                new PretendPullRequests(),
                commits ?? new PretendCommits(),
                reporter ?? new PretendReporter(),
                events ?? new PretendEventHub(),
                workflows ?? new DefaultWorkflowSource(new FixedOptions<ReviewOptions>(new ReviewOptions())),
                NullLogger<RunCoordinator>.Instance);

            var started = await coordinator.StartAsync(new StartRunRequest
            {
                Repository = "someone/some-repo",
                CardNumber = 31,
                CardTitle = "The agent steps",
            });

            // The run happens on its own task, because a first clone takes minutes and nothing
            // should wait on that to draw a card. So this waits for it rather than assuming it is
            // done.
            for (var attempt = 0; attempt < 100; attempt++)
            {
                var current = store.Find(started.Id)!;

                if (current.State is RunState.Failed or RunState.Finished)
                {
                    // Also the only place the pretend working copy gets cleaned up, which
                    // exercises discarding a run at the same time.
                    await coordinator.DiscardAsync(started.Id);

                    Assert.Single(workspaces.Released);

                    return current;
                }

                await Task.Delay(50);
            }

            throw new TimeoutException("The run never settled.");
        });
    }

    /// <summary>
    /// A fresh <see cref="SqliteRunStore"/> on its own temporary file, per the rule that tests
    /// never touch this machine's own <c>%LocalAppData%\KnowledgeNetwork-Code</c>.
    /// </summary>
    private static Task WithFreshStore(Func<SqliteRunStore, Task> body) =>
        WithFreshStore(async store =>
        {
            await body(store);

            return true;
        });

    private static async Task<T> WithFreshStore<T>(Func<SqliteRunStore, Task<T>> body)
    {
        var folder = Directory.CreateTempSubdirectory("kn-coordinator-").FullName;

        try
        {
            var store = new SqliteRunStore(
                Path.Combine(folder, "runs.db"), NullLogger<SqliteRunStore>.Instance);

            return await body(store);
        }
        finally
        {
            // The pool otherwise keeps the file open and the delete below fails.
            SqliteConnection.ClearAllPools();

            try
            {
                Directory.Delete(folder, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    private static Run NewStoredRun(string id = "aaaaaaaa") => new()
    {
        Id = id,
        Repository = "someone/some-repo",
        CardNumber = 31,
        CardTitle = "The agent steps",
        StartedAt = DateTimeOffset.UtcNow,
        Steps = Workflow.Default.NewSteps(),
    };

    /// <summary>A run that walked every step and opened a pull request — what Merge acts on.</summary>
    private static Run FinishedRun() => NewStoredRun()
        .Succeeded(0, "Copied the repository and cut a branch.")
        .Succeeded(1, "Wrote a plan.")
        .Succeeded(2, "Made the change.")
        .Succeeded(3, "The checks passed.")
        .Succeeded(4, "Pushed the branch and opened pull request #50.") with
    {
        PullRequestNumber = 50,
        PullRequestUrl = "https://github.com/someone/some-repo/pull/50",
    };

    /// <summary>A coordinator whose only interesting dependency is the store it is given — for
    /// tests of <see cref="RunCoordinator.EndInterruptedRunsAsync"/>, which never launches a step.</summary>
    private static RunCoordinator NewCoordinator(
        IRunStore store,
        IRunStatusReporter? reporter = null,
        IRunEventHub? events = null,
        IWorkspaceProvider? workspaces = null,
        IWorkflowSource? workflows = null,
        IPullRequestClient? pullRequests = null) =>
        new(
            store,
            workspaces ?? new PretendWorkspaces(),
            new PretendBriefs(),
            new PretendSteps(PretendSteps.Fine),
            new TestAgentRegistry(ScriptedAgent.Saying("")),
            new PretendLanding(),
            pullRequests ?? new PretendPullRequests(),
            new PretendCommits(),
            reporter ?? new PretendReporter(),
            events ?? new PretendEventHub(),
            workflows ?? new DefaultWorkflowSource(new FixedOptions<ReviewOptions>(new ReviewOptions())),
            NullLogger<RunCoordinator>.Instance);

    private static RunStep Step(Run run, string name) =>
        run.Steps.Single(step => step.Name == name);

    private static RunStepState State(Run run, string name) => Step(run, name).State;

    /// <summary>A workflow source that answers with a list the test chose.</summary>
    private sealed class ListSource(IReadOnlyList<WorkflowStep> steps) : IWorkflowSource
    {
        public IReadOnlyList<WorkflowStep> Steps() => steps;
    }
}
