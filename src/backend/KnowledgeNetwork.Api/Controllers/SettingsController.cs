using KnowledgeNetwork.Orchestration.GitHub;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.Settings;
using Microsoft.AspNetCore.Mvc;

namespace KnowledgeNetwork.Api.Controllers;

/// <summary>
/// What a person can change about how this tool behaves.
/// </summary>
/// <remarks>
/// Two things, and the second is the reason this exists. <b>Which boards</b> — the shipped one is
/// in a source-controlled file, which means anybody but its author is reading somebody else's
/// project. And <b>what a run's moments mean on each board</b>, because "In review" is a column
/// name that is true here and nowhere in particular else.
/// <para>
/// Nothing on this page writes to GitHub; it decides what a run is <em>allowed</em> to say about
/// somebody's board when one happens. Every column named here is one a run will really move a
/// card to. Leaving one unset means the tool says nothing at that moment, which is the shipped
/// default for all of them.
/// </para>
/// </remarks>
[ApiController]
[Route("api/[controller]")]
public class SettingsController(
    ISettingsStore store,
    IGitHubBoardClient boardClient,
    ILogger<SettingsController> logger) : ControllerBase
{
    /// <summary>The settings in force, and the column names each listed board actually offers.</summary>
    [HttpGet]
    public async Task<ActionResult<SettingsView>> Get(CancellationToken cancellationToken)
        => Ok(await BuildViewAsync(store.Read(), cancellationToken));

    /// <summary>Replaces the settings.</summary>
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

        try
        {
            var stored = await store.SaveAsync(settings, cancellationToken);

            // Built from what was just saved rather than from configuration, because the reload
            // that makes it the effective value lands a moment after the file does.
            return Ok(await BuildViewAsync(stored, cancellationToken));
        }
        catch (IOException ex)
        {
            logger.LogError(ex, "Could not write the settings file.");

            return StatusCode(
                StatusCodes.Status500InternalServerError,
                new { error = $"The settings could not be saved to {store.FilePath}. {ex.Message}" });
        }
        catch (UnauthorizedAccessException ex)
        {
            logger.LogError(ex, "Not allowed to write the settings file.");

            return StatusCode(
                StatusCodes.Status500InternalServerError,
                new { error = $"This account is not allowed to write to {store.FilePath}." });
        }
    }

    /// <summary>
    /// Adds to the settings everything the page needs to be usable, including when a board
    /// cannot be read — which is exactly when somebody opens this page.
    /// </summary>
    private async Task<SettingsView> BuildViewAsync(ToolSettings settings, CancellationToken cancellationToken)
    {
        // One after another, and a board that cannot be read costs only its own columns.
        var boards = new List<BoardReadView>();

        foreach (var entry in settings.Boards)
        {
            boards.Add(await ReadBoardAsync(entry, cancellationToken));
        }

        return new SettingsView
        {
            Settings = settings,
            FilePath = store.FilePath,
            Boards = boards,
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

    private async Task<BoardReadView> ReadBoardAsync(BoardEntry entry, CancellationToken cancellationToken)
    {
        IReadOnlyList<string> statuses = [];
        string? boardError = null;

        try
        {
            var board = await boardClient.GetBoardAsync(
                entry.Board.Owner, entry.Board.ProjectNumber, cancellationToken);

            statuses = board.StatusOptions;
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

    /// <summary>Where the settings are stored, shown so the file is findable without documentation.</summary>
    public required string FilePath { get; init; }

    /// <summary>What was read of each listed board, in the order of <c>Settings.Boards</c>.</summary>
    public required IReadOnlyList<BoardReadView> Boards { get; init; }

    /// <summary>
    /// The review levels, in the order of ADR-013 §3's table. Served rather than written again in
    /// the front end, so the pick, Settings and the pull request text say the same thing.
    /// </summary>
    public required IReadOnlyList<ReviewLevelView> Levels { get; init; }
}

/// <summary>What reading one listed board gave.</summary>
public sealed record BoardReadView
{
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
