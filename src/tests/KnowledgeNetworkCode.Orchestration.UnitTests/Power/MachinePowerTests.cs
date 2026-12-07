using KnowledgeNetworkCode.Orchestration.Power;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Power;

public sealed class MachinePowerTests
{
    [Fact]
    public void Read_JustBuilt_HasSleptNothing()
    {
        using var power = new MachinePower(NullLogger<MachinePower>.Instance);

        power.Read().Slept.ShouldBe(TimeSpan.Zero);
    }
}
