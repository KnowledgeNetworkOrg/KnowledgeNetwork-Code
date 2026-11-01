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
    public async Task StartAsync_NothingToPublishWithADraft_RebuildsTheClosedDraftAsFinished()
    {
        // The run had a draft open before Land. Land published nothing and cleared the number, so
        // the closed draft would otherwise still say the run was under way.
        var pullRequests = new PretendPullRequests();

        var landing = new PretendLanding(new LandingResult
        {
            Succeeded = true,
            Detail = "There was nothing to publish.",
            PullRequestNumber = null,
        });

        var run = await RunToCompletion(
            new PretendSteps(PretendSteps.Fine),
            landing,
            pullRequests: pullRequests);

        run.State.ShouldBe(RunState.Finished);
        run.PullRequestNumber.ShouldBeNull();
        pullRequests.Updated.ShouldNotBeEmpty();
        RunBlockReader.Read(pullRequests.Updated[^1].Body)!.State.ShouldBe("finished");
    }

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
    public async Task StartAsync_ExhaustiveResolveWithACleanTrial_RunsTheLandReviewersSideBySideThenLands()
    {
        // The trial conflicts once, the Resolve's Check passes, and the Land loop's two reviewers
        // read that change side by side before Land.
        var steps = new LandReviewPairSteps();

        var run = await RunToCompletion(
            steps,
            baseMerge: new PretendBaseMerge(["README.md"], []),
            request: Request(ReviewLevels.ExhaustiveName));

        run.State.ShouldBe(RunState.Finished);

        var landReviews = run.Steps
            .Where(step => step.Kind == RunStepKind.Review && step.Origin == RunStepOrigin.LandLoop)
            .ToList();

        landReviews.Count.ShouldBe(2);
        landReviews.Select(step => step.ReviewerRole).ShouldBe([ReviewerRole.Journey, ReviewerRole.Second]);
        landReviews.ShouldAllBe(step => step.State == RunStepState.Succeeded);
        steps.MostAtOnce.ShouldBe(2);

        var journey = run.Steps
            .Select((step, at) => (step, at))
            .First(entry =>
                entry.step.Kind == RunStepKind.Review && entry.step.Origin == RunStepOrigin.LandLoop
                && entry.step.ReviewerRole == ReviewerRole.Journey)
            .at;
        var second = run.Steps
            .Select((step, at) => (step, at))
            .First(entry =>
                entry.step.Kind == RunStepKind.Review && entry.step.Origin == RunStepOrigin.LandLoop
                && entry.step.ReviewerRole == ReviewerRole.Second)
            .at;

        LoopRules.PartnerOf(run, journey).ShouldBe(second);
        LoopRules.PartnerOf(run, second).ShouldBe(journey);
        run.Steps.Count(step => step.Kind == RunStepKind.Land).ShouldBe(1);

        var land = run.Steps.Count - 1;

        run.Steps[land].Kind.ShouldBe(RunStepKind.Land);
        run.Steps[land - 1].Origin.ShouldBe(RunStepOrigin.LandLoop);
        run.Steps[land - 2].Origin.ShouldBe(RunStepOrigin.LandLoop);
        run.Steps.Count(step => step.Kind == RunStepKind.Review && step.Origin == RunStepOrigin.LandLoop)
            .ShouldBe(2);
    }

    [Fact]
    public async Task StartAsync_ALandReviewerWithAFinding_RunsOneFixAndACheckThenLandsWithoutASecondReview()
    {
        // The Land journey reviewer finds something; one Fix and the Land loop's Check follow, and
        // no second review is added.
        var steps = ReviewedByTwo((role, before, fine) =>
            role == ReviewerRole.Journey && before == 1
                ? fine with
                {
                    Verdict = ReviewVerdict.Revise,
                    Findings = new StepFindings
                    {
                        Reports =
                        [
                            new FindingReport
                            {
                                Bucket = FindingBucket.MustFix,
                                What = "The resolution drops the base branch's change.",
                                File = "README.md",
                                Line = 1,
                            },
                        ],
                    },
                }
                : fine);

        var run = await RunToCompletion(
            steps,
            baseMerge: new PretendBaseMerge(["README.md"], []),
            request: Request(ReviewLevels.ExhaustiveName));

        run.State.ShouldBe(RunState.Finished);

        var landReviews = run.Steps
            .Where(step => step.Kind == RunStepKind.Review && step.Origin == RunStepOrigin.LandLoop)
            .ToList();

        landReviews.Count.ShouldBe(2);

        var fixes = run.Steps
            .Where(step => step.Kind == RunStepKind.Edit && step.Origin == RunStepOrigin.LandLoop
                && step.ForTheLandReview == true)
            .ToList();

        fixes.ShouldHaveSingleItem();
        fixes[0].State.ShouldBe(RunStepState.Succeeded);
        LoopRules.IsResolve(fixes[0]).ShouldBeFalse();

        var land = run.Steps.Count - 1;

        run.Steps[land].Kind.ShouldBe(RunStepKind.Land);
        run.Steps[land - 1].Kind.ShouldBe(RunStepKind.Check);
        run.Steps[land - 2].Kind.ShouldBe(RunStepKind.Edit);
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

    /// <summary>
    /// Steps that go fine, holding the Land loop's two reviewers until both have started so the test
    /// can see whether the pair walk ran them together.
    /// </summary>
    private sealed class LandReviewPairSteps : IAgentStepRunner
    {
        private readonly PretendSteps _inner = new(PretendSteps.Fine);

        private readonly TaskCompletionSource _bothStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private int _underWay;

        private int _started;

        private int _mostAtOnce;

        public int MostAtOnce => Volatile.Read(ref _mostAtOnce);

        public async Task<AgentStepResult> RunAsync(
            Run run,
            int position,
            TaskBrief brief,
            CancellationToken cancellationToken = default,
            CancellationToken stoppingToken = default)
        {
            var step = run.Steps[position];

            if (step is not { Kind: RunStepKind.Review, Origin: RunStepOrigin.LandLoop })
            {
                return await _inner.RunAsync(run, position, brief, cancellationToken, stoppingToken);
            }

            var now = Interlocked.Increment(ref _underWay);
            int most;

            while (now > (most = Volatile.Read(ref _mostAtOnce))
                   && Interlocked.CompareExchange(ref _mostAtOnce, now, most) != most)
            {
            }

            try
            {
                if (Interlocked.Increment(ref _started) == 2)
                {
                    _bothStarted.TrySetResult();
                }

                await _bothStarted.Task.WaitAsync(TestWaits.StuckAfter);

                return PretendSteps.Fine(step.Name) with { Verdict = ReviewVerdict.Pass };
            }
            finally
            {
                Interlocked.Decrement(ref _underWay);
            }
        }

        public Task<string?> RecordCancelAsync(
            Run run,
            int position,
            CancellationToken cancellationToken = default) =>
            _inner.RecordCancelAsync(run, position, cancellationToken);
    }
}
