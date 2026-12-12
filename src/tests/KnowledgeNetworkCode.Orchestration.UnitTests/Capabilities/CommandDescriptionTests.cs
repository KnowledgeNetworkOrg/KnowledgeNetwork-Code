using KnowledgeNetworkCode.Capabilities;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Capabilities;

public sealed class CommandDescriptionTests
{
    [Theory]
    [InlineData(CallerKind.AiApplication, null)]
    [InlineData(CallerKind.Chat, "card")]
    [InlineData(CallerKind.Chat, "board")]
    public void IsOfferedTo_NoPlaceNamed_IsTrueForEveryKindOfCaller(CallerKind kind, string? place)
    {
        var description = new CommandDescription(
            "a_command", "Does something.", CommandGroup.Read, []);
        var caller = new Caller("caller-1", "The caller", kind, place);

        description.IsOfferedTo(caller).ShouldBeTrue();
    }

    [Theory]
    [InlineData(CallerKind.AiApplication, null, false)]
    [InlineData(CallerKind.AiApplication, "board", false)]
    [InlineData(CallerKind.Chat, "card", false)]
    [InlineData(CallerKind.Chat, null, false)]
    [InlineData(CallerKind.Chat, "Board", false)]
    [InlineData(CallerKind.Chat, "board", true)]
    public void IsOfferedTo_BoardNamed_IsTrueOnlyForAChatAtABoard(
        CallerKind kind, string? place, bool offered)
    {
        var description = new CommandDescription(
            "a_command", "Does something.", CommandGroup.Read, [], "board");
        var caller = new Caller("caller-1", "The caller", kind, place);

        description.IsOfferedTo(caller).ShouldBe(offered);
    }
}
