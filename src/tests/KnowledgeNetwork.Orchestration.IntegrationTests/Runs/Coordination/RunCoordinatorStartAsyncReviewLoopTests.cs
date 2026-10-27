using KnowledgeNetwork.Orchestration.Profiles;
using System.Collections.Concurrent;
using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.GitHub;
using KnowledgeNetwork.Orchestration.Power;
using KnowledgeNetwork.Orchestration.Processes;
using KnowledgeNetwork.Orchestration.Runs.Coordination;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.Workspaces;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.IntegrationTests.Runs.Coordination;

public sealed class RunCoordinatorStartAsyncReviewLoopTests : RunCoordinatorTestsBase
{
    [Fact]
    public async Task StartAsync_ReviewRaisesAFlag_InsertsADecideAndWaits()
    {
        // The loop's Decide really reaches the walk and the store, and the run is idle until the
        // person answers.
        await WithFreshStore(async store =>
        {
            var steps = FlaggingOnce();
            var pullRequests = new PretendPullRequests();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithPullRequests(pullRequests)
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);

            waiting.State.ShouldBe(RunState.Idle);

            var decide = waiting.Steps.Single(step => step.Name == "Decide");

            decide.Kind.ShouldBe(RunStepKind.Approve);
            decide.Performer.ShouldBe(RunPerformer.Person);
            decide.State.ShouldBe(RunStepState.Waiting);
            decide.StartedAt.ShouldNotBeNull();
            decide.Detail.ShouldBe("scope: Is this too broad?");

            // The draft already open is rebuilt with the pause's reason, so it says why the run stopped.
            pullRequests.Updated.ShouldNotBeEmpty();
            pullRequests.Updated[^1].Body.ShouldContain("scope: Is this too broad?", Case.Sensitive);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_ReviewFinishes_StoresItsVerdictOnTheStep()
    {
        // The verdict travels back as a value and is written onto the Review step, so the pull request
        // and a restart read it back rather than searching a reply.
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(Reviewing(ReviewVerdict.Revise, ReviewVerdict.Minor))
                .Build();

            var started = await coordinator.StartAsync(Request(ReviewLevels.MinimalName));
            var finished = await WaitForEnd(store, started.Id);

            finished.State.ShouldBe(RunState.Finished);

            var stored = store.Find(started.Id)!
                .Steps.Where(step => step.Kind == RunStepKind.Review)
                .Select(step => step.ReviewVerdict)
                .ToList();

            stored.ShouldBe([ReviewVerdict.Revise, ReviewVerdict.Minor]);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_FirstReviewRaisesAFlag_WaitsAtADecideAtRoundZero()
    {
        // The workflow's own Review raised the flag, before the loop's first round. The walk order and
        // the part the Decide carries are the integration test's extra, and the answer carries on.
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(FlaggingOnce())
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);

            Marks(waiting).ShouldBe([("Check", W, null), ("Review", W, null), ("Decide", RL, 0), ("Land", W, null)]);
            waiting.Steps.Single(step => step.Name == "Decide").BlockPart.ShouldBe(RunStepBlockPart.Reviews);

            (await coordinator.AnswerAsync(started.Id, "Go on.", DecideAnswer.ContinueWithFeedback))!.Succeeded.ShouldBeTrue();

            var finished = await WaitForEnd(store, started.Id);

            finished.State.ShouldBe(RunState.Finished);
            Marks(finished).ShouldBe([
                    ("Check", W, null),
                    ("Review", W, null), ("Decide", RL, 0),
                    ("Fix", RL, 1), ("Review", RL, 1),
                    ("Check", RL, 1), ("Land", W, null),
                ]);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_LoopLimitsInTheSettings_AreCopiedOntoTheRunsSteps()
    {
        // StartAsync reads the settings' loop limits once and keeps them on the run's steps.
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithWorkflows(new ListSource(
                [
                    new() { Kind = RunStepKind.Prepare, Name = "Prepare", Performer = RunPerformer.Tool },
                    new() { Kind = RunStepKind.Edit, Name = "Edit", Performer = RunPerformer.Agent },
                    new() { Kind = RunStepKind.Review, Name = "Review", Performer = RunPerformer.Agent, MaxFixes = 5 },
                    new() { Kind = RunStepKind.Check, Name = "Check", Performer = RunPerformer.Agent },
                    new() { Kind = RunStepKind.Land, Name = "Land", Performer = RunPerformer.Tool },
                ]))
                .WithHowARunGoes(HowARunGoesSource(HowARunGoes.ShippedDefault with
                {
                    ReviewRounds = 7,
                    CheckFixes = 4,
                    ConflictRounds = 2,
                }))
                .Build();

            var started = await coordinator.StartAsync(Request());

            started.Steps.Select(step => step.MaxFixes).ShouldBe([null, null, 4, 7, 2]);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_ReviewFixReview_LedgerFollowsEachAnswerAcrossARestart()
    {
        // The step's reports reach the stored ledger: round 0's review raises R0-1, the Fix claims it,
        // round 1's review accepts that, and a restart reads the same ledger back.
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(FindingsLedgerSteps())
                .Build();

            var started = await coordinator.StartAsync(Request());
            var finished = await WaitForEnd(store, started.Id);

            finished.State.ShouldBe(RunState.Finished);

            var finding = store.Find(started.Id)!.Findings.ShouldHaveSingleItem();

            finding.Id.ShouldBe("R0-1");
            finding.Status.ShouldBe(FindingStatus.Fixed);

            using var restarted = new RunCoordinatorBuilder(store).Build();

            var after = restarted.Find(started.Id)!.Findings.ShouldHaveSingleItem();

            (after.Id, after.Status).ShouldBe(("R0-1", FindingStatus.Fixed));

            await Cleared(coordinator, started.Id);
        });
    }

    /// <summary>
    /// Steps whose first review raises a finding the tool numbers R0-1, the fix claims it, and the
    /// next review closes it.
    /// </summary>
    private static PretendSteps FindingsLedgerSteps()
    {
        var reviews = 0;

        return new PretendSteps(step => step switch
        {
            "Review" when reviews++ == 0 => PretendSteps.Fine(step) with
            {
                Verdict = ReviewVerdict.Revise,
                Findings = new StepFindings
                {
                    Reports =
                    [
                        // No Id: the tool gives it R0-1 when it records the step.
                        new FindingReport
                        {
                            Bucket = FindingBucket.MustFix,
                            What = "the reader does not buffer",
                            File = "src/Reader.cs",
                            Line = 2,
                            Breaks = "the card asks for buffering",
                        },
                    ],
                },
            },
            "Review" => PretendSteps.Fine(step) with
            {
                Verdict = ReviewVerdict.Pass,
                Findings = new StepFindings
                {
                    Answers = [new FindingAnswer { Id = "R0-1", Answer = FindingAnswerKind.Fixed }],
                },
            },
            "Fix" => PretendSteps.Fine(step) with
            {
                Findings = new StepFindings
                {
                    Answers =
                    [
                        new FindingAnswer
                        {
                            Id = "R0-1",
                            Answer = FindingAnswerKind.Fixed,
                            Because = "it buffers now",
                        },
                    ],
                },
            },
            _ => PretendSteps.Fine(step),
        });
    }
}
