using System.Text.Json.Nodes;

namespace KnowledgeNetworkCode.Orchestration.Agents;

/// <summary>
/// Turns one line of Claude Code's streamed JSON into this project's own events.
/// </summary>
/// <remarks>
/// <b>This is the only place in the codebase that knows a vendor's field names.</b> Everything
/// above it works in <see cref="AgentEvent"/>, which is what makes a second agent a new reader
/// here rather than a rewrite everywhere.
/// <para>
/// Written against a real run captured on 2026-09-08 from Claude Code 2.1.265 — the recording is
/// in the test project and every shape below appears in it. It is deliberately forgiving: an
/// unrecognised line produces no events rather than an exception, because a vendor adding a field
/// must never stop a run.
/// </para>
/// </remarks>
public static class AgentEventReader
{
    /// <summary>
    /// Fields of a tool call worth showing, best first. A shell command says more than the path it
    /// was run against, and a path says more than the rest of the arguments.
    /// </summary>
    private static readonly string[] InterestingInputs =
        ["command", "file_path", "path", "pattern", "url", "prompt"];

    /// <summary>
    /// The events one streamed line amounts to. Usually one; an assistant turn that talks and
    /// then calls two tools is three.
    /// </summary>
    public static IReadOnlyList<AgentEvent> Translate(JsonNode? line)
    {
        if (line is not JsonObject o)
        {
            return [];
        }

        return AgentJson.Text(o, "type") switch
        {
            "system" => System(o),
            "assistant" => Assistant(o),
            "user" => User(o),
            "result" => [Finished(o)],
            "rate_limit_event" => Allowance(o),

            // Token-by-token pieces, only present when partial messages are asked for. They exist
            // to make a live view type smoothly rather than to say anything a run did, so nothing
            // here turns them into events. The screen that wants them will read them itself.
            "stream_event" => [],

            _ => [],
        };
    }

    private static IReadOnlyList<AgentEvent> System(JsonObject o) => AgentJson.Text(o, "subtype") switch
    {
        "init" =>
        [
            new AgentRunStarted(
                AgentJson.Text(o, "model"),
                AgentJson.Text(o, "session_id"),
                (o["tools"] as JsonArray)?.Count ?? 0),
        ],

        // The central rule working as designed, not a fault. The message is already a sentence.
        "permission_denied" =>
        [
            new AgentRefused(
                AgentJson.Text(o, "message") ?? $"{AgentJson.Text(o, "tool_name") ?? "A tool"} was refused."),
        ],

        // "status" and "thinking_tokens" are housekeeping and say nothing a person wants.
        _ => [],
    };

    private static IReadOnlyList<AgentEvent> Assistant(JsonObject o)
    {
        var events = new List<AgentEvent>();

        foreach (var block in Blocks(o))
        {
            switch (AgentJson.Text(block, "type"))
            {
                case "text" when AgentJson.NotBlank(AgentJson.Text(block, "text")) is { } said:
                    events.Add(new AgentSaid(said));
                    break;

                // Arrives empty when the model is not exposing its reasoning, which is most of
                // the time. An empty thought is not a thought.
                case "thinking" when AgentJson.NotBlank(AgentJson.Text(block, "thinking")) is { } thought:
                    events.Add(new AgentThought(thought));
                    break;

                case "tool_use":
                    events.Add(new AgentUsedTool(
                        AgentJson.Text(block, "name") ?? "a tool",
                        AgentJson.DescribeInput(block["input"], InterestingInputs)));
                    break;
            }
        }

        return events;
    }

    private static IReadOnlyList<AgentEvent> User(JsonObject o)
    {
        var events = new List<AgentEvent>();

        foreach (var block in Blocks(o))
        {
            if (AgentJson.Text(block, "type") != "tool_result")
            {
                continue;
            }

            events.Add(new AgentToolReturned(
                AgentJson.Shorten(AgentJson.Flatten(block["content"])),
                block["is_error"] is JsonValue flag && flag.TryGetValue<bool>(out var failed) && failed));
        }

        return events;
    }

    /// <summary>
    /// How much of the account's allowance is gone, as two fractions.
    /// </summary>
    /// <remarks>
    /// The windows sit under <c>rate_limit_info.unifiedWindows</c>. The same object also carries
    /// <c>overageStatus</c>, which on this account reads "rejected" — the reason running out of
    /// allowance stops runs rather than starting to spend money.
    /// </remarks>
    private static IReadOnlyList<AgentEvent> Allowance(JsonObject o)
    {
        var windows = o["rate_limit_info"]?["unifiedWindows"];

        if (windows is null)
        {
            return [];
        }

        return [new AgentAllowance(Fraction(windows["five_hour"]), Fraction(windows["seven_day"]))];
    }

    private static AgentEvent Finished(JsonObject o)
    {
        var text = AgentJson.Text(o, "result") ?? "";
        var failed = o["is_error"] is JsonValue flag && flag.TryGetValue<bool>(out var value) && value;

        return new AgentRunFinished(
            failed ? Blame(o, text) : AgentOutcome.Succeeded,
            text,
            TimeSpan.FromMilliseconds(AgentJson.Number(o, "duration_ms") ?? 0),
            (int)(AgentJson.Number(o, "num_turns") ?? 0),
            AgentJson.Number(o, "total_cost_usd") is { } cost ? (decimal)cost : null,
            AgentJson.Text(o, "session_id"),
            Usage(o));
    }

    /// <summary>
    /// The top-level <c>usage</c> only: <c>modelUsage</c> also counts the helper model Claude Code
    /// calls on the side.
    /// </summary>
    private static AgentUsage? Usage(JsonObject o)
    {
        var usage = o["usage"] as JsonObject;
        var modelTime = AgentJson.Number(o, "duration_api_ms") is { } ms ? TimeSpan.FromMilliseconds(ms) : (TimeSpan?)null;

        if (usage is null && modelTime is null)
        {
            return null;
        }

        return new AgentUsage(
            Whole(usage, "input_tokens"),
            Whole(usage, "output_tokens"),
            Whole(usage, "cache_read_input_tokens"),
            Whole(usage, "cache_creation_input_tokens"),
            Whole(usage?["output_tokens_details"] as JsonObject, "thinking_tokens"),
            modelTime);
    }

    private static long? Whole(JsonObject? o, string key) =>
        o is not null && AgentJson.Number(o, key) is { } number ? (long)number : null;

    /// <summary>
    /// Why a failed run failed, in terms that matter to whoever is reading a board.
    /// </summary>
    /// <remarks>
    /// <b>Running out of allowance is not the card failing</b>, and reporting it as such would
    /// send someone looking for a bug in work that was going fine. The recognition below is the
    /// unproven part of this file: allowance exhaustion has never been observed here, so it is
    /// matched on the words the CLI is expected to use. Correct it the first time a real run
    /// stops this way rather than trusting it.
    /// </remarks>
    private static AgentOutcome Blame(JsonObject o, string text)
    {
        var reason = $"{AgentJson.Text(o, "subtype")} {AgentJson.Text(o, "stop_reason")} {AgentJson.Text(o, "terminal_reason")} {text}"
            .ToLowerInvariant();

        var soundsLikeAllowance =
            reason.Contains("usage limit")
            || reason.Contains("rate limit")
            || reason.Contains("rate_limit")
            || reason.Contains("quota");

        return soundsLikeAllowance ? AgentOutcome.OutOfAllowance : AgentOutcome.Failed;
    }

    private static IEnumerable<JsonObject> Blocks(JsonObject o) =>
        (o["message"]?["content"] as JsonArray)?.OfType<JsonObject>() ?? [];

    private static double? Fraction(JsonNode? window) =>
        window?["utilization"] is JsonValue value && value.TryGetValue<double>(out var used) ? used : null;
}
