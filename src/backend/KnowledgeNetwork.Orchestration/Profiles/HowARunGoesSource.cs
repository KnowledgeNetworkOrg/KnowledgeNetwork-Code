using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.Settings;

namespace KnowledgeNetwork.Orchestration.Profiles;

/// <summary>The profile a start used, the person's override, and what a person should be told.</summary>
public sealed record HowARunGoesFound(
    FoundProfile Profile,
    HowARunGoes Overrides,
    string? Fallback,
    string? Notice,
    string? PersonalFile);

/// <summary>
/// The one place a start asks how a run goes: which profile, and what the person's own file holds.
/// </summary>
public interface IHowARunGoesSource
{
    /// <summary>
    /// Reads the profile and the override for a card's repository and board. Throws a sentence when
    /// a start would be refused: an unlisted board, two projects with no board named, a missing
    /// picked branch, or a personal file that cannot be read.
    /// </summary>
    Task<HowARunGoesFound> FindAsync(
        string cardRepository,
        string? boardOwner,
        int? boardNumber,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Reads the profile and the override for a project already in hand, so a caller that has just
    /// changed the list is answered from that project rather than from the list before the change.
    /// </summary>
    Task<HowARunGoesFound> ForProjectAsync(
        ListedProject project,
        ProjectRepository repository,
        string cardRepository,
        CancellationToken cancellationToken = default);
}

/// <summary>Finds a project by the board a card was started from, then its profile and override.</summary>
public sealed class HowARunGoesSource(
    IListedProjects projects,
    ListedBoards boards,
    ProfileLookup profiles,
    IAgentHarnessRegistry agents) : IHowARunGoesSource
{
    private const string DefaultName = "default";

    public async Task<HowARunGoesFound> FindAsync(
        string cardRepository,
        string? boardOwner,
        int? boardNumber,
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

        return await ResolveAsync(project, repository, cardRepository, cancellationToken);
    }

    public Task<HowARunGoesFound> ForProjectAsync(
        ListedProject project,
        ProjectRepository repository,
        string cardRepository,
        CancellationToken cancellationToken = default) =>
        ResolveAsync(project, repository, cardRepository, cancellationToken);

    private async Task<HowARunGoesFound> ResolveAsync(
        ListedProject? project,
        ProjectRepository repository,
        string cardRepository,
        CancellationToken cancellationToken)
    {
        var overrides = project?.Overrides ?? new HowARunGoes();

        if (project?.OverridesProblem is { } problem)
        {
            throw new ArgumentException(problem);
        }

        var names = NamesOf(project);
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

        var found = await profiles.FindAsync(sources, names, cancellationToken)
            ?? Shipped(names[0]);

        Check(overrides, $" (from your own setting in {project?.PersonalFile})", agents.Names);
        Check(
            found.Values,
            found.Used.Repository is { } profileRepository
                ? $" (from the profile '{found.Used.Name}' in {profileRepository} at {found.Used.Commit})"
                : " (from the tool's default profile)",
            agents.Names);

        return new HowARunGoesFound(
            found,
            overrides,
            Fallback(names[0], found.Used, sources),
            notice,
            project?.PersonalFile);
    }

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

    private static IReadOnlyList<string> NamesOf(ListedProject? project)
    {
        var names = new List<string>();
        var active = project?.ActiveProfile;
        var shared = project?.DefaultProfile;

        if (!string.IsNullOrWhiteSpace(active))
        {
            names.Add(active.Trim());
        }

        if (!string.IsNullOrWhiteSpace(shared)
            && !names.Contains(shared.Trim(), StringComparer.OrdinalIgnoreCase))
        {
            names.Add(shared.Trim());
        }

        if (names.Count == 0)
        {
            names.Add(DefaultName);
        }
        else if (!names.Contains(DefaultName, StringComparer.OrdinalIgnoreCase))
        {
            names.Add(DefaultName);
        }

        return names;
    }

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
            ? $"'{asked}' was not found on GitHub, so '{used.Name}' is used."
            : $"'{asked}' was not found in {string.Join(" or ", looked)} on GitHub, "
              + $"so '{used.Name}' is used.";
    }
}
