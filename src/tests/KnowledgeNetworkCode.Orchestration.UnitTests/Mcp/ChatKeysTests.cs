using KnowledgeNetworkCode.Capabilities;
using KnowledgeNetworkCode.Orchestration.Mcp;
using KnowledgeNetworkCode.Orchestration.Startup;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Mcp;

public sealed class ChatKeysTests
{
    [Fact]
    public void Open_Always_ReturnsAKeyShapedLikeAnApplicationSecret()
    {
        var keys = new ChatKeys();

        using var key = keys.Open("one", "card", _ => { });

        key.Secret.Length.ShouldBe(68);
        key.Secret.ShouldStartWith("knc_");
        key.Secret[4..].ShouldAllBe(letter => char.IsAsciiHexDigitLower(letter));
    }

    [Fact]
    public void Open_TwoChats_ReturnsDifferentKeys()
    {
        var keys = new ChatKeys();

        using var one = keys.Open("one", "card", _ => { });
        using var two = keys.Open("two", "card", _ => { });

        one.Secret.ShouldNotBe(two.Secret);
    }

    [Fact]
    public void Open_ChatAlreadyHasAKey_Throws()
    {
        var keys = new ChatKeys();

        using var key = keys.Open("one", "card", _ => { });

        Should.Throw<InvalidOperationException>(
            () => keys.Open("one", "board", _ => { }));
    }

    [Fact]
    public void Open_AfterTheFirstKeyWasDropped_GivesTheSameCallerAgain()
    {
        var keys = new ChatKeys();
        var first = keys.Open("one", "card", _ => { });
        var firstSecret = first.Secret;

        first.Dispose();

        using var second = keys.Open("one", "board", _ => { });

        second.Secret.ShouldNotBe(firstSecret);
        second.Caller.Id.ShouldBe("chat-one");
    }

    [Fact]
    public void Find_OpenKey_ReturnsTheCallerNamedForTheChat()
    {
        var keys = new ChatKeys();

        using var key = keys.Open("one", "board", _ => { });

        var found = keys.Find(key.Secret);

        found.ShouldNotBeNull();
        found.Caller.Id.ShouldBe("chat-one");
        found.Caller.Name.ShouldBe("Chat one");
        found.Caller.Kind.ShouldBe(CallerKind.Chat);
        found.Caller.ChatPlaceKind.ShouldBe("board");
    }

    [Fact]
    public void Find_NothingOpen_ReturnsNull()
    {
        using var folder = new TempFolder();
        var keys = new ChatKeys();
        var application = new McpCallers(
            DataFolder.Resolve(folder.Path), TimeProvider.System, NullLogger<McpCallers>.Instance);

        keys.Find(null).ShouldBeNull();
        keys.Find("").ShouldBeNull();
        keys.Find("   ").ShouldBeNull();
        keys.Find($"knc_{new string('a', 64)}").ShouldBeNull();
        keys.Find(application.Make("Claude Code").Secret).ShouldBeNull();
    }

    [Fact]
    public void Find_AfterDispose_ReturnsNull()
    {
        var keys = new ChatKeys();
        var key = keys.Open("one", "card", _ => { });

        key.Dispose();

        keys.Find(key.Secret).ShouldBeNull();
    }
}
