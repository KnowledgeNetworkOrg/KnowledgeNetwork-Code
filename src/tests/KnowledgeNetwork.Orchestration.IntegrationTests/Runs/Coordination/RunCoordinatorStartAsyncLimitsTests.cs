using KnowledgeNetwork.Orchestration.Runs.Coordination;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.IntegrationTests.Runs.Coordination;

public sealed class RunCoordinatorStartAsyncLimitsTests : RunCoordinatorTestsBase
{
    [Fact]
    public async Task StartAsync_PrepareRunsOutOfTime_FailsItWithASentence()
    {
        await WithFreshStore(async store =>
        {
            var workspaces = new HeldWorkspaces();
            var clock = new FakeTimeProvider();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithWorkspaces(workspaces)
                .WithTime(clock)
                .Build();

            var started = await coordinator.StartAsync(Request());
            await workspaces.Creating.WaitAsync(TimeSpan.FromSeconds(10));

            clock.Advance(TimeSpan.FromMinutes(30));

            var failed = await WaitUntil(store, started.Id, run => run.State == RunState.Failed);

            failed.State.ShouldBe(RunState.Failed);
            Step(failed, "Prepare").State.ShouldBe(RunStepState.Failed);
            Step(failed, "Prepare").Detail.ShouldBe(
                "Preparing the working copy ran out of time after 30 minutes. Run the card again.");
            workspaces.Handed.IsCancellationRequested.ShouldBeTrue();

            await Discarded(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_DraftUpkeepRunsOutOfTime_TheWalkGoesOn()
    {
        await WithFreshStore(async store =>
        {
            var holding = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var clock = new FakeTimeProvider();
            var cutShort = false;

            var pullRequests = new PretendPullRequests
            {
                WhenAskedWithToken = async token =>
                {
                    holding.TrySetResult();

                    // A real-time ceiling, so an upkeep the limit never reaches ends and fails the
                    // check below, instead of holding the suite for ever.
                    try
                    {
                        await Task.Delay(TimeSpan.FromSeconds(30), token);
                    }
                    finally
                    {
                        cutShort = token.IsCancellationRequested;
                    }
                },
            };

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithWorkflows(ApproveList())
                .WithPullRequests(pullRequests)
                .WithTime(clock)
                .Build();

            var started = await coordinator.StartAsync(Request());
            await holding.Task.WaitAsync(TimeSpan.FromSeconds(10));

            clock.Advance(TimeSpan.FromMinutes(30));

            var waiting = await WaitForApprove(store, started.Id);

            waiting.State.ShouldBe(RunState.Idle);
            Step(waiting, "Approve").State.ShouldBe(RunStepState.Waiting);
            cutShort.ShouldBeTrue();

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_LimitSetBelowOne_UsesTheDefault()
    {
        await WithFreshStore(async store =>
        {
            var workspaces = new HeldWorkspaces();
            var clock = new FakeTimeProvider();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithWorkspaces(workspaces)
                .WithRunOptions(new FixedOptions<RunOptions>(new RunOptions { PrepareLimitMinutes = 0 }))
                .WithTime(clock)
                .Build();

            var started = await coordinator.StartAsync(Request());
            await workspaces.Creating.WaitAsync(TimeSpan.FromSeconds(10));

            clock.Advance(TimeSpan.FromMinutes(1));
            await Task.Delay(200);

            store.Find(started.Id)!.State.ShouldBe(RunState.Working);
            workspaces.Handed.IsCancellationRequested.ShouldBeFalse();

            clock.Advance(TimeSpan.FromMinutes(29));

            var failed = await WaitUntil(store, started.Id, run => run.State == RunState.Failed);

            Step(failed, "Prepare").Detail.ShouldBe(
                "Preparing the working copy ran out of time after 30 minutes. Run the card again.");

            await Discarded(coordinator, started.Id);
        });
    }
}
