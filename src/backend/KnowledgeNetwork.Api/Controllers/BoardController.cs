using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Board;
using KnowledgeNetwork.Orchestration.GitHub;
using KnowledgeNetwork.Orchestration.Runs.PullRequestText;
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
    IPullRequestRunReader pullRequestRuns,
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
    public async Task<ActionResult<ProjectBoard>> Get(
        [FromQuery] string? project,
        CancellationToken cancellationToken)
    {
        var board = options.Value;

        try
        {
            var location = string.IsNullOrWhiteSpace(project)
                ? new ProjectLocation(board.Owner, board.ProjectNumber)
                : await boardClient.ResolveProjectAsync(project, cancellationToken);

            var drawn = await boardClient.GetBoardAsync(location.Owner, location.Number, cancellationToken);

            // Only the configured board's cards offer a run, since a run moves its card there.
            // Removed when runs follow their own board (#539).
            return Ok(drawn with
            {
                Configured = location.Number == board.ProjectNumber
                    && string.Equals(location.Owner, board.Owner, StringComparison.OrdinalIgnoreCase),
            });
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

    /// <summary>
    /// The project's archived items, read when the Done column's search opens so it can reach what
    /// the board no longer shows. Never read with the board: it is asked for only then.
    /// </summary>
    [HttpGet("archived")]
    [ProducesResponseType(typeof(IReadOnlyList<ArchivedItem>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status502BadGateway)]
    public async Task<ActionResult<IReadOnlyList<ArchivedItem>>> GetArchived(
        [FromQuery] string? project,
        CancellationToken cancellationToken)
    {
        var board = options.Value;

        try
        {
            return Ok(string.IsNullOrWhiteSpace(project)
                ? await boardClient.GetArchivedItemsAsync(board.Owner, board.ProjectNumber, cancellationToken)
                : await boardClient.GetArchivedItemsAsync(project, cancellationToken));
        }
        catch (ProjectBoardNotFoundException ex)
        {
            return NotFound(new { error = ex.Message });
        }
        catch (GitHubCliException ex)
        {
            logger.LogError(ex, "Could not read the archived items from GitHub.");

            return StatusCode(StatusCodes.Status502BadGateway, new { error = ex.Message });
        }
    }

    /// <summary>Archives a card, taking it off the board without touching its issue.</summary>
    /// <remarks>
    /// No cancellation token, as with the merge: a caller hanging up must not cancel a change
    /// GitHub may already have made. The card is named in a JSON body, here and in the close and the
    /// reopen, for the reason <see cref="BoardItemRequest"/> gives.
    /// </remarks>
    [HttpPost("archive")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status502BadGateway)]
    public async Task<IActionResult> Archive(
        [FromBody] BoardItemRequest request,
        [FromQuery] string? project)
    {
        var itemId = request.ItemId;

        if (string.IsNullOrWhiteSpace(itemId))
        {
            return BadRequest(new { error = "Nothing was archived: no card was named." });
        }

        try
        {
            if (!await boardWriter.ArchiveAsync(itemId, projectId: project))
            {
                return NotFound(new { error = "Nothing was archived: the configured project has no Status field." });
            }
        }
        catch (BoardCardNotFoundException)
        {
            return NotFound(new { error = "Nothing was archived: that card is no longer on the board." });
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

    /// <summary>Moves a card to a column, and to a place in it, because a person dropped it there.</summary>
    /// <remarks>
    /// No cancellation token, as with the archive: a caller hanging up must not cancel a change
    /// GitHub may already have made.
    /// </remarks>
    [HttpPost("items/{itemId}/move")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status502BadGateway)]
    public async Task<IActionResult> Move(
        string itemId,
        [FromBody] MoveCardRequest request,
        [FromQuery] string? project)
    {
        if (request.Status is not null && string.IsNullOrWhiteSpace(request.Status))
        {
            return BadRequest(new { error = "Nothing was moved: the column's name was blank." });
        }

        try
        {
            if (!await boardWriter.MoveAsync(itemId, request.Status, request.After, projectId: project))
            {
                return NotFound(new
                {
                    error = "Nothing was moved: that column is no longer a Status option on GitHub, "
                            + "or the configured project has no Status field.",
                });
            }
        }
        catch (BoardCardNotFoundException ex) when (ex.IsAfterCard)
        {
            // The card itself is there; the board changed under the drop, and a fresh one settles it.
            return Conflict(new { error = "Nothing was moved: the card it was dropped after is no longer on the board." });
        }
        catch (BoardCardNotFoundException)
        {
            return NotFound(new { error = "Nothing was moved: that card is no longer on the board." });
        }
        catch (ProjectBoardNotFoundException ex)
        {
            return NotFound(new { error = ex.Message });
        }
        catch (GitHubCliException ex)
        {
            logger.LogError(ex, "Could not move card {ItemId} on the project board.", itemId);

            return StatusCode(StatusCodes.Status502BadGateway, new { error = ex.Message });
        }

        return NoContent();
    }

    /// <summary>Closes the issue behind a card.</summary>
    [HttpPost("close")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status502BadGateway)]
    public async Task<IActionResult> CloseIssue(
        [FromBody] BoardItemRequest request,
        [FromQuery] string? project)
    {
        var itemId = request.ItemId;

        if (string.IsNullOrWhiteSpace(itemId))
        {
            return BadRequest(new { error = "Nothing was closed: no card was named." });
        }

        try
        {
            if (!await boardWriter.CloseIssueAsync(itemId, projectId: project))
            {
                return NotFound(new
                {
                    error = "Nothing was closed: that card is not an issue on this board, "
                            + "or the configured project has no Status field.",
                });
            }
        }
        catch (BoardCardNotFoundException)
        {
            return NotFound(new { error = "Nothing was closed: that card is no longer on the board." });
        }
        catch (ProjectBoardNotFoundException ex)
        {
            return NotFound(new { error = ex.Message });
        }
        catch (GitHubCliException ex)
        {
            logger.LogError(ex, "Could not close the issue behind card {ItemId} on GitHub.", itemId);

            return StatusCode(StatusCodes.Status502BadGateway, new { error = ex.Message });
        }

        return NoContent();
    }

    /// <summary>Reopens the issue behind a card.</summary>
    [HttpPost("reopen")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status502BadGateway)]
    public async Task<IActionResult> ReopenIssue(
        [FromBody] BoardItemRequest request,
        [FromQuery] string? project)
    {
        var itemId = request.ItemId;

        if (string.IsNullOrWhiteSpace(itemId))
        {
            return BadRequest(new { error = "Nothing was reopened: no card was named." });
        }

        try
        {
            if (!await boardWriter.ReopenIssueAsync(itemId, projectId: project))
            {
                return NotFound(new
                {
                    error = "Nothing was reopened: that card is not an issue on this board, "
                            + "or the configured project has no Status field.",
                });
            }
        }
        catch (BoardCardNotFoundException)
        {
            return NotFound(new { error = "Nothing was reopened: that card is no longer on the board." });
        }
        catch (ProjectBoardNotFoundException ex)
        {
            return NotFound(new { error = ex.Message });
        }
        catch (GitHubCliException ex)
        {
            logger.LogError(ex, "Could not reopen the issue behind card {ItemId} on GitHub.", itemId);

            return StatusCode(StatusCodes.Status502BadGateway, new { error = ex.Message });
        }

        return NoContent();
    }

    /// <summary>The text of one issue, and what GitHub says about it, for the card opened from the board.</summary>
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
            return Ok(await issues.ReadCardAsync($"{owner}/{name}", number, cancellationToken));
        }
        catch (GitHubCliException ex)
        {
            // Signed out, offline, or no such issue: GitHub's own sentence says which, so the card
            // says it too rather than a bare "could not read".
            logger.LogWarning(ex, "Could not read the text of {Owner}/{Name}#{Number}", owner, name, number);
            return StatusCode(StatusCodes.Status502BadGateway, new { error = ex.Message });
        }
    }

    /// <summary>
    /// The run a done card's pull request carries, for a computer with no record of the run.
    /// </summary>
    /// <remarks>
    /// No block, or a version this reader does not know, is no content: the card draws its own stop alone.
    /// </remarks>
    [HttpGet("cards/{owner}/{name}/{number:int}/pull-request-run")]
    [ProducesResponseType(typeof(RunBlock), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status502BadGateway)]
    public async Task<IActionResult> GetPullRequestRun(
        string owner,
        string name,
        int number,
        CancellationToken cancellationToken)
    {
        try
        {
            return await pullRequestRuns.ReadAsync($"{owner}/{name}", number, cancellationToken) is { } block
                ? Ok(block)
                : NoContent();
        }
        catch (GitHubCliException ex)
        {
            logger.LogWarning(ex, "Could not read the run block for {Owner}/{Name}#{Number}", owner, name, number);
            return StatusCode(StatusCodes.Status502BadGateway, new { error = ex.Message });
        }
    }

    /// <summary>Every project the app can show: the configured owner's and the viewer's.</summary>
    [HttpGet("projects")]
    [ProducesResponseType(typeof(IReadOnlyList<ProjectSummary>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status502BadGateway)]
    public async Task<ActionResult<IReadOnlyList<ProjectSummary>>> GetProjects(CancellationToken cancellationToken)
    {
        try
        {
            return Ok(await boardClient.GetProjectsAsync(options.Value.Owner, cancellationToken));
        }
        catch (GitHubCliException ex)
        {
            logger.LogError(ex, "Could not read the project boards from GitHub.");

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
