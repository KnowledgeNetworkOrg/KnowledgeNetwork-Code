using System.Collections.Concurrent;
using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Runs.Coordination;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.Runs.StepMoves;
using KnowledgeNetwork.Orchestration.Runs.StepRunning;
using KnowledgeNetwork.Orchestration.Runs.Storage;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.IntegrationTests.Runs.Coordination;

/// <summary>A round's two reviewers running side by side, and what happens when one does not succeed.</summary>
public sealed class RunCoordinatorStartAsyncReviewPairTests : RunCoordinatorTestsBase
{
    [Fact]
    public async Task StartAsync_TwoReviewers_BothRunBeforeEitherEnds()
    {
        using var folder = new TempFolder("kn-pair-");
        var run = StoppedBeforeStart(folder);

        await WithFreshStore(async store =>
        {
            StoredRuns.AddWithMoves(store, run);

            var bothStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var underWay = 0;
            var mostAtOnce = 0;
            var reviews = 0;

            var steps = new PairSteps(async (run, position, token) =>
            {
                var now = Interlocked.Increment(ref underWay);

                InterlockedMax(ref mostAtOnce, now);

                try
                {
                    if (run.Steps[position].Kind != RunStepKind.Review)
                    {
                        return PretendSteps.Fine(run.Steps[position].Name);
                    }

                    if (Interlocked.Increment(ref reviews) == 2)
                    {
                        bothStarted.TrySetResult();
                    }

                    await release.Task.WaitAsync(token);

                    return PretendSteps.Fine(run.Steps[position].Name) with { Verdict = ReviewVerdict.Pass };
                }
                finally
                {
                    Interlocked.Decrement(ref underWay);
                }
            });

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .Build();

            (await coordinator.RetryAsync(run.Id))!.Succeeded.ShouldBeTrue();

            await bothStarted.Task.WaitAsync(TestWaits.StuckAfter);

            mostAtOnce.ShouldBe(2);

            release.SetResult();

            var finished = await WaitForEnd(store, run.Id);

            finished.State.ShouldBe(RunState.Finished);

            await Cleared(coordinator, run.Id);
        });
    }

    [Fact]
    public async Task StartAsync_OneReviewerEndsWhileTheOtherRuns_StaysRunningWithNoEndingWritten()
    {
        using var folder = new TempFolder("kn-pair-");
        var run = StoppedBeforeStart(folder);

        await WithFreshStore(async store =>
        {
            StoredRuns.AddWithMoves(store, run);

            var firstEnded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var secondStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            var steps = new PairSteps(async (run, position, token) =>
            {
                if (run.Steps[position].Kind != RunStepKind.Review)
                {
                    return PretendSteps.Fine(run.Steps[position].Name);
                }

                if ((run.Steps[position].ReviewerRole ?? ReviewerRole.Journey) == ReviewerRole.Journey)
                {
                    firstEnded.TrySetResult();

                    return PretendSteps.Fine(run.Steps[position].Name) with { Verdict = ReviewVerdict.Pass };
                }

                secondStarted.TrySetResult();

                await release.Task.WaitAsync(token);

                return PretendSteps.Fine(run.Steps[position].Name) with { Verdict = ReviewVerdict.Pass };
            });

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .Build();

            (await coordinator.RetryAsync(run.Id))!.Succeeded.ShouldBeTrue();

            await firstEnded.Task.WaitAsync(TestWaits.StuckAfter);
            await secondStarted.Task.WaitAsync(TestWaits.StuckAfter);

            var during = store.Find(run.Id)!;
            var pair = Reviewers(during);

            during.Steps[pair.First].State.ShouldBe(RunStepState.Running);
            during.Steps[pair.Second].State.ShouldBe(RunStepState.Running);

            store.Moves(run.Id).TakeLast(2).Select(move => move.Event)
                .ShouldBe([StepEvent.Retry, StepEvent.Start]);

            release.SetResult();

            await WaitForEnd(store, run.Id);
            await Cleared(coordinator, run.Id);
        });
    }

    [Fact]
    public async Task StartAsync_TheFirstReviewerFlags_ItsDecisionWaitsUntilTheSecondHasEnded()
    {
        // The flag is held with the ending until the partner ends, so no decision is written while
        // the partner still runs (ADR-013 §5).
        using var folder = new TempFolder("kn-pair-");
        var run = StoppedBeforeStart(folder);

        await WithFreshStore(async store =>
        {
            StoredRuns.AddWithMoves(store, run);

            var firstEnded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var secondStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            var steps = new PairSteps(async (current, position, token) =>
            {
                var step = current.Steps[position];

                if (step.Kind != RunStepKind.Review)
                {
                    return PretendSteps.Fine(step.Name);
                }

                if ((step.ReviewerRole ?? ReviewerRole.Journey) == ReviewerRole.Journey)
                {
                    firstEnded.TrySetResult();

                    return PretendSteps.Fine(step.Name) with
                    {
                        Verdict = ReviewVerdict.Pass,
                        Flag = TooBroad,
                    };
                }

                await firstEnded.Task.WaitAsync(token);
                secondStarted.TrySetResult();

                await release.Task.WaitAsync(token);

                return PretendSteps.Fine(step.Name) with { Verdict = ReviewVerdict.Pass };
            });

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .Build();

            (await coordinator.RetryAsync(run.Id))!.Succeeded.ShouldBeTrue();

            await firstEnded.Task.WaitAsync(TestWaits.StuckAfter);
            await secondStarted.Task.WaitAsync(TestWaits.StuckAfter);

            var during = store.Find(run.Id)!;
            var pair = Reviewers(during);

            during.Steps[pair.First].State.ShouldBe(RunStepState.Running);
            during.Steps[pair.Second].State.ShouldBe(RunStepState.Running);
            during.Steps[pair.First].Flag.ShouldBeNull();
            during.Steps.ShouldNotContain(step => step.Name == "Decide");

            release.SetResult();

            var waiting = await WaitForDecide(store, run.Id);
            var decide = waiting.Steps.Single(step => step.Name == "Decide");

            waiting.Steps[pair.First].Flag.ShouldBe(TooBroad);
            decide.Concerns.ShouldNotBeNull().Count.ShouldBe(1);
            decide.Concerns.Select(concern => concern.Sentence).ShouldContain(
                "Reviewer: scope: Is this too broad?");

            await Cleared(coordinator, run.Id);
        });
    }

    [Fact]
    public async Task StartAsync_TheEarlierReviewerFails_RetryRunsOnlyTheFailedOne()
    {
        using var folder = new TempFolder("kn-pair-");
        var run = StoppedBeforeStart(folder);

        await WithFreshStore(async store =>
        {
            StoredRuns.AddWithMoves(store, run);

            var journeyAttempts = 0;

            var steps = new PairSteps((run, position, _) =>
            {
                var step = run.Steps[position];

                if (step.Kind != RunStepKind.Review)
                {
                    return Task.FromResult(PretendSteps.Fine(step.Name));
                }

                if ((step.ReviewerRole ?? ReviewerRole.Journey) == ReviewerRole.Journey
                    && Interlocked.Increment(ref journeyAttempts) == 1)
                {
                    return Task.FromResult(new AgentStepResult
                    {
                        Succeeded = false,
                        Detail = "The reviewer failed.",
                        Outcome = AgentOutcome.Failed,
                    });
                }

                return Task.FromResult(PretendSteps.Fine(step.Name) with { Verdict = ReviewVerdict.Pass });
            });

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .Build();

            (await coordinator.RetryAsync(run.Id))!.Succeeded.ShouldBeTrue();

            var failed = await WaitForEnd(store, run.Id);
            var pair = Reviewers(failed);

            failed.State.ShouldBe(RunState.Failed);
            failed.Steps[pair.First].State.ShouldBe(RunStepState.Failed);
            failed.Steps[pair.Second].State.ShouldBe(RunStepState.Succeeded);
            steps.RanAt.Count(at => at == pair.Second).ShouldBe(1);

            (await coordinator.RetryAsync(run.Id))!.Succeeded.ShouldBeTrue();

            var finished = await WaitForEnd(store, run.Id);

            finished.State.ShouldBe(RunState.Finished);
            steps.RanAt.Count(at => at == pair.First).ShouldBe(2);
            steps.RanAt.Count(at => at == pair.Second).ShouldBe(1);

            await Cleared(coordinator, run.Id);
        });
    }

    [Fact]
    public async Task StartAsync_TheLaterReviewerFails_RetryRunsOnlyTheFailedOne()
    {
        // The other direction from the test above: when the partner that fails is the later one,
        // a Retry must still leave the succeeded first reviewer alone.
        using var folder = new TempFolder("kn-pair-");
        var run = StoppedBeforeStart(folder);

        await WithFreshStore(async store =>
        {
            StoredRuns.AddWithMoves(store, run);

            var secondAttempts = 0;

            var steps = new PairSteps((current, position, _) =>
            {
                var step = current.Steps[position];

                if (step.Kind != RunStepKind.Review)
                {
                    return Task.FromResult(PretendSteps.Fine(step.Name));
                }

                if ((step.ReviewerRole ?? ReviewerRole.Journey) == ReviewerRole.Second
                    && Interlocked.Increment(ref secondAttempts) == 1)
                {
                    return Task.FromResult(new AgentStepResult
                    {
                        Succeeded = false,
                        Detail = "The reviewer failed.",
                        Outcome = AgentOutcome.Failed,
                    });
                }

                return Task.FromResult(PretendSteps.Fine(step.Name) with { Verdict = ReviewVerdict.Pass });
            });

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .Build();

            (await coordinator.RetryAsync(run.Id))!.Succeeded.ShouldBeTrue();

            var failed = await WaitForEnd(store, run.Id);
            var pair = Reviewers(failed);

            failed.State.ShouldBe(RunState.Failed);
            failed.Steps[pair.First].State.ShouldBe(RunStepState.Succeeded);
            failed.Steps[pair.Second].State.ShouldBe(RunStepState.Failed);
            steps.RanAt.Count(at => at == pair.First).ShouldBe(1);
            steps.RanAt.Count(at => at == pair.Second).ShouldBe(1);

            (await coordinator.RetryAsync(run.Id))!.Succeeded.ShouldBeTrue();

            var finished = await WaitForEnd(store, run.Id);

            finished.State.ShouldBe(RunState.Finished);
            steps.RanAt.Count(at => at == pair.First).ShouldBe(1);
            steps.RanAt.Count(at => at == pair.Second).ShouldBe(2);

            await Cleared(coordinator, run.Id);
        });
    }

    [Fact]
    public async Task StartAsync_AReviewerGoesSilent_TheOtherRunsToItsEndAndBothAreRecorded()
    {
        using var folder = new TempFolder("kn-pair-");
        var run = StoppedBeforeStart(folder);

        await WithFreshStore(async store =>
        {
            StoredRuns.AddWithMoves(store, run);

            var events = new PretendEventHub();
            var power = new PretendMachinePower();
            var clock = new WaitedOnClock();
            var bothStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var startedReviews = 0;

            var steps = new PairSteps(async (run, position, token) =>
            {
                var step = run.Steps[position];

                if (step.Kind != RunStepKind.Review)
                {
                    return PretendSteps.Fine(step.Name);
                }

                if (Interlocked.Increment(ref startedReviews) == 2)
                {
                    bothStarted.TrySetResult();
                }

                if ((step.ReviewerRole ?? ReviewerRole.Journey) == ReviewerRole.Journey)
                {
                    await Task.Delay(Timeout.Infinite, token);
                }

                return PretendSteps.Fine(step.Name) with { Verdict = ReviewVerdict.Pass };
            });

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithEvents(events)
                .WithRunOptions(Silence(note: 1, stop: 2))
                .WithPower(power)
                .WithTime(clock)
                .Build();

            (await coordinator.RetryAsync(run.Id))!.Succeeded.ShouldBeTrue();

            await bothStarted.Task.WaitAsync(TestWaits.StuckAfter);

            power.Pass(TimeSpan.FromMinutes(2));

            var stopped = await WaitForClose(store, run.Id, events, clock);
            var pair = Reviewers(stopped);

            stopped.State.ShouldBe(RunState.Interrupted);
            stopped.Steps[pair.First].State.ShouldBe(RunStepState.Interrupted);
            stopped.Steps[pair.Second].State.ShouldBe(RunStepState.Succeeded);

            await Cleared(coordinator, run.Id);
        });
    }

    [Fact]
    public async Task StartAsync_AReviewerRunsOutOfAllowance_TheOtherRunsToItsEndAndBothAreRecorded()
    {
        using var folder = new TempFolder("kn-pair-");
        var run = StoppedBeforeStart(folder);

        await WithFreshStore(async store =>
        {
            StoredRuns.AddWithMoves(store, run);

            var steps = new PairSteps((run, position, _) =>
            {
                var step = run.Steps[position];

                if (step.Kind == RunStepKind.Review
                    && (step.ReviewerRole ?? ReviewerRole.Journey) == ReviewerRole.Journey)
                {
                    return Task.FromResult(RanOutOfAllowance());
                }

                return Task.FromResult(PretendSteps.Fine(step.Name) with { Verdict = ReviewVerdict.Pass });
            });

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .Build();

            (await coordinator.RetryAsync(run.Id))!.Succeeded.ShouldBeTrue();

            var stopped = await WaitForEnd(store, run.Id);
            var pair = Reviewers(stopped);

            stopped.State.ShouldBe(RunState.Interrupted);
            stopped.Steps[pair.First].State.ShouldBe(RunStepState.Interrupted);
            stopped.Steps[pair.Second].State.ShouldBe(RunStepState.Succeeded);

            await Cleared(coordinator, run.Id);
        });
    }

    [Fact]
    public async Task StartAsync_TheEarlierReviewerRunsOutOfAllowance_HoldsTheQueue()
    {
        // The pair's later reviewer writes its move after the one that stopped for allowance, so
        // the hold has to read the blocking reviewer's move, not the run's last one.
        using var folder = new TempFolder("kn-pair-");
        var run = StoppedBeforeStart(folder);

        await WithFreshStore(async store =>
        {
            StoredRuns.AddWithMoves(store, run);

            var steps = new PairSteps((current, position, _) =>
            {
                var step = current.Steps[position];

                if (step.Kind == RunStepKind.Review
                    && (step.ReviewerRole ?? ReviewerRole.Journey) == ReviewerRole.Journey)
                {
                    return Task.FromResult(RanOutOfAllowance());
                }

                return Task.FromResult(PretendSteps.Fine(step.Name) with { Verdict = ReviewVerdict.Pass });
            });

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .Build();

            (await coordinator.RetryAsync(run.Id))!.Succeeded.ShouldBeTrue();

            var stopped = await WaitForEnd(store, run.Id);
            var pair = Reviewers(stopped);

            stopped.State.ShouldBe(RunState.Interrupted);
            stopped.Steps[pair.First].State.ShouldBe(RunStepState.Interrupted);
            stopped.Steps[pair.Second].State.ShouldBe(RunStepState.Succeeded);
            coordinator.Queue().Held.ShouldBeTrue();

            await Cleared(coordinator, run.Id);
        });
    }

    [Fact]
    public async Task StartAsync_TheLaterReviewerRunsOutOfAllowance_HoldsTheQueue()
    {
        // The run's state is the earlier reviewer's failure, so the hold has to read the round's
        // partner too: the later reviewer's allowance ending is what holds the queue.
        using var folder = new TempFolder("kn-pair-");
        var run = StoppedBeforeStart(folder);

        await WithFreshStore(async store =>
        {
            StoredRuns.AddWithMoves(store, run);

            var steps = new PairSteps((current, position, _) =>
            {
                var step = current.Steps[position];

                if (step.Kind != RunStepKind.Review)
                {
                    return Task.FromResult(PretendSteps.Fine(step.Name) with { Verdict = ReviewVerdict.Pass });
                }

                return (step.ReviewerRole ?? ReviewerRole.Journey) == ReviewerRole.Journey
                    ? Task.FromResult(new AgentStepResult
                    {
                        Succeeded = false,
                        Detail = "The reviewer failed.",
                        Outcome = AgentOutcome.Failed,
                    })
                    : Task.FromResult(RanOutOfAllowance());
            });

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .Build();

            (await coordinator.RetryAsync(run.Id))!.Succeeded.ShouldBeTrue();

            var stopped = await WaitForEnd(store, run.Id);
            var pair = Reviewers(stopped);

            stopped.State.ShouldBe(RunState.Failed);
            stopped.Steps[pair.First].State.ShouldBe(RunStepState.Failed);
            stopped.Steps[pair.Second].State.ShouldBe(RunStepState.Interrupted);
            coordinator.Queue().Held.ShouldBeTrue();

            await Cleared(coordinator, run.Id);
        });
    }

    [Fact]
    public async Task StartAsync_BothReviewersFlag_OneDecisionCarriesBothQuestions()
    {
        using var folder = new TempFolder("kn-pair-");
        var run = StoppedBeforeStart(folder);

        await WithFreshStore(async store =>
        {
            StoredRuns.AddWithMoves(store, run);

            var steps = ReviewedByTwo((role, _, fine) => role == ReviewerRole.Journey
                ? fine with { Flag = TooBroad }
                : fine with { Flag = Unrecorded });

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .Build();

            (await coordinator.RetryAsync(run.Id))!.Succeeded.ShouldBeTrue();

            var waiting = await WaitForDecide(store, run.Id);
            var decide = waiting.Steps.Single(step => step.Name == "Decide");

            decide.Concerns.ShouldNotBeNull().Count.ShouldBe(2);
            decide.Concerns.Select(concern => concern.Sentence).ShouldContain(
                "Reviewer: scope: Is this too broad?");
            decide.Concerns.Select(concern => concern.Sentence).ShouldContain(
                "Second reviewer: adr: May I change the record?");

            await Cleared(coordinator, run.Id);
        });
    }

    [Fact]
    public async Task StartAsync_OneFailsAndTheOtherFlags_RetryReachesTheFlagsDecision()
    {
        using var folder = new TempFolder("kn-pair-");
        var run = StoppedBeforeStart(folder);

        await WithFreshStore(async store =>
        {
            StoredRuns.AddWithMoves(store, run);

            var failed = false;

            var steps = ReviewedByTwo((role, _, fine) =>
            {
                if (role == ReviewerRole.Journey && !failed)
                {
                    failed = true;

                    return new AgentStepResult
                    {
                        Succeeded = false,
                        Detail = "The reviewer failed.",
                        Outcome = AgentOutcome.Failed,
                    };
                }

                return role == ReviewerRole.Second ? fine with { Flag = Unrecorded } : fine;
            });

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .Build();

            (await coordinator.RetryAsync(run.Id))!.Succeeded.ShouldBeTrue();

            (await WaitForEnd(store, run.Id)).State.ShouldBe(RunState.Failed);

            (await coordinator.RetryAsync(run.Id))!.Succeeded.ShouldBeTrue();

            var waiting = await WaitForDecide(store, run.Id);
            var decide = waiting.Steps.Single(step => step.Name == "Decide");

            decide.Concerns.ShouldNotBeNull().ShouldContain(concern =>
                concern.Sentence == "Second reviewer: adr: May I change the record?");

            await Cleared(coordinator, run.Id);
        });
    }

    [Fact]
    public async Task CancelAsync_WhileBothReviewersRun_CancelsBoth()
    {
        using var folder = new TempFolder("kn-pair-");
        var run = StoppedBeforeStart(folder);

        await WithFreshStore(async store =>
        {
            StoredRuns.AddWithMoves(store, run);

            var bothStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var startedReviews = 0;

            var steps = new PairSteps(async (run, position, token) =>
            {
                var step = run.Steps[position];

                if (step.Kind != RunStepKind.Review)
                {
                    return PretendSteps.Fine(step.Name);
                }

                if (Interlocked.Increment(ref startedReviews) == 2)
                {
                    bothStarted.TrySetResult();
                }

                await Task.Delay(Timeout.Infinite, token);

                return PretendSteps.Fine(step.Name);
            });

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .Build();

            (await coordinator.RetryAsync(run.Id))!.Succeeded.ShouldBeTrue();

            await bothStarted.Task.WaitAsync(TestWaits.StuckAfter);

            (await coordinator.CancelAsync(run.Id))!.Succeeded.ShouldBeTrue();

            var cancelled = await WaitForEnd(store, run.Id);
            var pair = Reviewers(cancelled);

            cancelled.State.ShouldBe(RunState.Cancelled);
            cancelled.Steps[pair.First].State.ShouldBe(RunStepState.Cancelled);
            cancelled.Steps[pair.Second].State.ShouldBe(RunStepState.Cancelled);

            await Discarded(coordinator, run.Id);
        });
    }

    [Fact]
    public async Task StartAsync_APairThatSucceeds_RunsOneJudgeSessionAfterThePairWrite()
    {
        using var folder = new TempFolder("kn-pair-");
        var run = (PairRunWithCheck() with
            {
                Id = "aaaaaaaa",
                Directory = folder.Path,
                Branch = "run/31-the-agent-steps-0badcafe",
                BaseBranch = "main",
                BaseCommit = PretendCommits.Head,
                Judge = new JudgePick { Agent = "claude" },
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

        File.WriteAllText(Path.Combine(folder.Path, ".git"), "gitdir: pretend");

        await WithFreshStore(async store =>
        {
            StoredRuns.AddWithMoves(store, run);

            var judge = new PretendJudge();
            var steps = new PairSteps((current, position, _) =>
            {
                var step = current.Steps[position];

                return Task.FromResult(step.Kind == RunStepKind.Check
                    ? PretendSteps.Fine(step.Name) with { CheckVerdict = CheckVerdict.Pass }
                    : PretendSteps.Fine(step.Name) with { Verdict = ReviewVerdict.Pass });
            });

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithJudge(judge)
                .Build();

            (await coordinator.RetryAsync(run.Id))!.Succeeded.ShouldBeTrue();

            await WaitForEnd(store, run.Id);

            judge.Calls.Count(moment => moment == JudgeMoment.AfterRound).ShouldBe(1);

            await Cleared(coordinator, run.Id);
        });
    }

    [Fact]
    public async Task EndInterruptedRunsAsync_BothReviewersRan_InterruptsBothInOneWrite()
    {
        await WithFreshStore(async store =>
        {
            var run = StoredRuns.AddWithMoves(
                store,
                PairRun()
                    .Succeeded(0, "Copied the repository and cut a branch.")
                    .Succeeded(1, "Wrote a plan.")
                    .Succeeded(2, "Made the change.")
                    .Starting(3)
                    .Starting(4));

            ReviewPair.At(run, 3).ShouldBe((3, 4));

            using var coordinator = new RunCoordinatorBuilder(store).Build();

            await coordinator.EndInterruptedRunsAsync();

            var interrupted = store.Find(run.Id)!;

            interrupted.Steps[3].State.ShouldBe(RunStepState.Interrupted);
            interrupted.Steps[4].State.ShouldBe(RunStepState.Interrupted);
        });
    }

    [Fact]
    public async Task RetryAsync_StoppedBeforeThePairStarted_RetriesTheInterruptedReviewerAndStartsItsPartner()
    {
        using var folder = new TempFolder("kn-pair-retry-");

        File.WriteAllText(Path.Combine(folder.Path, ".git"), "gitdir: pretend");

        var run = (PairRun() with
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

        await WithFreshStore(async store =>
        {
            StoredRuns.AddWithMoves(store, run);

            var steps = new PairSteps((current, position, _) =>
                Task.FromResult(PretendSteps.Fine(current.Steps[position].Name) with
                {
                    Verdict = ReviewVerdict.Pass,
                }));

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .Build();

            (await coordinator.RetryAsync(run.Id))!.Succeeded.ShouldBeTrue();

            var finished = await WaitForEnd(store, run.Id);

            finished.State.ShouldBe(RunState.Finished);
            finished.Steps[3].State.ShouldBe(RunStepState.Succeeded);
            finished.Steps[4].State.ShouldBe(RunStepState.Succeeded);

            await Cleared(coordinator, run.Id);
        });
    }

    [Fact]
    public async Task Dispose_OneReviewerHasEndedWhileTheOtherRuns_InterruptsBothWithoutSealingItsWords()
    {
        // The stop records both, never one: a reviewer that ended but was not yet recorded is
        // interrupted too, and the words it held in memory are never committed (ADR-013 §5).
        using var folder = new TempFolder("kn-pair-");
        var run = StoppedBeforeStart(folder);

        await WithFreshStore(async store =>
        {
            StoredRuns.AddWithMoves(store, run);

            var events = new PretendEventHub();
            var firstEnded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var secondStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var stopped = 0;

            var steps = new PairReviewSteps(async (run, position, token) =>
            {
                var step = run.Steps[position];

                if (step.Kind != RunStepKind.Review || Volatile.Read(ref stopped) == 1)
                {
                    return new ReviewRead(
                        null,
                        PretendSteps.Fine(step.Name) with { Verdict = ReviewVerdict.Pass });
                }

                if ((step.ReviewerRole ?? ReviewerRole.Journey) == ReviewerRole.Journey)
                {
                    firstEnded.TrySetResult();

                    return new ReviewRead(Draft(run, position), null);
                }

                secondStarted.TrySetResult();

                await Task.Delay(Timeout.Infinite, token);

                return new ReviewRead(
                    null,
                    PretendSteps.Fine(step.Name) with { Verdict = ReviewVerdict.Pass });
            });

            var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithEvents(events)
                .Build();

            (await coordinator.RetryAsync(run.Id))!.Succeeded.ShouldBeTrue();

            await firstEnded.Task.WaitAsync(TestWaits.StuckAfter);
            await secondStarted.Task.WaitAsync(TestWaits.StuckAfter);

            var during = store.Find(run.Id)!;
            var pair = Reviewers(during);

            during.Steps[pair.First].State.ShouldBe(RunStepState.Running);
            during.Steps[pair.Second].State.ShouldBe(RunStepState.Running);
            steps.Sealed.ShouldBeEmpty();

            Volatile.Write(ref stopped, 1);
            coordinator.Dispose();

            var interrupted = await WaitForClose(store, run.Id, events);

            interrupted.State.ShouldBe(RunState.Interrupted);
            interrupted.Steps[pair.First].State.ShouldBe(RunStepState.Interrupted);
            interrupted.Steps[pair.Second].State.ShouldBe(RunStepState.Interrupted);
            steps.Sealed.ShouldBeEmpty("the ended reviewer's words must not be committed by a stop");
            store.Moves(run.Id)
                .Where(move => move.PositionWhenWritten == pair.First
                    || move.PositionWhenWritten == pair.Second)
                .ShouldNotContain(move => move.Event == StepEvent.Finish || move.Event == StepEvent.Fail);

            // A second coordinator on the same store is the tool after its restart.
            using var after = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .Build();

            (await after.RetryAsync(run.Id))!.Succeeded.ShouldBeTrue();

            var finished = await WaitForEnd(store, run.Id);

            finished.State.ShouldBe(RunState.Finished);
            steps.RanAt.Count(at => at == pair.First).ShouldBe(2);
            steps.RanAt.Count(at => at == pair.Second).ShouldBe(2);

            await Cleared(after, run.Id);
        });
    }

    [Fact]
    public async Task StartAsync_AReviewerLeftAFile_TheRoundCommitsItApartOnItsLaterReviewerOnce()
    {
        // The round's stray files are one commit of its own, made after both words files, and the
        // later reviewer carries it whichever reviewer sealed last (ADR-013 §5, §10).
        using var folder = new TempFolder("kn-pair-");
        var run = StoppedBeforeStart(folder);

        await WithFreshStore(async store =>
        {
            StoredRuns.AddWithMoves(store, run);

            var steps = new PairReviewSteps(
                (run, position, _) => Task.FromResult(new ReviewRead(Draft(run, position), null)),
                (_, _) => Task.FromResult<RoundLeftovers?>(
                    new RoundLeftovers("the-rounds-apart-commit", [], ["notes.md"])));

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .Build();

            (await coordinator.RetryAsync(run.Id))!.Succeeded.ShouldBeTrue();

            var finished = await WaitForEnd(store, run.Id);
            var pair = Reviewers(finished);

            steps.StrayCalls.ShouldBe(1);
            finished.Steps[pair.Second].Commit.ShouldBe("the-rounds-apart-commit");
            finished.Steps[pair.Second].FilesCommittedApart.ShouldBe(["notes.md"]);
            finished.Steps[pair.First].Commit.ShouldBe($"seal-{pair.First}");
            finished.Steps[pair.First].FilesCommittedApart.ShouldBeEmpty();

            await Cleared(coordinator, run.Id);
        });
    }

    /// <summary>The pair's two reviewer positions, in list order.</summary>
    private static (int First, int Second) Reviewers(Run run)
    {
        var positions = run.Steps
            .Select((step, position) => (step, position))
            .Where(entry => entry.step.Kind == RunStepKind.Review)
            .ToList();

        return (
            positions.Single(entry => (entry.step.ReviewerRole ?? ReviewerRole.Journey) == ReviewerRole.Journey).position,
            positions.Single(entry => entry.step.ReviewerRole == ReviewerRole.Second).position);
    }

    /// <summary>A run stopped between the step before its round and the pair's start.</summary>
    private static Run StoppedBeforeStart(TempFolder folder)
    {
        File.WriteAllText(Path.Combine(folder.Path, ".git"), "gitdir: pretend");

        return (PairRun() with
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

    private static Run PairRun() => RunBuilder.WithSteps(
            StepBuilder.Prepare(),
            StepBuilder.Plan(),
            StepBuilder.Edit(),
            StepBuilder.Review().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Reviews)
                .InsertedBy(RunStepOrigin.ReviewLoop, 1),
            StepBuilder.Review().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Reviews)
                .InsertedBy(RunStepOrigin.ReviewLoop, 1).AsReviewer(ReviewerRole.Second),
            StepBuilder.Land())
        .Build();

    private static Run PairRunWithCheck() => RunBuilder.WithSteps(
            StepBuilder.Prepare(),
            StepBuilder.Plan(),
            StepBuilder.Edit(),
            StepBuilder.Review().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Reviews)
                .InsertedBy(RunStepOrigin.ReviewLoop, 1),
            StepBuilder.Review().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Reviews)
                .InsertedBy(RunStepOrigin.ReviewLoop, 1).AsReviewer(ReviewerRole.Second),
            StepBuilder.Check(),
            StepBuilder.Land())
        .Build();

    private static void InterlockedMax(ref int target, int value)
    {
        int seen;

        while (value > (seen = Volatile.Read(ref target))
               && Interlocked.CompareExchange(ref target, value, seen) != seen)
        {
        }
    }

    private static ReviewDraft Draft(Run run, int position) => new()
    {
        Run = run,
        Position = position,
        Step = run.Steps[position],
        Assignment = null!,
        Directory = "",
        StepBase = "",
        Description = "",
        RanWith = null!,
        Watched = null!,
        Judged = null!,
        WordsFile = "004-review-claude.md",
    };

    /// <summary>Reviewers that hand back an unsealed draft, and a round's leftovers the walk must commit.</summary>
    private sealed class PairReviewSteps(
        Func<Run, int, CancellationToken, Task<ReviewRead>> review,
        Func<Run, int, Task<RoundLeftovers?>>? stray = null)
        : IAgentStepRunner
    {
        public ConcurrentQueue<int> RanAt { get; } = new();

        public ConcurrentQueue<int> Sealed { get; } = new();

        public int StrayCalls { get; private set; }

        public Task<AgentStepResult> RunAsync(
            Run run,
            int position,
            TaskBrief brief,
            CancellationToken cancellationToken = default,
            CancellationToken stoppingToken = default) =>
            Task.FromResult(PretendSteps.Fine(run.Steps[position].Name));

        public Task<ReviewRead> RunReviewAsync(
            Run run,
            int position,
            TaskBrief brief,
            CancellationToken cancellationToken = default,
            CancellationToken stoppingToken = default)
        {
            RanAt.Enqueue(position);

            return review(run, position, cancellationToken);
        }

        public Task<AgentStepResult> SealReviewAsync(
            ReviewDraft draft,
            Run recordRun,
            TaskBrief brief,
            CancellationToken stoppingToken = default)
        {
            Sealed.Enqueue(draft.Position);

            return Task.FromResult(new AgentStepResult
            {
                Succeeded = true,
                Detail = "Reviewed the change: PASS.",
                Commit = $"seal-{draft.Position}",
                Verdict = ReviewVerdict.Pass,
            });
        }

        public Task<RoundLeftovers?> CommitRoundApartAsync(
            Run run,
            int position,
            RunStep step,
            string stepBase,
            string directory,
            TaskBrief brief,
            string description,
            CancellationToken cancellationToken = default)
        {
            StrayCalls++;

            return stray is null ? Task.FromResult<RoundLeftovers?>(null) : stray(run, position);
        }

        public Task<string?> RecordCancelAsync(
            Run run,
            int position,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<string?>(PretendSteps.CancelCommit);
    }

    private sealed class PairSteps(Func<Run, int, CancellationToken, Task<AgentStepResult>> answer)
        : IAgentStepRunner
    {
        public ConcurrentQueue<int> RanAt { get; } = new();

        public Task<AgentStepResult> RunAsync(
            Run run,
            int position,
            TaskBrief brief,
            CancellationToken cancellationToken = default,
            CancellationToken stoppingToken = default)
        {
            RanAt.Enqueue(position);

            return answer(run, position, cancellationToken);
        }

        public Task<string?> RecordCancelAsync(
            Run run,
            int position,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<string?>(PretendSteps.CancelCommit);
    }
}
