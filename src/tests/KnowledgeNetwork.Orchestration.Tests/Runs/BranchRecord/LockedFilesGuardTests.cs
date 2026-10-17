using KnowledgeNetwork.Orchestration.Runs.BranchRecord;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.Tests.Runs.BranchRecord;

/// <summary>The guard over a real working copy: what it holds before a commit, and how a drop puts files back.</summary>
public sealed class LockedFilesGuardTests
{
    private const string List = "[locked]\nCLAUDE.md\ndocs/ADR-*.md\n\n[named by the card]\nstart.cmd\n";

    [NeedsGitFact]
    public async Task HeldAsync_LockedFilesChangedAndAdded_HoldsThemAndNotTheRest()
    {
        using var repository = await RepositoryWithListAsync();
        var guard = new LockedFilesGuard(repository.Git);

        await repository.WriteAsync("CLAUDE.md", "rules, rewritten\n");
        await repository.WriteAsync("docs/ADR-014-new.md", "a new decision\n");
        await repository.WriteAsync("src/reader.cs", "code\n");
        await repository.WriteAsync(".kncode/runs/abc.md", "the run's own record\n");

        var held = await guard.HeldAsync(repository.Path, "Fix the reader");

        held.Order(StringComparer.Ordinal).ShouldBe(["CLAUDE.md", "docs/ADR-014-new.md"]);
    }

    [NeedsGitFact]
    public async Task HeldAsync_NoListInTheCommit_HoldsNothing()
    {
        using var repository = await TempRepository.NewAsync();
        var guard = new LockedFilesGuard(repository.Git);

        await repository.WriteAsync("CLAUDE.md", "rules\n");

        (await guard.HeldAsync(repository.Path, "")).ShouldBeEmpty();
    }

    [NeedsGitFact]
    public async Task HeldAsync_ListItselfChanged_HoldsIt()
    {
        // A run that edits the list cannot unlock a file in the same change.
        using var repository = await RepositoryWithListAsync();
        var guard = new LockedFilesGuard(repository.Git);

        await repository.WriteAsync(LockedFiles.ListPath, "[locked]\n");
        await repository.WriteAsync("CLAUDE.md", "rules, rewritten\n");

        var held = await guard.HeldAsync(repository.Path, "");

        held.Order(StringComparer.Ordinal).ShouldBe([".kncode/locked-files", "CLAUDE.md"]);
    }

    [NeedsGitFact]
    public async Task HeldAsync_FileTheCardNames_KeepsIt()
    {
        using var repository = await RepositoryWithListAsync();
        var guard = new LockedFilesGuard(repository.Git);

        await repository.WriteAsync("start.cmd", "echo faster\n");

        (await guard.HeldAsync(repository.Path, "Make start.cmd faster")).ShouldBeEmpty();
    }

    [NeedsGitFact]
    public async Task HeldAsync_BaseMergeBringsLockedFilesInCleanly_HoldsNothing()
    {
        // A Resolve: what the base changed, renames included, is not the agent's change.
        using var repository = await RepositoryWithListAsync();
        var guard = new LockedFilesGuard(repository.Git);

        await repository.WriteAsync("docs/ADR-001-old.md", "a decision\n");
        await CommitAsync(repository, "An ADR");
        await repository.Git.RunAsync(repository.Path, ["checkout", "-b", "run"]);
        await repository.WriteAsync("src/reader.cs", "code\n");
        await repository.WriteAsync("src/conflict.cs", "the run's\n");
        await CommitAsync(repository, "The run's step");
        await repository.Git.RunAsync(repository.Path, ["checkout", "main"]);
        await repository.Git.RunAsync(repository.Path, ["mv", "docs/ADR-001-old.md", "docs/ADR-001-new.md"]);
        await repository.WriteAsync("CLAUDE.md", "rules, from the base\n");
        await repository.WriteAsync("src/conflict.cs", "the base's\n");
        await CommitAsync(repository, "The base moves on");
        await repository.Git.RunAsync(repository.Path, ["checkout", "run"]);
        await repository.Git.TryRunAsync(repository.Path, ["merge", "--no-edit", "main"]);

        await repository.WriteAsync("src/conflict.cs", "both\n");

        (await guard.HeldAsync(repository.Path, "Resolve the conflict")).ShouldBeEmpty();
    }

    [NeedsGitFact]
    public async Task HeldAsync_LockedFileLeftInConflict_HoldsWhatTheAgentWrote()
    {
        // Both sides changed the file, so the agent wrote it: the base touching it grants nothing.
        using var repository = await RepositoryWithListAsync();
        var guard = new LockedFilesGuard(repository.Git);

        await repository.Git.RunAsync(repository.Path, ["checkout", "-b", "run"]);
        await repository.WriteAsync("CLAUDE.md", "rules, the run's\n");
        await CommitAsync(repository, "The run's step");
        await repository.Git.RunAsync(repository.Path, ["checkout", "main"]);
        await repository.WriteAsync("CLAUDE.md", "rules, the base's\n");
        await CommitAsync(repository, "The base moves on");
        await repository.Git.RunAsync(repository.Path, ["checkout", "run"]);
        await repository.Git.TryRunAsync(repository.Path, ["merge", "--no-edit", "main"]);

        await repository.WriteAsync("CLAUDE.md", "rules, rewritten by the agent\n");

        (await guard.HeldAsync(repository.Path, "Resolve the conflict")).ShouldBe(["CLAUDE.md"]);
    }

    [NeedsGitFact]
    public async Task HeldByAsync_CommitWithHeldTrailers_ReadsEachPath()
    {
        using var repository = await RepositoryWithListAsync();
        var guard = new LockedFilesGuard(repository.Git);

        await repository.WriteAsync("CLAUDE.md", "rules, rewritten\n");

        var commit = await repository.Commits.WriteAsync(new StepCommitRequest
        {
            Directory = repository.Path,
            Subject = "Change #1",
            StageEverything = true,
            Trailers = [new("Held", "CLAUDE.md"), new("Held", "docs/ADR-004.md"), new("Outcome", "succeeded")],
        });

        (await guard.HeldByAsync(repository.Path, commit)).ShouldBe(["CLAUDE.md", "docs/ADR-004.md"]);
    }

    [NeedsGitFact]
    public async Task PutBackAsync_ChangedAndAddedFiles_MatchTheParentAndStageIt()
    {
        using var repository = await RepositoryWithListAsync();
        var guard = new LockedFilesGuard(repository.Git);

        await repository.WriteAsync("CLAUDE.md", "rules, rewritten\n");
        await repository.WriteAsync("docs/ADR-014-new.md", "a new decision\n");
        await repository.WriteAsync("src/reader.cs", "code\n");

        var commit = await repository.Commits.WriteAsync(new StepCommitRequest
        {
            Directory = repository.Path,
            Subject = "Change #1",
            StageEverything = true,
        });

        await guard.PutBackAsync(repository.Path, $"{commit}^1", ["CLAUDE.md", "docs/ADR-014-new.md"]);

        (await File.ReadAllTextAsync(Path.Combine(repository.Path, "CLAUDE.md"))).ShouldBe("rules\n");
        File.Exists(Path.Combine(repository.Path, "docs", "ADR-014-new.md")).ShouldBeFalse();
        File.Exists(Path.Combine(repository.Path, "src", "reader.cs")).ShouldBeTrue();

        var staged = await repository.Git.RunAsync(repository.Path, ["diff", "--cached", "--name-only"]);

        staged.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries).ShouldBe(["CLAUDE.md", "docs/ADR-014-new.md"]);
    }

    private static async Task CommitAsync(TempRepository repository, string message)
    {
        await repository.Git.RunAsync(repository.Path, ["add", "--all"]);
        await repository.Git.RunAsync(repository.Path, ["commit", "--message", message]);
    }

    private static async Task<TempRepository> RepositoryWithListAsync()
    {
        var repository = await TempRepository.NewAsync();

        await repository.WriteAsync(LockedFiles.ListPath, List);
        await repository.WriteAsync("CLAUDE.md", "rules\n");
        await repository.Git.RunAsync(repository.Path, ["add", "--all"]);
        await repository.Git.RunAsync(repository.Path, ["commit", "--message", "The list"]);

        return repository;
    }
}
