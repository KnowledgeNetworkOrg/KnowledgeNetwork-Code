using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.Runs.BranchRecord;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.Runs.StepRunning;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.UnitTests.Runs.StepRunning;

/// <summary>
/// What keeps a reviewer from reading its partner's words: the file moved out of the working copy,
/// the page rebuilt without the partner's ending, and both put back.
/// </summary>
public sealed class ReviewerIsolationTests
{
    private const string PartnerCommit = "9f3b0cbdeadbeef0000000000000000000000000";

    private const string PartnerSentence = "Reviewed the change: PASS.";

    private static readonly IRunRecordFile Record = new RunRecordFile(NullLogger<RunRecordFile>.Instance);

    private static StepBuilder InTheReviews(StepBuilder step) =>
        step.InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Reviews);

    /// <summary>
    /// A run of a plan, a change and the reviewer's review, which has ended, so the second reviewer
    /// is next at position 4 and its partner is at 3.
    /// </summary>
    private static Run AfterThePartner(string? directory = null, bool partnerEnded = true)
    {
        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                InTheReviews(StepBuilder.Review()),
                InTheReviews(StepBuilder.Review()).InsertedBy(RunStepOrigin.ReviewLoop, 1).AsReviewer(ReviewerRole.Second),
                StepBuilder.Land())
            .InDirectory(directory)
            .Build();

        return partnerEnded
            ? run
                .Succeeded(3, PartnerSentence)
                .WithStep(3, step => step with { Commit = PartnerCommit, ReviewVerdict = ReviewVerdict.Pass })
            : run;
    }

    private static string WordsOf(Run run) => StepFiles.PathOf(run, run.Steps[3].Id, run.Steps[3]);

    private static string RecordOf(Run run) => RunRecordFile.RelativePathOf(run);

    [Fact]
    public void EndedPartnerOf_PartnerHasEnded_FindsIt()
    {
        var found = ReviewerIsolation.EndedPartnerOf(AfterThePartner(), 4);

        found.ShouldNotBeNull();
        found.Value.Position.ShouldBe(3);
    }

    [Fact]
    public void EndedPartnerOf_PartnerHasNotRunYet_FindsNone()
    {
        var run = AfterThePartner(partnerEnded: false);

        // Each reviewer's partner is the other, and neither has ended.
        ReviewerIsolation.EndedPartnerOf(run, 3).ShouldBeNull();
        ReviewerIsolation.EndedPartnerOf(run, 4).ShouldBeNull();
    }

    [Fact]
    public void EndedPartnerOf_PartnerComesAfterItAndHasNotRun_FindsNone()
    {
        // The reviewer comes first in a round with two reviewers: its partner is after it and has not run.
        var run = AfterThePartner();

        ReviewerIsolation.EndedPartnerOf(run, 3).ShouldBeNull();
    }

    [Fact]
    public void EndedPartnerOf_NotAReview_FindsNone()
    {
        ReviewerIsolation.EndedPartnerOf(AfterThePartner(), 2).ShouldBeNull();
    }

    [Fact]
    public async Task BeginAsync_PartnerEnded_MovesItsWordsFileAndRebuildsThePageWithoutItsEnding()
    {
        using var folder = new TempFolder();

        var run = AfterThePartner(folder.Path);
        var words = GitPaths.OnDisk(folder.Path, WordsOf(run));
        var page = GitPaths.OnDisk(folder.Path, RecordOf(run));

        await StepFiles.WriteAsync(folder.Path, WordsOf(run), "the partner's words", CancellationToken.None);
        await Record.WriteAsync(run, folder.Path);

        File.ReadAllText(page).ShouldContain("### 4. review — agent — succeeded", Case.Sensitive);

        var isolation = await ReviewerIsolation.BeginAsync(
            run, 4, folder.Path, Record, NullLogger.Instance, CancellationToken.None);

        isolation.ShouldNotBeNull();
        File.Exists(words).ShouldBeFalse("the partner's words file is still in the working copy");

        var rebuilt = File.ReadAllText(page);

        rebuilt.ShouldContain("### 4. review — agent — running", Case.Sensitive);
        rebuilt.ShouldNotContain(PartnerSentence, Case.Sensitive);
        rebuilt.ShouldNotContain(PartnerCommit[..7], Case.Sensitive);

        await isolation.DisposeAsync();

        File.ReadAllText(words).ShouldBe("the partner's words");

        var restored = File.ReadAllText(page);

        restored.ShouldContain("### 4. review — agent — succeeded", Case.Sensitive);
        restored.ShouldContain(PartnerSentence, Case.Sensitive);
    }

    [Fact]
    public async Task BeginAsync_BothReviewersRunningWithOldWords_MovesThePartnersWordsAside()
    {
        // A retry can leave both reviewers running with the previous attempt's words still in the
        // working copy, so the partner's file is moved aside then too.
        using var folder = new TempFolder();

        var run = AfterThePartner(folder.Path).Starting(3).Starting(4);

        await StepFiles.WriteAsync(folder.Path, WordsOf(run), "the partner's words", CancellationToken.None);

        await using var isolation = await ReviewerIsolation.BeginAsync(
            run, 4, folder.Path, Record, NullLogger.Instance, CancellationToken.None);

        isolation.ShouldNotBeNull();
        File.Exists(GitPaths.OnDisk(folder.Path, WordsOf(run))).ShouldBeFalse();
    }

    [Fact]
    public async Task BeginAsync_PartnerHasNoWordsFile_RebuildsThePageAndMovesNothing()
    {
        using var folder = new TempFolder();

        var run = AfterThePartner(folder.Path);

        var isolation = await ReviewerIsolation.BeginAsync(
            run, 4, folder.Path, Record, NullLogger.Instance, CancellationToken.None);

        isolation.ShouldNotBeNull();
        File.ReadAllText(GitPaths.OnDisk(folder.Path, RecordOf(run))).ShouldContain("running", Case.Sensitive);

        await isolation.DisposeAsync();

        File.Exists(GitPaths.OnDisk(folder.Path, WordsOf(run))).ShouldBeFalse();
    }

    [Fact]
    public async Task BeginAsync_TheRebuildWriteFails_LeavesNoPageWithThePartnersEnding()
    {
        using var folder = new TempFolder();

        var run = AfterThePartner(folder.Path);
        var page = GitPaths.OnDisk(folder.Path, RecordOf(run));

        await Record.WriteAsync(run, folder.Path);

        File.ReadAllText(page).ShouldContain(PartnerSentence, Case.Sensitive);

        // The real file swallows a disk error, so a failed rebuild writes nothing and says nothing.
        var failing = Substitute.For<IRunRecordFile>();

        var isolation = await ReviewerIsolation.BeginAsync(
            run, 4, folder.Path, failing, NullLogger.Instance, CancellationToken.None);

        isolation.ShouldNotBeNull();
        File.Exists(page).ShouldBeFalse("the old page, with the partner's ending, is still in the working copy");
    }

    [Fact]
    public async Task BeginAsync_TheRebuildIsCancelledAfterTheMove_PutsThePartnersWordsBack()
    {
        using var folder = new TempFolder();

        var run = AfterThePartner(folder.Path);
        var words = GitPaths.OnDisk(folder.Path, WordsOf(run));

        await StepFiles.WriteAsync(folder.Path, WordsOf(run), "the partner's words", CancellationToken.None);

        var cancelled = Substitute.For<IRunRecordFile>();
        cancelled
            .WriteAsync(Arg.Any<Run>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new OperationCanceledException()));

        await Should.ThrowAsync<OperationCanceledException>(() => ReviewerIsolation.BeginAsync(
            run, 4, folder.Path, cancelled, NullLogger.Instance, CancellationToken.None));

        File.ReadAllText(words).ShouldBe("the partner's words");
    }

    [Fact]
    public async Task DisposeAsync_TheWordsCannotBeMovedBack_RestoresThemFromTheLastCommit()
    {
        using var folder = new TempFolder();

        var run = AfterThePartner(folder.Path);
        var words = GitPaths.OnDisk(folder.Path, WordsOf(run));

        await StepFiles.WriteAsync(folder.Path, WordsOf(run), "the partner's words", CancellationToken.None);

        var commits = Substitute.For<IStepCommits>();
        commits.HeadAsync(folder.Path, Arg.Any<CancellationToken>()).Returns("head-commit");

        var isolation = await ReviewerIsolation.BeginAsync(
            run, 4, folder.Path, Record, NullLogger.Instance, CancellationToken.None, commits);

        // A folder where the file goes back makes the move fail, as a locked file would.
        Directory.CreateDirectory(words);

        await isolation!.DisposeAsync();

        await commits.Received(1).RestoreFilesAsync(
            folder.Path,
            "head-commit",
            Arg.Is<IReadOnlyList<string>>(paths => paths.SequenceEqual(new[] { WordsOf(run) })),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task BeginAsync_NoEndedPartner_ReturnsNullAndTouchesNothing()
    {
        using var folder = new TempFolder();

        var run = AfterThePartner(folder.Path, partnerEnded: false);

        (await ReviewerIsolation.BeginAsync(run, 4, folder.Path, Record, NullLogger.Instance, CancellationToken.None))
            .ShouldBeNull();
        (await ReviewerIsolation.BeginAsync(run, 2, folder.Path, Record, NullLogger.Instance, CancellationToken.None))
            .ShouldBeNull();

        File.Exists(GitPaths.OnDisk(folder.Path, RecordOf(run))).ShouldBeFalse();
    }

    [Fact]
    public async Task DisposeAsync_AFileWasWrittenAtTheWordsPathMeanwhile_PutsTheOriginalBack()
    {
        using var folder = new TempFolder();

        var run = AfterThePartner(folder.Path);
        var words = GitPaths.OnDisk(folder.Path, WordsOf(run));

        await StepFiles.WriteAsync(folder.Path, WordsOf(run), "the partner's words", CancellationToken.None);

        var isolation = await ReviewerIsolation.BeginAsync(
            run, 4, folder.Path, Record, NullLogger.Instance, CancellationToken.None);

        await StepFiles.WriteAsync(folder.Path, WordsOf(run), "something the reviewer wrote there", CancellationToken.None);

        await isolation!.DisposeAsync();

        File.ReadAllText(words).ShouldBe("the partner's words");
    }

    [Fact]
    public async Task RestoreAsync_EndedPartnerWithNoWordsFile_PutsThePageAndTheWordsBack()
    {
        using var folder = new TempFolder();

        var run = AfterThePartner(folder.Path);
        var commits = Substitute.For<IStepCommits>();
        commits.HeadAsync(folder.Path, Arg.Any<CancellationToken>()).Returns("head-commit");

        await ReviewerIsolation.RestoreAsync(run, 4, folder.Path, commits, CancellationToken.None);

        await commits.Received(1).RestoreFilesAsync(
            folder.Path,
            "head-commit",
            Arg.Is<IReadOnlyList<string>>(paths => paths.SequenceEqual(new[] { RecordOf(run), WordsOf(run) })),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RestoreAsync_EndedPartnerWithItsWordsFileThere_PutsOnlyThePageBack()
    {
        using var folder = new TempFolder();

        var run = AfterThePartner(folder.Path);
        await StepFiles.WriteAsync(folder.Path, WordsOf(run), "the partner's words", CancellationToken.None);

        var commits = Substitute.For<IStepCommits>();
        commits.HeadAsync(folder.Path, Arg.Any<CancellationToken>()).Returns("head-commit");

        await ReviewerIsolation.RestoreAsync(run, 4, folder.Path, commits, CancellationToken.None);

        await commits.Received(1).RestoreFilesAsync(
            folder.Path,
            "head-commit",
            Arg.Is<IReadOnlyList<string>>(paths => paths.SequenceEqual(new[] { RecordOf(run) })),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RestoreAsync_NoEndedPartner_PutsNothingBack()
    {
        using var folder = new TempFolder();

        var run = AfterThePartner(folder.Path, partnerEnded: false);
        var commits = Substitute.For<IStepCommits>();

        await ReviewerIsolation.RestoreAsync(run, 4, folder.Path, commits, CancellationToken.None);
        await ReviewerIsolation.RestoreAsync(run, 2, folder.Path, commits, CancellationToken.None);

        await commits.DidNotReceive().RestoreFilesAsync(
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<IReadOnlyList<string>>(),
            Arg.Any<CancellationToken>());
    }
}
