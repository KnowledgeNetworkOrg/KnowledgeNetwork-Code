using KnowledgeNetworkCode.Orchestration.Startup;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Startup;

/// <summary>
/// Knowing that a start of the page server is under way, so a board that has not come up yet is
/// not mistaken for one that has gone.
/// </summary>
public sealed class PageServerStartTests
{
    [Fact]
    public void Begin_ReleasedTwice_KeepsOtherStartUnderWay()
    {
        var start = new PageServerStart();

        var first = start.Begin();
        using var second = start.Begin();

        first.Dispose();
        first.Dispose();

        // Were the double release counted, the second start would be declared finished while it
        // was still going — an answer of "nothing is happening" during the thing happening.
        start.UnderWay.ShouldBeTrue();
    }
}
