using KnowledgeNetwork.Orchestration.Board;
using KnowledgeNetwork.Orchestration.GitHub;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace KnowledgeNetwork.Api.Controllers;

/// <summary>
/// Serves the kanban board.
/// </summary>
/// <remarks>
/// The board is read straight from GitHub on every request. There is deliberately no local copy of
/// task state: GitHub owns it, so the board cannot go stale or need reconciling. Caching and
/// background refresh belong here later; correctness does not depend on them.
/// </remarks>
[ApiController]
[Route("api/[controller]")]
public class BoardController(
    IGitHubBoardClient boardClient,
    // A snapshot rather than IOptions: the board can be repointed from the settings page while
    // the tool is running, and a cached singleton would keep serving the old project.
    IOptionsSnapshot<BoardOptions> options,
    ILogger<BoardController> logger) : ControllerBase
{
    /// <summary>The configured project board, as columns of cards.</summary>
    [HttpGet]
    [ProducesResponseType(typeof(ProjectBoard), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status502BadGateway)]
    public async Task<ActionResult<ProjectBoard>> Get(CancellationToken cancellationToken)
    {
        var board = options.Value;

        try
        {
            return Ok(await boardClient.GetBoardAsync(board.Owner, board.ProjectNumber, cancellationToken));
        }
        catch (ProjectBoardNotFoundException ex)
        {
            return NotFound(new { error = ex.Message });
        }
        catch (GitHubCliException ex)
        {
            logger.LogError(ex, "Could not read the project board from GitHub.");

            // The failure is upstream of us — an unauthenticated CLI, a network problem, a bad
            // query — so report it as a gateway failure rather than an internal error.
            return StatusCode(StatusCodes.Status502BadGateway, new { error = ex.Message });
        }
    }

    /// <summary>Which board is configured, without contacting GitHub. Useful when the board fails to load.</summary>
    [HttpGet("config")]
    public ActionResult<object> GetConfig() => Ok(new
    {
        options.Value.Owner,
        options.Value.ProjectNumber,
    });
}
