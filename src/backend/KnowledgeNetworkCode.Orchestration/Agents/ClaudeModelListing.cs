using System.Text.Json.Nodes;

namespace KnowledgeNetworkCode.Orchestration.Agents;

/// <summary>Reads the models out of Claude Code's answer to the listing request.</summary>
internal static class ClaudeModelListing
{
    private const string RequestId = "kncode-models";

    private const string DefaultValue = "default";

    /// <summary>
    /// The models from a successful answer, in Claude Code's order, or null when the line is not
    /// the answer or carries nothing a chooser can use.
    /// </summary>
    internal static IReadOnlyList<AgentModelDetail>? Read(JsonNode? line)
    {
        if (line is not JsonObject record
            || !IsResponse(record)
            || record["response"] is not JsonObject response
            || AgentJson.Text(response, "subtype") != "success"
            || response["response"] is not JsonObject answer
            || answer["models"] is not JsonArray models)
        {
            return null;
        }

        var details = new List<AgentModelDetail>();

        foreach (var node in models)
        {
            if (node is not JsonObject model)
            {
                continue;
            }

            var value = AgentJson.NotBlank(AgentJson.Text(model, "value"));

            if (value is null
                || string.Equals(value, DefaultValue, StringComparison.OrdinalIgnoreCase)
                || details.Any(detail => string.Equals(detail.Value, value, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            details.Add(new AgentModelDetail
            {
                Value = value,
                DisplayName = AgentJson.Text(model, "displayName") ?? "",
                Description = AgentJson.Text(model, "description") ?? "",
                ResolvedModel = AgentJson.Text(model, "resolvedModel") ?? "",
            });
        }

        return details.Count == 0 ? null : details;
    }

    /// <summary>Whether the line is a control response to this listing's request, usable or not.</summary>
    internal static bool IsResponse(JsonNode? line) =>
        IsControlResponse(line)
        && line is JsonObject record
        && record["response"] is JsonObject response
        && AgentJson.Text(response, "request_id") == RequestId;

    /// <summary>Whether the line is any control response, whoever asked and whatever it says.</summary>
    internal static bool IsControlResponse(JsonNode? line) =>
        line is JsonObject record && AgentJson.Text(record, "type") == "control_response";
}
