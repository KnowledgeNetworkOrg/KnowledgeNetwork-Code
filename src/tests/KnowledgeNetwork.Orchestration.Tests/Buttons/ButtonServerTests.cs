using System.Text.Json;
using System.Text.Json.Nodes;
using KnowledgeNetwork.Orchestration.Buttons;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.Tests.Buttons;

public sealed class ButtonServerTests
{
    private static ButtonServer Server() =>
        new(NullLogger<ButtonServer>.Instance) { EngineAddress = "http://127.0.0.1:9" };

    private static string TokenOf(StepButtons buttons) => buttons.Address.Split('/')[^2];

    private static string Message(string method, int id = 1, string? @params = null) =>
        @params is null
            ? $"{{\"jsonrpc\":\"2.0\",\"id\":{id},\"method\":\"{method}\"}}"
            : $"{{\"jsonrpc\":\"2.0\",\"id\":{id},\"method\":\"{method}\",\"params\":{@params}}}";

    private static string Press(string verdict, int id = 1) =>
        Message("tools/call", id, JsonSerializer.Serialize(
            new { name = VerdictButton.Name, arguments = new { verdict } }));

    private static string PressTool(string name, int id = 1) =>
        Message("tools/call", id, JsonSerializer.Serialize(
            new { name, arguments = new { } }));

    [Fact]
    public void EngineAddressFrom_LocalhostAddress_KeepsIt() =>
        ButtonServer.EngineAddressFrom(["http://localhost:5000"]).ShouldBe("http://localhost:5000");

    [Theory]
    [InlineData("http://+:5000")]
    [InlineData("http://*:5000")]
    [InlineData("http://0.0.0.0:5000/")]
    [InlineData("http://[::]:5000")]
    public void EngineAddressFrom_WildcardHost_UsesLoopback(string reported) =>
        ButtonServer.EngineAddressFrom([reported]).ShouldBe("http://127.0.0.1:5000");

    [Fact]
    public void EngineAddressFrom_HttpsFirst_TakesTheFirstHttp() =>
        ButtonServer.EngineAddressFrom(["https://example.test:5000", "http://localhost:5001"])
            .ShouldBe("http://localhost:5001");

    [Fact]
    public void EngineAddressFrom_NoHttpAddress_ReturnsNull() =>
        ButtonServer.EngineAddressFrom(["https://example.test:5000"]).ShouldBeNull();

    [Fact]
    public void Open_NoEngineAddress_Throws()
    {
        var server = new ButtonServer(NullLogger<ButtonServer>.Instance);

        Should.Throw<InvalidOperationException>(() => server.Open("run", 1));
    }

    [Fact]
    public void Open_Always_MakesADifferentAddressForEachStep()
    {
        var server = Server();

        server.Open("run", 1).Address.ShouldNotBe(server.Open("run", 2).Address);
    }

    [Fact]
    public void Answer_Initialize_EchoesTheClientsProtocolVersion()
    {
        var server = Server();
        var buttons = server.Open("run", 1);

        var reply = server.Answer(
            TokenOf(buttons), Message("initialize", @params: """{"protocolVersion":"2024-11-05"}"""));

        reply.Status.ShouldBe(200);

        var result = JsonNode.Parse(reply.Body!)!["result"]!;

        result["protocolVersion"]!.GetValue<string>().ShouldBe("2024-11-05");
        result["serverInfo"]!["name"]!.GetValue<string>().ShouldBe("knowledge-network-code");
    }

    [Fact]
    public void Answer_InitializeParamsNotAnObject_UsesTheDefaultProtocolVersion()
    {
        var server = Server();
        var buttons = server.Open("run", 1);

        var reply = server.Answer(
            TokenOf(buttons),
            """{"jsonrpc":"2.0","id":1,"method":"initialize","params":"not an object"}""");

        JsonNode.Parse(reply.Body!)!["result"]!["protocolVersion"]!.GetValue<string>()
            .ShouldBe("2025-06-18");
    }

    [Fact]
    public void Answer_MethodNotText_ReturnsMethodNotFound()
    {
        var server = Server();
        var buttons = server.Open("run", 1);

        var reply = server.Answer(
            TokenOf(buttons), """{"jsonrpc":"2.0","id":1,"method":1}""");

        reply.Status.ShouldBe(200);
        JsonNode.Parse(reply.Body!)!["error"]!["code"]!.GetValue<int>().ShouldBe(-32601);
    }

    [Fact]
    public void Answer_ToolsList_OffersTheVerdictButtonWithItsThreeValues()
    {
        var server = Server();
        var buttons = server.Open("run", 1);

        var reply = server.Answer(TokenOf(buttons), Message("tools/list"));
        var tool = JsonNode.Parse(reply.Body!)!["result"]!["tools"]![0]!;

        tool["name"]!.GetValue<string>().ShouldBe(VerdictButton.Name);

        var values = tool["inputSchema"]!["properties"]!["verdict"]!["enum"]!.AsArray()
            .Select(node => node!.GetValue<string>())
            .ToList();

        values.ShouldBe(["PASS", "MINOR", "REVISE"]);
    }

    [Fact]
    public void Answer_ValidPress_RecordsTheVerdict()
    {
        var server = Server();
        var buttons = server.Open("run", 1);

        var reply = server.Answer(TokenOf(buttons), Press("REVISE"));

        reply.Status.ShouldBe(200);
        Text(reply).ShouldContain("Recorded: REVISE");
        buttons.Verdict.ShouldBe(ReviewVerdict.Revise);
        buttons.Presses.ShouldBe(1);
    }

    [Fact]
    public void Answer_InvalidValue_RefusesAndSaysWhatIsAllowed()
    {
        var server = Server();
        var buttons = server.Open("run", 1);

        var reply = server.Answer(TokenOf(buttons), Press("APPROVE"));
        var result = JsonNode.Parse(reply.Body!)!["result"]!;

        result["isError"]!.GetValue<bool>().ShouldBeTrue();
        result["content"]![0]!["text"]!.GetValue<string>().ShouldContain("PASS, MINOR, REVISE");
        buttons.Verdict.ShouldBeNull();
    }

    [Theory]
    [InlineData("{\"verdict\":1}")]
    [InlineData("{\"verdict\":true}")]
    [InlineData("{\"verdict\":{}}")]
    [InlineData("\"PASS\"")]
    public void Answer_ArgumentsNotText_RefusesAndSaysWhatIsAllowed(string arguments)
    {
        var server = Server();
        var buttons = server.Open("run", 1);

        var reply = server.Answer(
            TokenOf(buttons),
            Message("tools/call", @params: $"{{\"name\":\"{VerdictButton.Name}\",\"arguments\":{arguments}}}"));

        var result = JsonNode.Parse(reply.Body!)!["result"]!;

        result["isError"]!.GetValue<bool>().ShouldBeTrue();
        result["content"]![0]!["text"]!.GetValue<string>().ShouldContain("PASS, MINOR, REVISE");
        buttons.Verdict.ShouldBeNull();
        buttons.Presses.ShouldBe(1);
    }

    [Fact]
    public void Answer_UnknownTool_Refuses()
    {
        var server = Server();
        var buttons = server.Open("run", 1);

        var reply = server.Answer(TokenOf(buttons), PressTool("other"));

        Text(reply).ShouldContain("No such button: other.");
        JsonNode.Parse(reply.Body!)!["result"]!["isError"]!.GetValue<bool>().ShouldBeTrue();
    }

    [Fact]
    public void Answer_TwoPresses_KeepsTheLast()
    {
        var server = Server();
        var buttons = server.Open("run", 1);

        server.Answer(TokenOf(buttons), Press("REVISE"));
        server.Answer(TokenOf(buttons), Press("MINOR", id: 2));

        buttons.Verdict.ShouldBe(ReviewVerdict.Minor);
        buttons.Presses.ShouldBe(2);
    }

    [Fact]
    public void Answer_Notification_Returns202WithNoBody()
    {
        var server = Server();
        var buttons = server.Open("run", 1);

        var reply = server.Answer(TokenOf(buttons), """{"jsonrpc":"2.0","method":"ping"}""");

        reply.Status.ShouldBe(202);
        reply.Body.ShouldBeNull();
    }

    [Fact]
    public void Answer_BatchOfTwo_AnswersBoth()
    {
        var server = Server();
        var buttons = server.Open("run", 1);

        var reply = server.Answer(
            TokenOf(buttons),
            $"[{Message("initialize", id: 1)}, {Message("ping", id: 2)}]");

        reply.Status.ShouldBe(200);
        JsonNode.Parse(reply.Body!).AsArray().Count.ShouldBe(2);
    }

    [Fact]
    public void Answer_UnknownMethod_ReturnsMethodNotFound()
    {
        var server = Server();
        var buttons = server.Open("run", 1);

        var reply = server.Answer(TokenOf(buttons), Message("something-else"));
        var error = JsonNode.Parse(reply.Body!)!["error"]!;

        error["code"]!.GetValue<int>().ShouldBe(-32601);
        error["message"]!.GetValue<string>().ShouldBe("Method not found: something-else");
    }

    [Fact]
    public void Answer_UnknownToken_Returns404() =>
        Server().Answer("nosuchtoken", "{}").Status.ShouldBe(404);

    [Fact]
    public void Answer_AfterTheStepsButtonsClosed_Returns404()
    {
        var server = Server();
        var buttons = server.Open("run", 1);
        var token = TokenOf(buttons);

        buttons.Dispose();

        server.Answer(token, Press("PASS")).Status.ShouldBe(404);
    }

    private static string Text(ButtonReply reply) =>
        JsonNode.Parse(reply.Body!)!["result"]!["content"]![0]!["text"]!.GetValue<string>();
}
