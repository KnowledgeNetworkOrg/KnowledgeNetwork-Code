using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using KnowledgeNetworkCode.Orchestration.Board;
using KnowledgeNetworkCode.Orchestration.Settings;
using Microsoft.Extensions.Logging;

namespace KnowledgeNetworkCode.Orchestration.GitHub;

/// <summary>
/// Raised when GitHub has no card a move or an archive named, such as one deleted on GitHub since
/// the board was drawn. Nothing was changed.
/// </summary>
public sealed class BoardCardNotFoundException(string itemId, bool isAfterCard, Exception? inner = null)
    : Exception($"GitHub has no card {itemId}.", inner)
{
    public string ItemId { get; } = itemId;

    /// <summary>
    /// True when the missing card is the one a drop landed after, rather than the card being moved.
    /// </summary>
    public bool IsAfterCard { get; } = isAfterCard;
}

/// <summary>
/// Changes a card on the project board: moves it to a column and a place in it, archives it, or
/// closes and reopens the issue behind it.
/// </summary>
/// <remarks>
/// <b>This is the tool writing to somebody's board, which is a different kind of act from
/// everything that reads one.</b> The board is GitHub's, and a person arranged it. So this writes
/// only where it has been told to, by name, and refuses rather than guesses when the name is not
/// one the board offers.
/// <para>
/// A column is chosen by <em>name</em> because a name is the only thing anyone sees; archiving
/// takes none. GitHub will not move a card unless it is given the option's id, so the names are
/// turned into ids here, against what the project actually offers, rather than anywhere a wrong
/// one could be invented.
/// </para>
/// <para>
/// Every change this tool makes to a card on somebody's board is made here;
/// <see cref="IGitHubBoardClient"/> only reads.
/// </para>
/// </remarks>
public interface IBoardStatusWriter
{
    /// <summary>
    /// Moves one card to the named column.
    /// </summary>
    /// <param name="projectId">
    /// The project the card is on, or null for the first listed board. A shown board may be another
    /// project than the first listed one, and its item ids belong to it.
    /// </param>
    /// <returns>
    /// False when the board has no column of that name — a settings mistake rather than a failure,
    /// and never a reason to stop whatever was being done at the time.
    /// </returns>
    /// <exception cref="GitHubCliException">GitHub refused the change, or could not be reached.</exception>
    /// <exception cref="ProjectBoardNotFoundException">The project could not be read.</exception>
    Task<bool> MoveAsync(
        string itemId,
        string statusName,
        CancellationToken cancellationToken = default,
        string? projectId = null);

    /// <summary>
    /// Puts one card at a place in a column, because a person dropped it there.
    /// </summary>
    /// <param name="statusName">
    /// The column it lands in: null when it stays in its own column, and the board's
    /// <see cref="ProjectBoard.UnsetColumnName"/> to clear its Status.
    /// </param>
    /// <param name="afterItemId">
    /// The card it lands after, or null for the top of the column. Unlike
    /// <see cref="MoveAsync(string, string, CancellationToken, string?)"/>, this always writes the order: a
    /// run moving its own card has no opinion about it.
    /// </param>
    /// <param name="projectId">The project the card is on, or null for the first listed board.</param>
    /// <remarks>
    /// The place is written before the column, so a failed column write leaves the card in its own
    /// column rather than moved and reported as not moved; its place there may have changed.
    /// </remarks>
    /// <returns>
    /// False when no card was named, the project has no Status field, or the column is not one of
    /// its options. The board still draws a column for a status that has stopped being an option,
    /// so a drop into one from another column is refused here.
    /// </returns>
    /// <exception cref="BoardCardNotFoundException">
    /// GitHub has no such card, or no card <paramref name="afterItemId"/>, and nothing was changed.
    /// </exception>
    /// <exception cref="GitHubCliException">GitHub refused the change, or could not be reached.</exception>
    /// <exception cref="ProjectBoardNotFoundException">The project could not be read.</exception>
    Task<bool> MoveAsync(
        string itemId,
        string? statusName,
        string? afterItemId,
        CancellationToken cancellationToken = default,
        string? projectId = null);

    /// <summary>Archives one card; it can be restored from the project's archived items on GitHub.</summary>
    /// <param name="projectId">The project the card is on, or null for the first listed board.</param>
    /// <returns>False when no card was named, or the project has no Status field.</returns>
    /// <exception cref="BoardCardNotFoundException">GitHub has no such card.</exception>
    /// <exception cref="GitHubCliException">GitHub refused the change, or could not be reached.</exception>
    /// <exception cref="ProjectBoardNotFoundException">The project could not be read.</exception>
    Task<bool> ArchiveAsync(
        string itemId,
        CancellationToken cancellationToken = default,
        string? projectId = null);

    /// <summary>Closes the issue behind a card as completed.</summary>
    /// <param name="projectId">The project the card is on, or null for the first listed board.</param>
    /// <returns>
    /// False when no card was named, the project has no Status field, or the card is not an issue
    /// on it.
    /// </returns>
    /// <exception cref="BoardCardNotFoundException">GitHub has no such card.</exception>
    /// <exception cref="GitHubCliException">GitHub refused the change, or could not be reached.</exception>
    /// <exception cref="ProjectBoardNotFoundException">The project could not be read.</exception>
    Task<bool> CloseIssueAsync(
        string itemId,
        CancellationToken cancellationToken = default,
        string? projectId = null);

    /// <summary>Reopens the issue behind a card.</summary>
    /// <param name="projectId">The project the card is on, or null for the first listed board.</param>
    /// <returns>
    /// False when no card was named, the project has no Status field, or the card is not an issue
    /// on it.
    /// </returns>
    /// <exception cref="BoardCardNotFoundException">GitHub has no such card.</exception>
    /// <exception cref="GitHubCliException">GitHub refused the change, or could not be reached.</exception>
    /// <exception cref="ProjectBoardNotFoundException">The project could not be read.</exception>
    Task<bool> ReopenIssueAsync(
        string itemId,
        CancellationToken cancellationToken = default,
        string? projectId = null);

    /// <summary>The node id of the project a card is on.</summary>
    /// <returns>
    /// Null when GitHub has no such card, or the node is not a project item. An item never changes
    /// project, so an id found is kept; a null is not.
    /// </returns>
    /// <exception cref="GitHubCliException">GitHub refused the question, or could not be reached.</exception>
    Task<string?> ProjectOfAsync(string itemId, CancellationToken cancellationToken = default);
}

public sealed class BoardStatusWriter(
    IGhCliRunner gh,
    IGitHubBoardClient board,
    // Not a fixed value: a checkout can pull a changed shared file while the tool is running, and
    // a card must never be moved on the project somebody just left.
    ListedBoards boards,
    ILogger<BoardStatusWriter> logger,
    TimeSpan? gateWait = null) : IBoardStatusWriter
{
    private const int DefaultGateWaitMinutes = 2;

    /// <summary>
    /// How long a board read may wait for the gate, in whole minutes unless a test shortens it.
    /// </summary>
    private readonly TimeSpan _gateWait = gateWait ?? TimeSpan.FromMinutes(DefaultGateWaitMinutes);

    private const string MutationTemplate = """
        mutation($project: ID!, $item: ID!, $field: ID!, $option: String!) {
          updateProjectV2ItemFieldValue(input: {
            projectId: $project
            itemId: $item
            fieldId: $field
            value: { singleSelectOptionId: $option }
          }) {
            projectV2Item { id }
          }
        }
        """;

    private const string ClearMutationTemplate = """
        mutation($project: ID!, $item: ID!, $field: ID!) {
          clearProjectV2ItemFieldValue(input: { projectId: $project, itemId: $item, fieldId: $field }) {
            projectV2Item { id }
          }
        }
        """;

    private const string ArchiveMutationTemplate = """
        mutation($project: ID!, $item: ID!) {
          archiveProjectV2Item(input: { projectId: $project, itemId: $item }) {
            item { id }
          }
        }
        """;

    // GitHub reads a missing afterId as the top, so `after` is left out rather than sent empty.
    private const string PositionMutationTemplate = """
        mutation($project: ID!, $item: ID!, $after: ID) {
          updateProjectV2ItemPosition(input: { projectId: $project, itemId: $item, afterId: $after }) {
            clientMutationId
          }
        }
        """;

    private const string ItemQueryTemplate = """
        query($item: ID!) {
          node(id: $item) {
            ... on ProjectV2Item {
              project { id }
              content {
                __typename
                ... on Issue { number repository { nameWithOwner } }
              }
            }
          }
        }
        """;

    /// <summary>What it takes to move or archive a card, once, for one project.</summary>
    private sealed record StatusField(
        string ProjectId,
        string FieldId,
        IReadOnlyList<BoardStatusOption> Options,
        string UnsetColumnName);

    /// <summary>
    /// The last answer for each board, kept so that moving or archiving several cards costs one
    /// board read rather than several.
    /// </summary>
    /// <remarks>
    /// Safe to hold because it is identifiers rather than content: which project, which field,
    /// which options. Renaming a column changes its name and not its id, so a stale entry moves
    /// cards to the right place under an old name. Only a column added since would be missed, and
    /// that case re-reads before giving up. A person's drop into a column reads afresh instead.
    /// Read without the gate and written under it. The same board can be held under two keys, by
    /// owner and number and by project id, which only costs a second read.
    /// </remarks>
    private readonly ConcurrentDictionary<string, StatusField> _known = new();

    /// <summary>The project each card was found on. A card never changes project.</summary>
    private readonly ConcurrentDictionary<string, string> _projects = new();

    /// <summary>One reader at a time, so two runs starting together do not both fetch the board.</summary>
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task<bool> MoveAsync(
        string itemId,
        string statusName,
        CancellationToken cancellationToken = default,
        string? projectId = null)
    {
        if (string.IsNullOrWhiteSpace(itemId) || string.IsNullOrWhiteSpace(statusName))
        {
            return false;
        }

        var (field, option) = await FindAsync(statusName, projectId, cancellationToken);

        if (field is null || option is null)
        {
            return false;
        }

        await SetStatusAsync(field, itemId, option, cancellationToken);

        return true;
    }

    public async Task<bool> MoveAsync(
        string itemId,
        string? statusName,
        string? afterItemId,
        CancellationToken cancellationToken = default,
        string? projectId = null)
    {
        if (string.IsNullOrWhiteSpace(itemId) || statusName is not null && string.IsNullOrWhiteSpace(statusName))
        {
            return false;
        }

        // Resolved once, so the place and the column are written to the same project. A drop into a
        // column names it as the board drew it just now, so the options are read fresh: matched
        // against an older read, a column renamed and another given its old name would send the
        // card into the renamed one, and GitHub would take it without a word. A person drops one
        // card at a time, so the read is cheap. A reorder names no column and needs only the project.
        var field = await ResolveAsync(reread: statusName is not null, projectId, cancellationToken);

        if (field is null)
        {
            return false;
        }

        // The column of cards with no Status is drawn by this tool and so is reached by clearing.
        var clears = string.Equals(statusName?.Trim(), field.UnsetColumnName, StringComparison.OrdinalIgnoreCase);
        var option = statusName is null || clears ? null : Find(field, statusName);

        if (statusName is not null && option is null && !clears)
        {
            logger.LogWarning(
                "The board offers no column called '{Status}', so the card was left where it was.",
                statusName);

            return false;
        }

        await PlaceAsync(field, itemId, afterItemId, cancellationToken);

        if (option is not null)
        {
            await SetStatusAsync(field, itemId, option, cancellationToken);
        }
        else if (clears)
        {
            await gh.GraphQlAsync(
                ClearMutationTemplate,
                [
                    GraphQlVariable.Text("project", field.ProjectId),
                    GraphQlVariable.Text("item", itemId),
                    GraphQlVariable.Text("field", field.FieldId),
                ],
                cancellationToken);

            logger.LogInformation("Cleared the Status of card {ItemId}.", itemId);
        }

        return true;
    }

    public Task<bool> CloseIssueAsync(
        string itemId,
        CancellationToken cancellationToken = default,
        string? projectId = null) =>
        IssueCommandAsync("close", itemId, ["--reason", "completed"], projectId, cancellationToken);

    public Task<bool> ReopenIssueAsync(
        string itemId,
        CancellationToken cancellationToken = default,
        string? projectId = null) =>
        IssueCommandAsync("reopen", itemId, [], projectId, cancellationToken);

    public async Task<bool> ArchiveAsync(
        string itemId,
        CancellationToken cancellationToken = default,
        string? projectId = null)
    {
        if (string.IsNullOrWhiteSpace(itemId))
        {
            return false;
        }

        var field = await ResolveAsync(reread: false, projectId, cancellationToken);

        if (field is null)
        {
            return false;
        }

        try
        {
            await gh.GraphQlAsync(
                ArchiveMutationTemplate,
                [
                    GraphQlVariable.Text("project", field.ProjectId),
                    GraphQlVariable.Text("item", itemId),
                ],
                cancellationToken);
        }
        catch (GitHubCliException ex) when (ex.NotFoundIds.Contains(itemId))
        {
            throw Gone(itemId, isAfterCard: false, ex);
        }

        logger.LogInformation("Archived card {ItemId}.", itemId);

        return true;
    }

    public async Task<string?> ProjectOfAsync(string itemId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(itemId))
        {
            return null;
        }

        if (_projects.TryGetValue(itemId, out var known))
        {
            return known;
        }

        string json;

        try
        {
            json = await gh.GraphQlAsync(
                ItemQueryTemplate,
                [GraphQlVariable.Text("item", itemId)],
                cancellationToken);
        }
        catch (GitHubCliException ex) when (ex.NotFound)
        {
            logger.LogInformation("GitHub has no card {ItemId}, so it is on no project.", itemId);

            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(json);

            var node = document.RootElement.GetProperty("data").GetProperty("node");

            if (node.ValueKind != JsonValueKind.Object
                || !node.TryGetProperty("project", out var project)
                || project.ValueKind != JsonValueKind.Object
                || project.GetProperty("id").GetString() is not { Length: > 0 } projectId)
            {
                logger.LogInformation("Card {ItemId} is not an item on a project.", itemId);

                return null;
            }

            return _projects[itemId] = projectId;
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            throw new GitHubCliException("GitHub returned a card that could not be read.", ex);
        }
    }

    private async Task PlaceAsync(
        StatusField field,
        string itemId,
        string? afterItemId,
        CancellationToken cancellationToken)
    {
        List<GraphQlVariable> variables =
        [
            GraphQlVariable.Text("project", field.ProjectId),
            GraphQlVariable.Text("item", itemId),
        ];

        if (!string.IsNullOrWhiteSpace(afterItemId))
        {
            variables.Add(GraphQlVariable.Text("after", afterItemId));
        }

        try
        {
            await gh.GraphQlAsync(PositionMutationTemplate, variables, cancellationToken);
        }
        // Two cards are named here, so only the id in GitHub's sentence says which one is gone. A
        // NOT_FOUND naming neither, such as the project's, stays GitHub's own failure.
        catch (GitHubCliException ex) when (ex.NotFoundIds.Contains(itemId))
        {
            throw Gone(itemId, isAfterCard: false, ex);
        }
        catch (GitHubCliException ex) when (afterItemId is not null && ex.NotFoundIds.Contains(afterItemId))
        {
            throw Gone(afterItemId, isAfterCard: true, ex);
        }

        logger.LogInformation("Placed card {ItemId} after {AfterItemId}.", itemId, afterItemId ?? "the top");
    }

    private BoardCardNotFoundException Gone(string itemId, bool isAfterCard, GitHubCliException inner)
    {
        logger.LogWarning("GitHub has no card {ItemId}, so nothing was changed.", itemId);

        return new BoardCardNotFoundException(itemId, isAfterCard, inner);
    }

    private async Task SetStatusAsync(
        StatusField field,
        string itemId,
        BoardStatusOption option,
        CancellationToken cancellationToken)
    {
        await gh.GraphQlAsync(
            MutationTemplate,
            [
                GraphQlVariable.Text("project", field.ProjectId),
                GraphQlVariable.Text("item", itemId),
                GraphQlVariable.Text("field", field.FieldId),
                GraphQlVariable.Text("option", option.Id),
            ],
            cancellationToken);

        logger.LogInformation("Moved card {ItemId} to {Status}.", itemId, option.Name);
    }

    private async Task<bool> IssueCommandAsync(
        string verb,
        string itemId,
        IReadOnlyList<string> extra,
        string? projectId,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(itemId)
            || await ResolveAsync(reread: false, projectId, cancellationToken) is not { } field
            || await FindIssueAsync(field, itemId, cancellationToken) is not { } issue)
        {
            return false;
        }

        await gh.RunAsync(
            [
                "issue", verb, issue.Number.ToString(CultureInfo.InvariantCulture),
                "--repo", issue.Repository,
                .. extra,
            ],
            cancellationToken);

        logger.LogInformation(
            "Ran `gh issue {Verb}` on {Repository}#{Number}.", verb, issue.Repository, issue.Number);

        return true;
    }

    /// <summary>
    /// The issue behind a card, or null unless the card is an issue on the project asked about.
    /// </summary>
    /// <remarks>
    /// Asked of GitHub rather than taken from the caller, so that only an item id this board was
    /// shown can close anything, and never a pull request or a draft.
    /// </remarks>
    private async Task<(string Repository, int Number)?> FindIssueAsync(
        StatusField field,
        string itemId,
        CancellationToken cancellationToken)
    {
        string json;

        try
        {
            json = await gh.GraphQlAsync(
                ItemQueryTemplate,
                [GraphQlVariable.Text("item", itemId)],
                cancellationToken);
        }
        catch (GitHubCliException ex) when (ex.NotFound)
        {
            // A deleted or made-up item id names no card, which is not a failure to reach GitHub,
            // and is said as a move or an archive says it.
            throw Gone(itemId, isAfterCard: false, ex);
        }

        try
        {
            using var document = JsonDocument.Parse(json);

            var node = document.RootElement.GetProperty("data").GetProperty("node");

            if (node.ValueKind != JsonValueKind.Object
                || !node.TryGetProperty("project", out var project)
                || project.ValueKind != JsonValueKind.Object
                || project.GetProperty("id").GetString() != field.ProjectId
                || !node.TryGetProperty("content", out var content)
                || content.ValueKind != JsonValueKind.Object
                || content.GetProperty("__typename").GetString() != "Issue"
                || content.GetProperty("repository").GetProperty("nameWithOwner").GetString()
                    is not { Length: > 0 } repository)
            {
                logger.LogWarning("Card {ItemId} is not an issue on this project, so it was left alone.", itemId);

                return null;
            }

            return (repository, content.GetProperty("number").GetInt32());
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            throw new GitHubCliException("GitHub returned a card that could not be read.", ex);
        }
    }

    /// <summary>The Status field and the option of that name; either is null when the board offers none.</summary>
    private async Task<(StatusField? Field, BoardStatusOption? Option)> FindAsync(
        string statusName,
        string? projectId,
        CancellationToken cancellationToken)
    {
        var field = await ResolveAsync(reread: false, projectId, cancellationToken);
        var option = Find(field, statusName);

        if (option is null)
        {
            // Possibly a column added since this was last read. Worth one more look before giving
            // up, because the alternative is a setting that is correct and silently does nothing.
            field = await ResolveAsync(reread: true, projectId, cancellationToken);
            option = Find(field, statusName);
        }

        if (field is null || option is null)
        {
            logger.LogWarning(
                "The board offers no column called '{Status}', so the card was left where it was.",
                statusName);
        }

        return (field, option);
    }

    /// <summary>
    /// The project's Status field, from the last read or from a fresh one.
    /// </summary>
    /// <remarks>
    /// Read through the board client rather than with a query of its own. The awkward part —
    /// GitHub keeps user-owned and organisation-owned projects under different query roots and
    /// treats the wrong guess as an error — is already solved there, and a second copy of it would
    /// be a second thing to get wrong.
    /// </remarks>
    private async Task<StatusField?> ResolveAsync(
        bool reread,
        string? projectId,
        CancellationToken cancellationToken)
    {
        var first = boards.First.Board;
        var owner = first.Owner;
        var number = first.ProjectNumber;
        var byId = !string.IsNullOrWhiteSpace(projectId);
        var lookup = byId
            ? $"id:{projectId}"
            : $"{owner}#{number}".ToLowerInvariant();

        if (!reread && _known.TryGetValue(lookup, out var cached))
        {
            return cached;
        }

        await EnterGateAsync(cancellationToken);

        try
        {
            var read = byId
                ? await board.GetBoardAsync(projectId!, cancellationToken)
                : await board.GetBoardAsync(owner, number, cancellationToken);

            if (read.StatusFieldId is not { Length: > 0 } fieldId || read.StatusChoices.Count == 0)
            {
                logger.LogWarning(
                    "Project {Project} has no Status field, so no card can be moved or archived.",
                    byId ? projectId : $"{number} owned by {owner}");

                return null;
            }

            return _known[lookup] = new StatusField(
                read.ProjectId, fieldId, read.StatusChoices, read.UnsetColumnName);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Takes the board gate, giving up with a sentence rather than waiting for ever behind a read
    /// that is stuck.
    /// </summary>
    /// <remarks>
    /// Throws rather than returning false: false already means the board has no such column, and a
    /// person dragging a card must not be told the column is gone when the board is merely busy.
    /// </remarks>
    private async Task EnterGateAsync(CancellationToken cancellationToken)
    {
        if (await _gate.WaitAsync(_gateWait, cancellationToken))
        {
            return;
        }

        throw new GitHubCliException(
            $"The board was busy for more than {DefaultGateWaitMinutes} minutes, so the card was not "
            + "moved. Try again.");
    }

    /// <summary>
    /// Matches a column by name, ignoring case, because a person typing "in review" means the
    /// column called "In review" and nothing else.
    /// </summary>
    private static BoardStatusOption? Find(StatusField? field, string statusName) =>
        field?.Options.FirstOrDefault(option =>
            string.Equals(option.Name, statusName.Trim(), StringComparison.OrdinalIgnoreCase));
}
