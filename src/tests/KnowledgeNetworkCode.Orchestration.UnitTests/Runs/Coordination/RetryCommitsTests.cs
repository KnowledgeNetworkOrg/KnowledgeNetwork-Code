using KnowledgeNetworkCode.Orchestration.Git;
using KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;
using KnowledgeNetworkCode.Orchestration.Runs.Coordination;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Runs.StepRunning;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Runs.Coordination;

/// <summary>The requests a retry's commits make: the go-back and what the ended attempt left.</summary>
public sealed class RetryCommitsTests
{
    private const string Directory = "/work";

    private const string Start = "startc0ffee";

    private const string Tip = "tipc0ffee";

    private const string StepBase = "basec0ffee";

    [Fact]
    public async Task GoBackAsync_Always_RestoresTheStartingPointCommitsTheRetryAndPushes()
    {
        var commits = Substitute.For<IStepCommits>();
        commits.HeadAsync(Directory, Arg.Any<CancellationToken>()).Returns(Tip);

        var run = Run();
        var step = run.Steps[2] with { StartCommit = Start };

        await Commits(commits).GoBackAsync(run, 2, step, Directory, "edit", 1, Start, CancellationToken.None);

        await commits.Received(1).RestoreAsync(Directory, Start, Arg.Any<CancellationToken>());
        await commits.Received(1).WriteAsync(
            Arg.Is<StepCommitRequest>(request =>
                request.Subject == "Retry edit #31 — The title — attempt 2"
                && request.StageEverything
                && request.Trailers.SequenceEqual(
                    StepTrailers.ForRetry(run, "edit", step.Id, 2, Start, 2))),
            Arg.Any<CancellationToken>());
        await commits.Received(1).PushAsync(Directory, run.Branch!, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task GoBackAsync_TheWriteThrows_PutsTheFilesBackAtTheOldTip()
    {
        var commits = Substitute.For<IStepCommits>();
        commits.HeadAsync(Directory, Arg.Any<CancellationToken>()).Returns(Tip);
        commits.WriteAsync(Arg.Any<StepCommitRequest>(), Arg.Any<CancellationToken>())
            .Returns<Task<string>>(_ => Task.FromException<string>(new GitCommandException("git could not commit.")));

        var run = Run();
        var step = run.Steps[2] with { StartCommit = Start };

        // A stop cancels the step's token; the files must still be put back, so not on that token.
        using var stopping = new CancellationTokenSource();
        await stopping.CancelAsync();

        await Should.ThrowAsync<GitCommandException>(() =>
            Commits(commits).GoBackAsync(run, 2, step, Directory, "edit", 1, Start, stopping.Token));

        await commits.Received(1).RestoreAsync(Directory, Tip, CancellationToken.None);
    }

    [Theory]
    [InlineData(RunStepState.Failed, StepOutcome.Failed)]
    [InlineData(RunStepState.Interrupted, StepOutcome.Interrupted)]
    [InlineData(RunStepState.Cancelled, StepOutcome.Cancelled)]
    public async Task CommitLeftBehindAsync_Always_ClosesTheMergeAndCommitsTheStepsOutcome(
        RunStepState state, StepOutcome outcome)
    {
        var commits = Substitute.For<IStepCommits>();
        commits.HeadAsync(Directory, Arg.Any<CancellationToken>()).Returns(StepBase);

        var baseMerge = Substitute.For<IBaseMerge>();
        var run = Run();
        var step = run.Steps[2] with { State = state };

        await Commits(commits, baseMerge)
            .CommitLeftBehindAsync(run, 2, step, Directory, attempt: 1, CancellationToken.None);

        Received.InOrder(() =>
        {
            baseMerge.CloseAnyAsync(Directory, Arg.Any<CancellationToken>());
            commits.HeadAsync(Directory, Arg.Any<CancellationToken>());
            commits.WriteAsync(Arg.Any<StepCommitRequest>(), Arg.Any<CancellationToken>());
        });

        await commits.Received(1).WriteAsync(
            Arg.Is<StepCommitRequest>(request =>
                request.Subject.StartsWith("Left behind by edit ", StringComparison.Ordinal)
                && request.Subject.EndsWith(" — attempt 1", StringComparison.Ordinal)
                && request.StageEverything
                && request.Trailers.SequenceEqual(
                    StepTrailers.For(
                        run, "edit", step.Id, 2, StepBase, outcome,
                        null, null, 1, StepTrailers.CauseOf(1), null))),
            Arg.Any<CancellationToken>());
        await commits.Received(1).PushAsync(Directory, run.Branch!, Arg.Any<CancellationToken>());
    }

    private static RetryCommits Commits(IStepCommits commits, IBaseMerge? baseMerge = null)
    {
        var seal = new StepSeal(
            commits,
            new RunRecordFile(NullLogger<RunRecordFile>.Instance),
            NullLogger<StepSeal>.Instance);

        return new RetryCommits(commits, baseMerge ?? Substitute.For<IBaseMerge>(), seal);
    }

    private static Run Run() =>
        RunBuilder.Usual().ForCard(31, "The title").OnBranch("run/31-the-title").Build();
}
