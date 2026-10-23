using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.Processes;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.Runs.StepRunning;
using KnowledgeNetwork.Orchestration.Workspaces;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.IntegrationTests.Runs.StepRunning;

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

        conflicted.ShouldBeEmpty();
        (await repository.Commits.HeadAsync(repository.Directory)).ShouldBe(head);
        (await MergeInProgressAsync(repository)).ShouldBeFalse();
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

        conflicted.ShouldBe(["README.md"]);
        (await repository.Commits.HeadAsync(repository.Directory)).ShouldBe(head);
        (await MergeInProgressAsync(repository)).ShouldBeFalse();
    }

    [Fact]
    public async Task TrialAsync_NetworkTimeoutSet_FetchesWithIt()
    {
        // The fetch of main takes the one network time limit, so the setting's own value must be
        // what git is given. The fetch is the trial's first git call, and throwing stops it there.
        var git = Substitute.For<IGitRunner>();
        git.RunAsync(
                Arg.Any<string>(),
                Arg.Any<IReadOnlyList<string>>(),
                Arg.Any<TimeSpan?>(),
                Arg.Any<CancellationToken>())
            .ThrowsAsync(new GitCommandException("the fetch failed"));

        var merge = new BaseMerge(
            git,
            Options.Create(new WorkspaceOptions { NetworkTimeoutSeconds = 123 }),
            NullLogger<BaseMerge>.Instance);

        var run = RunBuilder.WithSteps()
            .InDirectory("somewhere")
            .CutFrom("main", "9f3b0cb")
            .Build();

        await Should.ThrowAsync<GitCommandException>(() => merge.TrialAsync(run));

        await git.Received(1).RunAsync(
            "somewhere",
            Arg.Is<IReadOnlyList<string>>(args => args[0] == "fetch"),
            TimeSpan.FromSeconds(123),
            Arg.Any<CancellationToken>());
    }

    [NeedsGitFact]
    public async Task StartAsync_BaseChangedTheSameLine_LeavesTheMarkersInTheFile()
    {
        using var repository = await TempOriginRepository.NewAsync(Branch);

        await repository.CommitAsync("Change #31", "README.md", "ours\n");
        await repository.AdvanceBaseAsync("README.md", "theirs\n");

        var merge = Merge(repository);

        var conflicted = await merge.StartAsync(RunFor(repository));

        conflicted.ShouldBe(["README.md"]);

        var text = await File.ReadAllTextAsync(Path.Combine(repository.Directory, "README.md"));

        text.ShouldContain("<<<<<<< ", Case.Sensitive);
        text.ShouldContain(">>>>>>> ", Case.Sensitive);
        (await MergeInProgressAsync(repository)).ShouldBeTrue();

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

        conflicted.ShouldBe(["README.md"]);

        var text = await File.ReadAllTextAsync(Path.Combine(repository.Directory, "README.md"));

        text.ShouldContain("<<<<<<< ", Case.Sensitive);
        text.ShouldNotContain("resolved by hand", Case.Sensitive);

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

        (await MergeInProgressAsync(repository)).ShouldBeFalse();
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

        (await merge.StartAsync(RunFor(repository))).ShouldBe(["README.md"]);

        await repository.WriteAsync("their-file.txt", "edited after the clean merge\n");

        await merge.AbortAsync(repository.Directory);

        var status = await repository.Git.RunAsync(repository.Directory, ["status", "--porcelain"]);

        (await MergeInProgressAsync(repository)).ShouldBeFalse();
        status.StandardOutput.Trim().ShouldBe("");
        var readme = await File.ReadAllTextAsync(Path.Combine(repository.Directory, "README.md"));

        readme.ShouldNotContain("<<<<<<< ", Case.Sensitive);
        readme.ShouldNotContain("theirs", Case.Sensitive);
        File.Exists(Path.Combine(repository.Directory, "their-file.txt")).ShouldBeFalse();
    }

    [Fact]
    public void MarkersIn_ResolvedFile_ReturnsNothing()
    {
        var folder = new TempFolder("kn-markers-");
        var directory = folder.Path;

        try
        {
            File.WriteAllText(Path.Combine(directory, "resolved.txt"), "both sides kept\n");

            var marked = Merge(null).MarkersIn(directory, ["resolved.txt"]);

            marked.ShouldBeEmpty();
        }
        finally
        {
            folder.Dispose();
        }
    }

    [Fact]
    public void MarkersIn_FileWithAMarker_NamesIt()
    {
        var folder = new TempFolder("kn-markers-");
        var directory = folder.Path;

        try
        {
            File.WriteAllText(
                Path.Combine(directory, "conflicted.txt"),
                "ours\n<<<<<<< HEAD\ntheirs\n>>>>>>> origin/main\n");

            var marked = Merge(null).MarkersIn(directory, ["conflicted.txt"]);

            marked.ShouldBe(["conflicted.txt"]);
        }
        finally
        {
            folder.Dispose();
        }
    }

    [Fact]
    public void MarkersIn_MarkdownUnderline_IsNotAMarker()
    {
        // A line of equals signs alone underlines a Markdown heading, and is not a conflict marker.
        var folder = new TempFolder("kn-markers-");
        var directory = folder.Path;

        try
        {
            File.WriteAllText(Path.Combine(directory, "heading.md"), "Title\n=======\nbody\n");

            var marked = Merge(null).MarkersIn(directory, ["heading.md"]);

            marked.ShouldBeEmpty();
        }
        finally
        {
            folder.Dispose();
        }
    }

    private static BaseMerge Merge(TempOriginRepository? repository) =>
        new(
            repository?.Git ?? new GitRunner(new ProcessRunner(), NullLogger<GitRunner>.Instance),
            Options.Create(new WorkspaceOptions()),
            NullLogger<BaseMerge>.Instance);

    private static Run RunFor(TempOriginRepository repository) =>
        RunBuilder.WithSteps()
            .ForCard(31, "Land catches a merge conflict")
            .InDirectory(repository.Directory)
            .OnBranch(repository.Branch)
            .CutFrom("main", repository.BaseCommit)
            .Build();

    private static async Task<bool> MergeInProgressAsync(TempOriginRepository repository)
    {
        var found = await repository.Git.TryRunAsync(
            repository.Directory, ["rev-parse", "-q", "--verify", "MERGE_HEAD"]);

        return found.Succeeded;
    }
}
