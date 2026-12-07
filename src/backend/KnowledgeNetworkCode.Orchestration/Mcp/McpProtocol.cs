using System.Text.Json;
using System.Text.Json.Nodes;

namespace KnowledgeNetworkCode.Orchestration.Mcp;

/// <summary>
/// MCP's JSON-RPC, as the tool's servers speak it: the rules of 2025 for a caller that opens with
/// <c>initialize</c>, and those of the revision dated 2026-07-28 for a caller that names its version
/// on every request.
/// </summary>
/// <remarks>
/// It knows only what a caller hands it: what its address offers, and a way to call one, so every
/// server the tool starts uses the same rules.
/// </remarks>
public static class McpProtocol
{
    private const string Version2026 = "2026-07-28";

    private const string BodyVersionKey = "io.modelcontextprotocol/protocolVersion";

    private const string ServerInfoKey = "io.modelcontextprotocol/serverInfo";

    private static readonly string[] EarlierVersions = ["2025-11-25", "2025-06-18", "2025-03-26"];

    private static readonly string[] Versions = [Version2026, .. EarlierVersions];

    public static McpReply Answer(
        McpRequest request,
        string serverName,
        string serverVersion,
        IReadOnlyList<McpTool> offered,
        Func<string, JsonNode?, McpToolResult> call) =>
        AnswerAsync(
            request,
            serverName,
            serverVersion,
            offered,
            (name, arguments, _) => Task.FromResult(call(name, arguments)),
            CancellationToken.None).GetAwaiter().GetResult();

    public static async Task<McpReply> AnswerAsync(
        McpRequest request,
        string serverName,
        string serverVersion,
        IReadOnlyList<McpTool> offered,
        Func<string, JsonNode?, CancellationToken, Task<McpToolResult>> call,
        CancellationToken cancellationToken)
    {
        JsonNode? root;

        try
        {
            root = JsonNode.Parse(request.Body);
        }
        catch (JsonException)
        {
            return new McpReply(400, null);
        }

        return Is2026(root, request)
            ? await Answer2026Async(
                root, request, serverName, serverVersion, offered, call, cancellationToken)
            : await AnswerEarlierAsync(
                root, serverName, serverVersion, offered, call, cancellationToken);
    }

    private static bool Is2026(JsonNode? root, McpRequest request)
    {
        if (root is JsonObject body)
        {
            if (ProtocolVersionOf(body) is not null)
            {
                return true;
            }

            // A caller that opens with initialize is served by the earlier rules, whatever headers
            // it also sent, unless it named a version in the body.
            if (request.Method is not null
                && string.Equals(TextOf(Member(body, "method")), "initialize", StringComparison.Ordinal))
            {
                return false;
            }
        }

        return request.Method is not null;
    }

    private static async Task<McpReply> AnswerEarlierAsync(
        JsonNode? root,
        string serverName,
        string serverVersion,
        IReadOnlyList<McpTool> offered,
        Func<string, JsonNode?, CancellationToken, Task<McpToolResult>> call,
        CancellationToken cancellationToken)
    {
        if (root is JsonArray batch)
        {
            var answers = new JsonArray();

            foreach (var message in batch)
            {
                if (message is JsonObject request && request.ContainsKey("id"))
                {
                    answers.Add(await HandleEarlierAsync(
                        request, serverName, serverVersion, offered, call, cancellationToken));
                }
            }

            return answers.Count == 0
                ? new McpReply(202, null)
                : new McpReply(200, answers.ToJsonString());
        }

        if (root is JsonObject single)
        {
            return single.ContainsKey("id")
                ? new McpReply(
                    200,
                    (await HandleEarlierAsync(
                        single, serverName, serverVersion, offered, call, cancellationToken))
                    .ToJsonString())
                : new McpReply(202, null);
        }

        return new McpReply(400, null);
    }

    private static async Task<JsonObject> HandleEarlierAsync(
        JsonObject request,
        string serverName,
        string serverVersion,
        IReadOnlyList<McpTool> offered,
        Func<string, JsonNode?, CancellationToken, Task<McpToolResult>> call,
        CancellationToken cancellationToken)
    {
        var id = request["id"]?.DeepClone();
        var method = TextOf(Member(request, "method"));

        JsonObject Result(JsonNode result) =>
            new() { ["jsonrpc"] = "2.0", ["id"] = id, ["result"] = result };

        JsonObject Error(int code, string message) => ErrorOf(id, code, message);

        switch (method)
        {
            case "initialize":
                return Result(new JsonObject
                {
                    ["protocolVersion"] = SpokenEarlierVersion(Member(Member(request, "params"), "protocolVersion")),
                    ["capabilities"] = new JsonObject { ["tools"] = new JsonObject() },
                    ["serverInfo"] = ServerInfo(serverName, serverVersion),
                });

            case "ping":
                return Result(new JsonObject());

            case "tools/list":
                return Result(new JsonObject { ["tools"] = Tools(offered) });

            case "tools/call":
                return Result(CallResult(await call(
                    NameOf(request) ?? "", ArgumentsOf(request), cancellationToken)));

            default:
                return Error(-32601, $"Method not found: {method}");
        }
    }

    private static string SpokenEarlierVersion(JsonNode? named) =>
        TextOf(named) is { } version && EarlierVersions.Contains(version, StringComparer.Ordinal)
            ? version
            : EarlierVersions[0];

    private static async Task<McpReply> Answer2026Async(
        JsonNode? root,
        McpRequest request,
        string serverName,
        string serverVersion,
        IReadOnlyList<McpTool> offered,
        Func<string, JsonNode?, CancellationToken, Task<McpToolResult>> call,
        CancellationToken cancellationToken)
    {
        if (root is not JsonObject body)
        {
            return new McpReply(400, ErrorOf(null, -32600, "Invalid Request").ToJsonString());
        }

        if (!body.ContainsKey("id"))
        {
            return new McpReply(202, null);
        }

        var id = body["id"]?.DeepClone();
        var bodyVersion = ProtocolVersionOf(body);
        var method = TextOf(Member(body, "method"));
        var name = NameOf(body);

        if (Mismatch("MCP-Protocol-Version", request.ProtocolVersion, bodyVersion) is { } versionMismatch)
        {
            return new McpReply(400, ErrorOf(id, -32020, versionMismatch).ToJsonString());
        }

        if (Mismatch("Mcp-Method", request.Method, method) is { } methodMismatch)
        {
            return new McpReply(400, ErrorOf(id, -32020, methodMismatch).ToJsonString());
        }

        if (string.Equals(method, "tools/call", StringComparison.Ordinal)
            && Mismatch("Mcp-Name", request.Name, name) is { } nameMismatch)
        {
            return new McpReply(400, ErrorOf(id, -32020, nameMismatch).ToJsonString());
        }

        if (!string.Equals(bodyVersion, Version2026, StringComparison.Ordinal))
        {
            return new McpReply(
                400,
                ErrorOf(
                    id,
                    -32022,
                    "Unsupported protocol version",
                    new JsonObject
                    {
                        ["supported"] = VersionsJson(),
                        ["requested"] = bodyVersion,
                    }).ToJsonString());
        }

        switch (method)
        {
            case "server/discover":
                return new McpReply(
                    200,
                    ReplyOf(id, new JsonObject
                    {
                        ["resultType"] = "complete",
                        ["supportedVersions"] = VersionsJson(),
                        ["capabilities"] = new JsonObject { ["tools"] = new JsonObject() },
                        ["_meta"] = new JsonObject
                        {
                            [ServerInfoKey] = ServerInfo(serverName, serverVersion),
                        },
                        ["ttlMs"] = 0,
                        ["cacheScope"] = "private",
                    }).ToJsonString());

            case "tools/list":
                return new McpReply(
                    200,
                    ReplyOf(id, new JsonObject
                    {
                        ["resultType"] = "complete",
                        ["tools"] = Tools(offered),
                        ["ttlMs"] = 0,
                        ["cacheScope"] = "private",
                    }).ToJsonString());

            case "tools/call":
                var result = CallResult(await call(name ?? "", ArgumentsOf(body), cancellationToken));

                result["resultType"] = "complete";

                return new McpReply(200, ReplyOf(id, result).ToJsonString());

            default:
                return new McpReply(
                    404, ErrorOf(id, -32601, $"Method not found: {method}").ToJsonString());
        }
    }

    private static string? Mismatch(string header, string? sent, string? inBody) =>
        sent is not null && string.Equals(sent, inBody, StringComparison.Ordinal)
            ? null
            : $"{header}: header {Quoted(sent)} but body {Quoted(inBody)}.";

    private static string Quoted(string? text) => text is null ? "nothing" : $"\"{text}\"";

    private static JsonObject ReplyOf(JsonNode? id, JsonNode result) =>
        new() { ["jsonrpc"] = "2.0", ["id"] = id, ["result"] = result };

    private static JsonObject ErrorOf(JsonNode? id, int code, string message, JsonNode? data = null)
    {
        var error = new JsonObject { ["code"] = code, ["message"] = message };

        if (data is not null)
        {
            error["data"] = data;
        }

        return new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["error"] = error };
    }

    private static JsonObject CallResult(McpToolResult pressed)
    {
        var result = new JsonObject
        {
            ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = pressed.Text }),
        };

        if (pressed.Refused)
        {
            result["isError"] = true;
        }

        return result;
    }

    private static JsonArray Tools(IReadOnlyList<McpTool> offered) =>
        new([.. offered.Select(tool => (JsonNode)new JsonObject
        {
            ["name"] = tool.Name,
            ["description"] = tool.Description,
            ["inputSchema"] = JsonNode.Parse(tool.Schema),
        })]);

    private static JsonArray VersionsJson() => new([.. Versions.Select(version => (JsonNode)version)]);

    private static JsonObject ServerInfo(string name, string version) =>
        new() { ["name"] = name, ["version"] = version };

    private static string? ProtocolVersionOf(JsonObject body) =>
        TextOf(Member(Member(Member(body, "params"), "_meta"), BodyVersionKey));

    private static string? NameOf(JsonObject body) =>
        TextOf(Member(Member(body, "params"), "name"));

    private static JsonNode? ArgumentsOf(JsonObject body) =>
        Member(Member(body, "params"), "arguments");

    private static JsonNode? Member(JsonNode? node, string name) =>
        node is JsonObject obj && obj.TryGetPropertyValue(name, out var found) ? found : null;

    private static string? TextOf(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
}
