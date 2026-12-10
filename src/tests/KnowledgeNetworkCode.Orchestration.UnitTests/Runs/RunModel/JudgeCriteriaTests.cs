using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Runs.RunModel;

public sealed class JudgeCriteriaTests
{
    [Fact]
    public void Ids_Always_HoldEveryRowOfAdr014SectionThreeAJudgeMayName()
    {
        var rows = new[]
        {
            "reworded-repeat",
            "stuck-open",
            "unmerged-duplicate",
            "claimed-fixed",
            "failure-returns",
            "verdict-contradicts",
            "flag-again",
            "base-keeps-moving",
            "nothing-to-fix",
            "stand-off",
            "slow-progress",
            "back-and-forth",
            "reader-edited",
            "out-of-scope",
            "rule-gap",
            "other",
        };

        JudgeCriteria.Ids.ShouldBe(rows, ignoreOrder: true);
        JudgeCriteria.Ids.ShouldNotContain(JudgeCriteria.DidNotRun);
    }

    [Fact]
    public void Rows_Always_ReadToTheJudgeWithNoCardNumberAndNoClosingFullStop()
    {
        foreach (var row in JudgeCriteria.Rows)
        {
            row.LooksFor.ShouldNotContain("#");
            row.Where.ShouldNotContain("#");
            row.LooksFor.ShouldNotContain("once built");
            row.Where.ShouldNotContain("once built");
            row.LooksFor.ShouldNotEndWith(".");
            row.Where.ShouldNotEndWith(".");
        }
    }

    [Fact]
    public void Rows_Always_SayNothingOfCost()
    {
        foreach (var row in JudgeCriteria.Rows)
        {
            row.LooksFor.Contains("cost", StringComparison.OrdinalIgnoreCase).ShouldBeFalse();
            row.LooksFor.Contains("ceiling", StringComparison.OrdinalIgnoreCase).ShouldBeFalse();
            row.Where.Contains("cost", StringComparison.OrdinalIgnoreCase).ShouldBeFalse();
            row.Where.Contains("ceiling", StringComparison.OrdinalIgnoreCase).ShouldBeFalse();
        }
    }

    [Fact]
    public void Rows_ClaimedFixedAndNothingToFix_PointAtTheFindingsFile()
    {
        JudgeCriteria.Rows.Single(row => row.Id == "claimed-fixed").Where
            .ShouldStartWith("the findings file:");
        JudgeCriteria.Rows.Single(row => row.Id == "nothing-to-fix").Where
            .ShouldStartWith("the findings file:");
    }
}
