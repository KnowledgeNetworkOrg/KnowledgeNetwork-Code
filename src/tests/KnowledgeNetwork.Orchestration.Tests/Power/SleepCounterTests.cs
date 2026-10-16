using KnowledgeNetwork.Orchestration.Power;

namespace KnowledgeNetwork.Orchestration.Tests.Power;

public sealed class SleepCounterTests
{
    [Fact]
    public void Beat_OnTime_CountsNothing()
    {
        var counter = new SleepCounter();

        counter.Beat(0);

        var slept = counter.Beat((long)SleepCounter.BeatInterval.TotalMilliseconds);

        Assert.Equal(TimeSpan.Zero, slept);
        Assert.Equal(TimeSpan.Zero, counter.Slept);
    }

    [Fact]
    public void Beat_GapPastTheTolerance_CountsTheGapLessOneBeat()
    {
        var counter = new SleepCounter();

        var gap = SleepCounter.BeatInterval + SleepCounter.Tolerance + TimeSpan.FromMinutes(5);

        counter.Beat(0);

        var slept = counter.Beat((long)gap.TotalMilliseconds);

        Assert.Equal(gap - SleepCounter.BeatInterval, slept);
        Assert.Equal(gap - SleepCounter.BeatInterval, counter.Slept);
    }

    [Fact]
    public void Beat_TwoGaps_AddsThem()
    {
        var counter = new SleepCounter();

        var first = SleepCounter.BeatInterval + SleepCounter.Tolerance + TimeSpan.FromMinutes(5);
        var second = SleepCounter.BeatInterval + SleepCounter.Tolerance + TimeSpan.FromMinutes(6);

        counter.Beat(0);
        counter.Beat((long)first.TotalMilliseconds);
        counter.Beat((long)(first + second).TotalMilliseconds);

        var expected = (first - SleepCounter.BeatInterval) + (second - SleepCounter.BeatInterval);

        Assert.Equal(expected, counter.Slept);
    }
}
