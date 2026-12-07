using System.Collections.Concurrent;
using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Git;
using KnowledgeNetworkCode.Orchestration.GitHub;
using KnowledgeNetworkCode.Orchestration.Power;
using KnowledgeNetworkCode.Orchestration.Processes;
using KnowledgeNetworkCode.Orchestration.Runs.Coordination;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Runs.StepMoves;
using KnowledgeNetworkCode.Orchestration.Runs.Storage;
using KnowledgeNetworkCode.Orchestration.Workspaces;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Runs.Coordination;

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

    public static TheoryData<string> NotPaused => new()
    {
        "working",
        "failed",
    };

    [Theory]
    [MemberData(nameof(NotPaused))]
    public async Task ResumeAsync_NotPaused_Refuses(string scenario)
    {
        // Only a paused run is resting: a working run has nothing to resume, and a failed run has
        // ended, so Retry brings it back and Resume must not do it by another name.
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .Build();

            var run = scenario == "working"
                ? store.Add(RunBuilder.Usual().Build())
                : StoredRuns.AddWithMoves(
                    store, RunBuilder.Usual().Build().Failed(0, "Preparing the working copy failed."));

            await AssertResumeRefusedAsync(coordinator, store, run.Id);
        });
    }

    [Fact]
    public async Task ResumeAsync_WaitingAtADecision_Refuses()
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
    public async Task ResumeAsync_RefusedResumeMove_RefusesAndStaysPaused()
    {
        // A store that refuses the Resume move must leave the decision resting rather than report
        // that the run was resumed.
        await WithFreshStore(async store =>
        {
            var run = RunBuilder.WithSteps(
                    StepBuilder.Prepare(),
                    StepBuilder.Plan(),
                    StepBuilder.Decide(RunStepOrigin.OutsideCard),
                    StepBuilder.Edit(),
                    StepBuilder.Land())
                .Build()
                .Succeeded(0, "Copied the repository and cut a branch.")
                .Succeeded(1, "Wrote a plan.");

            var stored = StoredRuns.AddWithMoves(store, run);

            store.Move(stored.Id, 2, StepEvent.Pause).ShouldBeOfType<MoveResult.Moved>();

            store.Find(stored.Id)!.State.ShouldBe(RunState.Paused);

            var before = store.Moves(stored.Id).Count;

            using var coordinator = new RunCoordinatorBuilder(new RefusingStore(store, 2, StepEvent.Resume)).Build();

            var result = await coordinator.ResumeAsync(stored.Id);

            result.ShouldNotBeNull();
            result.Succeeded.ShouldBeFalse();
            result.Detail.ShouldBe("The run could not be moved back to its decision, so it was not resumed.");
            store.Find(stored.Id)!.State.ShouldBe(RunState.Paused);
            store.Moves(stored.Id).Count.ShouldBe(before);
        });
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
                .WithHowARunGoes(Judging())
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
