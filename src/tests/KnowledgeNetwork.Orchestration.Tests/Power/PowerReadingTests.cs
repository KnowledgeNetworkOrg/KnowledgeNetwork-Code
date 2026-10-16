using KnowledgeNetwork.Orchestration.Power;

namespace KnowledgeNetwork.Orchestration.Tests.Power;

public sealed class PowerReadingTests
{
    [Fact]
    public void SleptSince_Always_IsTheSleepBetween()
    {
        var earlier = new PowerReading(TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(1));
        var later = new PowerReading(TimeSpan.FromMinutes(20), TimeSpan.FromMinutes(7));

        Assert.Equal(TimeSpan.FromMinutes(6), later.SleptSince(earlier));
    }

    [Fact]
    public void AwakeSince_SleepBetween_LeavesItOut()
    {
        // A sleep must not count as time a step was awake, or a silent step would look silent for
        // the hours the machine was off (#94).
        var earlier = new PowerReading(TimeSpan.Zero, TimeSpan.Zero);
        var later = new PowerReading(TimeSpan.FromMinutes(30), TimeSpan.FromMinutes(20));

        Assert.Equal(TimeSpan.FromMinutes(10), later.AwakeSince(earlier));
    }
}
