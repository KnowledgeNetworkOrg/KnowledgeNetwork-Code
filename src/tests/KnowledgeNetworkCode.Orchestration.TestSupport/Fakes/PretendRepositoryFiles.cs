using KnowledgeNetworkCode.Orchestration.GitHub;

namespace KnowledgeNetworkCode.Orchestration.TestSupport.Fakes;

/// <summary>A repository on GitHub that answers what a test sets, and counts what it was asked.</summary>
internal sealed class PretendRepositoryFiles : IRepositoryFiles
{
    public RepositoryHead Head { get; set; } = new("main", "abc");

    public RepositoryFile? File { get; set; }

    public RepositoryBranches Branches { get; set; } = new([], false);

    /// <summary>Thrown by every call while set, as a GitHub that cannot be reached would.</summary>
    public Exception? Failure { get; set; }

    /// <summary>Holds the next head reads open, so a test sees what a caller has meanwhile.</summary>
    public TaskCompletionSource<RepositoryHead>? Held { get; set; }

    public int Heads { get; set; }

    public int Files { get; set; }

    public Task<RepositoryHead> HeadAsync(
        string repository,
        string? branch = null,
        CancellationToken cancellationToken = default)
    {
        Heads++;

        if (Held is { } held)
        {
            return held.Task;
        }

        return Failure is null
            ? Task.FromResult(Head)
            : Task.FromException<RepositoryHead>(Failure);
    }

    public Task<RepositoryFile?> FileAsync(
        string repository,
        string commit,
        string filePath,
        CancellationToken cancellationToken = default)
    {
        Files++;

        return Failure is null
            ? Task.FromResult(File)
            : Task.FromException<RepositoryFile?>(Failure);
    }

    public Task<IReadOnlyList<RepositoryFolderEntry>?> FolderAsync(
        string repository,
        string commit,
        string path,
        CancellationToken cancellationToken = default) =>
        Failure is null
            ? Task.FromResult<IReadOnlyList<RepositoryFolderEntry>?>(null)
            : Task.FromException<IReadOnlyList<RepositoryFolderEntry>?>(Failure);

    public Task<RepositoryBranches> BranchesAsync(
        string repository,
        string text,
        CancellationToken cancellationToken = default) =>
        Failure is null
            ? Task.FromResult(Branches)
            : Task.FromException<RepositoryBranches>(Failure);
}
