using KnowledgeNetworkCode.Orchestration.GitHub;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Settings;
using KnowledgeNetworkCode.Orchestration.Startup;
using Microsoft.AspNetCore.Mvc;

namespace KnowledgeNetworkCode.Api.Controllers;

/// <summary>
/// What a person can change about how this tool behaves, and what the projects this computer
/// serves hold.
/// </summary>
/// <remarks>
/// The computer's name, its list of checkouts, the branch picked for each, and how many runs it
/// takes at once; the person's silence lengths and time limits; and one block per project showing
/// the board its shared file names, its active profile and how a run there goes, with the files
/// they came from.
/// <para>
/// A board and its mapping are never written here. They belong to the team and change by pull
/// request, so this page only reads them and says where they live. A profile switch writes that
/// project's personal file, which holds the person's pick of a profile.
/// </para>
/// </remarks>
[ApiController]
[Route("api/[controller]")]
public class SettingsController(
    ISettingsStore store,
    IGitHubBoardClient boardClient,
    IRepositoryFiles files,
    IListedProjects projects,
    ProjectProfileReader profileReader,
    IRunProfileStore ownProfiles,
    FirstStartMove firstStart,
    PersonalFileExclusion exclusion,
    DataFolder dataFolder,
    ILogger<SettingsController> logger) : ControllerBase
{
    /// <summary>The settings in force, and what each project's shared file says.</summary>
    [HttpGet]
    public async Task<ActionResult<SettingsView>> Get(CancellationToken cancellationToken)
    {
        var settings = store.Read();

        await projects.ReadAsync(
            settings.Computer.HomeRepositories,
            settings.Computer.PickedBranches,
            onlyMissing: false,
            cancellationToken);

        return Ok(await BuildViewAsync(settings, cancellationToken));
    }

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

        var current = store.Read();
        var storedPicks = NormalisePicks(current.Computer.PickedBranches);
        // The stored list as the tool resolves it, so an empty list counts the tool's own clone,
        // and a pick stored for it is not new.
        var storedPaths = projects.All.Select(project => project.Path).ToList();

        bool IsNewPick(PickedBranchRead read) =>
            !storedPicks.Any(stored => SamePath(stored.Path, read.Path)
                && string.Equals(stored.Branch, read.Picked, StringComparison.Ordinal))
            || !storedPaths.Any(path => SamePath(path, read.Path));

        var picks = NormalisePicks(settings.Computer.PickedBranches);
        var candidates = projects.WithList(settings.Computer.HomeRepositories, picks);
        var candidatePaths = candidates.Select(project => project.Path).ToList();

        var kept = picks
            .Where(pick => candidatePaths.Any(path => SamePath(path, pick.Path)))
            .ToList();
        var reads = await projects.ReadAsync(
            candidatePaths, kept, onlyMissing: true, cancellationToken);

        foreach (var read in reads)
        {
            if (read.Picked is null || !IsNewPick(read))
            {
                continue;
            }

            if (read.BranchMissing is { } sentence)
            {
                return BadRequest(new { error = sentence });
            }

            if (read.Failure is { } failure)
            {
                return StatusCode(
                    StatusCodes.Status502BadGateway,
                    new
                    {
                        error = $"Could not check that {read.Picked} is a branch of "
                                + $"{read.Repository} on GitHub. {failure}",
                    });
            }
        }

        kept = kept
            .Where(pick => !reads.Any(read =>
                SamePath(read.Path, pick.Path)
                && string.Equals(read.Picked, pick.Branch, StringComparison.Ordinal)
                && read.DefaultBranch is { } defaultBranch
                && string.Equals(defaultBranch, pick.Branch, StringComparison.Ordinal)))
            .ToList();

        settings.Computer.PickedBranches = kept;

        if (projects.ClashesIn(candidatePaths, kept) is [var clash, ..])
        {
            return BadRequest(new { error = clash });
        }

        try
        {
            var stored = await store.SaveAsync(settings, cancellationToken);

            // Read over the list that was just stored. The reload that makes it the effective
            // value is a file watcher and lands a moment after the file does. The reads above
            // have already filled the copies, so these answer at once and agree with the save.
            var listed = projects.WithList(
                stored.Computer.HomeRepositories, stored.Computer.PickedBranches);

            foreach (var project in listed)
            {
                await exclusion.EnsureAsync(project.Path, cancellationToken);
            }

            return Ok(await BuildViewAsync(
                stored,
                cancellationToken,
                listed,
                projects.IgnoredIn(stored.Computer.HomeRepositories, stored.Computer.PickedBranches)));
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

    /// <summary>One project's active profile and how a run there goes.</summary>
    [HttpGet("/api/projects/{owner}/{number:int}")]
    [ProducesResponseType(typeof(ProjectProfileView), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ProjectProfileView>> GetProject(
        string owner,
        int number,
        CancellationToken cancellationToken)
    {
        var project = FindProject(owner, number);

        if (project is null)
        {
            return NotFound(new { error = $"There is no project {owner.Trim()} #{number} on this computer." });
        }

        var repository = await projects.RepositoryAsync(project, cancellationToken);

        return Ok(await profileReader.ReadAsync(project, repository, cancellationToken));
    }

    /// <summary>Switches one project's active profile in its personal file.</summary>
    [HttpPut("/api/projects/{owner}/{number:int}/active-profile")]
    [ProducesResponseType(typeof(ProjectProfileView), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ProjectProfileView>> SetActiveProfile(
        string owner,
        int number,
        [FromBody] ActiveProfileRequest request,
        CancellationToken cancellationToken)
    {
        var project = FindProject(owner, number);

        if (project is null)
        {
            return NotFound(new { error = $"There is no project {owner.Trim()} #{number} on this computer." });
        }

        var repository = await projects.RepositoryAsync(project, cancellationToken);

        if (repository.Repository is null)
        {
            return BadRequest(new { error = repository.Problem });
        }

        var name = request.Name?.Trim();

        if (string.IsNullOrWhiteSpace(name))
        {
            return BadRequest(new
            {
                error = $"There is no profile '' in {repository.Repository} on GitHub.",
            });
        }

        // The person's own profiles first, so one of them is accepted without reading GitHub.
        if (ownProfiles.Read().Find(name) is null)
        {
            IReadOnlyList<string> names;

            try
            {
                names = await profileReader.NamesAsync(project, repository, cancellationToken);
            }
            catch (GitHubCliException ex)
            {
                logger.LogWarning(ex, "Could not read the profiles of {Repository}.", repository.Repository);

                return StatusCode(
                    StatusCodes.Status502BadGateway,
                    new { error = $"Could not read the profiles of {repository.Repository} on GitHub. {ex.Message}" });
            }

            if (!names.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                return BadRequest(new
                {
                    error = $"There is no profile '{name}' in {repository.Repository} on GitHub.",
                });
            }
        }

        try
        {
            var written = await projects.SetActiveProfileAsync(project, name, cancellationToken);

            return Ok(await profileReader.ReadAsync(written, repository, cancellationToken));
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
        catch (SettingsWriteException ex)
        {
            logger.LogError(ex, "Could not write the personal file {Path}.", ex.FilePath);

            return StatusCode(
                StatusCodes.Status500InternalServerError,
                new { error = $"Could not write {ex.FilePath}. {ex.Message}" });
        }
    }

    /// <summary>Removes the person's choice, so their default or the team's applies again.</summary>
    [HttpDelete("/api/projects/{owner}/{number:int}/active-profile")]
    [ProducesResponseType(typeof(ProjectProfileView), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ProjectProfileView>> ClearActiveProfile(
        string owner,
        int number,
        CancellationToken cancellationToken)
    {
        var project = FindProject(owner, number);

        if (project is null)
        {
            return NotFound(new { error = $"There is no project {owner.Trim()} #{number} on this computer." });
        }

        try
        {
            var written = await projects.SetActiveProfileAsync(project, null, cancellationToken);
            var repository = await projects.RepositoryAsync(written, cancellationToken);

            return Ok(await profileReader.ReadAsync(written, repository, cancellationToken));
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
        catch (SettingsWriteException ex)
        {
            logger.LogError(ex, "Could not write the personal file {Path}.", ex.FilePath);

            return StatusCode(
                StatusCodes.Status500InternalServerError,
                new { error = $"Could not write {ex.FilePath}. {ex.Message}" });
        }
    }

    /// <summary>
    /// The branches of a listed checkout's repository, with the default branch first when its name
    /// matches the text.
    /// </summary>
    [HttpGet("branches")]
    [ProducesResponseType(typeof(BranchesView), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status502BadGateway)]
    public async Task<ActionResult<BranchesView>> Branches(
        [FromQuery] string? path,
        [FromQuery] string? query,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return BadRequest(new { error = "A branch list needs a project's checkout path." });
        }

        var project = projects.All.FirstOrDefault(one => SamePath(one.Path, path));

        if (project is null)
        {
            return BadRequest(new { error = $"{path} is not a project this computer lists." });
        }

        var repository = await projects.RepositoryAsync(project, cancellationToken);

        if (repository.Repository is null)
        {
            return BadRequest(new { error = repository.Problem });
        }

        try
        {
            var head = await files.HeadAsync(repository.Repository, cancellationToken: cancellationToken);
            var found = await files.BranchesAsync(
                repository.Repository, query ?? "", cancellationToken);

            var names = new List<string>();

            if (head.DefaultBranch is { } defaultBranch
                && defaultBranch.Contains(query ?? "", StringComparison.OrdinalIgnoreCase))
            {
                names.Add(defaultBranch);
            }

            foreach (var name in found.Names.Where(name => !names.Contains(name, StringComparer.Ordinal)))
            {
                names.Add(name);
            }

            return Ok(new BranchesView
            {
                DefaultBranch = head.DefaultBranch,
                Branches = names,
                More = found.More,
            });
        }
        catch (GitHubCliException ex)
        {
            logger.LogWarning(ex, "Could not read the branches of {Repository}.", repository.Repository);

            return StatusCode(
                StatusCodes.Status502BadGateway,
                new
                {
                    error = $"Could not read the branches of {repository.Repository} on GitHub. {ex.Message}",
                });
        }
    }

    /// <summary>
    /// The project a key names, read from the computer's file rather than the reloaded
    /// configuration, so a project saved a moment ago is found.
    /// </summary>
    private ListedProject? FindProject(string owner, int number)
    {
        // The reload that follows a save is a file watcher and lands a moment later, so the section
        // the save just wrote is the one that can answer for the project it added.
        var computer = store.ReadComputerFile() ?? store.Read().Computer;

        return projects
            .WithList(computer.HomeRepositories, computer.PickedBranches)
            .FirstOrDefault(project =>
                project.Key is { } key
                && key.Number == number
                && string.Equals(key.Owner.Trim(), owner.Trim(), StringComparison.OrdinalIgnoreCase));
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
            var profile = project.Key is null
                ? null
                : await profileReader.ReadAsync(project, repository, cancellationToken);

            readings.Add(await ReadProjectAsync(project, repository, profile, cancellationToken));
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
        ProjectProfileView? profile,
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
                Branch = project.Branch,
                DefaultBranch = project.DefaultBranch,
                Commit = project.Commit,
                ReadFrom = project.ReadFrom.ToString(),
                ReadAt = project.ReadAt,
                ReadProblem = project.ReadProblem,
                Profile = profile,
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
            Branch = project.Branch,
            DefaultBranch = project.DefaultBranch,
            Commit = project.Commit,
            ReadFrom = project.ReadFrom.ToString(),
            ReadAt = project.ReadAt,
            ReadProblem = project.ReadProblem,
            Profile = profile,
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

    /// <summary>The picks with their checkout paths as full paths, as the save stores them.</summary>
    private static List<PickedBranch> NormalisePicks(IEnumerable<PickedBranch> picks) =>
    [
        .. picks.Select(pick => new PickedBranch
        {
            Path = string.IsNullOrWhiteSpace(pick.Path)
                ? (pick.Path ?? "").Trim()
                : Path.GetFullPath(pick.Path.Trim()),
            Branch = (pick.Branch ?? "").Trim(),
        }),
    ];

    private static bool SamePath(string one, string other) =>
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(one.Trim()))
            .Equals(
                Path.TrimEndingDirectorySeparator(Path.GetFullPath(other.Trim())),
                StringComparison.OrdinalIgnoreCase);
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

    /// <summary>The shared file this project's board comes from, named as the page shows it.</summary>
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

    /// <summary>The picked branch, else the copy's default branch, else null.</summary>
    public string? Branch { get; init; }

    public string? DefaultBranch { get; init; }

    public string? Commit { get; init; }

    /// <summary>"GitHub" or "Checkout".</summary>
    public string? ReadFrom { get; init; }

    /// <summary>When the copy was read, or null when the board came from the checkout.</summary>
    public DateTimeOffset? ReadAt { get; init; }

    /// <summary>Why the last read failed, or why the checkout is being read instead.</summary>
    public string? ReadProblem { get; init; }

    /// <summary>This project's active profile and how a run there goes, or null when it has no key.</summary>
    public ProjectProfileView? Profile { get; init; }
}

/// <summary>The profile a person chose, as the switch sends it.</summary>
public sealed record ActiveProfileRequest(string? Name);

/// <summary>The branches of one project's repository, the default branch first when it matches.</summary>
public sealed record BranchesView
{
    public string? DefaultBranch { get; init; }

    public required IReadOnlyList<string> Branches { get; init; }

    public bool More { get; init; }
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
