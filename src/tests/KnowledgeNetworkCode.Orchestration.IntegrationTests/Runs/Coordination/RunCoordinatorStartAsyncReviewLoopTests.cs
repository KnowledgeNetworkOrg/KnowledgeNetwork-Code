using KnowledgeNetworkCode.Orchestration.Profiles;
using System.Collections.Concurrent;
using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Git;
using KnowledgeNetworkCode.Orchestration.GitHub;
using KnowledgeNetworkCode.Orchestration.Power;
using KnowledgeNetworkCode.Orchestration.Processes;
using KnowledgeNetworkCode.Orchestration.Runs.Coordination;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Runs.StepMoves;
using KnowledgeNetworkCode.Orchestration.Workspaces;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Runs.Coordination;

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

    [Fact]
    public async Task RetryAsync_ReviewLeavesOnlyNitsAtItsLimit_MarksItsEndingAsTheCutoff()
    {
        using var folder = new TempFolder("kn-review-");
        var run = StoppedBeforeTheReview(folder, fixes: 0, ReviewLevels.ExhaustiveName);

        await WithFreshStore(async store =>
        {
            StoredRuns.AddWithMoves(store, run);

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(LeavingANit())
                .Build();

            (await coordinator.RetryAsync(run.Id))!.Succeeded.ShouldBeTrue();

            var finished = await WaitForEnd(store, run.Id);

            finished.State.ShouldBe(RunState.Finished);
            Step(finished, "Review").EndedAtNitCutoff.ShouldBeTrue();

            await Cleared(coordinator, run.Id);
        });
    }

    [Fact]
    public async Task RetryAsync_TheLoopsChangeDoesNotFitAtTheNitCutoff_StopsTheReviewKeepingTheCutoff()
    {
        using var folder = new TempFolder("kn-review-");
        var run = StoppedBeforeTheReview(folder, fixes: 0, ReviewLevels.ExhaustiveName);

        await WithFreshStore(async store =>
        {
            StoredRuns.AddWithMoves(store, run);

            using var coordinator = new RunCoordinatorBuilder(new ThrowingChangesStore(store, StepEvent.Finish))
                .WithAgentSteps(LeavingANit())
                .Build();

            (await coordinator.RetryAsync(run.Id))!.Succeeded.ShouldBeTrue();

            var failed = await WaitForEnd(store, run.Id);

            failed.State.ShouldBe(RunState.Failed);
            State(failed, "Review").ShouldBe(RunStepState.Failed);
            Step(failed, "Review").Detail.ShouldNotBeNull().ShouldContain("list changed while it worked", Case.Sensitive);
            Step(failed, "Review").EndedAtNitCutoff.ShouldBeTrue();

            await Cleared(coordinator, run.Id);
        });
    }

    [Fact]
    public async Task RetryAsync_ReviewSendsTheLoopRoundAgain_LogsWhatTheLoopDecidedOnce()
    {
        using var folder = new TempFolder("kn-review-");
        var run = StoppedBeforeTheReview(folder, fixes: 1);

        await WithFreshStore(async store =>
        {
            StoredRuns.AddWithMoves(store, run);

            var factory = new RecordingLoggerFactory();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(Reviewing(ReviewVerdict.Revise, ReviewVerdict.Pass))
                .WithLoggerFactory(factory)
                .Build();

            (await coordinator.RetryAsync(run.Id))!.Succeeded.ShouldBeTrue();

            var finished = await WaitForEnd(store, run.Id);

            finished.State.ShouldBe(RunState.Finished);
            factory.EntriesOf<LoopDecisionLog>().Count(entry =>
                    entry.Message.Contains("adds a Fix and another review", StringComparison.Ordinal))
                .ShouldBe(1);

            await Cleared(coordinator, run.Id);
        });
    }

    [Fact]
    public async Task RetryAsync_ReviewChangesNothingAndLandIsNext_LeavesTheRoundsJudgeSessionToTheOneBeforeLand()
    {
        using var folder = new TempFolder("kn-review-");
        var run = StoppedBeforeTheReview(folder, fixes: 1) with { Judge = new JudgePick { Agent = "claude" } };

        await WithFreshStore(async store =>
        {
            StoredRuns.AddWithMoves(store, run);

            var judge = new PretendJudge();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(Reviewing(ReviewVerdict.Pass))
                .WithJudge(judge)
                .Build();

            (await coordinator.RetryAsync(run.Id))!.Succeeded.ShouldBeTrue();

            var finished = await WaitForEnd(store, run.Id);

            finished.State.ShouldBe(RunState.Finished);
            judge.Calls.ShouldNotContain(JudgeMoment.AfterRound);
            judge.Calls.Count(moment => moment == JudgeMoment.BeforeLand).ShouldBe(1);

            await Cleared(coordinator, run.Id);
        });
    }

    /// <summary>
    /// A run stopped before its Review began, the Review allowed this many fixes and Land right
    /// after it, so the round it ends is the last before landing.
    /// </summary>
    private static Run StoppedBeforeTheReview(TempFolder folder, int fixes, string level = ReviewLevels.MinimalName)
    {
        File.WriteAllText(Path.Combine(folder.Path, ".git"), "gitdir: pretend");

        return (RunBuilder.WithSteps(
                    StepBuilder.Prepare(),
                    StepBuilder.Plan(),
                    StepBuilder.Edit(),
                    StepBuilder.Review().AllowingFixes(fixes),
                    StepBuilder.Land())
                .AtLevel(level)
                .Build() with
            {
                Id = "aaaaaaaa",
                Directory = folder.Path,
                Branch = "run/31-the-agent-steps-0badcafe",
                BaseBranch = "main",
                BaseCommit = PretendCommits.Head,
            })
            .Succeeded(0, "Copied the repository and cut a branch.")
            .Succeeded(1, "Wrote a plan.")
            .Succeeded(2, "Made the change.")
            .Interrupted(3, "The tool stopped before this step began.")
            .WithStep(3, step => step with
            {
                StartedAt = DateTimeOffset.UtcNow,
                StartCommit = PretendCommits.Head,
            });
    }

    /// <summary>Steps whose Review presses PASS and leaves one Nit open, as a review at the Nit cutoff does.</summary>
    private static PretendSteps LeavingANit() => new(step => step == "Review"
        ? PretendSteps.Fine(step) with
        {
            Verdict = ReviewVerdict.Pass,
            Findings = new StepFindings
            {
                Reports = [new FindingReport { Id = "R0-1", Bucket = FindingBucket.Nit, What = "A name could be clearer." }],
            },
        }
        : PretendSteps.Fine(step));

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
