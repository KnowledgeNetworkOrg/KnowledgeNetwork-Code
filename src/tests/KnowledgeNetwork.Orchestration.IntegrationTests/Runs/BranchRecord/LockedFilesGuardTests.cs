using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.Runs.BranchRecord;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.IntegrationTests.Runs.BranchRecord;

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

        var held = await guard.HeldAsync(repository.Path, await RunAtAsync(repository), "Fix the reader");

        held.Order(StringComparer.Ordinal).ShouldBe(["CLAUDE.md", "docs/ADR-014-new.md"]);
    }

    [NeedsGitFact]
    public async Task HeldAsync_NoListInTheCommit_HoldsNothing()
    {
        using var repository = await TempRepository.NewAsync();
        var guard = new LockedFilesGuard(repository.Git);

        await repository.WriteAsync("CLAUDE.md", "rules\n");

        (await guard.HeldAsync(repository.Path, await RunAtAsync(repository), "")).ShouldBeEmpty();
    }

    [NeedsGitFact]
    public async Task HeldAsync_ListItselfChanged_HoldsIt()
    {
        // A run that edits the list cannot unlock a file in the same change.
        using var repository = await RepositoryWithListAsync();
        var guard = new LockedFilesGuard(repository.Git);

        await repository.WriteAsync(LockedFiles.ListPath, "[locked]\n");
        await repository.WriteAsync("CLAUDE.md", "rules, rewritten\n");

        var held = await guard.HeldAsync(repository.Path, await RunAtAsync(repository), "");

        held.Order(StringComparer.Ordinal).ShouldBe([".kncode/locked-files", "CLAUDE.md"]);
    }

    [NeedsGitFact]
    public async Task HeldAsync_FileTheCardNames_KeepsIt()
    {
        using var repository = await RepositoryWithListAsync();
        var guard = new LockedFilesGuard(repository.Git);

        await repository.WriteAsync("start.cmd", "echo faster\n");

        (await guard.HeldAsync(repository.Path, await RunAtAsync(repository), "Make start.cmd faster")).ShouldBeEmpty();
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

        (await guard.HeldAsync(repository.Path, await RunAtAsync(repository), "Resolve the conflict")).ShouldBeEmpty();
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

        (await guard.HeldAsync(repository.Path, await RunAtAsync(repository), "Resolve the conflict")).ShouldBe(["CLAUDE.md"]);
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

    [NeedsGitFact]
    public async Task AllowedVersionAsync_NoAllow_IsTheBasesVersion()
    {
        using var repository = await RepositoryWithListAsync();
        var guard = new LockedFilesGuard(repository.Git);
        var basis = await HeadAsync(repository);

        await repository.WriteAsync("CLAUDE.md", "rules, rewritten\n");

        var allowed = await guard.AllowedVersionAsync(repository.Path, Run(basis), "CLAUDE.md");

        (await TextOfAsync(repository, allowed)).ShouldBe("rules\n");
        allowed.EarlierAllowNoLongerApplies.ShouldBeFalse();
    }

    [NeedsGitFact]
    public async Task AllowedVersionAsync_AfterAnAllow_IsTheContentAtTheAnswer()
    {
        using var repository = await RepositoryWithListAsync();
        var guard = new LockedFilesGuard(repository.Git);
        var basis = await HeadAsync(repository);

        await repository.WriteAsync("CLAUDE.md", "rules, allowed\n");
        var answer = await repository.Commits.WriteAsync(new StepCommitRequest
        {
            Directory = repository.Path,
            Subject = "Approve #1",
            StageEverything = true,
        });

        var allowed = await guard.AllowedVersionAsync(
            repository.Path, Run(basis, AtAPause(answer, RunStepOrigin.LockedFiles, DecideAnswer.Allow)), "CLAUDE.md");

        (await TextOfAsync(repository, allowed)).ShouldBe("rules, allowed\n");
        allowed.EarlierAllowNoLongerApplies.ShouldBeFalse();
    }

    [NeedsGitFact]
    public async Task AllowedVersionAsync_AllowedFileWithAByteOrderMark_StaysAllowed()
    {
        // No newer base touched the file, so the Allow is its exact bytes; a merge would decode the
        // mark away and report the Allow as lapsed.
        using var repository = await RepositoryWithListAsync();
        var guard = new LockedFilesGuard(repository.Git);
        var basis = await HeadAsync(repository);

        byte[] allowedBytes = [0xEF, 0xBB, 0xBF, (byte)'r', (byte)'u', (byte)'l', (byte)'e', (byte)'s', 0x0A];
        await File.WriteAllBytesAsync(Path.Combine(repository.Path, "CLAUDE.md"), allowedBytes);
        var answer = await repository.Commits.WriteAsync(new StepCommitRequest
        {
            Directory = repository.Path,
            Subject = "Approve #1",
            StageEverything = true,
        });

        var run = Run(basis, AtAPause(answer, RunStepOrigin.LockedFiles, DecideAnswer.Allow));

        var allowed = await guard.AllowedVersionAsync(repository.Path, run, "CLAUDE.md");

        allowed.Revision.ShouldBe(answer);
        allowed.EarlierAllowNoLongerApplies.ShouldBeFalse();
        (await guard.UnallowedAsync(repository.Path, run, "")).ShouldBeEmpty();
    }

    [NeedsGitFact]
    public async Task AllowedVersionAsync_NewerBaseChangedElsewhere_KeepsTheAllowedChange()
    {
        using var repository = await TempOriginRepository.NewAsync("run/1-locked-files");
        var guard = new LockedFilesGuard(repository.Git);

        await repository.AdvanceBaseAsync(LockedFiles.ListPath, List);
        await repository.AdvanceBaseAsync("CLAUDE.md", "one\ntwo\nthree\n");
        await repository.Git.RunAsync(repository.Directory, ["fetch", "origin"]);
        await repository.Git.RunAsync(repository.Directory, ["merge", "--ff-only", "origin/main"]);

        var answer = await repository.CommitAsync("Approve", "CLAUDE.md", "one allowed\ntwo\nthree\n");

        await repository.AdvanceBaseAsync("CLAUDE.md", "one\ntwo\nthree from the base\n");
        await repository.Git.RunAsync(repository.Directory, ["fetch", "origin"]);
        await repository.Git.RunAsync(repository.Directory, ["merge", "--no-edit", "origin/main"]);

        var run = Run(repository.BaseCommit, AtAPause(answer, RunStepOrigin.LockedFiles, DecideAnswer.Allow)) with { BaseBranch = "main" };

        var allowed = await guard.AllowedVersionAsync(repository.Directory, run, "CLAUDE.md");

        (await TextOfAsync(repository, allowed)).ShouldBe("one allowed\ntwo\nthree from the base\n");
        allowed.EarlierAllowNoLongerApplies.ShouldBeFalse();
    }

    [NeedsGitFact]
    public async Task AllowedVersionAsync_AllowedChangeDoesNotApply_IsTheNewerBaseAndSaysSo()
    {
        using var repository = await TempOriginRepository.NewAsync("run/1-locked-files");
        var guard = new LockedFilesGuard(repository.Git);

        await repository.AdvanceBaseAsync(LockedFiles.ListPath, List);
        await repository.AdvanceBaseAsync("CLAUDE.md", "one\ntwo\nthree\n");
        await repository.Git.RunAsync(repository.Directory, ["fetch", "origin"]);
        await repository.Git.RunAsync(repository.Directory, ["merge", "--ff-only", "origin/main"]);

        var answer = await repository.CommitAsync("Approve", "CLAUDE.md", "one allowed\ntwo\nthree\n");

        await repository.AdvanceBaseAsync("CLAUDE.md", "one from the base\ntwo\nthree\n");
        await repository.Git.RunAsync(repository.Directory, ["fetch", "origin"]);
        await repository.Git.TryRunAsync(repository.Directory, ["merge", "--no-edit", "origin/main"]);
        await repository.WriteAsync("CLAUDE.md", "one from the base\ntwo\nthree\n");
        await repository.Git.RunAsync(repository.Directory, ["add", "CLAUDE.md"]);
        await repository.Git.RunAsync(repository.Directory, ["commit", "--no-edit"]);

        var run = Run(repository.BaseCommit, AtAPause(answer, RunStepOrigin.LockedFiles, DecideAnswer.Allow)) with { BaseBranch = "main" };

        var allowed = await guard.AllowedVersionAsync(repository.Directory, run, "CLAUDE.md");

        (await TextOfAsync(repository, allowed)).ShouldBe("one from the base\ntwo\nthree\n");
        allowed.EarlierAllowNoLongerApplies.ShouldBeTrue();
    }

    [NeedsGitFact]
    public async Task UnallowedAsync_LockedFileChangedByAnyCommit_IsHeld()
    {
        using var repository = await RepositoryWithListAsync();
        var guard = new LockedFilesGuard(repository.Git);
        var basis = await HeadAsync(repository);

        await repository.WriteAsync("CLAUDE.md", "rules, rewritten\n");
        await repository.WriteAsync("src/reader.cs", "code\n");
        await CommitAsync(repository, "A step's change");

        (await guard.UnallowedAsync(repository.Path, Run(basis), "")).ShouldBe(["CLAUDE.md"]);
    }

    [NeedsGitFact]
    public async Task UnallowedAsync_AllowedFileLeftAsAllowed_IsNotHeldAndChangedAgainIs()
    {
        using var repository = await RepositoryWithListAsync();
        var guard = new LockedFilesGuard(repository.Git);
        var basis = await HeadAsync(repository);

        await repository.WriteAsync("CLAUDE.md", "rules, allowed\n");
        var answer = await repository.Commits.WriteAsync(new StepCommitRequest
        {
            Directory = repository.Path,
            Subject = "Approve #1",
            StageEverything = true,
        });

        var run = Run(basis, AtAPause(answer, RunStepOrigin.LockedFiles, DecideAnswer.Allow));

        (await guard.UnallowedAsync(repository.Path, run, "")).ShouldBeEmpty();

        await repository.WriteAsync("CLAUDE.md", "rules, changed after the allow\n");
        await CommitAsync(repository, "A later change");

        (await guard.UnallowedAsync(repository.Path, run, "")).ShouldBe(["CLAUDE.md"]);
    }

    [NeedsGitFact]
    public async Task UnallowedAsync_BaseMergeBroughtALockedFileIn_IsNotHeld()
    {
        using var repository = await TempOriginRepository.NewAsync("run/1-locked-files");
        var guard = new LockedFilesGuard(repository.Git);

        await repository.AdvanceBaseAsync(LockedFiles.ListPath, List);
        await repository.AdvanceBaseAsync("CLAUDE.md", "rules\n");
        await repository.Git.RunAsync(repository.Directory, ["fetch", "origin"]);
        await repository.Git.RunAsync(repository.Directory, ["merge", "--ff-only", "origin/main"]);

        await repository.AdvanceBaseAsync("docs/ADR-099.md", "a decision from the base\n");
        await repository.Git.RunAsync(repository.Directory, ["fetch", "origin"]);
        await repository.Git.RunAsync(repository.Directory, ["merge", "--no-edit", "origin/main"]);

        var run = Run(repository.BaseCommit) with { BaseBranch = "main" };

        (await guard.UnallowedAsync(repository.Directory, run, "")).ShouldBeEmpty();
    }

    [NeedsGitFact]
    public async Task UnallowedAsync_FileNamedByTheCard_IsNotHeld()
    {
        using var repository = await TempRepository.NewAsync();
        var guard = new LockedFilesGuard(repository.Git);

        await repository.WriteAsync(LockedFiles.ListPath, "[named by the card]\nstart.cmd\n");
        await CommitAsync(repository, "The list");
        var basis = await HeadAsync(repository);

        await repository.WriteAsync("start.cmd", "echo faster\n");
        await CommitAsync(repository, "A step's change");

        (await guard.UnallowedAsync(repository.Path, Run(basis), "Make start.cmd faster")).ShouldBeEmpty();
    }

    [NeedsGitFact]
    public async Task RestoreAllowedAsync_MixedFiles_WritesOrRemovesThem()
    {
        using var repository = await RepositoryWithListAsync();
        var guard = new LockedFilesGuard(repository.Git);
        var basis = await HeadAsync(repository);

        await repository.WriteAsync("CLAUDE.md", "rules, rewritten\n");
        await repository.WriteAsync("docs/ADR-014.md", "a new decision\n");
        await CommitAsync(repository, "A step's change");

        await guard.RestoreAllowedAsync(
            repository.Path, Run(basis), ["CLAUDE.md", "docs/ADR-014.md"]);

        (await File.ReadAllTextAsync(Path.Combine(repository.Path, "CLAUDE.md"))).ShouldBe("rules\n");
        File.Exists(Path.Combine(repository.Path, "docs", "ADR-014.md")).ShouldBeFalse();

        var staged = await repository.Git.RunAsync(repository.Path, ["diff", "--cached", "--name-only"]);

        staged.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries).Order()
            .ShouldBe(["CLAUDE.md", "docs/ADR-014.md"]);
    }

    [NeedsGitFact]
    public async Task RestoreAllowedAsync_FileAResolveLeftInConflict_KeepsTheBasesChange()
    {
        using var repository = await TempOriginRepository.NewAsync("run/1-locked-files");
        var guard = new LockedFilesGuard(repository.Git);

        await repository.AdvanceBaseAsync(LockedFiles.ListPath, List);
        await repository.AdvanceBaseAsync("CLAUDE.md", "one\ntwo\nthree\n");
        await repository.Git.RunAsync(repository.Directory, ["fetch", "origin"]);
        await repository.Git.RunAsync(repository.Directory, ["merge", "--ff-only", "origin/main"]);

        await repository.WriteAsync("CLAUDE.md", "the run's\n");
        await repository.CommitAsync("The run's step", "CLAUDE.md", "the run's\n");

        await repository.AdvanceBaseAsync("CLAUDE.md", "one from the base\ntwo\nthree\n");
        await repository.Git.RunAsync(repository.Directory, ["fetch", "origin"]);
        await repository.Git.TryRunAsync(repository.Directory, ["merge", "--no-edit", "origin/main"]);

        await repository.WriteAsync("CLAUDE.md", "one from the base\ntwo from the run\nthree\n");
        await repository.Git.RunAsync(repository.Directory, ["add", "CLAUDE.md"]);
        await repository.Git.RunAsync(repository.Directory, ["commit", "--no-edit"]);

        var run = Run(repository.BaseCommit) with { BaseBranch = "main" };

        await guard.RestoreAllowedAsync(repository.Directory, run, ["CLAUDE.md"]);

        // The allowed version is the base as the Resolve last merged it, so its own change stays.
        (await File.ReadAllTextAsync(Path.Combine(repository.Directory, "CLAUDE.md"))).ReplaceLineEndings("\n")
            .ShouldBe("one from the base\ntwo\nthree\n");
    }

    [NeedsGitFact]
    public async Task RestoreAllowedAsync_AFileThatIsNotUtf8Text_ComesBackByteForByte()
    {
        // A decoder would turn the stray bytes into replacement characters and drop the byte-order
        // mark; a drop must give back the very bytes the base has.
        using var repository = await RepositoryWithListAsync();
        var guard = new LockedFilesGuard(repository.Git);
        byte[] original = [0xEF, 0xBB, 0xBF, (byte)'r', (byte)'u', (byte)'l', (byte)'e', (byte)'s', 0xFF, 0xFE, 0x00, 0x0A];

        await File.WriteAllBytesAsync(Path.Combine(repository.Path, "CLAUDE.md"), original);
        await CommitAsync(repository, "Rules that are not text");
        var basis = await HeadAsync(repository);

        await repository.WriteAsync("CLAUDE.md", "rules, rewritten\n");
        await CommitAsync(repository, "A step's change");

        await guard.RestoreAllowedAsync(repository.Path, Run(basis), ["CLAUDE.md"]);

        (await File.ReadAllBytesAsync(Path.Combine(repository.Path, "CLAUDE.md"))).ShouldBe(original);

        // The drop is recorded by the next commit, after which the gate has nothing to hold.
        (await guard.UnallowedAsync(repository.Path, Run(basis), "")).ShouldBe(["CLAUDE.md"]);
        await CommitAsync(repository, "The drop");
        (await guard.UnallowedAsync(repository.Path, Run(basis), "")).ShouldBeEmpty();
    }

    [NeedsGitFact]
    public async Task UnallowedAsync_AFileThatDiffersOnlyWhereTextDecodingHidesIt_IsHeld()
    {
        // The two files decode to the same text: one has a byte-order mark and the other does not,
        // and the stray bytes in each become the same replacement character.
        using var repository = await RepositoryWithListAsync();
        var guard = new LockedFilesGuard(repository.Git);

        await File.WriteAllBytesAsync(
            Path.Combine(repository.Path, "CLAUDE.md"), [0xEF, 0xBB, 0xBF, (byte)'a', 0xFF, 0x0A]);
        await CommitAsync(repository, "Rules with a mark");
        var basis = await HeadAsync(repository);

        await File.WriteAllBytesAsync(Path.Combine(repository.Path, "CLAUDE.md"), [(byte)'a', 0xFE, 0x0A]);
        await CommitAsync(repository, "A step's change");

        (await guard.UnallowedAsync(repository.Path, Run(basis), "")).ShouldBe(["CLAUDE.md"]);
    }

    [NeedsGitFact]
    public async Task RestoreAllowedAsync_AMergedAllowedVersion_IsWrittenAndStaged()
    {
        using var repository = await TempOriginRepository.NewAsync("run/1-locked-files");
        var guard = new LockedFilesGuard(repository.Git);

        await repository.AdvanceBaseAsync(LockedFiles.ListPath, List);
        await repository.AdvanceBaseAsync("CLAUDE.md", "one\ntwo\nthree\n");
        await repository.Git.RunAsync(repository.Directory, ["fetch", "origin"]);
        await repository.Git.RunAsync(repository.Directory, ["merge", "--ff-only", "origin/main"]);

        var answer = await repository.CommitAsync("Approve", "CLAUDE.md", "one allowed\ntwo\nthree\n");

        await repository.AdvanceBaseAsync("CLAUDE.md", "one\ntwo\nthree from the base\n");
        await repository.Git.RunAsync(repository.Directory, ["fetch", "origin"]);
        await repository.Git.RunAsync(repository.Directory, ["merge", "--no-edit", "origin/main"]);

        await repository.CommitAsync("A later step's change", "CLAUDE.md", "something else\n");

        var run = Run(repository.BaseCommit, AtAPause(answer, RunStepOrigin.LockedFiles, DecideAnswer.Allow)) with { BaseBranch = "main" };

        await guard.RestoreAllowedAsync(repository.Directory, run, ["CLAUDE.md"]);

        // Git writes the working copy's own line endings, as any checkout does.
        (await File.ReadAllTextAsync(Path.Combine(repository.Directory, "CLAUDE.md"))).ReplaceLineEndings("\n")
            .ShouldBe("one allowed\ntwo\nthree from the base\n");

        var staged = await repository.Git.RunAsync(repository.Directory, ["diff", "--cached", "--name-only"]);

        staged.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries).ShouldBe(["CLAUDE.md"]);
    }

    [NeedsGitFact]
    public async Task UnallowedAsync_ABaseGitCannotFind_ThrowsInsteadOfHoldingNothing()
    {
        // A check that cannot run must stop the run at Land. Read as "nothing changed", the same
        // failure would let a changed locked file be published.
        using var repository = await RepositoryWithListAsync();
        var guard = new LockedFilesGuard(repository.Git);

        await repository.WriteAsync("CLAUDE.md", "rules, rewritten\n");
        await CommitAsync(repository, "A step's change");

        await Should.ThrowAsync<GitCommandException>(
            () => guard.UnallowedAsync(repository.Path, Run("0123456789abcdef0123456789abcdef01234567"), ""));
    }

    [NeedsGitFact]
    public async Task AllowedVersionAsync_ABaseGitCannotFind_ThrowsInsteadOfSayingTheFileIsAbsent()
    {
        using var repository = await RepositoryWithListAsync();
        var guard = new LockedFilesGuard(repository.Git);

        await Should.ThrowAsync<GitCommandException>(
            () => guard.AllowedVersionAsync(
                repository.Path, Run("0123456789abcdef0123456789abcdef01234567"), "CLAUDE.md"));
    }

    [NeedsGitFact]
    public async Task AllowedVersionAsync_AFileTheBaseLacks_IsAllowedToBeAbsent()
    {
        using var repository = await RepositoryWithListAsync();
        var guard = new LockedFilesGuard(repository.Git);
        var basis = await HeadAsync(repository);

        var allowed = await guard.AllowedVersionAsync(repository.Path, Run(basis), "docs/ADR-099-new.md");

        allowed.ObjectId.ShouldBeNull();
        allowed.EarlierAllowNoLongerApplies.ShouldBeFalse();
    }

    [NeedsGitFact]
    public async Task UnallowedAsync_AnAllowOnAHeldFileConcern_IsReadAtADecisionOfAnyOrigin()
    {
        // The joined pause records each file's answer on its concern, on a loop's or a judge's
        // decision as much as on a pause carrying only held files; a Drop there is no Allow.
        using var repository = await RepositoryWithListAsync();
        var guard = new LockedFilesGuard(repository.Git);
        var basis = await HeadAsync(repository);

        await repository.WriteAsync("CLAUDE.md", "rules, allowed at a pause\n");
        await CommitAsync(repository, "A step's change");
        await repository.WriteAsync("README.md", "the answer's own file\n");
        await CommitAsync(repository, "Approve #5");
        var answer = await HeadAsync(repository);

        (await guard.UnallowedAsync(
                repository.Path, Run(basis, AtAPause(answer, RunStepOrigin.ReviewLoop, DecideAnswer.Allow)), ""))
            .ShouldBeEmpty();
        (await guard.UnallowedAsync(
                repository.Path, Run(basis, AtAPause(answer, RunStepOrigin.ConflictJudge, DecideAnswer.Allow)), ""))
            .ShouldBeEmpty();
        (await guard.UnallowedAsync(
                repository.Path, Run(basis, AtAPause(answer, RunStepOrigin.ReviewLoop, DecideAnswer.Drop)), ""))
            .ShouldBe(["CLAUDE.md"]);
    }

    [NeedsGitFact]
    public async Task UnallowedAsync_AChangeToALockedFilesModeAlone_IsHeld()
    {
        using var repository = await RepositoryWithListAsync();
        var guard = new LockedFilesGuard(repository.Git);
        var basis = await HeadAsync(repository);

        await ExecutableAsync(repository, "CLAUDE.md");
        await CommitAsync(repository, "Only the executable bit");

        (await guard.UnallowedAsync(repository.Path, Run(basis), "")).ShouldBe(["CLAUDE.md"]);
    }

    [NeedsGitFact]
    public async Task UnallowedAsync_AnAllowedChangeToTheModeAlone_IsNotHeldAgain()
    {
        using var repository = await RepositoryWithListAsync();
        var guard = new LockedFilesGuard(repository.Git);
        var basis = await HeadAsync(repository);

        await ExecutableAsync(repository, "CLAUDE.md");
        await CommitAsync(repository, "Approve #1");
        var answer = await HeadAsync(repository);
        var run = Run(basis, AtAPause(answer, RunStepOrigin.LockedFiles, DecideAnswer.Allow));

        (await guard.AllowedVersionAsync(repository.Path, run, "CLAUDE.md")).Mode.ShouldBe("100755");
        (await guard.UnallowedAsync(repository.Path, run, "")).ShouldBeEmpty();
    }

    [NeedsGitFact]
    public async Task RestoreAllowedAsync_AChangeToTheModeAlone_PutsTheAllowedModeBack()
    {
        using var repository = await RepositoryWithListAsync();
        var guard = new LockedFilesGuard(repository.Git);
        var basis = await HeadAsync(repository);

        await ExecutableAsync(repository, "CLAUDE.md");
        await CommitAsync(repository, "Only the executable bit");

        await guard.RestoreAllowedAsync(repository.Path, Run(basis), ["CLAUDE.md"]);

        (await IndexModeAsync(repository.Git, repository.Path, "CLAUDE.md")).ShouldBe("100644");
    }

    [NeedsGitFact]
    public async Task RestoreAllowedAsync_AMergedAllowedVersion_KeepsTheModeTheAllowGaveIt()
    {
        // No commit holds a merged version, so its mode is the one the Allow's commit gave the file.
        using var repository = await TempOriginRepository.NewAsync("run/1-locked-files");
        var guard = new LockedFilesGuard(repository.Git);

        await repository.AdvanceBaseAsync(LockedFiles.ListPath, List);
        await repository.AdvanceBaseAsync("CLAUDE.md", "one\ntwo\nthree\n");
        await repository.Git.RunAsync(repository.Directory, ["fetch", "origin"]);
        await repository.Git.RunAsync(repository.Directory, ["merge", "--ff-only", "origin/main"]);

        await File.WriteAllTextAsync(Path.Combine(repository.Directory, "CLAUDE.md"), "one allowed\ntwo\nthree\n");
        await repository.Git.RunAsync(repository.Directory, ["add", "CLAUDE.md"]);
        await repository.Git.RunAsync(repository.Directory, ["update-index", "--chmod=+x", "CLAUDE.md"]);
        await repository.Git.RunAsync(repository.Directory, ["commit", "--message", "Approve"]);
        var answer = (await repository.Git.RunAsync(repository.Directory, ["rev-parse", "HEAD"])).StandardOutput.Trim();

        await repository.AdvanceBaseAsync("CLAUDE.md", "one\ntwo\nthree from the base\n");
        await repository.Git.RunAsync(repository.Directory, ["fetch", "origin"]);
        await repository.Git.RunAsync(repository.Directory, ["merge", "--no-edit", "origin/main"]);

        await repository.CommitAsync("A later step's change", "CLAUDE.md", "something else\n");

        var run = Run(repository.BaseCommit, AtAPause(answer, RunStepOrigin.LockedFiles, DecideAnswer.Allow)) with { BaseBranch = "main" };

        (await guard.AllowedVersionAsync(repository.Directory, run, "CLAUDE.md")).Revision.ShouldBeNull();

        await guard.RestoreAllowedAsync(repository.Directory, run, ["CLAUDE.md"]);

        (await IndexModeAsync(repository.Git, repository.Directory, "CLAUDE.md")).ShouldBe("100755");
    }

    [NeedsGitFact]
    public async Task AllowedVersionAsync_ANewerBaseMadeTheFileExecutable_KeepsTheBasesModeInTheMergedVersion()
    {
        // The Allow changed only the bytes, so the mode merges as the base left it.
        using var repository = await TempOriginRepository.NewAsync("run/1-locked-files");
        var guard = new LockedFilesGuard(repository.Git);

        await repository.AdvanceBaseAsync(LockedFiles.ListPath, List);
        await repository.AdvanceBaseAsync("CLAUDE.md", "one\ntwo\nthree\n");
        await repository.Git.RunAsync(repository.Directory, ["fetch", "origin"]);
        await repository.Git.RunAsync(repository.Directory, ["merge", "--ff-only", "origin/main"]);

        var answer = await repository.CommitAsync("Approve", "CLAUDE.md", "one allowed\ntwo\nthree\n");

        await repository.AdvanceBaseAsync("CLAUDE.md", "one\ntwo\nthree from the base\n", executable: true);
        await repository.Git.RunAsync(repository.Directory, ["fetch", "origin"]);
        await repository.Git.RunAsync(repository.Directory, ["merge", "--no-edit", "origin/main"]);

        var run = Run(repository.BaseCommit, AtAPause(answer, RunStepOrigin.LockedFiles, DecideAnswer.Allow)) with { BaseBranch = "main" };

        var allowed = await guard.AllowedVersionAsync(repository.Directory, run, "CLAUDE.md");

        (await TextOfAsync(repository, allowed)).ShouldBe("one allowed\ntwo\nthree from the base\n");
        allowed.Mode.ShouldBe("100755");
    }

    [NeedsGitFact]
    public async Task UnallowedAsync_AnAllowWhoseCommitIsGone_NoLongerAppliesAndTheFileIsAskedAgain()
    {
        // A hand reset or a fresh clone can lose the Allow's commit: the file is asked again, and
        // Land's check does not stop on a commit git cannot read.
        using var repository = await RepositoryWithListAsync();
        var guard = new LockedFilesGuard(repository.Git);
        var basis = await HeadAsync(repository);

        await repository.WriteAsync("CLAUDE.md", "rules, allowed once\n");
        await CommitAsync(repository, "A step's change");

        var run = Run(basis, AtAPause("0123456789abcdef0123456789abcdef01234567", RunStepOrigin.LockedFiles, DecideAnswer.Allow));

        var allowed = await guard.AllowedVersionAsync(repository.Path, run, "CLAUDE.md");

        allowed.EarlierAllowNoLongerApplies.ShouldBeTrue();
        (await TextOfAsync(repository, allowed)).ShouldBe("rules\n");
        (await guard.UnallowedAsync(repository.Path, run, "")).ShouldBe(["CLAUDE.md"]);
    }

    /// <summary>A loop's or the judge's decision whose concern answered CLAUDE.md.</summary>
    private static RunStep AtAPause(string commit, RunStepOrigin origin, DecideAnswer file) => new()
    {
        Name = "Decide",
        Kind = RunStepKind.Approve,
        Performer = RunPerformer.Person,
        Origin = origin,
        Decision = DecideAnswer.ContinueWithFeedback,
        Commit = commit,
        Concerns =
        [
            new PauseConcern
            {
                Id = "5.1",
                Kind = PauseConcernKind.LockedFiles,
                Sentence = "`CLAUDE.md` differs from the version you last allowed.",
                File = "CLAUDE.md",
                Answer = file,
            },
        ],
    };

    /// <summary>Sets a file's executable bit in the index, as git records it on any platform.</summary>
    private static Task ExecutableAsync(TempRepository repository, string file) =>
        repository.Git.RunAsync(repository.Path, ["update-index", "--chmod=+x", file]);

    /// <summary>The mode the index holds for a path, as the next commit records it.</summary>
    private static async Task<string> IndexModeAsync(IGitRunner git, string directory, string file) =>
        (await git.RunAsync(directory, ["ls-files", "--stage", "--", file])).StandardOutput.Split(' ')[0];

    private static Run Run(string baseCommit, params RunStep[] steps) => new()
    {
        Id = "a3f21b9c",
        Repository = "someone/some-repo",
        CardTitle = "",
        StartedAt = DateTimeOffset.UtcNow,
        Steps = steps,
        BaseCommit = baseCommit,
    };

    /// <summary>An allowed version's text, read from the object git names for it.</summary>
    private static Task<string?> TextOfAsync(TempRepository repository, AllowedVersion allowed) =>
        TextOfAsync(repository.Git, repository.Path, allowed);

    private static Task<string?> TextOfAsync(TempOriginRepository repository, AllowedVersion allowed) =>
        TextOfAsync(repository.Git, repository.Directory, allowed);

    private static async Task<string?> TextOfAsync(IGitRunner git, string directory, AllowedVersion allowed) =>
        allowed.ObjectId is { } objectId
            ? (await git.RunAsync(directory, ["cat-file", "blob", objectId])).StandardOutput
            : null;

    private static async Task<string> HeadAsync(TempRepository repository) =>
        (await repository.Git.RunAsync(repository.Path, ["rev-parse", "HEAD"])).StandardOutput.Trim();

    /// <summary>A run cut from where the repository stands, so the guard reads the list it has now.</summary>
    private static async Task<Run> RunAtAsync(TempRepository repository)
    {
        var head = (await repository.Git.RunAsync(repository.Path, ["rev-parse", "HEAD"])).StandardOutput.Trim();

        return new Run
        {
            Id = "a3f21b9c",
            Repository = "someone/some-repo",
            CardTitle = "",
            StartedAt = DateTimeOffset.UtcNow,
            Steps = [],
            BaseBranch = "main",
            BaseCommit = head,
        };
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
