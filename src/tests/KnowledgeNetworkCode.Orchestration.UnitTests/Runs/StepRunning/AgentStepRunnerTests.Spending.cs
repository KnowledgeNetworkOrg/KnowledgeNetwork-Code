using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Runs.StepRunning;

/// <summary>What a step's own commit says about what the attempt spent.</summary>
public sealed partial class AgentStepRunnerTests
{
    private static readonly string[] SpendingKeys =
    [
        "Cost-Usd",
        "Duration",
        "Turns",
        "Input-Tokens",
        "Output-Tokens",
        "Cache-Read-Tokens",
        "Cache-Write-Tokens",
        "Reasoning-Tokens",
    ];

    [Theory]
    [InlineData(AgentOutcome.Succeeded)]
    [InlineData(AgentOutcome.Failed)]
    [InlineData(AgentOutcome.OutOfAllowance)]
    public async Task RunAsync_AgentEndsAnyWay_CommitCarriesCostAndDuration(AgentOutcome outcome)
    {
        using var folder = new TempFolder("kn-run-");
        var commits = new InMemoryStepCommits();
        commits.Start(folder.Path);

        var run = RunBuilder.Usual()
            .InDirectory(folder.Path)
            .OnBranch(RunBranch)
            .Build();

        var agent = new ScriptedAgent(_ => Task.FromResult<IReadOnlyList<AgentEvent>>(
            [new AgentRunFinished(
                outcome,
                "Done.",
                TimeSpan.FromSeconds(412.3),
                7,
                0.4213m,
                "session",
                new AgentUsage(11, 12, 13, 14, 15, TimeSpan.FromSeconds(1)))]));

        await new AgentStepRunnerBuilder(new TestAgentRegistry(agent), commits)
            .Build()
            .RunAsync(run, 1, Brief);

        var trailers = commits.Written[^1].Request.Trailers;

        trailers.Single(pair => pair.Key == "Cost-Usd").Value.ShouldBe("0.4213");
        trailers.Single(pair => pair.Key == "Duration").Value.ShouldBe("412.3");
        trailers.Single(pair => pair.Key == "Turns").Value.ShouldBe("7");
        trailers.Single(pair => pair.Key == "Input-Tokens").Value.ShouldBe("11");
        trailers.Single(pair => pair.Key == "Output-Tokens").Value.ShouldBe("12");
        trailers.Single(pair => pair.Key == "Cache-Read-Tokens").Value.ShouldBe("13");
        trailers.Single(pair => pair.Key == "Cache-Write-Tokens").Value.ShouldBe("14");
        trailers.Single(pair => pair.Key == "Reasoning-Tokens").Value.ShouldBe("15");

        var keys = trailers.Select(pair => pair.Key).ToList();
        var outcomeAt = keys.IndexOf("Outcome");

        foreach (var key in SpendingKeys)
        {
            keys.IndexOf(key).ShouldBeLessThan(outcomeAt);
        }
    }

    [Fact]
    public async Task RunAsync_AgentTimedOut_CommitHasDurationButNoTurnsOrCost()
    {
        using var folder = new TempFolder("kn-run-");
        var commits = new InMemoryStepCommits();
        commits.Start(folder.Path);

        var run = RunBuilder.Usual()
            .InDirectory(folder.Path)
            .OnBranch(RunBranch)
            .Build();

        var agent = new ScriptedAgent(_ => Task.FromResult<IReadOnlyList<AgentEvent>>(
            [new AgentRunFinished(AgentOutcome.TimedOut, "Timed out.", TimeSpan.FromSeconds(9), 0, null, null)]));

        await new AgentStepRunnerBuilder(new TestAgentRegistry(agent), commits)
            .Build()
            .RunAsync(run, 1, Brief);

        var trailers = commits.Written[^1].Request.Trailers;

        trailers.Single(pair => pair.Key == "Duration").Value.ShouldBe("9.0");

        foreach (var key in SpendingKeys.Where(key => key != "Duration"))
        {
            trailers.Any(pair => pair.Key == key).ShouldBeFalse();
        }
    }

    [Fact]
    public async Task RunAsync_AgentCannotStart_CommitCarriesNoSpendingTrailers()
    {
        using var folder = new TempFolder("kn-run-");
        var commits = new InMemoryStepCommits();
        commits.Start(folder.Path);

        var run = RunBuilder.Usual()
            .InDirectory(folder.Path)
            .OnBranch(RunBranch)
            .Build();

        await new AgentStepRunnerBuilder(
                new TestAgentRegistry(ScriptedAgent.ThatCannotStart("not installed")),
                commits)
            .Build()
            .RunAsync(run, 1, Brief);

        var trailers = commits.Written[^1].Request.Trailers;

        foreach (var key in SpendingKeys)
        {
            trailers.Any(pair => pair.Key == key).ShouldBeFalse();
        }
    }

    [Fact]
    public async Task RecordCancelAsync_Always_CommitCarriesNoSpendingTrailers()
    {
        using var folder = new TempFolder("kn-run-");
        var commits = new InMemoryStepCommits();
        commits.Start(folder.Path);

        var run = RunBuilder.Usual()
            .InDirectory(folder.Path)
            .OnBranch(RunBranch)
            .Build();

        var runner = new AgentStepRunnerBuilder(
                new TestAgentRegistry(ScriptedAgent.Saying("")),
                commits)
            .Build();

        var commit = await runner.RecordCancelAsync(run, 2);

        var written = commits.Written[^1];

        written.Commit.ShouldBe(commit);
        written.Request.Trailers.Single(pair => pair.Key == "Outcome").Value.ShouldBe("cancelled");

        foreach (var key in SpendingKeys)
        {
            written.Request.Trailers.Any(pair => pair.Key == key).ShouldBeFalse();
        }
    }
}
