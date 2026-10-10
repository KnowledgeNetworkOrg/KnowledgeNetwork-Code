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
    [Fact]
    public async Task ResumeAsync_UnknownRun_ReturnsNull()
    {
        // The controller turns null into a 404.
        await WithFreshStore(async store =>
        {
            using var coordinator = NewCoordinator(store);

            Assert.Null(await coordinator.ResumeAsync("nope"));
        });
    }

    [Fact]
    public async Task ResumeAsync_WorkingRun_Refuses()
    {
        // Only a paused run is resting, so a run that is working has nothing to resume.
        await WithFreshStore(async store =>
        {
            using var coordinator = NewCoordinator(store);

            var run = NewStoredRun();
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
            using var coordinator = NewCoordinator(store);

            var run = NewStoredRun().Failed(0, "Preparing the working copy failed.");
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
            using var coordinator = Coordinated(
                store, FlaggingOnce(), new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), new DefaultWorkflowSource());

            var started = await coordinator.StartAsync(Request());
            await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide" && step.StartedAt is not null));

            await AssertResumeRefusedAsync(coordinator, store, started.Id);

            Assert.Equal(RunStepState.Waiting, State(store.Find(started.Id)!, "Decide"));

            await Cleared(coordinator, started.Id);
        });
    }

    /// <summary>Checks that Resume is refused for a run that is not paused, and writes nothing.</summary>
    private static async Task AssertResumeRefusedAsync(RunCoordinator coordinator, SqliteRunStore store, string id)
    {
        var before = store.Moves(id).Count;
        var result = await coordinator.ResumeAsync(id);

        Assert.NotNull(result);
        Assert.False(result.Succeeded);
        Assert.Contains("not paused", result.Detail);
        Assert.Equal(before, store.Moves(id).Count);
    }
}
