using KnowledgeNetwork.Orchestration.Runs;

namespace KnowledgeNetwork.Orchestration.Tests.Runs;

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

        Assert.Equal(["CLAUDE.md", "docs/ADR-014-new.md"], held.Order(StringComparer.Ordinal));
    }

    [NeedsGitFact]
    public async Task HeldAsync_NoListInTheCommit_HoldsNothing()
    {
        using var repository = await TempRepository.NewAsync();
        var guard = new LockedFilesGuard(repository.Git);

        await repository.WriteAsync("CLAUDE.md", "rules\n");

        Assert.Empty(await guard.HeldAsync(repository.Path, ""));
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

        Assert.Equal([".kncode/locked-files", "CLAUDE.md"], held.Order(StringComparer.Ordinal));
    }

    [NeedsGitFact]
    public async Task HeldAsync_FileTheCardNames_KeepsIt()
    {
        using var repository = await RepositoryWithListAsync();
        var guard = new LockedFilesGuard(repository.Git);

        await repository.WriteAsync("start.cmd", "echo faster\n");

        Assert.Empty(await guard.HeldAsync(repository.Path, "Make start.cmd faster"));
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

        Assert.Empty(await guard.HeldAsync(repository.Path, "Resolve the conflict"));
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

        Assert.Equal(["CLAUDE.md"], await guard.HeldAsync(repository.Path, "Resolve the conflict"));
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

        Assert.Equal(["CLAUDE.md", "docs/ADR-004.md"], await guard.HeldByAsync(repository.Path, commit));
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

        Assert.Equal("rules\n", await File.ReadAllTextAsync(Path.Combine(repository.Path, "CLAUDE.md")));
        Assert.False(File.Exists(Path.Combine(repository.Path, "docs", "ADR-014-new.md")));
        Assert.True(File.Exists(Path.Combine(repository.Path, "src", "reader.cs")));

        var staged = await repository.Git.RunAsync(repository.Path, ["diff", "--cached", "--name-only"]);

        Assert.Equal(["CLAUDE.md", "docs/ADR-014-new.md"], staged.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries));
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
