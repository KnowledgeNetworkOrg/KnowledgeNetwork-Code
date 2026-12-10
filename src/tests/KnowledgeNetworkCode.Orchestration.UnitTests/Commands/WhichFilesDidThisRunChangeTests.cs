using KnowledgeNetworkCode.Capabilities;
using KnowledgeNetworkCode.Orchestration.Commands;
using KnowledgeNetworkCode.Orchestration.Git;
using KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;
using KnowledgeNetworkCode.Orchestration.Runs.Coordination;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Commands;

public sealed class WhichFilesDidThisRunChangeTests
{
    private static readonly Caller Caller = new("caller-1", "The caller");

    [Fact]
    public async Task RunAsync_UnknownRun_RefusesAsNoSuchThing()
    {
        var commits = Substitute.For<IStepCommits>();

        var answer = await Ask(Substitute.For<IRunCoordinator>(), commits, "missing");

        answer.Facts.ShouldBeNull();
        answer.Refusal.ShouldNotBeNull();
        answer.Refusal!.Kind.ShouldBe(RefusalKind.NoSuchThing);
        answer.Refusal.Sentence.ShouldContain("missing");
        await NoCommitsAsked(commits);
    }

    // A queued run has no folder either, and the answer must still be "not started", not "let go".
    [Theory]
    [InlineData(null, null, true)]
    [InlineData("main", null, true)]
    [InlineData(null, "abc123", true)]
    [InlineData(null, null, false)]
    public async Task RunAsync_RunNotStarted_RefusesAsNoSuchThing(
        string? baseBranch, string? baseCommit, bool hasAFolder)
    {
        using var folder = new TempFolder();
        var run = RunBuilder.Usual().Build() with
        {
            BaseBranch = baseBranch,
            BaseCommit = baseCommit,
            Directory = hasAFolder ? folder.Path : null,
        };
        var coordinator = Substitute.For<IRunCoordinator>();
        coordinator.Find(run.Id).Returns(run);
        var commits = Substitute.For<IStepCommits>();

        var answer = await Ask(coordinator, commits, run.Id);

        answer.Refusal.ShouldNotBeNull();
        answer.Refusal!.Kind.ShouldBe(RefusalKind.NoSuchThing);
        answer.Refusal.Sentence.ShouldContain("has not been given a working copy");
        await NoCommitsAsked(commits);
    }

    [Fact]
    public async Task RunAsync_WorkingCopyLetGo_RefusesAsNoSuchThing()
    {
        var run = RunBuilder.Usual().CutFrom("main", "abc123").Build();
        var coordinator = Substitute.For<IRunCoordinator>();
        coordinator.Find(run.Id).Returns(run);
        var commits = Substitute.For<IStepCommits>();

        var answer = await Ask(coordinator, commits, run.Id);

        answer.Refusal.ShouldNotBeNull();
        answer.Refusal!.Kind.ShouldBe(RefusalKind.NoSuchThing);
        answer.Refusal.Sentence.ShouldContain("no longer has its working copy");
        answer.Refusal.Sentence.ShouldNotContain("pull request");
        await NoCommitsAsked(commits);
    }

    [Fact]
    public async Task RunAsync_WorkingCopyLetGoWithAPullRequest_NamesIt()
    {
        var run = RunBuilder.Usual()
            .CutFrom("main", "abc123")
            .OpeningPullRequest(12)
            .Build();
        var coordinator = Substitute.For<IRunCoordinator>();
        coordinator.Find(run.Id).Returns(run);
        var commits = Substitute.For<IStepCommits>();

        var answer = await Ask(coordinator, commits, run.Id);

        answer.Refusal.ShouldNotBeNull();
        answer.Refusal!.Kind.ShouldBe(RefusalKind.NoSuchThing);
        answer.Refusal.Sentence.ShouldContain("#12");
        await NoCommitsAsked(commits);
    }

    [Fact]
    public async Task RunAsync_FolderGone_RefusesAsNoSuchThing()
    {
        using var folder = new TempFolder();
        var missing = Path.Combine(folder.Path, "gone");
        var run = RunBuilder.Usual()
            .CutFrom("main", "abc123")
            .InDirectory(missing)
            .Build();
        var coordinator = Substitute.For<IRunCoordinator>();
        coordinator.Find(run.Id).Returns(run);
        var commits = Substitute.For<IStepCommits>();

        var answer = await Ask(coordinator, commits, run.Id);

        answer.Refusal.ShouldNotBeNull();
        answer.Refusal!.Kind.ShouldBe(RefusalKind.NoSuchThing);
        answer.Refusal.Sentence.ShouldContain("no longer on this computer");
        answer.Refusal.Sentence.ShouldNotContain(missing);
        await NoCommitsAsked(commits);
    }

    [Fact]
    public async Task RunAsync_GitFails_RefusesAsFailedWithGitsExplanation()
    {
        using var folder = new TempFolder();
        var run = RunBuilder.Usual()
            .CutFrom("main", "abc123")
            .InDirectory(folder.Path)
            .Build();
        var coordinator = Substitute.For<IRunCoordinator>();
        coordinator.Find(run.Id).Returns(run);
        var failure = new GitCommandException(
            "git failed", GitFailure.NotARepository, 128, "fatal: not a git repository");
        var commits = Substitute.For<IStepCommits>();
        commits.ChangedFilesAsync(folder.Path, "main", "abc123", Arg.Any<CancellationToken>())
            .Returns<Task<IReadOnlyList<ChangedFile>>>(_ =>
                Task.FromException<IReadOnlyList<ChangedFile>>(failure));

        var answer = await Ask(coordinator, commits, run.Id);

        answer.Refusal.ShouldNotBeNull();
        answer.Refusal!.Kind.ShouldBe(RefusalKind.Failed);
        answer.Refusal.Sentence.ShouldContain("could not be worked out");
        answer.Refusal.Sentence.ShouldContain(failure.Explanation);
    }

    [Fact]
    public async Task RunAsync_GitFailsInAWayTheToolDoesNotKnow_KeepsGitsOwnWordsOut()
    {
        using var folder = new TempFolder();
        var run = RunBuilder.Usual()
            .CutFrom("main", "abc123")
            .InDirectory(folder.Path)
            .Build();
        var coordinator = Substitute.For<IRunCoordinator>();
        coordinator.Find(run.Id).Returns(run);
        var failure = new GitCommandException(
            "git failed",
            GitFailure.Unknown,
            128,
            $"fatal: detected dubious ownership in repository at '{folder.Path}'");
        var commits = Substitute.For<IStepCommits>();
        commits.ChangedFilesAsync(folder.Path, "main", "abc123", Arg.Any<CancellationToken>())
            .Returns<Task<IReadOnlyList<ChangedFile>>>(_ =>
                Task.FromException<IReadOnlyList<ChangedFile>>(failure));

        var answer = await Ask(coordinator, commits, run.Id);

        answer.Refusal.ShouldNotBeNull();
        answer.Refusal!.Kind.ShouldBe(RefusalKind.Failed);
        answer.Refusal.Sentence.ShouldContain("could not be worked out");
        answer.Refusal.Sentence.ShouldNotContain(folder.Path);
        answer.Refusal.Sentence.ShouldNotContain("dubious");
    }

    [Fact]
    public async Task RunAsync_FolderGoesBeforeGitAnswers_RefusesAsNoSuchThing()
    {
        var folder = new TempFolder();
        var run = RunBuilder.Usual()
            .CutFrom("main", "abc123")
            .InDirectory(folder.Path)
            .Build();
        var coordinator = Substitute.For<IRunCoordinator>();
        coordinator.Find(run.Id).Returns(run);
        var commits = Substitute.For<IStepCommits>();
        commits.ChangedFilesAsync(folder.Path, "main", "abc123", Arg.Any<CancellationToken>())
            .Returns<Task<IReadOnlyList<ChangedFile>>>(_ =>
            {
                folder.Dispose();

                return Task.FromException<IReadOnlyList<ChangedFile>>(
                    new GitCommandException("git could not start", GitFailure.CouldNotRunGit));
            });

        var answer = await Ask(coordinator, commits, run.Id);

        answer.Refusal.ShouldNotBeNull();
        answer.Refusal!.Kind.ShouldBe(RefusalKind.NoSuchThing);
        answer.Refusal.Sentence.ShouldContain("no longer on this computer");
    }

    [Fact]
    public async Task RunAsync_RunWithChanges_GivesEachPathWithItsKind()
    {
        using var folder = new TempFolder();
        var run = RunBuilder.Usual()
            .CutFrom("main", "abc123")
            .InDirectory(folder.Path)
            .Build();
        IReadOnlyList<ChangedFile> files =
        [
            new ChangedFile("src/a.cs", FileChange.Added),
            new ChangedFile("src/b.cs", FileChange.Changed),
            new ChangedFile("src/c.cs", FileChange.Removed),
        ];
        var coordinator = Substitute.For<IRunCoordinator>();
        coordinator.Find(run.Id).Returns(run);
        var commits = Substitute.For<IStepCommits>();
        commits.ChangedFilesAsync(folder.Path, "main", "abc123", Arg.Any<CancellationToken>())
            .Returns(files);

        var answer = await Ask(coordinator, commits, run.Id);

        answer.Refusal.ShouldBeNull();

        var facts = answer.Facts.ShouldBeOfType<RunChangedFiles>();

        facts.Run.ShouldBe(run.Id);
        facts.CardNumber.ShouldBe(run.CardNumber);
        facts.Count.ShouldBe(3);
        facts.Files.ShouldBe(files);
        await commits.Received(1).ChangedFilesAsync(
            folder.Path, "main", "abc123", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RunAsync_RunWithNoChanges_GivesAnEmptyList()
    {
        using var folder = new TempFolder();
        var run = RunBuilder.Usual()
            .CutFrom("main", "abc123")
            .InDirectory(folder.Path)
            .Build();
        var coordinator = Substitute.For<IRunCoordinator>();
        coordinator.Find(run.Id).Returns(run);
        var commits = Substitute.For<IStepCommits>();
        commits.ChangedFilesAsync(folder.Path, "main", "abc123", Arg.Any<CancellationToken>())
            .Returns([]);

        var answer = await Ask(coordinator, commits, run.Id);

        answer.Refusal.ShouldBeNull();

        var facts = answer.Facts.ShouldBeOfType<RunChangedFiles>();

        facts.Count.ShouldBe(0);
        facts.Files.ShouldBeEmpty();
    }

    private static Task NoCommitsAsked(IStepCommits commits) =>
        commits.DidNotReceive().ChangedFilesAsync(
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<CancellationToken>());

    private static Task<CommandAnswer> Ask(
        IRunCoordinator coordinator, IStepCommits commits, string id) =>
        new CommandCatalogue(
                [new WhichFilesDidThisRunChange(coordinator, commits)],
                NullLogger<CommandCatalogue>.Instance,
                new HeldResults())
            .RunAsync(
                "which_files_did_this_run_change",
                new Dictionary<string, string> { ["run"] = id },
                Caller,
                CancellationToken.None);
}
