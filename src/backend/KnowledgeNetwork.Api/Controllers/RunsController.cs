using KnowledgeNetwork.Orchestration.Runs;
using Microsoft.AspNetCore.Mvc;

namespace KnowledgeNetwork.Api.Controllers;

/// <summary>
/// Serves the run board: what this machine has been asked to do, and how far each attempt got.
/// </summary>
/// <remarks>
/// The second of two boards, and deliberately not the same board. The GitHub project board holds
/// <em>decisions a person made</em> — what needs doing, and whether it is done. This holds
/// <em>facts about a process</em>, which mean nothing anywhere but here and are gone when the
/// application stops. They are never merged, so neither can drift from the other.
/// </remarks>
[ApiController]
[Route("api/[controller]")]
public class RunsController(IRunCoordinator runs) : ControllerBase
{
    /// <summary>Every run this process knows about, newest first.</summary>
    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<Run>), StatusCodes.Status200OK)]
    public ActionResult<IReadOnlyList<Run>> GetAll() => Ok(runs.All());

    /// <summary>One run in full.</summary>
    [HttpGet("{id}")]
    [ProducesResponseType(typeof(Run), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public ActionResult<Run> Get(string id) =>
        runs.Find(id) is { } run ? Ok(run) : NotFound(new { error = $"There is no run called '{id}'." });

    /// <summary>Starts a run against a card.</summary>
    /// <remarks>
    /// Returns as soon as the run exists, with every step drawn and the first one under way. It
    /// does not wait for the work, because the first copy of a large repository takes minutes and
    /// the board should show that happening rather than a blank page.
    /// </remarks>
    [HttpPost]
    [ProducesResponseType(typeof(Run), StatusCodes.Status202Accepted)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<Run>> Start(
        [FromBody] StartRunRequest request,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Repository))
        {
            return BadRequest(new { error = "A run needs a repository, as owner and name — for example 'alwaysmiddle/KnowledgeNetwork-Code'." });
        }

        // Anything else wrong with the name is caught by workspace provisioning, which already
        // explains itself in a sentence. Letting it fail there means the board shows the failure
        // rather than the browser swallowing it.
        var run = await runs.StartAsync(request, cancellationToken);

        return AcceptedAtAction(nameof(Get), new { id = run.Id }, run);
    }

    /// <summary>Forgets a run and deletes its working copy.</summary>
    [HttpDelete("{id}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Discard(string id, CancellationToken cancellationToken) =>
        await runs.DiscardAsync(id, cancellationToken)
            ? NoContent()
            : NotFound(new { error = $"There is no run called '{id}'." });
}
