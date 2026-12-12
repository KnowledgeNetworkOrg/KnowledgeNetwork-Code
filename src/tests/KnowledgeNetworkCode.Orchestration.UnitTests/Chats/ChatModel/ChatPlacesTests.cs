using KnowledgeNetworkCode.Orchestration.Chats.ChatModel;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Chats.ChatModel;

public sealed class ChatPlacesTests
{
    [Fact]
    public void Card_RepositoryAndNumber_IsACardPlaceThatKeepsNoSessions()
    {
        var place = ChatPlaces.Card("acme/one", 12);

        place.Kind.ShouldBe("card");
        place.Key.ShouldBe("acme/one/12");
        place.KeepsSessions.ShouldBeFalse();
    }

    [Fact]
    public void Card_SameCardWrittenTwoWays_IsOnePlaceAndAnotherNumberIsAnother()
    {
        var place = ChatPlaces.Card("Acme/One", 12);

        ChatPlaces.Card("acme/one", 12).ShouldBe(place);
        ChatPlaces.Card("acme/one", 13).ShouldNotBe(place);
    }

    [Theory]
    [InlineData("acme", 1)]
    [InlineData("acme/one/two", 1)]
    [InlineData("acme/ one", 1)]
    [InlineData("", 1)]
    [InlineData("acme/one", 0)]
    [InlineData("acme/one", -3)]
    public void Card_NotARepositoryOrNotACardNumber_Throws(string repository, int number)
    {
        Should.Throw<ArgumentException>(() => ChatPlaces.Card(repository, number));
    }

    [Fact]
    public void Board_OwnerAndProjectNumber_IsABoardPlaceThatKeepsSessions()
    {
        var place = ChatPlaces.Board("acme", 5);

        place.Kind.ShouldBe("board");
        place.Key.ShouldBe("acme/5");
        place.KeepsSessions.ShouldBeTrue();
        ChatPlaces.Board(" Acme ", 5).ShouldBe(place);
    }

    [Theory]
    [InlineData("", 5)]
    [InlineData("a b", 5)]
    [InlineData("a/b", 5)]
    [InlineData("acme", 0)]
    [InlineData("acme", -1)]
    public void Board_NotAnOwnerOrNotAProjectNumber_Throws(string owner, int projectNumber)
    {
        Should.Throw<ArgumentException>(() => ChatPlaces.Board(owner, projectNumber));
    }
}
