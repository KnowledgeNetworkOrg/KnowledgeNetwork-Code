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
    /// <summary>Starts a run, waits for it to end, and returns it without discarding it, so its moves can be read.</summary>
    [Fact]
    public async Task StartAsync_NoConflict_LandsWithoutAResolve()
    {
        var landing = new PretendLanding();
        var baseMerge = new PretendBaseMerge();

        var run = await RunToCompletion(new PretendSteps(PretendSteps.Fine), landing, baseMerge: baseMerge);

        Assert.Equal(RunState.Finished, run.State);
        Assert.True(landing.WasAsked);
        Assert.DoesNotContain(run.Steps, step => step.Name == "Resolve");
        Assert.Equal(1, baseMerge.Trials);
    }

    [Fact]
    public async Task StartAsync_LandFailsHoldingAPullRequest_KeepsItsNumber()
    {
        // Landing found the run's pull request and could not finish it. The number is saved with
        // Land's failure, so the board links it and Discard can close it (#194). No review, so no
        // draft: the run held no number before Land.
        var run = await RunToCompletion(
            new PretendSteps(PretendSteps.Fine),
            new PretendLanding(new LandingResult
            {
                Succeeded = false,
                Detail = "Pull request #77 could not be marked ready for review.",
                PullRequestNumber = 77,
                PullRequestUrl = "https://github.com/someone/some-repo/pull/77",
            }),
            workflows: NoReviewList(),
            discard: false);

        Assert.Equal(RunState.Failed, run.State);
        Assert.Equal(RunStepState.Failed, run.Steps[^1].State);
        Assert.Equal(77, run.PullRequestNumber);
        Assert.Equal("https://github.com/someone/some-repo/pull/77", run.PullRequestUrl);
    }

    [Fact]
    public async Task StartAsync_Conflict_InsertsAResolveThenACheckBeforeLand()
    {
        // The base conflicts, so a Resolve is inserted directly before Land, and the Check inserted
        // after it runs before Land is reached again. The second trial is clean, so it lands.
        var landing = new PretendLanding();
        var baseMerge = new PretendBaseMerge(["README.md"], []);

        var run = await RunToCompletion(new PretendSteps(PretendSteps.Fine), landing, baseMerge: baseMerge);

        Assert.Equal(RunState.Finished, run.State);

        var names = run.Steps.Select(step => step.Name).ToList();
        var resolveAt = names.IndexOf("Resolve");

        Assert.True(resolveAt >= 0, "no Resolve was inserted");
        Assert.Equal("Check", names[resolveAt + 1]);
        Assert.Equal("Land", names[resolveAt + 2]);

        Assert.Equal((RunStepOrigin.LandLoop, 1), (run.Steps[resolveAt].Origin, run.Steps[resolveAt].Round));
        Assert.Equal((RunStepOrigin.LandLoop, 1), (run.Steps[resolveAt + 1].Origin, run.Steps[resolveAt + 1].Round));
        Assert.True(baseMerge.Trials >= 2);
    }

    [Fact]
    public async Task StartAsync_ConflictAfterThreeResolves_WaitsAtADecideBeforeLand()
    {
        // Three is the bound: a conflict after three Resolves stops at a Decide directly before
        // Land rather than resolving again, and the reason names the files.
        await WithFreshStore(async store =>
        {
            var landing = new PretendLanding();
            var baseMerge = new PretendBaseMerge(["README.md"]);

            using var coordinator = Coordinated(
                store, new PretendSteps(PretendSteps.Fine), new PretendPersonSteps(), landing,
                new PretendWorkspaces(), new DefaultWorkflowSource(), baseMerge: baseMerge);

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide" && step.StartedAt is not null));

            Assert.Equal(RunState.Idle, waiting.State);
            Assert.Equal(3, waiting.Steps.Count(step => step.Name == "Resolve"));

            var decide = waiting.Steps.Single(step => step.Name == "Decide");

            Assert.Equal(RunStepKind.Approve, decide.Kind);
            Assert.Equal(RunPerformer.Person, decide.Performer);
            Assert.Equal(RunStepOrigin.LandLoop, decide.Origin);
            Assert.Equal(3, decide.Round);
            Assert.Contains("README.md", decide.Detail);
            Assert.Contains("three rounds", decide.Detail);
            Assert.False(landing.WasAsked);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_CheckAfterAResolveFails_GoesRoundTheCheckLoop()
    {
        // The Check inserted after a Resolve is an ordinary Check: a FAIL is the check loop's, a Fix
        // and another Check, not a fourth Resolve.
        await WithFreshStore(async store =>
        {
            var landing = new PretendLanding();
            var baseMerge = new PretendBaseMerge(["README.md"], []);
            var landChecks = 0;

            var steps = new ShapedSteps((run, position) =>
            {
                var step = run.Steps[position];

                if (step is { Kind: RunStepKind.Check, Origin: RunStepOrigin.LandLoop })
                {
                    landChecks++;

                    return landChecks == 1
                        ? new AgentStepResult
                        {
                            Succeeded = false,
                            Detail = "The check step failed: the resolution broke the build.",
                            Commit = "abcdef1234567890",
                            CheckVerdict = CheckVerdict.Fail,
                        }
                        : PretendSteps.Fine(step.Name) with { CheckVerdict = CheckVerdict.Pass };
                }

                return PretendSteps.Fine(step.Name);
            });

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), landing,
                new PretendWorkspaces(), new DefaultWorkflowSource(), baseMerge: baseMerge);

            var started = await coordinator.StartAsync(Request());
            var finished = await WaitUntil(
                store, started.Id, run => run.State is RunState.Finished or RunState.Failed);

            Assert.Equal(RunState.Finished, finished.State);
            Assert.True(landing.WasAsked);

            var landCheckAt = finished.Steps.ToList().FindIndex(
                step => step is { Kind: RunStepKind.Check, Origin: RunStepOrigin.LandLoop });
            var next = finished.Steps[landCheckAt + 1];

            Assert.Equal((RunStepKind.Edit, RunStepOrigin.CheckLoop), (next.Kind, next.Origin));

            await coordinator.DiscardAsync(started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_LandedRun_RebuildsTheRunBlockWithTheLandingStepDone()
    {
        // Landing writes the description while its own step is still running, so the block it
        // leaves names the landing step as running. The coordinator rebuilds it from the finished
        // run, whose last step is done with its sentence, which is what a computer with no record
        // reads to draw a done card.
        var pullRequests = new PretendPullRequests();

        var run = await RunToCompletion(
            new PretendSteps(PretendSteps.Fine),
            pullRequests: pullRequests,
            workflows: new ListSource(AgentStepRunnerTests.Kinds(
                RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Review, RunStepKind.Land)),
            discard: false);

        Assert.Equal(RunState.Finished, run.State);

        // The rebuild follows the move that finishes the run, so a run already shown as finished
        // is waited past until the block it rebuilt carries the landing step done.
        var landing = await LandedBlockAsync(pullRequests);

        Assert.Equal("land", landing.Name);
        Assert.Equal("done", landing.State);
        Assert.Equal(Step(run, "Land").Detail, landing.Sentence);
    }

    /// <summary>The landing step of the last rebuilt run block, once it has been rebuilt.</summary>
    private static async Task<RunBlockStep> LandedBlockAsync(PretendPullRequests pullRequests)
    {
        RunBlockStep? landing = null;

        await Eventually(() =>
            pullRequests.Updated.Count > 0
            && RunBlockReader.Read(pullRequests.Updated[^1].Body) is { Steps.Count: > 0 } block
            && (landing = block.Steps[^1]).State == "done");

        return landing!;
    }

    [Fact]
    public async Task StartAsync_FetchFails_StopsWithoutLanding()
    {
        // The conflict could not be checked, so nothing is published: the same shape as a failed
        // push, and a retry tries the trial again.
        await WithFreshStore(async store =>
        {
            var landing = new PretendLanding();
            var baseMerge = new PretendBaseMerge { RefuseFetch = true };

            using var coordinator = Coordinated(
                store, new PretendSteps(PretendSteps.Fine), new PretendPersonSteps(), landing,
                new PretendWorkspaces(), new DefaultWorkflowSource(), baseMerge: baseMerge);

            var started = await coordinator.StartAsync(Request());
            var stopped = await WaitUntil(store, started.Id, run => run.State is RunState.Failed);

            Assert.False(landing.WasAsked);
            Assert.Equal(RunStepState.Failed, State(stopped, "Land"));
            Assert.Contains("could not be checked", Step(stopped, "Land").Detail);

            await coordinator.DiscardAsync(started.Id);
        });
    }
}
