using KnowledgeNetworkCode.Orchestration.GitHub;

namespace KnowledgeNetworkCode.Orchestration.TestSupport.Fakes;

/// <summary>
/// A board writer that records the moves and archives it was asked for; <c>refuse</c> refuses
/// moves only. A person's drops and issue commands are accepted unrecorded, as no run makes them.
/// </summary>
/// <remarks>
/// Every card is on <see cref="UsualProject"/> unless <see cref="Projects"/> says otherwise, so a
/// test that does not care which board a card is on sees its moves as it always has.
/// </remarks>
internal sealed class PretendBoardWriter(string? refuse = null) : IBoardStatusWriter
{
    public const string UsualProject = "PVT_usual";

    public List<(string Item, string Status)> Moves { get; } = [];

    /// <summary>The project each move was given, in the order of <see cref="Moves"/>.</summary>
    public List<string?> MoveProjects { get; } = [];

    public List<string> Archived { get; } = [];

    /// <summary>The project of a card that is not on <see cref="UsualProject"/>; null is a card GitHub no longer has.</summary>
    public Dictionary<string, string?> Projects { get; } = new();

    public Task<bool> MoveAsync(
        string itemId,
        string statusName,
        CancellationToken cancellationToken = default,
        string? projectId = null)
    {
        Moves.Add((itemId, statusName));
        MoveProjects.Add(projectId);

        if (refuse is { } why)
        {
            throw new GitHubCliException(why);
        }

        return Task.FromResult(true);
    }

    public Task<bool> MoveAsync(
        string itemId,
        string? statusName,
        string? afterItemId,
        CancellationToken cancellationToken = default,
        string? projectId = null) =>
        Task.FromResult(true);

    public Task<bool> ArchiveAsync(
        string itemId,
        CancellationToken cancellationToken = default,
        string? projectId = null)
    {
        Archived.Add(itemId);

        return Task.FromResult(true);
    }

    public Task<bool> CloseIssueAsync(
        string itemId,
        CancellationToken cancellationToken = default,
        string? projectId = null) =>
        Task.FromResult(true);

    public Task<bool> ReopenIssueAsync(
        string itemId,
        CancellationToken cancellationToken = default,
        string? projectId = null) =>
        Task.FromResult(true);

    public Task<string?> ProjectOfAsync(string itemId, CancellationToken cancellationToken = default) =>
        Task.FromResult(Projects.TryGetValue(itemId, out var project) ? project : UsualProject);
}
