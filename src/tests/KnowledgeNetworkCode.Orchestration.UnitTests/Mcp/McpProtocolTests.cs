using System.Text.Json.Nodes;
using KnowledgeNetworkCode.Orchestration.Mcp;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Mcp;

public sealed class McpProtocolTests
{
    private const string Version2026 = "2026-07-28";

    private static readonly IReadOnlyList<McpTool> Offered =
    [
        new("first", "The first button.", """{"type":"object"}"""),
        new("second", "The second button.", """{"type":"object"}"""),
    ];

    [Theory]
    [InlineData("2025-11-25")]
    [InlineData("2025-06-18")]
    [InlineData("2025-03-26")]
    public void Answer_InitializeNamingAVersionItSpeaks_AnswersWithThatVersion(string version)
    {
        var reply = Answer(new McpRequest(
            Message("initialize", @params: $"{{\"protocolVersion\":\"{version}\"}}")));

        reply.Status.ShouldBe(200);
        Result(reply)["protocolVersion"]!.GetValue<string>().ShouldBe(version);
    }

    [Theory]
    [InlineData("""{"protocolVersion":"2024-11-05"}""")]
    [InlineData("""{"protocolVersion":"1900-01-01"}""")]
    [InlineData("\"not an object\"")]
    public void Answer_InitializeNamingAnotherVersion_AnswersWithTheNewestEarlierVersion(string @params)
    {
        var reply = Answer(new McpRequest(Message("initialize", @params: @params)));

        Result(reply)["protocolVersion"]!.GetValue<string>().ShouldBe("2025-11-25");
    }

    [Fact]
    public void Answer_InitializeWithTheMcpMethodHeader_AnswersByTheEarlierRules()
    {
        // A caller that opens with initialize is always served by the earlier rules, whatever
        // headers it also sent.
        var reply = Answer(new McpRequest(
            Message("initialize", @params: """{"protocolVersion":"2025-11-25"}"""),
            "2025-11-25",
            "initialize",
            null));

        reply.Status.ShouldBe(200);

        var result = Result(reply);

        result["protocolVersion"]!.GetValue<string>().ShouldBe("2025-11-25");
        result["serverInfo"]!["name"]!.GetValue<string>().ShouldBe("test-server");
        result["resultType"].ShouldBeNull();
    }

    [Fact]
    public void Answer_PingByTheEarlierRules_AnswersEmpty()
    {
        var reply = Answer(new McpRequest(Message("ping")));

        reply.Status.ShouldBe(200);
        Result(reply).ToJsonString().ShouldBe("{}");
    }

    [Fact]
    public void Answer_ToolsListByTheEarlierRules_ListsWhatIsOffered()
    {
        var reply = Answer(new McpRequest(Message("tools/list")));

        var result = Result(reply);

        ToolNames(result).ShouldBe(["first", "second"]);
        result["resultType"].ShouldBeNull();
    }

    [Fact]
    public void Answer_ToolsCallByTheEarlierRules_CallsWithTheNameAndArguments()
    {
        var call = new Recording();

        var reply = Answer(
            new McpRequest(Message("tools/call", @params: """{"name":"first","arguments":{"a":1}}""")),
            call.Call);

        Result(reply)["content"]![0]!["text"]!.GetValue<string>().ShouldBe("Called first.");

        var (name, arguments) = call.Handed.ShouldHaveSingleItem();

        name.ShouldBe("first");
        arguments!["a"]!.GetValue<int>().ShouldBe(1);
    }

    [Fact]
    public void Answer_RefusedCall_MarksTheResultAsAnError()
    {
        var reply = Answer(
            new McpRequest(Message("tools/call", @params: """{"name":"refuse","arguments":{}}""")),
            new Recording().Call);

        Result(reply)["isError"]!.GetValue<bool>().ShouldBeTrue();
    }

    [Fact]
    public void Answer_MethodNotText_ReturnsMethodNotFound()
    {
        var reply = Answer(new McpRequest("""{"jsonrpc":"2.0","id":1,"method":1}"""));

        reply.Status.ShouldBe(200);
        JsonNode.Parse(reply.Body!)!["error"]!["code"]!.GetValue<int>().ShouldBe(-32601);
    }

    [Fact]
    public void Answer_UnknownMethodByTheEarlierRules_ReturnsMethodNotFoundWith200()
    {
        var reply = Answer(new McpRequest(Message("something-else")));

        reply.Status.ShouldBe(200);

        var error = JsonNode.Parse(reply.Body!)!["error"]!;

        error["code"]!.GetValue<int>().ShouldBe(-32601);
        error["message"]!.GetValue<string>().ShouldBe("Method not found: something-else");
    }

    [Theory]
    [InlineData("""{"jsonrpc":"2.0","method":"ping"}""")]
    [InlineData("""[{"jsonrpc":"2.0","method":"ping"}]""")]
    public void Answer_NotificationByTheEarlierRules_Returns202WithNoBody(string body)
    {
        var reply = Answer(new McpRequest(body));

        reply.Status.ShouldBe(202);
        reply.Body.ShouldBeNull();
    }

    [Fact]
    public void Answer_ArrayByTheEarlierRules_AnswersEachRequest()
    {
        var reply = Answer(new McpRequest($"[{Message("initialize", id: 1)}, {Message("ping", id: 2)}]"));

        reply.Status.ShouldBe(200);

        var answers = JsonNode.Parse(reply.Body!)!.AsArray();

        answers.Count.ShouldBe(2);
        answers[0]!["id"]!.GetValue<int>().ShouldBe(1);
        answers[1]!["id"]!.GetValue<int>().ShouldBe(2);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("tools/list")]
    public void Answer_BodyNotJson_Returns400(string? method)
    {
        var reply = Answer(new McpRequest("not json", null, method, null));

        reply.Status.ShouldBe(400);
        reply.Body.ShouldBeNull();
    }

    [Fact]
    public void Answer_DiscoverByThe2026Rules_NamesTheVersionsTheServerAndTheCachingHints()
    {
        var reply = Answer(new McpRequest(Body2026("server/discover"), Version2026, "server/discover", null));

        reply.Status.ShouldBe(200);

        var result = Result(reply);
        var server = result["_meta"]!["io.modelcontextprotocol/serverInfo"]!;

        result["resultType"]!.GetValue<string>().ShouldBe("complete");
        result["supportedVersions"]!.AsArray().Select(version => version!.GetValue<string>())
            .ShouldBe(["2026-07-28", "2025-11-25", "2025-06-18", "2025-03-26"]);
        result["capabilities"]!["tools"].ShouldNotBeNull();
        server["name"]!.GetValue<string>().ShouldBe("test-server");
        server["version"]!.GetValue<string>().ShouldBe("7");
        result["ttlMs"]!.GetValue<int>().ShouldBe(0);
        result["cacheScope"]!.GetValue<string>().ShouldBe("private");
    }

    [Fact]
    public void Answer_ToolsListByThe2026Rules_CarriesTheResultTypeAndTheCachingHints()
    {
        var reply = Answer(new McpRequest(Body2026("tools/list"), Version2026, "tools/list", null));

        var result = Result(reply);

        result["resultType"]!.GetValue<string>().ShouldBe("complete");
        ToolNames(result).ShouldBe(["first", "second"]);
        result["ttlMs"]!.GetValue<int>().ShouldBe(0);
        result["cacheScope"]!.GetValue<string>().ShouldBe("private");
    }

    [Fact]
    public void Answer_ToolsCallByThe2026Rules_CallsAndCarriesTheResultType()
    {
        var call = new Recording();
        var body = Body2026("tools/call", name: "first", arguments: """{"a":1}""");

        var reply = Answer(new McpRequest(body, Version2026, "tools/call", "first"), call.Call);

        var result = Result(reply);

        result["resultType"]!.GetValue<string>().ShouldBe("complete");
        result["content"]![0]!["text"]!.GetValue<string>().ShouldBe("Called first.");
        result["isError"].ShouldBeNull();

        var (name, arguments) = call.Handed.ShouldHaveSingleItem();

        name.ShouldBe("first");
        arguments!["a"]!.GetValue<int>().ShouldBe(1);
    }

    [Theory]
    [InlineData(null, "tools/call", "first", "MCP-Protocol-Version", "nothing", "\"2026-07-28\"")]
    [InlineData("2025-11-25", "tools/call", "first", "MCP-Protocol-Version", "\"2025-11-25\"", "\"2026-07-28\"")]
    [InlineData(Version2026, null, "first", "Mcp-Method", "nothing", "\"tools/call\"")]
    [InlineData(Version2026, "tools/list", "first", "Mcp-Method", "\"tools/list\"", "\"tools/call\"")]
    [InlineData(Version2026, "tools/call", null, "Mcp-Name", "nothing", "\"first\"")]
    [InlineData(Version2026, "tools/call", "second", "Mcp-Name", "\"second\"", "\"first\"")]
    public void Answer_HeaderMissingOrDisagreeing_Returns400HeaderMismatch(
        string? headerVersion,
        string? headerMethod,
        string? headerName,
        string header,
        string headerValue,
        string bodyValue)
    {
        var body = Body2026("tools/call", name: "first", arguments: "{}");

        var reply = Answer(new McpRequest(body, headerVersion, headerMethod, headerName));

        reply.Status.ShouldBe(400);

        var error = JsonNode.Parse(reply.Body!)!["error"]!;
        var message = error["message"]!.GetValue<string>();

        error["code"]!.GetValue<int>().ShouldBe(-32020);
        message.ShouldContain(header);
        message.ShouldContain(headerValue);
        message.ShouldContain(bodyValue);
    }

    [Fact]
    public void Answer_VersionNotSpoken_Returns400AndListsTheVersionsSpoken()
    {
        var body = Body2026("tools/list", version: "2025-11-25");

        var reply = Answer(new McpRequest(body, "2025-11-25", "tools/list", null));

        reply.Status.ShouldBe(400);

        var error = JsonNode.Parse(reply.Body!)!["error"]!;

        error["code"]!.GetValue<int>().ShouldBe(-32022);
        error["message"]!.GetValue<string>().ShouldBe("Unsupported protocol version");
        error["data"]!["supported"]!.AsArray().Select(version => version!.GetValue<string>())
            .ShouldBe(["2026-07-28", "2025-11-25", "2025-06-18", "2025-03-26"]);
        error["data"]!["requested"]!.GetValue<string>().ShouldBe("2025-11-25");
    }

    [Theory]
    [InlineData("something-else")]
    [InlineData("ping")]
    public void Answer_UnknownMethodByThe2026Rules_Returns404(string method)
    {
        var reply = Answer(new McpRequest(Body2026(method), Version2026, method, null));

        reply.Status.ShouldBe(404);
        JsonNode.Parse(reply.Body!)!["error"]!["code"]!.GetValue<int>().ShouldBe(-32601);
    }

    [Fact]
    public void Answer_ArrayByThe2026Rules_Returns400()
    {
        var body = $"[{Message("tools/list")}]";

        var reply = Answer(new McpRequest(body, null, "tools/list", null));

        reply.Status.ShouldBe(400);
        JsonNode.Parse(reply.Body!)!["error"]!["code"]!.GetValue<int>().ShouldBe(-32600);
    }

    [Fact]
    public void Answer_NotificationByThe2026Rules_Returns202WithNoBody()
    {
        var reply = Answer(new McpRequest(Body2026("tools/list", id: null)));

        reply.Status.ShouldBe(202);
        reply.Body.ShouldBeNull();
    }

    [Fact]
    public async Task AnswerAsync_ToolsCall_WaitsForTheCallsAnswer()
    {
        var release = new TaskCompletionSource<McpToolResult>();

        var task = McpProtocol.AnswerAsync(
            new McpRequest(
                Body2026("tools/call", name: "first", arguments: "{}"),
                Version2026,
                "tools/call",
                "first"),
            "test-server",
            "7",
            Offered,
            (_, _, _) => release.Task,
            CancellationToken.None);

        task.IsCompleted.ShouldBeFalse();

        release.SetResult(new McpToolResult("Called first.", false));

        Result(await task)["content"]![0]!["text"]!.GetValue<string>().ShouldBe("Called first.");
    }

    [Fact]
    public async Task AnswerAsync_BatchByTheEarlierRules_MakesTheCallsInOrder()
    {
        var made = new List<string>();
        var body = $"[{Message("tools/call", id: 1, @params: """{"name":"first"}""")}, "
                   + $"{Message("tools/call", id: 2, @params: """{"name":"second"}""")}]";

        await McpProtocol.AnswerAsync(
            new McpRequest(body),
            "test-server",
            "7",
            Offered,
            async (name, _, _) =>
            {
                made.Add(name);
                await Task.Yield();

                return new McpToolResult("Called.", false);
            },
            CancellationToken.None);

        made.ShouldBe(["first", "second"]);
    }

    private static McpReply Answer(
        McpRequest request,
        Func<string, JsonNode?, McpToolResult>? call = null) =>
        McpProtocol.Answer(
            request,
            "test-server",
            "7",
            Offered,
            call ?? ((_, _) => new McpToolResult("Called.", false)));

    private static JsonNode Result(McpReply reply) => JsonNode.Parse(reply.Body!)!["result"]!;

    private static IReadOnlyList<string> ToolNames(JsonNode result) =>
        [.. result["tools"]!.AsArray().Select(tool => tool!["name"]!.GetValue<string>())];

    private static string Message(string method, int? id = 1, string? @params = null)
    {
        var message = new JsonObject { ["jsonrpc"] = "2.0", ["method"] = method };

        if (id is { } number)
        {
            message["id"] = number;
        }

        if (@params is not null)
        {
            message["params"] = JsonNode.Parse(@params);
        }

        return message.ToJsonString();
    }

    private static string Body2026(
        string method,
        int? id = 1,
        string? name = null,
        string? arguments = null,
        string? version = Version2026)
    {
        var @params = new JsonObject();

        if (version is not null)
        {
            @params["_meta"] = new JsonObject
            {
                ["io.modelcontextprotocol/protocolVersion"] = version,
            };
        }

        if (name is not null)
        {
            @params["name"] = name;
        }

        if (arguments is not null)
        {
            @params["arguments"] = JsonNode.Parse(arguments);
        }

        var message = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["method"] = method,
            ["params"] = @params,
        };

        if (id is { } number)
        {
            message["id"] = number;
        }

        return message.ToJsonString();
    }

    private sealed class Recording
    {
        public List<(string Name, JsonNode? Arguments)> Handed { get; } = [];

        public McpToolResult Call(string name, JsonNode? arguments)
        {
            Handed.Add((name, arguments));

            return new McpToolResult($"Called {name}.", name == "refuse");
        }
    }
}
