using KnowledgeNetworkCode.Orchestration.Agents;
using Microsoft.AspNetCore.Mvc;

namespace KnowledgeNetworkCode.Api.Controllers;

/// <summary>
/// The agents this tool can run, and the models each one offers.
/// </summary>
/// <remarks>
/// Asked of the agents on every request rather than remembered, so the answer is true of the
/// providers set up at that moment. An agent that cannot be asked is still listed, as unavailable,
/// so this never fails on one agent's account.
/// </remarks>
[ApiController]
[Route("api/[controller]")]
public class AgentsController(IAgentModels agents) : ControllerBase
{
    /// <summary>One entry per agent the tool supports.</summary>
    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<AgentEntry>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<AgentEntry>>> Get(CancellationToken cancellationToken)
        => Ok(await agents.ListAsync(cancellationToken));
}
