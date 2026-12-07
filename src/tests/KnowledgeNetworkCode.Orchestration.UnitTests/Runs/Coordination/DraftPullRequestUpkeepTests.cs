using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.GitHub;
using KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;
using KnowledgeNetworkCode.Orchestration.Runs.Coordination;
using KnowledgeNetworkCode.Orchestration.Runs.PullRequestText;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Runs.Storage;
using KnowledgeNetworkCode.Orchestration.TestSupport.Fakes;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Runs.Coordination;

/// <summary>When a run's draft pull request opens, and when its description is rebuilt.</summary>
public sealed class DraftPullRequestUpkeepTests
{
    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(2, true)]
    public void HasPushedAStep_CommitBeforeThePosition_OnlyOpensAfterOne(int position, bool expected)
    {
        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(), StepBuilder.Plan(), StepBuilder.Edit(), StepBuilder.Land())
            .Build()
            .WithStep(1, step => step with { Commit = "pushed" });

        DraftPullRequestUpkeep.HasPushedAStep(run, position).ShouldBe(expected);
    }

    [Fact]
    public void HasPushedAStep_CommitAfterThePosition_IsNotSeen()
    {
        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(), StepBuilder.Plan(), StepBuilder.Edit(), StepBuilder.Land())
            .Build()
            .WithStep(2, step => step with { Commit = "pushed" });

        DraftPullRequestUpkeep.HasPushedAStep(run, 1).ShouldBeFalse();
    }

    [Fact]
    public async Task KeepPullRequestCurrentAsync_OnlyPrepareHasRun_OpensNothing()
    {
        var run = PushedRun();
        var pullRequests = Substitute.For<IPullRequestClient>();

        await Upkeep(run, pullRequests).KeepPullRequestCurrentAsync(run.Id, 0, CancellationToken.None);

        await pullRequests.DidNotReceive().OpenAsync(
            Arg.Any<NewPullRequest>(), Arg.Any<CancellationToken>());
        await pullRequests.DidNotReceive().FindOpenAsync(
            Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task KeepPullRequestCurrentAsync_FirstStepAfterPreparePushed_OpensTheDraft()
    {
        var run = PushedRun(commitAt: 1);
        var pullRequests = Substitute.For<IPullRequestClient>();

        await Upkeep(run, pullRequests).KeepPullRequestCurrentAsync(run.Id, 1, CancellationToken.None);

        await pullRequests.Received(1).OpenAsync(
            Arg.Is<NewPullRequest>(request => request.Draft), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task KeepPullRequestCurrentAsync_OutsideCardQuestionNotAnswered_OpensNothing()
    {
        var run = OutsideCardRun();
        var pullRequests = Substitute.For<IPullRequestClient>();

        await Upkeep(run, pullRequests).KeepPullRequestCurrentAsync(run.Id, 1, CancellationToken.None);

        await pullRequests.DidNotReceive().OpenAsync(
            Arg.Any<NewPullRequest>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task KeepPullRequestCurrentAsync_NewestOutsideCardAnswerIsDrop_OpensNothing()
    {
        var run = OutsideCardRun(DecideAnswer.Drop, pushed: true);
        var pullRequests = Substitute.For<IPullRequestClient>();

        await Upkeep(run, pullRequests).KeepPullRequestCurrentAsync(run.Id, 2, CancellationToken.None);

        await pullRequests.DidNotReceive().OpenAsync(
            Arg.Any<NewPullRequest>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task KeepPullRequestCurrentAsync_RunHoldsANumber_RebuildsInsteadOfOpening()
    {
        var run = PushedRun(commitAt: 1) with { PullRequestNumber = 50 };
        var pullRequests = Substitute.For<IPullRequestClient>();

        await Upkeep(run, pullRequests).KeepPullRequestCurrentAsync(run.Id, 1, CancellationToken.None);

        pullRequests.ReceivedCalls()
            .ShouldContain(call => call.GetMethodInfo().Name == "UpdateBodyAsync");
        await pullRequests.DidNotReceive().OpenAsync(
            Arg.Any<NewPullRequest>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task KeepPullRequestCurrentAsync_OpenRefused_LogsAndCarriesOn()
    {
        var run = PushedRun(commitAt: 1);
        var pullRequests = Substitute.For<IPullRequestClient>();
        pullRequests.OpenAsync(Arg.Any<NewPullRequest>(), Arg.Any<CancellationToken>())
            .Returns<PullRequest>(_ => throw new GitHubCliException("GitHub said no."));
        var logger = Substitute.For<ILogger<DraftPullRequestUpkeep>>();

        await Upkeep(run, pullRequests, logger)
            .KeepPullRequestCurrentAsync(run.Id, 1, CancellationToken.None);

        logger.ReceivedCalls()
            .ShouldContain(call => call.GetMethodInfo().Name == "Log");
    }

    [Fact]
    public async Task OpenDraftAtEndingAsync_RunHoldsNoNumber_OpensTheDraft()
    {
        var run = PushedRun(commitAt: 1);
        var pullRequests = Substitute.For<IPullRequestClient>();

        await Upkeep(run, pullRequests).OpenDraftAtEndingAsync(run.Id, CancellationToken.None);

        await pullRequests.Received(1).OpenAsync(
            Arg.Any<NewPullRequest>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task OpenDraftAtEndingAsync_RunHoldsANumber_AsksGitHubNothing()
    {
        var run = PushedRun(commitAt: 1) with { PullRequestNumber = 50 };
        var pullRequests = Substitute.For<IPullRequestClient>();

        await Upkeep(run, pullRequests).OpenDraftAtEndingAsync(run.Id, CancellationToken.None);

        pullRequests.ReceivedCalls().ShouldBeEmpty();
    }

    [Fact]
    public async Task RebuildIfInterruptedAsync_StillInterrupted_RebuildsTheDescription()
    {
        var run = (PushedRun(commitAt: 1) with { PullRequestNumber = 50 }).Interrupted(1, "The tool stopped.");
        var pullRequests = Substitute.For<IPullRequestClient>();

        await Upkeep(run, pullRequests).RebuildIfInterruptedAsync(run.Id, CancellationToken.None);

        pullRequests.ReceivedCalls()
            .ShouldContain(call => call.GetMethodInfo().Name == "UpdateBodyAsync");
    }

    [Fact]
    public async Task RebuildIfInterruptedAsync_RetriedMeanwhile_DoesNothing()
    {
        var run = PushedRun(commitAt: 1) with { PullRequestNumber = 50 };
        var pullRequests = Substitute.For<IPullRequestClient>();

        await Upkeep(run, pullRequests).RebuildIfInterruptedAsync(run.Id, CancellationToken.None);

        pullRequests.ReceivedCalls().ShouldBeEmpty();
    }

    [Fact]
    public async Task RebuildIfInterruptedAsync_NoNumber_DoesNothing()
    {
        var run = PushedRun(commitAt: 1).Interrupted(1, "The tool stopped.");
        var pullRequests = Substitute.For<IPullRequestClient>();

        await Upkeep(run, pullRequests).RebuildIfInterruptedAsync(run.Id, CancellationToken.None);

        pullRequests.ReceivedCalls().ShouldBeEmpty();
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, true)]
    [InlineData(3, true)]
    public void MayHoldUnrecordedPullRequest_NoNumberAfterAPush_FromTheStepAfterThePushOn(
        int position, bool expected)
    {
        var run = PushedRun(commitAt: 1);

        DraftPullRequestUpkeep.MayHoldUnrecordedPullRequest(run, position).ShouldBe(expected);
    }

    [Fact]
    public void MayHoldUnrecordedPullRequest_RecordedNumber_ReturnsFalse()
    {
        var run = PushedRun(commitAt: 1) with { PullRequestNumber = 50 };

        DraftPullRequestUpkeep.MayHoldUnrecordedPullRequest(run, 3).ShouldBeFalse();
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, true)]
    public void MayHoldUnrecordedPullRequest_NoPushedStep_OnlyALaterLandAttempt(int lastAttempt, bool expected)
    {
        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(), StepBuilder.Plan(), StepBuilder.Edit(), StepBuilder.Land())
            .Build();

        run = run.WithStep(run.Steps.Count - 1, step => step with { Attempt = lastAttempt });

        DraftPullRequestUpkeep.MayHoldUnrecordedPullRequest(run, run.Steps.Count - 1).ShouldBe(expected);
    }

    private static Run PushedRun(int? commitAt = null)
    {
        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(), StepBuilder.Plan(), StepBuilder.Edit(), StepBuilder.Review(), StepBuilder.Land())
            .InDirectory("C:\\does-not-exist")
            .OnBranch("kn/run")
            .CutFrom("main", "basecafe0")
            .Build();

        return commitAt is { } at ? run.WithStep(at, step => step with { Commit = "pushed" }) : run;
    }

    private static Run OutsideCardRun(DecideAnswer? answer = null, bool pushed = false)
    {
        var steps = pushed
            ? new[]
            {
                StepBuilder.Prepare(), StepBuilder.Plan(),
                StepBuilder.Decide(RunStepOrigin.OutsideCard), StepBuilder.Land(),
            }
            : new[]
            {
                StepBuilder.Prepare(), StepBuilder.Decide(RunStepOrigin.OutsideCard), StepBuilder.Land(),
            };

        var decision = pushed ? 2 : 1;
        var run = RunBuilder.WithSteps(steps)
            .InDirectory("C:\\does-not-exist")
            .OnBranch("kn/run")
            .CutFrom("main", "basecafe0")
            .Build()
            .WithStep(decision, step => step with
            {
                StartedAt = answer is null ? null : DateTimeOffset.UtcNow,
                Concerns =
                [
                    new PauseConcern
                    {
                        Id = "2.1",
                        Kind = PauseConcernKind.OutsideCard,
                        Sentence = "A card from outside.",
                        CardVersion = "a-version",
                        Answer = answer,
                    },
                ],
            });

        return pushed ? run.WithStep(1, step => step with { Commit = "pushed" }) : run;
    }

    private static DraftPullRequestUpkeep Upkeep(
        Run run,
        IPullRequestClient pullRequests,
        ILogger<DraftPullRequestUpkeep>? logger = null)
    {
        var store = Substitute.For<IRunStore>();
        store.Find(run.Id).Returns(run);
        store.Update(run.Id, Arg.Any<Func<Run, Run>>())
            .Returns(call => call.Arg<Func<Run, Run>>()(run));

        var commits = new PretendCommits();
        var briefs = Substitute.For<ITaskBriefBuilder>();
        briefs.BuildAsync(Arg.Any<Run>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult(new TaskBrief
            {
                Repository = call.Arg<Run>().Repository,
                Title = call.Arg<Run>().CardTitle,
            }));

        return new DraftPullRequestUpkeep(
            store,
            briefs,
            commits,
            pullRequests,
            new PullRequestWords(commits, NullLogger<PullRequestWords>.Instance),
            logger ?? NullLogger<DraftPullRequestUpkeep>.Instance);
    }
}
