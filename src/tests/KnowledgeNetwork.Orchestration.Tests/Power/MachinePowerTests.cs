using KnowledgeNetwork.Orchestration.Power;
using Microsoft.Extensions.Logging.Abstractions;

namespace KnowledgeNetwork.Orchestration.Tests.Power;

public sealed class MachinePowerTests
{
    [Fact]
    public void Read_JustBuilt_HasSleptNothing()
    {
        using var power = new MachinePower(NullLogger<MachinePower>.Instance);

        Assert.Equal(TimeSpan.Zero, power.Read().Slept);
    }
}
