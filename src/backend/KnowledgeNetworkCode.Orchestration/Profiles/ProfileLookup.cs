using System.Text.RegularExpressions;
using KnowledgeNetworkCode.Orchestration.GitHub;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;

namespace KnowledgeNetworkCode.Orchestration.Profiles;

/// <summary>A repository and the branch its profiles are read at; no branch means its default.</summary>
public sealed record ProfileSource(string Repository, string? Branch);

/// <summary>A profile found on GitHub, with the values it holds and the keys it did not read.</summary>
public sealed record FoundProfile(
    ProfileUsed Used,
    HowARunGoes Values,
    IReadOnlyList<string> Unread);

/// <summary>
/// Finds a named profile in a repository at a branch's head on GitHub, never in a checkout.
/// </summary>
/// <remarks>
/// A profile is a folder <c>.kncode/profiles/&lt;name&gt;</c> holding <c>profile.json</c>. The
/// folder's other entries give the blob ids of <c>workflow.json</c> and <c>context.md</c>, so the
/// exact text beside the profile can be found again.
/// </remarks>
public sealed partial class ProfileLookup(IRepositoryFiles files)
{
    private const string DefaultName = "default";

    /// <summary>
    /// The first name found in the first repository that holds it. A name found nowhere falls to
    /// the next, and the shipped default profile stands in for <c>default</c>.
    /// </summary>
    public async Task<FoundProfile?> FindAsync(
        IReadOnlyList<ProfileSource> sources,
        IReadOnlyList<string> names,
        CancellationToken cancellationToken = default)
    {
        var asked = names.Count > 0 ? names[0] : DefaultName;
        var distinct = sources
            .Where(source => !string.IsNullOrWhiteSpace(source.Repository))
            .GroupBy(source => source.Repository.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(group => new ProfileSource(
                group.Key,
                (group.FirstOrDefault(source => !string.IsNullOrWhiteSpace(source.Branch)) ?? group.First()).Branch))
            .ToList();

        var heads = new Dictionary<string, RepositoryHead>(StringComparer.OrdinalIgnoreCase);

        foreach (var name in names.Count > 0 ? names : [DefaultName])
        {
            if (!IsName(name))
            {
                continue;
            }

            foreach (var source in distinct)
            {
                var key = $"{source.Repository.Trim()}\n{source.Branch}";

                if (!heads.TryGetValue(key, out var head))
                {
                    head = await HeadAsync(source.Repository.Trim(), source.Branch, cancellationToken);
                    heads[key] = head;
                }

                if (await FindInAsync(source, head, name.Trim(), cancellationToken) is { } found)
                {
                    return found with { Used = found.Used with { AskedFor = asked } };
                }
            }

            if (string.Equals(name.Trim(), DefaultName, StringComparison.OrdinalIgnoreCase))
            {
                return new FoundProfile(
                    new ProfileUsed { Name = DefaultName, AskedFor = asked },
                    HowARunGoes.ShippedDefault,
                    []);
            }
        }

        return null;
    }

    /// <summary>The names of the profiles committed in a repository under <c>.kncode/profiles</c>.</summary>
    public async Task<IReadOnlyList<string>> NamesAsync(
        string repository,
        string? branch,
        CancellationToken cancellationToken = default)
    {
        var head = await HeadAsync(repository, branch, cancellationToken);

        if (head.Commit is null)
        {
            return [];
        }

        var entries = await FolderAsync(repository, head.Commit, ".kncode/profiles", cancellationToken);

        return entries is null
            ? []
            : [.. entries
                .Where(entry => entry.IsFolder && IsName(entry.Name))
                .Select(entry => entry.Name)
                .Order(StringComparer.OrdinalIgnoreCase)];
    }

    private async Task<FoundProfile?> FindInAsync(
        ProfileSource source,
        RepositoryHead head,
        string name,
        CancellationToken cancellationToken)
    {
        var repository = source.Repository.Trim();

        if (head.Commit is null)
        {
            return null;
        }

        var folder = $".kncode/profiles/{name}";
        var entries = await FolderAsync(repository, head.Commit, folder, cancellationToken);

        if (entries is null)
        {
            return null;
        }

        var profile = entries.FirstOrDefault(entry =>
            !entry.IsFolder && string.Equals(entry.Name, "profile.json", StringComparison.OrdinalIgnoreCase));

        if (profile is null)
        {
            return null;
        }

        var file = await FileAsync(repository, head.Commit, $"{folder}/profile.json", cancellationToken);

        if (file is null || file.Unreadable || file.Text is null)
        {
            throw new ArgumentException(
                $"{folder} in {repository} at {head.Commit} could not be read as a profile. "
                + "GitHub gave no readable text for its profile.json.");
        }

        var (values, unread) = HowARunGoes.Parse(file.Text);

        if (values.ShapeProblem is { } problem)
        {
            throw new ArgumentException(
                $"{folder} in {repository} at {head.Commit} could not be read as a profile. {problem}");
        }

        return new FoundProfile(
            new ProfileUsed
            {
                Name = name,
                Repository = repository,
                Commit = head.Commit,
                WorkflowBlob = BlobOf(entries, "workflow.json"),
                ContextBlob = BlobOf(entries, "context.md"),
            },
            values,
            unread);
    }

    private async Task<RepositoryHead> HeadAsync(
        string repository,
        string? branch,
        CancellationToken cancellationToken)
    {
        try
        {
            return await files.HeadAsync(repository, branch, cancellationToken);
        }
        catch (GitHubCliException ex)
        {
            throw CouldNotRead(repository, ex);
        }
    }

    private async Task<IReadOnlyList<RepositoryFolderEntry>?> FolderAsync(
        string repository,
        string commit,
        string path,
        CancellationToken cancellationToken)
    {
        try
        {
            return await files.FolderAsync(repository, commit, path, cancellationToken);
        }
        catch (GitHubCliException ex)
        {
            throw CouldNotRead(repository, ex);
        }
    }

    private async Task<RepositoryFile?> FileAsync(
        string repository,
        string commit,
        string path,
        CancellationToken cancellationToken)
    {
        try
        {
            return await files.FileAsync(repository, commit, path, cancellationToken);
        }
        catch (GitHubCliException ex)
        {
            throw CouldNotRead(repository, ex);
        }
    }

    private static GitHubCliException CouldNotRead(string repository, GitHubCliException inner) =>
        new($"Could not read {repository} on GitHub to find its profile. {inner.Message}", inner);

    private static string? BlobOf(IReadOnlyList<RepositoryFolderEntry> entries, string name) =>
        entries.FirstOrDefault(entry =>
            !entry.IsFolder && string.Equals(entry.Name, name, StringComparison.OrdinalIgnoreCase))?.ObjectId;

    private static bool IsName(string? name) =>
        !string.IsNullOrWhiteSpace(name) && ValidName().IsMatch(name);

    [GeneratedRegex("^[A-Za-z0-9_-]+$")]
    private static partial Regex ValidName();
}
