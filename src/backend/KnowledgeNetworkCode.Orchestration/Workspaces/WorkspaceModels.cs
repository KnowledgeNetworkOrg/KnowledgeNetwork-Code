namespace KnowledgeNetworkCode.Orchestration.Workspaces;

/// <summary>What a caller wants a working copy for.</summary>
/// <remarks>
/// Plain fields rather than a <c>BoardCard</c>, so that provisioning a working copy does not
/// depend on the board. Something running a card maps one to the other; nothing here needs to
/// know a board exists.
/// </remarks>
public sealed record WorkspaceRequest
{
    /// <summary>The repository as GitHub names it: <c>owner/name</c>.</summary>
    public required string Repository { get; init; }

    /// <summary>The issue number this run is doing. Null for a card with no issue behind it.</summary>
    public int? CardNumber { get; init; }

    /// <summary>The card's title. Only ever used to make the branch name readable.</summary>
    public string CardTitle { get; init; } = "";

    /// <summary>
    /// The branch to start from. Null means whatever the repository says its default branch is.
    /// </summary>
    public string? BaseBranch { get; init; }
}

/// <summary>
/// One isolated working copy, handed out for the length of a run.
/// </summary>
/// <remarks>
/// This is a handle to a real directory on disk, not a description of one. It stays valid until
/// it is released.
/// </remarks>
public sealed record Workspace
{
    /// <summary>
    /// Eight hex characters, unique to this working copy. It appears in the folder name and at
    /// the end of the branch name, which is what lets the same card be run twice.
    /// </summary>
    public required string Id { get; init; }

    /// <summary>The repository as <c>owner/name</c>.</summary>
    public required string Repository { get; init; }

    /// <summary>Absolute path to the checked-out directory an agent will work in.</summary>
    public required string Directory { get; init; }

    /// <summary>The fresh branch this working copy is on. Nothing else is ever on it.</summary>
    public required string Branch { get; init; }

    /// <summary>The branch it was cut from.</summary>
    public required string BaseBranch { get; init; }

    /// <summary>
    /// The full commit id the branch started at, so everything the run changed is computable
    /// later without trusting anything written down at the time.
    /// </summary>
    public required string BaseCommit { get; init; }

    public required DateTimeOffset CreatedAt { get; init; }

    /// <summary>
    /// The shared local clone this working copy hangs off. Needed to release it again, since git
    /// records a working copy in the clone rather than only in the copy itself.
    /// </summary>
    public required string CachePath { get; init; }
}

/// <summary>Raised when a working copy could not be provided, for a reason that is not git's.</summary>
/// <remarks>
/// Failures that <em>are</em> git's — no sign-in, no such repository, no network — travel as
/// <see cref="Git.GitCommandException"/>, which already carries a sentence saying what to do.
/// Re-wrapping those would lose that.
/// </remarks>
public sealed class WorkspaceException(string message, Exception? inner = null)
    : Exception(message, inner);
