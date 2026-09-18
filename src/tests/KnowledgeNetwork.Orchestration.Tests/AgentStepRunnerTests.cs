using System.Runtime.CompilerServices;
using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Runs;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace KnowledgeNetwork.Orchestration.Tests;

/// <summary>
/// An agent that does whatever the test tells it to, including editing the working copy.
/// </summary>
/// <remarks>
/// Standing in for the real agent is the only way to test the rules a step applies to it. What a
/// real agent produces is covered by the recording in <c>AgentEventReaderTests</c>; what the step
/// does with it is covered here.
/// </remarks>
internal sealed class ScriptedAgent(Func<AgentRunRequest, Task<IReadOnlyList<AgentEvent>>> script)
    : IAgentRunner
{
    /// <summary>Every prompt the step runner sent, so a test can check what was actually asked.</summary>
    public List<string> Prompts { get; } = [];

    public async IAsyncEnumerable<AgentEvent> RunAsync(
        AgentRunRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        Prompts.Add(request.Prompt);

        foreach (var next in await script(request))
        {
            yield return next;
        }
    }

    public Task<string> DescribeAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult("claude-code test");

    /// <summary>An agent that says something and stops, having touched nothing.</summary>
    public static ScriptedAgent Saying(
        string text,
        AgentOutcome outcome = AgentOutcome.Succeeded,
        string? sessionId = "session") =>
        new(_ => Task.FromResult<IReadOnlyList<AgentEvent>>(
            [new AgentRunFinished(outcome, text, TimeSpan.FromSeconds(2), 3, 0.1m, sessionId)]));

    /// <summary>An agent that never starts, the way a missing or broken CLI would not.</summary>
    public static ScriptedAgent ThatCannotStart(string reason) =>
        new(_ => throw new KnowledgeNetwork.Orchestration.Processes.ProcessRunException(reason));

    /// <summary>An agent that edits the working copy, the way a real one would.</summary>
    public static ScriptedAgent Editing(string relativePath, string contents, string text) =>
        new(async request =>
        {
            var full = Path.Combine(request.WorkingDirectory, relativePath);

            Directory.CreateDirectory(Path.GetDirectoryName(full)!);

            await File.WriteAllTextAsync(full, contents);

            return [new AgentRunFinished(AgentOutcome.Succeeded, text, TimeSpan.FromSeconds(4), 6, 0.2m, "session")];
        });
}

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
    public async Task A_finished_step_carries_the_runs_own_record_in_its_commit()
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
    public async Task An_agent_that_only_damaged_the_record_is_still_an_agent_that_changed_nothing()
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
    public async Task Understand_records_the_plan_as_a_commit_that_changes_nothing()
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
    public async Task Understand_does_not_quietly_commit_files_it_was_told_not_to_write()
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
    public async Task Change_that_edited_nothing_is_a_failure_however_confident_the_agent_sounded()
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
    public async Task Change_that_edited_files_says_how_big_it_was()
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
    public async Task Change_is_handed_the_plan_the_previous_step_produced()
    {
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Editing("src/Reader.cs", "one\n", "Done.");

        await Run(repository, agent, RunStepKind.Edit, previous: "1. Buffer the reads.");

        var prompt = Assert.Single(agent.Prompts);

        Assert.Contains("1. Buffer the reads.", prompt);
        Assert.Contains("Do not run git", prompt);
    }

    [NeedsGitFact]
    public async Task Check_passes_only_when_the_agent_says_so()
    {
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying("PASS\ndotnet build\ndotnet test");
        var result = await Run(repository, agent, RunStepKind.Check);

        Assert.True(result.Succeeded);
        Assert.Contains("passed", result.Detail);
    }

    [NeedsGitFact]
    public async Task Check_reports_a_named_failure_in_the_words_the_agent_used()
    {
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying("FAIL\nTwo tests in the reader suite broke.");
        var result = await Run(repository, agent, RunStepKind.Check);

        Assert.False(result.Succeeded);
        Assert.Contains("FAIL", result.Detail);
    }

    [NeedsGitFact]
    public async Task Check_that_never_said_whether_it_passed_is_not_a_pass()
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
    public async Task Running_out_of_allowance_is_not_reported_as_the_card_failing()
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
    public async Task Pushes_the_runs_branch_to_the_remote_after_a_successful_step()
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
    public async Task A_run_that_chose_opencode_is_worked_by_opencode_and_not_by_claude_code()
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
    public async Task Pushes_the_runs_branch_to_the_remote_after_a_failed_step_too()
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
    public async Task A_push_that_fails_does_not_fail_the_step_and_is_only_logged()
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
    public async Task The_result_carries_the_session_id_the_agent_announced()
    {
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying("1. Read the card.\nAssumptions: none");
        var result = await Run(repository, agent, RunStepKind.Plan);

        Assert.Equal("session", result.SessionId);
    }

    [NeedsGitFact]
    public async Task Writes_the_session_trailer_when_there_is_a_session_id()
    {
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying("1. Read the card.\nAssumptions: none");
        await Run(repository, agent, RunStepKind.Plan);

        var trailers = await repository.TrailersOfHeadAsync();

        Assert.Equal("session", trailers["Session"]);
    }

    [NeedsGitFact]
    public async Task Leaves_out_the_session_trailer_when_there_is_no_session_id()
    {
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying("1. Read the card.\nAssumptions: none", sessionId: null);
        await Run(repository, agent, RunStepKind.Plan);

        var trailers = await repository.TrailersOfHeadAsync();

        Assert.False(trailers.ContainsKey("Session"));
    }

    [NeedsGitFact]
    public async Task A_run_with_no_working_copy_stops_instead_of_guessing_where_to_work()
    {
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
    public async Task Running_a_step_publishes_the_agents_events_into_the_run_event_hub()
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
    public async Task An_agent_that_cannot_be_started_says_so_in_the_transcript()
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
        IAgentRunner agent,
        RunStepKind kind,
        string previous = "")
    {
        var runner = new AgentStepRunner(new TestAgentRegistry(agent), repository.Commits, Record, new RunEventHub(), NullLogger<AgentStepRunner>.Instance);

        // The default list holds each kind once, so the kind is enough to find the position.
        var position = Workflow.Default.Steps.ToList().FindIndex(step => step.Kind == kind);

        return await runner.RunAsync(NewRun(repository.Path), position, Brief, previous);
    }

    [NeedsGitFact]
    public async Task A_plan_step_is_given_the_plan_prompt_whatever_it_is_named()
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
    public async Task Two_check_steps_each_commit_with_their_own_position()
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

/// <summary>A logger that keeps what it was told, so a test can check a warning was actually logged.</summary>
internal sealed class RecordingLogger<T> : ILogger<T>
{
    public List<(LogLevel Level, string Message)> Entries { get; } = [];

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(
        LogLevel logLevel,
        EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        Entries.Add((logLevel, formatter(state, exception)));
    }
}
