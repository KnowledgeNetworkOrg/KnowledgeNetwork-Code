using KnowledgeNetworkCode.Orchestration.Chats.ChatModel;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Chats.ChatModel;

public sealed class ChatPlaceTests
{
    [Fact]
    public void Constructor_KeyInAnyCaseWithSpaces_KeepsItTrimmedInLowerCase()
    {
        var place = new ChatPlace("card", " Acme/One/12 ", false);

        place.Key.ShouldBe("acme/one/12");
        new ChatPlace("card", "acme/one/12", false).ShouldBe(place);
        place.Parts.ShouldBe(["acme", "one", "12"]);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("Card")]
    [InlineData("a b")]
    [InlineData("a_b")]
    [InlineData("abcdefghijklmnopq")]
    public void Constructor_KindNotLowerCaseWords_Throws(string kind)
    {
        Should.Throw<ArgumentException>(() => new ChatPlace(kind, "acme/one", false));
    }

    public static TheoryData<string> BadKeys { get; } = new()
    {
        "",
        "  ",
        "a//b",
        "/a",
        "a/",
        ".",
        "a/..",
        "a b/c",
        "a\\b",
        "a:b",
        "a*b",
        new string('a', 101),
        new string('a', 80) + "/" + new string('b', 80),
        "a/a/a/a/a/a/a",
    };

    [Theory]
    [MemberData(nameof(BadKeys))]
    public void Constructor_KeyNotMadeOfSafeParts_Throws(string key)
    {
        Should.Throw<ArgumentException>(() => new ChatPlace("card", key, false));
    }
}
