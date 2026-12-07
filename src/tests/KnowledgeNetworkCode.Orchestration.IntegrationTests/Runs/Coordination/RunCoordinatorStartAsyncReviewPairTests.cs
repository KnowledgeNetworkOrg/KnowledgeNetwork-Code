using System.Collections.Concurrent;
using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Runs.Coordination;
using KnowledgeNetworkCode.Orchestration.Runs.LiveUpdates;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Runs.StepMoves;
using KnowledgeNetworkCode.Orchestration.Runs.StepRunning;
using KnowledgeNetworkCode.Orchestration.Runs.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Runs.Coordination;

/// <summary>A round's two reviewers running side by side, and what happens when one does not succeed.</summary>
public sealed class RunCoordinatorStartAsyncReviewPairTests : RunCoordinatorTestsBase
{
    /// <summary>The draft pull request number a test's run holds.</summary>
    private const int DraftNumber = 50;

    [Fact]
    public async Task RetryAsync_TwoReviewers_BothRunBeforeEitherEnds()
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
    public async Task RetryAsync_OneReviewerEndsWhileTheOtherRuns_StaysRunningWithNoEndingWritten()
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
    public async Task RetryAsync_TheFirstReviewerFlags_ItsDecisionWaitsUntilTheSecondHasEnded()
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

    [Theory]
    [InlineData(ReviewerRole.Journey)]
    [InlineData(ReviewerRole.Second)]
    public async Task RetryAsync_OneReviewerFails_RunsOnlyTheFailedOneAgain(ReviewerRole failing)
    {
        using var folder = new TempFolder("kn-pair-");
        var run = StoppedBeforeStart(folder);

        await WithFreshStore(async store =>
        {
            StoredRuns.AddWithMoves(store, run);

            var failingAttempts = 0;

            var steps = new PairSteps((current, position, _) =>
            {
                var step = current.Steps[position];

                if (step.Kind != RunStepKind.Review)
                {
                    return Task.FromResult(PretendSteps.Fine(step.Name));
                }

                if ((step.ReviewerRole ?? ReviewerRole.Journey) == failing
                    && Interlocked.Increment(ref failingAttempts) == 1)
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
            var (failedAt, otherAt) = failing == ReviewerRole.Journey ? pair : (pair.Second, pair.First);

            failed.State.ShouldBe(RunState.Failed);
            failed.Steps[failedAt].State.ShouldBe(RunStepState.Failed);
            failed.Steps[otherAt].State.ShouldBe(RunStepState.Succeeded);
            steps.RanAt.Count(at => at == failedAt).ShouldBe(1);
            steps.RanAt.Count(at => at == otherAt).ShouldBe(1);

            (await coordinator.RetryAsync(run.Id))!.Succeeded.ShouldBeTrue();

            var finished = await WaitForEnd(store, run.Id);

            finished.State.ShouldBe(RunState.Finished);
            steps.RanAt.Count(at => at == failedAt).ShouldBe(2);
            steps.RanAt.Count(at => at == otherAt).ShouldBe(1);

            await Cleared(coordinator, run.Id);
        });
    }

    [Fact]
    public async Task RetryAsync_AReviewerGoesSilent_TheOtherRunsToItsEndAndBothAreRecorded()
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
    public async Task RetryAsync_TheEarlierReviewerRunsOutOfAllowance_HoldsTheQueue()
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
    public async Task RetryAsync_TheLaterReviewerRunsOutOfAllowance_HoldsTheQueue()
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
    public async Task RetryAsync_BothReviewersFlag_OneDecisionCarriesBothQuestions()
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
    public async Task RetryAsync_OneFailsAndTheOtherFlags_RetryReachesTheFlagsDecision()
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
    public async Task RetryAsync_APairThatSucceeds_RunsOneJudgeSessionAfterThePairWrite()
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
    public async Task RetryAsync_AReviewerLeftAFile_TheRoundCommitsItApartOnItsLaterReviewerOnce()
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

    [Fact]
    public async Task RetryAsync_AReviewerFails_ClosesTheDraftTellsTheBoardAndAsksTheJudgeOnce()
    {
        using var folder = new TempFolder("kn-pair-");
        var run = WithADraftAndAJudge(StoppedBeforeStart(folder));

        await WithFreshStore(async store =>
        {
            StoredRuns.AddWithMoves(store, run);

            var reporter = new PretendReporter();
            var pullRequests = new PretendPullRequests();
            var judge = new PretendJudge();
            var events = new PretendEventHub();

            var steps = new PairSteps((current, position, _) =>
            {
                var step = current.Steps[position];

                return Task.FromResult(
                    step.Kind == RunStepKind.Review && (step.ReviewerRole ?? ReviewerRole.Journey) == ReviewerRole.Journey
                        ? new AgentStepResult { Succeeded = false, Detail = "The reviewer failed.", Outcome = AgentOutcome.Failed }
                        : PretendSteps.Fine(step.Name) with { Verdict = ReviewVerdict.Pass });
            });

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithReporter(reporter)
                .WithPullRequests(pullRequests)
                .WithJudge(judge)
                .WithEvents(events)
                .Build();

            (await coordinator.RetryAsync(run.Id))!.Succeeded.ShouldBeTrue();

            var failed = await WaitForEnd(store, run.Id);

            failed.State.ShouldBe(RunState.Failed);
            pullRequests.Closed.ShouldBe((run.Repository, DraftNumber));
            reporter.Told.Count(moment => moment == RunMoment.Failed).ShouldBe(1);
            judge.Calls.Count(moment => moment == JudgeMoment.AfterFailure).ShouldBe(1);
            events.Closed.ShouldContain(run.Id);

            await Cleared(coordinator, run.Id);
        });
    }

    [Fact]
    public async Task Dispose_BothReviewersRun_TellsNeitherTheBoardNorTheJudgeAndLeavesTheDraftAlone()
    {
        // A machine switching off is not the run failing: both endings are written, and then only
        // the transcript is closed.
        using var folder = new TempFolder("kn-pair-");
        var run = WithADraftAndAJudge(StoppedBeforeStart(folder));

        await WithFreshStore(async store =>
        {
            StoredRuns.AddWithMoves(store, run);

            var reporter = new PretendReporter();
            var pullRequests = new PretendPullRequests();
            var judge = new PretendJudge();
            var events = new PretendEventHub();
            var bothStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var startedReviews = 0;

            var steps = new PairSteps(async (current, position, token) =>
            {
                var step = current.Steps[position];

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

            var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithReporter(reporter)
                .WithPullRequests(pullRequests)
                .WithJudge(judge)
                .WithEvents(events)
                .Build();

            (await coordinator.RetryAsync(run.Id))!.Succeeded.ShouldBeTrue();

            await bothStarted.Task.WaitAsync(TestWaits.StuckAfter);

            coordinator.Dispose();

            var interrupted = await WaitForClose(store, run.Id, events);
            var pair = Reviewers(interrupted);

            interrupted.State.ShouldBe(RunState.Interrupted);
            interrupted.Steps[pair.First].State.ShouldBe(RunStepState.Interrupted);
            interrupted.Steps[pair.Second].State.ShouldBe(RunStepState.Interrupted);
            reporter.Told.ShouldNotContain(RunMoment.Failed);
            judge.Calls.ShouldNotContain(JudgeMoment.AfterFailure);
            pullRequests.Calls.ShouldNotContain("close");
            events.Closed.ShouldContain(run.Id);
        });
    }

    [Fact]
    public async Task RetryAsync_BothReviewersCostSomething_BothCostsReachTheStoreWithTheirEndings()
    {
        using var folder = new TempFolder("kn-pair-");
        var run = StoppedBeforeStart(folder);

        await WithFreshStore(async store =>
        {
            StoredRuns.AddWithMoves(store, run);

            var steps = new PairReviewSteps((current, position, _) =>
                Task.FromResult(new ReviewRead(Draft(current, position, Cost(current, position)), null)));

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .Build();

            (await coordinator.RetryAsync(run.Id))!.Succeeded.ShouldBeTrue();

            var finished = await WaitForEnd(store, run.Id);
            var pair = Reviewers(finished);

            finished.State.ShouldBe(RunState.Finished);
            store.CostsWrittenWithMovesOf(run.Id).Select(cost => (cost.StepId, cost.SizeInDollars)).ShouldBe(
            [
                (finished.Steps[pair.First].Id, CostOfThe(pair.First)),
                (finished.Steps[pair.Second].Id, CostOfThe(pair.Second)),
            ]);

            await Cleared(coordinator, run.Id);
        });
    }

    [Fact]
    public async Task RetryAsync_TheSecondReviewerLeavesOnlyNitsAtTheCutoff_MarksItsEndingAndFinishes()
    {
        using var folder = new TempFolder("kn-pair-");
        var run = StoppedBeforeStart(folder, PairRunAllowing(0, ReviewLevels.ExhaustiveName));

        await WithFreshStore(async store =>
        {
            StoredRuns.AddWithMoves(store, run);

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(LeavingANit())
                .Build();

            (await coordinator.RetryAsync(run.Id))!.Succeeded.ShouldBeTrue();

            var finished = await WaitForEnd(store, run.Id);
            var pair = Reviewers(finished);

            finished.State.ShouldBe(RunState.Finished);
            finished.Steps[pair.Second].EndedAtNitCutoff.ShouldBeTrue();
            finished.Steps[pair.First].EndedAtNitCutoff.ShouldBeFalse();

            await Cleared(coordinator, run.Id);
        });
    }

    [Fact]
    public async Task RetryAsync_TheLoopsChangeDoesNotFitAtTheNitCutoff_StopsAtTheLaterReviewerKeepingTheCutoffAndBothCosts()
    {
        // The first reviewer's Finish survives the rewrite, so the store throws only once: the
        // write that records the stop must go through.
        using var folder = new TempFolder("kn-pair-");
        var run = WithADraftAndAJudge(StoppedBeforeStart(folder, PairRunAllowing(0, ReviewLevels.ExhaustiveName)));

        await WithFreshStore(async store =>
        {
            StoredRuns.AddWithMoves(store, run);

            var reporter = new PretendReporter();
            var pullRequests = new PretendPullRequests();
            var judge = new PretendJudge();

            using var coordinator = new RunCoordinatorBuilder(new ThrowingChangesStore(store, StepEvent.Finish, times: 1))
                .WithAgentSteps(LeavingANit())
                .WithReporter(reporter)
                .WithPullRequests(pullRequests)
                .WithJudge(judge)
                .Build();

            (await coordinator.RetryAsync(run.Id))!.Succeeded.ShouldBeTrue();

            var failed = await WaitForEnd(store, run.Id);
            var pair = Reviewers(failed);

            failed.State.ShouldBe(RunState.Failed);
            failed.Steps[pair.First].State.ShouldBe(RunStepState.Succeeded);
            failed.Steps[pair.Second].State.ShouldBe(RunStepState.Failed);
            failed.Steps[pair.Second].Detail.ShouldNotBeNull().ShouldContain("list changed while it worked", Case.Sensitive);
            failed.Steps[pair.Second].EndedAtNitCutoff.ShouldBeTrue();
            store.CostsWrittenWithMovesOf(run.Id).Count.ShouldBe(2);
            reporter.Told.Count(moment => moment == RunMoment.Failed).ShouldBe(1);
            judge.Calls.Count(moment => moment == JudgeMoment.AfterFailure).ShouldBe(1);
            pullRequests.Closed.ShouldBe((run.Repository, DraftNumber));

            await Cleared(coordinator, run.Id);
        });
    }

    [Fact]
    public async Task RetryAsync_TheEndingsAreRefused_StopsAtTheLaterReviewerWithBothCostsAndTellsTheBoard()
    {
        using var folder = new TempFolder("kn-pair-");
        var run = WithADraftAndAJudge(StoppedBeforeStart(folder));

        await WithFreshStore(async store =>
        {
            StoredRuns.AddWithMoves(store, run);

            var reporter = new PretendReporter();
            var pullRequests = new PretendPullRequests();
            var judge = new PretendJudge();
            var steps = new PairReviewSteps((current, position, _) =>
                Task.FromResult(new ReviewRead(Draft(current, position, Cost(current, position)), null)));

            using var coordinator = new RunCoordinatorBuilder(
                    new RefusingStore(store, Reviewers(run).Second, StepEvent.Finish))
                .WithAgentSteps(steps)
                .WithReporter(reporter)
                .WithPullRequests(pullRequests)
                .WithJudge(judge)
                .Build();

            (await coordinator.RetryAsync(run.Id))!.Succeeded.ShouldBeTrue();

            var failed = await WaitForEnd(store, run.Id);
            var pair = Reviewers(failed);

            failed.State.ShouldBe(RunState.Failed);
            failed.Steps[pair.First].State.ShouldBe(RunStepState.Succeeded);
            failed.Steps[pair.Second].State.ShouldBe(RunStepState.Failed);
            failed.Steps[pair.Second].Detail.ShouldNotBeNull().ShouldContain("could not be written", Case.Sensitive);
            store.CostsWrittenWithMovesOf(run.Id).Count.ShouldBe(2);
            reporter.Told.Count(moment => moment == RunMoment.Failed).ShouldBe(1);
            judge.Calls.Count(moment => moment == JudgeMoment.AfterFailure).ShouldBe(1);
            pullRequests.Closed.ShouldBe((run.Repository, DraftNumber));

            await Cleared(coordinator, run.Id);
        });
    }

    [Fact]
    public async Task RetryAsync_TheSealThrows_FailsBothReviewersInOneWriteAndSettlesTheRound()
    {
        using var folder = new TempFolder("kn-pair-");
        var run = WithADraftAndAJudge(StoppedBeforeStart(folder));

        await WithFreshStore(async store =>
        {
            StoredRuns.AddWithMoves(store, run);

            var reporter = new PretendReporter();
            var pullRequests = new PretendPullRequests();
            var judge = new PretendJudge();

            var steps = new PairReviewSteps(
                (current, position, _) => Task.FromResult(new ReviewRead(Draft(current, position), null)),
                seal: _ => throw new InvalidOperationException("The seal could not be written."));

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithReporter(reporter)
                .WithPullRequests(pullRequests)
                .WithJudge(judge)
                .Build();

            (await coordinator.RetryAsync(run.Id))!.Succeeded.ShouldBeTrue();

            var failed = await WaitForEnd(store, run.Id);
            var pair = Reviewers(failed);

            failed.State.ShouldBe(RunState.Failed);
            failed.Steps[pair.First].State.ShouldBe(RunStepState.Failed);
            failed.Steps[pair.Second].State.ShouldBe(RunStepState.Failed);
            failed.Steps[pair.First].Detail.ShouldNotBeNull().ShouldContain("could not be sealed", Case.Sensitive);
            failed.Steps[pair.Second].Detail.ShouldNotBeNull().ShouldContain("could not be sealed", Case.Sensitive);
            steps.StrayCalls.ShouldBe(0);
            reporter.Told.Count(moment => moment == RunMoment.Failed).ShouldBe(1);
            judge.Calls.Count(moment => moment == JudgeMoment.AfterFailure).ShouldBe(1);
            pullRequests.Closed.ShouldBe((run.Repository, DraftNumber));

            await Cleared(coordinator, run.Id);
        });
    }

    [Fact]
    public async Task RetryAsync_TheStrayFilesCommitThrows_StillWritesBothEndingsAndFinishes()
    {
        using var folder = new TempFolder("kn-pair-");
        var run = StoppedBeforeStart(folder);

        await WithFreshStore(async store =>
        {
            StoredRuns.AddWithMoves(store, run);

            var factory = new RecordingLoggerFactory();

            var steps = new PairReviewSteps(
                (current, position, _) => Task.FromResult(new ReviewRead(Draft(current, position), null)),
                (_, _) => throw new InvalidOperationException("git could not commit."));

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithLoggerFactory(factory)
                .Build();

            (await coordinator.RetryAsync(run.Id))!.Succeeded.ShouldBeTrue();

            var finished = await WaitForEnd(store, run.Id);
            var pair = Reviewers(finished);

            finished.State.ShouldBe(RunState.Finished);
            finished.Steps[pair.First].State.ShouldBe(RunStepState.Succeeded);
            finished.Steps[pair.Second].State.ShouldBe(RunStepState.Succeeded);
            finished.Steps[pair.Second].Commit.ShouldBe($"seal-{pair.Second}");
            factory.Entries.ShouldContain(entry =>
                entry.Level == LogLevel.Warning
                && entry.Message.Contains("could not commit what its reviewers left", StringComparison.Ordinal));

            await Cleared(coordinator, run.Id);
        });
    }

    [Fact]
    public async Task RetryAsync_AReviewerThrows_FailsItAndSealsTheOtherWithItsCost()
    {
        using var folder = new TempFolder("kn-pair-");
        var run = WithADraftAndAJudge(StoppedBeforeStart(folder));

        await WithFreshStore(async store =>
        {
            StoredRuns.AddWithMoves(store, run);

            var reporter = new PretendReporter();
            var judge = new PretendJudge();

            var steps = new PairReviewSteps((current, position, _) =>
                (current.Steps[position].ReviewerRole ?? ReviewerRole.Journey) == ReviewerRole.Journey
                    ? throw new InvalidOperationException("The agent could not start.")
                    : Task.FromResult(new ReviewRead(Draft(current, position, Cost(current, position)), null)));

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithReporter(reporter)
                .WithJudge(judge)
                .Build();

            (await coordinator.RetryAsync(run.Id))!.Succeeded.ShouldBeTrue();

            var failed = await WaitForEnd(store, run.Id);
            var pair = Reviewers(failed);

            failed.State.ShouldBe(RunState.Failed);
            failed.Steps[pair.First].State.ShouldBe(RunStepState.Failed);
            failed.Steps[pair.First].Detail.ShouldNotBeNull().ShouldContain("could not be run: The agent could not start.", Case.Sensitive);
            failed.Steps[pair.Second].State.ShouldBe(RunStepState.Succeeded);
            steps.Sealed.ShouldBe([pair.Second]);
            store.CostsWrittenWithMovesOf(run.Id).Select(cost => cost.StepId).ShouldBe([failed.Steps[pair.Second].Id]);
            reporter.Told.Count(moment => moment == RunMoment.Failed).ShouldBe(1);
            judge.Calls.Count(moment => moment == JudgeMoment.AfterFailure).ShouldBe(1);

            await Cleared(coordinator, run.Id);
        });
    }

    [Fact]
    public async Task Dispose_BeforeTheReviewersBegin_InterruptsTheFirstAndStartsNeither()
    {
        // The retry reads where the working copy stands twice, to go back and to head, and the
        // pair reads it a third time for its starting point: the tool stops during that read.
        using var folder = new TempFolder("kn-pair-");
        var run = StoppedBeforeStart(folder);

        await WithFreshStore(async store =>
        {
            StoredRuns.AddWithMoves(store, run);

            var reporter = new PretendReporter();
            var events = new PretendEventHub();
            var steps = new PairSteps((current, position, _) =>
                Task.FromResult(PretendSteps.Fine(current.Steps[position].Name) with { Verdict = ReviewVerdict.Pass }));

            RunCoordinator? coordinator = null;

            coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithReporter(reporter)
                .WithEvents(events)
                .WithCommits(new HeadsThatStop(3, () => coordinator!.Dispose()))
                .Build();

            (await coordinator.RetryAsync(run.Id))!.Succeeded.ShouldBeTrue();

            var stopped = await WaitForClose(store, run.Id, events);
            var pair = Reviewers(stopped);

            stopped.State.ShouldBe(RunState.Interrupted);
            stopped.Steps[pair.First].State.ShouldBe(RunStepState.Interrupted);
            stopped.Steps[pair.First].Detail.ShouldNotBeNull().ShouldStartWith(
                "The tool stopped before this step began.", Case.Sensitive);
            stopped.Steps[pair.Second].State.ShouldBe(RunStepState.Waiting);
            steps.RanAt.ShouldBeEmpty();
            reporter.Told.ShouldNotContain(RunMoment.Failed);
        });
    }

    [Fact]
    public async Task CancelAsync_WhileThePairsStartingPointIsRead_CancelsTheFirstAndStartsNeither()
    {
        // The same third read as above, held until the person's cancel reaches it. The retry has
        // given the run's one writer slot back by then, or the cancel would be refused as busy.
        using var folder = new TempFolder("kn-pair-");
        var run = StoppedBeforeStart(folder);

        await WithFreshStore(async store =>
        {
            StoredRuns.AddWithMoves(store, run);

            var reading = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var steps = new PairSteps((current, position, _) =>
                Task.FromResult(PretendSteps.Fine(current.Steps[position].Name) with { Verdict = ReviewVerdict.Pass }));

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithCommits(new HeadsThatStop(3, () => reading.TrySetResult(), holdUntilCancelled: true))
                .Build();

            (await coordinator.RetryAsync(run.Id))!.Succeeded.ShouldBeTrue();

            await reading.Task.WaitAsync(TestWaits.StuckAfter);

            (await coordinator.CancelAsync(run.Id))!.Succeeded.ShouldBeTrue();

            var cancelled = await WaitForEnd(store, run.Id);
            var pair = Reviewers(cancelled);

            cancelled.State.ShouldBe(RunState.Cancelled);
            cancelled.Steps[pair.First].State.ShouldBe(RunStepState.Cancelled);
            cancelled.Steps[pair.Second].State.ShouldBe(RunStepState.Waiting);
            steps.RanAt.ShouldBeEmpty();

            await Discarded(coordinator, run.Id);
        });
    }

    [Fact]
    public async Task CancelAsync_AfterBothReviewersAreSealed_RecordsBothCancelledAndWritesNoEnding()
    {
        // The seals are on the branch but their endings are not recorded: the cancel records both
        // reviewers from the run as it stands, and the pair's costs are never written.
        using var folder = new TempFolder("kn-pair-");
        var run = StoppedBeforeStart(folder);

        await WithFreshStore(async store =>
        {
            StoredRuns.AddWithMoves(store, run);

            var sealing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            var steps = new PairReviewSteps(
                (current, position, _) => Task.FromResult(new ReviewRead(Draft(current, position, Cost(current, position)), null)),
                seal: async draft =>
                {
                    sealing.TrySetResult();

                    await release.Task;

                    return PassedSeal(draft);
                });

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .Build();

            (await coordinator.RetryAsync(run.Id))!.Succeeded.ShouldBeTrue();

            await sealing.Task.WaitAsync(TestWaits.StuckAfter);

            // Not awaited yet: the cancel waits for the work, which waits for the seal, and the
            // person's cancel is already in force when this call returns its task.
            var cancelling = coordinator.CancelAsync(run.Id);

            release.SetResult();

            (await cancelling)!.Succeeded.ShouldBeTrue();

            var cancelled = await WaitForEnd(store, run.Id);
            var pair = Reviewers(cancelled);

            cancelled.State.ShouldBe(RunState.Cancelled);
            cancelled.Steps[pair.First].State.ShouldBe(RunStepState.Cancelled);
            cancelled.Steps[pair.Second].State.ShouldBe(RunStepState.Cancelled);
            steps.Sealed.Count.ShouldBe(2);
            store.CostsWrittenWithMovesOf(run.Id).ShouldBeEmpty();
            store.Moves(run.Id)
                .Where(move => move.PositionWhenWritten == pair.First || move.PositionWhenWritten == pair.Second)
                .ShouldNotContain(move => move.Event == StepEvent.Finish || move.Event == StepEvent.Fail);

            await Discarded(coordinator, run.Id);
        });
    }

    [Fact]
    public async Task RetryAsync_ThePairEnds_RebuildsTheDraftsDescriptionAfterTheEndings()
    {
        // The round flags, so the run rests at its decision and neither a landing nor a pause adds
        // a rebuild: the retry rebuilds the description once, and the pair's own upkeep is the second.
        using var folder = new TempFolder("kn-pair-");
        var run = WithADraftAndAJudge(StoppedBeforeStart(folder));

        await WithFreshStore(async store =>
        {
            StoredRuns.AddWithMoves(store, run);

            var pullRequests = new PretendPullRequests();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(FlaggingTheRound())
                .WithPullRequests(pullRequests)
                .Build();

            (await coordinator.RetryAsync(run.Id))!.Succeeded.ShouldBeTrue();

            await WaitForDecide(store, run.Id);

            pullRequests.Updated.Count.ShouldBe(2);

            await Cleared(coordinator, run.Id);
        });
    }

    [Fact]
    public async Task RetryAsync_TheDraftCannotBeRebuilt_StillEndsTheRoundAtItsDecision()
    {
        // The rebuild absorbs the refusal itself, for the retry's call and the pair's alike, so
        // the walk's own catch around its upkeep is out of reach: only a store whose Find throws
        // gets there, and no stand-in here does.
        using var folder = new TempFolder("kn-pair-");
        var run = WithADraftAndAJudge(StoppedBeforeStart(folder));

        await WithFreshStore(async store =>
        {
            StoredRuns.AddWithMoves(store, run);

            var pullRequests = new PretendPullRequests { RefuseUpdate = "The draft is gone." };
            var factory = new RecordingLoggerFactory();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(FlaggingTheRound())
                .WithPullRequests(pullRequests)
                .WithLoggerFactory(factory)
                .Build();

            (await coordinator.RetryAsync(run.Id))!.Succeeded.ShouldBeTrue();

            var waiting = await WaitForDecide(store, run.Id);
            var pair = Reviewers(waiting);

            waiting.Steps[pair.First].State.ShouldBe(RunStepState.Succeeded);
            waiting.Steps[pair.Second].State.ShouldBe(RunStepState.Succeeded);
            pullRequests.Calls.Count(call => call == "update").ShouldBe(2);
            factory.Entries.Count(entry =>
                entry.Level == LogLevel.Warning
                && entry.Message.Contains("could not rebuild its pull request description", StringComparison.Ordinal))
                .ShouldBe(2);

            await Cleared(coordinator, run.Id);
        });
    }

    [Fact]
    public async Task RetryAsync_ARoundSendsTheLoopRoundAgain_LogsWhatTheLoopDecidedOnce()
    {
        using var folder = new TempFolder("kn-pair-");
        var run = StoppedBeforeStart(folder, PairRunAllowing(1, ReviewLevels.MinimalName));

        await WithFreshStore(async store =>
        {
            StoredRuns.AddWithMoves(store, run);

            var factory = new RecordingLoggerFactory();

            // Both rounds send the loop round again: the first adds a Fix, and the second reaches the
            // limit and pauses, so no sign-off asks for a Check this check-less run does not have.
            var steps = new PairReviewSteps(
                (current, position, _) => Task.FromResult(new ReviewRead(Draft(current, position), null)),
                seal: draft => Task.FromResult(PassedSeal(draft) with { Verdict = ReviewVerdict.Revise }));

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithLoggerFactory(factory)
                .Build();

            (await coordinator.RetryAsync(run.Id))!.Succeeded.ShouldBeTrue();

            await WaitForDecide(store, run.Id);

            factory.EntriesOf<LoopDecisionLog>().Count(entry =>
                    entry.Message.Contains("adds a Fix and a review by both reviewers", StringComparison.Ordinal))
                .ShouldBe(1);

            await Cleared(coordinator, run.Id);
        });
    }

    [Fact]
    public async Task RetryAsync_ARoundChangesNothingAndLandIsNext_LeavesTheRoundsJudgeSessionToTheOneBeforeLand()
    {
        using var folder = new TempFolder("kn-pair-");
        var run = StoppedBeforeStart(folder) with { Judge = new JudgePick { Agent = "claude" } };

        await WithFreshStore(async store =>
        {
            StoredRuns.AddWithMoves(store, run);

            var judge = new PretendJudge();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PairReviewSteps((current, position, _) =>
                    Task.FromResult(new ReviewRead(Draft(current, position), null))))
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

    /// <summary>The run with a draft pull request open on it and a conflict judge picked.</summary>
    private static Run WithADraftAndAJudge(Run run) => run with
    {
        PullRequestNumber = DraftNumber,
        PullRequestUrl = $"https://github.com/{run.Repository}/pull/{DraftNumber}",
        Judge = new JudgePick { Agent = "claude" },
    };

    /// <summary>
    /// Reviewers whose second reviewer leaves one Nit open and presses PASS, each with a cost of its
    /// own, as a round at the Nit cutoff does.
    /// </summary>
    private static PairReviewSteps LeavingANit() => new(
        (current, position, _) => Task.FromResult(new ReviewRead(Draft(current, position, Cost(current, position)), null)),
        seal: draft => Task.FromResult(
            draft.Step.ReviewerRole == ReviewerRole.Second
                ? PassedSeal(draft) with
                {
                    Findings = new StepFindings
                    {
                        Reports =
                        [
                            new FindingReport { Id = "R1-1", Bucket = FindingBucket.Nit, What = "A name could be clearer." },
                        ],
                    },
                }
                : PassedSeal(draft)));

    /// <summary>Reviewers whose journey reviewer raises a flag, so the round ends at a decision and nothing lands.</summary>
    private static PairReviewSteps FlaggingTheRound() => new(
        (current, position, _) => Task.FromResult(new ReviewRead(Draft(current, position), null)),
        seal: draft => Task.FromResult(
            draft.Step.ReviewerRole == ReviewerRole.Second
                ? PassedSeal(draft)
                : PassedSeal(draft) with { Flag = TooBroad }));

    /// <summary>The cost a reviewer's draft carries: a different size for each position, so a row says whose it is.</summary>
    private static StepCost Cost(Run run, int position) => new()
    {
        RunId = run.Id,
        PositionWhenWritten = position,
        StepId = run.Steps[position].Id,
        Attempt = run.Steps[position].Attempt,
        Kind = RunStepKind.Review,
        Name = "Review",
        Origin = RunStepOrigin.ReviewLoop,
        Round = 1,
        Agent = "claude",
        Program = "claude-code 2.1.269",
        Model = null,
        Effort = null,
        Outcome = AgentOutcome.Succeeded,
        FinishedAt = DateTimeOffset.UtcNow,
        Duration = TimeSpan.FromSeconds(3),
        Turns = 2,
        SizeInDollars = CostOfThe(position),
        Usage = null,
    };

    private static decimal CostOfThe(int position) => position / 10m;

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

    /// <summary>
    /// A run stopped between the step before its round and the pair's start, which is the usual pair
    /// run unless a test gives the pair it wants.
    /// </summary>
    private static Run StoppedBeforeStart(TempFolder folder, Run? pair = null)
    {
        File.WriteAllText(Path.Combine(folder.Path, ".git"), "gitdir: pretend");

        return ((pair ?? PairRun()) with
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

    /// <summary>The usual pair, its reviewers each allowed this many fixes, at the review level given.</summary>
    private static Run PairRunAllowing(int fixes, string level) => RunBuilder.WithSteps(
            StepBuilder.Prepare(),
            StepBuilder.Plan(),
            StepBuilder.Edit(),
            StepBuilder.Review().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Reviews)
                .InsertedBy(RunStepOrigin.ReviewLoop, 1).AllowingFixes(fixes),
            StepBuilder.Review().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Reviews)
                .InsertedBy(RunStepOrigin.ReviewLoop, 1).AsReviewer(ReviewerRole.Second).AllowingFixes(fixes),
            StepBuilder.Land())
        .AtLevel(level)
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

    private static ReviewDraft Draft(Run run, int position, StepCost? cost = null) => new()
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
        Cost = cost,
    };

    /// <summary>What sealing a draft gives when nothing is wrong with it: PASS, committed by the seal.</summary>
    private static AgentStepResult PassedSeal(ReviewDraft draft) => new()
    {
        Succeeded = true,
        Detail = "Reviewed the change: PASS.",
        Commit = $"seal-{draft.Position}",
        Verdict = ReviewVerdict.Pass,
    };

    /// <summary>
    /// Reviewers that hand back an unsealed draft, a round's leftovers the walk must commit, and a
    /// seal that a test may change from the one that passes.
    /// </summary>
    private sealed class PairReviewSteps(
        Func<Run, int, CancellationToken, Task<ReviewRead>> review,
        Func<Run, int, Task<RoundLeftovers?>>? stray = null,
        Func<ReviewDraft, Task<AgentStepResult>>? seal = null)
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

            return seal is null ? Task.FromResult(PassedSeal(draft)) : seal(draft);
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
