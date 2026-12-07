using KnowledgeNetworkCode.Orchestration.GitHub;
using KnowledgeNetworkCode.Orchestration.Profiles;
using KnowledgeNetworkCode.Orchestration.Settings;
using Microsoft.AspNetCore.Mvc;

namespace KnowledgeNetworkCode.Api.Controllers;

/// <summary>
/// The person's own run profiles: how a run goes, kept on this computer, one of them marked as the
/// default for every run that names no other.
/// </summary>
/// <remarks>
/// They are written in the user file and nowhere else. A team's profile is read here only to be
/// copied; it is changed by a pull request.
/// </remarks>
[ApiController]
[Route("api/run-profiles")]
public class RunProfilesController(
    IRunProfileStore store,
    IListedProjects projects,
    ProjectProfileReader profileReader,
    ProfileLookup lookup,
    ILogger<RunProfilesController> logger) : ControllerBase
{
    /// <summary>The person's own profiles, and with a board, that project's team profile names.</summary>
    [HttpGet]
    [ProducesResponseType(typeof(RunProfilesView), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<RunProfilesView>> Get(
        [FromQuery] string? boardOwner,
        [FromQuery] int? boardNumber,
        CancellationToken cancellationToken)
    {
        var own = store.Read();

        if (string.IsNullOrWhiteSpace(boardOwner) || boardNumber is not { } number)
        {
            return Ok(ViewOf(own));
        }

        var project = projects.Find(boardOwner, number);

        if (project is null)
        {
            return NotFound(NoProject(boardOwner, number));
        }

        var repository = await projects.RepositoryAsync(project, cancellationToken);

        if (repository.Repository is null)
        {
            return Ok(ViewOf(own, [], repository.Problem));
        }

        try
        {
            return Ok(ViewOf(own, await profileReader.NamesAsync(project, repository, cancellationToken)));
        }
        catch (Exception ex) when (ex is GitHubCliException or ArgumentException)
        {
            logger.LogWarning(ex, "Could not read the team profiles of {Repository}.", repository.Repository);

            return Ok(ViewOf(own, [], ex.Message));
        }
    }

    /// <summary>One team profile's values, for copying into a profile of the person's own.</summary>
    [HttpGet("team/{name}")]
    [ProducesResponseType(typeof(RunProfileValues), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status502BadGateway)]
    public async Task<ActionResult<RunProfileValues>> GetTeam(
        string name,
        [FromQuery] string? boardOwner,
        [FromQuery] int? boardNumber,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(boardOwner) || boardNumber is not { } number)
        {
            return BadRequest(new { error = "A team profile is read for one project, so the request must name its board." });
        }

        var project = projects.Find(boardOwner, number);

        if (project is null)
        {
            return NotFound(NoProject(boardOwner, number));
        }

        var repository = await projects.RepositoryAsync(project, cancellationToken);

        if (repository.Repository is null)
        {
            return BadRequest(new { error = repository.Problem });
        }

        try
        {
            var found = await lookup.FindAsync(
                [new ProfileSource(repository.Repository, project.Branch)],
                [name.Trim()],
                cancellationToken);

            return found is null
                ? NotFound(new { error = $"There is no profile '{name.Trim()}' in {repository.Repository} on GitHub." })
                : Ok(ValuesOf(found.Values));
        }
        catch (GitHubCliException ex)
        {
            logger.LogWarning(ex, "Could not read a team profile of {Repository}.", repository.Repository);

            return StatusCode(StatusCodes.Status502BadGateway, new { error = ex.Message });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    /// <summary>Makes a profile, or replaces the values of the one with that name.</summary>
    [HttpPut("{name}")]
    [ProducesResponseType(typeof(RunProfilesView), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public Task<ActionResult<RunProfilesView>> Put(
        string name,
        [FromBody] RunProfileValues values,
        CancellationToken cancellationToken) =>
        ChangedAsync(() => store.SaveProfileAsync(name, values.ToValues(), cancellationToken));

    /// <summary>Gives a profile another name; the default and each project's pick follow it.</summary>
    [HttpPost("{name}/rename")]
    [ProducesResponseType(typeof(RunProfilesView), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public Task<ActionResult<RunProfilesView>> Rename(
        string name,
        [FromBody] RenameRunProfileRequest request,
        CancellationToken cancellationToken) =>
        ChangedAsync(() => store.RenameAsync(name, request.NewName ?? "", cancellationToken));

    /// <summary>Deletes a profile; the default and each project's pick of it are cleared.</summary>
    [HttpDelete("{name}")]
    [ProducesResponseType(typeof(RunProfilesView), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public Task<ActionResult<RunProfilesView>> Delete(string name, CancellationToken cancellationToken) =>
        ChangedAsync(() => store.DeleteAsync(
            name,
            (project, token) => TeamHasAsync(project, name, token),
            cancellationToken));

    /// <summary>Marks the profile every run that names no other uses; a null name clears it.</summary>
    [HttpPut("default")]
    [ProducesResponseType(typeof(RunProfilesView), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public Task<ActionResult<RunProfilesView>> SetDefault(
        [FromBody] SetDefaultRunProfileRequest request,
        CancellationToken cancellationToken) =>
        ChangedAsync(() => store.SetDefaultAsync(request.Name, cancellationToken));

    private async Task<ActionResult<RunProfilesView>> ChangedAsync(Func<Task> change)
    {
        try
        {
            await change();

            return Ok(ViewOf(store.Read()));
        }
        catch (RunProfileMissingException ex)
        {
            return NotFound(new { error = ex.Message });
        }
        catch (RunProfileNameTakenException ex)
        {
            return Conflict(new { error = ex.Message });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
        catch (SettingsWriteException ex)
        {
            logger.LogError(ex, "Could not write {Path}.", ex.FilePath);

            return StatusCode(
                StatusCodes.Status500InternalServerError,
                new { error = $"Could not write {ex.FilePath}. {ex.Message}" });
        }
    }

    // A pick that cannot be checked is left as it is: it names the team's profile if the team has one.
    private async Task<bool> TeamHasAsync(ListedProject project, string name, CancellationToken cancellationToken)
    {
        try
        {
            var repository = await projects.RepositoryAsync(project, cancellationToken);
            var names = await profileReader.NamesAsync(project, repository, cancellationToken);

            return names.Contains(name.Trim(), StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is GitHubCliException or ArgumentException)
        {
            logger.LogWarning(ex, "Could not read the team profiles of {Path}, so its pick of {Profile} stays.", project.Path, name);

            return true;
        }
    }

    private static object NoProject(string owner, int number) =>
        new { error = $"There is no project {owner.Trim()} #{number} on this computer." };

    private static RunProfilesView ViewOf(
        OwnRunProfiles own,
        IReadOnlyList<string>? team = null,
        string? teamProblem = null)
    {
        var marked = own.Default?.Name;

        return new RunProfilesView(
            [.. own.Profiles.Select(profile => new RunProfileView(
                profile.Name,
                marked is not null && string.Equals(profile.Name, marked, StringComparison.OrdinalIgnoreCase),
                ValuesOf(profile.Values)))],
            marked,
            own.Problem,
            team,
            teamProblem);
    }

    private static RunProfileValues ValuesOf(HowARunGoes values) => new()
    {
        Writer = RoleOf(values.Writer),
        Reviewer = RoleOf(values.Reviewer),
        SecondReviewer = RoleOf(values.SecondReviewer),
        Judge = RoleOf(values.Judge),
        Level = values.Level,
        ReviewRounds = values.ReviewRounds,
        CheckFixes = values.CheckFixes,
        ConflictRounds = values.ConflictRounds,
    };

    private static RunProfileRole? RoleOf(RolePick? pick) =>
        pick is null ? null : new RunProfileRole { Agent = pick.Agent, Model = pick.Model, Effort = pick.Effort };
}

/// <summary>One role's agent, model and effort in a profile.</summary>
public sealed record RunProfileRole
{
    public string? Agent { get; init; }

    public string? Model { get; init; }

    public string? Effort { get; init; }

    internal RolePick? ToPick() =>
        string.IsNullOrWhiteSpace(Agent)
            ? null
            : new RolePick { Agent = Agent.Trim(), Model = Model, Effort = Effort };
}

/// <summary>A profile's values, in a request and in an answer. A value left out is not set.</summary>
public sealed record RunProfileValues
{
    public RunProfileRole? Writer { get; init; }

    public RunProfileRole? Reviewer { get; init; }

    public RunProfileRole? SecondReviewer { get; init; }

    public RunProfileRole? Judge { get; init; }

    public string? Level { get; init; }

    public int? ReviewRounds { get; init; }

    public int? CheckFixes { get; init; }

    public int? ConflictRounds { get; init; }

    internal HowARunGoes ToValues() => new()
    {
        Writer = Writer?.ToPick(),
        Reviewer = Reviewer?.ToPick(),
        SecondReviewer = SecondReviewer?.ToPick(),
        Judge = Judge?.ToPick(),
        Level = string.IsNullOrWhiteSpace(Level) ? null : Level.Trim(),
        ReviewRounds = ReviewRounds,
        CheckFixes = CheckFixes,
        ConflictRounds = ConflictRounds,
    };
}

/// <summary>One of the person's own profiles.</summary>
public sealed record RunProfileView(string Name, bool IsDefault, RunProfileValues Values);

/// <summary>
/// The person's own profiles, and the team's profile names when a board was asked. <c>Team</c> is
/// null when no board was asked, and empty with <c>TeamProblem</c> when GitHub could not be read.
/// </summary>
public sealed record RunProfilesView(
    IReadOnlyList<RunProfileView> Profiles,
    string? DefaultProfile,
    string? Problem,
    IReadOnlyList<string>? Team,
    string? TeamProblem);

/// <summary>The name a profile is to take.</summary>
public sealed record RenameRunProfileRequest(string? NewName);

/// <summary>The profile to mark as the default; null clears it.</summary>
public sealed record SetDefaultRunProfileRequest(string? Name);
