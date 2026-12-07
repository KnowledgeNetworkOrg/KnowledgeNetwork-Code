using System.Collections.Concurrent;
using System.Text.Json;
using KnowledgeNetworkCode.Orchestration.Board;
using Microsoft.Extensions.Logging;

namespace KnowledgeNetworkCode.Orchestration.GitHub;

/// <summary>Raised when the owner asked about has no project with the number asked about.</summary>
public sealed class ProjectBoardNotFoundException(string message, Exception? inner = null)
    : Exception(message, inner);

/// <summary>
/// Reads a GitHub project board.
/// </summary>
/// <remarks>
/// Reading only, and that stays true now that the tool can write: moving or archiving a card lives
/// next door in <see cref="IBoardStatusWriter"/>. Keeping them apart is what makes "what in this
/// tool changes somebody's board?" a question you can answer by looking rather than by searching.
/// </remarks>
public interface IGitHubBoardClient
{
    Task<ProjectBoard> GetBoardAsync(
        string owner,
        int projectNumber,
        CancellationToken cancellationToken = default);

    /// <summary>The project with this node id, wherever it lives.</summary>
    Task<ProjectBoard> GetBoardAsync(
        string projectId,
        CancellationToken cancellationToken = default);

    /// <summary>The owner and number behind a project's node id, so a caller can compare it to the listed boards.</summary>
    Task<ProjectLocation> ResolveProjectAsync(
        string projectId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// The project's archived items, read when the Done column's search opens so it can reach what
    /// the board no longer shows. Read only then, never with the board.
    /// </summary>
    Task<IReadOnlyList<ArchivedItem>> GetArchivedItemsAsync(
        string owner,
        int projectNumber,
        CancellationToken cancellationToken = default);

    /// <summary>The archived items of the project with this node id.</summary>
    Task<IReadOnlyList<ArchivedItem>> GetArchivedItemsAsync(
        string projectId,
        CancellationToken cancellationToken = default);

    /// <summary>Every project the app can show: the viewer's and the given owner's.</summary>
    Task<IReadOnlyList<ProjectSummary>> GetProjectsAsync(
        string owner,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Reads a GitHub project board by driving the GitHub CLI.
/// </summary>
/// <remarks>
/// Project boards are reachable only over GitHub's GraphQL API — the REST API does not cover
/// them at all — so this asks for the whole board in one document rather than assembling it from
/// several calls.
/// </remarks>
public sealed class GitHubBoardClient(
    IGhCliRunner gh, ILogger<GitHubBoardClient> logger, TimeProvider? time = null)
    : IGitHubBoardClient
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    /// <summary>
    /// <c>__OWNER_ROOT__</c> is replaced with <c>user</c> or <c>organization</c>. GitHub keeps
    /// user-owned and organisation-owned projects under separate query roots and treats the wrong
    /// guess as an error rather than an empty result, so the caller tries one and falls back.
    /// <para>
    /// The query asks only for single-select field values. Values of every other field type still
    /// appear in the response, as empty objects, and are skipped when parsing.
    /// </para>
    /// <para>
    /// The archived filter is written out rather than left to GitHub's default: the default is the
    /// same today, but it is GitHub's to change, and an archived card must never reach the board.
    /// </para>
    /// </summary>
    private const string QueryTemplate = """
        query($login: String!, $number: Int!, $after: String) {
          __OWNER_ROOT__(login: $login) {
            projectV2(number: $number) {
              id
              title
              url
              field(name: "Status") {
                ... on ProjectV2SingleSelectField { id name options { id name } }
              }
              archived: items(first: 1, archivedStates: [ARCHIVED]) { totalCount }
              items(first: 100, after: $after, archivedStates: [NOT_ARCHIVED]) {
                pageInfo { hasNextPage endCursor }
                nodes {
                  id
                  fieldValues(first: 20) {
                    nodes {
                      ... on ProjectV2ItemFieldSingleSelectValue {
                        name
                        field { ... on ProjectV2FieldCommon { name } }
                      }
                    }
                  }
                  content {
                    __typename
                    ... on Issue {
                      number title state url createdAt updatedAt closedAt
                      repository { nameWithOwner }
                      labels(first: 10) { nodes { name color } }
                      assignees(first: 10) { nodes { login } }
                    }
                    ... on PullRequest {
                      number title state url createdAt updatedAt closedAt
                      repository { nameWithOwner }
                    }
                    ... on DraftIssue { title createdAt updatedAt }
                  }
                }
              }
            }
          }
        }
        """;

    /// <summary>
    /// The Done column's search reaches items the board no longer shows, so this asks for the
    /// archived ones when it opens. Only what a card needs to be drawn and linked: an archived item
    /// never grows, so no labels or fields are read.
    /// </summary>
    private const string ArchivedQueryTemplate = """
        query($login: String!, $number: Int!, $after: String) {
          __OWNER_ROOT__(login: $login) {
            projectV2(number: $number) {
              items(first: 100, after: $after, archivedStates: [ARCHIVED]) {
                pageInfo { hasNextPage endCursor }
                nodes {
                  content {
                    __typename
                    ... on Issue {
                      number title state url
                      repository { nameWithOwner }
                    }
                    ... on PullRequest {
                      number title state url
                      repository { nameWithOwner }
                    }
                  }
                }
              }
            }
          }
        }
        """;

    /// <summary>
    /// The viewer's and the given owner's projects. GitHub keeps the two under different roots
    /// and treats a wrong guess as an error, so they are asked for separately and merged by id.
    /// </summary>
    private const string ViewerProjectsQuery = """
        query($after: String) {
          viewer {
            projectsV2(first: 100, after: $after) {
              pageInfo { hasNextPage endCursor }
              nodes {
                id
                number
                title
                owner { ... on User { login } ... on Organization { login } }
                views(first: 1) { nodes { layout } }
                repositories(first: 1) { nodes { nameWithOwner } }
                openItems: items(first: 1, query: "is:open") { totalCount }
              }
            }
          }
        }
        """;

    private const string OwnerProjectsQuery = """
        query($login: String!, $after: String) {
          __OWNER_ROOT__(login: $login) {
            projectsV2(first: 100, after: $after) {
              pageInfo { hasNextPage endCursor }
              nodes {
                id
                number
                title
                owner { ... on User { login } ... on Organization { login } }
                views(first: 1) { nodes { layout } }
                repositories(first: 1) { nodes { nameWithOwner } }
                openItems: items(first: 1, query: "is:open") { totalCount }
              }
            }
          }
        }
        """;

    /// <summary>The project's owner and number, so a project named by node id reads through the same path as one named by owner and number.</summary>
    private const string ProjectLocationQuery = """
        query($id: ID!) {
          node(id: $id) {
            ... on ProjectV2 {
              number
              owner { ... on User { login } ... on Organization { login } }
            }
          }
        }
        """;

    private const string StatusFieldName = "Status";
    private const string PriorityFieldName = "Priority";
    private const string SizeFieldName = "Size";

    /// <summary>
    /// The query root that answered for each owner, so only an owner's first successful read
    /// guesses. The board is read every 30 seconds, and without this every read asked as a user
    /// first: an organisation's board paid a failed request, and a warning in the log, each time.
    /// Matched ignoring case, as GitHub matches logins. The client is a singleton, so reads overlap.
    /// </summary>
    private readonly ConcurrentDictionary<string, string> ownerRoots = new(StringComparer.OrdinalIgnoreCase);

    public async Task<ProjectBoard> GetBoardAsync(
        string owner,
        int projectNumber,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(owner))
        {
            throw new ProjectBoardNotFoundException(
                "No board owner is configured. Set Board:Owner to the GitHub login that owns the project.");
        }

        var (ownerRoot, page) = await FetchFirstPageAsync(owner, projectNumber, QueryTemplate, cancellationToken);

        var cards = new List<BoardCard>();
        string? projectId = null;
        string? title = null;
        string? url = null;
        int? archivedCount = null;
        string? statusFieldId = null;
        IReadOnlyList<BoardStatusOption> statusChoices = [];

        // Each page is disposed as soon as it has been read, before the next one is fetched, so
        // only one response document is ever held in memory however large the board grows.
        while (true)
        {
            string? after = null;

            try
            {
                if (!TryGetProject(page, ownerRoot, out var project))
                {
                    throw new ProjectBoardNotFoundException(
                        $"'{owner}' has no project number {projectNumber}.");
                }

                projectId ??= project.GetProperty("id").GetString();
                title ??= project.GetProperty("title").GetString();
                url ??= project.TryGetProperty("url", out var projectUrl) ? projectUrl.GetString() : null;

                // The project's own total, repeated on every page, so only the first page is read.
                if (archivedCount is null
                    && project.TryGetProperty("archived", out var archived)
                    && archived.ValueKind == JsonValueKind.Object
                    && archived.TryGetProperty("totalCount", out var totalCount)
                    && totalCount.ValueKind == JsonValueKind.Number)
                {
                    archivedCount = totalCount.GetInt32();
                }

                if (statusChoices.Count == 0)
                {
                    (statusFieldId, statusChoices) = ReadStatusField(project);
                }

                var items = project.GetProperty("items");

                foreach (var node in items.GetProperty("nodes").EnumerateArray())
                {
                    var card = ReadCard(node);
                    if (card is not null)
                    {
                        cards.Add(card with { BoardOwner = owner, BoardNumber = projectNumber });
                    }
                }

                var pageInfo = items.GetProperty("pageInfo");

                if (!pageInfo.GetProperty("hasNextPage").GetBoolean())
                {
                    break;
                }

                after = pageInfo.GetProperty("endCursor").GetString();
            }
            finally
            {
                page.Dispose();
            }

            page = await QueryAsync(ownerRoot, QueryTemplate, owner, projectNumber, after, cancellationToken);
        }

        logger.LogInformation(
            "Read {CardCount} card(s) from project {ProjectNumber} owned by {Owner}.",
            cards.Count, projectNumber, owner);

        return new ProjectBoard
        {
            ProjectId = projectId ?? "",
            Title = title ?? "",
            Url = url,
            ArchivedCount = archivedCount ?? 0,
            Columns = BuildColumns(cards, [.. statusChoices.Select(choice => choice.Name)]),
            StatusFieldId = statusFieldId,
            StatusChoices = statusChoices,
            FetchedAt = _time.GetUtcNow(),
        };
    }

    public async Task<ProjectBoard> GetBoardAsync(
        string projectId,
        CancellationToken cancellationToken = default)
    {
        var location = await ResolveProjectAsync(projectId, cancellationToken);

        return await GetBoardAsync(location.Owner, location.Number, cancellationToken);
    }

    public async Task<IReadOnlyList<ProjectSummary>> GetProjectsAsync(
        string owner,
        CancellationToken cancellationToken = default)
    {
        var projects = new List<ProjectSummary>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        void Add(IEnumerable<ProjectSummary> found)
        {
            foreach (var project in found)
            {
                if (seen.Add(project.Id))
                {
                    projects.Add(project);
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(owner))
        {
            Add(await ReadOwnerProjectsAsync(owner, cancellationToken));
        }

        Add(await ReadProjectsAsync(ViewerProjectsQuery, login: null, root: "viewer", cancellationToken));

        return projects;
    }

    public async Task<IReadOnlyList<ArchivedItem>> GetArchivedItemsAsync(
        string projectId,
        CancellationToken cancellationToken = default)
    {
        var location = await ResolveProjectAsync(projectId, cancellationToken);

        return await GetArchivedItemsAsync(location.Owner, location.Number, cancellationToken);
    }

    /// <summary>The owner and number behind a project's node id, through GitHub's own <c>node</c> query.</summary>
    public async Task<ProjectLocation> ResolveProjectAsync(
        string projectId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(projectId))
        {
            throw new ProjectBoardNotFoundException("No project was named.");
        }

        JsonDocument document;

        try
        {
            document = await QueryDocumentAsync(
                ProjectLocationQuery,
                [GraphQlVariable.Text("id", projectId)],
                cancellationToken);
        }
        catch (GitHubCliException ex) when (ex.NotFound)
        {
            // GitHub answers an id it has no node for with an error and a failed exit, not a null:
            // a deleted board, or one this account can no longer see.
            throw new ProjectBoardNotFoundException($"GitHub has no project {projectId}.", ex);
        }

        using var _ = document;

        if (!document.RootElement.TryGetProperty("data", out var data)
            || !data.TryGetProperty("node", out var node)
            || node.ValueKind != JsonValueKind.Object
            || !node.TryGetProperty("number", out var number)
            || number.ValueKind != JsonValueKind.Number
            || !TryReadOwner(node, out var owner))
        {
            throw new ProjectBoardNotFoundException($"GitHub has no project {projectId}.");
        }

        return new ProjectLocation(owner!, number.GetInt32());
    }

    private async Task<List<ProjectSummary>> ReadOwnerProjectsAsync(
        string owner,
        CancellationToken cancellationToken)
    {
        if (ownerRoots.TryGetValue(owner, out var known))
        {
            try
            {
                return await ReadProjectsAsync(OwnerProjectsQuery, owner, known, cancellationToken);
            }
            catch (GitHubCliException ex) when (IsUnknownOwner(ex))
            {
                ownerRoots.TryRemove(KeyValuePair.Create(owner, known));
            }
        }

        try
        {
            var asUser = await ReadProjectsAsync(OwnerProjectsQuery, owner, "user", cancellationToken);
            ownerRoots[owner] = "user";

            return asUser;
        }
        catch (GitHubCliException ex) when (IsUnknownOwner(ex))
        {
            // The login is an organisation, not a user: ask under the other root.
        }

        var asOrganization = await ReadProjectsAsync(
            OwnerProjectsQuery, owner, "organization", cancellationToken);
        ownerRoots[owner] = "organization";

        return asOrganization;
    }

    private async Task<List<ProjectSummary>> ReadProjectsAsync(
        string template,
        string? login,
        string root,
        CancellationToken cancellationToken)
    {
        var projects = new List<ProjectSummary>();
        string? after = null;

        while (true)
        {
            var variables = new List<GraphQlVariable>();

            if (login is not null)
            {
                variables.Add(GraphQlVariable.Text("login", login));
            }

            if (!string.IsNullOrEmpty(after))
            {
                variables.Add(GraphQlVariable.Text("after", after));
            }

            var query = login is null ? template : template.Replace("__OWNER_ROOT__", root);

            using var document = await QueryDocumentAsync(query, variables, cancellationToken);

            var data = document.RootElement.GetProperty("data");
            var holder = login is null ? data.GetProperty("viewer") : data.GetProperty(root);

            if (holder.ValueKind != JsonValueKind.Object)
            {
                break;
            }

            var connection = holder.GetProperty("projectsV2");

            foreach (var node in connection.GetProperty("nodes").EnumerateArray())
            {
                if (ReadProject(node) is { } project)
                {
                    projects.Add(project);
                }
            }

            var pageInfo = connection.GetProperty("pageInfo");

            if (!pageInfo.GetProperty("hasNextPage").GetBoolean())
            {
                break;
            }

            after = pageInfo.GetProperty("endCursor").GetString();
        }

        return projects;
    }

    private async Task<JsonDocument> QueryDocumentAsync(
        string query,
        IReadOnlyList<GraphQlVariable> variables,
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

    private static ProjectSummary? ReadProject(JsonElement node)
    {
        var id = node.TryGetProperty("id", out var projectId) ? projectId.GetString() : null;
        var title = node.TryGetProperty("title", out var projectTitle) ? projectTitle.GetString() : null;

        if (id is null || title is null)
        {
            return null;
        }

        TryReadOwner(node, out var owner);

        int? number = node.TryGetProperty("number", out var projectNumber)
                      && projectNumber.ValueKind == JsonValueKind.Number
            ? projectNumber.GetInt32()
            : null;

        string? layout = null;

        if (node.TryGetProperty("views", out var views)
            && views.ValueKind == JsonValueKind.Object
            && views.TryGetProperty("nodes", out var viewNodes)
            && viewNodes.ValueKind == JsonValueKind.Array)
        {
            var first = viewNodes.EnumerateArray().FirstOrDefault();

            if (first.ValueKind == JsonValueKind.Object
                && first.TryGetProperty("layout", out var value)
                && value.GetString() is { Length: > 0 } name)
            {
                layout = (name.EndsWith("_LAYOUT", StringComparison.Ordinal) ? name[..^7] : name)
                    .ToLowerInvariant();
            }
        }

        string? repository = null;

        if (node.TryGetProperty("repositories", out var repositories)
            && repositories.ValueKind == JsonValueKind.Object
            && repositories.TryGetProperty("nodes", out var repositoryNodes)
            && repositoryNodes.ValueKind == JsonValueKind.Array)
        {
            var first = repositoryNodes.EnumerateArray().FirstOrDefault();

            if (first.ValueKind == JsonValueKind.Object
                && first.TryGetProperty("nameWithOwner", out var name))
            {
                repository = name.GetString();
            }
        }

        var open = 0;

        if (node.TryGetProperty("openItems", out var openItems)
            && openItems.ValueKind == JsonValueKind.Object
            && openItems.TryGetProperty("totalCount", out var totalCount)
            && totalCount.ValueKind == JsonValueKind.Number)
        {
            open = totalCount.GetInt32();
        }

        return new ProjectSummary
        {
            Id = id,
            Title = title,
            Owner = owner,
            Number = number,
            Layout = layout,
            Repository = repository,
            Open = open,
        };
    }

    private static bool TryReadOwner(JsonElement node, out string? owner)
    {
        owner = null;

        if (!node.TryGetProperty("owner", out var ownerNode)
            || ownerNode.ValueKind != JsonValueKind.Object
            || !ownerNode.TryGetProperty("login", out var login))
        {
            return false;
        }

        owner = login.GetString();

        return owner is not null;
    }

    public async Task<IReadOnlyList<ArchivedItem>> GetArchivedItemsAsync(
        string owner,
        int projectNumber,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(owner))
        {
            throw new ProjectBoardNotFoundException(
                "No board owner is configured. Set Board:Owner to the GitHub login that owns the project.");
        }

        var (ownerRoot, page) = await FetchFirstPageAsync(
            owner, projectNumber, ArchivedQueryTemplate, cancellationToken);

        var items = new List<ArchivedItem>();

        while (true)
        {
            string? after = null;

            try
            {
                if (!TryGetProject(page, ownerRoot, out var project))
                {
                    throw new ProjectBoardNotFoundException(
                        $"'{owner}' has no project number {projectNumber}.");
                }

                var listed = project.GetProperty("items");

                foreach (var node in listed.GetProperty("nodes").EnumerateArray())
                {
                    var item = ReadArchivedItem(node);
                    if (item is not null)
                    {
                        items.Add(item);
                    }
                }

                var pageInfo = listed.GetProperty("pageInfo");

                if (!pageInfo.GetProperty("hasNextPage").GetBoolean())
                {
                    break;
                }

                after = pageInfo.GetProperty("endCursor").GetString();
            }
            finally
            {
                page.Dispose();
            }

            page = await QueryAsync(ownerRoot, ArchivedQueryTemplate, owner, projectNumber, after, cancellationToken);
        }

        logger.LogInformation(
            "Read {ItemCount} archived item(s) from project {ProjectNumber} owned by {Owner}.",
            items.Count, projectNumber, owner);

        return items;
    }

    /// <summary>
    /// Asks for the first page under the root that answered for this owner before, or guesses when
    /// none has. The root that answers is reused for every later page, and remembered for the next
    /// read. The template is the board's, or the archived read's: both answer under the same roots
    /// and hold a <c>projectV2</c>, so the root remembered by one serves the other.
    /// </summary>
    private async Task<(string OwnerRoot, JsonDocument Page)> FetchFirstPageAsync(
        string owner,
        int projectNumber,
        string template,
        CancellationToken cancellationToken)
    {
        if (ownerRoots.TryGetValue(owner, out var known))
        {
            JsonDocument? page = null;

            try
            {
                page = await QueryAsync(known, template, owner, projectNumber, after: null, cancellationToken);
            }
            catch (GitHubCliException ex) when (IsMissingProject(ex))
            {
                throw NoSuchProject(owner, projectNumber, ex);
            }
            catch (GitHubCliException ex) when (IsUnknownOwner(ex))
            {
                // Forgotten below.
            }

            if (page is not null)
            {
                if (TryGetProject(page, known, out _))
                {
                    return (known, page);
                }

                var resolved = OwnerResolved(page, known);
                page.Dispose();

                if (resolved)
                {
                    throw NoSuchProject(owner, projectNumber);
                }
            }

            // The login no longer answers where it did: renamed, deleted, or turned into the other
            // kind of account. Forget the root, unless another read has already put a newer one in
            // its place, and guess again, so a stale root never fails every later read too.
            ownerRoots.TryRemove(KeyValuePair.Create(owner, known));
        }

        var first = await GuessFirstPageAsync(owner, projectNumber, template, cancellationToken);

        // Only a root that holds the project is remembered. The guess hands back the organisation
        // page however it answered, and an empty one would be forgotten on the next read anyway.
        if (TryGetProject(first.Page, first.OwnerRoot, out _))
        {
            ownerRoots[owner] = first.OwnerRoot;
        }

        return first;
    }

    /// <summary>
    /// Asks for the first page as a user-owned project, then as an organisation-owned one.
    /// </summary>
    private async Task<(string OwnerRoot, JsonDocument Page)> GuessFirstPageAsync(
        string owner,
        int projectNumber,
        string template,
        CancellationToken cancellationToken)
    {
        try
        {
            var asUser = await QueryAsync("user", template, owner, projectNumber, after: null, cancellationToken);

            if (TryGetProject(asUser, "user", out _))
            {
                return ("user", asUser);
            }

            var isAUser = OwnerResolved(asUser, "user");
            asUser.Dispose();

            if (isAUser)
            {
                throw NoSuchProject(owner, projectNumber);
            }
        }
        catch (GitHubCliException ex) when (IsMissingProject(ex))
        {
            // The login is real and the number is not. Worth separating, because falling through to
            // the organisation attempt would fail with "could not resolve to an Organization" and
            // blame the account name for a mistake in the number.
            throw NoSuchProject(owner, projectNumber, ex);
        }
        catch (GitHubCliException ex)
        {
            logger.LogDebug(ex, "'{Owner}' did not resolve as a user; trying as an organisation.", owner);
        }

        try
        {
            return ("organization",
                await QueryAsync("organization", template, owner, projectNumber, after: null, cancellationToken));
        }
        catch (GitHubCliException ex) when (IsMissingProject(ex))
        {
            throw NoSuchProject(owner, projectNumber, ex);
        }
        catch (GitHubCliException ex) when (IsUnknownOwner(ex))
        {
            // Neither root knows this login. A wrong name, not a broken connection, and it should
            // not be reported as though GitHub were unreachable.
            throw new ProjectBoardNotFoundException(
                $"There is no GitHub user or organisation called '{owner}'.", ex);
        }
    }

    /// <summary>
    /// GitHub answers a missing project with a success body <em>and</em> an error, and the CLI
    /// treats that as a failure. So the only reliable signal is the sentence it wrote.
    /// </summary>
    private static bool IsMissingProject(GitHubCliException ex) =>
        ex.Message.Contains("resolve to a ProjectV2", StringComparison.OrdinalIgnoreCase);

    private static bool IsUnknownOwner(GitHubCliException ex) =>
        ex.Message.Contains("resolve to an Organization", StringComparison.OrdinalIgnoreCase)
        || ex.Message.Contains("resolve to a User", StringComparison.OrdinalIgnoreCase);

    private static ProjectBoardNotFoundException NoSuchProject(
        string owner, int projectNumber, Exception? inner = null) =>
        new($"'{owner}' has no project number {projectNumber}. "
            + "That number is the one in the project's own URL, not its id.", inner);

    /// <summary>
    /// Whether the login exists under this query root at all, as opposed to existing without the
    /// project asked for. GitHub answers both with a success and a null, so they read alike.
    /// </summary>
    private static bool OwnerResolved(JsonDocument document, string ownerRoot) =>
        document.RootElement.TryGetProperty("data", out var data)
        && data.TryGetProperty(ownerRoot, out var owner)
        && owner.ValueKind == JsonValueKind.Object;

    private async Task<JsonDocument> QueryAsync(
        string ownerRoot,
        string template,
        string login,
        int projectNumber,
        string? after,
        CancellationToken cancellationToken)
    {
        var variables = new List<GraphQlVariable>
        {
            GraphQlVariable.Text("login", login),
            GraphQlVariable.Number("number", projectNumber),
        };

        if (!string.IsNullOrEmpty(after))
        {
            variables.Add(GraphQlVariable.Text("after", after));
        }

        var json = await gh.GraphQlAsync(
            template.Replace("__OWNER_ROOT__", ownerRoot),
            variables,
            cancellationToken);

        try
        {
            return JsonDocument.Parse(json);
        }
        catch (JsonException ex)
        {
            throw new GitHubCliException("GitHub returned a response that was not valid JSON.", ex);
        }
    }

    private static bool TryGetProject(JsonDocument document, string ownerRoot, out JsonElement project)
    {
        project = default;

        return document.RootElement.TryGetProperty("data", out var data)
            && data.TryGetProperty(ownerRoot, out var owner)
            && owner.ValueKind == JsonValueKind.Object
            && owner.TryGetProperty("projectV2", out project)
            && project.ValueKind == JsonValueKind.Object;
    }

    /// <summary>
    /// The Status field and its options, in the order the project defines them. That order is the
    /// column order on the board, and it is the only reason empty columns can still be drawn.
    /// </summary>
    /// <remarks>
    /// The ids are fetched alongside the names because moving a card needs them and drawing one
    /// does not. Asking for both in the query already being made costs nothing; asking separately
    /// later would mean a second round trip, or a second copy of the awkward part above — GitHub
    /// keeps user-owned and organisation-owned projects under different query roots.
    /// </remarks>
    private static (string? FieldId, IReadOnlyList<BoardStatusOption> Options) ReadStatusField(
        JsonElement project)
    {
        if (!project.TryGetProperty("field", out var field)
            || field.ValueKind != JsonValueKind.Object
            || !field.TryGetProperty("options", out var options))
        {
            return (null, []);
        }

        var fieldId = field.TryGetProperty("id", out var id) ? id.GetString() : null;

        var read = options.EnumerateArray()
            .Select(option => (
                Id: option.TryGetProperty("id", out var optionId) ? optionId.GetString() : null,
                Name: option.TryGetProperty("name", out var name) ? name.GetString() : null))
            .Where(option => option.Id is not null && option.Name is not null)
            .Select(option => new BoardStatusOption(option.Id!, option.Name!))
            .ToList();

        return (fieldId, read);
    }

    private static BoardCard? ReadCard(JsonElement item)
    {
        var itemId = item.GetProperty("id").GetString();

        if (itemId is null)
        {
            return null;
        }

        // Content is null when the underlying issue sits in a repository this token cannot read.
        if (!item.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var singleSelects = ReadSingleSelectValues(item);

        return new BoardCard
        {
            ItemId = itemId,
            Number = content.TryGetProperty("number", out var number) && number.ValueKind == JsonValueKind.Number
                ? number.GetInt32()
                : null,
            Title = content.TryGetProperty("title", out var title) ? title.GetString() ?? "" : "",
            State = content.TryGetProperty("state", out var state) ? state.GetString() : null,
            // An issue and a pull request carry the same fields, so only the type tells them apart.
            IsPullRequest = content.TryGetProperty("__typename", out var type)
                            && string.Equals(type.GetString(), "PullRequest", StringComparison.Ordinal),
            Url = content.TryGetProperty("url", out var url) ? url.GetString() : null,
            CreatedAt = content.TryGetProperty("createdAt", out var createdAt) ? createdAt.GetString() : null,
            UpdatedAt = content.TryGetProperty("updatedAt", out var updatedAt) ? updatedAt.GetString() : null,
            ClosedAt = content.TryGetProperty("closedAt", out var closedAt) ? closedAt.GetString() : null,
            Repository = content.TryGetProperty("repository", out var repository)
                         && repository.ValueKind == JsonValueKind.Object
                ? repository.GetProperty("nameWithOwner").GetString()
                : null,
            Status = singleSelects.GetValueOrDefault(StatusFieldName),
            Priority = singleSelects.GetValueOrDefault(PriorityFieldName),
            Size = singleSelects.GetValueOrDefault(SizeFieldName),
            Labels = ReadLabels(content),
            Assignees = ReadConnectionNames(content, "assignees", "login"),
        };
    }

    /// <summary>
    /// One archived item, or null when it cannot be drawn: a draft has no number or link, and an
    /// item whose content this token cannot read has neither either.
    /// </summary>
    private static ArchivedItem? ReadArchivedItem(JsonElement node)
    {
        if (!node.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        if (!content.TryGetProperty("number", out var number) || number.ValueKind != JsonValueKind.Number)
        {
            return null;
        }

        var url = content.TryGetProperty("url", out var itemUrl) ? itemUrl.GetString() : null;

        var repository = content.TryGetProperty("repository", out var repo)
                         && repo.ValueKind == JsonValueKind.Object
            ? repo.GetProperty("nameWithOwner").GetString()
            : null;

        if (url is null || repository is null)
        {
            return null;
        }

        return new ArchivedItem
        {
            Number = number.GetInt32(),
            Title = content.TryGetProperty("title", out var title) ? title.GetString() ?? "" : "",
            Url = url,
            Repository = repository,
            State = content.TryGetProperty("state", out var state) ? state.GetString() : null,
        };
    }

    private static Dictionary<string, string> ReadSingleSelectValues(JsonElement item)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        if (!item.TryGetProperty("fieldValues", out var fieldValues)
            || fieldValues.ValueKind != JsonValueKind.Object)
        {
            return values;
        }

        foreach (var value in fieldValues.GetProperty("nodes").EnumerateArray())
        {
            // Non single-select values come back as empty objects and carry neither property.
            if (!value.TryGetProperty("field", out var field)
                || !value.TryGetProperty("name", out var selected))
            {
                continue;
            }

            var fieldName = field.TryGetProperty("name", out var name) ? name.GetString() : null;
            var selectedName = selected.GetString();

            if (fieldName is not null && selectedName is not null)
            {
                values[fieldName] = selectedName;
            }
        }

        return values;
    }

    private static IReadOnlyList<string> ReadConnectionNames(
        JsonElement content,
        string connectionName,
        string propertyName)
    {
        if (!content.TryGetProperty(connectionName, out var connection)
            || connection.ValueKind != JsonValueKind.Object)
        {
            return [];
        }

        return connection.GetProperty("nodes").EnumerateArray()
            .Select(node => node.TryGetProperty(propertyName, out var value) ? value.GetString() : null)
            .OfType<string>()
            .ToList();
    }

    private static IReadOnlyList<BoardLabel> ReadLabels(JsonElement content)
    {
        if (!content.TryGetProperty("labels", out var connection)
            || connection.ValueKind != JsonValueKind.Object)
        {
            return [];
        }

        return connection.GetProperty("nodes").EnumerateArray()
            .Select(node => (
                Name: node.TryGetProperty("name", out var name) ? name.GetString() : null,
                Color: node.TryGetProperty("color", out var color) && color.ValueKind == JsonValueKind.String
                    ? color.GetString()
                    : null))
            .Where(label => label.Name is not null)
            .Select(label => new BoardLabel(label.Name!, label.Color))
            .ToList();
    }

    /// <summary>
    /// Groups cards into the project's own column order. Cards with no Status lead, matching how
    /// GitHub itself presents them; any status not among the field's options is appended rather
    /// than dropped, so a renamed column never silently loses its cards.
    /// </summary>
    private static IReadOnlyList<BoardColumn> BuildColumns(
        IReadOnlyList<BoardCard> cards,
        IReadOnlyList<string> statusOptions)
    {
        // Unset cards are kept out of the lookup, which a real option may share a name with.
        var byStatus = cards
            .Where(card => card.Status is not null)
            .ToLookup(card => card.Status!, StringComparer.OrdinalIgnoreCase);

        var columns = new List<BoardColumn>();
        var unplaced = cards.Where(card => card.Status is null).ToList();

        if (unplaced.Count > 0)
        {
            columns.Add(new BoardColumn
            {
                Name = ProjectBoard.UnsetColumnNameAmong(statusOptions),
                Cards = unplaced,
            });
        }

        foreach (var option in statusOptions)
        {
            columns.Add(new BoardColumn { Name = option, Cards = byStatus[option].ToList() });
        }

        var known = new HashSet<string>(statusOptions, StringComparer.OrdinalIgnoreCase);

        foreach (var group in byStatus.Where(group => !known.Contains(group.Key)))
        {
            columns.Add(new BoardColumn { Name = group.Key, Cards = group.ToList() });
        }

        return columns;
    }
}
