using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.GitHub;
using KnowledgeNetworkCode.Orchestration.Runs.Coordination;
using KnowledgeNetworkCode.Orchestration.Runs.LiveUpdates;
using KnowledgeNetworkCode.Orchestration.Runs.PullRequestText;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Runs.StepMoves;
using KnowledgeNetworkCode.Orchestration.Runs.Storage;
using KnowledgeNetworkCode.Orchestration.TestSupport.Fakes;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Runs.Coordination;

/// <summary>
/// The clause a step's sentence carries when the machine slept during it, and what a round's
/// failure does once both reviewers are recorded.
/// </summary>
public sealed class StepStoppingTests
{
    private const int RoundAt = 3;

    private const int DraftNumber = 50;

    [Theory]
    [InlineData(30, "")]
    [InlineData(59, "")]
    [InlineData(60, " The machine slept for 1m during this step.")]
    [InlineData(2730, " The machine slept for 45m during this step.")]
    [InlineData(3599, " The machine slept for 59m during this step.")]
    [InlineData(3600, " The machine slept for 1h 0m during this step.")]
    [InlineData(23760, " The machine slept for 6h 36m during this step.")]
    public void SleepClause_ASleepOfEachLength_SaysWholeMinutesOnlyFromAMinuteUp(
        int seconds, string expected) =>
        StepStopping.SleepClause(TimeSpan.FromSeconds(seconds)).ShouldBe(expected);

    [Fact]
    public async Task SettlePairAsync_FailedPair_ClosesTheDraftTellsTheBoardAndAsksTheJudge()
    {
        var settling = new Settling(OpenDraftRun());

        await settling.Stopping.SettlePairAsync(
            settling.Run.Id, RoundAt, StepEvent.Fail, "A reviewer failed.", CancellationToken.None);

        await settling.PullRequests.Received(1).CloseAsync(
            settling.Run.Repository, DraftNumber, Arg.Any<CancellationToken>());
        await settling.Reporter.Received(1).ReportAsync(
            Arg.Is<Run>(run => run.Id == settling.Run.Id), RunMoment.Failed, Arg.Any<CancellationToken>());
        await settling.Judge.Received(1).RunAsync(
            settling.Run.Id, JudgeMoment.AfterFailure, RoundAt, null, Arg.Any<CancellationToken>());
        settling.Events.Received(1).Close(settling.Run.Id);
    }

    [Fact]
    public async Task SettlePairAsync_FailedPair_RefreshesTheDescriptionOfADraftItClosed()
    {
        var settling = new Settling(OpenDraftRun());

        await settling.Stopping.SettlePairAsync(
            settling.Run.Id, RoundAt, StepEvent.Fail, "A reviewer failed.", CancellationToken.None);

        await settling.PullRequests.Received(1).UpdateBodyAsync(
            settling.Run.Repository, DraftNumber, Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SettlePairAsync_InterruptedPair_LeavesTheDraftOpenRefreshesItAndTellsNobody()
    {
        var settling = new Settling(OpenDraftRun());

        await settling.Stopping.SettlePairAsync(
            settling.Run.Id, RoundAt, StepEvent.Interrupt, "No word from the agent.", CancellationToken.None);

        await settling.PullRequests.DidNotReceive().CloseAsync(
            Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
        await settling.PullRequests.Received(1).UpdateBodyAsync(
            settling.Run.Repository, DraftNumber, Arg.Any<string>(), Arg.Any<CancellationToken>());
        await settling.Reporter.DidNotReceive().ReportAsync(
            Arg.Any<Run>(), Arg.Any<RunMoment>(), Arg.Any<CancellationToken>());
        await settling.Judge.DidNotReceive().RunAsync(
            Arg.Any<string>(), Arg.Any<JudgeMoment>(), Arg.Any<int>(), Arg.Any<JudgeRound?>(), Arg.Any<CancellationToken>());
        settling.Events.Received(1).Close(settling.Run.Id);
    }

    [Fact]
    public async Task SettlePairAsync_PairOutOfAllowance_LeavesTheDraftOpenRefreshesItAndTellsNobody()
    {
        var settling = new Settling(OpenDraftRun());

        await settling.Stopping.SettlePairAsync(
            settling.Run.Id, RoundAt, StepEvent.RunOutOfAllowance, "The allowance ran out.", CancellationToken.None);

        await settling.PullRequests.DidNotReceive().CloseAsync(
            Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
        await settling.PullRequests.Received(1).UpdateBodyAsync(
            settling.Run.Repository, DraftNumber, Arg.Any<string>(), Arg.Any<CancellationToken>());
        await settling.Reporter.DidNotReceive().ReportAsync(
            Arg.Any<Run>(), Arg.Any<RunMoment>(), Arg.Any<CancellationToken>());
        await settling.Judge.DidNotReceive().RunAsync(
            Arg.Any<string>(), Arg.Any<JudgeMoment>(), Arg.Any<int>(), Arg.Any<JudgeRound?>(), Arg.Any<CancellationToken>());
        settling.Events.Received(1).Close(settling.Run.Id);
    }

    [Fact]
    public async Task SettlePairAsync_FailedPairWhileTheToolStops_TouchesNothingOutsideAndClosesTheTranscript()
    {
        // A machine switching off is not the run failing: the board is not told, the judge is not
        // asked, and the draft is neither closed nor rebuilt, since each could only be cancelled.
        var settling = new Settling(OpenDraftRun());

        await settling.Stopping.SettlePairAsync(
            settling.Run.Id, RoundAt, StepEvent.Fail, "A reviewer failed.", new CancellationToken(canceled: true));

        settling.PullRequests.ReceivedCalls().ShouldBeEmpty();
        await settling.Reporter.DidNotReceive().ReportAsync(
            Arg.Any<Run>(), Arg.Any<RunMoment>(), Arg.Any<CancellationToken>());
        await settling.Judge.DidNotReceive().RunAsync(
            Arg.Any<string>(), Arg.Any<JudgeMoment>(), Arg.Any<int>(), Arg.Any<JudgeRound?>(), Arg.Any<CancellationToken>());
        settling.Events.Received(1).Close(settling.Run.Id);
    }

    [Fact]
    public async Task SettlePairAsync_FailedPairOfARunWithNoJudge_TellsTheBoardAndAsksNoJudge()
    {
        var settling = new Settling(OpenDraftRun() with { Judge = null });

        await settling.Stopping.SettlePairAsync(
            settling.Run.Id, RoundAt, StepEvent.Fail, "A reviewer failed.", CancellationToken.None);

        await settling.Reporter.Received(1).ReportAsync(
            Arg.Is<Run>(run => run.Id == settling.Run.Id), RunMoment.Failed, Arg.Any<CancellationToken>());
        await settling.Judge.DidNotReceive().RunAsync(
            Arg.Any<string>(), Arg.Any<JudgeMoment>(), Arg.Any<int>(), Arg.Any<JudgeRound?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SettlePairAsync_FailedPairWhereTheCardIsTheReason_TellsTheBoardAndAsksNoJudge()
    {
        var settling = new Settling(OpenDraftRun());

        await settling.Stopping.SettlePairAsync(
            settling.Run.Id, RoundAt, StepEvent.Fail, "The card changed.", CancellationToken.None, judgeFailure: false);

        await settling.Reporter.Received(1).ReportAsync(
            Arg.Is<Run>(run => run.Id == settling.Run.Id), RunMoment.Failed, Arg.Any<CancellationToken>());
        await settling.Judge.DidNotReceive().RunAsync(
            Arg.Any<string>(), Arg.Any<JudgeMoment>(), Arg.Any<int>(), Arg.Any<JudgeRound?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SettlePairAsync_TheDraftCannotBeClosed_StillTellsTheBoardAndAsksTheJudge()
    {
        var settling = new Settling(OpenDraftRun());
        settling.PullRequests
            .CloseAsync(Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("GitHub refused."));

        await settling.Stopping.SettlePairAsync(
            settling.Run.Id, RoundAt, StepEvent.Fail, "A reviewer failed.", CancellationToken.None);

        await settling.Reporter.Received(1).ReportAsync(
            Arg.Is<Run>(run => run.Id == settling.Run.Id), RunMoment.Failed, Arg.Any<CancellationToken>());
        await settling.Judge.Received(1).RunAsync(
            settling.Run.Id, JudgeMoment.AfterFailure, RoundAt, null, Arg.Any<CancellationToken>());
        settling.Events.Received(1).Close(settling.Run.Id);
    }

    [Fact]
    public async Task SettlePairAsync_TheBoardCannotBeTold_StillClosesTheTranscriptAndAsksNoJudge()
    {
        var settling = new Settling(OpenDraftRun());
        settling.Reporter
            .ReportAsync(Arg.Any<Run>(), Arg.Any<RunMoment>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("The board is gone."));

        await Should.ThrowAsync<InvalidOperationException>(() => settling.Stopping.SettlePairAsync(
            settling.Run.Id, RoundAt, StepEvent.Fail, "A reviewer failed.", CancellationToken.None));

        settling.Events.Received(1).Close(settling.Run.Id);
        await settling.Judge.DidNotReceive().RunAsync(
            Arg.Any<string>(), Arg.Any<JudgeMoment>(), Arg.Any<int>(), Arg.Any<JudgeRound?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SettlePairAsync_TheRunIsGone_OnlyClosesTheTranscript()
    {
        var settling = new Settling(OpenDraftRun(), found: false);

        await settling.Stopping.SettlePairAsync(
            settling.Run.Id, RoundAt, StepEvent.Fail, "A reviewer failed.", CancellationToken.None);

        settling.PullRequests.ReceivedCalls().ShouldBeEmpty();
        await settling.Reporter.DidNotReceive().ReportAsync(
            Arg.Any<Run>(), Arg.Any<RunMoment>(), Arg.Any<CancellationToken>());
        settling.Events.Received(1).Close(settling.Run.Id);
    }

    /// <summary>A run in the middle of a review round, judged, with a draft pull request open on it.</summary>
    private static Run OpenDraftRun() =>
        RunBuilder.Usual()
            .JudgedBy("claude")
            .InDirectory("C:\\does-not-exist")
            .CutFrom("main", "basecafe0")
            .OpeningPullRequest(DraftNumber)
            .Build();

    /// <summary>
    /// A <see cref="StepStopping"/> over a store that holds one run, with everything it reaches out
    /// to recorded, so a test can say what it did and what it left alone.
    /// </summary>
    private sealed class Settling
    {
        public Settling(Run run, bool found = true)
        {
            Run = run;

            var store = Substitute.For<IRunStore>();
            store.Find(run.Id).Returns(found ? run : null);

            var commits = new PretendCommits();
            var briefs = Substitute.For<ITaskBriefBuilder>();
            briefs.BuildAsync(Arg.Any<Run>(), Arg.Any<CancellationToken>())
                .Returns(call => Task.FromResult(new TaskBrief
                {
                    Repository = call.Arg<Run>().Repository,
                    Title = call.Arg<Run>().CardTitle,
                }));

            PullRequests = Substitute.For<IPullRequestClient>();
            Reporter = Substitute.For<IRunStatusReporter>();
            Events = Substitute.For<IRunEventHub>();
            Judge = Substitute.For<IConflictJudge>();

            var upkeep = new DraftPullRequestUpkeep(
                store,
                briefs,
                commits,
                PullRequests,
                new PullRequestWords(commits, NullLogger<PullRequestWords>.Instance),
                NullLogger<DraftPullRequestUpkeep>.Instance);

            Stopping = new StepStopping(
                store,
                new StepMoveRecording(store, Events, NullLogger<StepMoveRecording>.Instance),
                upkeep,
                Reporter,
                Events,
                new LiveAttempts(store, TimeProvider.System),
                TimeProvider.System,
                new JudgeAsking(Judge, NullLogger<JudgeAsking>.Instance),
                NullLogger<StepStopping>.Instance);
        }

        public Run Run { get; }

        public StepStopping Stopping { get; }

        public IPullRequestClient PullRequests { get; }

        public IRunStatusReporter Reporter { get; }

        public IRunEventHub Events { get; }

        public IConflictJudge Judge { get; }
    }
}
