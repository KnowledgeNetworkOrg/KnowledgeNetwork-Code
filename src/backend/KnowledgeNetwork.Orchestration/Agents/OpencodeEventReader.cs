using System.Text.Json.Nodes;

namespace KnowledgeNetwork.Orchestration.Agents;

/// <summary>
/// Turns one line of opencode's streamed JSON into this project's own events.
/// </summary>
/// <remarks>
/// <b>This is the only place in the codebase that knows opencode's field names.</b> It sits
/// beside <see cref="AgentEventReader"/>; a second agent is a second reader here rather than a
/// rewrite anywhere above.
/// <para>
/// opencode's <c>run --format json</c> is a stream of typed events, not a single record, and it
/// carries the whole of a tool call — input <em>and</em> output — in one event, and no
/// `result` line with the agent's closing words or its total cost. So this reader keeps a little
/// state across lines: the last thing the agent said, the cost of every step so far, and how many
/// steps there were, all handed over in the final <c>step_finish</c> whose reason is <c>stop</c>.
/// Everything else is deliberately forgiving — an
/// unrecognised line produces no events rather than an exception, because a vendor adding a field
/// must never stop a run.
/// </para>
/// </remarks>
public sealed class OpencodeEventReader(string model)
{
    private const int MaxSummaryLength = 200;

    private static readonly string[] InterestingInputs =
        ["command", "filePath", "path", "pattern", "query", "url", "prompt", "skill"];

    private readonly string _model = model;

    private string? _sessionId;

    private DateTimeOffset? _startedAt;

    private string _lastText = "";

    /// <summary>How many times the model was called, which is what Claude Code counts as a turn.</summary>
    private int _steps;

    /// <summary>
    /// The run's cost so far. opencode prices each step on its own, so the run's cost is their sum —
    /// the last step alone is a fraction of it.
    /// </summary>
    private decimal? _cost;

    /// <summary>The run's token totals, summed like <see cref="_cost"/>.</summary>
    private long? _inputTokens;

    private long? _outputTokens;

    private long? _cacheReadTokens;

    private long? _cacheWriteTokens;

    private long? _reasoningTokens;

    private bool _sawTokens;

    private bool _sawStop;

    /// <summary>
    /// The events one streamed line amounts to. Usually one; a tool call is two — what was used
    /// and what came back, which arrive in the same opencode event.
    /// </summary>
    public IReadOnlyList<AgentEvent> Translate(JsonNode? line)
    {
        if (line is not JsonObject o)
        {
            return [];
        }

        return Text(o, "type") switch
        {
            "step_start" => Started(o),
            "tool_use" => ToolUse(o["part"] as JsonObject),
            "text" => TextPart(o["part"] as JsonObject),
            "reasoning" => Thought(o["part"] as JsonObject),
            "step_finish" => Finished(o["part"] as JsonObject, o),
            "error" => Trouble(o["part"] as JsonObject, o),

            _ => [],
        };
    }

    private IReadOnlyList<AgentEvent> Started(JsonObject o)
    {
        // A run is several steps, so a later step_start is a new turn, not a new run. Only the
        // first one is a run-start.
        if (_startedAt is not null)
        {
            return [];
        }

        _startedAt = Timestamp(o);
        _sessionId ??= Text(o, "sessionID");

        // opencode does not announce its loaded tools or model on the wire, so these are the
        // harness's own words rather than something read off the stream.
        return [new AgentRunStarted(_model, _sessionId, 0)];
    }

    private IReadOnlyList<AgentEvent> ToolUse(JsonObject? part)
    {
        var tool = Text(part, "tool") ?? "a tool";

        var state = part?["state"] as JsonObject;

        var input = state?["input"];
        var output = state?["output"];

        var events = new List<AgentEvent>
        {
            new AgentUsedTool(tool, DescribeInput(input)),
        };

        var status = Text(state, "status");

        if (status == "error" && Refusal(Text(state, "error")))
        {
            // The central rule working, arriving in opencode's own words. Not a fault.
            events.Add(new AgentRefused(Shorten(Text(state, "error") ?? $"{tool} was refused.")));
        }
        else if (status == "error")
        {
            events.Add(new AgentToolReturned(Shorten(Text(state, "error") ?? Flatten(output)), true));
        }
        else
        {
            // A command that ran and failed is still "completed" to opencode: the failure is only in
            // the exit code it keeps beside the output. A build that does not compile arrives this
            // way, and reading it as a success is exactly what check must never do.
            var exit = Number(state?["metadata"] as JsonObject, "exit");

            events.Add(new AgentToolReturned(Shorten(Flatten(output)), exit is { } code && code != 0));
        }

        return events;
    }

    private IReadOnlyList<AgentEvent> TextPart(JsonObject? part)
    {
        // opencode folds thinking into the text stream as its own part type.
        if (Text(part, "type") == "reasoning")
        {
            return Thought(part);
        }

        if (NotBlank(Text(part, "text")) is not { } said)
        {
            return [];
        }

        _lastText = said;

        return [new AgentSaid(said)];
    }

    private IReadOnlyList<AgentEvent> Thought(JsonObject? part)
    {
        var thought = NotBlank(Text(part, "text") ?? Text(part, "reasoning"));

        return thought is null ? [] : [new AgentThought(thought)];
    }

    private IReadOnlyList<AgentEvent> Finished(JsonObject? part, JsonObject o)
    {
        // Every step is counted and priced, whether or not it is the last.
        _steps++;

        if (Number(part, "cost") is { } cost)
        {
            _cost = (_cost ?? 0) + (decimal)cost;
        }

        if (part?["tokens"] is JsonObject tokens)
        {
            _sawTokens = true;
            _inputTokens = Add(_inputTokens, Number(tokens, "input"));
            _outputTokens = Add(_outputTokens, Number(tokens, "output"));
            _reasoningTokens = Add(_reasoningTokens, Number(tokens, "reasoning"));

            var cache = tokens["cache"] as JsonObject;
            _cacheReadTokens = Add(_cacheReadTokens, Number(cache, "read"));
            _cacheWriteTokens = Add(_cacheWriteTokens, Number(cache, "write"));
        }

        // "stop" is opencode's settled answer; "tool-calls" means it is still going and will open
        // a new step. Anything else is treated as not having finished, so the process exit code is
        // what decides a failed run.
        if (Text(part, "reason") != "stop" || _sawStop)
        {
            return [];
        }

        _sawStop = true;
        _sessionId ??= Text(o, "sessionID");

        var duration = _startedAt is { } started
            ? Adjust(CurrentTime(o) - started)
            : TimeSpan.Zero;

        // opencode reports no time in the model.
        var usage = _sawTokens
            ? new AgentUsage(
                _inputTokens, _outputTokens, _cacheReadTokens, _cacheWriteTokens, _reasoningTokens, null)
            : null;

        return
        [
            new AgentRunFinished(
                AgentOutcome.Succeeded,
                _lastText,
                duration,
                _steps,
                _cost,
                _sessionId,
                usage),
        ];
    }

    private static IReadOnlyList<AgentEvent> Trouble(JsonObject? part, JsonObject o)
    {
        var reason = Text(part, "message") ?? Text(o, "message") ?? "opencode reported a problem.";

        return [new AgentTrouble(Shorten(reason))];
    }

    /// <summary>
    /// Whether an error message is opencode denying the call rather than the call failing. Matched on
    /// opencode's own sentence, not on words like "denied" or "rule", which an ordinary failure — a
    /// lint rule, a file whose access was denied — says just as often.
    /// </summary>
    private static bool Refusal(string? error) =>
        error?.Contains("specified a rule which prevents you", StringComparison.OrdinalIgnoreCase) == true;

    private static string DescribeInput(JsonNode? input)
    {
        if (input is not JsonObject fields)
        {
            return "";
        }

        foreach (var key in InterestingInputs)
        {
            if (NotBlank(Text(fields, key)) is { } value)
            {
                return Shorten(value);
            }
        }

        return Shorten(fields.ToJsonString());
    }

    private static string Flatten(JsonNode? content) => content switch
    {
        JsonValue value => value.ToString(),
        JsonArray array => string.Join(
            " ",
            array.OfType<JsonObject>().Select(block => Text(block, "text") ?? "").Where(t => t.Length > 0)),
        _ => "",
    };

    private static DateTimeOffset? Timestamp(JsonObject o) =>
        Number(o, "timestamp") is { } ms ? DateTimeOffset.FromUnixTimeMilliseconds((long)ms) : null;

    private static DateTimeOffset CurrentTime(JsonObject o) =>
        Number(o, "timestamp") is { } ms
            ? DateTimeOffset.FromUnixTimeMilliseconds((long)ms)
            : DateTimeOffset.UtcNow;

    private static TimeSpan Adjust(TimeSpan span) => span < TimeSpan.Zero ? TimeSpan.Zero : span;

    private static string? Text(JsonObject? o, string key) =>
        o?[key] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private static double? Number(JsonObject? o, string key) =>
        o?[key] is JsonValue value && value.TryGetValue<double>(out var number) ? number : null;

    /// <summary>Null until a step reports the field, so an unreported number never reads as zero.</summary>
    private static long? Add(long? total, double? value) =>
        value is { } number ? (total ?? 0) + (long)number : total;

    private static string? NotBlank(string? text) =>
        string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static string Shorten(string text)
    {
        var oneLine = text.ReplaceLineEndings(" ").Trim();

        return oneLine.Length <= MaxSummaryLength ? oneLine : oneLine[..MaxSummaryLength] + "...";
    }
}
