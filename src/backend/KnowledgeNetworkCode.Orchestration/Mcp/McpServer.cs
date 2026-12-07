using System.Text.Json.Nodes;
using KnowledgeNetworkCode.Capabilities;
using Microsoft.Extensions.Logging;

namespace KnowledgeNetworkCode.Orchestration.Mcp;

/// <summary>
/// The one MCP address an outside AI application calls the tool's commands through, reached only
/// with a secret the person made.
/// </summary>
/// <remarks>
/// One instance for the process, so a withdrawn secret stops every call at once. It offers only
/// Read commands, so nothing reached through this address changes a run, a card or the screen.
/// </remarks>
public sealed class McpServer
{
    private const string ServerName = "knowledge-network-code";

    private const string ServerVersion = "1";

    private readonly CommandCatalogue _catalogue;
    private readonly McpCallers _callers;
    private readonly ILogger<McpServer> _logger;
    private readonly IReadOnlyList<McpTool> _offered;

    public McpServer(CommandCatalogue catalogue, McpCallers callers, ILogger<McpServer> logger)
    {
        _catalogue = catalogue;
        _callers = callers;
        _logger = logger;
        _offered =
        [
            .. catalogue.Commands
                .Where(command => command.Group == CommandGroup.Read)
                .Select(ToolOf),
        ];
    }

    /// <summary>Answers one request, or refuses it before reading the body when the secret is not known.</summary>
    public Task<McpReply> AnswerAsync(
        string? authorization,
        McpRequest request,
        CancellationToken cancellationToken)
    {
        var caller = _callers.Find(SecretOf(authorization));

        if (caller is null)
        {
            return Task.FromResult(new McpReply(401, null));
        }

        return McpProtocol.AnswerAsync(
            request,
            ServerName,
            ServerVersion,
            _offered,
            (name, arguments, token) => CallAsync(caller, name, arguments, token),
            cancellationToken);
    }

    /// <summary>The secret a <c>Bearer</c> header carries, or null when it carries none.</summary>
    private static string? SecretOf(string? authorization)
    {
        var trimmed = authorization?.Trim();

        if (trimmed is null
            || !trimmed.StartsWith("Bearer", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var rest = trimmed["Bearer".Length..];

        if (rest.Length == 0 || rest[0] != ' ')
        {
            return null;
        }

        var secret = rest.TrimStart(' ');

        return secret.Length == 0 ? null : secret;
    }

    private async Task<McpToolResult> CallAsync(
        McpCaller caller,
        string name,
        JsonNode? arguments,
        CancellationToken cancellationToken)
    {
        if (!_offered.Any(tool => string.Equals(tool.Name, name, StringComparison.Ordinal)))
        {
            var missing = CommandAnswer.Refused(
                RefusalKind.NoSuchThing, $"There is no command called '{name}'.");

            Log(caller, "(unknown command)", missing.Refusal!.Kind);

            return new McpToolResult(missing.Json(), Refused: true);
        }

        var (inputs, refusal) = InputsOf(arguments);

        if (inputs is null)
        {
            var refused = CommandAnswer.Refused(RefusalKind.WrongInput, refusal!);

            Log(caller, name, refused.Refusal!.Kind);

            return new McpToolResult(refused.Json(), Refused: true);
        }

        var answer = await _catalogue.RunAsync(
            name, inputs, new Caller(caller.Id, caller.Name), cancellationToken);

        Log(caller, name, answer.Refusal?.Kind);

        return new McpToolResult(answer.Json(), Refused: answer.Refusal is not null);
    }

    private static (IReadOnlyDictionary<string, string>? Inputs, string? Refusal) InputsOf(JsonNode? arguments)
    {
        if (arguments is null)
        {
            return (new Dictionary<string, string>(StringComparer.Ordinal), null);
        }

        if (arguments is not JsonObject fields)
        {
            return (null, "The inputs must be named fields.");
        }

        var inputs = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var (input, value) in fields)
        {
            if (value is not JsonValue text || !text.TryGetValue<string>(out var written))
            {
                return (null, $"The input '{input}' must be text.");
            }

            inputs[input] = written;
        }

        return (inputs, null);
    }

    private void Log(McpCaller caller, string command, RefusalKind? refusal) =>
        _logger.LogInformation(
            "Caller {CallerId} ({CallerName}) called {Command}: {Outcome}",
            caller.Id,
            caller.Name,
            command,
            refusal is null ? "answered" : refusal.ToString());

    private static McpTool ToolOf(CommandDescription command)
    {
        var properties = new JsonObject();

        foreach (var input in command.Inputs)
        {
            properties[input.Name] = new JsonObject
            {
                ["type"] = "string",
                ["description"] = input.Description,
            };
        }

        var schema = new JsonObject
        {
            ["type"] = "object",
            ["properties"] = properties,
            ["required"] = new JsonArray(
                [.. command.Inputs.Where(input => input.Required).Select(input => (JsonNode)input.Name)]),
            ["additionalProperties"] = false,
        };

        return new McpTool(command.Name, command.Description, schema.ToJsonString());
    }
}
