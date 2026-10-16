using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.Processes;
using KnowledgeNetwork.Orchestration.Runs;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace KnowledgeNetwork.Orchestration.Tests.Runs;

public sealed partial class AgentStepRunnerTests
{
    [NeedsGitFact]
    public async Task RunAsync_OutOfAllowance_ReportsAllowanceNotFailure()
    {
        // A run that stopped because the window was full failed for a reason having nothing to do
        // with its card. Saying otherwise sends someone hunting a bug that is not there.
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying("Claude usage limit reached.", AgentOutcome.OutOfAllowance);
        var result = await Run(repository, agent, RunStepKind.Edit);

        Assert.False(result.Succeeded);
        Assert.StartsWith("Interrupted because the account's allowance ran out.", result.Detail);
        Assert.Contains("allowance", result.Detail);
        Assert.DoesNotContain("failed", result.Detail, StringComparison.OrdinalIgnoreCase);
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

        Assert.StartsWith("Interrupted edit #31", subject);
        Assert.Equal("interrupted", (await repository.TrailersOfHeadAsync())["Outcome"]);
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

        Assert.Contains("### 3. edit — agent — interrupted", page.StandardOutput);
    }

    [NeedsGitFact]
    public async Task RunAsync_SwitchOff_RecordsNoCost()
    {
        // Off unless a Development start turns it on (#202).
        using var repository = await TempRepository.NewAsync();

        var costs = new PretendStepCosts();
        var runner = CostRunner(repository, ScriptedAgent.Saying("1. Read the card.\nAssumptions: none"), costs, on: false);

        Assert.True((await runner.RunAsync(NewRun(repository.Path), 1, Brief)).Succeeded);
        Assert.Empty(costs.Recorded);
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

        var run = NewRun(repository.Path).WithStep(1, step => step with
        {
            Id = 9,
            Origin = RunStepOrigin.ReviewLoop,
            Round = 2,
            Attempt = 2,
        });

        var before = DateTimeOffset.UtcNow;
        var costs = new PretendStepCosts();
        var result = await CostRunner(repository, agent, costs, on: true).RunAsync(run, 1, Brief);

        Assert.True(result.Succeeded);

        var cost = Assert.Single(costs.Recorded);

        Assert.Equal("a3f21b9c", cost.RunId);
        Assert.Equal(1, cost.PositionWhenWritten);
        Assert.Equal(9, cost.StepId);
        Assert.Equal(2, cost.Attempt);
        Assert.Equal(RunStepKind.Plan, cost.Kind);
        Assert.Equal("Plan", cost.Name);
        Assert.Equal(RunStepOrigin.ReviewLoop, cost.Origin);
        Assert.Equal(2, cost.Round);
        Assert.Equal("claude", cost.Agent);
        Assert.Equal("claude-code test", cost.Program);
        Assert.Equal("model-x", cost.Model);
        Assert.Equal("high", cost.Effort);
        Assert.Equal(AgentOutcome.Succeeded, cost.Outcome);
        Assert.Equal(3, cost.Turns);
        Assert.Equal(0.1m, cost.SizeInDollars);
        Assert.Equal(usage, cost.Usage);
        Assert.Equal(TimeSpan.FromSeconds(2), cost.Duration);
        Assert.InRange(cost.FinishedAt, before, DateTimeOffset.UtcNow);
    }

    [NeedsGitFact]
    public async Task RunAsync_AgentFailed_StillRecordsItsCost()
    {
        // A failed step still spent (#197).
        using var repository = await TempRepository.NewAsync();

        var costs = new PretendStepCosts();
        var agent = ScriptedAgent.Saying("FAIL\nReaderTests fails.", AgentOutcome.Failed);
        await CostRunner(repository, agent, costs, on: true).RunAsync(NewRun(repository.Path), 1, Brief);

        Assert.Equal(AgentOutcome.Failed, Assert.Single(costs.Recorded).Outcome);
    }

    [NeedsGitFact]
    public async Task RunAsync_AgentCouldNotStart_RecordsNoCost()
    {
        // No agent ran, and a row of zeroes would read as a step that spent nothing.
        using var repository = await TempRepository.NewAsync();

        var costs = new PretendStepCosts();
        var result = await CostRunner(
            repository, ScriptedAgent.ThatCannotStart("not installed"), costs, on: true)
            .RunAsync(NewRun(repository.Path), 1, Brief);

        Assert.Equal(AgentOutcome.CouldNotRun, result.Outcome);
        Assert.Empty(costs.Recorded);
    }

    [NeedsGitFact]
    public async Task RunAsync_CostCannotBeWritten_LogsOneWarningAndKeepsTheOutcome()
    {
        // Bookkeeping never harms a step.
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying("1. Read the card.\nAssumptions: none");
        var run = NewRun(repository.Path);

        var log = new RecordingLogger<AgentStepRunner>();
        var refused = await CostRunner(repository, agent, new PretendStepCosts { Throws = true }, on: true, log)
            .RunAsync(run, 1, Brief);

        var plain = await Run(repository, agent, RunStepKind.Plan);

        Assert.Equal(plain.Succeeded, refused.Succeeded);
        Assert.Equal(plain.Outcome, refused.Outcome);

        // The sentence carries the commit, which two runs never share.
        Assert.Equal(
            plain.Detail.Replace(plain.Commit![..7], "C"),
            refused.Detail.Replace(refused.Commit![..7], "C"));

        Assert.Single(log.Entries, entry => entry.Level == LogLevel.Warning);
    }

    private static AgentStepRunner CostRunner(
        TempRepository repository,
        IAgentHarness agent,
        IStepCosts costs,
        bool on,
        RecordingLogger<AgentStepRunner>? log = null) =>
        new(
            new TestAgentRegistry(agent),
            repository.Commits,
            Record,
            new RunEventHub(),
            log as ILogger<AgentStepRunner> ?? NullLogger<AgentStepRunner>.Instance,
            costs,
            Options.Create(new DiagnosticsOptions { RecordRunActivity = on }));

    [NeedsGitFact]
    public async Task RunAsync_AgentAnnouncesSession_ReturnsSessionId()
    {
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying("1. Read the card.\nAssumptions: none");
        var result = await Run(repository, agent, RunStepKind.Plan);

        Assert.Equal("session", result.SessionId);
    }

    [NeedsGitFact]
    public async Task RunAsync_AgentCannotStart_StillRecordsProgram()
    {
        // A step that failed to start is exactly the one someone wants to explain, so what it was
        // launched as is kept even though the agent never said which model it had.
        using var repository = await TempRepository.NewAsync();

        var result = await Run(repository, ScriptedAgent.ThatCannotStart("not installed"), RunStepKind.Plan);

        Assert.Equal("claude-code test", result.RanWith?.Program);
        Assert.Null(result.RanWith?.Model);
    }

    [NeedsGitFact]
    public async Task RunAsync_HasSessionId_WritesSessionTrailer()
    {
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying("1. Read the card.\nAssumptions: none");
        await Run(repository, agent, RunStepKind.Plan);

        var trailers = await repository.TrailersOfHeadAsync();

        Assert.Equal("session", trailers["Session"]);
    }

    [NeedsGitFact]
    public async Task RunAsync_NoSessionId_OmitsSessionTrailer()
    {
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying("1. Read the card.\nAssumptions: none", sessionId: null);
        await Run(repository, agent, RunStepKind.Plan);

        var trailers = await repository.TrailersOfHeadAsync();

        Assert.False(trailers.ContainsKey("Session"));
    }

    [NeedsGitFact]
    public async Task RunAsync_FirstAttempt_WritesAttemptOneAndCauseCard()
    {
        // A run started from the board leaves its first attempt and the cause that made it: the card.
        using var repository = await TempRepository.NewAsync();

        await Run(repository, ScriptedAgent.Saying("1. Read the card.\nAssumptions: none"), RunStepKind.Plan);

        var trailers = await repository.TrailersOfHeadAsync();

        Assert.Equal("1", trailers["Attempt"]);
        Assert.Equal("card", trailers["Cause"]);
    }

    [NeedsGitFact]
    public async Task RunAsync_SecondAttempt_WritesAttemptTwoAndCausePerson()
    {
        // A retried step's commit says which attempt it is and that a person caused it (ADR-003 §4).
        using var repository = await TempRepository.NewAsync();

        var run = NewRun(repository.Path).WithStep(1, step => step with { Attempt = 2 });

        var runner = new AgentStepRunner(
            new TestAgentRegistry(ScriptedAgent.Saying("1. Read the card.\nAssumptions: none")),
            repository.Commits,
            Record,
            new RunEventHub(),
            NullLogger<AgentStepRunner>.Instance);

        await runner.RunAsync(run, 1, Brief);

        var trailers = await repository.TrailersOfHeadAsync();

        Assert.Equal("2", trailers["Attempt"]);
        Assert.Equal("person", trailers["Cause"]);
    }

    [NeedsGitFact]
    public async Task RunAsync_NoWorkingCopy_CouldNotRun()
    {
        // Stops rather than guessing a folder, which could have an agent working somewhere nobody
        // chose.
        var runner = new AgentStepRunner(
            new TestAgentRegistry(ScriptedAgent.Saying("anything")),
            new StepCommits(
                new KnowledgeNetwork.Orchestration.Git.GitRunner(
                    new KnowledgeNetwork.Orchestration.Processes.ProcessRunner(),
                    NullLogger<KnowledgeNetwork.Orchestration.Git.GitRunner>.Instance),
                NullLogger<StepCommits>.Instance),
            Record,
            new RunEventHub(),
            NullLogger<AgentStepRunner>.Instance);

        var result = await runner.RunAsync(NewRun(directory: null), 1, Brief);

        Assert.False(result.Succeeded);
        Assert.Equal(AgentOutcome.CouldNotRun, result.Outcome);
    }

    [NeedsGitFact]
    public async Task RunAsync_AgentEvents_PublishedToHub()
    {
        // Agent events must reach the hub a browser tab watches, not only this step's own
        // success/failure check.
        using var repository = await TempRepository.NewAsync();
        var hub = new RunEventHub();
        var runId = NewRun(repository.Path).Id;

        var agent = ScriptedAgent.Saying("1. Read the card.\n2. Change the reader.");
        var runner = new AgentStepRunner(new TestAgentRegistry(agent), repository.Commits, Record, hub, NullLogger<AgentStepRunner>.Instance);

        await runner.RunAsync(NewRun(repository.Path), 1, Brief);

        hub.Close(runId);

        var published = new List<RunPublishedEvent>();

        await foreach (var next in hub.WatchAsync(runId))
        {
            published.Add(next);
        }

        var finished = Assert.Single(published, e => e.Event is AgentRunFinished);
        Assert.Equal("Plan", finished.Step);
        Assert.Equal(1, finished.Position);
    }

    [NeedsGitFact]
    public async Task RunAsync_AgentCannotStart_PublishesTrouble()
    {
        // Without this, a step whose agent never launched opens onto an empty pane: the run board
        // says the step failed, and the one place that could say why shows nothing at all.
        using var repository = await TempRepository.NewAsync();
        var hub = new RunEventHub();
        var runId = NewRun(repository.Path).Id;

        var runner = new AgentStepRunner(
            new TestAgentRegistry(ScriptedAgent.ThatCannotStart("claude was not found on PATH.")),
            repository.Commits,
            Record,
            hub,
            NullLogger<AgentStepRunner>.Instance);

        var result = await runner.RunAsync(NewRun(repository.Path), 2, Brief);

        Assert.Equal(AgentOutcome.CouldNotRun, result.Outcome);

        hub.Close(runId);

        var published = new List<RunPublishedEvent>();

        await foreach (var next in hub.WatchAsync(runId))
        {
            published.Add(next);
        }

        var trouble = Assert.Single(published, e => e.Event is AgentTrouble);

        Assert.Equal("Edit", trouble.Step);
        Assert.Equal(2, trouble.Position);
        Assert.Contains("PATH", Assert.IsType<AgentTrouble>(trouble.Event).Reason);
    }
}
