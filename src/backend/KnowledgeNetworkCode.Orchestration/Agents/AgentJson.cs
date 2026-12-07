using System.Text.Json.Nodes;

namespace KnowledgeNetworkCode.Orchestration.Agents;

/// <summary>
/// The JSON reads both agent-event readers make: pulling a typed field out of a record, turning
/// content into one line, and naming the interesting part of a tool call.
/// </summary>
/// <remarks>
/// Shared because the two vendors' streams are read the same way in these places. A fix or a
/// missing edge belongs in one definition rather than two that have to be remembered together.
/// </remarks>
public static class AgentJson
{
    /// <summary>A field of a record as text, or null when it is absent or is not a string.</summary>
    public static string? Text(JsonObject? o, string key) =>
        o?[key] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    /// <summary>A field of a record as a number, or null when it is absent or is not a number.</summary>
    public static double? Number(JsonObject? o, string key) =>
        o?[key] is JsonValue value && value.TryGetValue<double>(out var number) ? number : null;

    /// <summary>Null for text that is absent or only whitespace, so a blank field never reads as a value.</summary>
    public static string? NotBlank(string? text) =>
        string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    /// <summary>The text on one line, cut to the board's own length.</summary>
    public static string Shorten(string text) => text.ReplaceLineEndings(" ").Trim().Shortened();

    /// <summary>
    /// A tool result's content as plain text. It arrives either as a string or as a list of
    /// blocks, depending on the tool.
    /// </summary>
    public static string Flatten(JsonNode? content) => content switch
    {
        JsonValue value => value.ToString(),
        JsonArray array => string.Join(
            " ",
            array.OfType<JsonObject>().Select(block => Text(block, "text") ?? "").Where(t => t.Length > 0)),
        _ => "",
    };

    /// <summary>
    /// The interesting part of a tool call, on one line. Falling back to the whole input keeps an
    /// unfamiliar tool legible instead of blank.
    /// </summary>
    /// <remarks>
    /// The keys are the caller's: each vendor names the same idea differently, so the reader that
    /// knows its own field names hands them over rather than this class guessing.
    /// </remarks>
    public static string DescribeInput(JsonNode? input, IReadOnlyList<string> keys)
    {
        if (input is not JsonObject fields)
        {
            return "";
        }

        foreach (var key in keys)
        {
            if (NotBlank(Text(fields, key)) is { } value)
            {
                return Shorten(value);
            }
        }

        return Shorten(fields.ToJsonString());
    }
}
