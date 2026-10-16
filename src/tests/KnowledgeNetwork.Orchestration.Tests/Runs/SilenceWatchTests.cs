using KnowledgeNetwork.Orchestration.Power;
using KnowledgeNetwork.Orchestration.Runs;

namespace KnowledgeNetwork.Orchestration.Tests.Runs;

/// <summary>What the silence watch says as an agent falls quiet, speaks, or sleeps through it.</summary>
public sealed class SilenceWatchTests
{
    [Fact]
    public void Look_SilentForTheNoteLength_ReturnsNote()
    {
        var watch = new SilenceWatch(noteMinutes: 20, stopMinutes: 60, published: 0, At(0));

        Assert.Equal(SilenceVerdict.Note, watch.Look(0, At(20)));
    }

    [Fact]
    public void Look_NotedAndStillSilent_ReturnsQuiet()
    {
        var watch = new SilenceWatch(20, 60, 0, At(0));

        Assert.Equal(SilenceVerdict.Note, watch.Look(0, At(20)));
        Assert.Equal(SilenceVerdict.Quiet, watch.Look(0, At(25)));
    }

    [Fact]
    public void Look_SilentForTheStopLength_ReturnsStop()
    {
        var watch = new SilenceWatch(20, 60, 0, At(0));

        Assert.Equal(SilenceVerdict.Stop, watch.Look(0, At(60)));
        Assert.True(watch.Stopped);
    }

    [Fact]
    public void Look_WordAfterANote_ReturnsUnnoted()
    {
        var watch = new SilenceWatch(20, 60, 0, At(0));

        Assert.Equal(SilenceVerdict.Note, watch.Look(0, At(20)));
        Assert.Equal(SilenceVerdict.Unnoted, watch.Look(1, At(21)));
    }

    [Fact]
    public void Look_MachineSleptThroughTheSilence_DoesNotCountIt()
    {
        var watch = new SilenceWatch(20, 60, 0, new PowerReading(TimeSpan.Zero, TimeSpan.Zero));

        var now = new PowerReading(TimeSpan.FromHours(2), TimeSpan.FromHours(2));

        Assert.Equal(SilenceVerdict.Quiet, watch.Look(0, now));
        Assert.False(watch.Stopped);
    }

    [Fact]
    public void Look_NoteMinutesZero_NeverNotes()
    {
        var watch = new SilenceWatch(0, 60, 0, At(0));

        Assert.Equal(SilenceVerdict.Quiet, watch.Look(0, At(30)));
    }

    [Fact]
    public void Look_StopMinutesZero_NeverStops()
    {
        var watch = new SilenceWatch(20, 0, 0, At(0));

        Assert.Equal(SilenceVerdict.Note, watch.Look(0, At(30)));
        Assert.Equal(SilenceVerdict.Quiet, watch.Look(0, At(1000)));
        Assert.False(watch.Stopped);
    }

    private static PowerReading At(double minutes) =>
        new(TimeSpan.FromMinutes(minutes), TimeSpan.Zero);
}
