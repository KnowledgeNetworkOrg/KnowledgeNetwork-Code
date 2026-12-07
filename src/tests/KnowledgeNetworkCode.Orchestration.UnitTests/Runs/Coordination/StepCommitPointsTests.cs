using KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;
using KnowledgeNetworkCode.Orchestration.Runs.Coordination;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Runs.Coordination;

/// <summary>Where a run's working copy stands, and what a failure to read it means.</summary>
public sealed class StepCommitPointsTests
{
    private const string Directory = "/work";

    [Fact]
    public async Task StartingPointAsync_NoWorkingCopy_ReturnsNullWithoutAsking()
    {
        var commits = Substitute.For<IStepCommits>();
        var run = RunWithoutWorkingCopy();
        var attempt = new LiveAttempt(CancellationToken.None);

        (await Points(commits).StartingPointAsync(run, attempt)).ShouldBeNull();

        await commits.DidNotReceive().HeadAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task StartingPointAsync_TheReadThrows_ReturnsNullAndWarns()
    {
        var commits = Substitute.For<IStepCommits>();
        commits.HeadAsync(Directory, Arg.Any<CancellationToken>())
            .Returns<Task<string>>(_ => Task.FromException<string>(new InvalidOperationException("git failed.")));

        var logger = new RecordingLogger<StepCommitPoints>();
        var attempt = new LiveAttempt(CancellationToken.None);

        (await new StepCommitPoints(commits, logger).StartingPointAsync(Run(), attempt)).ShouldBeNull();

        logger.Entries.ShouldContain(entry => entry.Message.Contains("could not read its working copy"));
    }

    [Fact]
    public async Task StartingPointAsync_TheAttemptsTokenCutTheReadShort_ReturnsNullWithoutWarning()
    {
        var commits = Substitute.For<IStepCommits>();
        var attempt = new LiveAttempt(CancellationToken.None);
        attempt.Source.Cancel();
        commits.HeadAsync(Directory, Arg.Any<CancellationToken>())
            .Returns<Task<string>>(_ => Task.FromException<string>(new OperationCanceledException(attempt.Token)));

        var logger = new RecordingLogger<StepCommitPoints>();

        (await new StepCommitPoints(commits, logger).StartingPointAsync(Run(), attempt)).ShouldBeNull();

        logger.Entries.ShouldBeEmpty();
    }

    [Fact]
    public async Task StartingPointAsync_Always_ReadsOnTheAttemptsToken()
    {
        var commits = Substitute.For<IStepCommits>();
        commits.HeadAsync(Directory, Arg.Any<CancellationToken>()).Returns("start");
        using var source = new CancellationTokenSource();
        var attempt = new LiveAttempt(source.Token);

        (await Points(commits).StartingPointAsync(Run(), attempt)).ShouldBe("start");

        await commits.Received(1).HeadAsync(Directory, attempt.Token);
    }

    [Fact]
    public async Task LandedAtAsync_NoWorkingCopy_ReturnsNullWithoutAsking()
    {
        var commits = Substitute.For<IStepCommits>();
        var run = RunWithoutWorkingCopy();

        (await Points(commits).LandedAtAsync(run)).ShouldBeNull();

        await commits.DidNotReceive().HeadAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task LandedAtAsync_TheReadThrows_ReturnsNullAndWarns()
    {
        var commits = Substitute.For<IStepCommits>();
        commits.HeadAsync(Directory, Arg.Any<CancellationToken>())
            .Returns<Task<string>>(_ => Task.FromException<string>(new InvalidOperationException("git failed.")));

        var logger = new RecordingLogger<StepCommitPoints>();

        (await new StepCommitPoints(commits, logger).LandedAtAsync(Run())).ShouldBeNull();

        logger.Entries.ShouldContain(entry => entry.Message.Contains("could not read the commit it landed at"));
    }

    [Fact]
    public async Task LandedAtAsync_Always_ReadsWithNoCancellation()
    {
        var commits = Substitute.For<IStepCommits>();
        commits.HeadAsync(Directory, Arg.Any<CancellationToken>()).Returns("landed");

        (await Points(commits).LandedAtAsync(Run())).ShouldBe("landed");

        await commits.Received(1).HeadAsync(Directory, CancellationToken.None);
    }

    private static StepCommitPoints Points(IStepCommits commits) =>
        new(commits, NullLogger<StepCommitPoints>.Instance);

    private static Run Run() => RunBuilder.Usual().InDirectory(Directory).Build();

    private static Run RunWithoutWorkingCopy() => RunBuilder.Usual().InDirectory(null).Build();
}
