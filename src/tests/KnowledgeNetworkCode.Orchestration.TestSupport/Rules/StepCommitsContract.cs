using KnowledgeNetworkCode.Orchestration.Git;
using KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;
using KnowledgeNetworkCode.Orchestration.TestSupport.Files;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.TestSupport.Rules;

/// <summary>
/// What every <see cref="IStepCommits"/> must answer, run against real git and against the store in
/// memory so the two cannot drift apart.
/// </summary>
/// <remarks>
/// A test class derives from this and gives <see cref="NewRepositoryAsync"/> a folder with one
/// commit in it. Only the interface is used, so a fact describes the contract rather than either
/// implementation. The parts that need git to read the commit itself stay in the real store's own
/// tests.
/// </remarks>
public abstract class StepCommitsContract
{
    /// <summary>A folder with one commit in it, the commits over it, and what deletes the folder.</summary>
    protected abstract Task<(string Folder, IStepCommits Commits, IDisposable Repository)> NewRepositoryAsync();

    [Fact]
    public async Task FileAsync_CommittedFile_ReturnsItsText()
    {
        var (folder, commits, repository) = await NewRepositoryAsync();
        using var keeper = repository;
        var path = ".kncode/runs/a3f21b9c/002-plan-claude.md";

        await WriteFileAsync(folder, path, "1. Read the card.\n2. Change the reader.\n");

        var commit = await commits.WriteAsync(new StepCommitRequest
        {
            Directory = folder,
            Subject = "Plan #31",
            StageEverything = true,
        });

        (await commits.FileAsync(folder, commit, path))
            .ShouldBe("1. Read the card.\n2. Change the reader.");
    }

    [Fact]
    public async Task FileAsync_LaterCommitChangedTheFile_StillReturnsTheOlderText()
    {
        var (folder, commits, repository) = await NewRepositoryAsync();
        using var keeper = repository;

        await WriteFileAsync(folder, "one.txt", "first\n");

        var first = await WriteAsync(commits, folder);

        await WriteFileAsync(folder, "one.txt", "second\n");
        await WriteFileAsync(folder, "two.txt", "two\n");

        var second = await commits.WriteAsync(new StepCommitRequest
        {
            Directory = folder,
            Subject = "Change #31",
            StageEverything = false,
            AlsoStage = ["one.txt", "two.txt"],
        });

        (await commits.FileAsync(folder, first, "one.txt")).ShouldBe("first");
        (await commits.FileAsync(folder, second, "one.txt")).ShouldBe("second");
        (await commits.FileAsync(folder, second, "two.txt")).ShouldBe("two");
        (await commits.FileAsync(folder, second, "README.md")).ShouldBe("start");
    }

    [Fact]
    public async Task FileAsync_PathNotInCommit_ReturnsEmpty()
    {
        var (folder, commits, repository) = await NewRepositoryAsync();
        using var keeper = repository;

        var commit = await commits.HeadAsync(folder);

        (await commits.FileAsync(folder, commit, ".kncode/runs/a3f21b9c/002-plan-claude.md"))
            .ShouldBe("");
    }

    [Fact]
    public async Task FileAsync_CommitNotInRepository_ReturnsEmpty()
    {
        var (folder, commits, repository) = await NewRepositoryAsync();
        using var keeper = repository;

        (await commits.FileAsync(
                folder,
                "deadbeefdeadbeefdeadbeefdeadbeefdeadbeef",
                ".kncode/runs/a3f21b9c/002-plan-claude.md"))
            .ShouldBe("");
    }

    [Fact]
    public async Task CommitChangeAsync_ACommitThatChangedAFile_ReturnsItsDiffAndNoBookkeeping()
    {
        var (folder, commits, repository) = await NewRepositoryAsync();
        using var keeper = repository;

        await WriteFileAsync(folder, "src/Reader.cs", "one\n");
        await WriteFileAsync(folder, $"{RunRecordFile.RunsFolder}/a3f21b9c/002-plan.md", "the record\n");

        var commit = await commits.WriteAsync(new StepCommitRequest
        {
            Directory = folder,
            Subject = "Fix #31",
            StageEverything = true,
        });

        var change = await commits.CommitChangeAsync(folder, commit);

        change.ShouldContain("+one", Case.Sensitive);
        change.ShouldNotContain(RunRecordFile.RunsFolder, Case.Sensitive);
    }

    [Fact]
    public async Task MergeSideChangesAsync_ACommitWithOneParent_ReturnsThatParentsDiffOfTheNamedPaths()
    {
        var (folder, commits, repository) = await NewRepositoryAsync();
        using var keeper = repository;

        await WriteFileAsync(folder, "src/Reader.cs", "one\n");
        await WriteFileAsync(folder, "src/Other.cs", "same\n");

        var commit = await commits.WriteAsync(new StepCommitRequest
        {
            Directory = folder,
            Subject = "Fix #31",
            StageEverything = true,
        });

        var sides = await commits.MergeSideChangesAsync(folder, commit, ["src/Reader.cs"]);

        sides.ShouldHaveSingleItem();
        sides[0].ShouldContain("+one", Case.Sensitive);
        sides[0].ShouldNotContain("src/Other.cs", Case.Sensitive);
    }

    [Fact]
    public async Task MergeHistoryAsync_BothSidesTheSameCommit_ListsNothing()
    {
        var (folder, commits, repository) = await NewRepositoryAsync();
        using var keeper = repository;

        var head = await commits.HeadAsync(folder);

        var history = await commits.MergeHistoryAsync(folder, head, head, ["README.md"], 6);

        history.First.Commits.ShouldBe(0);
        history.First.Touching.ShouldBe(0);
        history.First.Newest.ShouldBeEmpty();
        history.Second.Commits.ShouldBe(0);
        history.Second.Touching.ShouldBe(0);
        history.Second.Newest.ShouldBeEmpty();
    }

    [Fact]
    public async Task MergeSideChangesAsync_APathWithABracket_ReadsOnlyThatFile()
    {
        // A conflicted path is a name, not a pattern: a[1].md must not read a1.md.
        var (folder, commits, repository) = await NewRepositoryAsync();
        using var keeper = repository;

        await WriteFileAsync(folder, "a[1].md", "one\n");
        await WriteFileAsync(folder, "a1.md", "same\n");

        await commits.WriteAsync(new StepCommitRequest
        {
            Directory = folder,
            Subject = "First #31",
            StageEverything = true,
        });

        await WriteFileAsync(folder, "a[1].md", "two\n");
        await WriteFileAsync(folder, "a1.md", "changed\n");

        var commit = await commits.WriteAsync(new StepCommitRequest
        {
            Directory = folder,
            Subject = "Second #31",
            StageEverything = true,
        });

        var sides = await commits.MergeSideChangesAsync(folder, commit, ["a[1].md"]);

        sides.ShouldHaveSingleItem();
        sides[0].ShouldContain("+two", Case.Sensitive);
        sides[0].ShouldNotContain("a1.md", Case.Sensitive);
    }

    [Fact]
    public async Task WriteAsync_NothingChanged_StillCommits()
    {
        var (folder, commits, repository) = await NewRepositoryAsync();
        using var keeper = repository;

        var before = await commits.HeadAsync(folder);

        var after = await commits.WriteAsync(new StepCommitRequest
        {
            Directory = folder,
            Subject = "Plan #31",
            Body = "A plan and nothing else.",
            StageEverything = false,
        });

        after.ShouldNotBe(before);
        (await commits.HeadAsync(folder)).ShouldBe(after);
    }

    [Fact]
    public async Task WriteAsync_StageEverythingOff_LeavesWorkingCopyAlone()
    {
        var (folder, commits, repository) = await NewRepositoryAsync();
        using var keeper = repository;

        await WriteFileAsync(folder, "stray.txt", "the agent should not have written this");

        var commit = await commits.WriteAsync(new StepCommitRequest
        {
            Directory = folder,
            Subject = "Plan #31",
            StageEverything = false,
        });

        (await commits.FileAsync(folder, commit, "stray.txt")).ShouldBe("");
        (await commits.FileAsync(folder, commit, "README.md")).ShouldBe("start");
        (await commits.AnythingChangedAsync(folder)).ShouldBeTrue();
        File.Exists(FullPath(folder, "stray.txt")).ShouldBeTrue();
    }

    [Fact]
    public async Task WriteAsync_StageEverythingOn_CommitsWorkingCopy()
    {
        var (folder, commits, repository) = await NewRepositoryAsync();
        using var keeper = repository;

        await WriteFileAsync(folder, "src/added.cs", "one\ntwo\nthree\n");

        var commit = await WriteAsync(commits, folder);

        (await commits.FileAsync(folder, commit, "src/added.cs")).ShouldBe("one\ntwo\nthree");
        (await commits.FileAsync(folder, commit, "README.md")).ShouldBe("start");
        (await commits.AnythingChangedAsync(folder)).ShouldBeFalse();
    }

    [Fact]
    public async Task WriteAsync_AlsoStageWithEverythingOff_CommitsOnlyThatPath()
    {
        var (folder, commits, repository) = await NewRepositoryAsync();
        using var keeper = repository;

        await WriteFileAsync(folder, ".kncode/runs/a3f21b9c.md", "# Run a3f21b9c\n");
        await WriteFileAsync(folder, "stray.txt", "the agent should not have written this");

        var commit = await commits.WriteAsync(new StepCommitRequest
        {
            Directory = folder,
            Subject = "Plan #31",
            StageEverything = false,
            AlsoStage = [".kncode/runs/a3f21b9c.md"],
        });

        (await commits.FileAsync(folder, commit, ".kncode/runs/a3f21b9c.md"))
            .ShouldBe("# Run a3f21b9c");
        (await commits.FileAsync(folder, commit, "stray.txt")).ShouldBe("");
        (await commits.FileAsync(folder, commit, "README.md")).ShouldBe("start");
    }

    [Fact]
    public async Task WriteAsync_AlsoStagePathMissing_CommitsAndDoesNotHoldIt()
    {
        var (folder, commits, repository) = await NewRepositoryAsync();
        using var keeper = repository;

        var before = await commits.HeadAsync(folder);

        var commit = await commits.WriteAsync(new StepCommitRequest
        {
            Directory = folder,
            Subject = "Plan #31",
            AlsoStage = [".kncode/runs/never-written.md"],
        });

        commit.ShouldNotBe(before);
        (await commits.FileAsync(folder, commit, ".kncode/runs/never-written.md")).ShouldBe("");
    }

    [Fact]
    public async Task WriteAsync_AlsoStagedPathDeleted_NextCommitDoesNotHoldIt()
    {
        var (folder, commits, repository) = await NewRepositoryAsync();
        using var keeper = repository;

        await WriteFileAsync(folder, "gone.txt", "gone\n");

        var staged = await commits.WriteAsync(new StepCommitRequest
        {
            Directory = folder,
            Subject = "Plan #31",
            AlsoStage = ["gone.txt"],
        });

        (await commits.FileAsync(folder, staged, "gone.txt")).ShouldBe("gone");

        File.Delete(FullPath(folder, "gone.txt"));

        var deleted = await commits.WriteAsync(new StepCommitRequest
        {
            Directory = folder,
            Subject = "Plan #31",
            AlsoStage = ["gone.txt"],
        });

        (await commits.FileAsync(folder, deleted, "gone.txt")).ShouldBe("");
    }

    [Fact]
    public async Task AnythingChangedAsync_CleanThenUntrackedFile_FalseThenTrue()
    {
        var (folder, commits, repository) = await NewRepositoryAsync();
        using var keeper = repository;

        (await commits.AnythingChangedAsync(folder)).ShouldBeFalse();

        await WriteFileAsync(folder, "untracked.txt", "git has never heard of this file");

        (await commits.AnythingChangedAsync(folder)).ShouldBeTrue();
    }

    [Fact]
    public async Task AnythingChangedAsync_OnlyBookkeepingChanged_ReturnsFalse()
    {
        var (folder, commits, repository) = await NewRepositoryAsync();
        using var keeper = repository;

        await WriteFileAsync(folder, ".kncode/runs/a3f21b9c.md", "# Run a3f21b9c\n");

        (await commits.AnythingChangedAsync(folder)).ShouldBeFalse();
    }

    [Fact]
    public async Task AnythingChangedAsync_CommittedFileChanged_ReturnsTrue()
    {
        var (folder, commits, repository) = await NewRepositoryAsync();
        using var keeper = repository;

        await WriteFileAsync(folder, "README.md", "start\nand more\n");

        (await commits.AnythingChangedAsync(folder)).ShouldBeTrue();
    }

    [Fact]
    public async Task ChangedPathsAsync_CommittedFileChanged_NamesIt()
    {
        var (folder, commits, repository) = await NewRepositoryAsync();
        using var keeper = repository;

        await WriteFileAsync(folder, "tracked.txt", "before\n");
        await WriteAsync(commits, folder);

        await WriteFileAsync(folder, "tracked.txt", "after\n");

        (await commits.ChangedPathsAsync(folder)).ShouldBe(["tracked.txt"]);
    }

    [Fact]
    public async Task ChangedPathsAsync_CommittedFileDeleted_NamesIt()
    {
        var (folder, commits, repository) = await NewRepositoryAsync();
        using var keeper = repository;

        File.Delete(Path.Combine(folder, "README.md"));

        (await commits.AnythingChangedAsync(folder)).ShouldBeTrue();
        (await commits.ChangedPathsAsync(folder)).ShouldBe(["README.md"]);
    }

    [Fact]
    public async Task ChangedPathsAsync_RunRecordAndLockedList_LeavesOutOnlyTheRecord()
    {
        var (folder, commits, repository) = await NewRepositoryAsync();
        using var keeper = repository;

        await WriteFileAsync(folder, ".kncode/runs/a3f21b9c.md", "# Run a3f21b9c\n");
        await WriteFileAsync(folder, ".kncode/locked-files", "CLAUDE.md\n");

        (await commits.ChangedPathsAsync(folder)).ShouldBe([".kncode/locked-files"]);
    }

    [Fact]
    public async Task RestoreFilesAsync_MissingAndChangedFiles_PutsBackOnlyThoseNamed()
    {
        var (folder, commits, repository) = await NewRepositoryAsync();
        using var keeper = repository;

        await WriteFileAsync(folder, "gone.txt", "gone\n");
        await WriteFileAsync(folder, "changed.txt", "before\n");
        await WriteFileAsync(folder, "other.txt", "other\n");
        await WriteAsync(commits, folder);

        var head = await commits.HeadAsync(folder);

        File.Delete(FullPath(folder, "gone.txt"));
        await WriteFileAsync(folder, "changed.txt", "after\n");
        await WriteFileAsync(folder, "other.txt", "other, edited\n");

        await commits.RestoreFilesAsync(
            folder, head, ["never-committed.txt", "gone.txt", "changed.txt"]);

        (await File.ReadAllTextAsync(FullPath(folder, "gone.txt"))).Replace("\r\n", "\n").ShouldBe("gone\n");
        (await File.ReadAllTextAsync(FullPath(folder, "changed.txt"))).Replace("\r\n", "\n").ShouldBe("before\n");
        (await File.ReadAllTextAsync(FullPath(folder, "other.txt"))).Replace("\r\n", "\n").ShouldBe("other, edited\n");
        (await commits.HeadAsync(folder)).ShouldBe(head);
    }

    [Fact]
    public async Task PushAsync_NoRemote_ReportsFailure()
    {
        var (folder, commits, repository) = await NewRepositoryAsync();
        using var keeper = repository;

        (await commits.PushAsync(folder, "main")).ShouldBeFalse();
    }

    [Fact]
    public async Task PushOrThrowAsync_NoRemote_Throws()
    {
        var (folder, commits, repository) = await NewRepositoryAsync();
        using var keeper = repository;

        await Should.ThrowAsync<GitCommandException>(
            () => commits.PushOrThrowAsync(folder, "main"));
    }

    [Fact]
    public async Task HeadAsync_NotARepository_Throws()
    {
        var (_, commits, repository) = await NewRepositoryAsync();
        using var keeper = repository;
        using var notARepository = new TempFolder("kn-not-a-repository-");

        var thrown = await Should.ThrowAsync<GitCommandException>(
            () => commits.HeadAsync(notARepository.Path));

        thrown.Failure.ShouldBe(GitFailure.NotARepository);
    }

    [Fact]
    public async Task WriteAsync_NotARepository_Throws()
    {
        var (_, commits, repository) = await NewRepositoryAsync();
        using var keeper = repository;
        using var notARepository = new TempFolder("kn-not-a-repository-");

        var thrown = await Should.ThrowAsync<GitCommandException>(
            () => commits.WriteAsync(new StepCommitRequest
            {
                Directory = notARepository.Path,
                Subject = "Plan #31",
            }));

        thrown.Failure.ShouldBe(GitFailure.NotARepository);
    }

    [Fact]
    public async Task FileAsync_NotARepository_ReturnsEmpty()
    {
        var (_, commits, repository) = await NewRepositoryAsync();
        using var keeper = repository;
        using var notARepository = new TempFolder("kn-not-a-repository-");

        (await commits.FileAsync(
                notARepository.Path,
                "deadbeefdeadbeefdeadbeefdeadbeefdeadbeef",
                "README.md"))
            .ShouldBe("");
    }

    private static Task<string> WriteAsync(IStepCommits commits, string folder) =>
        commits.WriteAsync(new StepCommitRequest
        {
            Directory = folder,
            Subject = "Change #31",
            StageEverything = true,
        });

    private static async Task WriteFileAsync(string folder, string path, string text)
    {
        var full = FullPath(folder, path);

        Directory.CreateDirectory(Path.GetDirectoryName(full)!);

        await File.WriteAllTextAsync(full, text);
    }

    private static string FullPath(string folder, string path) =>
        Path.Combine(folder, path.Replace('/', Path.DirectorySeparatorChar));
}
