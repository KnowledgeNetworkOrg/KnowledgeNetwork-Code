using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;

namespace KnowledgeNetwork.Orchestration.Buttons;

/// <summary>A web server's answer to one request to a step's buttons: a status and an optional body.</summary>
public sealed record ButtonReply(int Status, string? Body);

/// <summary>
/// Every open step's buttons, answered over MCP's JSON-RPC. One instance for the process, because
/// a press reaches it from the engine's web server rather than from the step that opened it.
/// </summary>
/// <remarks>
/// A step's address is private to it and stops answering when the step ends, so no press outlives
/// the step it was meant for. The token and the address scheme depend on nothing about a step but
/// the two values logged, so a conflict judge session can open an address the same way (#432).
/// </remarks>
public sealed class ButtonServer(ILogger<ButtonServer> logger)
{
    private readonly Dictionary<string, StepButtons> _open = [];

    private readonly object _gate = new();

    /// <summary>
    /// The engine's own <c>http://</c> address, set once its web server has started, or null until
    /// then.
    /// </summary>
    public string? EngineAddress { get; set; }

    /// <summary>
    /// The engine's own address read from the addresses its web server reports, or null when it
    /// reported none over <c>http://</c>. A wildcard host is replaced with the loopback the agent
    /// on the same machine can reach; a trailing slash is dropped.
    /// </summary>
    public static string? EngineAddressFrom(IEnumerable<string> addresses)
    {
        foreach (var reported in addresses)
        {
            if (!reported.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var rest = reported["http://".Length..].TrimEnd('/');
            var slash = rest.IndexOf('/');
            var authority = slash < 0 ? rest : rest[..slash];
            var tail = slash < 0 ? "" : rest[slash..];

            string host;
            int colon;

            if (authority.StartsWith('['))
            {
                var close = authority.IndexOf(']');
                host = authority[..(close + 1)];
                colon = close + 1;
            }
            else
            {
                colon = authority.IndexOf(':');
                host = colon < 0 ? authority : authority[..colon];
            }

            var port = colon < 0 ? "" : authority[colon..];

            if (host is "+" or "*" or "0.0.0.0" or "[::]")
            {
                host = "127.0.0.1";
            }

            return $"http://{host}{port}{tail}";
        }

        return null;
    }

    /// <summary>
    /// Registers a step and hands back its address. <paramref name="stepId"/> is the step's lasting
    /// identity, <c>RunStep.Id</c>.
    /// </summary>
    /// <exception cref="InvalidOperationException">The engine's address is not known yet.</exception>
    public StepButtons Open(string runId, int stepId)
    {
        if (EngineAddress is not { } address)
        {
            throw new InvalidOperationException(
                "The engine's web address is not known, so a step's buttons cannot be offered.");
        }

        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        var buttons = new StepButtons(this, token, runId, stepId, $"{address}/buttons/{token}/mcp");

        lock (_gate)
        {
            _open[token] = buttons;
        }

        return buttons;
    }

    /// <summary>Closes one step's address, so a press after it is answered 404.</summary>
    internal void Close(string token)
    {
        lock (_gate)
        {
            _open.Remove(token);
        }
    }

    /// <summary>Answers one request to a step's buttons, or refuses it.</summary>
    public ButtonReply Answer(string token, string body)
    {
        StepButtons buttons;

        lock (_gate)
        {
            if (!_open.TryGetValue(token, out var found))
            {
                return new ButtonReply(404, null);
            }

            buttons = found;
        }

        JsonNode? root;

        try
        {
            root = JsonNode.Parse(body);
        }
        catch (JsonException)
        {
            return new ButtonReply(400, null);
        }

        if (root is JsonArray batch)
        {
            var answers = new JsonArray();

            foreach (var message in batch)
            {
                if (message is JsonObject request && request.ContainsKey("id"))
                {
                    answers.Add(Handle(buttons, request));
                }
            }

            return answers.Count == 0
                ? new ButtonReply(202, null)
                : new ButtonReply(200, answers.ToJsonString());
        }

        if (root is JsonObject single)
        {
            return single.ContainsKey("id")
                ? new ButtonReply(200, Handle(buttons, single).ToJsonString())
                : new ButtonReply(202, null);
        }

        return new ButtonReply(400, null);
    }

    private JsonObject Handle(StepButtons buttons, JsonObject request)
    {
        var id = request["id"]?.DeepClone();
        var method = TextOf(Member(request, "method"));

        JsonObject Answer(JsonNode result) =>
            new() { ["jsonrpc"] = "2.0", ["id"] = id, ["result"] = result };

        JsonObject Error(int code, string message) =>
            new()
            {
                ["jsonrpc"] = "2.0",
                ["id"] = id,
                ["error"] = new JsonObject { ["code"] = code, ["message"] = message },
            };

        switch (method)
        {
            case "initialize":
                return Answer(new JsonObject
                {
                    ["protocolVersion"] =
                        TextOf(Member(Member(request, "params"), "protocolVersion")) ?? "2025-06-18",
                    ["capabilities"] = new JsonObject { ["tools"] = new JsonObject() },
                    ["serverInfo"] = new JsonObject
                    {
                        ["name"] = "knowledge-network-code",
                        ["version"] = "1",
                    },
                });

            case "ping":
                return Answer(new JsonObject());

            case "tools/list":
                return Answer(new JsonObject
                {
                    ["tools"] = new JsonArray(new JsonObject
                    {
                        ["name"] = VerdictButton.Name,
                        ["description"] = VerdictButton.Description,
                        ["inputSchema"] = JsonNode.Parse(VerdictButton.Schema),
                    }),
                });

            case "tools/call":
                return Call(buttons, request, Answer);

            default:
                return Error(-32601, $"Method not found: {method}");
        }
    }

    private JsonObject Call(
        StepButtons buttons,
        JsonObject request,
        Func<JsonNode, JsonObject> answer)
    {
        buttons.Pressed();

        var name = TextOf(Member(Member(request, "params"), "name")) ?? "";
        var said = TextOf(Member(Member(Member(request, "params"), "arguments"), "verdict"));

        string text;
        var refused = false;

        if (!string.Equals(name, VerdictButton.Name, StringComparison.Ordinal))
        {
            text = $"No such button: {name}.";
            refused = true;
        }
        else if (VerdictButton.Read(said) is not { } verdict)
        {
            text = "Not recorded: verdict must be one of PASS, MINOR, REVISE.";
            refused = true;
        }
        else
        {
            buttons.Record(verdict);
            text = $"Recorded: {verdict.ToString().ToUpperInvariant()}. You may press again to change it; the last press counts.";
        }

        logger.LogInformation(
            "Run {RunId} step {StepId} pressed {Button}: {Outcome}",
            buttons.RunId, buttons.StepId, name, text);

        var result = new JsonObject
        {
            ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = text }),
        };

        if (refused)
        {
            result["isError"] = true;
        }

        return answer(result);
    }

    private static JsonNode? Member(JsonNode? node, string name) =>
        node is JsonObject obj && obj.TryGetPropertyValue(name, out var found) ? found : null;

    private static string? TextOf(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
}
