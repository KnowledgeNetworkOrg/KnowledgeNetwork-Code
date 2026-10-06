using KnowledgeNetwork.Orchestration.Agents;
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
    IBoardStatusWriter boardWriter,
    IGitHubIssueReader issues,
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

    /// <summary>Archives a card, taking it off the board without touching its issue.</summary>
    /// <remarks>
    /// No cancellation token, as with the merge: a caller hanging up must not cancel a change
    /// GitHub may already have made.
    /// </remarks>
    [HttpPost("items/{itemId}/archive")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status502BadGateway)]
    public async Task<IActionResult> Archive(string itemId)
    {
        try
        {
            if (!await boardWriter.ArchiveAsync(itemId))
            {
                return NotFound(new
                {
                    error = "Nothing was archived: no card was named, or the configured project has no Status field.",
                });
            }
        }
        catch (ProjectBoardNotFoundException ex)
        {
            return NotFound(new { error = ex.Message });
        }
        catch (GitHubCliException ex)
        {
            logger.LogError(ex, "Could not archive card {ItemId} on the project board.", itemId);

            // The failure is upstream of us — an unauthenticated CLI, a network problem, a bad
            // query — so report it as a gateway failure rather than an internal error.
            return StatusCode(StatusCodes.Status502BadGateway, new { error = ex.Message });
        }

        return NoContent();
    }

    /// <summary>The text of one issue, for the card opened from the board.</summary>
    /// <remarks>
    /// Asked for one issue at a time, when a person opens its card: the board query carries no
    /// bodies, as <see cref="IGitHubIssueReader"/> says, and a hundred cards would cost a hundred.
    /// </remarks>
    [HttpGet("issues/{owner}/{name}/{number:int}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status502BadGateway)]
    public async Task<ActionResult<object>> GetIssueBody(
        string owner,
        string name,
        int number,
        CancellationToken cancellationToken)
    {
        try
        {
            return Ok(new { body = await issues.ReadBodyAsync($"{owner}/{name}", number, cancellationToken) });
        }
        catch (GitHubCliException ex)
        {
            // Signed out, offline, or no such issue: GitHub's own sentence says which, so the card
            // says it too rather than a bare "could not read".
            logger.LogWarning(ex, "Could not read the text of {Owner}/{Name}#{Number}", owner, name, number);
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
