using KnowledgeNetworkCode.Orchestration.Power;
using KnowledgeNetworkCode.Orchestration.Runs.Coordination;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Runs.Coordination;

/// <summary>What the silence watch says as an agent falls quiet, speaks, or sleeps through it.</summary>
public sealed class SilenceWatchTests
{
    [Fact]
    public void Look_SilentForTheNoteLength_ReturnsNote()
    {
        var watch = new SilenceWatch(noteMinutes: 20, stopMinutes: 60, published: 0, At(0));

        watch.Look(0, At(20)).ShouldBe(SilenceVerdict.Note);
    }

    [Fact]
    public void Look_NotedAndStillSilent_ReturnsQuiet()
    {
        var watch = new SilenceWatch(20, 60, 0, At(0));

        watch.Look(0, At(20)).ShouldBe(SilenceVerdict.Note);
        watch.Look(0, At(25)).ShouldBe(SilenceVerdict.Quiet);
    }

    [Fact]
    public void Look_SilentForTheStopLength_ReturnsStop()
    {
        var watch = new SilenceWatch(20, 60, 0, At(0));

        watch.Look(0, At(60)).ShouldBe(SilenceVerdict.Stop);
        watch.Stopped.ShouldBeTrue();
    }

    [Fact]
    public void Look_WordAfterANote_ReturnsUnnoted()
    {
        var watch = new SilenceWatch(20, 60, 0, At(0));

        watch.Look(0, At(20)).ShouldBe(SilenceVerdict.Note);
        watch.Look(1, At(21)).ShouldBe(SilenceVerdict.Unnoted);
    }

    [Fact]
    public void Look_MachineSleptThroughTheSilence_DoesNotCountIt()
    {
        var watch = new SilenceWatch(20, 60, 0, new PowerReading(TimeSpan.Zero, TimeSpan.Zero));

        var now = new PowerReading(TimeSpan.FromHours(2), TimeSpan.FromHours(2));

        watch.Look(0, now).ShouldBe(SilenceVerdict.Quiet);
        watch.Stopped.ShouldBeFalse();
    }

    [Fact]
    public void Look_NoteMinutesZero_NeverNotes()
    {
        var watch = new SilenceWatch(0, 60, 0, At(0));

        watch.Look(0, At(30)).ShouldBe(SilenceVerdict.Quiet);
    }

    [Fact]
    public void Look_StopMinutesZero_NeverStops()
    {
        var watch = new SilenceWatch(20, 0, 0, At(0));

        watch.Look(0, At(30)).ShouldBe(SilenceVerdict.Note);
        watch.Look(0, At(1000)).ShouldBe(SilenceVerdict.Quiet);
        watch.Stopped.ShouldBeFalse();
    }

    private static PowerReading At(double minutes) =>
        new(TimeSpan.FromMinutes(minutes), TimeSpan.Zero);
}
