using System.Collections.Concurrent;
using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.GitHub;
using KnowledgeNetwork.Orchestration.Power;
using KnowledgeNetwork.Orchestration.Processes;
using KnowledgeNetwork.Orchestration.Runs.Coordination;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.Runs.Storage;
using KnowledgeNetwork.Orchestration.Workspaces;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.IntegrationTests.Runs.Coordination;

public sealed class RunCoordinatorResumeAsyncTests : RunCoordinatorTestsBase
{
    [Fact]
    public async Task ResumeAsync_UnknownRun_ReturnsNull()
    {
        // The controller turns null into a 404.
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .Build();

            (await coordinator.ResumeAsync("nope")).ShouldBeNull();
        });
    }

    [Fact]
    public async Task ResumeAsync_WorkingRun_Refuses()
    {
        // Only a paused run is resting, so a run that is working has nothing to resume.
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .Build();

            var run = RunBuilder.Usual().Build();
            store.Add(run);

            await AssertResumeRefusedAsync(coordinator, store, run.Id);
        });
    }

    [Fact]
    public async Task ResumeAsync_FailedRun_Refuses()
    {
        // A failed run has ended: Retry brings it back, and Resume must not do it by another name.
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .Build();

            var run = RunBuilder.Usual().Build().Failed(0, "Preparing the working copy failed.");
            StoredRuns.AddWithMoves(store, run);

            await AssertResumeRefusedAsync(coordinator, store, run.Id);
        });
    }

    [Fact]
    public async Task ResumeAsync_RunWaitingAtADecision_Refuses()
    {
        // A decision that was never paused already offers its three choices, so there is nothing to
        // put back.
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(FlaggingOnce())
                .Build();

            var started = await coordinator.StartAsync(Request());
            await WaitForDecide(store, started.Id);

            await AssertResumeRefusedAsync(coordinator, store, started.Id);

            State(store.Find(started.Id)!, "Decide").ShouldBe(RunStepState.Waiting);

            await Cleared(coordinator, started.Id);
        });
    }

    /// <summary>Checks that Resume is refused for a run that is not paused, and writes nothing.</summary>
    private static async Task AssertResumeRefusedAsync(RunCoordinator coordinator, WatchedRunStore store, string id)
    {
        var before = store.Moves(id).Count;
        var result = await coordinator.ResumeAsync(id);

        result.ShouldNotBeNull();
        result.Succeeded.ShouldBeFalse();
        result.Detail.ShouldContain("not paused", Case.Sensitive);
        store.Moves(id).Count.ShouldBe(before);
    }

    [Fact]
    public async Task ResumeAsync_RunPausedAtADecision_RepeatsNoJudgeSession()
    {
        // Never twice, through the real judge (ADR-014 §6): pausing and resuming walks the run
        // again, and no moment is judged twice for the same step and attempt.
        using var folder = new TempFolder("kn-judge-");

        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(FlaggingOnce())
                .WithPersonSteps(new PretendPersonSteps())
                .WithJudge(RealJudge(store, folder))
                .WithJudgeSessions(store)
                .WithJudgeOptions(Judging())
                .Build();

            var started = await coordinator.StartAsync(Request());
            await WaitForDecide(store, started.Id);

            // The block's Check and its flagged Review each end a round.
            var rounds = store.Of(started.Id).Count(session => session.Moment == JudgeMoment.AfterRound);
            rounds.ShouldBe(2);

            (await coordinator.AnswerAsync(started.Id, "", DecideAnswer.Pause))!.Succeeded.ShouldBeTrue();
            (await coordinator.ResumeAsync(started.Id))!.Succeeded.ShouldBeTrue();
            (await coordinator.AnswerAsync(started.Id, "", DecideAnswer.ContinueWithoutResolution))!.Succeeded.ShouldBeTrue();

            await WaitForEnd(store, started.Id);
            await WaitUntilNoPassUnderWay(coordinator);

            var sessions = store.Of(started.Id);

            sessions.Count(session => session.Moment == JudgeMoment.AfterRound).ShouldBe(rounds);
            sessions.Select(session => (session.Moment, session.StepId, session.StepAttempt)).ShouldBeUnique();

            await Cleared(coordinator, started.Id);
        });
    }
}
