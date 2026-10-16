using KnowledgeNetwork.Orchestration.Runs;
using Microsoft.Extensions.Logging.Abstractions;

namespace KnowledgeNetwork.Orchestration.Tests.Runs;

public sealed partial class AgentStepRunnerTests
{
    [NeedsGitFact]
    public async Task RunAsync_EditChangesALockedFile_HoldsItInTheCommitAndDoesNotPush()
    {
        // The change waits on the machine for the person's Allow or Drop (ADR-010, addendum of 2026-10-13).
        using var repository = await TempOriginRepository.NewAsync("run/31-the-agent-steps-0badcafe");

        await File.WriteAllTextAsync(Path.Combine(repository.Directory, "CLAUDE.md"), "rules\n");
        Directory.CreateDirectory(Path.Combine(repository.Directory, ".kncode"));
        await File.WriteAllTextAsync(Path.Combine(repository.Directory, LockedFiles.ListPath), "[locked]\nCLAUDE.md\n");
        await repository.Git.RunAsync(repository.Directory, ["add", "--all"]);
        await repository.Git.RunAsync(repository.Directory, ["commit", "--message", "The list"]);

        var agent = ScriptedAgent.Editing("CLAUDE.md", "rules, rewritten\n", "Changed the rules.\nAssumptions: none");
        var runner = new AgentStepRunner(
            new TestAgentRegistry(agent),
            repository.Commits,
            Record,
            new RunEventHub(),
            NullLogger<AgentStepRunner>.Instance,
            lockedFiles: new LockedFilesGuard(repository.Git));

        var run = NewRun(repository.Directory) with { Branch = repository.Branch };
        var result = await runner.RunAsync(run, 2, Brief);

        Assert.True(result.Succeeded);
        Assert.Equal(["CLAUDE.md"], result.Held);

        var trailers = await repository.Git.RunAsync(
            repository.Directory, ["log", "-1", "--format=%(trailers:key=Held,valueonly)"]);

        Assert.Equal("CLAUDE.md", trailers.StandardOutput.Trim());
        Assert.False(
            await repository.OriginHasBranchAsync(repository.Branch), "a held change reached the remote before the person answered");
    }

    [NeedsGitFact]
    public async Task RunAsync_EditChangesOnlyFreeFiles_HoldsNothingAndPushes()
    {
        using var repository = await TempOriginRepository.NewAsync("run/31-the-agent-steps-0badcafe");

        Directory.CreateDirectory(Path.Combine(repository.Directory, ".kncode"));
        await File.WriteAllTextAsync(Path.Combine(repository.Directory, LockedFiles.ListPath), "[locked]\nCLAUDE.md\n");
        await repository.Git.RunAsync(repository.Directory, ["add", "--all"]);
        await repository.Git.RunAsync(repository.Directory, ["commit", "--message", "The list"]);

        var agent = ScriptedAgent.Editing("src/reader.cs", "code\n", "Changed the reader.\nAssumptions: none");
        var runner = new AgentStepRunner(
            new TestAgentRegistry(agent),
            repository.Commits,
            Record,
            new RunEventHub(),
            NullLogger<AgentStepRunner>.Instance,
            lockedFiles: new LockedFilesGuard(repository.Git));

        var run = NewRun(repository.Directory) with { Branch = repository.Branch };
        var result = await runner.RunAsync(run, 2, Brief);

        Assert.True(result.Succeeded);
        Assert.Empty(result.Held);
        Assert.True(await repository.OriginHasBranchAsync(repository.Branch));
    }
}
