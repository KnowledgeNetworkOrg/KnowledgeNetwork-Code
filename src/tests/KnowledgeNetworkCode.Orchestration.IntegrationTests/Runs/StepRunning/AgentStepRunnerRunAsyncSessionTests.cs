using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;
using KnowledgeNetworkCode.Orchestration.Runs.LiveUpdates;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Runs.StepRunning;
using KnowledgeNetworkCode.Orchestration.Workspaces;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Runs.StepRunning;

public sealed class AgentStepRunnerRunAsyncSessionTests : AgentStepRunnerTestsBase
{
    [NeedsGitFact]
    public async Task RunAsync_OutOfAllowance_CommitsAndRecordsItAsInterrupted()
    {
        // The commit, the record and the board all agree that nothing is wrong with the work: the
        // window was full (#197).
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying("Claude usage limit reached.", AgentOutcome.OutOfAllowance);
        await Run(repository, agent, RunStepKind.Edit);

        var subject = (await repository.MessageOfHeadAsync()).Split('\n')[0];

        subject.ShouldStartWith("Interrupted edit #31", Case.Sensitive);
        (await repository.TrailersOfHeadAsync())["Outcome"].ShouldBe("interrupted");

        var page = await repository.Git.RunAsync(
            repository.Path, ["show", "HEAD:.kncode/runs/a3f21b9c.md"]);

        page.StandardOutput.ShouldContain("### 3. edit \u2014 agent \u2014 interrupted", Case.Sensitive);
    }

    [Theory]
    [InlineData(false, AgentOutcome.Succeeded)]
    [InlineData(true, AgentOutcome.Failed)]
    [InlineData(true, AgentOutcome.CouldNotRun)]
    public async Task RunAsync_TheCostGate_RecordsOnlyAStartedAgentWhenTheSwitchIsOn(
        bool recordRunActivity,
        AgentOutcome outcome)
    {
        // Off unless a Development start turns it on (#202); a failed step still spent (#197); and
        // no agent ran, so a row of zeroes would read as a step that spent nothing.
        using var repository = new SeededRepository();

        var canStart = outcome != AgentOutcome.CouldNotRun;
        var recorded = recordRunActivity && canStart;

        var costs = new PretendStepCosts();
        IAgentHarness agent = canStart
            ? ScriptedAgent.Saying("1. Read the card.\nAssumptions: none", outcome)
            : ScriptedAgent.ThatCannotStart("not installed");

        var result = await new AgentStepRunnerBuilder(new TestAgentRegistry(agent), repository.Commits)
            .WithCosts(costs)
            .WithDiagnostics(Options.Create(new DiagnosticsOptions { RecordRunActivity = recordRunActivity }))
            .Build()
            .RunAsync(RunBuilder.Usual().InDirectory(repository.Path).OnBranch(RunBranch).Build(), 1, Brief);

        result.Outcome.ShouldBe(outcome);

        if (recorded)
        {
            costs.Recorded.ShouldHaveSingleItem().Outcome.ShouldBe(outcome);
        }
        else
        {
            costs.Recorded.ShouldBeEmpty();
        }
    }

    [Fact]
    public async Task RunAsync_SwitchOn_RecordsTheStepsCost()
    {
        using var repository = new SeededRepository();

        var usage = new AgentUsage(11, 12, 13, 14, 15, TimeSpan.FromMilliseconds(1600));
        var agent = new ScriptedAgent(_ => Task.FromResult<IReadOnlyList<AgentEvent>>(
        [
            new AgentRunStarted("model-x", "s", 0),
            new AgentRunFinished(AgentOutcome.Succeeded, "1. Read the card.\nAssumptions: none",
                TimeSpan.FromSeconds(2), 3, 0.1m, "s", usage),
        ]))
        {
            Effort = "high",
        };

        var run = RunBuilder.Usual()
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .Build()
            .WithStep(1, step => step with { Id = 9, Origin = RunStepOrigin.ReviewLoop, Round = 2, Attempt = 2 });

        var costs = new PretendStepCosts();
        var result = await new AgentStepRunnerBuilder(new TestAgentRegistry(agent), repository.Commits)
            .WithCosts(costs)
            .WithDiagnostics(Options.Create(new DiagnosticsOptions { RecordRunActivity = true }))
            .Build()
            .RunAsync(run, 1, Brief);

        result.Succeeded.ShouldBeTrue();

        var cost = costs.Recorded.ShouldHaveSingleItem();

        cost.RunId.ShouldBe("a3f21b9c");
        cost.PositionWhenWritten.ShouldBe(1);
        cost.StepId.ShouldBe(9);
        cost.Attempt.ShouldBe(2);
        cost.Origin.ShouldBe(RunStepOrigin.ReviewLoop);
        cost.Round.ShouldBe(2);
        cost.Agent.ShouldBe("claude");
        cost.Program.ShouldBe("claude-code test");
        cost.Model.ShouldBe("model-x");
        cost.Effort.ShouldBe("high");
        cost.Outcome.ShouldBe(AgentOutcome.Succeeded);
        cost.Duration.ShouldBe(TimeSpan.FromSeconds(2));
        cost.Turns.ShouldBe(3);
        cost.SizeInDollars.ShouldBe(0.1m);
        cost.Usage.ShouldBe(usage);
    }

    [NeedsGitFact]
    public async Task RunAsync_WithAClock_StampsTheStepAndItsCostFromIt()
    {
        // Both times a step writes down come from the one clock the runner was handed: the record
        // sealed by the commit, and the cost row. The cost row's own copying is a unit row; this is
        // the runner handing it that clock.
        using var repository = await TempRepository.NewAsync();

        var time = new FakeTimeProvider(new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero));
        var costs = new PretendStepCosts();

        var run = RunBuilder.Usual()
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .Build()
            .WithStep(1, step => step with { State = RunStepState.Running, StartedAt = time.GetUtcNow() });

        await new AgentStepRunnerBuilder(
                new TestAgentRegistry(ScriptedAgent.Saying("1. Read the card.\nAssumptions: none")),
                repository.Commits)
            .WithCosts(costs)
            .WithDiagnostics(Options.Create(new DiagnosticsOptions { RecordRunActivity = true }))
            .WithTime(time)
            .Build()
            .RunAsync(run, 1, Brief);

        costs.Recorded.ShouldHaveSingleItem().FinishedAt.ShouldBe(time.GetUtcNow());

        var page = await repository.Git.RunAsync(
            repository.Path, ["show", "HEAD:.kncode/runs/a3f21b9c.md"]);

        page.StandardOutput.ShouldContain("03:04\u201303:04 UTC (0.0s)", Case.Sensitive);
    }

    [Fact]
    public async Task RunAsync_CostCannotBeWritten_LogsOneWarningAndKeepsTheOutcome()
    {
        // Bookkeeping never harms a step. Logging once is the cost row's unit row; this is the
        // runner handing it a logger that reaches its own.
        using var repository = new SeededRepository();

        var agent = ScriptedAgent.Saying("1. Read the card.\nAssumptions: none");
        var run = RunBuilder.Usual().InDirectory(repository.Path).OnBranch(RunBranch).Build();

        var factory = new RecordingLoggerFactory();
        var refused = await new AgentStepRunnerBuilder(new TestAgentRegistry(agent), repository.Commits)
            .WithLogger(factory.CreateLogger<AgentStepRunner>())
            .WithLoggerFactory(factory)
            .WithCosts(new PretendStepCosts { Throws = true })
            .WithDiagnostics(Options.Create(new DiagnosticsOptions { RecordRunActivity = true }))
            .Build()
            .RunAsync(run, 1, Brief);

        var plain = await Run(repository, agent, RunStepKind.Plan);

        refused.Succeeded.ShouldBe(plain.Succeeded);
        refused.Outcome.ShouldBe(plain.Outcome);

        // The store numbers its commits, so both runs' short ids read `0000000`; the replacement
        // still leaves the rest of the sentence to compare.
        refused.Detail.Replace(refused.Commit![..7], "C").ShouldBe(plain.Detail.Replace(plain.Commit![..7], "C"));

        factory.Entries.Where(entry => entry.Level == LogLevel.Warning).ShouldHaveSingleItem();
    }

    [Fact]
    public async Task RunAsync_AgentCannotStart_StillRecordsProgram()
    {
        // A step that failed to start is exactly the one someone wants to explain, so what it was
        // launched as is kept even though the agent never said which model it had.
        using var repository = new SeededRepository();

        var result = await Run(repository, ScriptedAgent.ThatCannotStart("not installed"), RunStepKind.Plan);

        (result.RanWith?.Program).ShouldBe("claude-code test");
        (result.RanWith?.Model).ShouldBeNull();
    }

    [NeedsGitFactTheory]
    [InlineData(1, "card")]
    [InlineData(2, "person")]
    public async Task RunAsync_EachAttempt_WritesTheAttemptAndItsCauseInItsCommit(int attempt, string cause)
    {
        // A run started from the board leaves its first attempt and the cause that made it, the
        // card; a retry leaves the attempt the runner was handed and that a person caused it
        // (ADR-003 §4). Either way the agent's session rides with them.
        using var repository = await TempRepository.NewAsync();

        var run = RunBuilder.Usual()
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .Build()
            .WithStep(1, step => step with { Attempt = attempt });

        var result = await new AgentStepRunnerBuilder(
                new TestAgentRegistry(ScriptedAgent.Saying("1. Read the card.\nAssumptions: none")),
                repository.Commits)
            .Build()
            .RunAsync(run, 1, Brief);

        result.Succeeded.ShouldBeTrue(result.Detail);

        var trailers = await repository.TrailersOfHeadAsync();

        trailers["Attempt"].ShouldBe(attempt.ToString(System.Globalization.CultureInfo.InvariantCulture));
        trailers["Cause"].ShouldBe(cause);
        trailers["Session"].ShouldBe("session");
    }

    [NeedsGitFact]
    public async Task RunAsync_NoSessionId_OmitsSessionTrailer()
    {
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying("1. Read the card.\nAssumptions: none", sessionId: null);
        await Run(repository, agent, RunStepKind.Plan);

        var trailers = await repository.TrailersOfHeadAsync();

        trailers.ContainsKey("Session").ShouldBeFalse();
    }

    [NeedsGitFact]
    public async Task RunAsync_NoWorkingCopy_CouldNotRun()
    {
        // Stops rather than guessing a folder, which could have an agent working somewhere nobody
        // chose.
        var runner = new AgentStepRunnerBuilder(
            new TestAgentRegistry(ScriptedAgent.Saying("anything")),
            new StepCommits(
                RealGitRunnerBuilder.Build(),
                Options.Create(new WorkspaceOptions()),
                NullLogger<StepCommits>.Instance))
            .Build();

        var result = await runner.RunAsync(RunBuilder.Usual().InDirectory(null).OnBranch(RunBranch).Build(), 1, Brief);

        result.Succeeded.ShouldBeFalse();
        result.Outcome.ShouldBe(AgentOutcome.CouldNotRun);
    }

    [Fact]
    public async Task RunAsync_AgentEvents_PublishedToHub()
    {
        // Agent events must reach the hub a browser tab watches, not only this step's own
        // success/failure check.
        using var repository = new SeededRepository();
        var hub = new RunEventHub();
        var runId = RunBuilder.Usual().InDirectory(repository.Path).OnBranch(RunBranch).Build().Id;

        var agent = ScriptedAgent.Saying("1. Read the card.\n2. Change the reader.");
        var runner = new AgentStepRunnerBuilder(new TestAgentRegistry(agent), repository.Commits)
            .WithEvents(hub)
            .Build();

        await runner.RunAsync(RunBuilder.Usual().InDirectory(repository.Path).OnBranch(RunBranch).Build(), 1, Brief);

        hub.Close(runId);

        var published = new List<RunPublishedEvent>();

        await foreach (var next in hub.WatchAsync(runId))
        {
            published.Add(next);
        }

        var finished = published.Where(e => e.Event is AgentRunFinished).ShouldHaveSingleItem();
        finished.Step.ShouldBe("Plan");
        finished.Position.ShouldBe(1);
    }

    [Fact]
    public async Task RunAsync_AgentCannotStart_PublishesTrouble()
    {
        // Without this, a step whose agent never launched opens onto an empty pane: the run board
        // says the step failed, and the one place that could say why shows nothing at all.
        using var repository = new SeededRepository();
        var hub = new RunEventHub();
        var runId = RunBuilder.Usual().InDirectory(repository.Path).OnBranch(RunBranch).Build().Id;

        var runner = new AgentStepRunnerBuilder(
                new TestAgentRegistry(ScriptedAgent.ThatCannotStart("claude was not found on PATH.")),
                repository.Commits)
            .WithEvents(hub)
            .Build();

        var result = await runner.RunAsync(
            RunBuilder.Usual().InDirectory(repository.Path).OnBranch(RunBranch).Build(),
            2,
            Brief);

        result.Outcome.ShouldBe(AgentOutcome.CouldNotRun);

        hub.Close(runId);

        var published = new List<RunPublishedEvent>();

        await foreach (var next in hub.WatchAsync(runId))
        {
            published.Add(next);
        }

        var trouble = published.Where(e => e.Event is AgentTrouble).ShouldHaveSingleItem();

        trouble.Step.ShouldBe("Edit");
        trouble.Position.ShouldBe(2);
        (trouble.Event.ShouldBeOfType<AgentTrouble>().Reason).ShouldContain("PATH", Case.Sensitive);
    }
}
