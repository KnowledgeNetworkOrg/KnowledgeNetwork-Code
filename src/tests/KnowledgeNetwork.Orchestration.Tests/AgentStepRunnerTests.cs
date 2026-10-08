using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Git;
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
        Body = "Make plan, edit, check and review real.",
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
    public async Task RunAsync_PlanStepFinishes_WritesItsWordsToAFileInItsCommit()
    {
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying("1. Read the card.\nAssumptions: none");
        var result = await Run(repository, agent, RunStepKind.Plan);

        Assert.True(result.Succeeded);

        var path = ".kncode/runs/a3f21b9c/02-plan-claude.md";

        Assert.Contains(
            "1. Read the card.",
            await repository.Commits.FileAsync(repository.Path, result.Commit!, path));

        // The words are in the file now, not the message: what was the body is sealed beside it,
        // and the message keeps the subject and the trailers it is read by.
        Assert.DoesNotContain("Read the card", await repository.MessageOfHeadAsync());
        Assert.Equal("plan", (await repository.TrailersOfHeadAsync())["Step"]);
    }

    [NeedsGitFact]
    public async Task RunAsync_AgentSaysNothing_WritesThePlaceholderToItsFile()
    {
        // An empty reply is still words about the step. Leaving the file out would make "said
        // nothing" indistinguishable from "never ran".
        using var repository = await TempRepository.NewAsync();

        var result = await Run(repository, ScriptedAgent.Saying(""), RunStepKind.Plan);

        var file = await repository.Commits.FileAsync(
            repository.Path, result.Commit!, ".kncode/runs/a3f21b9c/02-plan-claude.md");

        Assert.Equal("The agent said nothing.", file);
    }

    [NeedsGitFact]
    public async Task RunAsync_WordsFileCannotBeWritten_SaysSoAndStillSucceeds()
    {
        // The file is the handover now, so failing to write it is part of what happened rather than
        // only a log line: the step's own sentence is where a person looks mid-run. A directory
        // standing where the file goes is the portable way to make the write fail.
        using var repository = await TempRepository.NewAsync();

        Directory.CreateDirectory(Path.Combine(
            repository.Path, ".kncode", "runs", "a3f21b9c", "02-plan-claude.md"));

        var result = await Run(repository, ScriptedAgent.Saying("1. Read the card."), RunStepKind.Plan);

        Assert.True(result.Succeeded);
        Assert.NotNull(result.Commit);
        Assert.Contains("Its words could not be written to its file.", result.Detail);
    }

    [NeedsGitFact]
    public async Task RunAsync_AgentAnnouncesModelAndEffort_NamesItsFileByThem()
    {
        // The path a later step computes has to match the one the writer used, and the model and
        // effort are the parts of what an agent ran with that tell two runs apart.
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

        Assert.Contains(
            "1. Read the card.",
            await repository.Commits.FileAsync(
                repository.Path, result.Commit!, ".kncode/runs/a3f21b9c/02-plan-claude-sonnet-5-xhigh.md"));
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

        // What the next step is handed: the file this commit sealed, not the message.
        Assert.Contains(
            "Change the reader",
            await repository.Commits.FileAsync(
                repository.Path, result.Commit!, ".kncode/runs/a3f21b9c/02-plan-claude.md"));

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
    public async Task RunAsync_EditStep_SendsThePlanStepsFile()
    {
        // The plan an edit step is handed is the nearest earlier agent step's file, read out of
        // that step's commit rather than carried in memory, so a run restarted between the two
        // still has it.
        using var repository = await TempRepository.NewAsync();
        var run = NewRun(repository.Path);

        var planner = ScriptedAgent.Saying("1. Buffer the reads.\nAssumptions: none");
        var planned = await Runner(repository, planner).RunAsync(run, 1, Brief);

        Assert.True(planned.Succeeded);

        var editor = ScriptedAgent.Editing("src/Reader.cs", "one\n", "Done.");
        var edited = await Runner(repository, editor).RunAsync(
            run.Succeeded(1, planned.Detail).Recording(1, planned.Commit, planned.SessionId), 2, Brief);

        Assert.True(edited.Succeeded);

        var prompt = Assert.Single(editor.Prompts);

        Assert.Contains("1. Buffer the reads.", prompt);
        Assert.Contains("Do not run git", prompt);
    }

    [NeedsGitFact]
    public async Task RunAsync_PreviousStepHasNoCommit_SendsNoneOfAnOlderStepsWords()
    {
        // A step whose commit could not be written still ran and still reported success, so the
        // next step must not be handed an older step's words as though they were what just
        // happened. The in-memory handover this replaced always carried the immediately previous
        // step's own words; walking further back would be a regression it never had.
        using var repository = await TempRepository.NewAsync();

        // An ordinary Edit straight after the edit, because a Review and a Check are both handed
        // the plan by design.
        var run = NewRun(repository.Path) with
        {
            Steps = Workflow.NewSteps(Kinds(
                RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Edit, RunStepKind.Edit, RunStepKind.Land)),
        };

        var planner = ScriptedAgent.Saying("1. Buffer the reads.\nAssumptions: none");
        var planned = await Runner(repository, planner).RunAsync(run, 1, Brief);

        Assert.True(planned.Succeeded);

        // The edit step ran and succeeded, but no commit was recorded for it.
        var afterEdit = run
            .Succeeded(1, planned.Detail)
            .Recording(1, planned.Commit, planned.SessionId)
            .Succeeded(2, "Changed 1 file, 1 line added and 0 removed in 4s.");

        var editor = ScriptedAgent.Editing("src/Other.cs", "one\n", "Done.");
        var editedResult = await Runner(repository, editor).RunAsync(afterEdit, 3, Brief);

        Assert.True(editedResult.Succeeded);

        var prompt = Assert.Single(editor.Prompts);

        Assert.DoesNotContain("1. Buffer the reads.", prompt);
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
        // A bare FAIL names nothing, so the sentence a person reads carries the item 2 line the
        // check wrote rather than the verdict word, and the commands and Verify line below it are
        // not mistaken for the failure.
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying(
            "FAIL\nTwo tests in the reader suite broke.\n" +
            "dotnet build src/KnowledgeNetwork.sln\nLeft out: nothing\n" +
            "Verify: not run — the build failed");
        var result = await Run(repository, agent, RunStepKind.Check);

        Assert.False(result.Succeeded);
        Assert.Contains("Two tests in the reader suite broke.", result.Detail);
        Assert.DoesNotContain("dotnet build", result.Detail);
        Assert.DoesNotContain("FAIL", result.Detail);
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
    public async Task RunAsync_CheckSaysBlocked_ReturnsBlockedAndSaysWhy()
    {
        // The machine, not the code, stopped the check. It is not a success, and its sentence says
        // the change was not at fault so a person does not go hunting a bug that is not there.
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying("BLOCKED: Windows blocked the test host.");
        var result = await Run(repository, agent, RunStepKind.Check);

        Assert.False(result.Succeeded);
        Assert.Equal(CheckVerdict.Blocked, result.CheckVerdict);
        Assert.Contains(
            "The check was blocked by something outside the change: Windows blocked the test host.",
            result.Detail);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckSaysBlocked_CommitsItsRecordAsFixRequested()
    {
        // A blocked Check moves past like a failed one the loop will carry on from: fix requested,
        // not failed, so the run reaches a Decide rather than ending.
        using var repository = await TempRepository.NewAsync();

        var result = await Run(repository, ScriptedAgent.Saying("BLOCKED: no SDK"), RunStepKind.Check);

        Assert.Equal(CheckVerdict.Blocked, result.CheckVerdict);

        var page = await repository.Git.RunAsync(
            repository.Path, ["show", "HEAD:.kncode/runs/a3f21b9c.md"]);

        Assert.Contains("### 5. check — agent — fix requested", page.StandardOutput);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckSaysBlocked_SubjectSaysBlocked()
    {
        // The commit subject says the check was blocked rather than failed, so the branch's history
        // says a machine got in the way and not that the change was wrong.
        using var repository = await TempRepository.NewAsync();

        await Run(repository, ScriptedAgent.Saying("BLOCKED: no SDK"), RunStepKind.Check);

        var subject = (await repository.MessageOfHeadAsync()).Split('\n')[0];

        Assert.StartsWith("Blocked check #31", subject);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckSaysBlockedThenFail_ReturnsBlocked()
    {
        // The first verdict line wins, so a later FAIL cannot turn a machine block into a code
        // failure the loop would try to fix.
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying("BLOCKED: no SDK\nFAIL\nReaderTests fails.");
        var result = await Run(repository, agent, RunStepKind.Check);

        Assert.Equal(CheckVerdict.Blocked, result.CheckVerdict);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckSaysBlockedAtLength_CutsTheReason()
    {
        // A pasted error log on the BLOCKED line is cut as a FAIL's line is, so the board's
        // sentence stays a sentence.
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying("BLOCKED: " + new string('x', 400));
        var result = await Run(repository, agent, RunStepKind.Check);

        Assert.Contains(new string('x', 200) + "...", result.Detail);
        Assert.DoesNotContain(new string('x', 201), result.Detail);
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
    public async Task RunAsync_StepSucceeds_PushesBranch()
    {
        using var repository = await TempOriginRepository.NewAsync("run/31-the-agent-steps-0badcafe");

        var agent = ScriptedAgent.Saying("1. Read the card.\nAssumptions: none");
        var runner = new AgentStepRunner(
            new TestAgentRegistry(agent), repository.Commits, Record, new RunEventHub(), NullLogger<AgentStepRunner>.Instance);

        var run = NewRun(repository.Directory) with { Branch = repository.Branch };
        var result = await runner.RunAsync(run, 1, Brief);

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

        var result = await runner.RunAsync(NewRun(repository.Path) with { Agent = "opencode" }, 1, Brief);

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

        await runner.RunAsync(run, 1, Brief);
        await runner.RunAsync(run, 2, Brief);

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

        Assert.True((await runner.RunAsync(run, 1, Brief)).Succeeded);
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
        var result = await runner.RunAsync(run, 2, Brief);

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

        var result = await runner.RunAsync(NewRun(repository.Path), 1, Brief);

        Assert.True(result.Succeeded);
        Assert.Contains("plan", result.Detail, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(pushLog.Entries, entry => entry.Level == LogLevel.Warning);
    }

    [NeedsGitFact]
    public async Task RunAsync_CancelledAsTheAgentFinishes_StillCommitsTheStep()
    {
        // Git cut off part-way would hold the index lock the cancel's own commit needs.
        using var repository = await TempRepository.NewAsync();
        using var cancel = new CancellationTokenSource();

        var agent = new ScriptedAgent(_ =>
        {
            cancel.Cancel();

            return Task.FromResult<IReadOnlyList<AgentEvent>>(
            [
                new AgentRunFinished(
                    AgentOutcome.Succeeded, "1. Read the card.\nAssumptions: none", TimeSpan.FromSeconds(2), 3, 0.1m, "session"),
            ]);
        });

        var result = await Runner(repository, agent).RunAsync(NewRun(repository.Path), 1, Brief, cancel.Token);

        Assert.True(result.Succeeded);
        Assert.Equal(await repository.Commits.HeadAsync(repository.Path), result.Commit);
        Assert.Equal("succeeded", (await repository.TrailersOfHeadAsync())["Outcome"]);
    }

    [NeedsGitFact]
    public async Task RecordCancelAsync_AgentLeftAChange_CommitsItCancelledAndAsksForAPush()
    {
        // Nothing an attempt did is thrown away (ADR-003): what the agent left when it was ended is
        // committed with the step marked cancelled, and pushed, so a retry has a checkpoint.
        using var repository = await TempRepository.NewAsync();

        await repository.WriteAsync("src/Reader.cs", "// half written when it was cancelled\n");

        var commits = new CommitsThatRecordPushes(repository.Commits);
        var runner = Runner(repository, ScriptedAgent.Saying(""), commits);

        var commit = await runner.RecordCancelAsync(NewRun(repository.Path), 2);

        Assert.Equal(await repository.Commits.HeadAsync(repository.Path), commit);

        var trailers = await repository.TrailersOfHeadAsync();

        Assert.Equal("cancelled", trailers["Outcome"]);
        Assert.Equal("edit", trailers["Step"]);
        Assert.Equal("claude-code test", trailers["Agent"]);

        // The killed agent never finished its reply, so there is no session to name.
        Assert.False(trailers.ContainsKey("Session"));

        var message = await repository.MessageOfHeadAsync();

        Assert.StartsWith("Cancelled edit #31 — The agent steps", message);
        Assert.Contains(RunEdits.CancelledByAPerson, message);

        // What the agent left rides in the commit, beside a record that says the step was cancelled.
        Assert.False(await repository.Commits.AnythingChangedAsync(repository.Path));

        var page = await repository.Git.RunAsync(
            repository.Path, ["show", "HEAD:.kncode/runs/a3f21b9c.md"]);

        Assert.Contains("### 3. edit — agent — cancelled", page.StandardOutput);

        Assert.Equal(["run/31-the-agent-steps-0badcafe"], commits.Pushed);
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
        Assert.Equal(1, cost.Position);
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

        var result = await runner.RunAsync(run, 1, Brief);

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
    public async Task RecordCancelAsync_SecondAttempt_WritesAttemptTwoAndCausePerson()
    {
        // A cancel of a retried step records the attempt it ended and that a person caused it.
        using var repository = await TempRepository.NewAsync();

        await repository.WriteAsync("src/Reader.cs", "half written\n");

        var run = NewRun(repository.Path).WithStep(2, step => step with { Attempt = 2 });

        await Runner(repository, ScriptedAgent.Saying("")).RecordCancelAsync(run, 2);

        var trailers = await repository.TrailersOfHeadAsync();

        Assert.Equal("cancelled", trailers["Outcome"]);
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

    private static async Task<AgentStepResult> Run(
        TempRepository repository,
        IAgentHarness agent,
        RunStepKind kind)
    {
        var runner = new AgentStepRunner(new TestAgentRegistry(agent), repository.Commits, Record, new RunEventHub(), NullLogger<AgentStepRunner>.Instance);

        // The default list holds each kind once, so the kind is enough to find the position.
        var position = Workflow.Default.Steps.ToList().FindIndex(step => step.Kind == kind);

        return await runner.RunAsync(NewRun(repository.Path), position, Brief);
    }

    /// <summary>A step runner over a test repository's own git, or over commits that misbehave.</summary>
    private static AgentStepRunner Runner(
        TempRepository repository,
        IAgentHarness agent,
        IStepCommits? commits = null) =>
        new(
            new TestAgentRegistry(agent),
            commits ?? repository.Commits,
            Record,
            new RunEventHub(),
            NullLogger<AgentStepRunner>.Instance);

    /// <summary>
    /// A run carrying a review at position 3, as the default list does, with the commit the run
    /// started from known, so the reviewer can be handed the change.
    /// </summary>
    private static Run RunWithAReview(string? directory, string? baseCommit = null) =>
        NewRun(directory) with
        {
            BaseCommit = baseCommit,
            Steps = Workflow.NewSteps(Kinds(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Check,
                RunStepKind.Land)),
        };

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

        var result = await runner.RunAsync(run, 1, Brief);

        Assert.True(result.Succeeded);
        Assert.Equal(AgentPrompts.Plan(Brief), Assert.Single(agent.Prompts));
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

        Assert.True((await runner.RunAsync(run, 2, Brief)).Succeeded);
        var first = await repository.TrailersOfHeadAsync();

        Assert.True((await runner.RunAsync(run, 3, Brief)).Succeeded);
        var second = await repository.TrailersOfHeadAsync();

        Assert.Equal("check", first["Step"]);
        Assert.Equal("2", first["Step-Position"]);
        Assert.Equal("check", second["Step"]);
        Assert.Equal("3", second["Step-Position"]);
    }

    /// <summary>The three answers a reviewer may give, and one in a different case.</summary>
    private static readonly (string Reply, string Recorded, ReviewVerdict Verdict)[] ReviewVerdicts =
    [
        ("PASS", "PASS", ReviewVerdict.Pass),
        ("MINOR", "MINOR", ReviewVerdict.Minor),
        ("REVISE", "REVISE", ReviewVerdict.Revise),
        ("revise", "REVISE", ReviewVerdict.Revise),
    ];

    [NeedsGitFact]
    public async Task RunAsync_ReviewGivesAVerdict_SucceedsWithItInTheDetail()
    {
        // A review that reached a verdict is a successful review whichever of the three it is: a
        // run is never stopped by a reviewer's opinion. Only a reply with no verdict fails the step.
        using var repository = await TempRepository.NewAsync();

        foreach (var (reply, recorded, _) in ReviewVerdicts)
        {
            var agent = ScriptedAgent.Saying($"{reply}\n\nMust fix: none.");
            var result = await Runner(repository, agent).RunAsync(RunWithAReview(repository.Path), 3, Brief);

            Assert.True(result.Succeeded, reply);
            Assert.Contains($"{recorded}.", result.Detail);
        }
    }

    [NeedsGitFact]
    public async Task RunAsync_ReviewGivesAVerdict_ReturnsIt()
    {
        // The review loop goes round again on a REVISE and nowhere else (ADR-008), so the verdict
        // travels back as a value rather than only as a word in the step's sentence.
        using var repository = await TempRepository.NewAsync();

        foreach (var (reply, _, verdict) in ReviewVerdicts)
        {
            var agent = ScriptedAgent.Saying($"{reply}\n\nMust fix: none.");
            var result = await Runner(repository, agent).RunAsync(RunWithAReview(repository.Path), 3, Brief);

            Assert.Equal(verdict, result.Verdict);
        }
    }

    [NeedsGitFact]
    public async Task RunAsync_ReviewVerdictAfterAPreamble_SucceedsWithIt()
    {
        // The card's incident: a reviewer that opens with a sentence of chat then gives MINOR on a
        // line of its own has given a verdict, and reading only the first line failed the run and
        // closed the pull request over formatting (#217).
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying(
            "I've finished the checks. Nothing edits the shared empty notebook in place, so that's safe "
            + "and doesn't need a finding. Here is the review.\n\nMINOR\n\nMust fix: none.");
        var result = await Runner(repository, agent).RunAsync(RunWithAReview(repository.Path), 3, Brief);

        Assert.True(result.Succeeded);
        Assert.Equal(ReviewVerdict.Minor, result.Verdict);
        Assert.Contains("MINOR.", result.Detail);

        var subject = (await repository.MessageOfHeadAsync()).Split('\n')[0];

        Assert.StartsWith("Review #31", subject);
    }

    [NeedsGitFact]
    public async Task RunAsync_ReviewRaisesAFlag_ReturnsTheCategoryAndQuestion()
    {
        // A FLAG line on its own is read the way a verdict is: the category it named and the one
        // question it asked travel back so the coordinator can put them to the person.
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying(
            "REVISE\n\nMust fix:\n1. src/Reader.cs:2 does not buffer.\n\nFLAG: scope: Does this change also touch the caller?");
        var result = await Runner(repository, agent).RunAsync(RunWithAReview(repository.Path), 3, Brief);

        Assert.NotNull(result.Flag);
        Assert.Equal("scope", result.Flag.Category);
        Assert.Equal("Does this change also touch the caller?", result.Flag.Question);
    }

    [NeedsGitFact]
    public async Task RunAsync_FlagWithAnUnknownCategory_ReadsAmbiguous()
    {
        // The category list is fixed, and a name outside it is read as ambiguous rather than
        // inventing a new one — the question is kept.
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying("REVISE\n\nMust fix:\n1. src/Reader.cs:2.\n\nFLAG: something-else: a question?");
        var result = await Runner(repository, agent).RunAsync(RunWithAReview(repository.Path), 3, Brief);

        Assert.NotNull(result.Flag);
        Assert.Equal("ambiguous", result.Flag.Category);
        Assert.Equal("a question?", result.Flag.Question);
    }

    [NeedsGitFact]
    public async Task RunAsync_FlagSaysNone_ReturnsNoFlag()
    {
        // The flag is one item in a numbered list of what to reply with, and a reply that fills in
        // every item writes it even when nothing is stuck. Read as a flag, that would stop a
        // healthy loop to ask the person a question nobody asked.
        using var repository = await TempRepository.NewAsync();

        foreach (var line in new[] { "FLAG: none", "FLAG: None.", "4. FLAG: n/a", "**FLAG:** none", "FLAG:" })
        {
            var agent = ScriptedAgent.Saying($"PASS\n\nMust fix: none.\n\n{line}");
            var result = await Runner(repository, agent).RunAsync(RunWithAReview(repository.Path), 3, Brief);

            Assert.Null(result.Flag);
        }
    }

    [NeedsGitFact]
    public async Task RunAsync_FlagWrappedInMarkdown_ReturnsTheCategoryAndQuestion()
    {
        // A reply may number, bullet, bold or backtick the flag line. Those marks are not part of
        // the flag, and missing a real flag over them would send a stuck loop round again silently.
        using var repository = await TempRepository.NewAsync();

        var lines = new[]
        {
            "4. FLAG: scope: Should the caller change too?",
            "- FLAG: scope: Should the caller change too?",
            "**FLAG:** scope: Should the caller change too?",
            "`FLAG: scope: Should the caller change too?`",
        };

        foreach (var line in lines)
        {
            var agent = ScriptedAgent.Saying($"REVISE\n\nMust fix:\n1. src/Reader.cs:2.\n\n{line}");
            var result = await Runner(repository, agent).RunAsync(RunWithAReview(repository.Path), 3, Brief);

            Assert.NotNull(result.Flag);
            Assert.Equal("scope", result.Flag.Category);
            Assert.Equal("Should the caller change too?", result.Flag.Question);
        }
    }

    [NeedsGitFact]
    public async Task RunAsync_ReviewMarksAFindingAgain_ReadsNoProgress()
    {
        // A repeat review that marks a Must fix finding with `(again)` is reporting no progress, not
        // a fresh finding: another round would not change it.
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying("REVISE\n\nMust fix:\n1. src/Reader.cs:2 does not buffer. (again)");
        var result = await Runner(repository, agent).RunAsync(RunWithAReview(repository.Path), 3, Brief);

        Assert.True(result.HadNoProgress);
    }

    [NeedsGitFact]
    public async Task RunAsync_AgainMarkOutsideTheMustFixList_ReadsNoProgressFalse()
    {
        // The `(again)` mark only means anything on a Must fix finding. One in the Optional list, an
        // assumption or a scope note is the reviewer's own phrasing, not a signal the loop stalled,
        // and a passing review carrying one must not make the loop ask as though nothing had changed.
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying(
            "MINOR\n\nMust fix: none.\n\nOptional:\n1. Consider buffering the reader (again).");
        var result = await Runner(repository, agent).RunAsync(RunWithAReview(repository.Path), 3, Brief);

        Assert.False(result.HadNoProgress);
    }

    [NeedsGitFact]
    public async Task RunAsync_ReviewGivesNoVerdict_Fails()
    {
        // An agent that ignored the one instruction about its reply has not reviewed anything, and
        // reading its thoughts as a pass is how a gap reaches a pull request. The sentence says the
        // reviewer answered and its answer could not be read, not that it stayed silent (#217).
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying("I had a look around the repository and it seems fine.");
        var result = await Runner(repository, agent).RunAsync(RunWithAReview(repository.Path), 3, Brief);

        Assert.False(result.Succeeded);
        Assert.Contains(
            "the reviewer answered, but the tool could not read a verdict from its answer", result.Detail);

        var subject = (await repository.MessageOfHeadAsync()).Split('\n')[0];

        Assert.StartsWith("Failed review #31", subject);
    }

    [NeedsGitFact]
    public async Task RunAsync_ReviewSaysNothing_FailsSayingSo()
    {
        // A reviewer that gave no answer must not be described as one whose answer could not be read.
        using var repository = await TempRepository.NewAsync();

        var result = await Runner(repository, ScriptedAgent.Saying(""))
            .RunAsync(RunWithAReview(repository.Path), 3, Brief);

        Assert.False(result.Succeeded);
        Assert.Contains("the reviewer said nothing", result.Detail);
    }

    [NeedsGitFact]
    public async Task RunAsync_ReviewGivesNoVerdict_RecordCarriesTheReason()
    {
        // A failed step has no later commit to fill its sentence in, so the record written before its
        // own commit has to carry the reason rather than showing "failed" and nothing more (#217).
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying("I had a look around the repository and it seems fine.");
        var result = await Runner(repository, agent).RunAsync(RunWithAReview(repository.Path), 3, Brief);

        Assert.False(result.Succeeded);

        var page = await repository.Git.RunAsync(
            repository.Path, ["show", "HEAD:.kncode/runs/a3f21b9c.md"]);

        Assert.Contains(
            "The review step failed: the reviewer answered, but the tool could not read a verdict"
            + " from its answer.",
            page.StandardOutput);
    }

    [NeedsGitFact]
    public async Task RunAsync_StepSucceeds_RecordCarriesNoSentence()
    {
        // A succeeded step's sentence is produced by the very commit that carries the record, so the
        // record inside that commit still has no sentence: the next step's rebuild fills it in.
        using var repository = await TempRepository.NewAsync();

        var result = await Run(repository, ScriptedAgent.Saying("1. Read the card."), RunStepKind.Plan);

        Assert.True(result.Succeeded);
        Assert.Contains("Read the card and wrote a plan", result.Detail);

        var page = await repository.Git.RunAsync(
            repository.Path, ["show", "HEAD:.kncode/runs/a3f21b9c.md"]);

        Assert.DoesNotContain("Read the card and wrote a plan", page.StandardOutput);
    }

    [NeedsGitFact]
    public async Task RunAsync_ReviewSucceeds_CommitsSubjectReview()
    {
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying("PASS\n\nMust fix: none.");
        var result = await Runner(repository, agent).RunAsync(RunWithAReview(repository.Path), 3, Brief);

        Assert.True(result.Succeeded);

        var subject = (await repository.MessageOfHeadAsync()).Split('\n')[0];

        Assert.StartsWith("Review #31", subject);
    }

    [NeedsGitFact]
    public async Task RunAsync_ReviewWritesFiles_SucceedsButLeavesThemUncommitted()
    {
        // The reviewer was told to report and never to edit. Sweeping up what it wrote anyway would
        // put a file in the review's commit that the review never claimed and the next step's
        // commit would then absorb without anyone seeing where it came from.
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Editing(
            "notes.md", "the reviewer should not have written this", "PASS\n\nMust fix: none.");
        var result = await Runner(repository, agent).RunAsync(RunWithAReview(repository.Path), 3, Brief);

        Assert.True(result.Succeeded);

        var committed = await repository.Git.RunAsync(
            repository.Path, ["show", "--name-only", "--format=", "HEAD"]);

        Assert.DoesNotContain("notes.md", committed.StandardOutput);
        Assert.True(await repository.Commits.AnythingChangedAsync(repository.Path));
    }

    [NeedsGitFact]
    public async Task RunAsync_ReviewDoesNotFinish_LeavesItsFilesUncommittedToo()
    {
        // The same rule on the failure path: a review that never gave a verdict stages nothing, so
        // the file it wrote anyway stays visible rather than vanishing into its own commit.
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Editing(
            "notes.md", "the reviewer should not have written this", "PASS", AgentOutcome.Failed);
        var result = await Runner(repository, agent).RunAsync(RunWithAReview(repository.Path), 3, Brief);

        Assert.False(result.Succeeded);

        var committed = await repository.Git.RunAsync(
            repository.Path, ["show", "--name-only", "--format=", "HEAD"]);

        Assert.DoesNotContain("notes.md", committed.StandardOutput);
        Assert.True(await repository.Commits.AnythingChangedAsync(repository.Path));
    }

    [NeedsGitFact]
    public async Task RunAsync_ReviewWithAPlan_SendsThePlansText()
    {
        // The plan is the card restated at the front of the run, and the reviewer judges the change
        // against it. It is read back out of the plan step's commit rather than held in memory, so
        // a run restarted between the plan and the review still has it.
        using var repository = await TempRepository.NewAsync();

        var baseCommit = await repository.Commits.HeadAsync(repository.Path);
        var run = RunWithAReview(repository.Path, baseCommit);

        var planner = ScriptedAgent.Saying("1. Only the reader.\nAssumptions: none");
        var planned = await Runner(repository, planner).RunAsync(run, 1, Brief);

        Assert.True(planned.Succeeded);

        var reviewer = ScriptedAgent.Saying("PASS\n\nMust fix: none.");
        var reviewed = await Runner(repository, reviewer).RunAsync(
            run.Succeeded(1, planned.Detail).Recording(1, planned.Commit, planned.SessionId),
            3,
            Brief);

        Assert.True(reviewed.Succeeded);

        var prompt = Assert.Single(reviewer.Prompts);

        Assert.Contains("1. Only the reader.", prompt);
        Assert.Contains("<plan>", prompt);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckWithAPlan_SendsThePlansText()
    {
        // The Check is the step that runs the plan's own proof, so the plan has to reach it, read
        // back out of the plan step's commit the way a Review's plan is (#219).
        using var repository = await TempRepository.NewAsync();
        var run = NewRun(repository.Path) with
        {
            Steps = Workflow.NewSteps(Kinds(
                RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Edit, RunStepKind.Check, RunStepKind.Land)),
        };

        var planner = ScriptedAgent.Saying(
            "1. Buffer the reads.\nVerify: node tools/parity.mjs\nAssumptions: none");
        var planned = await Runner(repository, planner).RunAsync(run, 1, Brief);

        Assert.True(planned.Succeeded);

        var checker = ScriptedAgent.Saying("PASS\nVerify: ran — passed\ndotnet build");
        var checkedResult = await Runner(repository, checker).RunAsync(After(run, (1, planned)), 3, Brief);

        Assert.True(checkedResult.Succeeded);

        var prompt = Assert.Single(checker.Prompts);

        Assert.Contains("<plan>", prompt);
        Assert.Contains("1. Buffer the reads.", prompt);
        Assert.Contains("Verify: node tools/parity.mjs", prompt);
        Assert.Contains("Build the whole repository", prompt);
        Assert.Contains("whole test suite", prompt);
        Assert.Contains("\"Verify:\"", prompt);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckWithoutAPlan_SaysThereWasNone()
    {
        // A Check placed with no Plan step at all still runs: it is told no plan was recorded, so
        // there is no proof to run, and the reply says so rather than being handed empty tags (#219).
        using var repository = await TempRepository.NewAsync();
        var run = NewRun(repository.Path) with
        {
            Steps = Workflow.NewSteps(Kinds(
                RunStepKind.Prepare, RunStepKind.Edit, RunStepKind.Check, RunStepKind.Land)),
        };

        var agent = ScriptedAgent.Saying("PASS\nVerify: not run — no plan\ndotnet build");
        var result = await Runner(repository, agent).RunAsync(run, 2, Brief);

        Assert.True(result.Succeeded);

        var prompt = Assert.Single(agent.Prompts);

        Assert.Contains("(No plan was recorded for this run.)", prompt);
        Assert.Contains("\"not run — no plan\"", prompt);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckInTheLoopsNextRound_SendsThePlanToo()
    {
        // A Check the check loop inserts after a Fix runs the same proof as the first one, so it
        // finds the plan by the same lookup, past the Fix and the failed Check before it (#219).
        using var repository = await TempRepository.NewAsync();
        var run = (NewRun(repository.Path) with
        {
            Steps = Workflow.NewSteps(Kinds(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Check,
                RunStepKind.Edit,
                RunStepKind.Check,
                RunStepKind.Land)),
        })
            .WithStep(4, step => step with { Origin = RunStepOrigin.CheckLoop, Round = 1 })
            .WithStep(5, step => step with { Origin = RunStepOrigin.CheckLoop, Round = 1 });

        run = await RanAsync(repository, run, 1, ScriptedAgent.Saying(
            "1. Buffer the reads.\nVerify: node tools/parity.mjs\nAssumptions: none"));
        run = await RanAsync(repository, run, 2, ScriptedAgent.Editing("src/Reader.cs", "one\n", "Done."));

        var firstCheck = await Runner(repository, ScriptedAgent.Saying("FAIL\nReaderTests fails."))
            .RunAsync(run, 3, Brief);

        Assert.NotNull(firstCheck.Commit);

        run = After(run, (3, firstCheck));
        run = await RanAsync(repository, run, 4, ScriptedAgent.Editing("src/Reader.cs", "one\ntwo\n", "Fixed."));

        var secondChecker = ScriptedAgent.Saying("PASS\ndotnet build\nLeft out: nothing\nVerify: ran — passed");
        var secondCheck = await Runner(repository, secondChecker).RunAsync(run, 5, Brief);

        Assert.True(secondCheck.Succeeded, secondCheck.Detail);

        var prompt = Assert.Single(secondChecker.Prompts);

        Assert.Contains("<plan>", prompt);
        Assert.Contains("1. Buffer the reads.", prompt);
        Assert.Contains("Verify: node tools/parity.mjs", prompt);
        Assert.DoesNotContain("(No plan was recorded for this run.)", prompt);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckPassesWithAVerifyLine_SaysItBesideThePass()
    {
        // The board's sentence, and the pull request's line for the step, carry the Check's own
        // Verify line, so "passed" is never read over a plan's check that was not run.
        using var repository = await TempRepository.NewAsync();
        var run = NewRun(repository.Path) with
        {
            Steps = Workflow.NewSteps(Kinds(
                RunStepKind.Prepare, RunStepKind.Edit, RunStepKind.Check, RunStepKind.Land)),
        };

        var agent = ScriptedAgent.Saying(
            "PASS\ndotnet build\nLeft out: nothing\nVerify: not run — needs a browser");
        var result = await Runner(repository, agent).RunAsync(run, 2, Brief);

        Assert.True(result.Succeeded);
        Assert.StartsWith(
            "The build and tests passed. Verify: not run — needs a browser. Recorded as ",
            result.Detail);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckPassesWithAVerifyLineInAList_StillSaysIt()
    {
        // The reply is asked for as a numbered list, and an agent that keeps the number or bolds
        // the word has still given its Verify line.
        foreach (var verifyLine in new[]
        {
            "4. Verify: not run — needs a browser",
            "10) Verify: not run — needs a browser",
            "(4) Verify: not run — needs a browser",
            "- **Verify:** not run — needs a browser",
            "* **Verify:** not run — needs a browser",
            "• Verify: not run — needs a browser",
            "**Verify**: not run — needs a browser",
            "*Verify:* not run — needs a browser",
            "`Verify:` not run — needs a browser",
            "### Verify: not run — needs a browser",
            "4. Verify:\n   not run — needs a browser",
        })
        {
            using var repository = await TempRepository.NewAsync();
            var run = NewRun(repository.Path) with
            {
                Steps = Workflow.NewSteps(Kinds(
                    RunStepKind.Prepare, RunStepKind.Edit, RunStepKind.Check, RunStepKind.Land)),
            };

            var agent = ScriptedAgent.Saying($"PASS\n3. dotnet build\nLeft out: nothing\n{verifyLine}");
            var result = await Runner(repository, agent).RunAsync(run, 2, Brief);

            Assert.True(result.Succeeded);
            Assert.StartsWith(
                "The build and tests passed. Verify: not run — needs a browser. Recorded as ",
                result.Detail);
        }
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckPassesWithVerifyLineTwice_SaysTheLastOne()
    {
        // The reply puts Verify last, so a Verify line quoted earlier, say from the plan, is not
        // taken for the check's own.
        using var repository = await TempRepository.NewAsync();
        var run = NewRun(repository.Path) with
        {
            Steps = Workflow.NewSteps(Kinds(
                RunStepKind.Prepare, RunStepKind.Edit, RunStepKind.Check, RunStepKind.Land)),
        };

        var agent = ScriptedAgent.Saying(
            "PASS\nVerify: npm run build\nLeft out: nothing\n4. Verify: ran — passed");
        var result = await Runner(repository, agent).RunAsync(run, 2, Brief);

        Assert.True(result.Succeeded);
        Assert.StartsWith("The build and tests passed. Verify: ran — passed. Recorded as ", result.Detail);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckPassesWithNoReadableVerifyLine_SaysItWasNotReported()
    {
        // A reply that leaves the Verify line out, leaves it empty, or only mentions it midway
        // through a sentence has not said how the plan's check went, and the pass says so rather
        // than reading as a bare "passed".
        foreach (var reply in new[]
        {
            "PASS\ndotnet build",
            "PASS\ndotnet build\nLeft out: nothing\n4. Verify:",
            "PASS\ndotnet build\nThe plan had a Verify: line I skipped",
            "PASS\nTook 4.5 seconds",
        })
        {
            using var repository = await TempRepository.NewAsync();
            var run = NewRun(repository.Path) with
            {
                Steps = Workflow.NewSteps(Kinds(
                    RunStepKind.Prepare, RunStepKind.Edit, RunStepKind.Check, RunStepKind.Land)),
            };

            var agent = ScriptedAgent.Saying(reply);
            var result = await Runner(repository, agent).RunAsync(run, 2, Brief);

            Assert.True(result.Succeeded);
            Assert.StartsWith(
                "The build and tests passed. Verify: not reported. Recorded as ", result.Detail);
        }
    }

    [NeedsGitFact]
    public async Task RunAsync_ReviewWithoutAPlan_SaysThereWasNone()
    {
        // A Review placed before any Plan step still runs. It is told no plan was recorded and no
        // words came from the step before it, rather than handed empty tags to interpret.
        using var repository = await TempRepository.NewAsync();

        var baseCommit = await repository.Commits.HeadAsync(repository.Path);
        var agent = ScriptedAgent.Saying("PASS\n\nMust fix: none.");
        var result = await Runner(repository, agent).RunAsync(
            RunWithAReview(repository.Path, baseCommit), 3, Brief);

        Assert.True(result.Succeeded);

        var prompt = Assert.Single(agent.Prompts);

        Assert.Contains("(No plan was recorded for this run.)", prompt);
        Assert.Contains("(No words from the step before this one.)", prompt);
    }

    [NeedsGitFact]
    public async Task RunAsync_ReviewWithOnlyAnOlderPlan_SaysThereWasNone()
    {
        // The plan lookup walks back no further than the most recent Plan step, whether or not it
        // left a file: an older plan is not this run's plan, and its words would be presented as
        // though it were. The plan step that ran and left no commit is the case this pins.
        using var repository = await TempRepository.NewAsync();

        var run = NewRun(repository.Path) with
        {
            Steps = Workflow.NewSteps(Kinds(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Plan,
                RunStepKind.Review,
                RunStepKind.Land)),
        };

        var first = ScriptedAgent.Saying("1. Only the reader.\nAssumptions: none");
        var planned = await Runner(repository, first).RunAsync(run, 1, Brief);

        Assert.True(planned.Succeeded);

        // The premise: the first plan really left words behind, so their absence below is the
        // lookup's doing rather than an empty file's.
        Assert.NotNull(planned.Commit);

        // A second plan step ran and succeeded, but its commit could not be written.
        var afterSecondPlan = run
            .Succeeded(1, planned.Detail)
            .Recording(1, planned.Commit, planned.SessionId)
            .Succeeded(2, "Read the card and wrote a plan in 9s.");

        var reviewer = ScriptedAgent.Saying("PASS\n\nMust fix: none.");
        var reviewed = await Runner(repository, reviewer).RunAsync(afterSecondPlan, 3, Brief);

        Assert.True(reviewed.Succeeded);

        var prompt = Assert.Single(reviewer.Prompts);

        Assert.DoesNotContain("1. Only the reader.", prompt);
        Assert.Contains("(No plan was recorded for this run.)", prompt);
    }

    [NeedsGitFact]
    public async Task RunAsync_ReviewWithAChange_SendsTheDiffFromTheRunsStart()
    {
        // The change is what the reviewer judges, so it is handed the diff from the commit the run
        // started on. The run's own record is left out, because that is the tool's bookkeeping and
        // not work the run did.
        using var repository = await TempRepository.NewAsync();

        var baseCommit = await repository.Commits.HeadAsync(repository.Path);

        await repository.WriteAsync("src/Reader.cs", "one\ntwo\n");
        await repository.Commits.WriteAsync(new StepCommitRequest
        {
            Directory = repository.Path,
            Subject = "Change #31",
            StageEverything = true,
        });

        var agent = ScriptedAgent.Saying("REVISE\n\nMust fix:\n1. src/Reader.cs:2 does not buffer.");
        var result = await Runner(repository, agent).RunAsync(
            RunWithAReview(repository.Path, baseCommit), 3, Brief);

        Assert.True(result.Succeeded);

        var prompt = Assert.Single(agent.Prompts);

        Assert.Contains("src/Reader.cs", prompt);
        Assert.Contains("+two", prompt);
    }

    [NeedsGitFact]
    public async Task RunAsync_ReviewCommitCannotBeWritten_Fails()
    {
        // A Review's entire product is its words, and they travel in the commit it writes. A commit
        // that could not be written leaves the next step nothing to read, so the Review fails
        // itself, and an ordinary retry re-runs this step rather than the Fix after it.
        using var repository = await TempRepository.NewAsync();
        var baseCommit = await repository.Commits.HeadAsync(repository.Path);
        var run = RunWithAReview(repository.Path, baseCommit);

        var reviewer = ScriptedAgent.Saying("REVISE\n\nMust fix:\n1. src/Reader.cs:2 does not buffer.");
        var reviewed = await Runner(repository, reviewer, new CommitsThatCannotWrite(repository.Commits))
            .RunAsync(run, 3, Brief);

        Assert.False(reviewed.Succeeded);
        Assert.Null(reviewed.Commit);
        Assert.Null(reviewed.Verdict);
        Assert.Contains(
            "Its words could not be sealed by a commit, so no later step could read them.", reviewed.Detail);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckCommitCannotBeWritten_Fails()
    {
        // A Check's words are what a Fix after it answers, so a Check whose commit could not be
        // written fails the same way a Review does, whatever the check said.
        using var repository = await TempRepository.NewAsync();

        var checker = ScriptedAgent.Saying("PASS\ndotnet test");
        var checkedResult = await Runner(repository, checker, new CommitsThatCannotWrite(repository.Commits))
            .RunAsync(NewRun(repository.Path), 4, Brief);

        Assert.False(checkedResult.Succeeded);
        Assert.Null(checkedResult.Commit);
        Assert.Contains(
            "Its words could not be sealed by a commit, so no later step could read them.", checkedResult.Detail);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckSaysFailAndCommitCannotBeWritten_ReturnsNoCheckVerdict()
    {
        // The Check loop goes round on a FAIL verdict, but a Check that lost its words has no
        // verdict to give it, so the run does not continue into a Fix.
        using var repository = await TempRepository.NewAsync();

        var checker = ScriptedAgent.Saying("FAIL\nReaderTests fails.");
        var checkedResult = await Runner(repository, checker, new CommitsThatCannotWrite(repository.Commits))
            .RunAsync(NewRun(repository.Path), 4, Brief);

        Assert.False(checkedResult.Succeeded);
        Assert.Null(checkedResult.CheckVerdict);
    }

    [NeedsGitFact]
    public async Task RunAsync_ReviewWordsFileCannotBeWritten_FailsAndCommitsAsFailed()
    {
        // Losing the words file leaves the next step nothing to read just as a lost commit does, so
        // the Review fails. Its commit is still written, and says so, so the branch and the store
        // agree.
        using var repository = await TempRepository.NewAsync();
        var baseCommit = await repository.Commits.HeadAsync(repository.Path);
        var run = RunWithAReview(repository.Path, baseCommit);

        Directory.CreateDirectory(Path.Combine(
            repository.Path, ".kncode", "runs", "a3f21b9c", "04-review-claude.md"));

        var reviewer = ScriptedAgent.Saying("REVISE\n\nMust fix:\n1. src/Reader.cs:2 does not buffer.");
        var reviewed = await Runner(repository, reviewer).RunAsync(run, 3, Brief);

        var subject = (await repository.MessageOfHeadAsync()).Split('\n')[0];

        Assert.False(reviewed.Succeeded);
        Assert.NotNull(reviewed.Commit);
        Assert.StartsWith("Failed review", subject);
        Assert.Equal("failed", (await repository.TrailersOfHeadAsync())["Outcome"]);
        Assert.Contains(
            "Its words could not be written to its file, so no later step could read them.", reviewed.Detail);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckWordsFileCannotBeWritten_FailsAndReturnsNoCheckVerdict()
    {
        // A Check that lost its words has no verdict, so a check that said FAIL does not send the
        // loop round; the step fails and the run stops.
        using var repository = await TempRepository.NewAsync();

        Directory.CreateDirectory(Path.Combine(
            repository.Path, ".kncode", "runs", "a3f21b9c", "05-check-claude.md"));

        var checker = ScriptedAgent.Saying("FAIL\nReaderTests fails.");
        var checkedResult = await Runner(repository, checker).RunAsync(NewRun(repository.Path), 4, Brief);

        var subject = (await repository.MessageOfHeadAsync()).Split('\n')[0];

        Assert.False(checkedResult.Succeeded);
        Assert.Null(checkedResult.CheckVerdict);
        Assert.StartsWith("Failed check", subject);
        Assert.Equal("failed", (await repository.TrailersOfHeadAsync())["Outcome"]);
        Assert.Contains(
            "Its words could not be written to its file, so no later step could read them.", checkedResult.Detail);
    }

    [NeedsGitFact]
    public async Task RunAsync_PlanCommitCannotBeWritten_StillSucceeds()
    {
        // Only a Review's or a Check's words are answered by a later step, so a Plan whose commit
        // could not be written still counts.
        using var repository = await TempRepository.NewAsync();

        var planner = ScriptedAgent.Saying("1. Read the card.");
        var result = await Runner(repository, planner, new CommitsThatCannotWrite(repository.Commits))
            .RunAsync(NewRun(repository.Path), 1, Brief);

        Assert.True(result.Succeeded);
        Assert.Null(result.Commit);
        Assert.DoesNotContain("no later step could read them", result.Detail);
    }

    [NeedsGitFact]
    public async Task RunAsync_EditCommitCannotBeWritten_StillSucceeds()
    {
        // An Edit's product is the change in the working copy, not its words, so a lost commit
        // leaves it counted, as before #196.
        using var repository = await TempRepository.NewAsync();

        var editor = ScriptedAgent.Editing("src/Reader.cs", "one\ntwo\nthree\n", "Added a reader.");
        var result = await Runner(repository, editor, new CommitsThatCannotWrite(repository.Commits))
            .RunAsync(NewRun(repository.Path), 2, Brief);

        Assert.True(result.Succeeded);
        Assert.Null(result.Commit);
        Assert.DoesNotContain("no later step could read them", result.Detail);
    }

    [NeedsGitFact]
    public async Task RunAsync_EditAfterReview_SendsTheFixPrompt()
    {
        // The second half of the writer/reviewer loop: an Edit directly after a Review is handed
        // the review it must answer, and the plan it was made against. It is not handed the diff:
        // the findings name file and line, and the working copy is the change.
        using var repository = await TempRepository.NewAsync();
        var run = RunWithAFix(repository.Path);

        var before = await BeforeTheFixAsync(repository, run);

        var fixer = ScriptedAgent.Editing("src/Reader.cs", "one\ntwo\n", "fixed 1");
        var fixedResult = await Runner(repository, fixer).RunAsync(before, 4, Brief);

        Assert.True(fixedResult.Succeeded);

        var prompt = Assert.Single(fixer.Prompts);

        // The prompt's own lines carry whatever the source file uses, so only the file's text is
        // pinned here: the plan step's file, inside the plan tags the fix prompt asks for.
        Assert.Contains(
            "<plan>\n1. Buffer the reads.\nAssumptions: none\n</plan>",
            prompt.Replace("\r\n", "\n"));

        Assert.Contains("<review>", prompt);
        Assert.Contains("src/Reader.cs:2 does not buffer.", prompt);
        Assert.Contains("Fix every finding under \"Must fix\"", prompt);
        Assert.DoesNotContain("<change>", prompt);
    }

    [NeedsGitFact]
    public async Task RunAsync_EditAfterPlan_SendsTheOrdinaryPrompt()
    {
        // An Edit that is not answering a review is handed the plan, exactly as before. The fix
        // prompt is chosen by what ran before, and nothing else changes for an ordinary change.
        using var repository = await TempRepository.NewAsync();
        var run = NewRun(repository.Path);

        var planner = ScriptedAgent.Saying("1. Buffer the reads.\nAssumptions: none");
        var planned = await Runner(repository, planner).RunAsync(run, 1, Brief);

        Assert.True(planned.Succeeded);

        var editor = ScriptedAgent.Editing("src/Reader.cs", "one\n", "Done.");
        var edited = await Runner(repository, editor).RunAsync(After(run, (1, planned)), 2, Brief);

        Assert.True(edited.Succeeded);
        Assert.Equal(
            AgentPrompts.Edit(Brief, "1. Buffer the reads.\nAssumptions: none"),
            Assert.Single(editor.Prompts));
    }

    [NeedsGitFact]
    public async Task RunAsync_EditAfterCheck_SendsTheFixAfterCheckPrompt()
    {
        // An Edit directly after a Check fixes what the check found, handed the check's reply from
        // its file. The Review further back is not what it answers, because the nearest agent step
        // before it is the Check.
        using var repository = await TempRepository.NewAsync();
        var run = RunWithAReviewCheckThenEdit(repository.Path);

        var checkedRun = await BeforeTheCheckFixAsync(repository, run, "FAIL\nReaderTests fails.\ndotnet test");

        var fixer = ScriptedAgent.Editing("src/Reader.cs", "one\ntwo\n", "Done.");
        var fixedResult = await Runner(repository, fixer).RunAsync(checkedRun, 5, Brief);

        Assert.True(fixedResult.Succeeded);
        Assert.Equal(
            AgentPrompts.FixAfterCheck(Brief, "FAIL\nReaderTests fails.\ndotnet test"),
            Assert.Single(fixer.Prompts));
    }

    [NeedsGitFact]
    public async Task RunAsync_FixAfterACheckDecision_SendsTheFixAfterCheckPromptWithTheAnswer()
    {
        // A Fix after a check-loop Decide answers the failing Check, handed both that Check's words
        // and the person's answer at the decision, exactly as a Fix after a Check always is (#195).
        using var repository = await TempRepository.NewAsync();
        var baseCommit = await repository.Commits.HeadAsync(repository.Path);

        var run = (NewRun(repository.Path) with
        {
            BaseCommit = baseCommit,
            Steps = Workflow.NewSteps(Kinds(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Check,
                RunStepKind.Approve,
                RunStepKind.Edit,
                RunStepKind.Land)),
        })
            .WithStep(5, step => step with { Origin = RunStepOrigin.CheckLoop, Round = LoopRules.Check.Limit!.Value });

        run = await RanAsync(repository, run, 1, ScriptedAgent.Saying("1. Buffer the reads.\nAssumptions: none"));
        run = await RanAsync(repository, run, 2, ScriptedAgent.Editing("src/Reader.cs", "one\n", "Done."));
        run = await RanAsync(repository, run, 3, ScriptedAgent.Saying("PASS\n\nMust fix: none."));

        var checker = ScriptedAgent.Saying("FAIL\nReaderTests fails.");
        var checkedResult = await Runner(repository, checker).RunAsync(run, 4, Brief);

        Assert.NotNull(checkedResult.Commit);

        var answer = "Fix the reader; leave the test alone.";
        var decided = await AnsweredAsync(repository, After(run, (4, checkedResult)), 5, answer);

        var fixer = ScriptedAgent.Editing("src/Reader.cs", "one\ntwo\n", "Done.");
        var fixedResult = await Runner(repository, fixer).RunAsync(decided, 6, Brief);

        Assert.True(fixedResult.Succeeded);
        Assert.Equal(
            AgentPrompts.FixAfterCheck(Brief, "FAIL\nReaderTests fails.", answer),
            Assert.Single(fixer.Prompts));
    }

    [NeedsGitFact]
    public async Task RunAsync_FixAfterCheckChangesNoFiles_Fails()
    {
        // Only a fix answering a review may change nothing. A fix after a check that changes
        // nothing would leave the next check to fail again on the same code, so it fails here as an
        // ordinary change does, and the run stops with that step's sentence.
        using var repository = await TempRepository.NewAsync();
        var run = RunWithAReviewCheckThenEdit(repository.Path);

        var checkedRun = await BeforeTheCheckFixAsync(repository, run, "FAIL\nReaderTests fails.");

        var fixer = ScriptedAgent.Saying("The test is wrong, not the code.");
        var fixedResult = await Runner(repository, fixer).RunAsync(checkedRun, 5, Brief);

        Assert.False(fixedResult.Succeeded);
        Assert.Contains("changed no files", fixedResult.Detail);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckLeftNoWords_FailsWithoutAskingTheAgent()
    {
        // A fix after a check is told what the check found, so a check whose words were never
        // sealed leaves it nothing to go on. It fails without running, the way a fix after a
        // review that left no words does.
        using var repository = await TempRepository.NewAsync();
        var run = RunWithAReviewCheckThenEdit(repository.Path);

        var checkedRun = (await BeforeTheCheckFixAsync(repository, run, "FAIL\nReaderTests fails."))
            .WithStep(4, step => step with { Commit = null });

        var fixer = ScriptedAgent.Editing("src/Reader.cs", "one\ntwo\n", "Done.");
        var fixedResult = await Runner(repository, fixer).RunAsync(checkedRun, 5, Brief);

        Assert.False(fixedResult.Succeeded);
        Assert.Empty(fixer.Prompts);
        Assert.Contains("The check this step answers left no words", fixedResult.Detail);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckGivesAVerdict_ReturnsIt()
    {
        // The Check loop fixes and checks again on a FAIL and nowhere else (ADR-008), so the
        // verdict travels back as a value rather than only as a word in the step's sentence.
        using var repository = await TempRepository.NewAsync();

        var passed = await Run(repository, ScriptedAgent.Saying("PASS\ndotnet test"), RunStepKind.Check);
        var failed = await Run(repository, ScriptedAgent.Saying("FAIL\nReaderTests fails."), RunStepKind.Check);

        Assert.Equal(CheckVerdict.Pass, passed.CheckVerdict);
        Assert.Equal(CheckVerdict.Fail, failed.CheckVerdict);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckGivesNoVerdict_ReturnsNone()
    {
        // A check with no verdict fails the run at once rather than going round: running it again
        // would not change anything.
        using var repository = await TempRepository.NewAsync();

        var result = await Run(repository, ScriptedAgent.Saying("I ran the build."), RunStepKind.Check);

        Assert.False(result.Succeeded);
        Assert.Null(result.CheckVerdict);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckAgentFailsAfterSayingFail_ReturnsNoVerdict()
    {
        // Only an agent that finished has a verdict. One that crashed or timed out after printing
        // FAIL fails the run outright; going round the loop would fix a failure nobody confirmed.
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying("FAIL\nReaderTests fails.", AgentOutcome.Failed);
        var result = await Run(repository, agent, RunStepKind.Check);

        Assert.False(result.Succeeded);
        Assert.Null(result.CheckVerdict);

        var page = await repository.Git.RunAsync(
            repository.Path, ["show", "HEAD:.kncode/runs/a3f21b9c.md"]);

        Assert.Contains("### 5. check — agent — failed", page.StandardOutput);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckFailsWithTheLoopUnused_CommitsItsRecordAsFixRequested()
    {
        // The coordinator stores a Check that goes round as fix requested, so the record in the Check's
        // own commit says the same rather than failed.
        using var repository = await TempRepository.NewAsync();

        var result = await Run(repository, ScriptedAgent.Saying("FAIL\nReaderTests fails."), RunStepKind.Check);

        Assert.Equal(CheckVerdict.Fail, result.CheckVerdict);

        var page = await repository.Git.RunAsync(
            repository.Path, ["show", "HEAD:.kncode/runs/a3f21b9c.md"]);

        Assert.Contains("### 5. check — agent — fix requested", page.StandardOutput);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckFailsAtItsBound_CommitsItsRecordAsFixRequested()
    {
        // #195: a Check that said FAIL with its loop's bound used up is recorded as fix requested
        // too, because the run moves past it to a Decide rather than failing.
        using var repository = await TempRepository.NewAsync();

        var run = (NewRun(repository.Path) with
        {
            Steps = Workflow.NewSteps(Kinds(
                RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Edit, RunStepKind.Check, RunStepKind.Land)),
        })
            .WithStep(3, step => step with { Origin = RunStepOrigin.CheckLoop, Round = LoopRules.Check.Limit!.Value });

        var agent = ScriptedAgent.Saying("FAIL\nReaderTests fails.");

        var result = await Runner(repository, agent).RunAsync(run, 3, Brief);

        Assert.False(result.Succeeded);
        Assert.Equal(CheckVerdict.Fail, result.CheckVerdict);

        var page = await repository.Git.RunAsync(
            repository.Path, ["show", "HEAD:.kncode/runs/a3f21b9c.md"]);

        Assert.Contains("### 4. check — agent — fix requested", page.StandardOutput);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckGoesRound_RecordCarriesNoSentence()
    {
        // A Check the loop sends round has not ended the run, so its sentence is the next rebuild's
        // to write, not a failure's.
        using var repository = await TempRepository.NewAsync();

        await Run(repository, ScriptedAgent.Saying("FAIL\nReaderTests fails."), RunStepKind.Check);

        var page = await repository.Git.RunAsync(
            repository.Path, ["show", "HEAD:.kncode/runs/a3f21b9c.md"]);

        Assert.DoesNotContain("ReaderTests fails", page.StandardOutput);
        Assert.DoesNotContain("The check step failed", page.StandardOutput);
    }

    [NeedsGitFact]
    public async Task RunAsync_FixChangesNoFiles_SucceedsWithNothingToFix()
    {
        // A fix that found no Must fix finding changes nothing and says so. That is the step's own
        // behaviour, not a condition on the list: an ordinary Edit that changes nothing still fails.
        using var repository = await TempRepository.NewAsync();
        var run = RunWithAFix(repository.Path);

        var before = await BeforeTheFixAsync(repository, run);

        var fixer = ScriptedAgent.Saying("Nothing to fix.\nAssumptions: none");
        var fixedResult = await Runner(repository, fixer).RunAsync(before, 4, Brief);

        Assert.True(fixedResult.Succeeded);
        Assert.Contains("Nothing to fix", fixedResult.Detail);
        Assert.NotNull(fixedResult.Commit);
        Assert.Equal("succeeded", (await repository.TrailersOfHeadAsync())["Outcome"]);
    }

    [NeedsGitFact]
    public async Task RunAsync_FixChangesNoFilesButDeclined_SaysWhatItSaid()
    {
        // The fix prompt lets a finding be declined with a reason, and a fix that declines every
        // finding also changes no files. The board must not call that "nothing to fix": it says
        // the step changed nothing and repeats the fixer's own first line.
        using var repository = await TempRepository.NewAsync();
        var run = RunWithAFix(repository.Path);

        var before = await BeforeTheFixAsync(repository, run);

        var fixer = ScriptedAgent.Saying("1. not fixed: I disagree.\nAssumptions: none");
        var fixedResult = await Runner(repository, fixer).RunAsync(before, 4, Brief);

        Assert.True(fixedResult.Succeeded);
        Assert.Contains("Changed nothing in 2s", fixedResult.Detail);

        // The agent's line already ends in a period, so the sentence carries exactly one before
        // the commit it is recorded as.
        Assert.Contains("I disagree. Recorded as", fixedResult.Detail);
        Assert.DoesNotContain("Nothing to fix", fixedResult.Detail);
    }

    [NeedsGitFact]
    public async Task RunAsync_FixDeclinesWithTheWords_SaysWhatItSaid()
    {
        // A decline reason is free text and may itself mention fixing nothing. The claim is read
        // from the reply's first line, where the prompt puts it, so the phrase inside a reason does
        // not turn a declined finding into "Nothing to fix." and drop it from the board.
        using var repository = await TempRepository.NewAsync();
        var run = RunWithAFix(repository.Path);

        var before = await BeforeTheFixAsync(repository, run);

        var fixer = ScriptedAgent.Saying(
            "1. not fixed: the loop already buffers, so there is nothing to fix.\nAssumptions: none");
        var fixedResult = await Runner(repository, fixer).RunAsync(before, 4, Brief);

        Assert.True(fixedResult.Succeeded);
        Assert.Contains("Changed nothing in 2s", fixedResult.Detail);
        Assert.Contains("the loop already buffers", fixedResult.Detail);
        Assert.DoesNotContain("Nothing to fix.", fixedResult.Detail);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckFailsInWords_SaysWhatItSaid()
    {
        // A check may name the failure on the verdict line itself and then go on to the commands
        // and Verify items. That verdict line is the reason, and the sentence carries exactly one
        // period before the commit rather than the first command.
        using var repository = await TempRepository.NewAsync();

        var checker = ScriptedAgent.Saying(
            "FAIL: the build broke.\ndotnet build src/KnowledgeNetwork.sln\n" +
            "Left out: nothing\nVerify: not run — the build failed");
        var result = await Run(repository, checker, RunStepKind.Check);

        Assert.False(result.Succeeded);
        Assert.Contains("the build broke. Recorded as", result.Detail);
        Assert.DoesNotContain("dotnet build", result.Detail);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckSaysFailAndSkipsItemTwo_FallsBackToTheVerdictLine()
    {
        // A bare FAIL whose next line is item 3 has no line naming the failure, so the reply's first
        // line is the reason and a command is never shown as what failed.
        using var repository = await TempRepository.NewAsync();

        var checker = ScriptedAgent.Saying(
            "FAIL\n3. dotnet build src/KnowledgeNetwork.sln\nLeft out: nothing\n" +
            "Verify: not run — the build failed");
        var result = await Run(repository, checker, RunStepKind.Check);

        Assert.False(result.Succeeded);
        Assert.Contains("The check step failed: FAIL.", result.Detail);
        Assert.DoesNotContain("dotnet build", result.Detail);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckSaysFailedAndNamesItOnTheNextLine_SaysThatLine()
    {
        // The verdict is any line starting with FAIL, so the word may carry a tail of its own.
        // That tail is not the failure; the line naming it below is, and the board must not read
        // "ED" or a bare period as what went wrong.
        using var repository = await TempRepository.NewAsync();

        var checker = ScriptedAgent.Saying(
            "FAILED\nTwo tests in the reader suite broke.\n" +
            "Left out: nothing\nVerify: not run — the build failed");
        var result = await Run(repository, checker, RunStepKind.Check);

        Assert.False(result.Succeeded);
        Assert.Contains("Two tests in the reader suite broke.", result.Detail);
        Assert.DoesNotContain("FAIL", result.Detail);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckSaysFailPeriodAndNamesItOnTheNextLine_SaysThatLine()
    {
        // A verdict word ending on a period leaves a stray dot after FAIL. It names nothing, so the
        // line below is the reason and the sentence carries a word rather than a lone period.
        using var repository = await TempRepository.NewAsync();

        var checker = ScriptedAgent.Saying(
            "FAIL.\nTwo tests in the reader suite broke.\n" +
            "Left out: nothing\nVerify: not run — the build failed");
        var result = await Run(repository, checker, RunStepKind.Check);

        Assert.False(result.Succeeded);
        Assert.Contains("Two tests in the reader suite broke.", result.Detail);
        Assert.DoesNotContain("FAIL.", result.Detail);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckSaysFailThenACodeFence_FallsBackToTheVerdictLine()
    {
        // A bare FAIL that skips item 2 and wraps its commands in a fence leaves a next line with
        // no words in it. That names nothing, so the board reads the verdict rather than a lone
        // period.
        using var repository = await TempRepository.NewAsync();

        var checker = ScriptedAgent.Saying(
            "FAIL\n```\ndotnet build src/KnowledgeNetwork.sln\n```\n" +
            "Left out: nothing\nVerify: not run — the build failed");
        var result = await Run(repository, checker, RunStepKind.Check);

        Assert.False(result.Succeeded);
        Assert.Contains("The check step failed: FAIL.", result.Detail);
        Assert.DoesNotContain("failed: .", result.Detail);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckSaysFailThenADressedVerifyLine_FallsBackToTheVerdictLine()
    {
        // The Verify line is read the same dressed or plain, so a bare FAIL followed straight by
        // "**Verify**:" has no line naming the failure, and the Verify line is not shown as one.
        using var repository = await TempRepository.NewAsync();

        var checker = ScriptedAgent.Saying("FAIL\n**Verify**: not run — the build failed");
        var result = await Run(repository, checker, RunStepKind.Check);

        Assert.False(result.Succeeded);
        Assert.Contains("The check step failed: FAIL.", result.Detail);
        Assert.DoesNotContain("Verify**", result.Detail);
    }

    [NeedsGitFact]
    public async Task RunAsync_FixSaidNothing_Fails()
    {
        // A fix that changed no files is a success only when it actually replied: an agent that
        // exits succeeded with no closing words did not answer the review, and reading that as
        // "nothing to fix" is how a finding reaches a pull request unaddressed.
        using var repository = await TempRepository.NewAsync();
        var run = RunWithAFix(repository.Path);

        var before = await BeforeTheFixAsync(repository, run);

        var fixer = ScriptedAgent.Saying("");
        var fixedResult = await Runner(repository, fixer).RunAsync(before, 4, Brief);

        Assert.False(fixedResult.Succeeded);
        Assert.Contains("said nothing", fixedResult.Detail);
    }

    [NeedsGitFact]
    public async Task RunAsync_ReviewLeftNoWords_FailsWithoutAskingTheAgent()
    {
        // Since #196 a Review that loses its words fails itself, so a Fix after it is only reached
        // on a run built by hand to reach the guard. The step must not be sent a placeholder and
        // then excuse an empty result: it fails without running, and the run stops with a sentence
        // saying why.
        using var repository = await TempRepository.NewAsync();
        var run = RunWithAFix(repository.Path);

        var before = await BeforeTheFixAsync(repository, run);

        // A review with no commit, and so no file for the fix to read: what a run stored before
        // #196 could leave behind.
        before = before.WithStep(3, step => step with { Commit = null });

        var fixer = ScriptedAgent.Saying("Nothing to fix.");
        var fixedResult = await Runner(repository, fixer).RunAsync(before, 4, Brief);

        Assert.False(fixedResult.Succeeded);
        Assert.Empty(fixer.Prompts);
        Assert.Contains("left no words", fixedResult.Detail);
    }

    [NeedsGitFact]
    public async Task RunAsync_PlanStepRanWithAModel_ItsWordsAreStillFound()
    {
        // A step's file name carries the model it ran with, so a reader handed a run without that
        // fact computes a different name and finds nothing. The helper records what the coordinator
        // records, which is what makes the hand-over real rather than a lucky fallback.
        using var repository = await TempRepository.NewAsync();
        var run = NewRun(repository.Path).WithStep(1, step => step with { Model = "claude-sonnet-5" });

        var planner = ScriptedAgent.Saying("1. Buffer the reads.\nAssumptions: none");
        var planned = await Runner(repository, planner).RunAsync(run, 1, Brief);

        Assert.True(planned.Succeeded);
        Assert.Equal("claude-sonnet-5", planned.RanWith?.Model);

        var editor = ScriptedAgent.Editing("src/Reader.cs", "one\n", "Done.");
        var edited = await Runner(repository, editor).RunAsync(After(run, (1, planned)), 2, Brief);

        Assert.True(edited.Succeeded);
        Assert.Contains("1. Buffer the reads.", Assert.Single(editor.Prompts));
    }

    [NeedsGitFact]
    public async Task RunAsync_SecondReview_SendsTheEarlierReviewsFile()
    {
        // A repeat review is handed the earlier review so it can restate what is still open
        // instead of raising everything again or silently dropping something.
        using var repository = await TempRepository.NewAsync();
        var baseCommit = await repository.Commits.HeadAsync(repository.Path);
        var run = RunWithTwoRounds(repository.Path, baseCommit);

        var planner = ScriptedAgent.Saying("1. Buffer the reads.\nAssumptions: none");
        var planned = await Runner(repository, planner).RunAsync(run, 1, Brief);

        var editor = ScriptedAgent.Editing("src/Reader.cs", "one\n", "Done.");
        var edited = await Runner(repository, editor).RunAsync(After(run, (1, planned)), 2, Brief);

        var firstReviewer = ScriptedAgent.Saying("REVISE\n\nMust fix:\n1. src/Reader.cs:2 does not buffer.");
        var first = await Runner(repository, firstReviewer).RunAsync(
            After(run, (1, planned), (2, edited)), 3, Brief);

        Assert.True(first.Succeeded);

        var fixer = ScriptedAgent.Editing("src/Reader.cs", "one\ntwo\n", "fixed 1");
        var fixedResult = await Runner(repository, fixer).RunAsync(
            After(run, (1, planned), (2, edited), (3, first)), 4, Brief);

        Assert.True(fixedResult.Succeeded);

        var secondReviewer = ScriptedAgent.Saying("PASS\n\nMust fix: none.");
        var second = await Runner(repository, secondReviewer).RunAsync(
            After(run, (1, planned), (2, edited), (3, first), (4, fixedResult)), 5, Brief);

        Assert.True(second.Succeeded);

        var prompt = Assert.Single(secondReviewer.Prompts);

        Assert.Contains("<review-thread>", prompt);
        Assert.Contains("src/Reader.cs:2 does not buffer.", prompt);
    }

    [NeedsGitFact]
    public async Task RunAsync_AdjacentReviews_DoesNotRepeatTheStepBeforeIt()
    {
        // Two Reviews in a row resolve to the same earlier step, so the second must not be handed
        // its predecessor twice under two headings — once as the previous step and once as an
        // earlier review — which would pay for the same text twice and describe it two ways.
        using var repository = await TempRepository.NewAsync();
        var baseCommit = await repository.Commits.HeadAsync(repository.Path);
        var run = RunWithTwoReviews(repository.Path, baseCommit);

        var planner = ScriptedAgent.Saying("1. Buffer the reads.\nAssumptions: none");
        var planned = await Runner(repository, planner).RunAsync(run, 1, Brief);

        var editor = ScriptedAgent.Editing("src/Reader.cs", "one\n", "Done.");
        var edited = await Runner(repository, editor).RunAsync(After(run, (1, planned)), 2, Brief);

        var firstReviewer = ScriptedAgent.Saying("REVISE\n\nMust fix:\n1. src/Reader.cs:2 does not buffer.");
        var first = await Runner(repository, firstReviewer).RunAsync(
            After(run, (1, planned), (2, edited)), 3, Brief);

        Assert.True(first.Succeeded);

        var secondReviewer = ScriptedAgent.Saying("REVISE\n\nMust fix:\n1. src/Reader.cs:2 does not buffer.");
        var second = await Runner(repository, secondReviewer).RunAsync(
            After(run, (1, planned), (2, edited), (3, first)), 4, Brief);

        Assert.True(second.Succeeded);

        var prompt = Assert.Single(secondReviewer.Prompts);

        Assert.Contains("<previous-step>", prompt);
        Assert.Contains("src/Reader.cs:2 does not buffer.", prompt);
        Assert.DoesNotContain("<review-thread>", prompt);
    }

    [NeedsGitFact]
    public async Task RunAsync_FirstReview_DoesNotSendAnEarlierReview()
    {
        // There is nothing earlier to restate on the run's first review, and the prompt does not
        // pretend otherwise with empty tags.
        using var repository = await TempRepository.NewAsync();
        var baseCommit = await repository.Commits.HeadAsync(repository.Path);
        var run = RunWithAReview(repository.Path, baseCommit);

        var reviewer = ScriptedAgent.Saying("PASS\n\nMust fix: none.");
        var reviewed = await Runner(repository, reviewer).RunAsync(run, 3, Brief);

        Assert.True(reviewed.Succeeded);
        Assert.DoesNotContain("<review-thread>", Assert.Single(reviewer.Prompts));
    }

    [NeedsGitFact]
    public async Task RunAsync_ThirdRound_SendsEveryEarlierRound()
    {
        // #212: a review loop reads as one thread. Round 3's Review is handed the workflow's review
        // and both earlier rounds' fixes and reviews, not only the last review, so a reason the
        // round-1 fix gave for leaving a finding still reaches it two rounds later. Round 3's Fix is
        // handed the rounds before the review it answers, and that review only once.
        using var repository = await TempRepository.NewAsync();
        var baseCommit = await repository.Commits.HeadAsync(repository.Path);
        var run = RunWithALoop(
            repository.Path,
            baseCommit,
            (RunStepOrigin.ReviewLoop, 1),
            (RunStepOrigin.ReviewLoop, 1),
            (RunStepOrigin.ReviewLoop, 2),
            (RunStepOrigin.ReviewLoop, 2),
            (RunStepOrigin.ReviewLoop, 3),
            (RunStepOrigin.ReviewLoop, 3));

        run = await RanAsync(repository, run, 1, ScriptedAgent.Saying("1. Buffer the reads.\nAssumptions: none"));
        run = await RanAsync(repository, run, 2, ScriptedAgent.Editing("src/Reader.cs", "one\n", "Done."));
        run = await RanAsync(repository, run, 3, ScriptedAgent.Saying(
            "REVISE\n\nMust fix:\n1. src/Reader.cs:2 does not buffer.\n2. No test for empty files."));
        run = await RanAsync(repository, run, 4, ScriptedAgent.Saying(
            "1. fixed\n2. not fixed: an empty file never reaches the reader."));
        run = await RanAsync(repository, run, 5, ScriptedAgent.Saying(
            "REVISE\n\nMust fix:\n1. No test for empty files. (again)"));
        run = await RanAsync(repository, run, 6, ScriptedAgent.Saying("1. not fixed: still unreachable."));
        run = await RanAsync(repository, run, 7, ScriptedAgent.Saying(
            "REVISE\n\nMust fix:\n1. The reader leaks its handle."));

        var thirdFixer = ScriptedAgent.Saying("1. fixed");
        run = await RanAsync(repository, run, 8, thirdFixer);

        var thirdReviewer = ScriptedAgent.Saying("PASS\n\nMust fix: none.");
        await RanAsync(repository, run, 9, thirdReviewer);

        var review = Assert.Single(thirdReviewer.Prompts);

        Assert.Contains("<entry step=\"Review, round 0 (the workflow's own)\">", review);
        Assert.Contains("src/Reader.cs:2 does not buffer.", review);
        Assert.Contains("<entry step=\"Fix, round 1\">", review);
        Assert.Equal(1, CountOf("an empty file never reaches the reader.", review));
        Assert.Contains("<entry step=\"Review, round 1\">", review);
        Assert.Contains("<entry step=\"Fix, round 2\">", review);
        Assert.Contains("<entry step=\"Review, round 2\">", review);
        Assert.DoesNotContain("<entry step=\"Fix, round 3\">", review);

        var fix = Assert.Single(thirdFixer.Prompts);

        Assert.Contains("<entry step=\"Review, round 0 (the workflow's own)\">", fix);
        Assert.Contains("an empty file never reaches the reader.", fix);
        Assert.Contains("<entry step=\"Fix, round 2\">", fix);
        Assert.DoesNotContain("<entry step=\"Review, round 2\">", fix);
        Assert.Equal(1, CountOf("The reader leaks its handle.", fix));
    }

    [NeedsGitFact]
    public async Task RunAsync_TwoDecisions_SendsTheOlderDecisionsWordsInTheThread()
    {
        // Only the nearest gate's answer travels as the person's answer. An older decision's words are
        // what the person said then, and reach later rounds inside the thread, once.
        using var repository = await TempRepository.NewAsync();
        var baseCommit = await repository.Commits.HeadAsync(repository.Path);
        var run = (NewRun(repository.Path) with
        {
            BaseCommit = baseCommit,
            Steps = Workflow.NewSteps(Kinds(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Approve,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Approve,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Check,
                RunStepKind.Land)),
        })
            .WithStep(4, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 0 })
            .WithStep(5, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 1 })
            .WithStep(6, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 1 })
            .WithStep(7, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 1 })
            .WithStep(8, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 2 })
            .WithStep(9, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 2 });

        run = await BeforeTheFixAsync(repository, run);
        run = await AnsweredAsync(repository, run, 4, "The first answer: keep the reader.");
        run = await RanAsync(repository, run, 5, ScriptedAgent.Saying("1. fixed"));
        run = await RanAsync(repository, run, 6, ScriptedAgent.Saying(
            "REVISE\n\nMust fix:\n1. src/Reader.cs:2 does not buffer. (again)"));
        run = await AnsweredAsync(repository, run, 7, "The second answer: one more try.");
        run = await RanAsync(repository, run, 8, ScriptedAgent.Saying("1. fixed"));

        var reviewer = ScriptedAgent.Saying("PASS\n\nMust fix: none.");
        await RanAsync(repository, run, 9, reviewer);

        var prompt = Assert.Single(reviewer.Prompts);
        var thread = prompt.IndexOf("<review-thread>", StringComparison.Ordinal);

        Assert.Contains("<entry step=\"Decision after round 0: the person chose Continue with feedback\">", prompt);
        Assert.Equal(1, CountOf("The first answer: keep the reader.", prompt));
        Assert.True(
            prompt.IndexOf("The first answer", StringComparison.Ordinal) > thread,
            "the older decision's words are inside the thread");

        Assert.Contains("<entry step=\"Decision after round 1: the person chose Continue with feedback\">", prompt);
        Assert.Equal(1, CountOf("The second answer: one more try.", prompt));
        Assert.True(
            prompt.IndexOf("The second answer", StringComparison.Ordinal) < thread,
            "the nearest decision's words travel as the person's answer, before the thread");
    }

    [NeedsGitFact]
    public async Task RunAsync_DecisionWithNoStoredChoice_NamesNoChoiceInTheThread()
    {
        // A decision sealed before its choice was written (#194) has none to read back, and the
        // reviewer must not be told the person chose Continue with feedback.
        using var repository = await TempRepository.NewAsync();
        var baseCommit = await repository.Commits.HeadAsync(repository.Path);
        var run = (NewRun(repository.Path) with
        {
            BaseCommit = baseCommit,
            Steps = Workflow.NewSteps(Kinds(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Approve,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Check,
                RunStepKind.Land)),
        })
            .WithStep(4, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 0 })
            .WithStep(5, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 1 })
            .WithStep(6, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 1 });

        run = await BeforeTheFixAsync(repository, run);
        run = await AnsweredAsync(repository, run, 4, "Keep the reader.", choice: null);
        run = await RanAsync(repository, run, 5, ScriptedAgent.Saying("1. fixed"));

        var reviewer = ScriptedAgent.Saying("PASS\n\nMust fix: none.");
        await RanAsync(repository, run, 6, reviewer);

        var prompt = Assert.Single(reviewer.Prompts);

        Assert.Contains("<entry step=\"Decision after round 0\">", prompt);
        Assert.DoesNotContain("Decision after round 0: the person chose", prompt);
    }

    [NeedsGitFact]
    public async Task RunAsync_FixAfterAFlaggedFix_SendsTheFlaggedFixInItsThread()
    {
        // A Fix that raised a flag and was answered with Continue with feedback is skipped when the
        // next Fix finds the review it answers, but what it said is not lost: it is in the thread,
        // beside the decision, and the review it skipped to is handed once, as the review.
        using var repository = await TempRepository.NewAsync();
        var baseCommit = await repository.Commits.HeadAsync(repository.Path);
        var run = (NewRun(repository.Path) with
        {
            BaseCommit = baseCommit,
            Steps = Workflow.NewSteps(Kinds(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Edit,
                RunStepKind.Approve,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Check,
                RunStepKind.Land)),
        })
            .WithStep(4, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 1 })
            .WithStep(5, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 1 })
            .WithStep(6, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 2 })
            .WithStep(7, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 2 });

        run = await BeforeTheFixAsync(repository, run);
        run = await RanAsync(repository, run, 4, ScriptedAgent.Saying(
            "FLAG: test-contract: may I change the promised test?"));
        run = await AnsweredAsync(repository, run, 5, "Leave the test alone.");

        var fixer = ScriptedAgent.Saying("1. not fixed: the person said to leave it.");
        await RanAsync(repository, run, 6, fixer);

        var prompt = Assert.Single(fixer.Prompts);

        Assert.Contains("<entry step=\"Fix, round 1\">", prompt);
        Assert.Contains("may I change the promised test?", prompt);
        Assert.Contains("<entry step=\"Decision after round 1: the person chose Continue with feedback\">", prompt);
        Assert.DoesNotContain("<entry step=\"Review, round 0 (the workflow's own)\">", prompt);
        Assert.Equal(1, CountOf("src/Reader.cs:2 does not buffer.", prompt));
        Assert.True(
            prompt.IndexOf("<review-thread>", StringComparison.Ordinal)
                < prompt.IndexOf("<review>", StringComparison.Ordinal),
            "the thread sits before the review the fix answers");
    }

    [NeedsGitFact]
    public async Task RunAsync_ThreadEntryWithoutWords_SaysWhyAndLogsALostFile()
    {
        // Reading never blocks a step, and an entry is never presented as silence it was not. A
        // step that sealed no commit left no words; an agent's file missing from its commit is a
        // lost file, named and logged; a person who answered with nothing gave no words.
        using var repository = await TempRepository.NewAsync();
        var baseCommit = await repository.Commits.HeadAsync(repository.Path);
        var run = (NewRun(repository.Path) with
        {
            BaseCommit = baseCommit,
            Steps = Workflow.NewSteps(Kinds(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Approve,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Check,
                RunStepKind.Land)),
        })
            .WithStep(4, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 0 })
            .WithStep(5, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 1 })
            .WithStep(6, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 1 })
            .WithStep(7, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 2 })
            .WithStep(8, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 2 });

        run = await BeforeTheFixAsync(repository, run);
        run = await AnsweredAsync(repository, run, 4, "");
        run = await RanAsync(repository, run, 5, ScriptedAgent.Saying("1. fixed, said by the lost file"));
        run = await RanAsync(repository, run, 6, ScriptedAgent.Saying(
            "REVISE\n\nMust fix:\n1. Said by the review that sealed nothing."));
        run = await RanAsync(repository, run, 7, ScriptedAgent.Saying("1. fixed"));
        run = run.WithStep(6, step => step with { Commit = null });

        var log = new RecordingLogger<AgentStepRunner>();
        var reviewer = ScriptedAgent.Saying("PASS\n\nMust fix: none.");

        var reviewed = await new AgentStepRunner(
            new TestAgentRegistry(reviewer),
            new CommitsThatLoseAFile(repository.Commits, StepFiles.PathOf(run, 5, run.Steps[5])),
            Record,
            new RunEventHub(),
            log).RunAsync(run, 8, Brief);

        Assert.True(reviewed.Succeeded);

        var prompt = Assert.Single(reviewer.Prompts);

        Assert.Contains("(The person gave no words.)", prompt);
        Assert.Contains("(Its words could not be read.)", prompt);
        Assert.DoesNotContain("said by the lost file", prompt);
        Assert.Contains("(This step left no words.)", prompt);
        Assert.DoesNotContain("Said by the review that sealed nothing.", prompt);

        Assert.Contains(log.Entries, entry =>
            entry.Level == LogLevel.Warning && entry.Message.Contains("for the review thread"));
    }

    [NeedsGitFact]
    public async Task RunAsync_ThreadEntryThatCannotBeRead_SaysSoAndRunsWithoutIt()
    {
        // A read that fails outright, not one that comes back empty, still never blocks a step:
        // the decision's words are named as unreadable, logged, and the review runs on.
        using var repository = await TempRepository.NewAsync();
        var baseCommit = await repository.Commits.HeadAsync(repository.Path);
        var run = (NewRun(repository.Path) with
        {
            BaseCommit = baseCommit,
            Steps = Workflow.NewSteps(Kinds(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Approve,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Check,
                RunStepKind.Land)),
        })
            .WithStep(4, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 0 })
            .WithStep(5, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 1 })
            .WithStep(6, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 1 })
            .WithStep(7, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 2 })
            .WithStep(8, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 2 });

        run = await BeforeTheFixAsync(repository, run);
        run = await AnsweredAsync(repository, run, 4, "Keep the old reader.");
        run = await RanAsync(repository, run, 5, ScriptedAgent.Saying("1. fixed"));
        run = await RanAsync(repository, run, 6, ScriptedAgent.Saying(
            "REVISE\n\nMust fix:\n1. src/Reader.cs:3 still allocates."));
        run = await RanAsync(repository, run, 7, ScriptedAgent.Saying("1. fixed"));

        var log = new RecordingLogger<AgentStepRunner>();
        var reviewer = ScriptedAgent.Saying("PASS\n\nMust fix: none.");

        var reviewed = await new AgentStepRunner(
            new TestAgentRegistry(reviewer),
            new CommitsThatCannotReadAnswers(repository.Commits),
            Record,
            new RunEventHub(),
            log).RunAsync(run, 8, Brief);

        Assert.True(reviewed.Succeeded);

        var prompt = Assert.Single(reviewer.Prompts);

        Assert.Contains("Decision after round 0: the person chose Continue with feedback", prompt);
        Assert.Contains("(Its words could not be read.)", prompt);
        Assert.DoesNotContain("Keep the old reader.", prompt);
        Assert.Contains("src/Reader.cs:3 still allocates.", prompt);

        Assert.Contains(log.Entries, entry =>
            entry.Level == LogLevel.Warning && entry.Message.Contains("for the review thread"));
    }

    [NeedsGitFact]
    public async Task RunAsync_FirstRoundFix_SendsNoThread()
    {
        // The loop's first Fix answers the only review there is, which it is already handed, so its
        // prompt is exactly the one it was before the thread existed.
        using var repository = await TempRepository.NewAsync();
        var baseCommit = await repository.Commits.HeadAsync(repository.Path);
        var run = RunWithALoop(repository.Path, baseCommit, (RunStepOrigin.ReviewLoop, 1));

        var reviewed = await BeforeTheFixAsync(repository, run);

        var fixer = ScriptedAgent.Saying("1. fixed\nAssumptions: none");
        await Runner(repository, fixer).RunAsync(reviewed, 4, Brief);

        Assert.Equal(
            AgentPrompts.Fix(
                Brief,
                "1. Buffer the reads.\nAssumptions: none",
                "REVISE\n\nMust fix:\n1. src/Reader.cs:2 does not buffer."),
            Assert.Single(fixer.Prompts));
    }

    [NeedsGitFact]
    public async Task RunAsync_AfterADecision_SendsTheDecisionsChoice()
    {
        // A person's Continue with feedback reaches every later round, not only the step directly
        // after it. Its words are handed once, as the person's answer; the thread says where it fell.
        // The round-1 Fix directly after the decision has nothing else earlier to read, so it is
        // handed no thread at all: a thread of only that pointer would say nothing new.
        using var repository = await TempRepository.NewAsync();
        var baseCommit = await repository.Commits.HeadAsync(repository.Path);
        var run = (NewRun(repository.Path) with
        {
            BaseCommit = baseCommit,
            Steps = Workflow.NewSteps(Kinds(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Approve,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Check,
                RunStepKind.Land)),
        })
            .WithStep(4, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 0 })
            .WithStep(5, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 1 })
            .WithStep(6, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 1 });

        var reviewed = await BeforeTheFixAsync(repository, run);
        var answer = "Keep going; the empty-file test can wait.";
        var decided = await AnsweredAsync(repository, reviewed, 4, answer);

        var fixer = ScriptedAgent.Saying("1. fixed\nAssumptions: none");
        var fixedResult = await Runner(repository, fixer).RunAsync(decided, 5, Brief);

        Assert.Equal(
            AgentPrompts.Fix(
                Brief,
                "1. Buffer the reads.\nAssumptions: none",
                "REVISE\n\nMust fix:\n1. src/Reader.cs:2 does not buffer.",
                answer),
            Assert.Single(fixer.Prompts));

        var reviewer = ScriptedAgent.Saying("PASS\n\nMust fix: none.");
        await Runner(repository, reviewer).RunAsync(After(decided, (5, fixedResult)), 6, Brief);

        var prompt = Assert.Single(reviewer.Prompts);

        Assert.Contains("<entry step=\"Decision after round 0: the person chose Continue with feedback\">", prompt);
        Assert.Contains("(Handed to you above, as the person's answer.)", prompt);
        Assert.Equal(1, CountOf(answer, prompt));
    }

    [NeedsGitFact]
    public async Task RunAsync_AfterAWordlessDecision_SendsTheFirstFixNoThread()
    {
        // Continue with feedback sent with no words leaves no answer to hand on, and the decision alone
        // says nothing the round-1 Fix needs: it is running, so the person continued. It keeps the
        // first round's prompt rather than a thread of one empty decision.
        using var repository = await TempRepository.NewAsync();
        var baseCommit = await repository.Commits.HeadAsync(repository.Path);
        var run = (NewRun(repository.Path) with
        {
            BaseCommit = baseCommit,
            Steps = Workflow.NewSteps(Kinds(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Approve,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Check,
                RunStepKind.Land)),
        })
            .WithStep(4, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 0 })
            .WithStep(5, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 1 })
            .WithStep(6, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 1 });

        var reviewed = await BeforeTheFixAsync(repository, run);
        var decided = await AnsweredAsync(repository, reviewed, 4, "");

        var fixer = ScriptedAgent.Saying("1. fixed\nAssumptions: none");
        await Runner(repository, fixer).RunAsync(decided, 5, Brief);

        Assert.Equal(
            AgentPrompts.Fix(
                Brief,
                "1. Buffer the reads.\nAssumptions: none",
                "REVISE\n\nMust fix:\n1. src/Reader.cs:2 does not buffer."),
            Assert.Single(fixer.Prompts));
    }

    [NeedsGitFact]
    public async Task RunAsync_SecondLoop_StartsAThreadOfItsOwn()
    {
        // A Review the workflow wrote ends the walk back, so a second review loop down a list a
        // person wrote is not handed the first loop's rounds.
        using var repository = await TempRepository.NewAsync();
        var baseCommit = await repository.Commits.HeadAsync(repository.Path);
        var run = (NewRun(repository.Path) with
        {
            BaseCommit = baseCommit,
            Steps = Workflow.NewSteps(Kinds(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Review,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Check,
                RunStepKind.Land)),
        })
            .WithStep(5, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 1 })
            .WithStep(6, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 1 });

        var reviewed = await BeforeTheFixAsync(repository, run);

        var second = ScriptedAgent.Saying("REVISE\n\nMust fix:\n1. The second loop's finding.");
        var secondReview = await Runner(repository, second).RunAsync(reviewed, 4, Brief);

        var fixer = ScriptedAgent.Saying("1. fixed");
        var fixedResult = await Runner(repository, fixer).RunAsync(After(reviewed, (4, secondReview)), 5, Brief);

        var reviewer = ScriptedAgent.Saying("PASS\n\nMust fix: none.");
        await Runner(repository, reviewer).RunAsync(After(reviewed, (4, secondReview), (5, fixedResult)), 6, Brief);

        var prompt = Assert.Single(reviewer.Prompts);

        Assert.Contains("<entry step=\"Review, round 0 (the workflow's own)\">", prompt);
        Assert.Contains("The second loop's finding.", prompt);
        Assert.DoesNotContain("src/Reader.cs:2 does not buffer.", prompt);
    }

    [NeedsGitFact]
    public async Task RunAsync_EditAfterApprove_SendsThePersonsAnswerBesideThePlan()
    {
        // The card's own Done when: a Plan → Approve → Edit list, an answer that says something the
        // plan does not, and the edit's agent handed the person's words beside the plan rather than
        // in its place. Both are read out of the commits that sealed them.
        using var repository = await TempRepository.NewAsync();
        var run = RunWithAGate(repository.Path);

        var planner = ScriptedAgent.Saying("1. Buffer the reads.\nAssumptions: none");
        var planned = await Runner(repository, planner).RunAsync(run, 1, Brief);

        Assert.True(planned.Succeeded);

        var answer = "Do not buffer. The files are tiny; keep the old reader.";
        var approved = await AnsweredAsync(repository, After(run, (1, planned)), 2, answer);

        var editor = ScriptedAgent.Editing("src/Reader.cs", "one\n", "Done.");
        var edited = await Runner(repository, editor).RunAsync(approved, 3, Brief);

        Assert.True(edited.Succeeded);

        var prompt = Assert.Single(editor.Prompts);

        Assert.Equal(AgentPrompts.Edit(Brief, "1. Buffer the reads.\nAssumptions: none", answer), prompt);
        Assert.Contains("1. Buffer the reads.", prompt);
        Assert.Contains(answer, prompt);
    }

    [NeedsGitFact]
    public async Task RunAsync_TwoGatesBefore_SendsOnlyTheNearestAnswer()
    {
        // The answer reaches every later agent step, not only the one directly after the gate, and
        // it is the nearest gate's alone: an older answer the person has since followed with
        // another is not their latest word, and stacking the two would leave the agent to choose.
        using var repository = await TempRepository.NewAsync();
        var run = RunWithTwoGates(repository.Path);

        var planner = ScriptedAgent.Saying("1. Buffer the reads.\nAssumptions: none");
        var planned = await Runner(repository, planner).RunAsync(run, 1, Brief);
        var first = await AnsweredAsync(repository, After(run, (1, planned)), 2, "The first answer.");

        var editor = ScriptedAgent.Editing("src/Reader.cs", "one\n", "Done.");
        var edited = await Runner(repository, editor).RunAsync(first, 3, Brief);
        var second = await AnsweredAsync(repository, After(first, (3, edited)), 4, "The second answer.");

        var reeditor = ScriptedAgent.Editing("src/Reader.cs", "one\ntwo\n", "Done again.");
        var reedited = await Runner(repository, reeditor).RunAsync(second, 5, Brief);

        Assert.True(reedited.Succeeded);

        var checker = ScriptedAgent.Saying("PASS\ndotnet test");
        var checkedResult = await Runner(repository, checker).RunAsync(After(second, (5, reedited)), 6, Brief);

        Assert.True(checkedResult.Succeeded);

        var prompt = Assert.Single(checker.Prompts);

        Assert.Contains("The second answer.", prompt);
        Assert.DoesNotContain("The first answer.", prompt);
    }

    [NeedsGitFact]
    public async Task RunAsync_FixAfterReviewWithAGateBefore_SendsTheAnswer()
    {
        // PromptAsync builds a Fix after a Review in a return of its own, so the answer has to be
        // passed there too. This is the review loop's Decide: a gate between a Review and
        // its Fix.
        using var repository = await TempRepository.NewAsync();
        var baseCommit = await repository.Commits.HeadAsync(repository.Path);
        var run = NewRun(repository.Path) with
        {
            BaseCommit = baseCommit,
            Steps = Workflow.NewSteps(Kinds(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Approve,
                RunStepKind.Edit,
                RunStepKind.Check,
                RunStepKind.Land)),
        };

        var reviewed = await BeforeTheFixAsync(repository, run);
        var answer = "Leave finding 1; the files are tiny.";
        var decided = await AnsweredAsync(repository, reviewed, 4, answer);

        var fixer = ScriptedAgent.Saying("1. not fixed: the person said to leave it.\nAssumptions: none");
        await Runner(repository, fixer).RunAsync(decided, 5, Brief);

        Assert.Equal(
            AgentPrompts.Fix(
                Brief,
                "1. Buffer the reads.\nAssumptions: none",
                "REVISE\n\nMust fix:\n1. src/Reader.cs:2 does not buffer.",
                answer),
            Assert.Single(fixer.Prompts));
    }

    [NeedsGitFact]
    public async Task RunAsync_FixAfterAFixThatFlagged_SendsTheFixPrompt()
    {
        // A Fix that raised a flag and was answered with Continue with feedback has the new Fix
        // inserted after it, so the nearest earlier agent step is the flagging Fix — itself an Edit —
        // rather than the Review. The new Fix must still answer the Review: it is handed the Review's
        // Must fix findings, not the flagging Fix's words, and it is judged as a fix that may change
        // nothing.
        using var repository = await TempRepository.NewAsync();
        var baseCommit = await repository.Commits.HeadAsync(repository.Path);
        var run = NewRun(repository.Path) with
        {
            BaseCommit = baseCommit,
            Steps = Workflow.NewSteps(Kinds(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Edit,
                RunStepKind.Approve,
                RunStepKind.Edit,
                RunStepKind.Check,
                RunStepKind.Land)),
        };

        run = run.WithStep(4, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 1 });

        var planner = ScriptedAgent.Saying("1. Buffer the reads.\nAssumptions: none");
        var planned = await Runner(repository, planner).RunAsync(run, 1, Brief);

        var editor = ScriptedAgent.Editing("src/Reader.cs", "one\n", "Done.");
        var edited = await Runner(repository, editor).RunAsync(After(run, (1, planned)), 2, Brief);

        var reviewer = ScriptedAgent.Saying("REVISE\n\nMust fix:\n1. src/Reader.cs:2 does not buffer.");
        var reviewed = await Runner(repository, reviewer).RunAsync(
            After(run, (1, planned), (2, edited)), 3, Brief);

        var flagger = ScriptedAgent.Saying("FLAG: test-contract: may I change the promised test?");
        var flagged = await Runner(repository, flagger).RunAsync(
            After(run, (1, planned), (2, edited), (3, reviewed)), 4, Brief);

        var review = "REVISE\n\nMust fix:\n1. src/Reader.cs:2 does not buffer.";
        var answer = "Leave the test alone.";
        var decided = await AnsweredAsync(
            repository, After(run, (1, planned), (2, edited), (3, reviewed), (4, flagged)), 5, answer);

        var fixer = ScriptedAgent.Saying("1. not fixed: the person said to leave it.\nAssumptions: none");
        await Runner(repository, fixer).RunAsync(decided, 6, Brief);

        Assert.Equal(
            AgentPrompts.Fix(Brief, "1. Buffer the reads.\nAssumptions: none", review, answer),
            Assert.Single(fixer.Prompts));
    }

    [NeedsGitFact]
    public async Task RunAsync_EditAfterAWorkflowEdit_SendsTheEarlierEditsWords()
    {
        // A workflow Edit that follows an earlier workflow Edit, with no Review or Check between
        // them, is handed that earlier Edit's words as its previous rather than walking past it to
        // the Plan. Only an Edit a loop added is skipped; a workflow Edit is the step before this
        // one whatever its kind.
        using var repository = await TempRepository.NewAsync();
        var run = NewRun(repository.Path) with
        {
            Steps = Workflow.NewSteps(Kinds(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Edit,
                RunStepKind.Check,
                RunStepKind.Land)),
        };

        var planner = ScriptedAgent.Saying("1. Buffer the reads.\nAssumptions: none");
        var planned = await Runner(repository, planner).RunAsync(run, 1, Brief);

        var first = ScriptedAgent.Editing("src/Reader.cs", "one\n", "Changed the reader once.");
        var firstEdit = await Runner(repository, first).RunAsync(After(run, (1, planned)), 2, Brief);

        var second = ScriptedAgent.Editing("src/Reader.cs", "one\ntwo\n", "Changed the reader twice.");
        await Runner(repository, second).RunAsync(After(run, (1, planned), (2, firstEdit)), 3, Brief);

        var prompt = Assert.Single(second.Prompts);

        Assert.Equal(AgentPrompts.Edit(Brief, "Changed the reader once."), prompt);
        Assert.Contains("Changed the reader once.", prompt);
        Assert.DoesNotContain("1. Buffer the reads.", prompt);
    }

    [NeedsGitFact]
    public async Task RunAsync_WorkflowEditAfterAnEdit_SendsTheEditPrompt()
    {
        // A workflow Edit directly after a Review answers it. The workflow Edit after that one is an
        // ordinary Edit again, even when the first is named Fix: the name decides nothing. So it is
        // handed the first Edit's words and the edit prompt, and judged as an Edit, which must change
        // something (#183 §4).
        using var repository = await TempRepository.NewAsync();
        var baseCommit = await repository.Commits.HeadAsync(repository.Path);
        var run = NewRun(repository.Path) with
        {
            BaseCommit = baseCommit,
            Steps = Workflow.NewSteps(Kinds(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Edit,
                RunStepKind.Edit,
                RunStepKind.Check,
                RunStepKind.Land)),
        };

        run = run.WithStep(4, step => step with { Name = "Fix" });

        var planner = ScriptedAgent.Saying("1. Buffer the reads.\nAssumptions: none");
        var planned = await Runner(repository, planner).RunAsync(run, 1, Brief);

        var editor = ScriptedAgent.Editing("src/Reader.cs", "one\n", "Done.");
        var edited = await Runner(repository, editor).RunAsync(After(run, (1, planned)), 2, Brief);

        var reviewer = ScriptedAgent.Saying("REVISE\n\nMust fix:\n1. src/Reader.cs:2 does not buffer.");
        var reviewed = await Runner(repository, reviewer).RunAsync(
            After(run, (1, planned), (2, edited)), 3, Brief);

        var fix = ScriptedAgent.Editing("src/Reader.cs", "one\ntwo\n", "Buffered the reader.");
        var fixedResult = await Runner(repository, fix).RunAsync(
            After(run, (1, planned), (2, edited), (3, reviewed)), 4, Brief);

        var idle = ScriptedAgent.Saying("Nothing to change.");
        var result = await Runner(repository, idle).RunAsync(
            After(run, (1, planned), (2, edited), (3, reviewed), (4, fixedResult)), 5, Brief);

        Assert.Equal(AgentPrompts.Edit(Brief, "Buffered the reader."), Assert.Single(idle.Prompts));
        Assert.False(result.Succeeded);
        Assert.Contains("changed no files", result.Detail);
    }

    [NeedsGitFact]
    public async Task RunAsync_ReviewWithAGateBefore_SendsTheAnswer()
    {
        // A Review is built in a return of its own as well.
        using var repository = await TempRepository.NewAsync();
        var baseCommit = await repository.Commits.HeadAsync(repository.Path);
        var run = NewRun(repository.Path) with
        {
            BaseCommit = baseCommit,
            Steps = Workflow.NewSteps(Kinds(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Approve,
                RunStepKind.Review,
                RunStepKind.Check,
                RunStepKind.Land)),
        };

        var planner = ScriptedAgent.Saying("1. Buffer the reads.\nAssumptions: none");
        var planned = await Runner(repository, planner).RunAsync(run, 1, Brief);

        var editor = ScriptedAgent.Editing("src/Reader.cs", "one\n", "Done.");
        var edited = await Runner(repository, editor).RunAsync(After(run, (1, planned)), 2, Brief);

        var answer = "Unbuffered is what I asked for.";
        var approved = await AnsweredAsync(repository, After(run, (1, planned), (2, edited)), 3, answer);

        var reviewer = ScriptedAgent.Saying("PASS\n\nMust fix: none.");
        await Runner(repository, reviewer).RunAsync(approved, 4, Brief);

        var prompt = Assert.Single(reviewer.Prompts);

        Assert.Contains($"<person-answer>\n{answer}\n</person-answer>", prompt.Replace("\r\n", "\n"));
        Assert.Contains("judge the change against the person's answer", prompt);
    }

    [NeedsGitFact]
    public async Task RunAsync_FixAfterCheckWithAGateBefore_SendsTheAnswerAsContext()
    {
        // The Check loop's Fix is the third return of its own. It is handed the answer given at a
        // gate before the Edit, as context only, since nobody reviews what it changes.
        using var repository = await TempRepository.NewAsync();
        var baseCommit = await repository.Commits.HeadAsync(repository.Path);
        var run = NewRun(repository.Path) with
        {
            BaseCommit = baseCommit,
            Steps = Workflow.NewSteps(Kinds(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Approve,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Check,
                RunStepKind.Edit,
                RunStepKind.Land)),
        };

        var planner = ScriptedAgent.Saying("1. Buffer the reads.\nAssumptions: none");
        var planned = await Runner(repository, planner).RunAsync(run, 1, Brief);

        var answer = "Also rename the reader.";
        var approved = await AnsweredAsync(repository, After(run, (1, planned)), 2, answer);

        var editor = ScriptedAgent.Editing("src/Reader.cs", "one\n", "Done.");
        var edited = await Runner(repository, editor).RunAsync(approved, 3, Brief);

        var reviewer = ScriptedAgent.Saying("PASS\n\nMust fix: none.");
        var reviewed = await Runner(repository, reviewer).RunAsync(After(approved, (3, edited)), 4, Brief);

        var checkReply = "FAIL\nReaderTests fails.";
        var checker = ScriptedAgent.Saying(checkReply);
        var checkedResult = await Runner(repository, checker).RunAsync(
            After(approved, (3, edited), (4, reviewed)), 5, Brief);

        var fixer = ScriptedAgent.Editing("src/Reader.cs", "one\ntwo\n", "Fixed the test.");
        await Runner(repository, fixer).RunAsync(
            After(approved, (3, edited), (4, reviewed), (5, checkedResult)), 6, Brief);

        var prompt = Assert.Single(fixer.Prompts);

        Assert.Equal(AgentPrompts.FixAfterCheck(Brief, checkReply, answer), prompt);
        Assert.Contains("It does not widen what this step may change", prompt);
    }

    [NeedsGitFact]
    public async Task RunAsync_AnswerCannotBeRead_LogsAndRunsWithoutIt()
    {
        // Reading never blocks a step. An answer that cannot be read is a warning in the log, and
        // the step runs on the plan alone rather than failing over words it was only being handed.
        using var repository = await TempRepository.NewAsync();
        var run = RunWithAGate(repository.Path);

        var planner = ScriptedAgent.Saying("1. Buffer the reads.\nAssumptions: none");
        var planned = await Runner(repository, planner).RunAsync(run, 1, Brief);
        var approved = await AnsweredAsync(repository, After(run, (1, planned)), 2, "Keep the old reader.");

        var log = new RecordingLogger<AgentStepRunner>();
        var editor = ScriptedAgent.Editing("src/Reader.cs", "one\n", "Done.");

        var runner = new AgentStepRunner(
            new TestAgentRegistry(editor),
            new CommitsThatCannotReadAnswers(repository.Commits),
            Record,
            new RunEventHub(),
            log);

        var edited = await runner.RunAsync(approved, 3, Brief);

        Assert.True(edited.Succeeded);
        Assert.Equal(
            AgentPrompts.Edit(Brief, "1. Buffer the reads.\nAssumptions: none"),
            Assert.Single(editor.Prompts));

        Assert.Contains(log.Entries, entry =>
            entry.Level == LogLevel.Warning && entry.Message.Contains("could not read the answer"));
    }

    /// <summary>A run with a gate between its Plan and its Edit: Approve at 2, Edit at 3.</summary>
    private static Run RunWithAGate(string? directory) =>
        NewRun(directory) with
        {
            Steps = Workflow.NewSteps(Kinds(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Approve,
                RunStepKind.Edit,
                RunStepKind.Check,
                RunStepKind.Land)),
        };

    /// <summary>
    /// A run with two gates, at 2 and 4, and a Check at 6 that is not directly after either.
    /// </summary>
    private static Run RunWithTwoGates(string? directory) =>
        NewRun(directory) with
        {
            Steps = Workflow.NewSteps(Kinds(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Approve,
                RunStepKind.Edit,
                RunStepKind.Approve,
                RunStepKind.Edit,
                RunStepKind.Check,
                RunStepKind.Land)),
        };

    /// <summary>
    /// The run with a person's answer sealed at a gate, marked the way the coordinator marks an
    /// answered gate before it carries on.
    /// </summary>
    private static async Task<Run> AnsweredAsync(
        TempRepository repository,
        Run run,
        int position,
        string words,
        DecideAnswer? choice = DecideAnswer.ContinueWithFeedback)
    {
        var answered = await new PersonStepRunner(repository.Commits, Record, NullLogger<PersonStepRunner>.Instance)
            .AnswerAsync(run, position, words);

        Assert.True(answered.Succeeded);

        return run
            .Succeeded(position, answered.Detail)
            .Recording(position, answered.Commit, sessionId: null)
            .WithStep(position, step => step with { Decision = LoopRules.IsDecision(step) ? choice : null });
    }

    /// <summary>
    /// A run whose list puts an Edit directly after a Review, at position 4.
    /// </summary>
    private static Run RunWithAFix(string? directory, string? baseCommit = null) =>
        NewRun(directory) with
        {
            BaseCommit = baseCommit,
            Steps = Workflow.NewSteps(Kinds(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Edit,
                RunStepKind.Check,
                RunStepKind.Land)),
        };

    /// <summary>A run whose Review is followed by a Check and only then by an Edit, at position 5.</summary>
    private static Run RunWithAReviewCheckThenEdit(string? directory, string? baseCommit = null) =>
        NewRun(directory) with
        {
            BaseCommit = baseCommit,
            Steps = Workflow.NewSteps(Kinds(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Check,
                RunStepKind.Edit,
                RunStepKind.Land)),
        };

    /// <summary>A run whose second Review directly follows the first, at position 4.</summary>
    private static Run RunWithTwoReviews(string? directory, string? baseCommit = null) =>
        NewRun(directory) with
        {
            BaseCommit = baseCommit,
            Steps = Workflow.NewSteps(Kinds(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Review,
                RunStepKind.Check,
                RunStepKind.Land)),
        };

    /// <summary>
    /// A run whose workflow Review at 3 is followed by the review loop's steps, alternating Fix and
    /// Review from 4, each with the origin and round given, then Check and Land.
    /// </summary>
    private static Run RunWithALoop(
        string? directory,
        string? baseCommit,
        params (RunStepOrigin Origin, int Round)[] loop)
    {
        var kinds = new List<RunStepKind>
        {
            RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Edit, RunStepKind.Review,
        };

        kinds.AddRange(loop.Select((_, index) => index % 2 == 0 ? RunStepKind.Edit : RunStepKind.Review));
        kinds.Add(RunStepKind.Check);
        kinds.Add(RunStepKind.Land);

        var run = NewRun(directory) with { BaseCommit = baseCommit, Steps = Workflow.NewSteps(Kinds([.. kinds])) };

        for (var index = 0; index < loop.Length; index++)
        {
            var (origin, round) = loop[index];

            run = run.WithStep(4 + index, step => step with { Origin = origin, Round = round });
        }

        return run;
    }

    /// <summary>The run with one more agent step run and recorded; the step must succeed.</summary>
    private static async Task<Run> RanAsync(
        TempRepository repository,
        Run run,
        int position,
        IAgentHarness agent)
    {
        var result = await Runner(repository, agent).RunAsync(run, position, Brief);

        Assert.True(result.Succeeded, result.Detail);

        return After(run, (position, result));
    }

    /// <summary>How many times some text appears in a prompt.</summary>
    private static int CountOf(string text, string prompt)
    {
        var count = 0;

        for (var at = prompt.IndexOf(text, StringComparison.Ordinal);
            at >= 0;
            at = prompt.IndexOf(text, at + 1, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }

    /// <summary>A run whose second Review follows the Fix that answered the first, at position 5.</summary>
    private static Run RunWithTwoRounds(string? directory, string? baseCommit = null) =>
        NewRun(directory) with
        {
            BaseCommit = baseCommit,
            Steps = Workflow.NewSteps(Kinds(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Check,
                RunStepKind.Land)),
        };

    /// <summary>
    /// A run walked through a plan, a change and a review, so the Edit at position 4 has both the
    /// plan and the review to be handed.
    /// </summary>
    private static async Task<Run> BeforeTheFixAsync(TempRepository repository, Run run)
    {
        var planner = ScriptedAgent.Saying("1. Buffer the reads.\nAssumptions: none");
        var planned = await Runner(repository, planner).RunAsync(run, 1, Brief);

        Assert.True(planned.Succeeded);

        var editor = ScriptedAgent.Editing("src/Reader.cs", "one\n", "Done.");
        var edited = await Runner(repository, editor).RunAsync(After(run, (1, planned)), 2, Brief);

        Assert.True(edited.Succeeded);

        var reviewer = ScriptedAgent.Saying("REVISE\n\nMust fix:\n1. src/Reader.cs:2 does not buffer.");
        var reviewed = await Runner(repository, reviewer).RunAsync(
            After(run, (1, planned), (2, edited)), 3, Brief);

        Assert.True(reviewed.Succeeded);

        return After(run, (1, planned), (2, edited), (3, reviewed));
    }

    /// <summary>
    /// A run from <see cref="RunWithAReviewCheckThenEdit"/> walked through a plan, a change, a
    /// clean review and a check that gave the reply scripted, so the Edit at position 5 has that
    /// check's words to be handed.
    /// </summary>
    /// <remarks>
    /// The check is marked succeeded whatever it said. The coordinator records a Check that goes
    /// round the Check loop as fix requested, but the step after it is handed the same words either way:
    /// the lookup reads commits, not states.
    /// </remarks>
    private static async Task<Run> BeforeTheCheckFixAsync(TempRepository repository, Run run, string checkReply)
    {
        var planner = ScriptedAgent.Saying("1. Buffer the reads.\nAssumptions: none");
        var planned = await Runner(repository, planner).RunAsync(run, 1, Brief);

        var editor = ScriptedAgent.Editing("src/Reader.cs", "one\n", "Done.");
        var edited = await Runner(repository, editor).RunAsync(After(run, (1, planned)), 2, Brief);

        var reviewer = ScriptedAgent.Saying("PASS\n\nMust fix: none.");
        var reviewed = await Runner(repository, reviewer).RunAsync(After(run, (1, planned), (2, edited)), 3, Brief);

        var checker = ScriptedAgent.Saying(checkReply);
        var checkedResult = await Runner(repository, checker).RunAsync(
            After(run, (1, planned), (2, edited), (3, reviewed)), 4, Brief);

        Assert.NotNull(checkedResult.Commit);

        return After(run, (1, planned), (2, edited), (3, reviewed), (4, checkedResult));
    }

    /// <summary>
    /// The run with each result marked at its position and its commit recorded, the way the
    /// coordinator hands a run to the next step.
    /// </summary>
    /// <remarks>
    /// What the step ran with travels too. A step's file name carries the model it ran with, so a
    /// run handed on without that fact makes the next step compute a different name and find
    /// nothing — the tests would pass only while no step names a model.
    /// </remarks>
    private static Run After(Run run, params (int Position, AgentStepResult Result)[] ran)
    {
        foreach (var (position, result) in ran)
        {
            run = run
                .Succeeded(position, result.Detail)
                .Recording(position, result.Commit, result.SessionId, result.RanWith);
        }

        return run;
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
        var understood = await runner.RunAsync(run, 1, brief);

        Assert.True(understood.Succeeded, understood.Detail);
        Assert.NotNull(understood.Commit);

        // The plan is readable where the next step will look for it, named with what this agent
        // announced it ran with.
        Assert.NotEmpty(await repository.Commits.FileAsync(
            repository.Path,
            understood.Commit!,
            StepFiles.PathOf(run, 1, run.Steps[1] with { RanWith = understood.RanWith })));

        var afterPlanning = await repository.TrailersOfHeadAsync();

        Assert.Equal("plan", afterPlanning["Step"]);
        Assert.Equal("succeeded", afterPlanning["Outcome"]);
        Assert.StartsWith("claude-code ", afterPlanning["Agent"]);

        // 2. Change — the edits the card asked for, handed the plan step's file the way the
        // coordinator hands it on: the run carries that step's commit, not the words.
        var afterPlan = run
            .Succeeded(1, understood.Detail)
            .Recording(1, understood.Commit, understood.SessionId);

        var changed = await runner.RunAsync(afterPlan, 2, brief);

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
        var afterEdit = afterPlan
            .Succeeded(2, changed.Detail)
            .Recording(2, changed.Commit, changed.SessionId);

        var checkd = await runner.RunAsync(afterEdit, 3, brief);

        Assert.NotNull(checkd.Commit);
        Assert.NotEmpty(checkd.Detail);
        Assert.Equal("check", (await repository.TrailersOfHeadAsync())["Step"]);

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
                Performer = Workflow.PerformerOf(kind),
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

    /// <summary>Commits that work until a step tries to write one, where git cannot be started.</summary>
    /// <remarks>
    /// The only way to reach a step whose commit could not be written: a real repository cannot be
    /// made to fail a commit on demand, and everything else is delegated so the step gets all the
    /// way to the write.
    /// </remarks>
    private sealed class CommitsThatCannotWrite(IStepCommits real) : IStepCommits
    {
        public Task<string> HeadAsync(string directory, CancellationToken cancellationToken = default) =>
            real.HeadAsync(directory, cancellationToken);

        public Task<bool> AnythingChangedAsync(string directory, CancellationToken cancellationToken = default) =>
            real.AnythingChangedAsync(directory, cancellationToken);

        public Task<DiffSize> MeasureAsync(
            string directory, string from, string to, CancellationToken cancellationToken = default) =>
            real.MeasureAsync(directory, from, to, cancellationToken);

        public Task<string> DiffAsync(
            string directory, string from, CancellationToken cancellationToken = default) =>
            real.DiffAsync(directory, from, cancellationToken);

        public Task<string> FileAsync(
            string directory, string commit, string path, CancellationToken cancellationToken = default) =>
            real.FileAsync(directory, commit, path, cancellationToken);

        public Task<string> WriteAsync(StepCommitRequest request, CancellationToken cancellationToken = default) =>
            throw new GitCommandException("git could not be started", GitFailure.CouldNotRunGit);

        public Task RestoreAsync(string directory, string commit, CancellationToken cancellationToken = default) =>
            real.RestoreAsync(directory, commit, cancellationToken);

        public Task<bool> PushAsync(
            string directory, string branch, CancellationToken cancellationToken = default) =>
            real.PushAsync(directory, branch, cancellationToken);
    }

    /// <summary>Commits that work, except that a push is only remembered rather than sent.</summary>
    /// <remarks>
    /// A test repository has no remote, so whether a push was asked for is the question that can be
    /// answered; whether one arrives is <c>RunAsync_StepSucceeds_PushesBranch</c>'s business.
    /// </remarks>
    private sealed class CommitsThatRecordPushes(IStepCommits real) : IStepCommits
    {
        public List<string> Pushed { get; } = [];

        public Task<string> HeadAsync(string directory, CancellationToken cancellationToken = default) =>
            real.HeadAsync(directory, cancellationToken);

        public Task<bool> AnythingChangedAsync(string directory, CancellationToken cancellationToken = default) =>
            real.AnythingChangedAsync(directory, cancellationToken);

        public Task<DiffSize> MeasureAsync(
            string directory, string from, string to, CancellationToken cancellationToken = default) =>
            real.MeasureAsync(directory, from, to, cancellationToken);

        public Task<string> DiffAsync(
            string directory, string from, CancellationToken cancellationToken = default) =>
            real.DiffAsync(directory, from, cancellationToken);

        public Task<string> FileAsync(
            string directory, string commit, string path, CancellationToken cancellationToken = default) =>
            real.FileAsync(directory, commit, path, cancellationToken);

        public Task<string> WriteAsync(StepCommitRequest request, CancellationToken cancellationToken = default) =>
            real.WriteAsync(request, cancellationToken);

        public Task RestoreAsync(string directory, string commit, CancellationToken cancellationToken = default) =>
            real.RestoreAsync(directory, commit, cancellationToken);

        public Task<bool> PushAsync(
            string directory, string branch, CancellationToken cancellationToken = default)
        {
            Pushed.Add(branch);

            return Task.FromResult(true);
        }
    }

    /// <summary>
    /// Real commits, except that one step's file reads as missing from its commit, which is how
    /// <see cref="IStepCommits.FileAsync"/> answers a lost file: with nothing, not an exception.
    /// </summary>
    private sealed class CommitsThatLoseAFile(IStepCommits real, string lost) : IStepCommits
    {
        public Task<string> HeadAsync(string directory, CancellationToken cancellationToken = default) =>
            real.HeadAsync(directory, cancellationToken);

        public Task<bool> AnythingChangedAsync(string directory, CancellationToken cancellationToken = default) =>
            real.AnythingChangedAsync(directory, cancellationToken);

        public Task<DiffSize> MeasureAsync(
            string directory, string from, string to, CancellationToken cancellationToken = default) =>
            real.MeasureAsync(directory, from, to, cancellationToken);

        public Task<string> DiffAsync(
            string directory, string from, CancellationToken cancellationToken = default) =>
            real.DiffAsync(directory, from, cancellationToken);

        public Task<string> FileAsync(
            string directory, string commit, string path, CancellationToken cancellationToken = default) =>
            path == lost
                ? Task.FromResult("")
                : real.FileAsync(directory, commit, path, cancellationToken);

        public Task<string> WriteAsync(StepCommitRequest request, CancellationToken cancellationToken = default) =>
            real.WriteAsync(request, cancellationToken);

        public Task RestoreAsync(string directory, string commit, CancellationToken cancellationToken = default) =>
            real.RestoreAsync(directory, commit, cancellationToken);

        public Task<bool> PushAsync(
            string directory, string branch, CancellationToken cancellationToken = default) =>
            real.PushAsync(directory, branch, cancellationToken);
    }

    /// <summary>Commits that work except when a person's answer is read, where git cannot be started.</summary>
    /// <remarks>
    /// The real reader turns a missing file into an empty answer, so a read that fails outright can
    /// only be reached by standing in for it. Every other read is delegated, so the plan and the
    /// agents' words still arrive and the only thing missing from the prompt is the answer.
    /// </remarks>
    private sealed class CommitsThatCannotReadAnswers(IStepCommits real) : IStepCommits
    {
        public Task<string> HeadAsync(string directory, CancellationToken cancellationToken = default) =>
            real.HeadAsync(directory, cancellationToken);

        public Task<bool> AnythingChangedAsync(string directory, CancellationToken cancellationToken = default) =>
            real.AnythingChangedAsync(directory, cancellationToken);

        public Task<DiffSize> MeasureAsync(
            string directory, string from, string to, CancellationToken cancellationToken = default) =>
            real.MeasureAsync(directory, from, to, cancellationToken);

        public Task<string> DiffAsync(
            string directory, string from, CancellationToken cancellationToken = default) =>
            real.DiffAsync(directory, from, cancellationToken);

        public Task<string> FileAsync(
            string directory, string commit, string path, CancellationToken cancellationToken = default) =>
            path.EndsWith("-person.md", StringComparison.Ordinal)
                ? throw new GitCommandException("git could not be started", GitFailure.CouldNotRunGit)
                : real.FileAsync(directory, commit, path, cancellationToken);

        public Task<string> WriteAsync(StepCommitRequest request, CancellationToken cancellationToken = default) =>
            real.WriteAsync(request, cancellationToken);

        public Task RestoreAsync(string directory, string commit, CancellationToken cancellationToken = default) =>
            real.RestoreAsync(directory, commit, cancellationToken);

        public Task<bool> PushAsync(
            string directory, string branch, CancellationToken cancellationToken = default) =>
            real.PushAsync(directory, branch, cancellationToken);
    }

    [NeedsGitFact]
    public async Task RunAsync_Resolve_HandsTheAgentTheConflictedFiles()
    {
        // The base branch moved and merging it in conflicts, so the agent is handed the files that
        // conflict and told to resolve every one of them.
        using var repository = await ConflictingAsync("ours\n", "theirs\n");

        var agent = ScriptedAgent.Editing("README.md", "both\n", "Resolved.");

        var result = await ResolveRunner(repository, agent).RunAsync(ResolveRunIn(repository), 1, Brief);

        Assert.True(result.Succeeded);

        var prompt = Assert.Single(agent.Prompts);

        Assert.Contains("README.md", prompt);
        Assert.Contains("resolve every conflict", prompt);
    }

    [NeedsGitFact]
    public async Task RunAsync_ResolveRemovesEveryMarker_CommitsAMerge()
    {
        // The agent removed the markers, so the step's own commit concludes the merge: it has two
        // parents, and the resolved file is on the branch.
        using var repository = await ConflictingAsync("ours\n", "theirs\n");

        var agent = ScriptedAgent.Editing("README.md", "both\n", "Resolved.");

        var result = await ResolveRunner(repository, agent).RunAsync(ResolveRunIn(repository), 1, Brief);

        Assert.True(result.Succeeded);
        Assert.NotNull(result.Commit);

        var text = await File.ReadAllTextAsync(Path.Combine(repository.Directory, "README.md"));

        Assert.Equal("both\n", text.Replace("\r\n", "\n"));

        var parents = await repository.Git.RunAsync(
            repository.Directory, ["rev-list", "--parents", "-n", "1", "HEAD"]);

        Assert.Equal(3, parents.StandardOutput.Trim().Split(' ').Length);
    }

    [NeedsGitFact]
    public async Task RunAsync_ResolveLeavesAMarker_FailsAndUndoesTheMerge()
    {
        // A marker left behind fails the step as an Edit that changed nothing does, and its merge is
        // undone, so no half-resolved merge is ever committed. Retry runs the Resolve again.
        using var repository = await ConflictingAsync("ours\n", "theirs\n");

        var agent = ScriptedAgent.Editing(
            "README.md", "<<<<<<< HEAD\nours\n=======\ntheirs\n>>>>>>> origin/main\n", "Left it in.");

        var result = await ResolveRunner(repository, agent).RunAsync(ResolveRunIn(repository), 1, Brief);

        Assert.False(result.Succeeded);
        Assert.Contains("conflict markers", result.Detail);

        var merge = await repository.Git.TryRunAsync(
            repository.Directory, ["rev-parse", "-q", "--verify", "MERGE_HEAD"]);

        Assert.False(merge.Succeeded, "a merge was left open");

        var parents = await repository.Git.RunAsync(
            repository.Directory, ["rev-list", "--parents", "-n", "1", "HEAD"]);

        Assert.Equal(2, parents.StandardOutput.Trim().Split(' ').Length);
    }

    [NeedsGitFact]
    public async Task RunAsync_ResolveBaseNowMergesCleanly_CommitsWithoutTheAgent()
    {
        // The base moved but no longer conflicts, so no agent is launched: the merge is committed as
        // it stands and says so.
        using var repository = await TempOriginRepository.NewAsync("run/31-the-agent-steps-0badcafe");

        await repository.CommitAsync("Change #31", "ours.txt", "ours\n");
        await repository.AdvanceBaseAsync("theirs.txt", "theirs\n");

        var agent = ScriptedAgent.Saying("This agent must not run.");

        var result = await ResolveRunner(repository, agent).RunAsync(ResolveRunIn(repository), 1, Brief);

        Assert.True(result.Succeeded);
        Assert.Contains("merged without a conflict this time", result.Detail);
        Assert.Empty(agent.Prompts);
        Assert.NotNull(result.Commit);
    }

    private static async Task<TempOriginRepository> ConflictingAsync(string ours, string theirs)
    {
        var repository = await TempOriginRepository.NewAsync("run/31-the-agent-steps-0badcafe");

        await repository.CommitAsync("Change #31", "README.md", ours);
        await repository.AdvanceBaseAsync("README.md", theirs);

        return repository;
    }

    private static AgentStepRunner ResolveRunner(TempOriginRepository repository, IAgentHarness agent) =>
        new(
            new TestAgentRegistry(agent),
            repository.Commits,
            Record,
            new RunEventHub(),
            NullLogger<AgentStepRunner>.Instance,
            baseMerge: new BaseMerge(repository.Git, NullLogger<BaseMerge>.Instance));

    private static Run ResolveRunIn(TempOriginRepository repository)
    {
        var run = NewRun(repository.Directory) with
        {
            Branch = repository.Branch,
            BaseBranch = "main",
            BaseCommit = repository.BaseCommit,
            Steps = Workflow.NewSteps(Kinds(RunStepKind.Prepare, RunStepKind.Edit, RunStepKind.Land)),
        };

        return run.WithStep(1, step => step with { Origin = RunStepOrigin.LandLoop, Round = 1 });
    }
}

