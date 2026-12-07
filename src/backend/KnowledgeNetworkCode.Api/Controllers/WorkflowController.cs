using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using Microsoft.AspNetCore.Mvc;

namespace KnowledgeNetworkCode.Api.Controllers;

/// <summary>
/// The steps a new run would carry at this moment: what ▶ start would run, in order.
/// </summary>
/// <remarks>
/// Read from the injected <see cref="IWorkflowSource"/> rather than a copy of the built-in list, so
/// the preview a card with no run draws is the same list a start would copy, read as holding the
/// review block as a start reads it.
/// </remarks>
[ApiController]
[Route("api/[controller]")]
public class WorkflowController(IWorkflowSource workflow) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<WorkflowStep>), StatusCodes.Status200OK)]
    public ActionResult<IReadOnlyList<WorkflowStep>> Get() => Ok(Workflow.WithReviewBlock(workflow.Steps()));
}
