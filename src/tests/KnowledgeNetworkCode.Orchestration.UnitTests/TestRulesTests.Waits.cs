using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests;

/// <summary>
/// The suite's wait rule: a test waits on a signal, never on a clock, unless a named row below says
/// why it cannot. A raw wait is a clock by another name even when it is short.
/// </summary>
public sealed partial class TestRulesTests
{
    /// <summary>
    /// The waits a person has looked at and kept, with the member each sits in and why. A kept wait
    /// names the member, never a line number, so a moved line is a finding and a new wait in a kept
    /// member is still covered by that member's reason.
    /// </summary>
    private static readonly (string File, string Member, string Reason)[] KeptWaits =
    [
        (
            "KnowledgeNetworkCode.Orchestration.IntegrationTests/Processes/ProcessRunnerTests.cs",
            "ReadProcessIdAsync",
            "A child program writes the file and there is no signal to wait on; the loop is bounded and short."),
        (
            "KnowledgeNetworkCode.Orchestration.IntegrationTests/Runs/Coordination/RunCoordinatorAnswerAsyncTests.cs",
            "AnswerAsync_BeforeTheLastPassHasUnwound_StillHoldsOnePlace",
            "Lets a wrongly launched pass surface after the answer; it proves an absence, so it has no signal to wait on."),
        (
            "KnowledgeNetworkCode.Orchestration.IntegrationTests/Runs/Coordination/RunCoordinatorCancelAsyncTests.cs",
            "WaitForTheCancel",
            "A stand-in that holds until the test's own token cancels it; the wait is unbounded on purpose and is not timed."),
        (
            "KnowledgeNetworkCode.Orchestration.IntegrationTests/Runs/Coordination/RunCoordinatorCancelAsyncTests.cs",
            "CancelAsync_DraftCannotBeClosedInTime_StillCancels",
            "A stand-in that holds until the test cancels it; the wait is unbounded on purpose and is not timed."),
        (
            "KnowledgeNetworkCode.Orchestration.IntegrationTests/Runs/Coordination/RunCoordinatorDiscardAsyncTests.cs",
            "DiscardAsync_FailureRecordedButPassUnwinding_WaitsForThePass",
            "Lets a wrong early finish surface before checking the move still runs; it proves an absence."),
        (
            "KnowledgeNetworkCode.Orchestration.IntegrationTests/Runs/Coordination/RunCoordinatorMergeAsyncTests.cs",
            "MergeAsync_PassStillUnwinding_WaitsForItThenMerges",
            "Lets a wrong early merge surface before checking the move still runs; it proves an absence."),
        (
            "KnowledgeNetworkCode.Orchestration.IntegrationTests/Runs/Coordination/RunCoordinatorRetryAsyncTests.cs",
            "RetryAsync_FailurePassStillUnwinding_WaitsForItThenRetries",
            "Lets a wrong early retry surface before checking the move still runs; it proves an absence."),
        (
            "KnowledgeNetworkCode.Orchestration.IntegrationTests/Runs/Coordination/RunCoordinatorStartAsyncLimitsTests.cs",
            "StartAsync_DraftUpkeepRunsOutOfTime_TheWalkGoesOn",
            "The shared stuck guard itself, holding an upkeep the limit never reaches; it is the stand-in's only bound."),
        (
            "KnowledgeNetworkCode.Orchestration.IntegrationTests/Runs/Coordination/RunCoordinatorStartAsyncLimitsTests.cs",
            "StartAsync_LimitSetBelowOne_UsesTheDefault",
            "Lets the moved clock's effect land before the check; it proves an absence."),
        (
            "KnowledgeNetworkCode.Orchestration.IntegrationTests/Runs/Coordination/RunCoordinatorStartAsyncPowerTests.cs",
            "StartAsync_MachineSleptThroughTheSilence_DoesNotStop",
            "Lets a wrong stop land on the watch's own thread before the check; it proves an absence."),
        (
            "KnowledgeNetworkCode.Orchestration.IntegrationTests/Runs/Coordination/RunCoordinatorStartAsyncSilenceTests.cs",
            "StartAsync_StepThrowsAfterASilence_KeepsItsFailureSentence",
            "Lets a wrong poll land on the watch's own thread before the check; it proves an absence."),
        (
            "KnowledgeNetworkCode.Orchestration.IntegrationTests/Runs/Coordination/RunCoordinatorStartAsyncSilenceTests.cs",
            "StartAsync_SilenceWatchOff_NeverStops",
            "Lets a wrong stop land on the watch's own thread before the check; it proves an absence."),
        (
            "KnowledgeNetworkCode.Orchestration.IntegrationTests/Runs/Coordination/RunCoordinatorStartAsyncReviewPairTests.cs",
            "RetryAsync_AReviewerGoesSilent_TheOtherRunsToItsEndAndBothAreRecorded",
            "A stand-in reviewer that holds until the test's silence watch cancels it; the wait is unbounded on purpose."),
        (
            "KnowledgeNetworkCode.Orchestration.IntegrationTests/Runs/Coordination/RunCoordinatorStartAsyncReviewPairTests.cs",
            "CancelAsync_WhileBothReviewersRun_CancelsBoth",
            "A stand-in reviewer that holds until the test cancels it; the wait is unbounded on purpose."),
        (
            "KnowledgeNetworkCode.Orchestration.IntegrationTests/Runs/Coordination/RunCoordinatorStartAsyncReviewPairTests.cs",
            "Dispose_OneReviewerHasEndedWhileTheOtherRuns_InterruptsBothWithoutSealingItsWords",
            "A stand-in reviewer that holds until the test disposes the coordinator; the wait is unbounded on purpose."),
        (
            "KnowledgeNetworkCode.Orchestration.IntegrationTests/Runs/Coordination/RunCoordinatorStartAsyncReviewPairTests.cs",
            "Dispose_BothReviewersRun_TellsNeitherTheBoardNorTheJudgeAndLeavesTheDraftAlone",
            "A stand-in reviewer that holds until the test disposes the coordinator; the wait is unbounded on purpose."),
        (
            "KnowledgeNetworkCode.Orchestration.IntegrationTests/Support/Builders/AgentStepRunnerTestsBase.StandIns.cs",
            "WriteAsync",
            "A stand-in commit that holds until the test cancels it; the wait is unbounded on purpose."),
        (
            "KnowledgeNetworkCode.Orchestration.IntegrationTests/Support/Builders/RunCoordinatorTestsBase.StandIns.cs",
            "RunAsync",
            "A stand-in step held until cancelled, a brief landing for that cancellation, and a 5 ms window for wrongly concurrent starts."),
        (
            "KnowledgeNetworkCode.Orchestration.IntegrationTests/Support/Builders/RunCoordinatorTestsBase.StandIns.cs",
            "SweepAsync",
            "A stand-in sweep that holds until the test cancels it; the wait is unbounded on purpose."),
        (
            "KnowledgeNetworkCode.Orchestration.IntegrationTests/Support/Builders/RunCoordinatorTestsBase.StandIns.cs",
            "HeldAsync",
            "A stand-in read that holds until the test cancels it; the wait is unbounded on purpose."),
        (
            "KnowledgeNetworkCode.Orchestration.IntegrationTests/Support/Fakes/StoppedProcess.cs",
            "HasStopped",
            "A stand-in that stays stopped; the delay only keeps it alive while the caller looks."),
        (
            "KnowledgeNetworkCode.Orchestration.TestSupport/Files/TempFolder.cs",
            "NewFolder",
            "The create retry backoff for a transient folder error on Windows; it is not a test wait."),
        (
            "KnowledgeNetworkCode.Orchestration.TestSupport/Files/TempFolder.cs",
            "Dispose",
            "The delete retry backoff for a file a scanner briefly holds on Windows; it is not a test wait."),
        (
            "KnowledgeNetworkCode.Orchestration.UnitTests/Runs/StepRunning/LandingStepTests.cs",
            "RunAsync_PublishingRunsOutOfTime_FailsWithTheSentenceAndKeepsTheNumber",
            "A stand-in that holds until the test cancels it; the wait is unbounded on purpose."),
    ];

    [Fact]
    public void TestWaits_Always_WaitOnASignalOrAreNamed()
    {
        var tests = Path.Combine(RepositoryRoot(), "src/tests");

        AssertNone(
            RawWaitOffences(tests, KeptWaits),
            "A test waits on a signal, never on a clock, unless a named row says why. These wait on a clock:");
    }

    [Fact]
    public void WaitRule_Always_NamesAnExpressionBodiedWait()
    {
        using var folder = new TempFolder("kn-rules-");
        var planted = Path.Combine(folder.Path, "Planted");

        // Built from two pieces so this file does not hold the text the rule searches for.
        var wait = "Task." + "Delay(200)";

        Directory.CreateDirectory(planted);
        File.WriteAllText(
            Path.Combine(planted, "ExpressionBodiedTests.cs"),
            """
            namespace KnowledgeNetworkCode.Orchestration.UnitTests.Planted;

            public sealed class ExpressionBodiedTests
            {
                private static Task Slow() => WAIT;

                private static Task SlowProperty => WAIT;

                private static readonly Func<Task> SlowField = () => WAIT;

                [Fact]
                public async Task UsesIt()
                {
                    await Slow();
                }
            }
            """.Replace("WAIT", wait, StringComparison.Ordinal));

        RawWaitOffences(folder.Path, []).Order().ShouldBe(
            new[]
            {
                $"Planted/ExpressionBodiedTests.cs: Slow: private static Task Slow() => {wait};",
                $"Planted/ExpressionBodiedTests.cs: SlowField: private static readonly Func<Task> SlowField = () => {wait};",
                $"Planted/ExpressionBodiedTests.cs: SlowProperty: private static Task SlowProperty => {wait};",
            }.Order());
    }

    [Fact]
    public void WaitRule_Always_NamesABlockBodiedPropertyWait()
    {
        using var folder = new TempFolder("kn-rules-");
        var planted = Path.Combine(folder.Path, "Planted");

        // Built from two pieces so this file does not hold the text the rule searches for.
        var wait = "Task." + "Delay(200)";

        Directory.CreateDirectory(planted);
        File.WriteAllText(
            Path.Combine(planted, "BlockBodiedTests.cs"),
            """
            namespace KnowledgeNetworkCode.Orchestration.UnitTests.Planted;

            public sealed class BlockBodiedTests
            {
                private static Task KeptMethod()
                {
                    return Task.CompletedTask;
                }

                private static Task SlowProperty
                {
                    get { return WAIT; }
                }
            }
            """.Replace("WAIT", wait, StringComparison.Ordinal));

        // The kept method above the property proves the wait is named for the property, not for
        // the method it would otherwise inherit.
        RawWaitOffences(
            folder.Path,
            [("Planted/BlockBodiedTests.cs", "KeptMethod", "planted to prove the property is named")])
            .ShouldBe(
                new[] { $"Planted/BlockBodiedTests.cs: SlowProperty: get {{ return {wait}; }}" });
    }
}
