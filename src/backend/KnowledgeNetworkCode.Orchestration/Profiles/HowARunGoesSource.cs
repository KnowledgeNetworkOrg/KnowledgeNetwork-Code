using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Settings;

namespace KnowledgeNetworkCode.Orchestration.Profiles;

/// <summary>The profile a start used, and what a person should be told.</summary>
public sealed record HowARunGoesFound(
    FoundProfile Profile,
    string? Fallback,
    string? Notice,
    string? PersonalFile);

/// <summary>
/// The one place a start asks how a run goes: which profile, the person's own or the team's.
/// </summary>
public interface IHowARunGoesSource
{
    /// <summary>
    /// Reads the profile for a card's repository and board. <paramref name="startProfile"/> names a
    /// profile for this start only. Throws a sentence when a start would be refused: an unlisted
    /// board, two projects with no board named, a missing picked branch, a personal file or the
    /// user file that cannot be read, or a start profile that is neither the person's nor the team's.
    /// </summary>
    Task<HowARunGoesFound> FindAsync(
        string cardRepository,
        string? boardOwner,
        int? boardNumber,
        string? startProfile,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Reads the profile for a project already in hand, so a caller that has just changed the list
    /// is answered from that project rather than from the list before the change.
    /// </summary>
    Task<HowARunGoesFound> ForProjectAsync(
        ListedProject project,
        ProjectRepository repository,
        string cardRepository,
        string? startProfile,
        CancellationToken cancellationToken = default);
}

/// <summary>Finds a project by the board a card was started from, then the profile its run uses.</summary>
public sealed class HowARunGoesSource(
    IListedProjects projects,
    ListedBoards boards,
    ProfileLookup profiles,
    IRunProfileStore ownProfiles,
    IAgentHarnessRegistry agents) : IHowARunGoesSource
{
    private const string DefaultName = "default";

    public async Task<HowARunGoesFound> FindAsync(
        string cardRepository,
        string? boardOwner,
        int? boardNumber,
        string? startProfile,
        CancellationToken cancellationToken = default)
    {
        var all = projects.All;
        var keyed = all.Where(project => project.Key is not null).ToList();

        if (boardOwner is not null && boardNumber is { } number
            && boards.RefusalFor(boardOwner, number) is { } missingBranch)
        {
            throw new ArgumentException(missingBranch);
        }

        var project = FindProject(all, keyed, boardOwner, boardNumber);
        var repository = project is null
            ? new ProjectRepository(null, null)
            : await projects.RepositoryAsync(project, cancellationToken);

        return await ResolveAsync(project, repository, cardRepository, startProfile, cancellationToken);
    }

    public Task<HowARunGoesFound> ForProjectAsync(
        ListedProject project,
        ProjectRepository repository,
        string cardRepository,
        string? startProfile,
        CancellationToken cancellationToken = default) =>
        ResolveAsync(project, repository, cardRepository, startProfile, cancellationToken);

    private async Task<HowARunGoesFound> ResolveAsync(
        ListedProject? project,
        ProjectRepository repository,
        string cardRepository,
        string? startProfile,
        CancellationToken cancellationToken)
    {
        if (project?.OverridesProblem is { } problem)
        {
            throw new ArgumentException(problem);
        }

        var own = ownProfiles.Read();

        if (own.Problem is { } ownProblem)
        {
            throw new ArgumentException(ownProblem);
        }

        var sources = new List<ProfileSource>();

        string? notice = null;
        var home = repository.Repository;
        var homeBranch = project?.Branch;

        if (home is null && repository.Problem is { } why)
        {
            notice = why;
        }

        var card = string.IsNullOrWhiteSpace(cardRepository) ? null : cardRepository.Trim();

        if (card is not null && home is not null
            && string.Equals(card, home, StringComparison.OrdinalIgnoreCase))
        {
            // The home repository's own spelling is what GitHub knows it by, and the branch picked
            // for it is the branch a profile there is read at.
            sources.Add(new ProfileSource(home, homeBranch));
        }
        else
        {
            if (card is not null)
            {
                sources.Add(new ProfileSource(card, null));
            }

            if (home is not null)
            {
                sources.Add(new ProfileSource(home, homeBranch));
            }
        }

        if (Blank(startProfile) is { } start)
        {
            var named = own.Find(start) is { } mine
                ? OwnFound(mine, start)
                : await profiles.FindAsync(sources, [start], cancellationToken)
                    ?? throw new ArgumentException($"No profile named '{start}' is yours or the team's.");

            CheckProfile(named, own.File, agents.Names);

            return new HowARunGoesFound(named, null, notice, project?.PersonalFile);
        }

        if (own.DefaultName is { } marked && own.Find(marked) is null)
        {
            var skipped = $"Your default run profile '{marked}' does not exist, so it is skipped.";

            notice = notice is null ? skipped : $"{notice} {skipped}";
        }

        var names = NamesOf(project, own);
        var firstOwn = names.FindIndex(name => own.Find(name) is not null);
        FoundProfile? found;

        if (firstOwn < 0)
        {
            found = await profiles.FindAsync(sources, names, cancellationToken);
        }
        else
        {
            // The lookup stands in the shipped default for `default` and tries every name in every
            // repository, so it is asked only about the names that outrank the first own profile.
            found = firstOwn == 0
                ? null
                : await profiles.FindAsync(sources, names.Take(firstOwn).ToList(), cancellationToken);
            found ??= OwnFound(own.Find(names[firstOwn])!, names[0]);
        }

        found ??= Shipped(names[0]);

        CheckProfile(found, own.File, agents.Names);

        return new HowARunGoesFound(
            found,
            Fallback(names[0], found.Used, sources),
            notice,
            project?.PersonalFile);
    }

    private static FoundProfile OwnFound(OwnRunProfile profile, string asked) => new(
        new ProfileUsed { Name = profile.Name, AskedFor = asked, IsOwn = true },
        profile.Values,
        profile.Unread);

    private static void CheckProfile(FoundProfile found, string userFile, IReadOnlyList<string> knownAgents) =>
        Check(
            found.Values,
            found.Used.IsOwn
                ? $" (from your own profile '{found.Used.Name}' in {userFile})"
                : found.Used.Repository is { } profileRepository
                    ? $" (from the profile '{found.Used.Name}' in {profileRepository} at {found.Used.Commit})"
                    : " (from the tool's default profile)",
            knownAgents);

    private static void Check(HowARunGoes values, string source, IReadOnlyList<string> knownAgents)
    {
        try
        {
            values.Check(knownAgents);
        }
        catch (ArgumentException ex)
        {
            throw new ArgumentException(ex.Message + source, ex);
        }
    }

    private static ListedProject? FindProject(
        IReadOnlyList<ListedProject> all,
        IReadOnlyList<ListedProject> keyed,
        string? owner,
        int? number)
    {
        if (owner is not null && number is { } wanted)
        {
            var found = all.FirstOrDefault(project =>
                project.Key is { } key
                && key.Number == wanted
                && string.Equals(key.Owner, owner.Trim(), StringComparison.OrdinalIgnoreCase));

            return found
                ?? (keyed.Count > 0
                    ? throw new ArgumentException(
                        $"This card's board, {owner.Trim()} #{wanted}, belongs to no listed project, so "
                        + "the tool has no profile for it. Add its home repository in Settings.")
                    : null);
        }

        return keyed.Count switch
        {
            1 => keyed[0],
            > 1 => throw new ArgumentException(
                "This computer lists more than one project, so the start must say which board the card is on."),
            _ => null,
        };
    }

    private static List<string> NamesOf(ListedProject? project, OwnRunProfiles own)
    {
        var names = new List<string>();

        void Add(string? name)
        {
            if (Blank(name) is { } trimmed && !names.Contains(trimmed, StringComparer.OrdinalIgnoreCase))
            {
                names.Add(trimmed);
            }
        }

        Add(project?.ActiveProfile);
        Add(own.Default?.Name);
        Add(project?.DefaultProfile);
        Add(DefaultName);

        return names;
    }

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static FoundProfile Shipped(string asked) => new(
        new ProfileUsed { Name = DefaultName, AskedFor = asked },
        HowARunGoes.ShippedDefault,
        []);

    private static string? Fallback(string asked, ProfileUsed used, IReadOnlyList<ProfileSource> sources)
    {
        if (string.Equals(asked, used.Name, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var looked = sources
            .Select(source => source.Branch is { Length: > 0 } branch
                ? $"{source.Repository} at {branch}"
                : source.Repository)
            .ToList();

        return looked.Count == 0
            ? $"'{asked}' was not found among your own profiles or on GitHub, so '{used.Name}' is used."
            : $"'{asked}' was not found among your own profiles or in {string.Join(" or ", looked)} on GitHub, "
              + $"so '{used.Name}' is used.";
    }
}
