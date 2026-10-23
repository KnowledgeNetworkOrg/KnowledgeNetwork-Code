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

public sealed partial class RunCoordinatorTests
{
    /// <summary>Starts a run, waits for it to end, and returns it without discarding it, so its moves can be read.</summary>
    [Fact]
    public async Task StartAsync_NoConflict_LandsWithoutAResolve()
    {
        var landing = new PretendLanding();
        var baseMerge = new PretendBaseMerge();

        var run = await RunToCompletion(new PretendSteps(PretendSteps.Fine), landing, baseMerge: baseMerge);

        run.State.ShouldBe(RunState.Finished);
        landing.WasAsked.ShouldBeTrue();
        run.Steps.ShouldNotContain(step => step.Name == "Resolve");
        baseMerge.Trials.ShouldBe(1);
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
            workflows: NoBlockList(),
            discard: false);

        run.State.ShouldBe(RunState.Failed);
        run.Steps[^1].State.ShouldBe(RunStepState.Failed);
        run.PullRequestNumber.ShouldBe(77);
        run.PullRequestUrl.ShouldBe("https://github.com/someone/some-repo/pull/77");
    }

    [Fact]
    public async Task StartAsync_Conflict_InsertsAResolveThenACheckBeforeLand()
    {
        // The base conflicts, so a Resolve is inserted directly before Land, and the Check inserted
        // after it runs before Land is reached again. The second trial is clean, so it lands.
        var landing = new PretendLanding();
        var baseMerge = new PretendBaseMerge(["README.md"], []);

        var run = await RunToCompletion(new PretendSteps(PretendSteps.Fine), landing, baseMerge: baseMerge);

        run.State.ShouldBe(RunState.Finished);

        var names = run.Steps.Select(step => step.Name).ToList();
        var resolveAt = names.IndexOf("Resolve");

        (resolveAt >= 0).ShouldBeTrue("no Resolve was inserted");
        names[resolveAt + 1].ShouldBe("Check");
        names[resolveAt + 2].ShouldBe("Land");

        (run.Steps[resolveAt].Origin, run.Steps[resolveAt].Round).ShouldBe((RunStepOrigin.LandLoop, 1));
        (run.Steps[resolveAt + 1].Origin, run.Steps[resolveAt + 1].Round).ShouldBe((RunStepOrigin.LandLoop, 1));
        (baseMerge.Trials >= 2).ShouldBeTrue();
    }

    [Fact]
    public async Task StartAsync_ConflictAfterThreeResolves_WaitsAtADecideBeforeLand()
    {
        // Three is the bound: a conflict after three Resolves stops at a Decide directly before
        // Land rather than resolving again, and the reason names the files.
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
    public async Task StartAsync_CheckAfterAResolveFails_GoesRoundTheLandLoop()
    {
        // The Check inserted after a Resolve is the Land loop's: a FAIL adds its own Fix, marked so
        // it never opens the base merge, and another Check, not a fourth Resolve.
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

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithLanding(landing)
                .WithBaseMerge(baseMerge)
                .Build();

            var started = await coordinator.StartAsync(Request());
            var finished = await WaitForEnd(store, started.Id);

            finished.State.ShouldBe(RunState.Finished);
            landing.WasAsked.ShouldBeTrue();

            var landCheckAt = finished.Steps.ToList().FindIndex(
                step => step is { Kind: RunStepKind.Check, Origin: RunStepOrigin.LandLoop });
            finished.Steps[landCheckAt].State.ShouldBe(RunStepState.FixRequested);
            var next = finished.Steps[landCheckAt + 1];

            (next.Kind, next.Origin).ShouldBe((RunStepKind.Edit, RunStepOrigin.LandLoop));
            next.ForACheck.ShouldBe(true);
            (finished.Steps[landCheckAt + 2].Kind, finished.Steps[landCheckAt + 2].Origin)
                .ShouldBe((RunStepKind.Check, RunStepOrigin.LandLoop));

            await coordinator.DiscardAsync(started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_TheSameFileConflictsAgainAfterAResolve_WaitsAtADecideNamingIt()
    {
        // The base moved under the file the Resolve just fixed, so another Resolve would try the same
        // fix again: the person decides instead, and the decision names the file.
        await WithFreshStore(async store =>
        {
            var landing = new PretendLanding();
            var baseMerge = new PretendBaseMerge(["README.md"], ["README.md"]);

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithLanding(landing)
                .WithBaseMerge(baseMerge)
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);

            waiting.Steps.Count(step => step.Name == "Resolve").ShouldBe(1);

            var decide = waiting.Steps.Single(step => step.Name == "Decide");

            decide.Origin.ShouldBe(RunStepOrigin.LandLoop);
            decide.ForACheck.ShouldBeNull();
            decide.Detail.ShouldNotBeNull().ShouldContain("changed again", Case.Sensitive);
            decide.Detail.ShouldContain("README.md", Case.Sensitive);
            decide.ConflictedFiles.ShouldBe(["README.md"]);
            landing.WasAsked.ShouldBeFalse();

            await Cleared(coordinator, started.Id);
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
            workflows: new ListSource(WorkflowStepsBuilder.OfKinds(
                RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Review, RunStepKind.Land)),
            discard: false);

        run.State.ShouldBe(RunState.Finished);

        // The rebuild follows the move that finishes the run, so a run already shown as finished
        // is waited past until the block it rebuilt carries the landing step done.
        var landing = await LandedBlockAsync(pullRequests);

        landing.Name.ShouldBe("land");
        landing.State.ShouldBe("done");
        landing.Sentence.ShouldBe(Step(run, "Land").Detail);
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

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithLanding(landing)
                .WithBaseMerge(baseMerge)
                .Build();

            var started = await coordinator.StartAsync(Request());
            var stopped = await WaitUntil(store, started.Id, run => run.State is RunState.Failed);

            landing.WasAsked.ShouldBeFalse();
            State(stopped, "Land").ShouldBe(RunStepState.Failed);
            Step(stopped, "Land").Detail.ShouldNotBeNull().ShouldContain("could not be checked", Case.Sensitive);

            await coordinator.DiscardAsync(started.Id);
        });
    }
}
