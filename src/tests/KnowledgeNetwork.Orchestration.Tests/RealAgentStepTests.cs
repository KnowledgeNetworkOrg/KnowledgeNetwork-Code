using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Processes;
using KnowledgeNetwork.Orchestration.Runs;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace KnowledgeNetwork.Orchestration.Tests;

/// <summary>
/// A real agent doing a real card, in a throwaway repository, all the way to commits.
/// </summary>
/// <remarks>
/// Everything else in this suite tests one piece against a stand-in. This is the only test that
/// says the pieces fit: a card becomes a prompt, a real agent reads it and edits files, and the
/// tool — never the agent — writes what happened into git.
/// <para>
/// Off unless asked for: set <c>KN_RUN_AGENT_TESTS=1</c>. It spends real allowance and takes a
/// minute or two rather than milliseconds.
/// </para>
/// </remarks>
public sealed class RealAgentStepTests
{
    [NeedsClaudeCliFact]
    public async Task A_real_agent_plans_a_card_then_changes_files_and_the_tool_commits_both()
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

        var runner = NewRunner();
        var run = NewRun(repository.Path);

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

    private static AgentStepRunner NewRunner()
    {
        var agent = new AgentRunner(
            new StreamingProcessRunner(NullLogger<StreamingProcessRunner>.Instance),
            new ProcessRunner(),
            Options.Create(new AgentOptions { StepTimeoutMinutes = 10 }),
            NullLogger<AgentRunner>.Instance);

        return new AgentStepRunner(
            new TestAgentRegistry(agent),
            NewCommits(),
            new RunRecordFile(NullLogger<RunRecordFile>.Instance),
            new RunEventHub(),
            NullLogger<AgentStepRunner>.Instance);
    }

    private static IStepCommits NewCommits() =>
        new StepCommits(
            new KnowledgeNetwork.Orchestration.Git.GitRunner(
                new ProcessRunner(),
                NullLogger<KnowledgeNetwork.Orchestration.Git.GitRunner>.Instance),
            NullLogger<StepCommits>.Instance);

    private static async Task<string> FilesInHeadAsync(TempRepository repository)
    {
        var result = await repository.Git.RunAsync(
            repository.Path,
            ["show", "--name-only", "--format=", "HEAD"]);

        return result.StandardOutput;
    }

    private static Run NewRun(string directory) => new()
    {
        Id = "e2e00001",
        Repository = "example/greeting",
        CardNumber = 1,
        CardTitle = "Say goodbye as well as hello",
        StartedAt = DateTimeOffset.UtcNow,
        Steps = Workflow.Default.NewSteps(),
        Directory = directory,
    };
}
