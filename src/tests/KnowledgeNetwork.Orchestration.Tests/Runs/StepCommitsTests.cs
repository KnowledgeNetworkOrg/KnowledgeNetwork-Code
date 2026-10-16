using KnowledgeNetwork.Orchestration.Runs;
using Microsoft.Extensions.Logging;

namespace KnowledgeNetwork.Orchestration.Tests.Runs;

/// <summary>
/// The commit that ends a step, checked by asking git to read back what was written.
/// </summary>
/// <remarks>
/// A step ends in a git commit and that commit is the handoff, so the only assertion worth making
/// is that <em>git</em> agrees the commit says what we think it says. Trailers are not a
/// convention this project invented; git parses them, and a stray blank line breaks the block
/// silently, which is exactly the failure this suite exists to catch.
/// </remarks>
public sealed class StepCommitsTests
{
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

        Assert.Equal("a3f21b9c", trailers["Run-Id"]);
        Assert.Equal("understand", trailers["Step"]);
        Assert.Equal("alwaysmiddle/KnowledgeNetwork-Code#31", trailers["Card"]);
        Assert.Equal("succeeded", trailers["Outcome"]);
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

        Assert.Contains("## What changed", message);
        Assert.Contains("# Assumptions: none", message);
    }

    [NeedsGitFact]
    public async Task WriteAsync_NothingChanged_StillCommits()
    {
        // The step that only thinks still has to leave something behind: its words live in a file
        // sealed by this commit, and a step that leaves nothing behind cannot be examined.
        using var repository = await TempRepository.NewAsync();

        await repository.Commits.WriteAsync(new StepCommitRequest
        {
            Directory = repository.Path,
            Subject = "Plan #31",
            Body = "A plan and nothing else.",
            StageEverything = false,
        });

        Assert.Equal(2, await repository.CommitCountAsync());
    }

    [NeedsGitFact]
    public async Task WriteAsync_StageEverythingOff_LeavesWorkingCopyAlone()
    {
        // Understand is told not to edit. If it swept up files anyway, the fact that it disobeyed
        // would vanish into the next step's commit.
        using var repository = await TempRepository.NewAsync();

        await repository.WriteAsync("stray.txt", "the agent should not have written this");

        await repository.Commits.WriteAsync(new StepCommitRequest
        {
            Directory = repository.Path,
            Subject = "Plan #31",
            Body = "A plan.",
            StageEverything = false,
        });

        Assert.True(await repository.Commits.AnythingChangedAsync(repository.Path));
    }

    [NeedsGitFact]
    public async Task WriteAsync_StageEverythingOn_CommitsWorkingCopy()
    {
        using var repository = await TempRepository.NewAsync();

        var before = await repository.Commits.HeadAsync(repository.Path);

        await repository.WriteAsync("src/added.cs", "one\ntwo\nthree\n");

        var after = await repository.Commits.WriteAsync(new StepCommitRequest
        {
            Directory = repository.Path,
            Subject = "Change #31",
            Body = "Added a file.",
            StageEverything = true,
        });

        Assert.False(await repository.Commits.AnythingChangedAsync(repository.Path));

        var size = await repository.Commits.MeasureAsync(repository.Path, before, after);

        Assert.Equal(1, size.Files);
        Assert.Equal(3, size.Added);
        Assert.Equal(0, size.Removed);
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

        Assert.Equal(2, size.Files);
        Assert.Contains("2 files", size.Describe());
    }

    [NeedsGitFact]
    public async Task PushAsync_NoRemote_ReportsFailure()
    {
        // A run's working copy always has a remote in production, but the push method must never
        // assume that: a step that otherwise succeeded must not crash because the network is the
        // one thing that did not cooperate.
        using var repository = await TempRepository.NewAsync();

        var pushed = await repository.Commits.PushAsync(repository.Path, "main");

        Assert.False(pushed);
    }

    [NeedsGitFact]
    public async Task AnythingChangedAsync_OnlyBookkeepingChanged_ReturnsFalse()
    {
        // The run writes its own record into the working copy and commits it on purpose. Without
        // the path filter, a run whose agent changed nothing would look as though it had changed
        // one file, and would open a pointless pull request rather than saying it changed nothing.
        using var repository = await TempRepository.NewAsync();

        await repository.WriteAsync(".kncode/runs/a3f21b9c.md", "# Run a3f21b9c\n");

        Assert.False(await repository.Commits.AnythingChangedAsync(repository.Path));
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

        Assert.True(size.IsNothing);
        Assert.Equal("no files", size.Describe());
    }

    [NeedsGitFact]
    public async Task WriteAsync_AlsoStageWithEverythingOff_CommitsOnlyThatPath()
    {
        // The step that is only supposed to have thought still has to carry the run's record
        // forward, and that record cannot ride on the flag which exists to stop such a step
        // committing files. Everything else it finds must still be left where it is.
        using var repository = await TempRepository.NewAsync();

        await repository.WriteAsync(".kncode/runs/a3f21b9c.md", "# Run a3f21b9c\n");
        await repository.WriteAsync("stray.txt", "the agent should not have written this");

        await repository.Commits.WriteAsync(new StepCommitRequest
        {
            Directory = repository.Path,
            Subject = "Plan #31",
            Body = "A plan.",
            StageEverything = false,
            AlsoStage = [".kncode/runs/a3f21b9c.md"],
        });

        var committed = await repository.Git.RunAsync(
            repository.Path, ["show", "--name-only", "--format=", "HEAD"]);

        Assert.Contains(".kncode/runs/a3f21b9c.md", committed.StandardOutput);
        Assert.DoesNotContain("stray.txt", committed.StandardOutput);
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

        Assert.Contains("src/Reader.cs", diff);
        Assert.Contains("+two", diff);
    }

    [NeedsGitFact]
    public async Task DiffAsync_NothingChanged_ReturnsEmpty()
    {
        using var repository = await TempRepository.NewAsync();

        var head = await repository.Commits.HeadAsync(repository.Path);

        Assert.Equal("", await repository.Commits.DiffAsync(repository.Path, head));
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

        Assert.Equal("", await repository.Commits.DiffAsync(repository.Path, before));
    }

    [NeedsGitFact]
    public async Task FileAsync_CommittedFile_ReturnsItsText()
    {
        // A step's words live in its own file, sealed by its commit, so this is how a later step
        // reads them back — and how landing finds the assumptions.
        using var repository = await TempRepository.NewAsync();

        await repository.WriteAsync(
            ".kncode/runs/a3f21b9c/002-plan-claude.md", "1. Read the card.\n2. Change the reader.\n");

        var commit = await repository.Commits.WriteAsync(new StepCommitRequest
        {
            Directory = repository.Path,
            Subject = "Plan #31",
            StageEverything = true,
            Trailers = [new("Outcome", "succeeded")],
        });

        var file = await repository.Commits.FileAsync(
            repository.Path, commit, ".kncode/runs/a3f21b9c/002-plan-claude.md");

        Assert.Contains("1. Read the card.", file);
        Assert.Contains("2. Change the reader.", file);
    }

    [NeedsGitFact]
    public async Task FileAsync_PathNotInCommit_ReturnsEmpty()
    {
        // An old run has no files; absence is normal and means the words are wherever they always
        // were, never an error for the step that went looking.
        using var repository = await TempRepository.NewAsync();

        var commit = await repository.Commits.HeadAsync(repository.Path);

        Assert.Equal(
            "",
            await repository.Commits.FileAsync(
                repository.Path, commit, ".kncode/runs/a3f21b9c/002-plan-claude.md"));
    }

    [NeedsGitFact]
    public async Task FileAsync_CommitNotInRepository_ReturnsEmpty()
    {
        using var repository = await TempRepository.NewAsync();

        Assert.Equal(
            "",
            await repository.Commits.FileAsync(
                repository.Path,
                "deadbeefdeadbeefdeadbeefdeadbeefdeadbeef",
                ".kncode/runs/a3f21b9c/002-plan-claude.md"));
    }

    [NeedsGitFact]
    public async Task WriteAsync_AlsoStagePathMissing_CommitsAndLogsWarning()
    {
        // A path named here is something carried alongside the step rather than the step's own
        // work. Whatever was going to write it may have failed quietly, and git refuses a pathspec
        // matching nothing — which without this would take the record of the step down with it.
        using var repository = await TempRepository.NewAsync();
        var log = new RecordingLogger<StepCommits>();
        var commits = new StepCommits(repository.Git, log);

        await commits.WriteAsync(new StepCommitRequest
        {
            Directory = repository.Path,
            Subject = "Plan #31",
            Body = "A plan.",
            AlsoStage = [".kncode/runs/never-written.md"],
        });

        Assert.Equal(2, await repository.CommitCountAsync());
        Assert.Contains(log.Entries, entry => entry.Level == LogLevel.Warning);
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

        Assert.Equal(["a[1].md"], committed.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries));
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

        Assert.Equal("", left.StandardOutput.Trim());
    }

    [NeedsGitFact]
    public async Task AnythingChangedAsync_CleanThenUntrackedFile_FalseThenTrue()
    {
        // Only the working copy can answer "did this run change anything": whether a model edits
        // through the shell or through the file tools is the model's own habit, so the agent's
        // own account of itself cannot be trusted for this.
        using var repository = await TempRepository.NewAsync();

        Assert.False(await repository.Commits.AnythingChangedAsync(repository.Path));

        await repository.WriteAsync("untracked.txt", "git has never heard of this file");

        Assert.True(await repository.Commits.AnythingChangedAsync(repository.Path));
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

        Assert.False(File.Exists(Path.Combine(repository.Path, "added.txt")));
        Assert.False(File.Exists(Path.Combine(repository.Path, "untracked.txt")));

        // Normalised, because git checks files out with the platform's line ending.
        var restored = await File.ReadAllTextAsync(Path.Combine(repository.Path, "change.txt"));

        Assert.Equal("before\n", restored.Replace("\r\n", "\n"));
        Assert.Equal(head, await repository.Commits.HeadAsync(repository.Path));
        Assert.True(Directory.Exists(Path.Combine(repository.Path, "ignored")));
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

        Assert.False(merge.Succeeded, "a merge was left open");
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

        Assert.Equal(3, parents.StandardOutput.Trim().Split(' ').Length);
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

        Assert.Equal(
            ["README.md", "café.md", "notes/deep/a.md", "two words.md"],
            paths.Order(StringComparer.Ordinal));

        await repository.Commits.WriteAsync(new StepCommitRequest
        {
            Directory = repository.Path,
            Subject = "Files left by the review #31",
            AlsoStage = paths,
        });

        Assert.False(await repository.Commits.AnythingChangedAsync(repository.Path));
    }

    [NeedsGitFact]
    public async Task ChangedPathsAsync_RunRecordAndLockedList_LeavesOutOnlyTheRecord()
    {
        // The locked-files list sits beside the runs' records, but a change to it is a stray edit
        // like any other: it must be committed apart so the Held trailer that names it is true.
        using var repository = await TempRepository.NewAsync();

        await repository.WriteAsync(".kncode/runs/a3f21b9c.md", "# Run a3f21b9c\n");
        await repository.WriteAsync(".kncode/locked-files", "CLAUDE.md\n");

        var paths = await repository.Commits.ChangedPathsAsync(repository.Path);

        Assert.Equal([".kncode/locked-files"], paths);
    }

    [NeedsGitFact]
    public async Task ChangedPathsAsync_StagedRename_NamesBothSides()
    {
        // Committing only the new side would leave the old path's deletion behind for the next
        // step's commit to sweep up.
        using var repository = await TempRepository.NewAsync();

        await repository.Git.RunAsync(repository.Path, ["mv", "README.md", "GUIDE.md"]);

        var paths = await repository.Commits.ChangedPathsAsync(repository.Path);

        Assert.Equal(["GUIDE.md", "README.md"], paths.Order(StringComparer.Ordinal));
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
