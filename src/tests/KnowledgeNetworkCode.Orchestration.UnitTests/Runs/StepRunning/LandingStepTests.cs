using KnowledgeNetworkCode.Orchestration.Git;
using KnowledgeNetworkCode.Orchestration.GitHub;
using KnowledgeNetworkCode.Orchestration.Processes;
using KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;
using KnowledgeNetworkCode.Orchestration.Runs.PullRequestText;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Runs.StepRunning;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Runs.StepRunning;

/// <summary>
/// The decisions landing makes: what to publish, what not to, and what to say when a part it talks
/// to refuses.
/// </summary>
public sealed class LandingStepTests
{
    private const string Directory = "somewhere";
    private const string Branch = "run/35-land-a-finished-run-0badcafe";
    private const string BaseCommit = "0123456789abcdef0123456789abcdef01234567";
    private const string RecordPath = ".kncode/runs/a3f21b9c.md";
    private const string Url = "https://github.com/someone/some-repo/pull/50";

    [Fact]
    public async Task RunAsync_NothingChanged_OpensNothingAndSaysWhy()
    {
        var harness = new Harness();
        harness.Commits.MeasureAsync(
                Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(DiffSize.Nothing);

        var result = await harness.Build().RunAsync(Run());

        result.Succeeded.ShouldBeTrue();
        result.PullRequestNumber.ShouldBeNull();
        result.Detail.ShouldContain("No pull request was opened", Case.Sensitive);
        result.Detail.ShouldContain("exactly as it started", Case.Sensitive);
        result.Detail.ShouldContain("is on GitHub without a pull request", Case.Sensitive);

        await harness.Commits.DidNotReceive().PushOrThrowAsync(
            Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        await harness.PullRequests.DidNotReceive().OpenAsync(
            Arg.Any<NewPullRequest>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RunAsync_DraftAlreadyOpenNothingChanged_ClosesItAndSaysSo()
    {
        var harness = new Harness();
        harness.Commits.MeasureAsync(
                Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(DiffSize.Nothing);

        var result = await harness.Build().RunAsync(Run(run => Drafted(run)));

        result.Succeeded.ShouldBeTrue();
        result.Detail.ShouldContain("draft pull request was closed", Case.Sensitive);
        result.Detail.ShouldContain("exactly as it started", Case.Sensitive);

        await harness.PullRequests.Received(1).CloseAsync(
            "someone/some-repo", 50, Arg.Any<CancellationToken>());
        await harness.PullRequests.DidNotReceive().OpenAsync(
            Arg.Any<NewPullRequest>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RunAsync_DraftAlreadyOpenNothingChangedAndCloseRefused_FailsWithTheReason()
    {
        var harness = new Harness();
        harness.Commits.MeasureAsync(
                Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(DiffSize.Nothing);
        harness.PullRequests.CloseAsync(
                Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new GitHubCliException("GitHub said no."));

        var result = await harness.Build().RunAsync(Run(run => Drafted(run)));

        result.Succeeded.ShouldBeFalse();
        result.Detail.ShouldContain("could not be closed", Case.Sensitive);
        result.Detail.ShouldContain("GitHub said no.", Case.Sensitive);
    }

    [Theory]
    [InlineData(RunStepState.Failed, "failed")]
    [InlineData(RunStepState.Interrupted, "was interrupted")]
    [InlineData(RunStepState.Cancelled, "was cancelled")]
    [InlineData(RunStepState.Waiting, "has not run")]
    public async Task RunAsync_StepNotDone_PublishesNothing(RunStepState state, string happened)
    {
        var harness = new Harness();

        var result = await harness.Build().RunAsync(
            Run(run => run.WithStep(3, step => step with
            {
                State = state,
                FinishedAt = state == RunStepState.Waiting ? null : DateTimeOffset.UtcNow,
                Detail = state == RunStepState.Waiting ? null : "The check step ended.",
            })));

        result.Succeeded.ShouldBeFalse();
        result.Detail.ShouldContain($"check step {happened}", Case.Sensitive);
        result.Detail.ShouldContain("is on GitHub without a pull request", Case.Sensitive);

        await harness.Commits.DidNotReceive().PushOrThrowAsync(
            Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        await DidNotAskGitHub(harness);
    }

    [Fact]
    public async Task RunAsync_DraftAlreadyOpen_MarksItReadyInsteadOfOpening()
    {
        var harness = new Harness();

        var result = await harness.Build().RunAsync(Run(run => Drafted(run)));

        result.Succeeded.ShouldBeTrue();
        result.PullRequestNumber.ShouldBe(50);
        result.PullRequestUrl.ShouldBe(Url);
        result.Detail.ShouldContain("marked pull request #50 ready", Case.Sensitive);

        await harness.PullRequests.DidNotReceive().OpenAsync(
            Arg.Any<NewPullRequest>(), Arg.Any<CancellationToken>());
        await harness.PullRequests.DidNotReceive().FindOpenAsync(
            Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        Received.InOrder(() =>
        {
            _ = harness.Commits.PushOrThrowAsync(
                Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
            _ = harness.PullRequests.UpdateBodyAsync(
                "someone/some-repo",
                50,
                Arg.Is<string>(body => body.Contains("## What the run did", StringComparison.Ordinal)),
                Arg.Any<CancellationToken>());
            _ = harness.PullRequests.MarkReadyAsync(
                "someone/some-repo", 50, Arg.Any<CancellationToken>());
        });
    }

    [Fact]
    public async Task RunAsync_OpenPullRequestExists_AdoptsItAndMarksItReady()
    {
        var harness = new Harness();
        harness.PullRequests.FindOpenAsync(
                Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new PullRequest(50, Url));

        var result = await harness.Build().RunAsync(Run());

        result.Succeeded.ShouldBeTrue();
        result.PullRequestNumber.ShouldBe(50);
        result.PullRequestUrl.ShouldBe(Url);
        result.Detail.ShouldContain("marked pull request #50 ready", Case.Sensitive);

        await harness.PullRequests.DidNotReceive().OpenAsync(
            Arg.Any<NewPullRequest>(), Arg.Any<CancellationToken>());
        Received.InOrder(() =>
        {
            _ = harness.Commits.PushOrThrowAsync(
                Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
            _ = harness.PullRequests.FindOpenAsync(
                "someone/some-repo", Branch, Arg.Any<CancellationToken>());
            _ = harness.PullRequests.UpdateBodyAsync(
                "someone/some-repo",
                50,
                Arg.Is<string>(body => body.Contains("## What the run did", StringComparison.Ordinal)),
                Arg.Any<CancellationToken>());
            _ = harness.PullRequests.MarkReadyAsync(
                "someone/some-repo", 50, Arg.Any<CancellationToken>());
        });
    }

    [Fact]
    public async Task RunAsync_DraftAlreadyOpenAndBodyUpdateRefused_StillMarksItReady()
    {
        var harness = new Harness();
        harness.PullRequests.UpdateBodyAsync(
                Arg.Any<string>(), Arg.Any<int>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new GitHubCliException("GitHub said no."));

        var result = await harness.Build().RunAsync(Run(run => Drafted(run)));

        result.Succeeded.ShouldBeTrue();
        await harness.Commits.Received(1).PushOrThrowAsync(
            Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        await harness.PullRequests.Received(1).MarkReadyAsync(
            "someone/some-repo", 50, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RunAsync_DraftAlreadyOpenAndMarkReadyRefused_SaysTheWorkIsOnGitHub()
    {
        var harness = new Harness();
        harness.PullRequests.MarkReadyAsync(
                Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new GitHubCliException("GitHub said no."));

        var result = await harness.Build().RunAsync(Run(run => Drafted(run)));

        result.Succeeded.ShouldBeFalse();
        result.Detail.ShouldContain("is on GitHub", Case.Sensitive);
        result.Detail.ShouldContain("could not be marked ready", Case.Sensitive);
        result.Detail.ShouldContain("GitHub said no.", Case.Sensitive);

        await harness.Commits.Received(1).PushOrThrowAsync(
            Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RunAsync_AdoptedAndMarkReadyRefused_KeepsTheNumber()
    {
        var harness = new Harness();
        harness.PullRequests.FindOpenAsync(
                Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new PullRequest(50, Url));
        harness.PullRequests.MarkReadyAsync(
                Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new GitHubCliException("GitHub said no."));

        var result = await harness.Build().RunAsync(Run());

        result.Succeeded.ShouldBeFalse();
        result.PullRequestNumber.ShouldBe(50);
        result.PullRequestUrl.ShouldBe(Url);
        result.Detail.ShouldContain("could not be marked ready", Case.Sensitive);

        await harness.Commits.Received(1).PushOrThrowAsync(
            Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RunAsync_PublishingRunsOutOfTime_FailsWithTheSentenceAndKeepsTheNumber()
    {
        var harness = new Harness();
        var clock = new FakeTimeProvider();
        var readying = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        harness.PullRequests.FindOpenAsync(
                Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new PullRequest(50, Url));
        harness.PullRequests.MarkReadyAsync(
                Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(async call =>
            {
                readying.TrySetResult();

                await Task.Delay(Timeout.Infinite, call.Arg<CancellationToken>());
            });

        var landing = harness.Build(new RunOptions { LandLimitMinutes = 45 }, clock)
            .RunAsync(Run());

        await readying.Task.WaitAsync(TestWaits.StuckAfter);

        clock.Advance(TimeSpan.FromMinutes(45));

        var result = await landing.WaitAsync(TestWaits.StuckAfter);

        result.Succeeded.ShouldBeFalse();
        result.Detail.ShouldBe("Landing ran out of time after 45 minutes. Retry it to try again.");
        result.PullRequestNumber.ShouldBe(50);
        result.PullRequestUrl.ShouldBe(Url);
    }

    [Fact]
    public async Task RunAsync_LookingForAnOpenPullRequestRefused_OpensNoneAndSaysTheWorkIsOnGitHub()
    {
        var harness = new Harness();
        harness.PullRequests.FindOpenAsync(
                Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new GitHubCliException("GitHub said no."));

        var result = await harness.Build().RunAsync(Run());

        result.Succeeded.ShouldBeFalse();
        result.PullRequestNumber.ShouldBeNull();
        result.Detail.ShouldContain("is on GitHub", Case.Sensitive);
        result.Detail.ShouldContain("could not be looked for", Case.Sensitive);
        result.Detail.ShouldContain("GitHub said no.", Case.Sensitive);

        await harness.PullRequests.DidNotReceive().OpenAsync(
            Arg.Any<NewPullRequest>(), Arg.Any<CancellationToken>());
        await harness.PullRequests.DidNotReceive().UpdateBodyAsync(
            Arg.Any<string>(), Arg.Any<int>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        await harness.PullRequests.DidNotReceive().MarkReadyAsync(
            Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
        await harness.PullRequests.DidNotReceive().CloseAsync(
            Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
        Received.InOrder(() =>
        {
            _ = harness.Commits.PushOrThrowAsync(
                Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
            _ = harness.PullRequests.FindOpenAsync(
                Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        });
    }

    [Fact]
    public async Task RunAsync_PullRequestRefused_SaysBranchIsOnGitHub()
    {
        var harness = new Harness();
        harness.PullRequests.OpenAsync(
                Arg.Any<NewPullRequest>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new GitHubCliException("GitHub said no."));

        var result = await harness.Build().RunAsync(Run());

        result.Succeeded.ShouldBeFalse();
        result.Detail.ShouldContain("is on GitHub", Case.Sensitive);
        result.Detail.ShouldContain("GitHub said no.", Case.Sensitive);

        Received.InOrder(() =>
        {
            _ = harness.Commits.PushOrThrowAsync(
                Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
            _ = harness.PullRequests.OpenAsync(
                Arg.Any<NewPullRequest>(), Arg.Any<CancellationToken>());
        });
    }

    [Fact]
    public async Task RunAsync_PullRequestRefused_KeepsRecord()
    {
        var harness = new Harness();
        harness.PullRequests.OpenAsync(
                Arg.Any<NewPullRequest>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new GitHubCliException("GitHub said no."));

        await harness.Build().RunAsync(Run());

        await harness.Record.DidNotReceive().RemoveAsync(
            Arg.Any<Run>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        await harness.Commits.DidNotReceive().WriteAsync(
            Arg.Any<StepCommitRequest>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RunAsync_RunHasRecord_OpensPullRequestBeforeClearingIt()
    {
        var harness = new Harness();
        var run = Run();

        var result = await harness.Build().RunAsync(run);

        result.Succeeded.ShouldBeTrue();

        Received.InOrder(() =>
        {
            _ = harness.Commits.PushOrThrowAsync(
                Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
            _ = harness.PullRequests.OpenAsync(
                Arg.Any<NewPullRequest>(), Arg.Any<CancellationToken>());
            _ = harness.Record.RemoveAsync(
                Arg.Any<Run>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
            _ = harness.Commits.WriteAsync(
                Arg.Any<StepCommitRequest>(), Arg.Any<CancellationToken>());
            _ = harness.Commits.PushAsync(
                Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        });

        await harness.Commits.Received(1).WriteAsync(
            Arg.Is<StepCommitRequest>(request =>
                !request.StageEverything
                && request.Subject == "Remove the run record now that #50 carries it"
                && request.AlsoStage.SequenceEqual(new[] { RecordPath, StepFiles.FolderOf(run) })
                && request.Trailers.SequenceEqual(StepTrailers.ForRunCommit(run))),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RunAsync_DraftAlreadyOpen_ClearsTheRecordAfterMarkingItReady()
    {
        var harness = new Harness();
        var run = Run(run => Drafted(run));

        var result = await harness.Build().RunAsync(run);

        result.Succeeded.ShouldBeTrue();

        Received.InOrder(() =>
        {
            _ = harness.PullRequests.MarkReadyAsync(
                "someone/some-repo", 50, Arg.Any<CancellationToken>());
            _ = harness.Record.RemoveAsync(
                Arg.Any<Run>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
            _ = harness.Commits.WriteAsync(
                Arg.Any<StepCommitRequest>(), Arg.Any<CancellationToken>());
            _ = harness.Commits.PushAsync(
                Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        });

        await harness.Commits.Received(1).WriteAsync(
            Arg.Is<StepCommitRequest>(request =>
                !request.StageEverything
                && request.Subject == "Remove the run record now that #50 carries it"
                && request.AlsoStage.SequenceEqual(new[] { RecordPath, StepFiles.FolderOf(run) })),
            Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(1, "", BaseCommit)]
    [InlineData(0, "feedfacefeedfacefeedfacefeedfacefeedface\n", "feedfacefeedfacefeedfacefeedfacefeedface")]
    public async Task RunAsync_MergeBaseAnswer_MeasuresFromItOrTheStoredBase(
        int exitCode, string mergeBase, string measuredFrom)
    {
        var harness = new Harness();
        harness.Git.TryRunAsync(
                Arg.Any<string>(),
                Arg.Any<IReadOnlyList<string>>(),
                Arg.Any<TimeSpan?>(),
                Arg.Any<CancellationToken>())
            .Returns(new ProcessResult(exitCode, mergeBase, ""));

        await harness.Build().RunAsync(Run());

        await harness.Git.Received(1).TryRunAsync(
            Directory,
            Arg.Is<IReadOnlyList<string>>(args => args.SequenceEqual(new[] { "merge-base", "HEAD", "origin/main" })),
            Arg.Any<TimeSpan?>(),
            Arg.Any<CancellationToken>());
        await harness.Commits.Received(1).MeasureAsync(
            Directory, measuredFrom, "HEAD", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RunAsync_StepFolderDeletedFromDisk_ClearsItFromTheBranchAnyway()
    {
        var harness = new Harness();
        var run = Run();

        var result = await harness.Build().RunAsync(run);

        result.Succeeded.ShouldBeTrue();

        await harness.Commits.Received(1).WriteAsync(
            Arg.Is<StepCommitRequest>(request =>
                request.AlsoStage.SequenceEqual(new[] { RecordPath, StepFiles.FolderOf(run) })),
            Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("write")]
    [InlineData("push")]
    public async Task RunAsync_ClearingRecordFails_StillSucceeds(string failing)
    {
        var harness = new Harness();

        if (failing == "write")
        {
            harness.Commits.WriteAsync(
                    Arg.Any<StepCommitRequest>(), Arg.Any<CancellationToken>())
                .ThrowsAsync(new GitCommandException("the clearing commit failed"));
        }
        else
        {
            harness.Commits.PushAsync(
                    Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
                .ThrowsAsync(new GitCommandException("the clearing push failed"));
        }

        var result = await harness.Build().RunAsync(Run());

        result.Succeeded.ShouldBeTrue();
    }

    [Fact]
    public async Task RunAsync_LockedFileDiffersFromAllowed_PublishesNothingAndNamesIt()
    {
        var harness = new Harness();
        harness.LockedFiles.UnallowedAsync(
                Arg.Any<string>(), Arg.Any<Run>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<string>>(["CLAUDE.md"]));

        var result = await harness.Build().RunAsync(Run());

        result.Succeeded.ShouldBeFalse();
        result.Detail.ShouldBe(
            "Nothing was published, because the locked files CLAUDE.md differ from the version the "
            + "person allowed. Retry Land to be asked about them.");

        await harness.Commits.DidNotReceive().PushOrThrowAsync(
            Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        await DidNotAskGitHub(harness);
    }

    [Fact]
    public async Task RunAsync_LockedFileDiffersFromAllowed_DoesNotMarkItsDraftReady()
    {
        var harness = new Harness();
        harness.LockedFiles.UnallowedAsync(
                Arg.Any<string>(), Arg.Any<Run>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<string>>(["CLAUDE.md"]));

        var result = await harness.Build().RunAsync(Run(run => Drafted(run)));

        result.Succeeded.ShouldBeFalse();
        await harness.Commits.DidNotReceive().PushOrThrowAsync(
            Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        await DidNotAskGitHub(harness);
    }

    [Fact]
    public async Task RunAsync_LockedFileDiffersFromAllowed_DoesNotFinishAnAdoptedPullRequest()
    {
        var harness = new Harness();
        harness.PullRequests.FindOpenAsync(
                Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new PullRequest(50, Url));
        harness.LockedFiles.UnallowedAsync(
                Arg.Any<string>(), Arg.Any<Run>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<string>>(["CLAUDE.md"]));

        var result = await harness.Build().RunAsync(Run());

        result.Succeeded.ShouldBeFalse();
        await harness.Commits.DidNotReceive().PushOrThrowAsync(
            Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        await DidNotAskGitHub(harness);
    }

    [Fact]
    public async Task RunAsync_LockedFilesCannotBeChecked_FailsWithoutPublishing()
    {
        var harness = new Harness();
        harness.LockedFiles.UnallowedAsync(
                Arg.Any<string>(), Arg.Any<Run>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new GitCommandException("git could not be started", GitFailure.CouldNotRunGit));

        var result = await harness.Build().RunAsync(Run());

        result.Succeeded.ShouldBeFalse();
        result.Detail.ShouldStartWith(
            "Whether the locked files differ from the version the person allowed could not be checked, "
            + "so nothing was published.",
            Case.Sensitive);
        await harness.Commits.DidNotReceive().PushOrThrowAsync(
            Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RunAsync_MeasureFails_FailsSayingItCouldNotBeWorkedOut()
    {
        var harness = new Harness();
        harness.Commits.MeasureAsync(
                Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new GitCommandException("the measure failed"));

        var result = await harness.Build().RunAsync(Run());

        result.Succeeded.ShouldBeFalse();
        result.Detail.ShouldStartWith(
            "What this run changed could not be worked out, so nothing was published.", Case.Sensitive);
        result.Detail.ShouldContain("the measure failed", Case.Sensitive);
    }

    [Fact]
    public async Task RunAsync_NoWorkingCopy_FailsSayingThereIsNoBranchToPublish()
    {
        var harness = new Harness();
        var run = RunBuilder.WithSteps(StepBuilder.Prepare(), StepBuilder.Land()).Build();

        var result = await harness.Build().RunAsync(run);

        result.Succeeded.ShouldBeFalse();
        result.Detail.ShouldBe(
            "There is no branch to publish, because the working copy was never made.");
    }

    private static Run Run(Func<Run, Run>? adjust = null)
    {
        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                StepBuilder.Check(),
                StepBuilder.Land())
            .Identified("0badcafe")
            .ForCard(35, "Land a finished run as a pull request")
            .InDirectory(Directory)
            .OnBranch(Branch)
            .CutFrom("main", BaseCommit)
            .Build()
            .Succeeded(0, "Copied the repository and cut a branch.")
            .Succeeded(1, "Read the card and wrote a plan.")
            .Succeeded(2, "Changed one file.")
            .Succeeded(3, "The build and tests passed.");

        return adjust is null ? run : adjust(run);
    }

    private static Run Drafted(Run run) => run with
    {
        PullRequestNumber = 50,
        PullRequestUrl = Url,
    };

    private static async Task DidNotAskGitHub(Harness harness)
    {
        await harness.PullRequests.DidNotReceive().FindOpenAsync(
            Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        await harness.PullRequests.DidNotReceive().OpenAsync(
            Arg.Any<NewPullRequest>(), Arg.Any<CancellationToken>());
        await harness.PullRequests.DidNotReceive().UpdateBodyAsync(
            Arg.Any<string>(), Arg.Any<int>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        await harness.PullRequests.DidNotReceive().MarkReadyAsync(
            Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
        await harness.PullRequests.DidNotReceive().CloseAsync(
            Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    /// <summary>The parts landing talks to, answering what git and GitHub would.</summary>
    private sealed class Harness
    {
        public Harness()
        {
            Git.TryRunAsync(
                    Arg.Any<string>(),
                    Arg.Any<IReadOnlyList<string>>(),
                    Arg.Any<TimeSpan?>(),
                    Arg.Any<CancellationToken>())
                .Returns(new ProcessResult(1, "", "no merge base"));

            Commits.MeasureAsync(
                    Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
                .Returns(new DiffSize(1, 1, 0));
            Commits.FileAsync(
                    Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
                .Returns("");
            Commits.WriteAsync(
                    Arg.Any<StepCommitRequest>(), Arg.Any<CancellationToken>())
                .Returns("clear-commit");
            Commits.PushAsync(
                    Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
                .Returns(true);
            Commits.PushOrThrowAsync(
                    Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
                .Returns(Task.CompletedTask);

            Record.PathOf(Arg.Any<Run>()).Returns(RecordPath);
            Record.RemoveAsync(Arg.Any<Run>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
                .Returns(Task.CompletedTask);

            PullRequests.FindOpenAsync(
                    Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
                .Returns((PullRequest?)null);
            PullRequests.OpenAsync(Arg.Any<NewPullRequest>(), Arg.Any<CancellationToken>())
                .Returns(new PullRequest(50, Url));
            PullRequests.UpdateBodyAsync(
                    Arg.Any<string>(), Arg.Any<int>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
                .Returns(Task.CompletedTask);
            PullRequests.MarkReadyAsync(
                    Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
                .Returns(Task.CompletedTask);
            PullRequests.CloseAsync(
                    Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
                .Returns(Task.CompletedTask);

            LockedFiles.UnallowedAsync(
                    Arg.Any<string>(), Arg.Any<Run>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult<IReadOnlyList<string>>([]));
        }

        public IGitRunner Git { get; } = Substitute.For<IGitRunner>();

        public IStepCommits Commits { get; } = Substitute.For<IStepCommits>();

        public IRunRecordFile Record { get; } = Substitute.For<IRunRecordFile>();

        public IPullRequestClient PullRequests { get; } = Substitute.For<IPullRequestClient>();

        public ILockedFilesGuard LockedFiles { get; } = Substitute.For<ILockedFilesGuard>();

        public LandingStep Build(RunOptions? options = null, TimeProvider? time = null) =>
            new(
                Git,
                Commits,
                Record,
                PullRequests,
                new PullRequestWords(Commits, NullLogger<PullRequestWords>.Instance),
                new FixedOptions<RunOptions>(options ?? new RunOptions()),
                time ?? TimeProvider.System,
                NullLogger<LandingStep>.Instance,
                LockedFiles);
    }
}
