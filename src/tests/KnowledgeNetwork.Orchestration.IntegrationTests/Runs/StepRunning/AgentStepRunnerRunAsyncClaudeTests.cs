using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.Processes;
using KnowledgeNetwork.Orchestration.Runs.BranchRecord;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.Runs.StepRunning;
using KnowledgeNetwork.Orchestration.Workspaces;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.IntegrationTests.Runs.StepRunning;

public sealed class AgentStepRunnerRunAsyncClaudeTests : AgentStepRunnerTestsBase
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
        // No branch: the throwaway repository has no remote to push one to.
        var run = RunBuilder.Usual()
            .Identified("e2e00001")
            .InRepository("example/greeting")
            .ForCard(1, "Say goodbye as well as hello")
            .InDirectory(repository.Path)
            .Build();

        // 1. Plan — a plan, and nothing else.
        var understood = await runner.RunAsync(run, 1, brief);

        understood.Succeeded.ShouldBeTrue(understood.Detail);
        understood.Commit.ShouldNotBeNull();

        var afterPlanning = await repository.TrailersOfHeadAsync();

        afterPlanning["Step"].ShouldBe("plan");
        afterPlanning["Outcome"].ShouldBe("succeeded");
        afterPlanning["Agent"].ShouldStartWith("claude-code ", Case.Sensitive);

        // 2. Change — the edits the card asked for, handed the plan step's file the way the
        // coordinator hands it on: the run carries that step's commit and what it ran with, not
        // the words.
        var afterPlan = run
            .Succeeded(1, understood.Detail)
            .Recording(1, understood.Commit, understood.SessionId, understood.RanWith);

        // The plan is readable where the next step will look for it. The name carries the model
        // this agent announced, so a run handed on without it would point at nothing.
        (await WordsHandedOnAsync(repository, afterPlan, 1)).ShouldNotBeEmpty();

        var changed = await runner.RunAsync(afterPlan, 2, brief);

        changed.Succeeded.ShouldBeTrue(changed.Detail);
        changed.Commit.ShouldNotBeNull();

        // The claim that matters: the working copy really moved, and it is now clean because the
        // tool committed it. Neither of those can be read off the agent's own account of itself.
        (await repository.Commits.AnythingChangedAsync(repository.Path)).ShouldBeFalse();
        (await FilesInHeadAsync(repository)).ShouldContain("greeting.js", Case.Sensitive);

        (await repository.TrailersOfHeadAsync())["Step"].ShouldBe("edit");

        // 3. Review, then 4. Check, in the default list's order — both asserted loosely on purpose.
        // What the reviewer thinks of the change and whether a build passes are the agent's
        // findings, not this test's; what is being proven here is that each step reaches a clear
        // verdict and records it either way. A REVISE would add a Fix in a real run; this run is
        // built by hand, so the Check follows the Review whatever it said.
        var afterEdit = afterPlan
            .Succeeded(2, changed.Detail)
            .Recording(2, changed.Commit, changed.SessionId, changed.RanWith);

        var reviewed = await runner.RunAsync(afterEdit, 3, brief);

        reviewed.Commit.ShouldNotBeNull();
        reviewed.Detail.ShouldNotBeEmpty();
        (await repository.TrailersOfHeadAsync())["Step"].ShouldBe("review");

        var afterReview = afterEdit
            .Succeeded(3, reviewed.Detail)
            .Recording(
                3, reviewed.Commit, reviewed.SessionId, reviewed.RanWith,
                filesCommittedApart: reviewed.FilesCommittedApart);

        // The Check reads the Review's words the same way the Edit read the plan.
        (await WordsHandedOnAsync(repository, afterReview, 3)).ShouldNotBeEmpty();

        var checkd = await runner.RunAsync(afterReview, 4, brief);

        checkd.Commit.ShouldNotBeNull();
        checkd.Detail.ShouldNotBeEmpty();
        (await repository.TrailersOfHeadAsync())["Step"].ShouldBe("check");

        // One commit for the throwaway repository, one for the greeting, one per step, and one
        // more for a Review or a Check that left files besides its words, which the tool commits
        // apart. Whether a real agent leaves a scratch file is its own affair, not this test's.
        var committedApart = new[] { reviewed, checkd }.Count(step => step.FilesCommittedApart.Count > 0);

        (await repository.CommitCountAsync()).ShouldBe(6 + committedApart);
    }

    /// <summary>
    /// The words a step left, read from the name the next step computes from the run it is handed.
    /// </summary>
    private static Task<string> WordsHandedOnAsync(TempRepository repository, Run run, int position) =>
        repository.Commits.FileAsync(
            repository.Path,
            run.Steps[position].Commit!,
            StepFiles.PathOf(run, run.Steps[position].Id, run.Steps[position]));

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
            Options.Create(new WorkspaceOptions()),
            NullLogger<StepCommits>.Instance);

        return new AgentStepRunnerBuilder(new TestAgentRegistry(agent), commits).Build();
    }

    private static async Task<string> FilesInHeadAsync(TempRepository repository)
    {
        var result = await repository.Git.RunAsync(
            repository.Path,
            ["show", "--name-only", "--format=", "HEAD"]);

        return result.StandardOutput;
    }
}
