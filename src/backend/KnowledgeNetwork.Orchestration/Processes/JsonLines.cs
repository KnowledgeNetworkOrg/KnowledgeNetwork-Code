using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;

namespace KnowledgeNetwork.Orchestration.Processes;

/// <summary>One line of output that turned out to be a complete JSON value.</summary>
/// <remarks>
/// The raw text is kept alongside the parsed form. A log that can only show what parsing made of
/// a line cannot help anyone work out why parsing made the wrong thing of it.
/// </remarks>
public sealed record JsonOutputLine(string Text, JsonNode Json) : ProcessOutputLine(Text);

/// <summary>One line of output that was supposed to be JSON and was not.</summary>
/// <remarks>
/// <b>This is the stated behaviour for a line that does not parse: it is reported, never dropped.</b>
/// A dropped line is indistinguishable from a line that was never written, which would make a
/// truncated run look like a shorter one. Because this is still a
/// <see cref="ProcessOutputLine"/>, a caller that only handles lines gets the text anyway; a
/// caller that wants to know something went wrong matches on this type.
/// </remarks>
public sealed record MalformedOutputLine(string Text, string Reason) : ProcessOutputLine(Text);

/// <summary>
/// Turns a stream of output lines into a stream of parsed JSON values.
/// </summary>
/// <remarks>
/// Kept apart from the runner that produces the lines, so the runner stays a runner. What comes
/// out is still the same sequence of <see cref="ProcessEvent"/> — start, lines, standard error,
/// end — with each standard-output line replaced by a subtype saying what it turned out to be.
/// Everything else passes through untouched.
/// </remarks>
public static class JsonLines
{
    /// <summary>
    /// Parses each standard-output line as JSON, replacing it with
    /// <see cref="JsonOutputLine"/> or <see cref="MalformedOutputLine"/>.
    /// </summary>
    /// <param name="logger">
    /// Optional. Given one, a line that does not parse is complained about as well as reported,
    /// which is worth having the first time an agent's output shape changes underneath us.
    /// </param>
    /// <remarks>
    /// Parsing and handing on is all this does. Turning on token-by-token output roughly triples
    /// the number of events, so anything expensive per event — deciding what an event means, how
    /// to show it, whether to keep it — belongs above this, not in it.
    /// </remarks>
    public static async IAsyncEnumerable<ProcessEvent> AsJsonLines(
        this IAsyncEnumerable<ProcessEvent> events,
        ILogger? logger = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await foreach (var next in events.WithCancellation(cancellationToken))
        {
            // Already classified, or not a standard-output line at all. Standard error is left
            // alone deliberately: a program failing does not owe anyone valid JSON.
            if (next is not ProcessOutputLine line || next is JsonOutputLine or MalformedOutputLine)
            {
                yield return next;
                continue;
            }

            yield return Classify(line.Text, logger);
        }
    }

    private static ProcessOutputLine Classify(string text, ILogger? logger)
    {
        JsonNode? parsed;

        try
        {
            parsed = JsonNode.Parse(text);
        }
        catch (JsonException ex)
        {
            return Malformed(text, ex.Message, logger);
        }

        // Parsing succeeded and produced nothing: the line was the literal word "null", which is
        // valid JSON and cannot be an event.
        return parsed is null
            ? Malformed(text, "the line was the JSON value null, which carries no event.", logger)
            : new JsonOutputLine(text, parsed);
    }

    private static MalformedOutputLine Malformed(string text, string reason, ILogger? logger)
    {
        logger?.LogWarning(
            "A line of output was not valid JSON and is being passed on unparsed: {Reason} " +
            "The line began: {Beginning}",
            reason,
            text.Length <= 200 ? text : text[..200] + "…");

        return new MalformedOutputLine(text, reason);
    }
}
