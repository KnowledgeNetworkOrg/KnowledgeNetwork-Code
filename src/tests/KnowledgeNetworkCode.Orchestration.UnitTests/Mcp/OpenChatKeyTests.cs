using KnowledgeNetworkCode.Orchestration.Mcp;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Mcp;

public sealed class OpenChatKeyTests
{
    [Fact]
    public void Dispose_CalledTwice_DoesNothingTheSecondTime()
    {
        var keys = new ChatKeys();
        var key = keys.Open("one", "card", _ => { });

        key.Dispose();

        Should.NotThrow(() => key.Dispose());
        keys.Find(key.Secret).ShouldBeNull();
    }

    [Fact]
    public void Record_CallbackThrows_DoesNotThrow()
    {
        var keys = new ChatKeys();

        using var key = keys.Open(
            "one", "card", _ => throw new InvalidOperationException("The record failed."));

        Should.NotThrow(() => key.Record(new McpCallMade("echo", Refused: false)));
    }

    [Fact]
    public void Record_AfterDispose_CallsNothing()
    {
        var keys = new ChatKeys();
        var recorded = new List<McpCallMade>();
        var key = keys.Open("one", "card", recorded.Add);

        key.Dispose();
        key.Record(new McpCallMade("echo", Refused: false));

        recorded.ShouldBeEmpty();
    }

    [Fact]
    public void ToString_Always_NamesNoPartOfTheKey()
    {
        var keys = new ChatKeys();

        using var key = keys.Open("one", "card", _ => { });

        var text = key.ToString();

        text.ShouldNotContain(key.Secret);
        text.ShouldNotContain(key.Secret[4..]);
        text.ShouldNotContain(key.Secret[..16]);
    }
}
