using KnowledgeNetworkCode.Orchestration.Git;
using KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Runs.BranchRecord;

/// <summary>The guard over a real working copy: what it holds before a commit, and how a drop puts files back.</summary>
public sealed class LockedFilesGuardTests
{
    [NeedsGitFact]
    public async Task HeldAsync_LockedFilesChangedAndAdded_HoldsThemAndNotTheRest()
    {
        using var repository = await TemplateRepository.NewAsync(TemplateRepository.Shape.Listed);
        var guard = new LockedFilesGuard(repository.Git);

        await repository.WriteAsync("CLAUDE.md", "rules, rewritten\n");
        await repository.WriteAsync("docs/ADR-014-new.md", "a new decision\n");
        await repository.WriteAsync("src/reader.cs", "code\n");
        await repository.WriteAsync(".kncode/runs/abc.md", "the run's own record\n");

        var held = await guard.HeldAsync(repository.Path, Run(repository.BaseCommit), "Fix the reader");

        held.Order(StringComparer.Ordinal).ShouldBe(["CLAUDE.md", "docs/ADR-014-new.md"]);
    }

    [NeedsGitFact]
    public async Task HeldAsync_NoListInTheCommit_HoldsNothing()
    {
        using var repository = await TemplateRepository.NewAsync();
        var guard = new LockedFilesGuard(repository.Git);

        await repository.WriteAsync("CLAUDE.md", "rules\n");

        (await guard.HeldAsync(repository.Path, Run(repository.BaseCommit), "")).ShouldBeEmpty();
    }

    [NeedsGitFact]
    public async Task HeldAsync_ListItselfChanged_HoldsIt()
    {
        // A run that edits the list cannot unlock a file in the same change.
        using var repository = await TemplateRepository.NewAsync(TemplateRepository.Shape.Listed);
        var guard = new LockedFilesGuard(repository.Git);

        await repository.WriteAsync(LockedFiles.ListPath, "[locked]\n");
        await repository.WriteAsync("CLAUDE.md", "rules, rewritten\n");

        var held = await guard.HeldAsync(repository.Path, Run(repository.BaseCommit), "");

        held.Order(StringComparer.Ordinal).ShouldBe([".kncode/locked-files", "CLAUDE.md"]);
    }

    [NeedsGitFact]
    public async Task HeldAsync_FileTheCardNames_KeepsIt()
    {
        using var repository = await TemplateRepository.NewAsync(TemplateRepository.Shape.Listed);
        var guard = new LockedFilesGuard(repository.Git);

        await repository.WriteAsync("start.cmd", "echo faster\n");

        (await guard.HeldAsync(repository.Path, Run(repository.BaseCommit), "Make start.cmd faster")).ShouldBeEmpty();
    }

    [NeedsGitFact]
    public async Task HeldAsync_BaseMergeBringsLockedFilesInCleanly_HoldsNothing()
    {
        // A Resolve: what the base changed, renames included, is not the agent's change.
        using var repository = await TemplateRepository.NewAsync(
            TemplateRepository.Shape.MergeBroughtTheLockedFilesInCleanly);
        var guard = new LockedFilesGuard(repository.Git);

        await repository.WriteAsync("src/conflict.cs", "both\n");

        (await guard.HeldAsync(repository.Path, Run(repository.BaseCommit), "Resolve the conflict")).ShouldBeEmpty();
    }

    [NeedsGitFact]
    public async Task HeldAsync_LockedFileLeftInConflict_HoldsWhatTheAgentWrote()
    {
        // Both sides changed the file, so the agent wrote it: the base touching it grants nothing.
        using var repository = await TemplateRepository.NewAsync(
            TemplateRepository.Shape.MergeLeftTheLockedFileInConflict);
        var guard = new LockedFilesGuard(repository.Git);

        await repository.WriteAsync("CLAUDE.md", "rules, rewritten by the agent\n");

        (await guard.HeldAsync(repository.Path, Run(repository.BaseCommit), "Resolve the conflict")).ShouldBe(["CLAUDE.md"]);
    }

    [NeedsGitFact]
    public async Task HeldByAsync_CommitWithHeldTrailers_ReadsEachPath()
    {
        using var repository = await TemplateRepository.NewAsync(TemplateRepository.Shape.Listed);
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
        using var repository = await TemplateRepository.NewAsync(
            TemplateRepository.Shape.StepChangedTheLockedFileAndAddedADR014New);
        var guard = new LockedFilesGuard(repository.Git);

        await guard.PutBackAsync(
            repository.Path, repository.BaseCommit, ["CLAUDE.md", "docs/ADR-014-new.md"]);

        (await File.ReadAllTextAsync(Path.Combine(repository.Path, "CLAUDE.md"))).ShouldBe("rules\n");
        File.Exists(Path.Combine(repository.Path, "docs", "ADR-014-new.md")).ShouldBeFalse();
        File.Exists(Path.Combine(repository.Path, "src", "reader.cs")).ShouldBeTrue();

        var staged = await repository.Git.RunAsync(repository.Path, ["diff", "--cached", "--name-only"]);

        staged.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries).ShouldBe(["CLAUDE.md", "docs/ADR-014-new.md"]);
    }

    [NeedsGitFact]
    public async Task AllowedVersionAsync_NoAllow_IsTheBasesVersion()
    {
        using var repository = await TemplateRepository.NewAsync(TemplateRepository.Shape.Listed);
        var guard = new LockedFilesGuard(repository.Git);
        var basis = repository.BaseCommit;

        await repository.WriteAsync("CLAUDE.md", "rules, rewritten\n");

        var allowed = await guard.AllowedVersionAsync(repository.Path, Run(basis), "CLAUDE.md");

        (await TextOfAsync(repository, allowed)).ShouldBe("rules\n");
        allowed.EarlierAllowNoLongerApplies.ShouldBeFalse();
    }

    [NeedsGitFact]
    public async Task AllowedVersionAsync_AfterAnAllow_IsTheContentAtTheAnswer()
    {
        using var repository = await TemplateRepository.NewAsync(TemplateRepository.Shape.Allowed);
        var guard = new LockedFilesGuard(repository.Git);
        var basis = repository.BaseCommit;

        var allowed = await guard.AllowedVersionAsync(
            repository.Path,
            Run(basis, AtAPause(repository.HeadCommit, RunStepOrigin.LockedFiles, DecideAnswer.Allow)),
            "CLAUDE.md");

        (await TextOfAsync(repository, allowed)).ShouldBe("rules, allowed\n");
        allowed.EarlierAllowNoLongerApplies.ShouldBeFalse();
    }

    [NeedsGitFact]
    public async Task AllowedVersionAsync_AllowedFileWithAByteOrderMark_StaysAllowed()
    {
        // No newer base touched the file, so the Allow is its exact bytes; a merge would decode the
        // mark away and report the Allow as lapsed.
        using var repository = await TemplateRepository.NewAsync(
            TemplateRepository.Shape.AllowedWithAByteOrderMark);
        var guard = new LockedFilesGuard(repository.Git);
        var basis = repository.BaseCommit;
        var answer = repository.HeadCommit;

        var run = Run(basis, AtAPause(answer, RunStepOrigin.LockedFiles, DecideAnswer.Allow));

        var allowed = await guard.AllowedVersionAsync(repository.Path, run, "CLAUDE.md");

        allowed.Revision.ShouldBe(answer);
        allowed.EarlierAllowNoLongerApplies.ShouldBeFalse();
        (await guard.UnallowedAsync(repository.Path, run, "")).ShouldBeEmpty();
    }

    [NeedsGitFact]
    public async Task AllowedVersionAsync_NewerBaseChangedElsewhere_KeepsTheAllowedChange()
    {
        using var repository = await PreparedOriginRepository.NewAsync(
            PreparedOriginRepository.Shape.AllowedThenTheBaseChangedAnotherLine);
        var guard = new LockedFilesGuard(repository.Git);

        var run = Run(repository.BaseCommit, AtAPause(repository.AllowCommit!, RunStepOrigin.LockedFiles, DecideAnswer.Allow)) with { BaseBranch = "main" };

        var allowed = await guard.AllowedVersionAsync(repository.Directory, run, "CLAUDE.md");

        (await TextOfAsync(repository, allowed)).ShouldBe("one allowed\ntwo\nthree from the base\n");
        allowed.EarlierAllowNoLongerApplies.ShouldBeFalse();
    }

    [NeedsGitFact]
    public async Task AllowedVersionAsync_AllowedChangeDoesNotApply_IsTheNewerBaseAndSaysSo()
    {
        using var repository = await PreparedOriginRepository.NewAsync(
            PreparedOriginRepository.Shape.AllowedThenTheBaseChangedTheSameLine);
        var guard = new LockedFilesGuard(repository.Git);

        var run = Run(repository.BaseCommit, AtAPause(repository.AllowCommit!, RunStepOrigin.LockedFiles, DecideAnswer.Allow)) with { BaseBranch = "main" };

        var allowed = await guard.AllowedVersionAsync(repository.Directory, run, "CLAUDE.md");

        (await TextOfAsync(repository, allowed)).ShouldBe("one from the base\ntwo\nthree\n");
        allowed.EarlierAllowNoLongerApplies.ShouldBeTrue();
    }

    [NeedsGitFact]
    public async Task UnallowedAsync_LockedFileChangedByAnyCommit_IsHeld()
    {
        using var repository = await TemplateRepository.NewAsync(
            TemplateRepository.Shape.StepChangedTheLockedFileAndAFreeFile);
        var guard = new LockedFilesGuard(repository.Git);

        (await guard.UnallowedAsync(repository.Path, Run(repository.BaseCommit), "")).ShouldBe(["CLAUDE.md"]);
    }

    [NeedsGitFact]
    public async Task UnallowedAsync_AllowedFileLeftAsAllowed_IsNotHeldAndChangedAgainIs()
    {
        using (var allowed = await TemplateRepository.NewAsync(TemplateRepository.Shape.Allowed))
        {
            var guard = new LockedFilesGuard(allowed.Git);

            var run = Run(
                allowed.BaseCommit,
                AtAPause(allowed.HeadCommit, RunStepOrigin.LockedFiles, DecideAnswer.Allow));

            (await guard.UnallowedAsync(allowed.Path, run, "")).ShouldBeEmpty();
        }

        using (var changed = await TemplateRepository.NewAsync(TemplateRepository.Shape.ChangedAfterAnAllow))
        {
            var guard = new LockedFilesGuard(changed.Git);

            var run = Run(
                changed.BaseCommit,
                AtAPause(changed.AllowCommit!, RunStepOrigin.LockedFiles, DecideAnswer.Allow));

            (await guard.UnallowedAsync(changed.Path, run, "")).ShouldBe(["CLAUDE.md"]);
        }
    }

    [NeedsGitFact]
    public async Task UnallowedAsync_BaseMergeBroughtALockedFileIn_IsNotHeld()
    {
        using var repository = await PreparedOriginRepository.NewAsync(
            PreparedOriginRepository.Shape.TheBaseBroughtALockedFileInCleanly);
        var guard = new LockedFilesGuard(repository.Git);

        var run = Run(repository.BaseCommit) with { BaseBranch = "main" };

        (await guard.UnallowedAsync(repository.Directory, run, "")).ShouldBeEmpty();
    }

    [NeedsGitFact]
    public async Task UnallowedAsync_FileNamedByTheCard_IsNotHeld()
    {
        using var repository = await TemplateRepository.NewAsync(
            TemplateRepository.Shape.AListThatNamesOnlyAFileAndAStepChangedIt);
        var guard = new LockedFilesGuard(repository.Git);

        (await guard.UnallowedAsync(repository.Path, Run(repository.BaseCommit), "Make start.cmd faster")).ShouldBeEmpty();
    }

    [NeedsGitFact]
    public async Task RestoreAllowedAsync_MixedFiles_WritesOrRemovesThem()
    {
        using var repository = await TemplateRepository.NewAsync(
            TemplateRepository.Shape.StepChangedTheLockedFileAndAddedADR014);
        var guard = new LockedFilesGuard(repository.Git);

        await guard.RestoreAllowedAsync(
            repository.Path, Run(repository.BaseCommit), ["CLAUDE.md", "docs/ADR-014.md"]);

        (await File.ReadAllTextAsync(Path.Combine(repository.Path, "CLAUDE.md"))).ShouldBe("rules\n");
        File.Exists(Path.Combine(repository.Path, "docs", "ADR-014.md")).ShouldBeFalse();

        var staged = await repository.Git.RunAsync(repository.Path, ["diff", "--cached", "--name-only"]);

        staged.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries).Order()
            .ShouldBe(["CLAUDE.md", "docs/ADR-014.md"]);
    }

    [NeedsGitFact]
    public async Task RestoreAllowedAsync_FileAResolveLeftInConflict_KeepsTheBasesChange()
    {
        using var repository = await PreparedOriginRepository.NewAsync(
            PreparedOriginRepository.Shape.ResolvedTheRunsChangeIntoTheBase);
        var guard = new LockedFilesGuard(repository.Git);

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
        using var repository = await TemplateRepository.NewAsync(TemplateRepository.Shape.RulesThatAreNotText);
        var guard = new LockedFilesGuard(repository.Git);
        var run = Run(repository.BaseCommit);
        byte[] original = [0xEF, 0xBB, 0xBF, (byte)'r', (byte)'u', (byte)'l', (byte)'e', (byte)'s', 0xFF, 0xFE, 0x00, 0x0A];

        await guard.RestoreAllowedAsync(repository.Path, run, ["CLAUDE.md"]);

        (await File.ReadAllBytesAsync(Path.Combine(repository.Path, "CLAUDE.md"))).ShouldBe(original);

        // The drop is recorded by the next commit, after which the gate has nothing to hold.
        (await guard.UnallowedAsync(repository.Path, run, "")).ShouldBe(["CLAUDE.md"]);
        await CommitAsync(repository, "The drop");
        (await guard.UnallowedAsync(repository.Path, run, "")).ShouldBeEmpty();
    }

    [NeedsGitFact]
    public async Task UnallowedAsync_AFileThatDiffersOnlyWhereTextDecodingHidesIt_IsHeld()
    {
        // The two files decode to the same text: one has a byte-order mark and the other does not,
        // and the stray bytes in each become the same replacement character.
        using var repository = await TemplateRepository.NewAsync(
            TemplateRepository.Shape.RulesThatDifferOnlyWhereTextDecodingHidesIt);
        var guard = new LockedFilesGuard(repository.Git);

        (await guard.UnallowedAsync(repository.Path, Run(repository.BaseCommit), "")).ShouldBe(["CLAUDE.md"]);
    }

    [NeedsGitFact]
    public async Task UnallowedAsync_ABaseGitCannotFind_ThrowsInsteadOfHoldingNothing()
    {
        // A check that cannot run must stop the run at Land. Read as "nothing changed", the same
        // failure would let a changed locked file be published.
        using var repository = await TemplateRepository.NewAsync(TemplateRepository.Shape.StepChangedTheLockedFile);
        var guard = new LockedFilesGuard(repository.Git);

        await Should.ThrowAsync<GitCommandException>(
            () => guard.UnallowedAsync(repository.Path, Run("0123456789abcdef0123456789abcdef01234567"), ""));
    }

    [NeedsGitFact]
    public async Task AllowedVersionAsync_ABaseGitCannotFind_ThrowsInsteadOfSayingTheFileIsAbsent()
    {
        using var repository = await TemplateRepository.NewAsync(TemplateRepository.Shape.Listed);
        var guard = new LockedFilesGuard(repository.Git);

        await Should.ThrowAsync<GitCommandException>(
            () => guard.AllowedVersionAsync(
                repository.Path, Run("0123456789abcdef0123456789abcdef01234567"), "CLAUDE.md"));
    }

    [NeedsGitFact]
    public async Task AllowedVersionAsync_AFileTheBaseLacks_IsAllowedToBeAbsent()
    {
        using var repository = await TemplateRepository.NewAsync(TemplateRepository.Shape.Listed);
        var guard = new LockedFilesGuard(repository.Git);

        var allowed = await guard.AllowedVersionAsync(repository.Path, Run(repository.BaseCommit), "docs/ADR-099-new.md");

        allowed.ObjectId.ShouldBeNull();
        allowed.EarlierAllowNoLongerApplies.ShouldBeFalse();
    }

    [NeedsGitFact]
    public async Task UnallowedAsync_AChangeToALockedFilesModeAlone_IsHeld()
    {
        using var repository = await TemplateRepository.NewAsync(TemplateRepository.Shape.ModeChangedAlone);
        var guard = new LockedFilesGuard(repository.Git);

        (await guard.UnallowedAsync(repository.Path, Run(repository.BaseCommit), "")).ShouldBe(["CLAUDE.md"]);
    }

    [NeedsGitFact]
    public async Task UnallowedAsync_AnAllowedChangeToTheModeAlone_IsNotHeldAgain()
    {
        using var repository = await TemplateRepository.NewAsync(TemplateRepository.Shape.ModeChangedAlone);
        var guard = new LockedFilesGuard(repository.Git);

        var run = Run(
            repository.BaseCommit,
            AtAPause(repository.HeadCommit, RunStepOrigin.LockedFiles, DecideAnswer.Allow));

        (await guard.AllowedVersionAsync(repository.Path, run, "CLAUDE.md")).Mode.ShouldBe("100755");
        (await guard.UnallowedAsync(repository.Path, run, "")).ShouldBeEmpty();
    }

    [NeedsGitFact]
    public async Task RestoreAllowedAsync_AChangeToTheModeAlone_PutsTheAllowedModeBack()
    {
        using var repository = await TemplateRepository.NewAsync(TemplateRepository.Shape.ModeChangedAlone);
        var guard = new LockedFilesGuard(repository.Git);

        await guard.RestoreAllowedAsync(repository.Path, Run(repository.BaseCommit), ["CLAUDE.md"]);

        (await IndexModeAsync(repository.Git, repository.Path, "CLAUDE.md")).ShouldBe("100644");
    }

    [NeedsGitFact]
    public async Task RestoreAllowedAsync_AMergedAllowedVersionWithTheAllowMode_IsWrittenAndStaged()
    {
        // No commit holds a merged version, so its mode is the one the Allow's commit gave the file.
        using var repository = await PreparedOriginRepository.NewAsync(
            PreparedOriginRepository.Shape.AllowedWithTheModeAndALaterStep);
        var guard = new LockedFilesGuard(repository.Git);

        var run = Run(repository.BaseCommit, AtAPause(repository.AllowCommit!, RunStepOrigin.LockedFiles, DecideAnswer.Allow)) with { BaseBranch = "main" };

        (await guard.AllowedVersionAsync(repository.Directory, run, "CLAUDE.md")).Revision.ShouldBeNull();

        await guard.RestoreAllowedAsync(repository.Directory, run, ["CLAUDE.md"]);

        // Git writes the working copy's own line endings, as any checkout does.
        (await File.ReadAllTextAsync(Path.Combine(repository.Directory, "CLAUDE.md"))).ReplaceLineEndings("\n")
            .ShouldBe("one allowed\ntwo\nthree from the base\n");

        var staged = await repository.Git.RunAsync(repository.Directory, ["diff", "--cached", "--name-only"]);

        staged.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries).ShouldBe(["CLAUDE.md"]);

        (await IndexModeAsync(repository.Git, repository.Directory, "CLAUDE.md")).ShouldBe("100755");
    }

    [NeedsGitFact]
    public async Task AllowedVersionAsync_ANewerBaseMadeTheFileExecutable_KeepsTheBasesModeInTheMergedVersion()
    {
        // The Allow changed only the bytes, so the mode merges as the base left it.
        using var repository = await PreparedOriginRepository.NewAsync(
            PreparedOriginRepository.Shape.AllowedThenTheBaseMadeItExecutable);
        var guard = new LockedFilesGuard(repository.Git);

        var run = Run(repository.BaseCommit, AtAPause(repository.AllowCommit!, RunStepOrigin.LockedFiles, DecideAnswer.Allow)) with { BaseBranch = "main" };

        var allowed = await guard.AllowedVersionAsync(repository.Directory, run, "CLAUDE.md");

        (await TextOfAsync(repository, allowed)).ShouldBe("one allowed\ntwo\nthree from the base\n");
        allowed.Mode.ShouldBe("100755");
    }

    [NeedsGitFact]
    public async Task UnallowedAsync_AnAllowWhoseCommitIsGone_NoLongerAppliesAndTheFileIsAskedAgain()
    {
        // A hand reset or a fresh clone can lose the Allow's commit: the file is asked again, and
        // Land's check does not stop on a commit git cannot read.
        using var repository = await TemplateRepository.NewAsync(TemplateRepository.Shape.StepChangedTheLockedFile);
        var guard = new LockedFilesGuard(repository.Git);

        var run = Run(repository.BaseCommit, AtAPause("0123456789abcdef0123456789abcdef01234567", RunStepOrigin.LockedFiles, DecideAnswer.Allow));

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
    private static Task<string?> TextOfAsync(TemplateRepository repository, AllowedVersion allowed) =>
        TextOfAsync(repository.Git, repository.Path, allowed);

    private static Task<string?> TextOfAsync(PreparedOriginRepository repository, AllowedVersion allowed) =>
        TextOfAsync(repository.Git, repository.Directory, allowed);

    private static async Task<string?> TextOfAsync(IGitRunner git, string directory, AllowedVersion allowed) =>
        allowed.ObjectId is { } objectId
            ? (await git.RunAsync(directory, ["cat-file", "blob", objectId])).StandardOutput
            : null;

    private static async Task CommitAsync(TemplateRepository repository, string message)
    {
        await repository.Git.RunAsync(repository.Path, ["add", "--all"]);
        await repository.Git.RunAsync(repository.Path, ["commit", "--message", message]);
    }
}
