using KnowledgeNetworkCode.Orchestration.Runs.Coordination;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Runs.Coordination;

/// <summary>How the silence watch counts minutes in the note it writes on a step.</summary>
public sealed class SilenceWatchLoopTests
{
    [Theory]
    [InlineData(0, "0 minutes")]
    [InlineData(1, "1 minute")]
    [InlineData(2, "2 minutes")]
    [InlineData(60, "60 minutes")]
    public void Minutes_EachCount_IsSingularOnlyForOne(int count, string expected) =>
        SilenceWatchLoop.Minutes(count).ShouldBe(expected);
}
