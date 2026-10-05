using KnowledgeNetwork.Orchestration.Runs;

namespace KnowledgeNetwork.Orchestration.Tests;

/// <summary>
/// The Land loop's count, read off the Resolve steps' rounds and its last pause rather than by
/// counting step pairs backwards (<c>ADR-008</c> §3, #167).
/// </summary>
public sealed class LandLoopTests
{
    [Fact]
    public void ResolvesSinceLastPause_NoResolves_ReturnsZero() =>
        Assert.Equal(0, LandLoop.ResolvesSinceLastPause(Run()));

    [Fact]
    public void ResolvesSinceLastPause_TwoResolves_ReturnsTwo() =>
        Assert.Equal(2, LandLoop.ResolvesSinceLastPause(Run(Resolve(1), Resolve(2))));

    [Fact]
    public void ResolvesSinceLastPause_AfterAPause_CountsFromThePause() =>
        Assert.Equal(1, LandLoop.ResolvesSinceLastPause(Run(Resolve(1), Resolve(2), Pause(2), Resolve(3))));

    [Fact]
    public void ResolvesSinceLastPause_CheckLoopStepsBetween_StillCounts()
    {
        // The Check the loop inserts between a Resolve and Land is not the Land loop's own step,
        // and must not stop the walk the way Run.RoundsSinceLastPause's would.
        Assert.Equal(2, LandLoop.ResolvesSinceLastPause(
            Run(Resolve(1), Check(RunStepOrigin.CheckLoop, 1), Resolve(2))));
    }

    [Fact]
    public void LastPauseAccepted_AcceptedPause_ReturnsTrue() =>
        Assert.True(LandLoop.LastPauseAccepted(Run(Accepted(2))));

    [Fact]
    public void LastPauseAccepted_ResolveAfterThePause_ReturnsFalse() =>
        Assert.False(LandLoop.LastPauseAccepted(Run(Accepted(2), Resolve(3))));

    private static RunStep Resolve(int round) => new()
    {
        Name = "Resolve",
        Kind = RunStepKind.Edit,
        Performer = RunPerformer.Agent,
        Origin = RunStepOrigin.LandLoop,
        Round = round,
    };

    private static RunStep Check(RunStepOrigin origin, int round) => new()
    {
        Name = "Check",
        Kind = RunStepKind.Check,
        Performer = RunPerformer.Agent,
        Origin = origin,
        Round = round,
    };

    private static RunStep Accepted(int round) => Pause(round) with { AcceptedOpenFindings = true };

    private static RunStep Pause(int round) => new()
    {
        Name = "Decide",
        Kind = RunStepKind.Approve,
        Performer = RunPerformer.Person,
        Origin = RunStepOrigin.LandLoop,
        Round = round,
    };

    private static Run Run(params RunStep[] steps) => new()
    {
        Id = "aaaaaaaa",
        Repository = "someone/some-repo",
        CardTitle = "Land catches a merge conflict",
        StartedAt = DateTimeOffset.UtcNow,
        Steps = steps,
    };
}
