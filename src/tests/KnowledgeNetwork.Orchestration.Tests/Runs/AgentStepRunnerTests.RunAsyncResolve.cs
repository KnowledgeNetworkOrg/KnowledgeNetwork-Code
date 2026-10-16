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
