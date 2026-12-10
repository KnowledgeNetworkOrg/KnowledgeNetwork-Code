using KnowledgeNetworkCode.Capabilities;
using KnowledgeNetworkCode.Orchestration.Buttons;
using KnowledgeNetworkCode.Orchestration.Mcp;
using Microsoft.AspNetCore.Mvc;

namespace KnowledgeNetworkCode.Api.Controllers;

/// <summary>
/// The secrets the person made for outside AI applications, and the address those applications
/// reach the tool on.
/// </summary>
/// <remarks>
/// A secret leaves this page once, when it is made. The page shows it, the person copies it into
/// the application by hand, and the tool keeps only a fingerprint.
/// </remarks>
[ApiController]
[Route("api/mcp-callers")]
public class McpCallersController(
    McpCallers callers,
    HeldResults heldResults,
    ButtonServer buttons,
    ILogger<McpCallersController> logger) : ControllerBase
{
    [HttpGet]
    public IActionResult Get() =>
        Ok(new
        {
            address = buttons.EngineAddress is { } engine ? $"{engine}/mcp" : null,
            callers = callers.All.Select(caller => new { caller.Id, caller.Name, caller.MadeAt }),
        });

    [HttpPost]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public IActionResult Post([FromBody] McpCallerRequest request)
    {
        if (callers.WhyRefused(request.Name) is { } refusal)
        {
            return BadRequest(new { error = refusal });
        }

        try
        {
            var made = callers.Make(request.Name ?? "");

            return Ok(new
            {
                made.Caller.Id,
                made.Caller.Name,
                made.Caller.MadeAt,
                made.Secret,
            });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogError(ex, "Could not write the AI application secrets.");

            return StatusCode(
                StatusCodes.Status500InternalServerError,
                new { error = $"The secret could not be saved: {ex.Message}" });
        }
    }

    [HttpDelete("{id}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public IActionResult Delete(string id)
    {
        try
        {
            if (!callers.Withdraw(id))
            {
                return NotFound(new { error = "There is no AI application with that id." });
            }

            heldResults.ForgetCaller(id);

            return NoContent();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogError(ex, "Could not write the AI application secrets.");

            return StatusCode(
                StatusCodes.Status500InternalServerError,
                new { error = $"The secret could not be saved: {ex.Message}" });
        }
    }
}

/// <summary>The name a person typed for an AI application, as the page sends it.</summary>
public sealed record McpCallerRequest(string? Name);
