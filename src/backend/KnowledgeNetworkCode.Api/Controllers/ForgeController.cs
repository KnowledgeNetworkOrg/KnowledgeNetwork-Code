using KnowledgeNetworkCode.Orchestration.GitHub;
using Microsoft.AspNetCore.Mvc;

namespace KnowledgeNetworkCode.Api.Controllers;

/// <summary>The person this computer is signed in to GitHub as, for the board's own questions.</summary>
[ApiController]
[Route("api/[controller]")]
public class ForgeController(IForgeSignIn signIn, ILogger<ForgeController> logger) : ControllerBase
{
    [HttpGet("sign-in")]
    [ProducesResponseType(typeof(SignInReply), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status502BadGateway)]
    public async Task<ActionResult<SignInReply>> GetSignIn(CancellationToken cancellationToken)
    {
        try
        {
            return Ok(new SignInReply(await signIn.LoginAsync(cancellationToken)));
        }
        catch (GitHubCliException ex)
        {
            logger.LogWarning(ex, "Could not read the GitHub login.");

            return StatusCode(
                StatusCodes.Status502BadGateway,
                new { error = "The tool could not read your GitHub login." });
        }
    }

    public sealed record SignInReply(string Login);
}
