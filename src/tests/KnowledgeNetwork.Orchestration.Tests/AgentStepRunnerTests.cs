using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Processes;
using KnowledgeNetwork.Orchestration.Runs;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace KnowledgeNetwork.Orchestration.Tests;

/// <summary>
/// What each agent step does with what the agent produced.
/// </summary>
/// <remarks>
/// The rules under test are the ones that stop a run reporting success it did not earn: a change
/// that changed nothing is not a change, and a check that never said whether it passed is not a
/// pass.
/// </remarks>
public sealed class AgentStepRunnerTests
{
    private static readonly TaskBrief Brief = new()
    {
        Repository = "someone/some-repo",
        CardNumber = 31,
        Title = "The agent steps",
        Body = "Make understand, change and check real.",
    };

    /// <summary>
    /// The real one rather than a stand-in, because what ends up inside a step's commit is part of
    /// what these tests are checking, and a pretend one would put nothing there.
    /// </summary>
    private static readonly IRunRecordFile Record = new RunRecordFile(NullLogger<RunRecordFile>.Instance);

    [NeedsGitFact]
    public async Task RunAsync_PlanStepFinishes_CommitsRunRecord()
    {
        // The plan step is the hard case: it is told to commit no files at all, and still has to
        // carry the run's record forward, because otherwise the branch on GitHub would be readable
        // only from the step that happened to edit something.
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying("1. Read the card.\nAssumptions: none");

        Assert.True((await Run(repository, agent, RunStepKind.Plan)).Succeeded);

        var committed = await repository.Git.RunAsync(
            repository.Path, ["show", "--name-only", "--format=", "HEAD"]);

        Assert.Contains(".kncode/runs/a3f21b9c.md", committed.StandardOutput);

        // And the version in that commit shows the step it is committing already marked with how
        // it ended, rather than still running.
        var page = await repository.Git.RunAsync(
            repository.Path, ["show", "HEAD:.kncode/runs/a3f21b9c.md"]);

        Assert.Contains("### 2. plan — agent — succeeded", page.StandardOutput);
    }

    [NeedsGitFact]
    public async Task RunAsync_EditOnlyTouchesRecord_FailsAsNoChange()
    {
        // The agent works in the same folder as the record and can edit or delete it. Nothing under
        // the tool's own bookkeeping folder may ever count as work the run did — otherwise this run
        // would be judged a successful change and would go on to open a pull request with no
        // change in it.
        using var repository = await TempRepository.NewAsync();

        // A first step, so the record is on the branch and the damage below is a real modification
        // rather than an untracked file.
        Assert.True(
            (await Run(repository, ScriptedAgent.Saying("1. Read the card."), RunStepKind.Plan)).Succeeded);

        var meddling = ScriptedAgent.Editing(
            ".kncode/runs/a3f21b9c.md",
            "the agent scribbled over the record\n",
            "I have made all the required changes.");

        var result = await Run(repository, meddling, RunStepKind.Edit);

        Assert.False(result.Succeeded);
        Assert.Contains("changed no files", result.Detail);
    }

    [NeedsGitFact]
    public async Task RunAsync_PlanStep_CommitsPlanWithNoFiles()
    {
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying("1. Read the card.\n2. Change the reader.\nAssumptions: none");
        var result = await Run(repository, agent, RunStepKind.Plan);

        Assert.True(result.Succeeded);
        Assert.NotNull(result.Commit);
        Assert.Equal(2, await repository.CommitCountAsync());
        Assert.Contains("plan", result.Detail, StringComparison.OrdinalIgnoreCase);

        // What the next step is handed.
        Assert.Contains("Change the reader", result.Message);

        var trailers = await repository.TrailersOfHeadAsync();

        Assert.Equal("plan", trailers["Step"]);
        Assert.Equal("1", trailers["Step-Position"]);
        Assert.Equal("someone/some-repo#31", trailers["Card"]);
        Assert.Equal("succeeded", trailers["Outcome"]);
    }

    [NeedsGitFact]
    public async Task RunAsync_PlanStepWritesFiles_LeavesThemUncommitted()
    {
        // It was told to read and not to edit. Sweeping up what it wrote anyway would hide the
        // fact that it disobeyed, and attribute the files to a step that never claimed them.
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Editing("sneaky.cs", "// not asked for\n", "A plan.");
        var result = await Run(repository, agent, RunStepKind.Plan);

        Assert.True(result.Succeeded);
        Assert.True(await repository.Commits.AnythingChangedAsync(repository.Path));
    }

    [NeedsGitFact]
    public async Task RunAsync_EditChangesNoFiles_Fails()
    {
        // The one guard that cannot be taken from the agent's own account of itself. An agent
        // reporting success having touched nothing is the most likely quiet failure there is.
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying("I have made all the required changes.");
        var result = await Run(repository, agent, RunStepKind.Edit);

        Assert.False(result.Succeeded);
        Assert.Contains("changed no files", result.Detail);

        // Still committed, so the failure can be looked at rather than guessed at.
        Assert.Equal(2, await repository.CommitCountAsync());
        Assert.Equal("failed", (await repository.TrailersOfHeadAsync())["Outcome"]);
    }

    [NeedsGitFact]
    public async Task RunAsync_EditChangesFiles_ReportsSize()
    {
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Editing("src/Reader.cs", "one\ntwo\nthree\n", "Added a reader.");
        var result = await Run(repository, agent, RunStepKind.Edit);

        Assert.True(result.Succeeded);

        // Shape and size, which is the fastest honest signal about whether a card was too big.
        Assert.Contains("1 file", result.Detail);
        Assert.Contains("3 lines added", result.Detail);

        Assert.False(await repository.Commits.AnythingChangedAsync(repository.Path));
    }

    [NeedsGitFact]
    public async Task RunAsync_EditStep_SendsPreviousStepPlan()
    {
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Editing("src/Reader.cs", "one\n", "Done.");

        await Run(repository, agent, RunStepKind.Edit, previous: "1. Buffer the reads.");

        var prompt = Assert.Single(agent.Prompts);

        Assert.Contains("1. Buffer the reads.", prompt);
        Assert.Contains("Do not run git", prompt);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckSaysPass_Succeeds()
    {
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying("PASS\ndotnet build\ndotnet test");
        var result = await Run(repository, agent, RunStepKind.Check);

        Assert.True(result.Succeeded);
        Assert.Contains("passed", result.Detail);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckSaysFail_FailsInAgentsWords()
    {
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying("FAIL\nTwo tests in the reader suite broke.");
        var result = await Run(repository, agent, RunStepKind.Check);

        Assert.False(result.Succeeded);
        Assert.Contains("FAIL", result.Detail);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckSaysNeither_Fails()
    {
        // An agent that ignored the one instruction about its reply has not demonstrated a
        // passing build, and reading silence as success is how a broken change reaches review.
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying("I had a look around the repository and it seems fine.");
        var result = await Run(repository, agent, RunStepKind.Check);

        Assert.False(result.Succeeded);
        Assert.Contains("did not say whether the check passed", result.Detail);
    }

    [NeedsGitFact]
    public async Task RunAsync_OutOfAllowance_ReportsAllowanceNotFailure()
    {
        // A run that stopped because the window was full failed for a reason having nothing to do
        // with its card. Saying otherwise sends someone hunting a bug that is not there.
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying("Claude usage limit reached.", AgentOutcome.OutOfAllowance);
        var result = await Run(repository, agent, RunStepKind.Edit);

        Assert.False(result.Succeeded);
        Assert.Contains("allowance", result.Detail);
        Assert.DoesNotContain("failed", result.Detail, StringComparison.OrdinalIgnoreCase);
    }

    [NeedsGitFact]
    public async Task RunAsync_StepSucceeds_PushesBranch()
    {
        using var repository = await TempOriginRepository.NewAsync("run/31-the-agent-steps-0badcafe");

        var agent = ScriptedAgent.Saying("1. Read the card.\nAssumptions: none");
        var runner = new AgentStepRunner(
            new TestAgentRegistry(agent), repository.Commits, Record, new RunEventHub(), NullLogger<AgentStepRunner>.Instance);

        var run = NewRun(repository.Directory) with { Branch = repository.Branch };
        var result = await runner.RunAsync(run, 1, Brief, "");

        Assert.True(result.Succeeded);
        Assert.True(
            await repository.OriginHasBranchAsync(repository.Branch), "the branch never reached the remote");
    }

    [NeedsGitFact]
    public async Task RunAsync_RunChoseOpencode_UsesOnlyOpencode()
    {
        using var repository = await TempRepository.NewAsync();

        var claude = ScriptedAgent.Saying("1. Read the card.\nAssumptions: none");
        var opencode = ScriptedAgent.Saying("1. Read the card.\nAssumptions: none");
        var runner = new AgentStepRunner(
            new TestAgentRegistry(claude, opencode), repository.Commits, Record, new RunEventHub(), NullLogger<AgentStepRunner>.Instance);

        var result = await runner.RunAsync(NewRun(repository.Path) with { Agent = "opencode" }, 1, Brief, "");

        Assert.True(result.Succeeded);
        Assert.Single(opencode.Prompts);
        Assert.Empty(claude.Prompts);
    }

    [NeedsGitFact]
    public async Task RunAsync_StepNamesItsOwnAgent_UsesThatAgent()
    {
        // The run's default is Claude Code; the plan step overrides it. Proving both agents work in
        // one run is the point of putting the choice on the step.
        using var repository = await TempRepository.NewAsync();

        var claude = ScriptedAgent.Saying("1. Read the card.\nAssumptions: none");
        var opencode = ScriptedAgent.Saying("1. Read the card.\nAssumptions: none");
        var runner = new AgentStepRunner(
            new TestAgentRegistry(claude, opencode), repository.Commits, Record, new RunEventHub(), NullLogger<AgentStepRunner>.Instance);

        // Position 1 names opencode; position 2 names none, so it is the run's default, Claude Code.
        var run = NewRun(repository.Path) with
        {
            Steps = Workflow.NewSteps(
            [
                new() { Kind = RunStepKind.Prepare, Name = "Prepare", Performer = RunPerformer.Tool },
                new() { Kind = RunStepKind.Plan, Name = "Plan", Performer = RunPerformer.Agent, Agent = "opencode" },
                new() { Kind = RunStepKind.Edit, Name = "Edit", Performer = RunPerformer.Agent },
                new() { Kind = RunStepKind.Land, Name = "Land", Performer = RunPerformer.Tool },
            ]),
        };

        await runner.RunAsync(run, 1, Brief, "");
        await runner.RunAsync(run, 2, Brief, "the plan");

        Assert.Single(opencode.Prompts);
        Assert.Single(claude.Prompts);
    }

    [NeedsGitFact]
    public async Task RunAsync_StepNamesAModel_PutsItOnTheRequest()
    {
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying("1. Read the card.\nAssumptions: none");
        var runner = new AgentStepRunner(
            new TestAgentRegistry(agent), repository.Commits, Record, new RunEventHub(), NullLogger<AgentStepRunner>.Instance);

        var run = NewRun(repository.Path) with
        {
            Steps = Workflow.NewSteps(
            [
                new() { Kind = RunStepKind.Prepare, Name = "Prepare", Performer = RunPerformer.Tool },
                new() { Kind = RunStepKind.Plan, Name = "Plan", Performer = RunPerformer.Agent, Model = "opus" },
                new() { Kind = RunStepKind.Land, Name = "Land", Performer = RunPerformer.Tool },
            ]),
        };

        Assert.True((await runner.RunAsync(run, 1, Brief, "")).Succeeded);
        Assert.Equal("opus", Assert.Single(agent.Requests).Model);
    }

    [NeedsGitFact]
    public async Task RunAsync_StepNamesNoModel_LeavesRequestModelNull()
    {
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying("1. Read the card.\nAssumptions: none");

        Assert.True((await Run(repository, agent, RunStepKind.Plan)).Succeeded);
        Assert.Null(Assert.Single(agent.Requests).Model);
    }

    [NeedsGitFact]
    public async Task RunAsync_StepFails_PushesBranch()
    {
        using var repository = await TempOriginRepository.NewAsync("run/31-the-agent-steps-0badcafe");

        var agent = ScriptedAgent.Saying("I have made all the required changes.");
        var runner = new AgentStepRunner(
            new TestAgentRegistry(agent), repository.Commits, Record, new RunEventHub(), NullLogger<AgentStepRunner>.Instance);

        var run = NewRun(repository.Directory) with { Branch = repository.Branch };
        var result = await runner.RunAsync(run, 2, Brief, "");

        Assert.False(result.Succeeded);
        Assert.True(
            await repository.OriginHasBranchAsync(repository.Branch),
            "a failed step's commit never reached the remote");
    }

    [NeedsGitFact]
    public async Task RunAsync_PushFails_SucceedsAndLogsWarning()
    {
        // The working copy here has no remote at all, the way it would if the network were the
        // one thing not to cooperate. Either way the step's own result must not change.
        using var repository = await TempRepository.NewAsync();
        var pushLog = new RecordingLogger<StepCommits>();
        var commits = new StepCommits(repository.Git, pushLog);

        var agent = ScriptedAgent.Saying("1. Read the card.\nAssumptions: none");
        var runner = new AgentStepRunner(new TestAgentRegistry(agent), commits, Record, new RunEventHub(), NullLogger<AgentStepRunner>.Instance);

        var result = await runner.RunAsync(NewRun(repository.Path), 1, Brief, "");

        Assert.True(result.Succeeded);
        Assert.Contains("plan", result.Detail, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(pushLog.Entries, entry => entry.Level == LogLevel.Warning);
    }

    [NeedsGitFact]
    public async Task RunAsync_AgentAnnouncesSession_ReturnsSessionId()
    {
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying("1. Read the card.\nAssumptions: none");
        var result = await Run(repository, agent, RunStepKind.Plan);

        Assert.Equal("session", result.SessionId);
    }

    [NeedsGitFact]
    public async Task RunAsync_AgentAnnouncesModel_RecordsWhatItRanWith()
    {
        // The model is the one the agent said it was running, not the one asked for, and the program
        // is the same words as the commit's Agent trailer.
        using var repository = await TempRepository.NewAsync();

        var agent = new ScriptedAgent(_ => Task.FromResult<IReadOnlyList<AgentEvent>>(
        [
            new AgentRunStarted("claude-sonnet-5", "session", 3),
            new AgentRunFinished(AgentOutcome.Succeeded, "1. Read the card.\nAssumptions: none", TimeSpan.FromSeconds(2), 3, 0.1m, "session"),
        ]))
        {
            Effort = "xhigh",
        };

        var result = await Run(repository, agent, RunStepKind.Plan);

        Assert.Equal(
            new StepRanWith { Program = "claude-code test", Model = "claude-sonnet-5", Effort = "xhigh" },
            result.RanWith);
    }

    [NeedsGitFact]
    public async Task RunAsync_AgentAnnouncesNoModel_RecordsTheOneItAskedFor()
    {
        // Nothing is invented for a model that was never announced. The step's own choice stands in,
        // rather than a placeholder that the record, the pull request and the board would all print
        // as though the agent had said it.
        using var repository = await TempRepository.NewAsync();

        var agent = new ScriptedAgent(_ => Task.FromResult<IReadOnlyList<AgentEvent>>(
        [
            new AgentRunStarted(null, "session", 3),
            new AgentRunFinished(AgentOutcome.Succeeded, "1. Read the card.\nAssumptions: none", TimeSpan.FromSeconds(2), 3, 0.1m, "session"),
        ]));

        var runner = new AgentStepRunner(
            new TestAgentRegistry(agent), repository.Commits, Record, new RunEventHub(), NullLogger<AgentStepRunner>.Instance);

        var run = NewRun(repository.Path) with
        {
            Steps = Workflow.NewSteps(
            [
                new() { Kind = RunStepKind.Prepare, Name = "Prepare", Performer = RunPerformer.Tool },
                new() { Kind = RunStepKind.Plan, Name = "Plan", Performer = RunPerformer.Agent, Model = "opus" },
                new() { Kind = RunStepKind.Land, Name = "Land", Performer = RunPerformer.Tool },
            ]),
        };

        var result = await runner.RunAsync(run, 1, Brief, "");

        Assert.Equal("opus", result.RanWith?.Model);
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

        var result = await runner.RunAsync(NewRun(directory: null), 1, Brief, "");

        Assert.False(result.Succeeded);
        Assert.Equal(AgentOutcome.CouldNotRun, result.Outcome);
    }

    [NeedsGitFact]
    public async Task RunAsync_AgentEvents_PublishedToHub()
    {
        // Until this wiring existed, everything an agent said while a step ran was translated into
        // this project's own events and then read by nobody but this step's own success/failure
        // check. This is the check that it now also reaches the hub a browser tab watches.
        using var repository = await TempRepository.NewAsync();
        var hub = new RunEventHub();
        var runId = NewRun(repository.Path).Id;

        var agent = ScriptedAgent.Saying("1. Read the card.\n2. Change the reader.");
        var runner = new AgentStepRunner(new TestAgentRegistry(agent), repository.Commits, Record, hub, NullLogger<AgentStepRunner>.Instance);

        await runner.RunAsync(NewRun(repository.Path), 1, Brief, "");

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

        var result = await runner.RunAsync(NewRun(repository.Path), 2, Brief, "");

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

    private static async Task<AgentStepResult> Run(
        TempRepository repository,
        IAgentHarness agent,
        RunStepKind kind,
        string previous = "")
    {
        var runner = new AgentStepRunner(new TestAgentRegistry(agent), repository.Commits, Record, new RunEventHub(), NullLogger<AgentStepRunner>.Instance);

        // The default list holds each kind once, so the kind is enough to find the position.
        var position = Workflow.Default.Steps.ToList().FindIndex(step => step.Kind == kind);

        return await runner.RunAsync(NewRun(repository.Path), position, Brief, previous);
    }

    [NeedsGitFact]
    public async Task RunAsync_PlanStepRenamed_SendsPlanPrompt()
    {
        // The kind decides; the name is only a label a person may have changed.
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying("1. Read the card.\nAssumptions: none");
        var runner = new AgentStepRunner(new TestAgentRegistry(agent), repository.Commits, Record, new RunEventHub(), NullLogger<AgentStepRunner>.Instance);

        var run = NewRun(repository.Path) with
        {
            Steps = Workflow.NewSteps(
            [
                new() { Kind = RunStepKind.Prepare, Name = "Prepare", Performer = RunPerformer.Tool },
                new() { Kind = RunStepKind.Plan, Name = "Think it over", Performer = RunPerformer.Agent },
                new() { Kind = RunStepKind.Land, Name = "Land", Performer = RunPerformer.Tool },
            ]),
        };

        var result = await runner.RunAsync(run, 1, Brief, "");

        Assert.True(result.Succeeded);
        Assert.Equal(AgentPrompts.Understand(Brief), Assert.Single(agent.Prompts));
        Assert.Equal("think it over", (await repository.TrailersOfHeadAsync())["Step"]);
    }

    [NeedsGitFact]
    public async Task RunAsync_TwoCheckSteps_CommitsEachPosition()
    {
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying("PASS\ndotnet test");
        var runner = new AgentStepRunner(new TestAgentRegistry(agent), repository.Commits, Record, new RunEventHub(), NullLogger<AgentStepRunner>.Instance);

        var run = NewRun(repository.Path) with { Steps = Workflow.NewSteps(Kinds(
            RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Check, RunStepKind.Check, RunStepKind.Land)) };

        Assert.True((await runner.RunAsync(run, 2, Brief, "")).Succeeded);
        var first = await repository.TrailersOfHeadAsync();

        Assert.True((await runner.RunAsync(run, 3, Brief, "")).Succeeded);
        var second = await repository.TrailersOfHeadAsync();

        Assert.Equal("check", first["Step"]);
        Assert.Equal("2", first["Step-Position"]);
        Assert.Equal("check", second["Step"]);
        Assert.Equal("3", second["Step-Position"]);
    }

    /// <summary>
    /// A real agent doing a real card, in a throwaway repository, all the way to commits.
    /// </summary>
    /// <remarks>
    /// Every other test here stands in for the agent. This is the only one that says the pieces
    /// fit: a card becomes a prompt, a real agent reads it and edits files, and the tool — never
    /// the agent — writes what happened into git.
    /// <para>
    /// Off unless asked for: set <c>KN_RUN_AGENT_TESTS=1</c>. It spends real allowance and takes a
    /// minute or two rather than milliseconds.
    /// </para>
    /// </remarks>
    [NeedsClaudeCliFact]
    public async Task RunAsync_RealClaudeCode_PlansEditsAndCommits()
    {
        using var repository = await TempRepository.NewAsync();

        await repository.WriteAsync(
            "greeting.js",
            "// Prints a greeting.\nconsole.log('hello');\n");

        await repository.WriteAsync(
            "README.md",
            "# Greeting\n\nA one-file example.\n\n"
            + "To check this repository, run: node --check greeting.js\n");

        await repository.Git.RunAsync(repository.Path, ["add", "--all"]);
        await repository.Git.RunAsync(repository.Path, ["commit", "--message", "Add the greeting"]);

        var brief = new TaskBrief
        {
            Repository = "example/greeting",
            CardNumber = 1,
            Title = "Say goodbye as well as hello",
            Body = "greeting.js prints a greeting and nothing else. Add a second line to it that "
                 + "prints a farewell. Keep it to that one file.",
        };

        var runner = NewRealRunner();
        var run = NewRealRun(repository.Path);

        // 1. Plan — a plan, and nothing else.
        var understood = await runner.RunAsync(run, 1, brief, "");

        Assert.True(understood.Succeeded, understood.Detail);
        Assert.NotNull(understood.Commit);
        Assert.NotEmpty(understood.Message);

        var afterPlanning = await repository.TrailersOfHeadAsync();

        Assert.Equal("plan", afterPlanning["Step"]);
        Assert.Equal("succeeded", afterPlanning["Outcome"]);
        Assert.StartsWith("claude-code ", afterPlanning["Agent"]);

        // 2. Change — the edits the card asked for, handed the plan the last step produced.
        var changed = await runner.RunAsync(run, 2, brief, understood.Message);

        Assert.True(changed.Succeeded, changed.Detail);
        Assert.NotNull(changed.Commit);

        // The claim that matters: the working copy really moved, and it is now clean because the
        // tool committed it. Neither of those can be read off the agent's own account of itself.
        Assert.False(await repository.Commits.AnythingChangedAsync(repository.Path));
        Assert.Contains("greeting.js", await FilesInHeadAsync(repository));

        Assert.Equal("edit", (await repository.TrailersOfHeadAsync())["Step"]);

        // 3. Check — asserted loosely on purpose. Whether a build passes is the agent's finding,
        // not this test's; what is being proven here is that the step reaches a clear verdict and
        // records it either way.
        var checkd = await runner.RunAsync(run, 3, brief, changed.Message);

        Assert.NotNull(checkd.Commit);
        Assert.NotEmpty(checkd.Detail);
        Assert.Equal("check", (await repository.TrailersOfHeadAsync())["Step"]);

        // Four commits: the two the test made, plus one per agent step.
        Assert.Equal(5, await repository.CommitCountAsync());
    }

    /// <summary>A step runner driving the real Claude Code CLI and real git.</summary>
    private static AgentStepRunner NewRealRunner()
    {
        var agent = new ClaudeCodeHarness(
            new StreamingProcessRunner(NullLogger<StreamingProcessRunner>.Instance),
            new ProcessRunner(),
            Options.Create(new AgentOptions { StepTimeoutMinutes = 10 }),
            NullLogger<ClaudeCodeHarness>.Instance);

        var commits = new StepCommits(
            new KnowledgeNetwork.Orchestration.Git.GitRunner(
                new ProcessRunner(),
                NullLogger<KnowledgeNetwork.Orchestration.Git.GitRunner>.Instance),
            NullLogger<StepCommits>.Instance);

        return new AgentStepRunner(
            new TestAgentRegistry(agent),
            commits,
            Record,
            new RunEventHub(),
            NullLogger<AgentStepRunner>.Instance);
    }

    /// <summary>
    /// A run with no branch, unlike <see cref="NewRun"/>, because the throwaway repository has no
    /// remote to push one to.
    /// </summary>
    private static Run NewRealRun(string directory) => new()
    {
        Id = "e2e00001",
        Repository = "example/greeting",
        CardNumber = 1,
        CardTitle = "Say goodbye as well as hello",
        StartedAt = DateTimeOffset.UtcNow,
        Steps = Workflow.Default.NewSteps(),
        Directory = directory,
    };

    private static async Task<string> FilesInHeadAsync(TempRepository repository)
    {
        var result = await repository.Git.RunAsync(
            repository.Path,
            ["show", "--name-only", "--format=", "HEAD"]);

        return result.StandardOutput;
    }

    /// <summary>A list of steps each named for its kind.</summary>
    internal static IReadOnlyList<WorkflowStep> Kinds(params RunStepKind[] kinds) =>
        kinds
            .Select(kind => new WorkflowStep
            {
                Kind = kind,
                Name = kind.ToString(),

                // Approve has no performer yet; any value will do, because such a list is refused.
                Performer = Workflow.PerformerOf(kind) ?? RunPerformer.Tool,
            })
            .ToList();

    private static Run NewRun(string? directory) => new()
    {
        Id = "a3f21b9c",
        Repository = "someone/some-repo",
        CardNumber = 31,
        CardTitle = "The agent steps",
        StartedAt = DateTimeOffset.UtcNow,
        Steps = Workflow.Default.NewSteps(),
        Directory = directory,
        Branch = "run/31-the-agent-steps-0badcafe",
    };
}

