using KnowledgeNetworkCode.Orchestration.Mcp;
using Microsoft.AspNetCore.Mvc;

namespace KnowledgeNetworkCode.Api.Controllers;

/// <summary>
/// Serves the tool's commands over MCP's JSON-RPC to an outside AI application that holds a secret.
/// </summary>
/// <remarks>
/// Deliberately not under <c>api/</c>: an AI application reaches this address, not the board page.
/// </remarks>
[ApiController]
[Route("mcp")]
public class McpController(McpServer server) : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> Post(CancellationToken cancellationToken)
    {
        using var reader = new StreamReader(Request.Body);
        var body = await reader.ReadToEndAsync(cancellationToken);

        string? Header(string name) =>
            Request.Headers.TryGetValue(name, out var values) ? values.ToString() : null;

        var reply = await server.AnswerAsync(
            Header("Authorization"),
            new McpRequest(
                body,
                Header("MCP-Protocol-Version"),
                Header("Mcp-Method"),
                Header("Mcp-Name")),
            cancellationToken);

        if (reply.Status == StatusCodes.Status401Unauthorized)
        {
            Response.Headers["WWW-Authenticate"] = "Bearer";
        }

        return reply.Body is null
            ? StatusCode(reply.Status)
            : new ContentResult
            {
                StatusCode = reply.Status,
                Content = reply.Body,
                ContentType = "application/json",
            };
    }

    /// <summary>No event stream is offered; an AI application calls and reads each answer.</summary>
    [HttpGet]
    public IActionResult Get() => StatusCode(StatusCodes.Status405MethodNotAllowed);

    /// <summary>No session is offered, so there is nothing to end.</summary>
    [HttpDelete]
    public IActionResult Delete() => StatusCode(StatusCodes.Status405MethodNotAllowed);
}
