using KnowledgeNetworkCode.Orchestration.Agents;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Agents;

public sealed class ChatTurnTests
{
    [Fact]
    public void ToString_Always_LeavesTheSecretOut()
    {
        // A record prints every property by default, and one of them is the secret. Anything that
        // prints the turn — a log line, an exception, a failed test — must not carry it.
        var turn = new ChatTurn
        {
            Folder = ".",
            Message = "hello",
            Model = "sonnet",
            McpAddress = "http://127.0.0.1:5000/mcp",
            Secret = "knc_0123456789abcdef",
            Timeout = ChatEngine.TimeLimit,
        };

        turn.ToString().ShouldBe("ChatTurn");
        $"{turn}".ShouldNotContain("knc_0123456789abcdef", Case.Sensitive);
    }
}
