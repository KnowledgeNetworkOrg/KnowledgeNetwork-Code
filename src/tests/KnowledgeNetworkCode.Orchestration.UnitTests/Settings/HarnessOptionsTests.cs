using KnowledgeNetworkCode.Orchestration.Settings;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Settings;

/// <summary>The point a launch reads, including one a person hand-edited outside the page's range.</summary>
public sealed class HarnessOptionsTests
{
    [Theory]
    [InlineData(50_000, 100_000)]
    [InlineData(1_500_000, 1_000_000)]
    [InlineData(-1, 0)]
    public void For_OutOfRangePoint_GivesTheNearestUsablePoint(int saved, int expected)
    {
        var harnesses = new HarnessOptions { CompactAt = { ["claude"] = saved } };

        harnesses.For("claude").ShouldBe(expected);
    }

    [Fact]
    public void For_NameInAnotherCase_GivesThePoint()
    {
        var harnesses = new HarnessOptions { CompactAt = { ["Claude"] = 200_000 } };

        harnesses.For("claude").ShouldBe(200_000);
    }
}
