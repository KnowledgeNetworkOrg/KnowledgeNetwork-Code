using KnowledgeNetwork.Orchestration.Runs.BranchRecord;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.IntegrationTests.Runs.StepRunning;

public sealed class AgentStepRunnerRunAsyncLockedFilesTests : AgentStepRunnerTestsBase
{
    [NeedsGitFact]
    public async Task RunAsync_EditChangesALockedFile_HoldsItInTheCommitAndPushes()
    {
        // The held change reaches the run's branch, and Land is the gate that keeps it unpublished.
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
        (await repository.OriginHasBranchAsync(repository.Branch)).ShouldBeTrue("the held change never reached the remote");
    }

    [NeedsGitFact]
    public async Task RunAsync_AnEarlierStepsHeldListEdit_UnlocksNothingForALaterStep()
    {
        using var repository = await TempOriginRepository.NewAsync(RunBranch);

        Directory.CreateDirectory(Path.Combine(repository.Directory, ".kncode"));
        await File.WriteAllTextAsync(Path.Combine(repository.Directory, LockedFiles.ListPath), "[locked]\nCLAUDE.md\n");
        await File.WriteAllTextAsync(Path.Combine(repository.Directory, "CLAUDE.md"), "rules\n");
        await repository.Git.RunAsync(repository.Directory, ["add", "--all"]);
        await repository.Git.RunAsync(repository.Directory, ["commit", "--message", "The list"]);

        var basis = (await repository.Git.RunAsync(repository.Directory, ["rev-parse", "HEAD"]))
            .StandardOutput.Trim();

        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                StepBuilder.Edit(),
                StepBuilder.Land())
            .InDirectory(repository.Directory)
            .OnBranch(repository.Branch)
            .CutFrom(null!, basis)
            .Build();

        var listing = ScriptedAgent.Editing(
            LockedFiles.ListPath, "[locked]\n", "Changed the list.\nAssumptions: none");
        var listed = await new AgentStepRunnerBuilder(new TestAgentRegistry(listing), repository.Commits)
            .WithLockedFilesGuard(new LockedFilesGuard(repository.Git))
            .Build()
            .RunAsync(run, 2, Brief);

        listed.Held.ShouldBe([LockedFiles.ListPath]);

        var afterListing = After(run, (2, listed));

        var allowedList = await new LockedFilesGuard(repository.Git).AllowedVersionAsync(
            repository.Directory, afterListing, LockedFiles.ListPath);

        (await repository.Git.RunAsync(repository.Directory, ["cat-file", "blob", allowedList.ObjectId!]))
            .StandardOutput.ShouldBe("[locked]\nCLAUDE.md\n");

        var editing = ScriptedAgent.Editing("CLAUDE.md", "rules, rewritten\n", "Changed the rules.\nAssumptions: none");
        var result = await new AgentStepRunnerBuilder(new TestAgentRegistry(editing), repository.Commits)
            .WithLockedFilesGuard(new LockedFilesGuard(repository.Git))
            .Build()
            .RunAsync(afterListing, 3, Brief);

        result.Succeeded.ShouldBeTrue(result.Detail);
        result.Held.ShouldBe(["CLAUDE.md"]);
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
