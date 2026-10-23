using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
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
    private readonly Dictionary<string, object> _open = [];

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
    public StepButtons Open(
        string runId,
        int stepId,
        ButtonSet set = ButtonSet.Verdict,
        FindingsHanded? handed = null)
    {
        if (EngineAddress is not { } address)
        {
            throw new InvalidOperationException(
                "The engine's web address is not known, so a step's buttons cannot be offered.");
        }

        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        var buttons = new StepButtons(
            this, token, runId, stepId, $"{address}/buttons/{token}/mcp", set, handed);

        lock (_gate)
        {
            _open[token] = buttons;
        }

        return buttons;
    }

    /// <summary>Registers one conflict judge session and hands back its address.</summary>
    /// <param name="questions">The ids of the questions in the pause a reading of an answer reads; none at any other moment.</param>
    /// <exception cref="InvalidOperationException">The engine's address is not known yet.</exception>
    public JudgeSessionButtons OpenJudge(
        string runId, int session, JudgeMoment moment, IReadOnlyList<string>? questions = null)
    {
        if (EngineAddress is not { } address)
        {
            throw new InvalidOperationException(
                "The engine's web address is not known, so a judge session's buttons cannot be offered.");
        }

        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        var buttons = new JudgeSessionButtons(
            this, token, runId, session, $"{address}/buttons/{token}/mcp", moment, questions ?? []);

        lock (_gate)
        {
            _open[token] = buttons;
        }

        return buttons;
    }

    /// <summary>Closes one step's or judge session's address, so a press after it is answered 404.</summary>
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
        object buttons;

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
                    answers.Add(buttons is StepButtons step ? Handle(step, request) : Handle((JudgeSessionButtons)buttons, request));
                }
            }

            return answers.Count == 0
                ? new ButtonReply(202, null)
                : new ButtonReply(200, answers.ToJsonString());
        }

        if (root is JsonObject single)
        {
            return single.ContainsKey("id")
                ? new ButtonReply(
                    200,
                    (buttons is StepButtons step2 ? Handle(step2, single) : Handle((JudgeSessionButtons)buttons, single))
                        .ToJsonString())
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
                return Answer(new JsonObject { ["tools"] = Tools(buttons.Set) });

            case "tools/call":
                return Call(buttons, request, Answer);

            default:
                return Error(-32601, $"Method not found: {method}");
        }
    }

    private static JsonArray Tools(ButtonSet set)
    {
        var tools = new JsonArray();

        foreach (var name in ButtonSets.NamesOf(set))
        {
            if (name == VerdictButton.Name)
            {
                tools.Add(new JsonObject
                {
                    ["name"] = VerdictButton.Name,
                    ["description"] = VerdictButton.Description,
                    ["inputSchema"] = JsonNode.Parse(VerdictButton.Schema),
                });
            }
            else if (name == CheckButton.Name)
            {
                tools.Add(new JsonObject
                {
                    ["name"] = CheckButton.Name,
                    ["description"] = CheckButton.Description,
                    ["inputSchema"] = JsonNode.Parse(CheckButton.Schema),
                });
            }
            else if (name == ReportFindingButton.Name)
            {
                tools.Add(new JsonObject
                {
                    ["name"] = ReportFindingButton.Name,
                    ["description"] = ReportFindingButton.Description,
                    ["inputSchema"] = JsonNode.Parse(ReportFindingButton.Schema),
                });
            }
            else if (name == AnswerFindingButton.Name)
            {
                tools.Add(new JsonObject
                {
                    ["name"] = AnswerFindingButton.Name,
                    ["description"] = AnswerFindingButton.Description,
                    ["inputSchema"] = JsonNode.Parse(AnswerFindingButton.Schema),
                });
            }
        }

        return tools;
    }

    private JsonObject Call(
        StepButtons buttons,
        JsonObject request,
        Func<JsonNode, JsonObject> answer)
    {
        buttons.Pressed();

        var name = TextOf(Member(Member(request, "params"), "name")) ?? "";
        var arguments = Member(Member(request, "params"), "arguments") as JsonObject;

        string text;

        // What the log says when it must not repeat the reply: a Check's failure is the finding's
        // text, which is never logged (#213).
        string? logged = null;
        var refused = false;

        if (!ButtonSets.NamesOf(buttons.Set).Contains(name, StringComparer.Ordinal))
        {
            text = $"No such button: {name}.";
            refused = true;
        }
        else if (name == VerdictButton.Name)
        {
            var said = ButtonArguments.Text(arguments, "verdict");

            if (VerdictButton.Read(said) is not { } verdict)
            {
                text = "Not recorded: verdict must be one of PASS, MINOR, REVISE.";
                refused = true;
            }
            else
            {
                buttons.Record(verdict);
                text = $"Recorded: {verdict.ToString().ToUpperInvariant()}. You may press again to change it; the last press counts.";
            }
        }
        else if (name == CheckButton.Name)
        {
            var said = ButtonArguments.Text(arguments, "verdict");
            var because = ButtonArguments.Text(arguments, "because")?.Trim();

            if (CheckButton.Read(said) is not { } verdict)
            {
                text = "Not recorded: verdict must be one of PASS, FAIL, BLOCKED.";
                refused = true;
            }
            else if (verdict == CheckVerdict.Blocked && string.IsNullOrWhiteSpace(because))
            {
                text = "Not recorded: say in because what stopped the build or the tests.";
                refused = true;
            }
            else if (buttons.TryRecordCheck(verdict, verdict == CheckVerdict.Blocked ? because : null) is { } refusal)
            {
                text = refusal;
                refused = true;
            }
            else
            {
                text = $"Recorded: {verdict.ToString().ToUpperInvariant()}. You may press again to change it; the last press counts.";
            }
        }
        else if (name == ReportFindingButton.Name)
        {
            var check = buttons.Set == ButtonSet.Check;
            var (report, refusal) = ReportFindingButton.Read(arguments, check, buttons.Handed);

            if (report is null)
            {
                text = refusal ?? "Not recorded.";
                refused = true;
            }
            else if (check)
            {
                if (buttons.TryRecordFailure(report) is { } afterPass)
                {
                    text = afterPass;
                    refused = true;
                }
                else
                {
                    text = $"Recorded: {report.Failure}.";
                    logged = "Recorded a failure.";
                }
            }
            else
            {
                buttons.Record(report);

                if (report.Id is { } id)
                {
                    text = $"Recorded: {id} raised again as {ReportFindingButton.Word(report.Bucket)}.";
                }
                else
                {
                    var count = buttons.Reports.Count(held => !held.RaisedAgain);

                    text = $"Recorded: {ReportFindingButton.Word(report.Bucket)} finding, the step's finding {count}. The tool gives it its id when the step is recorded.";
                }
            }
        }
        else
        {
            var review = buttons.Set == ButtonSet.Review;
            var (pressed, refusal) = AnswerFindingButton.Read(arguments, review, buttons.Handed, buttons.Answers);

            if (pressed is null)
            {
                text = refusal ?? "Not recorded.";
                refused = true;
            }
            else
            {
                buttons.Record(pressed);
                text = $"Recorded: {pressed.Id} {AnswerFindingButton.Word(pressed.Answer)}. The last press about {pressed.Id} counts.";
            }
        }

        logger.LogInformation(
            "Run {RunId} step {StepId} pressed {Button}: {Outcome}",
            buttons.RunId, buttons.StepId, name, logged ?? text);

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

    private JsonObject Handle(JudgeSessionButtons buttons, JsonObject request)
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
                    ["tools"] = new JsonArray(
                        [.. JudgeButtons.Offered(buttons.Moment).Select(button => (JsonNode)new JsonObject
                        {
                            ["name"] = button.Name,
                            ["description"] = button.Description,
                            ["inputSchema"] = JsonNode.Parse(button.Schema),
                        })]),
                });

            case "tools/call":
                return CallJudge(buttons, request, Answer);

            default:
                return Error(-32601, $"Method not found: {method}");
        }
    }

    private JsonObject CallJudge(
        JudgeSessionButtons buttons,
        JsonObject request,
        Func<JsonNode, JsonObject> answer)
    {
        buttons.Pressed();

        var name = TextOf(Member(Member(request, "params"), "name")) ?? "";
        var arguments = Member(Member(request, "params"), "arguments");

        string text;
        bool refused;

        if (string.Equals(name, JudgeButtons.Done, StringComparison.Ordinal))
        {
            refused = !buttons.TryDone(out text);
        }
        else if (string.Equals(name, JudgeButtons.ReportSituation, StringComparison.Ordinal)
            && buttons.Moment != JudgeMoment.AfterAnswer)
        {
            refused = !buttons.TryReport(
                TextOf(Member(arguments, "criterion")),
                TextOf(Member(arguments, "seen")),
                TextOf(Member(arguments, "evidence")),
                TextOf(Member(arguments, "proposedName")),
                out text);
        }
        else if (string.Equals(name, JudgeButtons.StillOpen, StringComparison.Ordinal)
            && buttons.Moment == JudgeMoment.AfterAnswer)
        {
            refused = !buttons.TryStillOpen(
                TextOf(Member(arguments, "concern")),
                TextOf(Member(arguments, "missing")),
                out text);
        }
        else if (string.Equals(name, JudgeButtons.AskPerson, StringComparison.Ordinal)
            && buttons.Moment is JudgeMoment.AfterRound or JudgeMoment.BeforeLand)
        {
            refused = !buttons.TryAsk(
                TextOf(Member(arguments, "criterion")),
                TextOf(Member(arguments, "seen")),
                TextOf(Member(arguments, "evidence")),
                TextOf(Member(arguments, "question")),
                out text);
        }
        else
        {
            text = $"No such button: {name}.";
            refused = true;
        }

        logger.LogInformation(
            "Run {RunId} judge session {Session} pressed {Button}: {Outcome}",
            buttons.RunId, buttons.Session, name, text);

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
