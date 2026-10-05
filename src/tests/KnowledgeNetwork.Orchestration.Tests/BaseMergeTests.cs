using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.Processes;
using KnowledgeNetwork.Orchestration.Runs;
using Microsoft.Extensions.Logging.Abstractions;

namespace KnowledgeNetwork.Orchestration.Tests;

/// <summary>
/// The trial and the real merge of the base branch, against a real remote and a real working copy.
/// </summary>
/// <remarks>
/// The merge is git's work, so the only assertion worth making is that git agrees: the markers are
/// really in the file, the conflicted file is really named, and the trial leaves nothing behind.
/// </remarks>
public sealed class BaseMergeTests
{
    private const string Branch = "run/31-conflicts-0badcafe";

    [NeedsGitFact]
    public async Task TrialAsync_BaseMovedElsewhere_ReturnsNoConflictAndLeavesHeadUnchanged()
    {
        using var repository = await TempOriginRepository.NewAsync(Branch);

        await repository.CommitAsync("Change #31", "our-file.txt", "ours\n");
        await repository.AdvanceBaseAsync("their-file.txt", "theirs\n");

        var head = await repository.Commits.HeadAsync(repository.Directory);
        var merge = Merge(repository);

        var conflicted = await merge.TrialAsync(RunFor(repository));

        Assert.Empty(conflicted);
        Assert.Equal(head, await repository.Commits.HeadAsync(repository.Directory));
        Assert.False(await MergeInProgressAsync(repository));
    }

    [NeedsGitFact]
    public async Task TrialAsync_BaseChangedTheSameLine_NamesTheFileAndLeavesNoMergeOpen()
    {
        using var repository = await TempOriginRepository.NewAsync(Branch);

        await repository.CommitAsync("Change #31", "README.md", "ours\n");
        await repository.AdvanceBaseAsync("README.md", "theirs\n");

        var head = await repository.Commits.HeadAsync(repository.Directory);
        var merge = Merge(repository);

        var conflicted = await merge.TrialAsync(RunFor(repository));

        Assert.Equal(["README.md"], conflicted);
        Assert.Equal(head, await repository.Commits.HeadAsync(repository.Directory));
        Assert.False(await MergeInProgressAsync(repository));
    }

    [NeedsGitFact]
    public async Task StartAsync_BaseChangedTheSameLine_LeavesTheMarkersInTheFile()
    {
        using var repository = await TempOriginRepository.NewAsync(Branch);

        await repository.CommitAsync("Change #31", "README.md", "ours\n");
        await repository.AdvanceBaseAsync("README.md", "theirs\n");

        var merge = Merge(repository);

        var conflicted = await merge.StartAsync(RunFor(repository));

        Assert.Equal(["README.md"], conflicted);

        var text = await File.ReadAllTextAsync(Path.Combine(repository.Directory, "README.md"));

        Assert.Contains("<<<<<<< ", text);
        Assert.Contains(">>>>>>> ", text);
        Assert.True(await MergeInProgressAsync(repository));

        await merge.AbortAsync(repository.Directory);
    }

    [NeedsGitFact]
    public async Task StartAsync_MergeLeftOpen_ClosesItFirst()
    {
        // A resolved merge left open must not survive into the next Resolve: the step starts from a
        // fresh merge every time, so an earlier resolution cannot be mistaken for this one's work.
        using var repository = await TempOriginRepository.NewAsync(Branch);

        await repository.CommitAsync("Change #31", "README.md", "ours\n");
        await repository.AdvanceBaseAsync("README.md", "theirs\n");

        var merge = Merge(repository);

        await merge.StartAsync(RunFor(repository));

        await repository.WriteAsync("README.md", "resolved by hand\n");
        await repository.Git.RunAsync(repository.Directory, ["add", "README.md"]);

        var conflicted = await merge.StartAsync(RunFor(repository));

        Assert.Equal(["README.md"], conflicted);

        var text = await File.ReadAllTextAsync(Path.Combine(repository.Directory, "README.md"));

        Assert.Contains("<<<<<<< ", text);
        Assert.DoesNotContain("resolved by hand", text);

        await merge.AbortAsync(repository.Directory);
    }

    [NeedsGitFact]
    public async Task AbortAsync_AbortRefused_ForgetsTheMerge()
    {
        // git refuses to abort when the agent edited a file the merge had already staged. The merge
        // is forgotten anyway, so the next commit cannot conclude it.
        using var repository = await TempOriginRepository.NewAsync(Branch);

        await repository.CommitAsync("Change #31", "our-file.txt", "ours\n");
        await repository.AdvanceBaseAsync("their-file.txt", "theirs\n");

        var merge = Merge(repository);

        await merge.StartAsync(RunFor(repository));

        await repository.WriteAsync("their-file.txt", "edited after the clean merge\n");

        await merge.AbortAsync(repository.Directory);

        Assert.False(await MergeInProgressAsync(repository));
    }

    [NeedsGitFact]
    public async Task AbortAsync_AbortRefusedWithMarkersLeft_PutsTheFilesBackAsHeadHasThem()
    {
        // Forgetting the merge alone would leave the markers and the base's staged file for a failed
        // step's commit to take as ordinary work.
        using var repository = await TempOriginRepository.NewAsync(Branch);

        await repository.CommitAsync("Change #31", "README.md", "ours\n");
        await repository.AdvanceBaseAsync("README.md", "theirs\n");
        await repository.AdvanceBaseAsync("their-file.txt", "theirs\n");

        var merge = Merge(repository);

        Assert.Equal(["README.md"], await merge.StartAsync(RunFor(repository)));

        await repository.WriteAsync("their-file.txt", "edited after the clean merge\n");

        await merge.AbortAsync(repository.Directory);

        var status = await repository.Git.RunAsync(repository.Directory, ["status", "--porcelain"]);

        Assert.False(await MergeInProgressAsync(repository));
        Assert.Equal("", status.StandardOutput.Trim());
        var readme = await File.ReadAllTextAsync(Path.Combine(repository.Directory, "README.md"));

        Assert.DoesNotContain("<<<<<<< ", readme);
        Assert.DoesNotContain("theirs", readme);
        Assert.False(File.Exists(Path.Combine(repository.Directory, "their-file.txt")));
    }

    [Fact]
    public void MarkersIn_ResolvedFile_ReturnsNothing()
    {
        var directory = Directory.CreateTempSubdirectory("kn-markers-").FullName;

        try
        {
            File.WriteAllText(Path.Combine(directory, "resolved.txt"), "both sides kept\n");

            var marked = Merge(null).MarkersIn(directory, ["resolved.txt"]);

            Assert.Empty(marked);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void MarkersIn_FileWithAMarker_NamesIt()
    {
        var directory = Directory.CreateTempSubdirectory("kn-markers-").FullName;

        try
        {
            File.WriteAllText(
                Path.Combine(directory, "conflicted.txt"),
                "ours\n<<<<<<< HEAD\ntheirs\n>>>>>>> origin/main\n");

            var marked = Merge(null).MarkersIn(directory, ["conflicted.txt"]);

            Assert.Equal(["conflicted.txt"], marked);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void MarkersIn_MarkdownUnderline_IsNotAMarker()
    {
        // A line of equals signs alone underlines a Markdown heading, and is not a conflict marker.
        var directory = Directory.CreateTempSubdirectory("kn-markers-").FullName;

        try
        {
            File.WriteAllText(Path.Combine(directory, "heading.md"), "Title\n=======\nbody\n");

            var marked = Merge(null).MarkersIn(directory, ["heading.md"]);

            Assert.Empty(marked);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static BaseMerge Merge(TempOriginRepository? repository) =>
        new(
            repository?.Git ?? new GitRunner(new ProcessRunner(), NullLogger<GitRunner>.Instance),
            NullLogger<BaseMerge>.Instance);

    private static Run RunFor(TempOriginRepository repository) => new()
    {
        Id = "a3f21b9c",
        Repository = "someone/some-repo",
        CardNumber = 31,
        CardTitle = "Land catches a merge conflict",
        StartedAt = DateTimeOffset.UtcNow,
        Directory = repository.Directory,
        Branch = repository.Branch,
        BaseBranch = "main",
        BaseCommit = repository.BaseCommit,
        Steps = [],
    };

    private static async Task<bool> MergeInProgressAsync(TempOriginRepository repository)
    {
        var found = await repository.Git.TryRunAsync(
            repository.Directory, ["rev-parse", "-q", "--verify", "MERGE_HEAD"]);

        return found.Succeeded;
    }
}
