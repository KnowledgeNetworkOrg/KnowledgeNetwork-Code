namespace KnowledgeNetworkCode.Orchestration.GitHub;

/// <summary>A repository's default branch and the head commit of the branch asked about.</summary>
/// <remarks>
/// <see cref="DefaultBranch"/> is null for a repository with no branch yet. <see cref="Commit"/> is
/// null when the branch asked about does not exist; asking about no branch gives the default
/// branch's head.
/// </remarks>
public sealed record RepositoryHead(string? DefaultBranch, string? Commit);

/// <summary>One file at one commit, or why there is no readable text to take from it.</summary>
/// <remarks>
/// <see cref="Unreadable"/> is true for a blob GitHub refuses to give as text (binary, or too large)
/// and for a path that is a folder. That is kept apart from a file that is not there at all, which
/// is a null answer rather than a record.
/// </remarks>
public sealed record RepositoryFile(string? Text, string? BlobId, bool Unreadable);

/// <summary>One entry in a folder at a commit.</summary>
public sealed record RepositoryFolderEntry(string Name, bool IsFolder, string? ObjectId);

/// <summary>Branch names GitHub matched, in its own order, and whether it cut the list short.</summary>
public sealed record RepositoryBranches(IReadOnlyList<string> Names, bool More);

/// <summary>
/// Reads a repository's branches and files from GitHub.
/// </summary>
/// <remarks>
/// This interface exists so tests, and the parts of the tool that read more than the settings,
/// can stand one in without a <c>gh</c> call. Every read here only ever reads.
/// </remarks>
public interface IRepositoryFiles
{
    /// <summary>Asks for a repository's default branch, and a branch's head commit when one is named.</summary>
    Task<RepositoryHead> HeadAsync(
        string repository,
        string? branch = null,
        CancellationToken cancellationToken = default);

    /// <summary>The file at a commit, or null when the repository has no such path there.</summary>
    Task<RepositoryFile?> FileAsync(
        string repository,
        string commit,
        string path,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// A folder's entries at a commit, or null when the repository has no such path there or the
    /// path is a file rather than a folder.
    /// </summary>
    Task<IReadOnlyList<RepositoryFolderEntry>?> FolderAsync(
        string repository,
        string commit,
        string path,
        CancellationToken cancellationToken = default);

    /// <summary>Up to 30 branch names containing the text, and whether GitHub had more.</summary>
    Task<RepositoryBranches> BranchesAsync(
        string repository,
        string text,
        CancellationToken cancellationToken = default);
}
