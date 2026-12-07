using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Runs.LiveUpdates;
using KnowledgeNetworkCode.Orchestration.Runs.StepRunning;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Runs.StepRunning;

/// <summary>Following the agent program while it works.</summary>
public sealed class AgentWatchTests
{
    [Fact]
    public async Task WatchAsync_AgentFinishesTwice_KeepsTheLastFinish()
    {
        // An opencode agent woken after a stop sends another finish holding the totals so far, so
        // the step's account is the last one and the earlier one is not added to it.
        var watch = new AgentWatch(Substitute.For<IRunEventHub>(), NullLogger<AgentWatch>.Instance);
        var agent = new ScriptedAgent(_ => Task.FromResult<IReadOnlyList<AgentEvent>>(
        [
            new AgentRunFinished(
                AgentOutcome.Succeeded,
                "waiting for the suites",
                TimeSpan.FromSeconds(5),
                1,
                0.25m,
                "session",
                new AgentUsage(100, 10, null, null, null, null)),
            new AgentRunFinished(
                AgentOutcome.Succeeded,
                "all suites done",
                TimeSpan.FromSeconds(600),
                2,
                0.75m,
                "session",
                new AgentUsage(300, 30, null, null, null, null)),
        ]));

        var watched = await watch.WatchAsync(
            agent, "run", 1, "Check", ".", "check it", null, null, null, null, CancellationToken.None);

        watched.Message.ShouldBe("all suites done");
        watched.Duration.ShouldBe(TimeSpan.FromSeconds(600));
        watched.Turns.ShouldBe(2);
        watched.SizeInDollars.ShouldBe(0.75m);
        watched.Usage.ShouldNotBeNull().InputTokens.ShouldBe(300);
    }
}
