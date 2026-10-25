using System.Collections.Concurrent;
using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.GitHub;
using KnowledgeNetwork.Orchestration.Power;
using KnowledgeNetwork.Orchestration.Processes;
using KnowledgeNetwork.Orchestration.Runs.PullRequestText;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.Runs.StepRunning;
using KnowledgeNetwork.Orchestration.Workspaces;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.IntegrationTests.Runs.Coordination;

public sealed class RunCoordinatorStartAsyncLandTests : RunCoordinatorTestsBase
{
    [Fact]
    public async Task StartAsync_ConflictAfterThreeResolves_WaitsAtADecideBeforeLand()
    {
        // The bound reaches the walk and the board: three Resolves, then a Decide directly before
        // Land, whose sentence names the file and the rounds.
        await WithFreshStore(async store =>
        {
            var landing = new PretendLanding();
            var baseMerge = new PretendBaseMerge(["README.md"], ["one.txt"], ["two.txt"], ["three.txt"]);

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithLanding(landing)
                .WithBaseMerge(baseMerge)
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);

            waiting.State.ShouldBe(RunState.Idle);
            waiting.Steps.Count(step => step.Name == "Resolve").ShouldBe(3);

            var decide = waiting.Steps.Single(step => step.Name == "Decide");

            decide.Kind.ShouldBe(RunStepKind.Approve);
            decide.Performer.ShouldBe(RunPerformer.Person);
            decide.Origin.ShouldBe(RunStepOrigin.LandLoop);
            decide.Round.ShouldBe(3);
            decide.Detail.ShouldNotBeNull().ShouldContain("three.txt", Case.Sensitive);
            decide.Detail.ShouldContain("three rounds", Case.Sensitive);
            landing.WasAsked.ShouldBeFalse();

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_LandFailsHoldingAPullRequest_KeepsItsNumber()
    {
        // Landing found the run's pull request and could not finish it. The number is saved with
        // Land's failure, so the board links it and Discard can close it.
        var run = await RunToCompletion(
            new PretendSteps(PretendSteps.Fine),
            new PretendLanding(new LandingResult
            {
                Succeeded = false,
                Detail = "Pull request #77 could not be marked ready for review.",
                PullRequestNumber = 77,
                PullRequestUrl = "https://github.com/someone/some-repo/pull/77",
            }),
            workflows: NoBlockList(),
            discard: false);

        run.State.ShouldBe(RunState.Failed);
        run.Steps[^1].State.ShouldBe(RunStepState.Failed);
        run.PullRequestNumber.ShouldBe(77);
        run.PullRequestUrl.ShouldBe("https://github.com/someone/some-repo/pull/77");
    }

    [Fact]
    public async Task StartAsync_LandedRun_RebuildsTheRunBlockWithTheLandingStepDone()
    {
        // Landing writes the description while its own step is still running, so the coordinator
        // rebuilds it from the finished run, whose last step is done with its sentence.
        var pullRequests = new PretendPullRequests();

        var run = await RunToCompletion(
            new PretendSteps(PretendSteps.Fine),
            pullRequests: pullRequests,
            workflows: new ListSource(WorkflowStepsBuilder.OfKinds(
                RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Review, RunStepKind.Land)),
            discard: false);

        run.State.ShouldBe(RunState.Finished);

        var landing = LandedBlock(pullRequests);

        landing.Name.ShouldBe("land");
        landing.State.ShouldBe("done");
        landing.Sentence.ShouldBe(Step(run, "Land").Detail);
    }

    /// <summary>The landing step of the last rebuilt run block.</summary>
    private static RunBlockStep LandedBlock(PretendPullRequests pullRequests)
    {
        pullRequests.Updated.ShouldNotBeEmpty();

        return RunBlockReader.Read(pullRequests.Updated[^1].Body).ShouldNotBeNull().Steps[^1];
    }
}
