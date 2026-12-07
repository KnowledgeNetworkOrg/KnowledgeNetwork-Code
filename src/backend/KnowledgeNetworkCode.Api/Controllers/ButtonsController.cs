using KnowledgeNetworkCode.Orchestration.Buttons;
using KnowledgeNetworkCode.Orchestration.Mcp;
using Microsoft.AspNetCore.Mvc;

namespace KnowledgeNetworkCode.Api.Controllers;

/// <summary>
/// Serves a step's buttons to its agent over MCP's JSON-RPC.
/// </summary>
/// <remarks>
/// Deliberately not under <c>api/</c>: the agent reaches this address, not the board page.
/// </remarks>
[ApiController]
[Route("buttons/{token}/mcp")]
public class ButtonsController(ButtonServer buttons) : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> Post(string token, CancellationToken cancellationToken)
    {
        using var reader = new StreamReader(Request.Body);
        var body = await reader.ReadToEndAsync(cancellationToken);

        string? Header(string name) =>
            Request.Headers.TryGetValue(name, out var values) ? values.ToString() : null;

        var reply = buttons.Answer(token, new McpRequest(
            body,
            Header("MCP-Protocol-Version"),
            Header("Mcp-Method"),
            Header("Mcp-Name")));

        return reply.Body is null
            ? StatusCode(reply.Status)
            : new ContentResult
            {
                StatusCode = reply.Status,
                Content = reply.Body,
                ContentType = "application/json",
            };
    }

    /// <summary>No event stream is offered; both agents carry on without one.</summary>
    [HttpGet]
    public IActionResult Get() => StatusCode(StatusCodes.Status405MethodNotAllowed);

    /// <summary>An agent ending its session.</summary>
    [HttpDelete]
    public IActionResult Delete() => Ok();
}
