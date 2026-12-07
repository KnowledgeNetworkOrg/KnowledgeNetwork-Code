using System.Text.Json;

namespace KnowledgeNetworkCode.Orchestration.GitHub;

/// <summary>
/// Reads a repository's branches and files by driving the GitHub CLI.
/// </summary>
/// <remarks>
/// Each method is one GraphQL query. Every value travels as a variable rather than in the query
/// text, because a branch name may hold a quote. The owner and name are the two halves of
/// <c>owner/name</c>.
/// </remarks>
public sealed class RepositoryFiles(IGhCliRunner gh) : IRepositoryFiles
{
    private const string HeadQuery = """
        query($owner: String!, $name: String!) {
          repository(owner: $owner, name: $name) {
            defaultBranchRef { name target { oid } }
          }
        }
        """;

    private const string BranchHeadQuery = """
        query($owner: String!, $name: String!, $ref: String!) {
          repository(owner: $owner, name: $name) {
            defaultBranchRef { name target { oid } }
            ref(qualifiedName: $ref) { target { oid } }
          }
        }
        """;

    private const string FileQuery = """
        query($owner: String!, $name: String!, $expression: String!) {
          repository(owner: $owner, name: $name) {
            object(expression: $expression) {
              ... on Blob { text oid isBinary isTruncated }
            }
          }
        }
        """;

    private const string FolderQuery = """
        query($owner: String!, $name: String!, $expression: String!) {
          repository(owner: $owner, name: $name) {
            object(expression: $expression) {
              ... on Tree { entries { name type oid } }
            }
          }
        }
        """;

    private const string BranchesQuery = """
        query($owner: String!, $name: String!, $search: String!) {
          repository(owner: $owner, name: $name) {
            refs(refPrefix: "refs/heads/", query: $search, first: 30,
                 orderBy: { field: ALPHABETICAL, direction: ASC }) {
              nodes { name }
              pageInfo { hasNextPage }
            }
          }
        }
        """;

    public async Task<RepositoryHead> HeadAsync(
        string repository,
        string? branch = null,
        CancellationToken cancellationToken = default)
    {
        var (owner, name) = Split(repository);

        var variables = new List<GraphQlVariable>
        {
            GraphQlVariable.Text("owner", owner),
            GraphQlVariable.Text("name", name),
        };

        if (branch is not null)
        {
            variables.Add(GraphQlVariable.Text("ref", $"refs/heads/{branch}"));
        }

        using var document = await QueryAsync(
            branch is null ? HeadQuery : BranchHeadQuery, variables, repository, cancellationToken);

        var project = RepositoryOf(document, repository);

        string? defaultBranch = null;

        if (project.TryGetProperty("defaultBranchRef", out var defaultRef)
            && defaultRef.ValueKind == JsonValueKind.Object
            && defaultRef.TryGetProperty("name", out var defaultName))
        {
            defaultBranch = defaultName.GetString();
        }

        string? commit;

        if (branch is null)
        {
            commit = CommitOf(defaultRef);
        }
        else
        {
            commit = project.TryGetProperty("ref", out var reference) ? CommitOf(reference) : null;
        }

        return new RepositoryHead(defaultBranch, commit);
    }

    public async Task<RepositoryFile?> FileAsync(
        string repository,
        string commit,
        string path,
        CancellationToken cancellationToken = default)
    {
        var (owner, name) = Split(repository);

        using var document = await QueryAsync(
            FileQuery,
            [
                GraphQlVariable.Text("owner", owner),
                GraphQlVariable.Text("name", name),
                GraphQlVariable.Text("expression", $"{commit}:{path}"),
            ],
            repository,
            cancellationToken);

        var project = RepositoryOf(document, repository);

        if (!project.TryGetProperty("object", out var item) || item.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        // A folder answers as an empty object: the inline fragment on Blob does not apply.
        if (!item.TryGetProperty("oid", out var oid) || oid.ValueKind != JsonValueKind.String)
        {
            return new RepositoryFile(null, null, Unreadable: true);
        }

        var blobId = oid.GetString();
        var binary = item.TryGetProperty("isBinary", out var isBinary) && isBinary.ValueKind == JsonValueKind.True;
        var truncated = item.TryGetProperty("isTruncated", out var isTruncated)
                        && isTruncated.ValueKind == JsonValueKind.True;

        if (binary || truncated)
        {
            return new RepositoryFile(null, blobId, Unreadable: true);
        }

        var text = item.TryGetProperty("text", out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

        return text is null
            ? new RepositoryFile(null, blobId, Unreadable: true)
            : new RepositoryFile(text, blobId, Unreadable: false);
    }

    public async Task<IReadOnlyList<RepositoryFolderEntry>?> FolderAsync(
        string repository,
        string commit,
        string path,
        CancellationToken cancellationToken = default)
    {
        var (owner, name) = Split(repository);

        using var document = await QueryAsync(
            FolderQuery,
            [
                GraphQlVariable.Text("owner", owner),
                GraphQlVariable.Text("name", name),
                GraphQlVariable.Text("expression", $"{commit}:{path}"),
            ],
            repository,
            cancellationToken);

        var project = RepositoryOf(document, repository);

        // A blob answers as an empty object: the inline fragment on Tree does not apply.
        if (!project.TryGetProperty("object", out var item) || item.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        if (!item.TryGetProperty("entries", out var entries) || entries.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        return
        [
            .. entries.EnumerateArray()
                .Select(entry => new RepositoryFolderEntry(
                    entry.TryGetProperty("name", out var entryName) ? entryName.GetString() ?? "" : "",
                    entry.TryGetProperty("type", out var type)
                        && string.Equals(type.GetString(), "tree", StringComparison.Ordinal),
                    entry.TryGetProperty("oid", out var oid) ? oid.GetString() : null)),
        ];
    }

    public async Task<RepositoryBranches> BranchesAsync(
        string repository,
        string text,
        CancellationToken cancellationToken = default)
    {
        var (owner, name) = Split(repository);

        using var document = await QueryAsync(
            BranchesQuery,
            [
                GraphQlVariable.Text("owner", owner),
                GraphQlVariable.Text("name", name),
                GraphQlVariable.Text("search", text),
            ],
            repository,
            cancellationToken);

        var project = RepositoryOf(document, repository);

        if (!project.TryGetProperty("refs", out var refs) || refs.ValueKind != JsonValueKind.Object)
        {
            return new RepositoryBranches([], false);
        }

        var names = refs.TryGetProperty("nodes", out var nodes) && nodes.ValueKind == JsonValueKind.Array
            ? nodes.EnumerateArray()
                .Select(node => node.TryGetProperty("name", out var branchName) ? branchName.GetString() : null)
                .OfType<string>()
                .ToList()
            : [];

        var more = refs.TryGetProperty("pageInfo", out var pageInfo)
                   && pageInfo.ValueKind == JsonValueKind.Object
                   && pageInfo.TryGetProperty("hasNextPage", out var hasNext)
                   && hasNext.ValueKind == JsonValueKind.True;

        return new RepositoryBranches(names, more);
    }

    private async Task<JsonDocument> QueryAsync(
        string query,
        IReadOnlyList<GraphQlVariable> variables,
        string repository,
        CancellationToken cancellationToken)
    {
        var json = await gh.GraphQlAsync(query, variables, cancellationToken);

        try
        {
            return JsonDocument.Parse(json);
        }
        catch (JsonException ex)
        {
            throw new GitHubCliException("GitHub returned a response that was not valid JSON.", ex);
        }
    }

    private static JsonElement RepositoryOf(JsonDocument document, string repository)
    {
        if (document.RootElement.TryGetProperty("data", out var data)
            && data.ValueKind == JsonValueKind.Object
            && data.TryGetProperty("repository", out var project)
            && project.ValueKind == JsonValueKind.Object)
        {
            return project;
        }

        throw new GitHubCliException(
            $"GitHub has no repository {repository} that this account can see.",
            notFound: true);
    }

    private static string? CommitOf(JsonElement reference) =>
        reference.ValueKind == JsonValueKind.Object
        && reference.TryGetProperty("target", out var target)
        && target.ValueKind == JsonValueKind.Object
        && target.TryGetProperty("oid", out var oid)
        && oid.ValueKind == JsonValueKind.String
            ? oid.GetString()
            : null;

    private static (string Owner, string Name) Split(string repository)
    {
        var parts = repository.Split('/', 2);

        return (parts[0], parts.Length > 1 ? parts[1] : "");
    }
}
