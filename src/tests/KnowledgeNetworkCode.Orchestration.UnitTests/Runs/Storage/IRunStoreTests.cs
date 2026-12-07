using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Runs.StepMoves;
using KnowledgeNetworkCode.Orchestration.Runs.Storage;
using NSubstitute;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Runs.Storage;

/// <summary>A member of <see cref="DelegatingRunStore"/> that a stand-in does not change still reaches the store it wraps.</summary>
public sealed class IRunStoreTests
{
    private static readonly Run AnyRun = new()
    {
        Id = "a3f21b9c",
        Repository = "someone/some-repo",
        CardTitle = "The agent steps",
        StartedAt = DateTimeOffset.UtcNow,
        Steps = [],
    };

    [Fact]
    public void Add_NotOverridden_PassesToInner()
    {
        var inner = Substitute.For<IRunStore>();
        inner.Add(AnyRun, false).Returns(AnyRun);

        var store = new PassThrough(inner);

        store.Add(AnyRun, start: false).ShouldBeSameAs(AnyRun);
        inner.Received(1).Add(AnyRun, false);
    }

    [Fact]
    public void Find_NotOverridden_PassesToInner()
    {
        var inner = Substitute.For<IRunStore>();
        inner.Find("a3f21b9c").Returns(AnyRun);

        var store = new PassThrough(inner);

        store.Find("a3f21b9c").ShouldBeSameAs(AnyRun);
        inner.Received(1).Find("a3f21b9c");
    }

    [Fact]
    public void All_NotOverridden_PassesToInner()
    {
        var all = Substitute.For<IReadOnlyList<Run>>();
        var inner = Substitute.For<IRunStore>();
        inner.All().Returns(all);

        var store = new PassThrough(inner);

        store.All().ShouldBeSameAs(all);
        inner.Received(1).All();
    }

    [Fact]
    public void Directories_NotOverridden_PassesToInner()
    {
        var directories = Substitute.For<IReadOnlyList<string>>();
        var inner = Substitute.For<IRunStore>();
        inner.Directories().Returns(directories);

        var store = new PassThrough(inner);

        store.Directories().ShouldBeSameAs(directories);
        inner.Received(1).Directories();
    }

    [Fact]
    public void Update_NotOverridden_PassesToInner()
    {
        Func<Run, Run> change = run => run;
        var inner = Substitute.For<IRunStore>();
        inner.Update("a3f21b9c", change).Returns(AnyRun);

        var store = new PassThrough(inner);

        store.Update("a3f21b9c", change).ShouldBeSameAs(AnyRun);
        inner.Received(1).Update("a3f21b9c", change);
    }

    [Fact]
    public void Move_NotOverridden_PassesToInner()
    {
        Func<Run, Run> otherChanges = run => run;
        var moved = new MoveResult.Moved(AnyRun);
        var inner = Substitute.For<IRunStore>();
        inner.Move("a3f21b9c", 2, StepEvent.Finish, "Made the change.", "9f3b0cb", otherChanges).Returns(moved);

        var store = new PassThrough(inner);

        store.Move("a3f21b9c", 2, StepEvent.Finish, "Made the change.", "9f3b0cb", otherChanges).ShouldBeSameAs(moved);
        inner.Received(1).Move("a3f21b9c", 2, StepEvent.Finish, "Made the change.", "9f3b0cb", otherChanges);
    }

    [Fact]
    public void MoveAll_NotOverridden_PassesToInner()
    {
        Func<Run, Run> otherChanges = run => run;
        IReadOnlyList<StepMoveWrite> moves =
        [
            new StepMoveWrite { Position = 0, Event = StepEvent.Start, StartCommit = "9f3b0cb" },
        ];
        IReadOnlyList<StepCost> costs =
        [
            new StepCost
            {
                RunId = "a3f21b9c",
                PositionWhenWritten = 0,
                StepId = 1,
                Attempt = 1,
                Kind = RunStepKind.Review,
                Name = "Review",
                Origin = RunStepOrigin.ReviewLoop,
                Round = 1,
                Agent = "claude",
                Program = "claude-code 2.1.269",
                Model = null,
                Effort = null,
                Outcome = AgentOutcome.Succeeded,
                FinishedAt = DateTimeOffset.UtcNow,
                Duration = TimeSpan.FromSeconds(1),
                Turns = 1,
                SizeInDollars = null,
                Usage = null,
            },
        ];
        var moved = new MoveResult.Moved(AnyRun);
        var inner = Substitute.For<IRunStore>();
        inner.MoveAll("a3f21b9c", moves, otherChanges, costs).Returns(moved);

        var store = new PassThrough(inner);

        store.MoveAll("a3f21b9c", moves, otherChanges, costs).ShouldBeSameAs(moved);
        inner.Received(1).MoveAll("a3f21b9c", moves, otherChanges, costs);
    }

    [Fact]
    public void Moves_NotOverridden_PassesToInner()
    {
        var moves = Substitute.For<IReadOnlyList<StepMove>>();
        var inner = Substitute.For<IRunStore>();
        inner.Moves("a3f21b9c").Returns(moves);

        var store = new PassThrough(inner);

        store.Moves("a3f21b9c").ShouldBeSameAs(moves);
        inner.Received(1).Moves("a3f21b9c");
    }

    [Fact]
    public void Remove_NotOverridden_PassesToInner()
    {
        var inner = Substitute.For<IRunStore>();
        inner.Remove("a3f21b9c").Returns(true);

        var store = new PassThrough(inner);

        store.Remove("a3f21b9c").ShouldBeTrue();
        inner.Received(1).Remove("a3f21b9c");
    }

    private sealed class PassThrough(IRunStore inner) : DelegatingRunStore(inner);
}
