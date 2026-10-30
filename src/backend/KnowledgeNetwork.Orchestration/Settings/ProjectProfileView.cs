using KnowledgeNetwork.Orchestration.GitHub;
using KnowledgeNetwork.Orchestration.Profiles;
using KnowledgeNetwork.Orchestration.Runs.Coordination;
using KnowledgeNetwork.Orchestration.Runs.RunModel;

namespace KnowledgeNetwork.Orchestration.Settings;

/// <summary>One value a run will take, and where it came from.</summary>
public sealed record ProfileValueView(
    string Key,
    string? Value,
    ValueSource Source,
    /// <summary>The value without the person's own one, or null when theirs hides nothing.</summary>
    string? ProfileValue,
    /// <summary>Where <see cref="ProfileValue"/> would come from, so the page names it rightly.</summary>
    ValueSource? ProfileValueSource);

/// <summary>A key a profile or an override holds that this version does not read.</summary>
public sealed record UnreadProfileKey(string Key, string File);

/// <summary>One project's active profile and how a run there goes, as the page and header show it.</summary>
public sealed record ProjectProfileView
{
    public required string Path { get; init; }

    /// <summary>"owner #number", or null when this project has no key.</summary>
    public string? Key { get; init; }

    public string? Owner { get; init; }

    public int? Number { get; init; }

    /// <summary>owner/name from the checkout's origin remote, or null when it has none.</summary>
    public string? Repository { get; init; }

    /// <summary>Why there is no repository, in the words the person should see.</summary>
    public string? RepositoryProblem { get; init; }

    /// <summary>The name of the profile a run on this project will use.</summary>
    public string? ActiveProfile { get; init; }

    /// <summary>"your choice", "the team's default" or "the tool's default".</summary>
    public required string ActiveProfileFrom { get; init; }

    /// <summary>The fallback sentence when the chosen name was not found on GitHub.</summary>
    public string? Fallback { get; init; }

    /// <summary>The profiles committed under <c>.kncode/profiles</c>, plus <c>default</c>.</summary>
    public required IReadOnlyList<string> Profiles { get; init; }

    /// <summary>How a run goes, one row per value. Empty when this project could not be read.</summary>
    public required IReadOnlyList<ProfileValueView> Values { get; init; }

    /// <summary>Why this project could not be read, in place of its rows.</summary>
    public string? Problem { get; init; }

    /// <summary>The no-repository sentence, when there is one.</summary>
    public string? Notice { get; init; }

    /// <summary>Keys this version does not read, with the file each sits in.</summary>
    public required IReadOnlyList<UnreadProfileKey> Unread { get; init; }

    /// <summary>The profile whose values the rows show, or null for the shipped default.</summary>
    public string? ProfileName { get; init; }

    public string? ProfileRepository { get; init; }

    public string? ProfileCommit { get; init; }

    /// <summary>The project's personal file, or null when the person has none.</summary>
    public string? PersonalFile { get; init; }

    /// <summary>Whether the page offers a switch, which needs a key and a GitHub repository.</summary>
    public bool CanSwitch { get; init; }
}

/// <summary>Reads one project's active profile and how a run there goes.</summary>
/// <remarks>
/// The project is its own card here, so a profile in its checkout is not read first: the values are
/// the team's profile, the person's override, and the profile the tool ships.
/// </remarks>
public sealed class ProjectProfileReader(IHowARunGoesSource howARunGoes, ProfileLookup profiles)
{
    private const string DefaultName = "default";

    public async Task<IReadOnlyList<string>> NamesAsync(
        ListedProject project,
        ProjectRepository repository,
        CancellationToken cancellationToken = default)
    {
        if (repository.Repository is null)
        {
            return [];
        }

        var names = await profiles.NamesAsync(
            repository.Repository, project.Branch, cancellationToken);

        return WithDefault(names);
    }

    public async Task<ProjectProfileView> ReadAsync(
        ListedProject project,
        ProjectRepository repository,
        CancellationToken cancellationToken = default)
    {
        if (project.Entry is null || project.Key is null)
        {
            return new ProjectProfileView
            {
                Path = project.Path,
                Key = null,
                Owner = project.Entry?.Board.Owner,
                Number = project.Entry?.Board.ProjectNumber,
                Repository = repository.Repository,
                RepositoryProblem = repository.Problem,
                ActiveProfile = project.ActiveProfile,
                ActiveProfileFrom = ReasonOf(project),
                Profiles = [],
                Values = [],
                Problem = project.Clash ?? project.Problem,
                Unread = [],
                PersonalFile = project.PersonalFile,
                CanSwitch = false,
            };
        }

        IReadOnlyList<string> names;

        try
        {
            names = await NamesAsync(project, repository, cancellationToken);
        }
        catch (Exception ex) when (ex is ArgumentException or GitHubCliException)
        {
            return Failed(project, repository, [], ex.Message);
        }

        try
        {
            // The project in hand, not the key looked up again: a caller that has just changed the
            // list must not be answered from the list the change has not reached yet.
            var found = await howARunGoes.ForProjectAsync(
                project, repository, repository.Repository ?? "", cancellationToken);

            return View(
                project,
                repository,
                found,
                names,
                repository.Repository is null ? null : found.Fallback);
        }
        catch (Exception ex) when (ex is ArgumentException or GitHubCliException)
        {
            return Failed(project, repository, names, ex.Message);
        }
    }

    private static ProjectProfileView View(
        ListedProject project,
        ProjectRepository repository,
        HowARunGoesFound found,
        IReadOnlyList<string> names,
        string? fallback)
    {
        var listed = WithDefault(names);

        return new ProjectProfileView
        {
            Path = project.Path,
            Key = project.Key is { } key ? $"{key.Owner} #{key.Number}" : null,
            Owner = project.Key?.Owner,
            Number = project.Key?.Number,
            Repository = repository.Repository,
            RepositoryProblem = repository.Problem,
            ActiveProfile = found.Profile.Used.Name,
            ActiveProfileFrom = ReasonOf(project, found.Profile.Used.Name),
            Fallback = fallback,
            Profiles = repository.Repository is null ? [] : listed,
            Values = Rows(found),
            Notice = found.Notice,
            Unread = Unread(found, project),
            ProfileName = found.Profile.Used.Name,
            ProfileRepository = found.Profile.Used.Repository,
            ProfileCommit = found.Profile.Used.Commit,
            PersonalFile = found.PersonalFile ?? project.PersonalFile,
            CanSwitch = repository.Repository is not null,
        };
    }

    private static IReadOnlyList<string> WithDefault(IReadOnlyList<string> names)
    {
        var listed = new List<string>(names);

        if (!listed.Contains(DefaultName, StringComparer.OrdinalIgnoreCase))
        {
            listed.Add(DefaultName);
        }

        return listed;
    }

    private static ProjectProfileView Failed(
        ListedProject project,
        ProjectRepository repository,
        IReadOnlyList<string> names,
        string problem)
    {
        var asked = AskedName(project);

        return new ProjectProfileView
        {
            Path = project.Path,
            Key = project.Key is { } key ? $"{key.Owner} #{key.Number}" : null,
            Owner = project.Key?.Owner,
            Number = project.Key?.Number,
            Repository = repository.Repository,
            RepositoryProblem = repository.Problem,
            ActiveProfile = asked,
            ActiveProfileFrom = ReasonOf(project, asked),
            Profiles = names,
            Values = [],
            Problem = problem,
            Unread = project.OverrideUnreadKeys
                .Select(key => new UnreadProfileKey(key, project.PersonalFile))
                .ToList(),
            PersonalFile = project.PersonalFile,
            // A personal file that cannot be read is refused as it is, so no switch is offered.
            CanSwitch = repository.Repository is not null && project.OverridesProblem is null,
        };
    }

    private static IReadOnlyList<ProfileValueView> Rows(HowARunGoesFound found)
    {
        var values = new RunValues(found.Profile, found.Overrides, found.PersonalFile ?? "");
        var profileOnly = new RunValues(found.Profile, new HowARunGoes(), "");

        var rows = HowARunGoes.RoleKeys
            .Select(role => ReadRole(role, values, profileOnly))
            .ToList();

        rows.Add(ReadLevel(values, profileOnly));
        rows.Add(ReadLimit("ReviewRounds", values, profileOnly));
        rows.Add(ReadLimit("CheckFixes", values, profileOnly));
        rows.Add(ReadLimit("ConflictRounds", values, profileOnly));

        return rows;
    }

    private static ProfileValueView ReadRole(
        string role,
        RunValues values,
        RunValues profileOnly)
    {
        var resolved = values.Role(role, null, null, null);
        var hidden = resolved.Source == ValueSource.Override
            ? profileOnly.Role(role, null, null, null)
            : null;

        return new ProfileValueView(
            role,
            resolved.Source == ValueSource.Automatic ? null : RoleText(resolved.Pick),
            resolved.Source,
            hidden is null || hidden.Source == ValueSource.Automatic ? null : RoleText(hidden.Pick),
            hidden is null || hidden.Source == ValueSource.Automatic ? null : hidden.Source);
    }

    private static ProfileValueView ReadLevel(RunValues values, RunValues profileOnly)
    {
        var resolved = values.Level(null);
        var hidden = resolved.Source == ValueSource.Override ? profileOnly.Level(null) : null;

        return new ProfileValueView(
            "Level",
            resolved.Value,
            resolved.Source,
            hidden?.Value,
            hidden?.Source);
    }

    private static ProfileValueView ReadLimit(
        string key,
        RunValues values,
        RunValues profileOnly)
    {
        var resolved = values.Limit(key);
        var hidden = resolved.Source == ValueSource.Override ? profileOnly.Limit(key) : null;

        return new ProfileValueView(
            key,
            resolved.Value.ToString(),
            resolved.Source,
            hidden?.Value.ToString(),
            hidden?.Source);
    }

    private static string RoleText(AgentPick pick)
    {
        var parts = new List<string> { pick.Agent };

        if (!string.IsNullOrWhiteSpace(pick.Model))
        {
            parts.Add(pick.Model);
        }

        if (!string.IsNullOrWhiteSpace(pick.Effort))
        {
            parts.Add(pick.Effort);
        }

        return string.Join(" / ", parts);
    }

    private static IReadOnlyList<UnreadProfileKey> Unread(
        HowARunGoesFound found,
        ListedProject project)
    {
        var unread = new List<UnreadProfileKey>();

        if (found.Profile.Used is { Repository: { } repository, Commit: { } commit, Name: { } name })
        {
            var file = $"{repository} at {commit}: .kncode/profiles/{name}/profile.json";

            unread.AddRange(found.Profile.Unread.Select(key => new UnreadProfileKey(key, file)));
        }

        unread.AddRange(project.OverrideUnreadKeys.Select(
            key => new UnreadProfileKey(key, project.PersonalFile)));

        return unread;
    }

    private static string AskedName(ListedProject project) =>
        project.ActiveProfile ?? project.DefaultProfile ?? DefaultName;

    /// <summary>The layer the name shown came from, which is not the layer asked for once it falls back.</summary>
    private static string ReasonOf(ListedProject project, string name) =>
        project.ActiveProfile is { } active && Same(active, name)
            ? "your choice"
            : project.DefaultProfile is { } team && Same(team, name)
                ? "the team's default"
                : "the tool's default";

    private static string ReasonOf(ListedProject project) => ReasonOf(project, AskedName(project));

    private static bool Same(string one, string other) =>
        string.Equals(one.Trim(), other.Trim(), StringComparison.OrdinalIgnoreCase);
}
