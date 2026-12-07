using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests;

/// <summary>
/// The two edges of the shared cut: a line exactly at the limit, and one character over it.
/// </summary>
public sealed class ShorteningTests
{
    [Fact]
    public void Shortened_AtLimit_Unchanged()
    {
        // 200 is the board's own limit, so a line that already fits must not gain an ellipsis.
        var line = new string('x', 200);

        line.Shortened().ShouldBe(line);
    }

    [Fact]
    public void Shortened_OverLimit_CutsWithEllipsis()
    {
        // One character over still has to come back as the first 200 plus one ellipsis, so a cut
        // reads as a cut and never as the agent's own closing words.
        var line = new string('x', 201);

        line.Shortened().ShouldBe(new string('x', 200) + "…");
    }
}
