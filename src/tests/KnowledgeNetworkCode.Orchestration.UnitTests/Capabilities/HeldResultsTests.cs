using KnowledgeNetworkCode.Capabilities;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Capabilities;

public sealed class HeldResultsTests
{
    [Fact]
    public void Hold_Always_GivesAHandleOfHeldDashAndTwelveHexCharacters()
    {
        var held = new HeldResults();

        var handle = held.Hold("caller-1", "the answer");

        handle.ShouldMatch("^held-[0-9a-f]{12}$");
    }

    [Fact]
    public void Hold_TwoResults_GivesEachItsOwnHandle()
    {
        var held = new HeldResults();

        var first = held.Hold("caller-1", "one");
        var second = held.Hold("caller-1", "two");

        first.ShouldNotBe(second);
    }

    [Fact]
    public void Hold_MoreThanTheKeptCount_DropsTheOldestOfThatCallerOnly()
    {
        var held = new HeldResults();
        var handles = Enumerable.Range(0, HeldResults.KeptPerCaller + 1)
            .Select(index => held.Hold("caller-1", $"answer {index}"))
            .ToList();
        var other = held.Hold("caller-2", "another caller's answer");

        held.Find("caller-1", handles[0]).ShouldBeNull();
        held.Find("caller-1", handles[1]).ShouldBe("answer 1");
        held.Find("caller-2", other).ShouldBe("another caller's answer");
    }

    [Fact]
    public void Find_HandleOfTheCaller_GivesTheHeldText()
    {
        var held = new HeldResults();

        var handle = held.Hold("caller-1", "the answer");

        held.Find("caller-1", handle).ShouldBe("the answer");
    }

    [Fact]
    public void Find_HandleOfAnotherCaller_GivesNothing()
    {
        var held = new HeldResults();
        var handle = held.Hold("caller-1", "the answer");

        held.Find("caller-2", handle).ShouldBeNull();
    }

    [Fact]
    public void Find_HandleNeverGiven_GivesNothing()
    {
        var held = new HeldResults();

        held.Find("caller-1", "held-000000000000").ShouldBeNull();
    }

    [Fact]
    public void ForgetCaller_CallerWithResults_DropsAllOfThemAndOnlyThem()
    {
        var held = new HeldResults();
        var first = held.Hold("caller-1", "one");
        var second = held.Hold("caller-1", "two");
        var other = held.Hold("caller-2", "another caller's answer");

        held.ForgetCaller("caller-1");

        held.Find("caller-1", first).ShouldBeNull();
        held.Find("caller-1", second).ShouldBeNull();
        held.Find("caller-2", other).ShouldBe("another caller's answer");
    }
}
