using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.Processes;
using KnowledgeNetwork.Orchestration.Runs.BranchRecord;
using KnowledgeNetwork.Orchestration.TestSupport.Rules;
using KnowledgeNetwork.Orchestration.Workspaces;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.IntegrationTests.Runs.BranchRecord;

/// <summary>
/// The commit that ends a step, checked by asking git to read back what was written.
/// </summary>
/// <remarks>
/// A step ends in a git commit and that commit is the handoff, so the only assertion worth making
/// is that <em>git</em> agrees the commit says what we think it says. Trailers are not a
/// convention this project invented; git parses them, and a stray blank line breaks the block
/// silently, which is exactly the failure this suite exists to catch.
/// </remarks>
public sealed class StepCommitsTests : StepCommitsContract
{
    protected override async Task<(string Folder, IStepCommits Commits, IDisposable Repository)> NewRepositoryAsync()
    {
        if (!Toolchain.HasGit)
        {
            throw Xunit.Sdk.SkipException.ForSkip("git is not on PATH, and these tests write real commits.");
        }

        var repository = await TempRepository.NewAsync();

        return (repository.Path, repository.Commits, repository);
    }

    [NeedsGitFact]
    public async Task WriteAsync_Always_WritesTrailersGitCanRead()
    {
        using var repository = await TempRepository.NewAsync();

        await repository.Commits.WriteAsync(new StepCommitRequest
        {
            Directory = repository.Path,
            Subject = "Plan #31 — the agent steps",
            Body = "1. Read the card.\n2. Work out what to change.",
            Trailers =
            [
                new("Run-Id", "a3f21b9c"),
                new("Step", "understand"),
                new("Step-Base", "f6eba0c"),
                new("Card", "alwaysmiddle/KnowledgeNetwork-Code#31"),
                new("Agent", "claude-code 2.1.265"),
                new("Outcome", "succeeded"),
            ],
        });

        var trailers = await repository.TrailersOfHeadAsync();

        trailers["Run-Id"].ShouldBe("a3f21b9c");
        trailers["Step"].ShouldBe("understand");
        trailers["Card"].ShouldBe("alwaysmiddle/KnowledgeNetwork-Code#31");
        trailers["Outcome"].ShouldBe("succeeded");
    }

    [NeedsGitFact]
    public async Task WriteAsync_MarkdownBody_KeepsItIntact()
    {
        // Git's default message cleanup deletes every line beginning with "#". An agent writing
        // its summary in markdown produces those constantly, and losing them silently would mean
        // the record of a step quietly missing its headings.
        using var repository = await TempRepository.NewAsync();

        await repository.Commits.WriteAsync(new StepCommitRequest
        {
            Directory = repository.Path,
            Subject = "Change #31",
            Body = "## What changed\n\nThe reader now buffers.\n\n# Assumptions: none",
            Trailers = [new("Outcome", "succeeded")],
        });

        var message = await repository.MessageOfHeadAsync();

        message.ShouldContain("## What changed", Case.Sensitive);
        message.ShouldContain("# Assumptions: none", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task MeasureAsync_TwoFilesChanged_DescribesInWords()
    {
        using var repository = await TempRepository.NewAsync();

        var before = await repository.Commits.HeadAsync(repository.Path);

        await repository.WriteAsync("README.md", "start\nand more\n");
        await repository.WriteAsync("second.txt", "one\n");

        var after = await repository.Commits.WriteAsync(new StepCommitRequest
        {
            Directory = repository.Path,
            Subject = "Change #31",
            StageEverything = true,
        });

        var size = await repository.Commits.MeasureAsync(repository.Path, before, after);

        size.Files.ShouldBe(2);
        size.Describe().ShouldContain("2 files", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task MeasureAsync_AddedFile_CountsFilesAndLines()
    {
        using var repository = await TempRepository.NewAsync();

        var before = await repository.Commits.HeadAsync(repository.Path);

        await repository.WriteAsync("src/added.cs", "one\ntwo\nthree\n");

        var after = await repository.Commits.WriteAsync(new StepCommitRequest
        {
            Directory = repository.Path,
            Subject = "Plan #31",
            StageEverything = true,
        });

        var size = await repository.Commits.MeasureAsync(repository.Path, before, after);

        size.Files.ShouldBe(1);
        size.Added.ShouldBe(3);
        size.Removed.ShouldBe(0);
    }

    [Fact]
    public async Task PushAsync_NetworkTimeoutSet_PushesWithIt()
    {
        // The setting is the one time limit for a push, so the value it holds must be what git is
        // given.
        var git = Substitute.For<IGitRunner>();
        git.RunAsync(
                Arg.Any<string>(),
                Arg.Any<IReadOnlyList<string>>(),
                Arg.Any<TimeSpan?>(),
                Arg.Any<CancellationToken>())
            .Returns(new ProcessResult(0, "", ""));

        var commits = new StepCommits(
            git,
            Options.Create(new WorkspaceOptions { NetworkTimeoutSeconds = 123 }),
            NullLogger<StepCommits>.Instance);

        (await commits.PushAsync("somewhere", "run/31-the-agent-steps-0badcafe")).ShouldBeTrue();

        await git.Received(1).RunAsync(
            "somewhere",
            Arg.Is<IReadOnlyList<string>>(args => args.SequenceEqual(
                new[] { "push", "--set-upstream", "origin", "run/31-the-agent-steps-0badcafe" })),
            TimeSpan.FromSeconds(123),
            Arg.Any<CancellationToken>());
    }

    [NeedsGitFact]
    public async Task AnythingChangedAsync_SettingsFileChanged_ReturnsTrue()
    {
        // A run's card may add settings, which are the run's work even though they sit beside its
        // records.
        using var repository = await TempRepository.NewAsync();

        await repository.WriteAsync(".kncode/settings.json", "{}\n");

        (await repository.Commits.AnythingChangedAsync(repository.Path)).ShouldBeTrue();
    }

    [NeedsGitFact]
    public async Task AnythingChangedAsync_ProfileChanged_ReturnsTrue()
    {
        // ADR-012 §5 reviews a profile like code, so a change under profiles is not bookkeeping.
        using var repository = await TempRepository.NewAsync();

        await repository.WriteAsync(".kncode/profiles/reviewer.md", "a profile\n");

        (await repository.Commits.AnythingChangedAsync(repository.Path)).ShouldBeTrue();
    }

    [NeedsGitFact]
    public async Task AnythingChangedAsync_LockedFilesChanged_ReturnsTrue()
    {
        // The locked-files list sits beside the runs folder, but a change to it is work the run made.
        using var repository = await TempRepository.NewAsync();

        await repository.WriteAsync(".kncode/locked-files", "CLAUDE.md\n");

        (await repository.Commits.AnythingChangedAsync(repository.Path)).ShouldBeTrue();
    }

    [NeedsGitFact]
    public async Task MeasureAsync_OnlyBookkeepingCommitted_MeasuresNothing()
    {
        // The same rule asked the other way round, because the landing step decides whether to
        // open a pull request from this answer rather than from the one above.
        using var repository = await TempRepository.NewAsync();

        var before = await repository.Commits.HeadAsync(repository.Path);

        await repository.WriteAsync(".kncode/runs/a3f21b9c.md", "# Run a3f21b9c\n");

        var after = await repository.Commits.WriteAsync(new StepCommitRequest
        {
            Directory = repository.Path,
            Subject = "Plan #31",
            StageEverything = true,
        });

        var size = await repository.Commits.MeasureAsync(repository.Path, before, after);

        size.IsNothing.ShouldBeTrue();
        size.Describe().ShouldBe("no files");
    }

    [NeedsGitFact]
    public async Task MeasureAsync_SettingsFileCommitted_MeasuresIt()
    {
        using var repository = await TempRepository.NewAsync();

        var before = await repository.Commits.HeadAsync(repository.Path);

        await repository.WriteAsync(".kncode/settings.json", "{}\n");

        var after = await repository.Commits.WriteAsync(new StepCommitRequest
        {
            Directory = repository.Path,
            Subject = "Settings #31",
            StageEverything = true,
        });

        (await repository.Commits.MeasureAsync(repository.Path, before, after)).Files.ShouldBe(1);
    }

    [NeedsGitFact]
    public async Task MeasureAsync_ProfileCommitted_MeasuresIt()
    {
        using var repository = await TempRepository.NewAsync();

        var before = await repository.Commits.HeadAsync(repository.Path);

        await repository.WriteAsync(".kncode/profiles/reviewer.md", "a profile\n");

        var after = await repository.Commits.WriteAsync(new StepCommitRequest
        {
            Directory = repository.Path,
            Subject = "Profile #31",
            StageEverything = true,
        });

        (await repository.Commits.MeasureAsync(repository.Path, before, after)).Files.ShouldBe(1);
    }

    [NeedsGitFact]
    public async Task MeasureAsync_LockedFilesCommitted_MeasuresIt()
    {
        using var repository = await TempRepository.NewAsync();

        var before = await repository.Commits.HeadAsync(repository.Path);

        await repository.WriteAsync(".kncode/locked-files", "CLAUDE.md\n");

        var after = await repository.Commits.WriteAsync(new StepCommitRequest
        {
            Directory = repository.Path,
            Subject = "Locked files #31",
            StageEverything = true,
        });

        (await repository.Commits.MeasureAsync(repository.Path, before, after)).Files.ShouldBe(1);
    }

    [NeedsGitFact]
    public async Task DiffAsync_CommittedChange_NamesTheFileAndWhatChanged()
    {
        using var repository = await TempRepository.NewAsync();

        var before = await repository.Commits.HeadAsync(repository.Path);

        await repository.WriteAsync("src/Reader.cs", "one\ntwo\n");

        await repository.Commits.WriteAsync(new StepCommitRequest
        {
            Directory = repository.Path,
            Subject = "Change #31",
            StageEverything = true,
        });

        var diff = await repository.Commits.DiffAsync(repository.Path, before);

        diff.ShouldContain("src/Reader.cs", Case.Sensitive);
        diff.ShouldContain("+two", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task DiffAsync_NothingChanged_ReturnsEmpty()
    {
        using var repository = await TempRepository.NewAsync();

        var head = await repository.Commits.HeadAsync(repository.Path);

        (await repository.Commits.DiffAsync(repository.Path, head)).ShouldBe("");
    }

    [NeedsGitFact]
    public async Task DiffAsync_OnlyBookkeepingCommitted_ReturnsEmpty()
    {
        // The same rule the size and the changed-at-all question use: the run's own record is the
        // tool's bookkeeping, never work the run did, so a reviewer is not handed its churn as
        // though the agent had written it.
        using var repository = await TempRepository.NewAsync();

        var before = await repository.Commits.HeadAsync(repository.Path);

        await repository.WriteAsync(".kncode/runs/a3f21b9c.md", "# Run a3f21b9c\n");

        await repository.Commits.WriteAsync(new StepCommitRequest
        {
            Directory = repository.Path,
            Subject = "Review #31",
            StageEverything = true,
        });

        (await repository.Commits.DiffAsync(repository.Path, before)).ShouldBe("");
    }

    [NeedsGitFact]
    public async Task DiffAsync_SettingsFileCommitted_NamesIt()
    {
        using var repository = await TempRepository.NewAsync();

        var before = await repository.Commits.HeadAsync(repository.Path);

        await repository.WriteAsync(".kncode/settings.json", "{}\n");

        await repository.Commits.WriteAsync(new StepCommitRequest
        {
            Directory = repository.Path,
            Subject = "Settings #31",
            StageEverything = true,
        });

        (await repository.Commits.DiffAsync(repository.Path, before))
            .ShouldContain(".kncode/settings.json", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task DiffAsync_ProfileCommitted_NamesIt()
    {
        using var repository = await TempRepository.NewAsync();

        var before = await repository.Commits.HeadAsync(repository.Path);

        await repository.WriteAsync(".kncode/profiles/reviewer.md", "a profile\n");

        await repository.Commits.WriteAsync(new StepCommitRequest
        {
            Directory = repository.Path,
            Subject = "Profile #31",
            StageEverything = true,
        });

        (await repository.Commits.DiffAsync(repository.Path, before))
            .ShouldContain(".kncode/profiles/reviewer.md", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task DiffAsync_LockedFilesCommitted_NamesIt()
    {
        using var repository = await TempRepository.NewAsync();

        var before = await repository.Commits.HeadAsync(repository.Path);

        await repository.WriteAsync(".kncode/locked-files", "CLAUDE.md\n");

        await repository.Commits.WriteAsync(new StepCommitRequest
        {
            Directory = repository.Path,
            Subject = "Locked files #31",
            StageEverything = true,
        });

        (await repository.Commits.DiffAsync(repository.Path, before))
            .ShouldContain(".kncode/locked-files", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task WriteAsync_AlsoStagePathMissing_CommitsAndLogsWarning()
    {
        // A path named here is something carried alongside the step rather than the step's own
        // work. Whatever was going to write it may have failed quietly, and git refuses a pathspec
        // matching nothing — which without this would take the record of the step down with it.
        using var repository = await TempRepository.NewAsync();
        var log = new RecordingLogger<StepCommits>();
        var commits = new StepCommits(repository.Git, Options.Create(new WorkspaceOptions()), log);

        await commits.WriteAsync(new StepCommitRequest
        {
            Directory = repository.Path,
            Subject = "Plan #31",
            Body = "A plan.",
            AlsoStage = [".kncode/runs/never-written.md"],
        });

        (await repository.CommitCountAsync()).ShouldBe(2);
        log.Entries.ShouldContain(entry => entry.Level == LogLevel.Warning);
    }

    [NeedsGitFact]
    public async Task WriteAsync_AlsoStageNameWithBrackets_CommitsOnlyThatFile()
    {
        // A path here is a name on disk. Read as a pattern, "a[1].md" also matches "a1.md", and a
        // file the step never named would ride in its commit.
        using var repository = await TempRepository.NewAsync();

        await repository.WriteAsync("a[1].md", "named\n");
        await repository.WriteAsync("a1.md", "not named\n");

        await repository.Commits.WriteAsync(new StepCommitRequest
        {
            Directory = repository.Path,
            Subject = "Files left by the review #31",
            AlsoStage = ["a[1].md"],
        });

        var committed = await repository.Git.RunAsync(
            repository.Path, ["show", "--name-only", "--format=", "HEAD"]);

        committed.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries).ShouldBe(["a[1].md"]);
    }

    [NeedsGitFact]
    public async Task WriteAsync_AlsoStageDeletedFolder_CommitsEveryFileInItsDeletion()
    {
        // Landing clears the steps' words by naming their folder, so a folder must still stage
        // everything under it when paths are read literally.
        using var repository = await TempRepository.NewAsync();

        await repository.WriteAsync(".kncode/runs/a3f21b9c/001-plan-claude.md", "a plan\n");
        await repository.WriteAsync(".kncode/runs/a3f21b9c/002-edit-claude.md", "an edit\n");
        await repository.Git.RunAsync(repository.Path, ["add", "--all"]);
        await repository.Git.RunAsync(repository.Path, ["commit", "--message", "The steps' words"]);

        Directory.Delete(Path.Combine(repository.Path, ".kncode", "runs", "a3f21b9c"), recursive: true);

        await repository.Commits.WriteAsync(new StepCommitRequest
        {
            Directory = repository.Path,
            Subject = "Remove the run record now that #31 carries it",
            AlsoStage = [".kncode/runs/a3f21b9c"],
        });

        var left = await repository.Git.RunAsync(repository.Path, ["status", "--porcelain"]);

        left.StandardOutput.Trim().ShouldBe("");
    }

    [NeedsGitFact]
    public async Task RestoreAsync_ChangedAndAddedFiles_MatchesTheCommitAndLeavesHeadAlone()
    {
        // A retry moves files only: HEAD stays, so the branch keeps every attempt, and ignored folders survive.
        using var repository = await TempRepository.NewAsync();

        await repository.WriteAsync(".gitignore", "ignored/\n");
        await repository.WriteAsync("keep.txt", "keep\n");
        await repository.WriteAsync("change.txt", "before\n");

        await repository.Commits.WriteAsync(new StepCommitRequest
        {
            Directory = repository.Path,
            Subject = "The starting point",
            StageEverything = true,
        });

        var target = await repository.Commits.HeadAsync(repository.Path);

        await repository.WriteAsync("ignored/keep.bin", "ignore me\n");
        await repository.WriteAsync("added.txt", "added\n");
        await repository.WriteAsync("change.txt", "after\n");

        await repository.Commits.WriteAsync(new StepCommitRequest
        {
            Directory = repository.Path,
            Subject = "Add and change",
            StageEverything = true,
        });

        var head = await repository.Commits.HeadAsync(repository.Path);

        // Never committed, so only the clean removes it.
        await repository.WriteAsync("untracked.txt", "left behind\n");

        await repository.Commits.RestoreAsync(repository.Path, target);

        File.Exists(Path.Combine(repository.Path, "added.txt")).ShouldBeFalse();
        File.Exists(Path.Combine(repository.Path, "untracked.txt")).ShouldBeFalse();

        // Normalised, because git checks files out with the platform's line ending.
        var restored = await File.ReadAllTextAsync(Path.Combine(repository.Path, "change.txt"));

        restored.Replace("\r\n", "\n").ShouldBe("before\n");
        (await repository.Commits.HeadAsync(repository.Path)).ShouldBe(head);
        Directory.Exists(Path.Combine(repository.Path, "ignored")).ShouldBeTrue();
    }

    [NeedsGitFact]
    public async Task RestoreAsync_MergeInProgress_LeavesNoMergeOpen()
    {
        // A merge left open survives read-tree, and the next commit of any step would then become a
        // merge. A retry forgets it so a Resolve merges the base again from scratch.
        using var repository = await TempRepository.NewAsync();

        await LeaveAMergeOpenAsync(repository);

        var head = await repository.Commits.HeadAsync(repository.Path);

        await repository.Commits.RestoreAsync(repository.Path, head);

        var merge = await repository.Git.TryRunAsync(
            repository.Path, ["rev-parse", "-q", "--verify", "MERGE_HEAD"]);

        merge.Succeeded.ShouldBeFalse("a merge was left open");
    }

    [NeedsGitFact]
    public async Task WriteAsync_MergeInProgress_WritesAMergeCommit()
    {
        // A Resolve commits while the merge is open, and git concludes it as a merge with two
        // parents. The commit is the step's record and the merge's conclusion at once.
        using var repository = await TempRepository.NewAsync();

        await LeaveAMergeOpenAsync(repository);

        await repository.Commits.WriteAsync(new StepCommitRequest
        {
            Directory = repository.Path,
            Subject = "Resolve #31",
            StageEverything = true,
        });

        var parents = await repository.Git.RunAsync(
            repository.Path, ["rev-list", "--parents", "-n", "1", "HEAD"]);

        parents.StandardOutput.Trim().Split(' ').Length.ShouldBe(3);
    }

    [NeedsGitFact]
    public async Task ChangedPathsAsync_UnusualNamesNewFolderAndDeletion_NamesEachAsOnDiskAndStagesThem()
    {
        // The paths go straight back to git add when a Review's or a Check's leftovers are
        // committed apart. A name git would quote and escape ("caf\303\251.md") names no file
        // there, so the commit came out empty and the file fell into the next step's commit.
        using var repository = await TempRepository.NewAsync();

        await repository.WriteAsync("café.md", "accented\n");
        await repository.WriteAsync("two words.md", "spaced\n");
        await repository.WriteAsync("notes/deep/a.md", "in a folder git has never seen\n");
        File.Delete(Path.Combine(repository.Path, "README.md"));

        var paths = await repository.Commits.ChangedPathsAsync(repository.Path);

        paths.Order(StringComparer.Ordinal).ShouldBe(["README.md", "café.md", "notes/deep/a.md", "two words.md"]);

        await repository.Commits.WriteAsync(new StepCommitRequest
        {
            Directory = repository.Path,
            Subject = "Files left by the review #31",
            AlsoStage = paths,
        });

        (await repository.Commits.AnythingChangedAsync(repository.Path)).ShouldBeFalse();
    }

    [NeedsGitFact]
    public async Task ChangedPathsAsync_StagedRename_NamesBothSides()
    {
        // Committing only the new side would leave the old path's deletion behind for the next
        // step's commit to sweep up.
        using var repository = await TempRepository.NewAsync();

        await repository.Git.RunAsync(repository.Path, ["mv", "README.md", "GUIDE.md"]);

        var paths = await repository.Commits.ChangedPathsAsync(repository.Path);

        paths.Order(StringComparer.Ordinal).ShouldBe(["GUIDE.md", "README.md"]);
    }

    /// <summary>Leaves git mid-merge with the side branch, so MERGE_HEAD is present.</summary>
    private static async Task LeaveAMergeOpenAsync(TempRepository repository)
    {
        await repository.Git.RunAsync(repository.Path, ["checkout", "-b", "side"]);
        await repository.WriteAsync("side.txt", "side\n");
        await repository.Git.RunAsync(repository.Path, ["add", "--all"]);
        await repository.Git.RunAsync(repository.Path, ["commit", "--message", "Side"]);

        await repository.Git.RunAsync(repository.Path, ["checkout", "main"]);
        await repository.WriteAsync("main.txt", "main\n");
        await repository.Git.RunAsync(repository.Path, ["add", "--all"]);
        await repository.Git.RunAsync(repository.Path, ["commit", "--message", "Main"]);

        await repository.Git.RunAsync(repository.Path, ["merge", "--no-commit", "--no-ff", "side"]);
    }
}
