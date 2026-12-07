using KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Runs.BranchRecord;

/// <summary>
/// The one place every commit's trailers are built: each list it returns, whole and in order.
/// </summary>
/// <remarks>
/// The keys are spelled out here on purpose. A test that read them back through the code would agree
/// with any renaming; spelling them out checks the record format from outside the code, which is
/// what a git query reads.
/// </remarks>
public sealed class StepTrailersTests
{
    [Fact]
    public void For_AgentStepWithEverything_ListsEveryTrailerInOrder()
    {
        var run = RunWithCardAndBoardItem();

        KeyValuePair<string, string>[] expected =
        [
            new("Run-Id", "a3f21b9c"),
            new("Step", "edit"),
            new("Step-Id", "3"),
            new("Step-Position", "2"),
            new("Step-Base", "basec0ffee"),
            new("Card", "someone/some-repo#31"),
            new("Board-Item", "PVTI_item"),
            new("Agent", "claude-code 2.1.269"),
            new("Session", "session-42"),
            new("Attempt", "2"),
            new("Cause", "person"),
            new("Held", "CLAUDE.md"),
            new("Held", "docs/ADR-014-new.md"),
            new("Outcome", "failed"),
        ];

        var trailers = StepTrailers.For(
            run,
            "edit",
            3,
            2,
            "basec0ffee",
            StepOutcome.Failed,
            agent: "claude-code 2.1.269",
            sessionId: "session-42",
            attempt: 2,
            cause: "person",
            held: ["CLAUDE.md", "docs/ADR-014-new.md"]);

        trailers.ShouldBe(expected);
    }

    [Fact]
    public void For_PersonStep_LeavesOutAgentSessionAndAttempt()
    {
        var run = RunWithCardAndBoardItem();

        KeyValuePair<string, string>[] expected =
        [
            new("Run-Id", "a3f21b9c"),
            new("Step", "approve"),
            new("Step-Id", "4"),
            new("Step-Position", "3"),
            new("Step-Base", "basec0ffee"),
            new("Card", "someone/some-repo#31"),
            new("Board-Item", "PVTI_item"),
            new("Outcome", "succeeded"),
        ];

        var trailers = StepTrailers.For(
            run,
            "approve",
            4,
            3,
            "basec0ffee",
            StepOutcome.Succeeded,
            cause: "person");

        trailers.ShouldBe(expected);
    }

    [Fact]
    public void For_RunWithNoCard_LeavesOutCardAndBoardItem()
    {
        var run = RunBuilder.Usual().Build() with { CardNumber = null };

        KeyValuePair<string, string>[] expected =
        [
            new("Run-Id", "a3f21b9c"),
            new("Step", "plan"),
            new("Step-Id", "2"),
            new("Step-Position", "1"),
            new("Step-Base", "basec0ffee"),
            new("Outcome", "succeeded"),
        ];

        var trailers = StepTrailers.For(run, "plan", 2, 1, "basec0ffee", StepOutcome.Succeeded);

        trailers.ShouldBe(expected);
    }

    [Fact]
    public void ForRetry_SecondAttempt_ListsOpeningAttemptAndPersonCause()
    {
        var run = RunWithCardAndBoardItem();

        KeyValuePair<string, string>[] expected =
        [
            new("Run-Id", "a3f21b9c"),
            new("Step", "edit"),
            new("Step-Id", "3"),
            new("Step-Position", "2"),
            new("Step-Base", "basec0ffee"),
            new("Card", "someone/some-repo#31"),
            new("Board-Item", "PVTI_item"),
            new("Attempt", "2"),
            new("Cause", "person"),
        ];

        var trailers = StepTrailers.ForRetry(run, "edit", 3, 2, "basec0ffee", 2);

        trailers.ShouldBe(expected);
    }

    [Fact]
    public void ForJudgeSession_Always_GivesRunIdSessionAndOutcomeInOrder()
    {
        KeyValuePair<string, string>[] expected =
        [
            new("Run-Id", "a3f21b9c"),
            new("Judge-Session", "3"),
            new("Outcome", "succeeded"),
        ];

        var trailers = StepTrailers.ForJudgeSession(RunBuilder.Usual().Build(), 3);

        trailers.ShouldBe(expected);
    }

    [Fact]
    public void ForRunCommit_Always_ListsRunIdAndSucceeded()
    {
        KeyValuePair<string, string>[] expected =
        [
            new("Run-Id", "a3f21b9c"),
            new("Outcome", "succeeded"),
        ];

        var trailers = StepTrailers.ForRunCommit(RunBuilder.Usual().Build());

        trailers.ShouldBe(expected);
    }

    private static Run RunWithCardAndBoardItem() => RunBuilder.Usual().OnBoardItem("PVTI_item").Build();
}
