using System.Globalization;
using KnowledgeNetworkCode.Orchestration.Agents;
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
    public void For_WithSpending_AddsCostTrailersBeforeOutcome()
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
            new("Cost-Usd", "0.4213"),
            new("Duration", "412.3"),
            new("Turns", "7"),
            new("Input-Tokens", "11"),
            new("Output-Tokens", "12"),
            new("Cache-Read-Tokens", "13"),
            new("Cache-Write-Tokens", "14"),
            new("Reasoning-Tokens", "15"),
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
            held: ["CLAUDE.md", "docs/ADR-014-new.md"],
            spending: new StepSpending(
                0.4213m,
                TimeSpan.FromSeconds(412.3),
                7,
                new AgentUsage(11, 12, 13, 14, 15, TimeSpan.FromSeconds(1))));

        trailers.ShouldBe(expected);
    }

    [Theory]
    [MemberData(nameof(SpendingRows))]
    public void For_FigureNotReported_LeavesItOut(
        StepSpending spending,
        KeyValuePair<string, string>[] expectedSpending)
    {
        var trailers = StepTrailers.For(
            RunWithCardAndBoardItem(),
            "edit",
            3,
            2,
            "basec0ffee",
            StepOutcome.Failed,
            held: ["CLAUDE.md"],
            spending: spending);

        trailers
            .Where(pair => SpendingKeys.Contains(pair.Key))
            .ToList()
            .ShouldBe(expectedSpending);
    }

    [Fact]
    public void For_CommaDecimalCulture_WritesInvariantFourPlaces()
    {
        var culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("de-DE");

        try
        {
            var trailers = StepTrailers.For(
                RunWithCardAndBoardItem(),
                "edit",
                3,
                2,
                "basec0ffee",
                StepOutcome.Failed,
                spending: new StepSpending(0.42126m, TimeSpan.FromSeconds(412.3), 7, null));

            trailers.Single(pair => pair.Key == "Cost-Usd").Value.ShouldBe("0.4213");
            trailers.Single(pair => pair.Key == "Duration").Value.ShouldBe("412.3");
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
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

    private static readonly string[] SpendingKeys =
    [
        "Cost-Usd",
        "Duration",
        "Turns",
        "Input-Tokens",
        "Output-Tokens",
        "Cache-Read-Tokens",
        "Cache-Write-Tokens",
        "Reasoning-Tokens",
    ];

    public static TheoryData<StepSpending, KeyValuePair<string, string>[]> SpendingRows
    {
        get
        {
            var full = new AgentUsage(11, 12, 13, 14, 15, TimeSpan.FromSeconds(1));

            return new()
            {
                {
                    new StepSpending(null, TimeSpan.FromSeconds(412.3), 7, full),
                    new KeyValuePair<string, string>[]
                    {
                        new("Duration", "412.3"),
                        new("Turns", "7"),
                        new("Input-Tokens", "11"),
                        new("Output-Tokens", "12"),
                        new("Cache-Read-Tokens", "13"),
                        new("Cache-Write-Tokens", "14"),
                        new("Reasoning-Tokens", "15"),
                    }
                },
                {
                    new StepSpending(0.4213m, TimeSpan.FromSeconds(412.3), 7, null),
                    new KeyValuePair<string, string>[]
                    {
                        new("Cost-Usd", "0.4213"),
                        new("Duration", "412.3"),
                        new("Turns", "7"),
                    }
                },
                {
                    new StepSpending(
                        0.4213m,
                        TimeSpan.FromSeconds(412.3),
                        7,
                        new AgentUsage(11, null, 13, null, 15, null)),
                    new KeyValuePair<string, string>[]
                    {
                        new("Cost-Usd", "0.4213"),
                        new("Duration", "412.3"),
                        new("Turns", "7"),
                        new("Input-Tokens", "11"),
                        new("Cache-Read-Tokens", "13"),
                        new("Reasoning-Tokens", "15"),
                    }
                },
                {
                    new StepSpending(0.4213m, TimeSpan.FromSeconds(412.3), 0, full),
                    new KeyValuePair<string, string>[]
                    {
                        new("Cost-Usd", "0.4213"),
                        new("Duration", "412.3"),
                        new("Input-Tokens", "11"),
                        new("Output-Tokens", "12"),
                        new("Cache-Read-Tokens", "13"),
                        new("Cache-Write-Tokens", "14"),
                        new("Reasoning-Tokens", "15"),
                    }
                },
                {
                    new StepSpending(0.4213m, TimeSpan.Zero, 7, full),
                    new KeyValuePair<string, string>[]
                    {
                        new("Cost-Usd", "0.4213"),
                        new("Turns", "7"),
                        new("Input-Tokens", "11"),
                        new("Output-Tokens", "12"),
                        new("Cache-Read-Tokens", "13"),
                        new("Cache-Write-Tokens", "14"),
                        new("Reasoning-Tokens", "15"),
                    }
                },
                {
                    new StepSpending(
                        0.4213m,
                        TimeSpan.FromSeconds(412.3),
                        7,
                        new AgentUsage(0, 12, 13, 14, 15, null)),
                    new KeyValuePair<string, string>[]
                    {
                        new("Cost-Usd", "0.4213"),
                        new("Duration", "412.3"),
                        new("Turns", "7"),
                        new("Input-Tokens", "0"),
                        new("Output-Tokens", "12"),
                        new("Cache-Read-Tokens", "13"),
                        new("Cache-Write-Tokens", "14"),
                        new("Reasoning-Tokens", "15"),
                    }
                },
            };
        }
    }

    private static Run RunWithCardAndBoardItem() => RunBuilder.Usual().OnBoardItem("PVTI_item").Build();
}
