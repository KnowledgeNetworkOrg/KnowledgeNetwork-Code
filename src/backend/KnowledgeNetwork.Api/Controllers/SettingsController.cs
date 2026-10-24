using KnowledgeNetwork.Orchestration.GitHub;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.Settings;
using KnowledgeNetwork.Orchestration.Startup;
using Microsoft.AspNetCore.Mvc;

namespace KnowledgeNetwork.Api.Controllers;

/// <summary>
/// What a person can change about how this tool behaves, and what the projects this computer
/// serves hold.
/// </summary>
/// <remarks>
/// The computer's name, its list of checkouts and how many runs it takes at once; the person's
/// silence lengths, time limits and the values held for profiles; and one read-only block per
/// project showing the board its committed <c>.kncode/settings.json</c> names, with the file it
/// came from.
/// <para>
/// A board and its mapping are never written here. They belong to the team and change by pull
/// request, so this page only reads them and says where they live.
/// </para>
/// </remarks>
[ApiController]
[Route("api/[controller]")]
public class SettingsController(
    ISettingsStore store,
    IGitHubBoardClient boardClient,
    IListedProjects projects,
    FirstStartMove firstStart,
    PersonalFileExclusion exclusion,
    DataFolder dataFolder,
    ILogger<SettingsController> logger) : ControllerBase
{
    /// <summary>The settings in force, and what each project's shared file says.</summary>
    [HttpGet]
    public async Task<ActionResult<SettingsView>> Get(CancellationToken cancellationToken)
        => Ok(await BuildViewAsync(store.Read(), cancellationToken));

    /// <summary>Replaces the settings in the computer file and the user file.</summary>
    [HttpPut]
    [ProducesResponseType(typeof(SettingsView), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<SettingsView>> Put(
        [FromBody] ToolSettings settings,
        CancellationToken cancellationToken)
    {
        if (settings.WhyRefused() is { } refusal)
        {
            return BadRequest(new { error = refusal });
        }

        foreach (var path in settings.Computer.HomeRepositories)
        {
            if (dataFolder.Holds(path))
            {
                return BadRequest(new
                {
                    error = "A project's checkout cannot be inside the data folder, because run working copies live there.",
                });
            }
        }

        if (projects.ClashesIn(settings.Computer.HomeRepositories) is [var clash, ..])
        {
            return BadRequest(new { error = clash });
        }

        try
        {
            var stored = await store.SaveAsync(settings, cancellationToken);

            // Read over the list that was just stored. The reload that makes it the effective
            // value is a file watcher and lands a moment after the file does.
            var listed = projects.WithList(stored.Computer.HomeRepositories);

            foreach (var project in listed)
            {
                await exclusion.EnsureAsync(project.Path, cancellationToken);
            }

            return Ok(await BuildViewAsync(
                stored,
                cancellationToken,
                listed,
                projects.IgnoredIn(stored.Computer.HomeRepositories)));
        }
        catch (SettingsWriteException ex) when (ex.InnerException is UnauthorizedAccessException)
        {
            logger.LogError(ex, "Not allowed to write the settings file.");

            return StatusCode(
                StatusCodes.Status500InternalServerError,
                new { error = $"This account is not allowed to write to {ex.FilePath}." });
        }
        catch (SettingsWriteException ex)
        {
            logger.LogError(ex, "Could not write the settings file.");

            return StatusCode(
                StatusCodes.Status500InternalServerError,
                new { error = $"The settings could not be saved to {ex.FilePath}. {ex.Message}" });
        }
    }

    /// <summary>
    /// Adds to the settings everything the page needs to be usable, including when a board
    /// cannot be read — which is exactly when somebody opens this page.
    /// </summary>
    private async Task<SettingsView> BuildViewAsync(
        ToolSettings settings,
        CancellationToken cancellationToken,
        IReadOnlyList<ListedProject>? listed = null,
        IReadOnlyList<IgnoredValue>? ignored = null)
    {
        // One after another, and a board that cannot be read costs only its own columns.
        var readings = new List<ProjectView>();

        foreach (var project in listed ?? projects.All)
        {
            var repository = await projects.RepositoryAsync(project, cancellationToken);
            readings.Add(await ReadProjectAsync(project, repository, cancellationToken));
        }

        return new SettingsView
        {
            Settings = settings,
            UserFilePath = store.UserFilePath,
            ComputerFilePath = store.ComputerFilePath,
            Projects = readings,
            Ignored = ignored ?? projects.Ignored,
            OldBoards = listed is null ? firstStart.Panel() : firstStart.Panel(listed),
            Levels = ReviewLevels.All
                .Select(level => new ReviewLevelView
                {
                    Name = level.Name,
                    Description = level.Description,
                    SecondReviewer = level.SecondReviewerPart,
                    Offered = level.Offered,
                })
                .ToList(),
        };
    }

    private async Task<ProjectView> ReadProjectAsync(
        ListedProject project,
        ProjectRepository repository,
        CancellationToken cancellationToken)
    {
        if (project.Entry is null)
        {
            return new ProjectView
            {
                Path = project.Path,
                SharedFile = project.SharedFile,
                Repository = repository.Repository,
                RepositoryProblem = repository.Problem,
                BoardError = project.Problem,
                AvailableStatuses = [],
                MissingStatuses = [],
                Clash = project.Clash,
            };
        }

        var entry = project.Entry;
        var read = await ReadBoardAsync(entry, cancellationToken);

        return new ProjectView
        {
            Path = project.Path,
            SharedFile = project.SharedFile,
            Key = project.Key is { } key ? $"{key.Owner} #{key.Number}" : null,
            Owner = entry.Board.Owner,
            Number = entry.Board.ProjectNumber,
            Title = read.Title,
            Repository = repository.Repository,
            RepositoryProblem = repository.Problem,
            BoardError = read.BoardError,
            AvailableStatuses = read.AvailableStatuses,
            MissingStatuses = read.MissingStatuses,
            StatusMapping = entry.StatusMapping,
            Clash = project.Clash,
        };
    }

    private async Task<BoardReadView> ReadBoardAsync(BoardEntry entry, CancellationToken cancellationToken)
    {
        IReadOnlyList<string> statuses = [];
        string? boardError = null;
        string? title = null;

        try
        {
            var board = await boardClient.GetBoardAsync(
                entry.Board.Owner, entry.Board.ProjectNumber, cancellationToken);

            statuses = board.StatusOptions;
            title = string.IsNullOrWhiteSpace(board.Title) ? null : board.Title;
        }
        catch (ProjectBoardNotFoundException ex)
        {
            boardError = ex.Message;
        }
        catch (GitHubCliException ex)
        {
            logger.LogWarning(ex, "Could not read the board while building the settings page.");
            boardError = ex.Message;
        }

        // Only worth reporting when the board answered. With no board to compare against, every
        // mapping would look wrong, which would be alarming and meaningless.
        var missing = statuses.Count == 0
            ? []
            : entry.StatusMapping.All()
                .Where(mapped => mapped.Status is not null
                                 && !statuses.Contains(mapped.Status, StringComparer.OrdinalIgnoreCase))
                .Select(mapped => new MissingStatus { Moment = mapped.Moment, Status = mapped.Status! })
                .ToList();

        return new BoardReadView
        {
            Title = title,
            AvailableStatuses = statuses,
            BoardError = boardError,
            MissingStatuses = missing,
        };
    }
}

/// <summary>The settings, plus what the page needs to present them honestly.</summary>
public sealed record SettingsView
{
    public required ToolSettings Settings { get; init; }

    /// <summary>Where this person's settings are stored, shown so the file is findable.</summary>
    public required string UserFilePath { get; init; }

    /// <summary>Where this computer's settings are stored, shown for the same reason.</summary>
    public required string ComputerFilePath { get; init; }

    /// <summary>What was read of each project, in the order the computer lists them.</summary>
    public required IReadOnlyList<ProjectView> Projects { get; init; }

    /// <summary>Values in a file that have no effect, with the file each sits in.</summary>
    public required IReadOnlyList<IgnoredValue> Ignored { get; init; }

    /// <summary>The old file's boards, each waiting to be committed into a project.</summary>
    public required IReadOnlyList<OldBoardEntry> OldBoards { get; init; }

    /// <summary>
    /// The review levels, in the order of ADR-013 §3's table. Served rather than written again in
    /// the front end, so the pick, Settings and the pull request text say the same thing.
    /// </summary>
    public required IReadOnlyList<ReviewLevelView> Levels { get; init; }
}

/// <summary>One project: its checkout, its board, and what reading them gave.</summary>
public sealed record ProjectView
{
    public required string Path { get; init; }

    /// <summary>The committed settings file this project's board comes from.</summary>
    public required string SharedFile { get; init; }

    /// <summary>
    /// "owner #number", or null when this project has no key: it names no board, or it is left out
    /// because another project already names that board.
    /// </summary>
    public string? Key { get; init; }

    /// <summary>The board owner, or null when the shared file names no board.</summary>
    public string? Owner { get; init; }

    /// <summary>The project number, or null when the shared file names no board.</summary>
    public int? Number { get; init; }

    /// <summary>The board's title, or null when it could not be read or is blank.</summary>
    public string? Title { get; init; }

    /// <summary>owner/name from the checkout's origin remote, or null when it has none.</summary>
    public string? Repository { get; init; }

    /// <summary>Why there is no repository, in the words the person should see.</summary>
    public string? RepositoryProblem { get; init; }

    /// <summary>Why there is no board, or why it could not be read. Null when it was read.</summary>
    public string? BoardError { get; init; }

    /// <summary>The board's column names. Empty when it could not be read.</summary>
    public required IReadOnlyList<string> AvailableStatuses { get; init; }

    /// <summary>Mappings pointing at a column this board no longer has.</summary>
    public required IReadOnlyList<MissingStatus> MissingStatuses { get; init; }

    /// <summary>The board's mapping, as committed.</summary>
    public StatusMappingOptions? StatusMapping { get; init; }

    /// <summary>The same-board sentence when this project is left out, otherwise null.</summary>
    public string? Clash { get; init; }
}

/// <summary>What reading one listed board gave.</summary>
public sealed record BoardReadView
{
    /// <summary>The board's title, or null when it could not be read or is blank.</summary>
    public string? Title { get; init; }

    /// <summary>
    /// The column names this board offers. Empty when the board could not be read, which the page
    /// has to survive rather than treat as an error.
    /// </summary>
    public required IReadOnlyList<string> AvailableStatuses { get; init; }

    /// <summary>Why the board could not be read, in the words the user should see. Null when it could.</summary>
    public string? BoardError { get; init; }

    /// <summary>Mappings pointing at a column this board no longer has — a renamed or deleted column.</summary>
    public required IReadOnlyList<MissingStatus> MissingStatuses { get; init; }
}

/// <summary>One review level as a person sees it.</summary>
public sealed record ReviewLevelView
{
    public required string Name { get; init; }

    /// <summary>The one line shown beside the name.</summary>
    public required string Description { get; init; }

    /// <summary>What the second reviewer does at this level, or null when it never runs.</summary>
    public required string? SecondReviewer { get; init; }

    public required bool Offered { get; init; }
}

/// <summary>A mapping whose chosen column is not among the board's options.</summary>
public sealed record MissingStatus
{
    public required string Moment { get; init; }

    public required string Status { get; init; }
}
