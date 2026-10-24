using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.Processes;
using KnowledgeNetwork.Orchestration.Runs.BranchRecord;
using KnowledgeNetwork.Orchestration.Runs.LiveUpdates;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.Runs.StepRunning;
using KnowledgeNetwork.Orchestration.Workspaces;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.IntegrationTests.Runs.StepRunning;

public sealed class AgentStepRunnerRunAsyncSessionTests : AgentStepRunnerTestsBase
{
    [NeedsGitFact]
    public async Task RunAsync_OutOfAllowance_ReportsAllowanceNotFailure()
    {
        // A run that stopped because the window was full failed for a reason having nothing to do
        // with its card. Saying otherwise sends someone hunting a bug that is not there.
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying("Claude usage limit reached.", AgentOutcome.OutOfAllowance);
        var result = await Run(repository, agent, RunStepKind.Edit);

        result.Succeeded.ShouldBeFalse();
        result.Detail.ShouldStartWith("Interrupted because the account's allowance ran out.", Case.Sensitive);
        result.Detail.ShouldContain("allowance", Case.Sensitive);
        result.Detail.ShouldNotContain("failed", Case.Insensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_OutOfAllowance_CommitsItAsInterrupted()
    {
        // The commit says interrupted, not failed: the branch, the record and the board all agree
        // that nothing is wrong with the work (#197).
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying("Claude usage limit reached.", AgentOutcome.OutOfAllowance);
        await Run(repository, agent, RunStepKind.Edit);

        var subject = (await repository.MessageOfHeadAsync()).Split('\n')[0];

        subject.ShouldStartWith("Interrupted edit #31", Case.Sensitive);
        (await repository.TrailersOfHeadAsync())["Outcome"].ShouldBe("interrupted");
    }

    [NeedsGitFact]
    public async Task RunAsync_OutOfAllowance_RecordsTheStepAsInterrupted()
    {
        // The run record sealed on the branch shows the step interrupted, so a retry and a person
        // reading the branch see the same ending the board does.
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying("Claude usage limit reached.", AgentOutcome.OutOfAllowance);
        await Run(repository, agent, RunStepKind.Edit);

        var page = await repository.Git.RunAsync(
            repository.Path, ["show", "HEAD:.kncode/runs/a3f21b9c.md"]);

        page.StandardOutput.ShouldContain("### 3. edit — agent — interrupted", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_SwitchOff_RecordsNoCost()
    {
        // Off unless a Development start turns it on (#202).
        using var repository = await TempRepository.NewAsync();

        var costs = new PretendStepCosts();
        var runner = new AgentStepRunnerBuilder(
                new TestAgentRegistry(ScriptedAgent.Saying("1. Read the card.\nAssumptions: none")),
                repository.Commits)
            .WithCosts(costs)
            .WithDiagnostics(Options.Create(new DiagnosticsOptions { RecordRunActivity = false }))
            .Build();

        (await runner.RunAsync(RunBuilder.Usual().InDirectory(repository.Path).OnBranch(RunBranch).Build(), 1, Brief)).Succeeded.ShouldBeTrue();
        costs.Recorded.ShouldBeEmpty();
    }

    [NeedsGitFact]
    public async Task RunAsync_SwitchOn_RecordsOneCostWithTheAgentsNumbers()
    {
        // Each field is checked against a value that is not its default, so none passes by being left alone.
        using var repository = await TempRepository.NewAsync();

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
            .WithStep(1, step => step with { Id = 9, Origin = RunStepOrigin.ReviewLoop, Round = 2, Attempt = 2, });

        var before = DateTimeOffset.UtcNow;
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
        cost.Kind.ShouldBe(RunStepKind.Plan);
        cost.Name.ShouldBe("Plan");
        cost.Origin.ShouldBe(RunStepOrigin.ReviewLoop);
        cost.Round.ShouldBe(2);
        cost.Agent.ShouldBe("claude");
        cost.Program.ShouldBe("claude-code test");
        cost.Model.ShouldBe("model-x");
        cost.Effort.ShouldBe("high");
        cost.Outcome.ShouldBe(AgentOutcome.Succeeded);
        cost.Turns.ShouldBe(3);
        cost.SizeInDollars.ShouldBe(0.1m);
        cost.Usage.ShouldBe(usage);
        cost.Duration.ShouldBe(TimeSpan.FromSeconds(2));
        cost.FinishedAt.ShouldBeInRange(before, DateTimeOffset.UtcNow);
    }

    [NeedsGitFact]
    public async Task RunAsync_WithAClock_StampsTheStepAndItsCostFromIt()
    {
        // Both times a step writes down come from the one clock the runner was handed: the record
        // sealed by the commit, and the cost row.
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

        page.StandardOutput.ShouldContain("03:04–03:04 UTC (0.0s)", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_AgentFailed_StillRecordsItsCost()
    {
        // A failed step still spent (#197).
        using var repository = await TempRepository.NewAsync();

        var costs = new PretendStepCosts();
        var agent = ScriptedAgent.Saying("FAIL\nReaderTests fails.", AgentOutcome.Failed);
        await new AgentStepRunnerBuilder(new TestAgentRegistry(agent), repository.Commits)
            .WithCosts(costs)
            .WithDiagnostics(Options.Create(new DiagnosticsOptions { RecordRunActivity = true }))
            .Build()
            .RunAsync(RunBuilder.Usual().InDirectory(repository.Path).OnBranch(RunBranch).Build(), 1, Brief);

        costs.Recorded.ShouldHaveSingleItem().Outcome.ShouldBe(AgentOutcome.Failed);
    }

    [NeedsGitFact]
    public async Task RunAsync_AgentCouldNotStart_RecordsNoCost()
    {
        // No agent ran, and a row of zeroes would read as a step that spent nothing.
        using var repository = await TempRepository.NewAsync();

        var costs = new PretendStepCosts();
        var result = await new AgentStepRunnerBuilder(
                new TestAgentRegistry(ScriptedAgent.ThatCannotStart("not installed")),
                repository.Commits)
            .WithCosts(costs)
            .WithDiagnostics(Options.Create(new DiagnosticsOptions { RecordRunActivity = true }))
            .Build()
            .RunAsync(RunBuilder.Usual().InDirectory(repository.Path).OnBranch(RunBranch).Build(), 1, Brief);

        result.Outcome.ShouldBe(AgentOutcome.CouldNotRun);
        costs.Recorded.ShouldBeEmpty();
    }

    [NeedsGitFact]
    public async Task RunAsync_CostCannotBeWritten_LogsOneWarningAndKeepsTheOutcome()
    {
        // Bookkeeping never harms a step.
        using var repository = await TempRepository.NewAsync();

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

        // The sentence carries the commit, which two runs never share.
        refused.Detail.Replace(refused.Commit![..7], "C").ShouldBe(plain.Detail.Replace(plain.Commit![..7], "C"));

        factory.Entries.Where(entry => entry.Level == LogLevel.Warning).ShouldHaveSingleItem();
    }

    [NeedsGitFact]
    public async Task RunAsync_AgentAnnouncesSession_ReturnsSessionId()
    {
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying("1. Read the card.\nAssumptions: none");
        var result = await Run(repository, agent, RunStepKind.Plan);

        result.SessionId.ShouldBe("session");
    }

    [NeedsGitFact]
    public async Task RunAsync_AgentCannotStart_StillRecordsProgram()
    {
        // A step that failed to start is exactly the one someone wants to explain, so what it was
        // launched as is kept even though the agent never said which model it had.
        using var repository = await TempRepository.NewAsync();

        var result = await Run(repository, ScriptedAgent.ThatCannotStart("not installed"), RunStepKind.Plan);

        (result.RanWith?.Program).ShouldBe("claude-code test");
        (result.RanWith?.Model).ShouldBeNull();
    }

    [NeedsGitFact]
    public async Task RunAsync_HasSessionId_WritesSessionTrailer()
    {
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying("1. Read the card.\nAssumptions: none");
        await Run(repository, agent, RunStepKind.Plan);

        var trailers = await repository.TrailersOfHeadAsync();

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
    public async Task RunAsync_FirstAttempt_WritesAttemptOneAndCauseCard()
    {
        // A run started from the board leaves its first attempt and the cause that made it: the card.
        using var repository = await TempRepository.NewAsync();

        await Run(repository, ScriptedAgent.Saying("1. Read the card.\nAssumptions: none"), RunStepKind.Plan);

        var trailers = await repository.TrailersOfHeadAsync();

        trailers["Attempt"].ShouldBe("1");
        trailers["Cause"].ShouldBe("card");
    }

    [NeedsGitFact]
    public async Task RunAsync_SecondAttempt_WritesAttemptTwoAndCausePerson()
    {
        // A retried step's commit says which attempt it is and that a person caused it (ADR-003 §4).
        using var repository = await TempRepository.NewAsync();

        var run = RunBuilder.Usual()
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .Build()
            .WithStep(1, step => step with { Attempt = 2 });

        var runner = new AgentStepRunnerBuilder(
                new TestAgentRegistry(ScriptedAgent.Saying("1. Read the card.\nAssumptions: none")),
                repository.Commits)
            .Build();

        await runner.RunAsync(run, 1, Brief);

        var trailers = await repository.TrailersOfHeadAsync();

        trailers["Attempt"].ShouldBe("2");
        trailers["Cause"].ShouldBe("person");
    }

    [NeedsGitFact]
    public async Task RunAsync_NoWorkingCopy_CouldNotRun()
    {
        // Stops rather than guessing a folder, which could have an agent working somewhere nobody
        // chose.
        var runner = new AgentStepRunnerBuilder(
            new TestAgentRegistry(ScriptedAgent.Saying("anything")),
            new StepCommits(
                new KnowledgeNetwork.Orchestration.Git.GitRunner(
                    new KnowledgeNetwork.Orchestration.Processes.ProcessRunner(),
                    NullLogger<KnowledgeNetwork.Orchestration.Git.GitRunner>.Instance),
                Options.Create(new WorkspaceOptions()),
                NullLogger<StepCommits>.Instance))
            .Build();

        var result = await runner.RunAsync(RunBuilder.Usual().InDirectory(null).OnBranch(RunBranch).Build(), 1, Brief);

        result.Succeeded.ShouldBeFalse();
        result.Outcome.ShouldBe(AgentOutcome.CouldNotRun);
    }

    [NeedsGitFact]
    public async Task RunAsync_AgentEvents_PublishedToHub()
    {
        // Agent events must reach the hub a browser tab watches, not only this step's own
        // success/failure check.
        using var repository = await TempRepository.NewAsync();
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

    [NeedsGitFact]
    public async Task RunAsync_AgentCannotStart_PublishesTrouble()
    {
        // Without this, a step whose agent never launched opens onto an empty pane: the run board
        // says the step failed, and the one place that could say why shows nothing at all.
        using var repository = await TempRepository.NewAsync();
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
