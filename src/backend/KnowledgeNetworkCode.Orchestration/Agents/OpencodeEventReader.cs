using System.Text.Json.Nodes;
using KnowledgeNetworkCode.Orchestration.Processes;

namespace KnowledgeNetworkCode.Orchestration.Agents;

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
/// steps there were. opencode hands them over in a <c>step_finish</c> whose reason is <c>stop</c>,
/// once for every stop: it wakes an agent whose turn ended when a background job finishes, so a
/// run can stop more than once, and each record holds the totals so far. opencode 2 often sends no
/// <c>stop</c> at all, and <see cref="Closing"/> hands them over when the process ends instead,
/// as it does for whatever the model said after its last <c>stop</c>. Everything else is
/// deliberately forgiving — an unrecognised line produces no events rather than an exception,
/// because a vendor adding a field must never stop a run.
/// </para>
/// </remarks>
public sealed class OpencodeEventReader(string model, TimeProvider? time = null)
{
    private static readonly string[] InterestingInputs =
        ["command", "filePath", "path", "pattern", "query", "url", "prompt", "skill"];

    private readonly string _model = model;

    private readonly TimeProvider _time = time ?? TimeProvider.System;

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

    /// <summary>How many steps were started, which opencode 2 counts even for its last one.</summary>
    private int _stepStarts;

    /// <summary>
    /// Whether the last step ended for a reason that is neither a tool call nor a settled answer, and
    /// the model has neither started a step nor said anything since: opencode 2 carries on after
    /// running out of length with another step.
    /// </summary>
    private bool _cutOff;

    /// <summary>
    /// Whether the model has started a step, said something or thought since the last finish went
    /// out, so that what it said after a <c>stop</c> is not lost when the run ends without another.
    /// </summary>
    private bool _wentOnSinceFinish;

    private bool _sawTrouble;

    private DateTimeOffset? _lastEventAt;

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

        _lastEventAt = Timestamp(o) ?? _lastEventAt;

        return AgentJson.Text(o, "type") switch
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
        _stepStarts++;
        ModelWentOn();

        // A run is several steps, so a later step_start is a new turn, not a new run. Only the
        // first one is a run-start.
        if (_startedAt is not null)
        {
            return [];
        }

        _startedAt = Timestamp(o);
        _sessionId ??= AgentJson.Text(o, "sessionID");

        // opencode does not announce its loaded tools or model on the wire, so these are the
        // harness's own words rather than something read off the stream.
        return [new AgentRunStarted(_model, _sessionId, 0)];
    }

    private IReadOnlyList<AgentEvent> ToolUse(JsonObject? part)
    {
        var tool = AgentJson.Text(part, "tool") ?? "a tool";

        var state = part?["state"] as JsonObject;

        var input = state?["input"];
        var output = state?["output"];

        var events = new List<AgentEvent>
        {
            new AgentUsedTool(tool, AgentJson.DescribeInput(input, InterestingInputs)),
        };

        var status = AgentJson.Text(state, "status");

        if (status == "error" && Refusal(AgentJson.Text(state, "error")))
        {
            // The central rule working, arriving in opencode's own words. Not a fault.
            events.Add(new AgentRefused(AgentJson.Shorten(AgentJson.Text(state, "error") ?? $"{tool} was refused.")));
        }
        else if (status == "error")
        {
            events.Add(new AgentToolReturned(
                AgentJson.Shorten(AgentJson.Text(state, "error") ?? AgentJson.Flatten(output)), true));
        }
        else
        {
            // A command that ran and failed is still "completed" to opencode: the failure is only in
            // the exit code it keeps beside the output. A build that does not compile arrives this
            // way, and reading it as a success is exactly what check must never do. opencode 2 keeps
            // the exit code one level deeper than opencode 1 did.
            var metadata = state?["metadata"] as JsonObject;
            var exit = AgentJson.Number(metadata, "exit")
                ?? AgentJson.Number(metadata?["metadata"] as JsonObject, "exit");

            events.Add(new AgentToolReturned(
                AgentJson.Shorten(AgentJson.Flatten(output)), exit is { } code && code != 0));
        }

        return events;
    }

    private IReadOnlyList<AgentEvent> TextPart(JsonObject? part)
    {
        // opencode folds thinking into the text stream as its own part type.
        if (AgentJson.Text(part, "type") == "reasoning")
        {
            return Thought(part);
        }

        if (AgentJson.NotBlank(AgentJson.Text(part, "text")) is not { } said)
        {
            return [];
        }

        _lastText = said;
        ModelWentOn();

        return [new AgentSaid(said)];
    }

    /// <summary>
    /// The model going on after a step that was cut off means the run went on, whether or not the
    /// step_start that should announce the next step arrived: opencode 2 sometimes loses it.
    /// </summary>
    private void ModelWentOn()
    {
        _cutOff = false;
        _wentOnSinceFinish = true;
    }

    private IReadOnlyList<AgentEvent> Thought(JsonObject? part)
    {
        var thought = AgentJson.NotBlank(AgentJson.Text(part, "text") ?? AgentJson.Text(part, "reasoning"));

        if (thought is null)
        {
            return [];
        }

        ModelWentOn();

        return [new AgentThought(thought)];
    }

    private IReadOnlyList<AgentEvent> Finished(JsonObject? part, JsonObject o)
    {
        // Every step that sends a closing record is counted and priced.
        _steps++;

        if (AgentJson.Number(part, "cost") is { } cost)
        {
            _cost = (_cost ?? 0) + (decimal)cost;
        }

        if (part?["tokens"] is JsonObject tokens)
        {
            _sawTokens = true;
            _inputTokens = Add(_inputTokens, AgentJson.Number(tokens, "input"));
            _outputTokens = Add(_outputTokens, AgentJson.Number(tokens, "output"));
            _reasoningTokens = Add(_reasoningTokens, AgentJson.Number(tokens, "reasoning"));

            var cache = tokens["cache"] as JsonObject;
            _cacheReadTokens = Add(_cacheReadTokens, AgentJson.Number(cache, "read"));
            _cacheWriteTokens = Add(_cacheWriteTokens, AgentJson.Number(cache, "write"));
        }

        // "stop" is opencode's settled answer; "tool-calls" means it is still going and will open
        // a new step. Anything else is a step that was cut off: Closing will not settle a run that
        // ends there, but opencode 2 may carry on with a new step, which clears it.
        var reason = AgentJson.Text(part, "reason");

        _cutOff = reason is not ("stop" or "tool-calls");

        if (reason != "stop")
        {
            return [];
        }

        _sessionId ??= AgentJson.Text(o, "sessionID");

        return [Settled(CurrentTime(o))];
    }

    /// <summary>
    /// The run's closing record, for a process that ended without sending a <c>stop</c>, or whose
    /// model went on after the last one: a clean exit with no error on the way, after at least one
    /// step, whose last reported step end was not a cut-off.
    /// </summary>
    /// <remarks>
    /// opencode 2 ends a run when its session goes idle and then prints what its live stream had
    /// not delivered yet from a catch-up pass, which prints text and tool results but never a
    /// <c>step_start</c> or a <c>step_finish</c>. So the closing <c>step_finish</c> is not sent,
    /// and the <c>step_start</c> of the last step, or of several, is sometimes lost too. How the
    /// stream ends is therefore not held against a run: a last step that says nothing (a judge
    /// pressing its button and stopping) looks the same as one cut off after a tool call. The exit
    /// code and the absence of an error line count instead.
    /// <para>
    /// That is a real guarantee for a step that failed, which reaches the exit code even when the
    /// stream lags. It is not one for a failure or an interruption of the whole run (the output
    /// limit hit again and again, no activity for too long, being superseded): opencode reports
    /// those in an event that the same lag can drop, so such a run can read as finished. The
    /// checks that follow a step (a pressed button, changed files) are what is left to catch it,
    /// and they are not guaranteed to.
    /// </para>
    /// <para>
    /// A step the stream lagged behind is neither counted nor priced, so turns, cost and tokens can
    /// miss every step after the point it lagged from; turns are counted from the steps that
    /// started. The run's text is the last thing said, after the last <c>stop</c> if the model went
    /// on; when the last step says nothing, it is the last thing said before it.
    /// Standard error and lines that did not parse are not looked at here, and a run whose first
    /// <c>step_start</c> never arrived is not recognised.
    /// </para>
    /// </remarks>
    public AgentRunFinished? Closing(ProcessEnded ended)
    {
        if ((_sawStop && !_wentOnSinceFinish) || _sawTrouble || _cutOff || _stepStarts == 0 || !ended.Succeeded)
        {
            return null;
        }

        return Settled(_lastEventAt ?? _time.GetUtcNow());
    }

    private AgentRunFinished Settled(DateTimeOffset now)
    {
        _sawStop = true;
        _wentOnSinceFinish = false;

        var duration = _startedAt is { } started
            ? Adjust(now - started)
            : TimeSpan.Zero;

        // opencode reports no time in the model.
        var usage = _sawTokens
            ? new AgentUsage(
                _inputTokens, _outputTokens, _cacheReadTokens, _cacheWriteTokens, _reasoningTokens, null)
            : null;

        return new AgentRunFinished(
            AgentOutcome.Succeeded,
            _lastText,
            duration,
            Math.Max(_steps, _stepStarts),
            _cost,
            _sessionId,
            usage);
    }

    private IReadOnlyList<AgentEvent> Trouble(JsonObject? part, JsonObject o)
    {
        _sawTrouble = true;

        var error = o["error"] as JsonObject;

        var reason = AgentJson.NotBlank(AgentJson.Text(error?["data"] as JsonObject, "message"))
            ?? AgentJson.NotBlank(AgentJson.Text(error, "message"))
            ?? AgentJson.NotBlank(AgentJson.Text(error, "name"))
            ?? AgentJson.NotBlank(AgentJson.Text(part, "message"))
            ?? AgentJson.NotBlank(AgentJson.Text(o, "message"))
            ?? "opencode reported a problem.";

        return [new AgentTrouble(AgentJson.Shorten(reason))];
    }

    /// <summary>
    /// Whether an error message is opencode denying the call rather than the call failing. Matched on
    /// opencode's own sentences, not on words like "denied" or "rule", which an ordinary failure — a
    /// lint rule, a file whose access was denied — says just as often. opencode 2 says only
    /// <c>Permission denied: shell</c>, so that is matched at the start of the message and exactly
    /// as spelt: a failure from the operating system says <c>permission denied</c> somewhere inside.
    /// </summary>
    private static bool Refusal(string? error) =>
        error?.Contains("specified a rule which prevents you", StringComparison.OrdinalIgnoreCase) == true
        || error?.StartsWith("Permission denied: ", StringComparison.Ordinal) == true;

    private static DateTimeOffset? Timestamp(JsonObject o) =>
        AgentJson.Number(o, "timestamp") is { } ms
            ? DateTimeOffset.FromUnixTimeMilliseconds((long)ms)
            : null;

    private DateTimeOffset CurrentTime(JsonObject o) =>
        AgentJson.Number(o, "timestamp") is { } ms
            ? DateTimeOffset.FromUnixTimeMilliseconds((long)ms)
            : _time.GetUtcNow();

    private static TimeSpan Adjust(TimeSpan span) => span < TimeSpan.Zero ? TimeSpan.Zero : span;

    /// <summary>Null until a step reports the field, so an unreported number never reads as zero.</summary>
    private static long? Add(long? total, double? value) =>
        value is { } number ? (total ?? 0) + (long)number : total;
}
