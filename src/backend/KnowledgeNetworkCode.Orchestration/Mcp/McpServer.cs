using System.Text.Json.Nodes;
using KnowledgeNetworkCode.Capabilities;
using Microsoft.Extensions.Logging;

namespace KnowledgeNetworkCode.Orchestration.Mcp;

/// <summary>
/// The one MCP address an outside AI application or a chat's running turn calls the tool's commands
/// through, reached with a secret the person made or with the key of a chat's turn.
/// </summary>
/// <remarks>
/// One instance for the process, so a withdrawn secret stops every call at once. It offers only
/// Read commands, so nothing reached through this address changes a run, a card or the screen; a
/// few of those are offered only to the tool's own general chat. A command receives the caller as
/// built, so a held large answer is kept under the chat's id and found again on a later turn of the
/// same chat.
/// </remarks>
public sealed class McpServer
{
    private const string ServerName = "knowledge-network-code";

    private const string ServerVersion = "1";

    private readonly CommandCatalogue _catalogue;
    private readonly McpCallers _callers;
    private readonly ChatKeys? _chatKeys;
    private readonly ILogger<McpServer> _logger;
    private readonly IReadOnlyList<(CommandDescription Description, McpTool Tool)> _tools;

    public McpServer(
        CommandCatalogue catalogue,
        McpCallers callers,
        ILogger<McpServer> logger,
        ChatKeys? chatKeys = null)
    {
        _catalogue = catalogue;
        _callers = callers;
        _chatKeys = chatKeys;
        _logger = logger;
        _tools =
        [
            .. catalogue.Commands
                .Where(command => command.Group == CommandGroup.Read)
                .Select(command => (command, ToolOf(command))),
        ];
    }

    /// <summary>Answers one request, or refuses it before reading the body when the secret is not known.</summary>
    public Task<McpReply> AnswerAsync(
        string? authorization,
        McpRequest request,
        CancellationToken cancellationToken)
    {
        var secret = SecretOf(authorization);
        var made = _callers.Find(secret);
        Caller caller;
        OpenChatKey? chatKey = null;

        if (made is not null)
        {
            caller = new Caller(made.Id, made.Name);
        }
        else
        {
            chatKey = _chatKeys?.Find(secret);

            if (chatKey is null)
            {
                return Task.FromResult(new McpReply(401, null));
            }

            caller = chatKey.Caller;
        }

        return McpProtocol.AnswerAsync(
            request,
            ServerName,
            ServerVersion,
            OfferedTo(caller),
            (name, arguments, token) => CallAsync(caller, chatKey, name, arguments, token),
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
        Caller caller,
        OpenChatKey? chatKey,
        string name,
        JsonNode? arguments,
        CancellationToken cancellationToken)
    {
        if (!OfferedTo(caller).Any(tool => string.Equals(tool.Name, name, StringComparison.Ordinal)))
        {
            var missing = CommandAnswer.Refused(
                RefusalKind.NoSuchThing, $"There is no command called '{name}'.");

            Log(caller, "(unknown command)", missing.Refusal!.Kind);
            chatKey?.Record(new McpCallMade("(unknown command)", Refused: true));

            return new McpToolResult(missing.Json(), Refused: true);
        }

        var (inputs, refusal) = InputsOf(arguments);

        if (inputs is null)
        {
            var refused = CommandAnswer.Refused(RefusalKind.WrongInput, refusal!);

            Log(caller, name, refused.Refusal!.Kind);
            chatKey?.Record(new McpCallMade(name, Refused: true));

            return new McpToolResult(refused.Json(), Refused: true);
        }

        var answer = await _catalogue.RunAsync(name, inputs, caller, cancellationToken);

        Log(caller, name, answer.Refusal?.Kind);
        chatKey?.Record(new McpCallMade(name, answer.Refusal is not null));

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

    private void Log(Caller caller, string command, RefusalKind? refusal) =>
        _logger.LogInformation(
            "Caller {CallerId} ({CallerName}) called {Command}: {Outcome}",
            caller.Id,
            caller.Name,
            command,
            refusal is null ? "answered" : refusal.ToString());

    private IReadOnlyList<McpTool> OfferedTo(Caller caller) =>
        [.. _tools
            .Where(entry => entry.Description.IsOfferedTo(caller))
            .Select(entry => entry.Tool)];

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
