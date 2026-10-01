using KnowledgeNetwork.Orchestration.Board;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace KnowledgeNetwork.Orchestration.GitHub;

/// <summary>
/// Changes a card on the project board: moves it to a column, or archives it.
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
    /// <returns>
    /// False when the board has no column of that name — a settings mistake rather than a failure,
    /// and never a reason to stop whatever was being done at the time.
    /// </returns>
    /// <exception cref="GitHubCliException">GitHub refused the change, or could not be reached.</exception>
    /// <exception cref="ProjectBoardNotFoundException">The configured project could not be read.</exception>
    Task<bool> MoveAsync(string itemId, string statusName, CancellationToken cancellationToken = default);

    /// <summary>Archives one card; it can be restored from the project's archived items on GitHub.</summary>
    /// <returns>False when no card was named, or the project has no Status field.</returns>
    /// <exception cref="GitHubCliException">GitHub refused the change, or could not be reached.</exception>
    /// <exception cref="ProjectBoardNotFoundException">The configured project could not be read.</exception>
    Task<bool> ArchiveAsync(string itemId, CancellationToken cancellationToken = default);
}

public sealed class BoardStatusWriter(
    IGhCliRunner gh,
    IGitHubBoardClient board,
    // A monitor rather than a fixed value: the board can be repointed from the settings page while
    // the tool is running, and a card must never be moved on the project somebody just left.
    IOptionsMonitor<BoardOptions> options,
    ILogger<BoardStatusWriter> logger) : IBoardStatusWriter
{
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

    private const string ArchiveMutationTemplate = """
        mutation($project: ID!, $item: ID!) {
          archiveProjectV2Item(input: { projectId: $project, itemId: $item }) {
            item { id }
          }
        }
        """;

    /// <summary>What it takes to move or archive a card, once, for one project.</summary>
    private sealed record StatusField(
        string Owner,
        int ProjectNumber,
        string ProjectId,
        string FieldId,
        IReadOnlyList<BoardStatusOption> Options);

    /// <summary>
    /// The last answer, kept so that moving or archiving several cards costs one board read rather
    /// than several.
    /// </summary>
    /// <remarks>
    /// Safe to hold because it is identifiers rather than content: which project, which field,
    /// which options. Renaming a column changes its name and not its id, so a stale entry moves
    /// cards to the right place under an old name. Only a column added since would be missed, and
    /// that case re-reads before giving up.
    /// </remarks>
    private StatusField? _known;

    /// <summary>One reader at a time, so two runs starting together do not both fetch the board.</summary>
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task<bool> MoveAsync(
        string itemId,
        string statusName,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(itemId) || string.IsNullOrWhiteSpace(statusName))
        {
            return false;
        }

        var field = await ResolveAsync(reread: false, cancellationToken);
        var option = Find(field, statusName);

        if (option is null)
        {
            // Possibly a column added since this was last read. Worth one more look before giving
            // up, because the alternative is a setting that is correct and silently does nothing.
            field = await ResolveAsync(reread: true, cancellationToken);
            option = Find(field, statusName);
        }

        if (field is null || option is null)
        {
            logger.LogWarning(
                "The board offers no column called '{Status}', so the card was left where it was.",
                statusName);

            return false;
        }

        await gh.RunAsync(
            [
                "api", "graphql",
                "-f", $"project={field.ProjectId}",
                "-f", $"item={itemId}",
                "-f", $"field={field.FieldId}",
                "-f", $"option={option.Id}",
                "-f", $"query={MutationTemplate}",
            ],
            cancellationToken);

        logger.LogInformation("Moved card {ItemId} to {Status}.", itemId, option.Name);

        return true;
    }

    public async Task<bool> ArchiveAsync(string itemId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(itemId))
        {
            return false;
        }

        var field = await ResolveAsync(reread: false, cancellationToken);

        if (field is null)
        {
            return false;
        }

        await gh.RunAsync(
            [
                "api", "graphql",
                "-f", $"project={field.ProjectId}",
                "-f", $"item={itemId}",
                "-f", $"query={ArchiveMutationTemplate}",
            ],
            cancellationToken);

        logger.LogInformation("Archived card {ItemId}.", itemId);

        return true;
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
    private async Task<StatusField?> ResolveAsync(bool reread, CancellationToken cancellationToken)
    {
        var owner = options.CurrentValue.Owner;
        var number = options.CurrentValue.ProjectNumber;

        if (!reread
            && _known is { } cached
            && cached.ProjectNumber == number
            && string.Equals(cached.Owner, owner, StringComparison.OrdinalIgnoreCase))
        {
            return cached;
        }

        await _gate.WaitAsync(cancellationToken);

        try
        {
            var read = await board.GetBoardAsync(owner, number, cancellationToken);

            if (read.StatusFieldId is not { Length: > 0 } fieldId || read.StatusChoices.Count == 0)
            {
                logger.LogWarning(
                    "Project {ProjectNumber} owned by {Owner} has no Status field, so no card can be moved or archived.",
                    number, owner);

                return null;
            }

            return _known = new StatusField(owner, number, read.ProjectId, fieldId, read.StatusChoices);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Matches a column by name, ignoring case, because a person typing "in review" means the
    /// column called "In review" and nothing else.
    /// </summary>
    private static BoardStatusOption? Find(StatusField? field, string statusName) =>
        field?.Options.FirstOrDefault(option =>
            string.Equals(option.Name, statusName.Trim(), StringComparison.OrdinalIgnoreCase));
}
