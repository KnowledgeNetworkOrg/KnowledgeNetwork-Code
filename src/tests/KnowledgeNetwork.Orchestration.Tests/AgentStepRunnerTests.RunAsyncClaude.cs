using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.Processes;
using KnowledgeNetwork.Orchestration.Runs;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace KnowledgeNetwork.Orchestration.Tests;

public sealed partial class AgentStepRunnerTests
{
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
            StepFiles.PathOf(run, run.Steps[1].Id, run.Steps[1] with { RanWith = understood.RanWith })));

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
}
