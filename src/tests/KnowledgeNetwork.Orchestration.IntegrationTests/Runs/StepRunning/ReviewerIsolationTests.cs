using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.Runs.BranchRecord;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.Runs.StepRunning;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.IntegrationTests.Runs.StepRunning;

/// <summary>
/// What keeps a reviewer from reading its partner's words: the file moved out of the working copy,
/// the page rebuilt without the partner's ending, and both put back.
/// </summary>
public sealed class ReviewerIsolationTests
{
    private const string PartnerCommit = "9f3b0cbdeadbeef0000000000000000000000000";

    private const string PartnerSentence = "Reviewed the change: PASS.";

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

    [NeedsGitFact]
    public async Task RestoreAsync_ThePartnersFileAndThePageWereLeftChanged_PutsBothBackFromTheLastCommit()
    {
        using var repository = await TempRepository.NewAsync();

        var run = AfterThePartner(repository.Path);

        await repository.WriteAsync(WordsOf(run), "the partner's words\n");
        await repository.WriteAsync(RecordOf(run), "the committed page\n");
        await repository.Commits.WriteAsync(new StepCommitRequest
        {
            Directory = repository.Path,
            Subject = "Review #31",
            StageEverything = true,
        });

        // What a stop leaves: the words file moved away and the page rebuilt without the ending.
        File.Delete(GitPaths.OnDisk(repository.Path, WordsOf(run)));
        await repository.WriteAsync(RecordOf(run), "a page without the partner's ending\n");

        await ReviewerIsolation.RestoreAsync(run, 4, repository.Path, repository.Commits, CancellationToken.None);

        (await File.ReadAllTextAsync(GitPaths.OnDisk(repository.Path, WordsOf(run)))).Replace("\r\n", "\n")
            .ShouldBe("the partner's words\n");
        (await File.ReadAllTextAsync(GitPaths.OnDisk(repository.Path, RecordOf(run)))).Replace("\r\n", "\n")
            .ShouldBe("the committed page\n");

        var status = await repository.Git.RunAsync(repository.Path, ["status", "--porcelain"]);

        status.StandardOutput.Trim().ShouldBeEmpty();
    }

    [NeedsGitFact]
    public async Task RestoreAsync_NoEndedPartner_ChangesNothing()
    {
        using var repository = await TempRepository.NewAsync();

        var run = AfterThePartner(repository.Path, partnerEnded: false);

        await repository.WriteAsync(RecordOf(run), "the committed page\n");
        await repository.Commits.WriteAsync(new StepCommitRequest
        {
            Directory = repository.Path,
            Subject = "Review #31",
            StageEverything = true,
        });
        await repository.WriteAsync(RecordOf(run), "a page nobody asked to restore\n");

        await ReviewerIsolation.RestoreAsync(run, 4, repository.Path, repository.Commits, CancellationToken.None);
        await ReviewerIsolation.RestoreAsync(run, 2, repository.Path, repository.Commits, CancellationToken.None);

        (await File.ReadAllTextAsync(GitPaths.OnDisk(repository.Path, RecordOf(run)))).Replace("\r\n", "\n")
            .ShouldBe("a page nobody asked to restore\n");
    }
}
