using KnowledgeNetwork.Orchestration.Runs.BranchRecord;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.Tests.Runs.StepRunning;

public sealed partial class AgentStepRunnerTests
{
    [NeedsGitFact]
    public async Task RunAsync_EditChangesALockedFile_HoldsItInTheCommitAndDoesNotPush()
    {
        // The change waits on the machine for the person's Allow or Drop (ADR-010, addendum of 2026-10-13).
        using var repository = await TempOriginRepository.NewAsync(RunBranch);

        await File.WriteAllTextAsync(Path.Combine(repository.Directory, "CLAUDE.md"), "rules\n");
        Directory.CreateDirectory(Path.Combine(repository.Directory, ".kncode"));
        await File.WriteAllTextAsync(Path.Combine(repository.Directory, LockedFiles.ListPath), "[locked]\nCLAUDE.md\n");
        await repository.Git.RunAsync(repository.Directory, ["add", "--all"]);
        await repository.Git.RunAsync(repository.Directory, ["commit", "--message", "The list"]);

        var agent = ScriptedAgent.Editing("CLAUDE.md", "rules, rewritten\n", "Changed the rules.\nAssumptions: none");
        var runner = new AgentStepRunnerBuilder(new TestAgentRegistry(agent), repository.Commits)
            .WithLockedFilesGuard(new LockedFilesGuard(repository.Git))
            .Build();

        var run = RunBuilder.Usual().InDirectory(repository.Directory).OnBranch(repository.Branch).Build();
        var result = await runner.RunAsync(run, 2, Brief);

        result.Succeeded.ShouldBeTrue();
        result.Held.ShouldBe(["CLAUDE.md"]);

        var trailers = await repository.Git.RunAsync(
            repository.Directory, ["log", "-1", "--format=%(trailers:key=Held,valueonly)"]);

        trailers.StandardOutput.Trim().ShouldBe("CLAUDE.md");
        (await repository.OriginHasBranchAsync(repository.Branch)).ShouldBeFalse("a held change reached the remote before the person answered");
    }

    [NeedsGitFact]
    public async Task RunAsync_EditChangesOnlyFreeFiles_HoldsNothingAndPushes()
    {
        using var repository = await TempOriginRepository.NewAsync(RunBranch);

        Directory.CreateDirectory(Path.Combine(repository.Directory, ".kncode"));
        await File.WriteAllTextAsync(Path.Combine(repository.Directory, LockedFiles.ListPath), "[locked]\nCLAUDE.md\n");
        await repository.Git.RunAsync(repository.Directory, ["add", "--all"]);
        await repository.Git.RunAsync(repository.Directory, ["commit", "--message", "The list"]);

        var agent = ScriptedAgent.Editing("src/reader.cs", "code\n", "Changed the reader.\nAssumptions: none");
        var runner = new AgentStepRunnerBuilder(new TestAgentRegistry(agent), repository.Commits)
            .WithLockedFilesGuard(new LockedFilesGuard(repository.Git))
            .Build();

        var run = RunBuilder.Usual().InDirectory(repository.Directory).OnBranch(repository.Branch).Build();
        var result = await runner.RunAsync(run, 2, Brief);

        result.Succeeded.ShouldBeTrue();
        result.Held.ShouldBeEmpty();
        (await repository.OriginHasBranchAsync(repository.Branch)).ShouldBeTrue();
    }
}
