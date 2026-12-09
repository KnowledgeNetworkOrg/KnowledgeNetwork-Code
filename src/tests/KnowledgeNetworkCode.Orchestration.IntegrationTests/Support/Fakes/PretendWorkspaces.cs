using KnowledgeNetworkCode.Orchestration.Workspaces;

namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Support.Fakes;

/// <summary>A working copy that is only a folder, so a run can be sequenced without a network.</summary>
internal sealed class PretendWorkspaces : IWorkspaceProvider, IDisposable
{
    public List<Workspace> Released { get; } = [];

    /// <summary>The workspaces released with their local branch deleted as well.</summary>
    public List<Workspace> ReleasedWithBranch { get; } = [];

    /// <summary>Folders whose release fails, as git refusing and the folder staying put would.</summary>
    public HashSet<string> FailToRelease { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Folders that release "succeeds" for but stay on disk, as the real provider does when something
    /// holds a file in the folder: it logs the failed delete and carries on.
    /// </summary>
    public HashSet<string> StayOnDisk { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Locked: a run's background work can make or release a copy while the test's end disposes.
    /// </summary>
    private readonly Dictionary<string, TempFolder> _making = new(StringComparer.OrdinalIgnoreCase);

    public Task<Workspace> CreateAsync(
        WorkspaceRequest request,
        CancellationToken cancellationToken = default)
    {
        var folder = new TempFolder("kn-pretend-");
        var directory = folder.Path;

        // A real worktree's pointer to its clone, so Retry takes the folder for a working copy.
        File.WriteAllText(Path.Combine(directory, ".git"), "gitdir: pretend");

        lock (_making)
        {
            _making[directory] = folder;
        }

        return Task.FromResult(new Workspace
        {
            Id = "0badcafe",
            Repository = request.Repository,
            Directory = directory,
            Branch = "run/31-the-agent-steps-0badcafe",
            BaseBranch = "main",
            BaseCommit = "9f3b0cbdeadbeef0000000000000000000000000",
            CreatedAt = DateTimeOffset.UtcNow,
            CachePath = directory,
        });
    }

    public Task ReleaseAsync(Workspace workspace, CancellationToken cancellationToken = default) =>
        ReleaseAsync(workspace, deleteBranch: false, cancellationToken);

    public Task ReleaseAsync(
        Workspace workspace,
        bool deleteBranch,
        CancellationToken cancellationToken = default)
    {
        if (FailToRelease.Contains(workspace.Directory))
        {
            throw new WorkspaceException($"Pretend failure releasing {workspace.Directory}.");
        }

        Released.Add(workspace);

        if (deleteBranch)
        {
            ReleasedWithBranch.Add(workspace);
        }

        if (StayOnDisk.Contains(workspace.Directory))
        {
            return Task.CompletedTask;
        }

        TempFolder? folder;

        lock (_making)
        {
            _making.Remove(workspace.Directory, out folder);
        }

        if (folder is not null)
        {
            folder.Dispose();

            return Task.CompletedTask;
        }

        try
        {
            Directory.Delete(workspace.Directory, recursive: true);
        }
        catch (IOException)
        {
        }

        return Task.CompletedTask;
    }

    public Task SweepAsync(IReadOnlySet<string> ownedFolders, CancellationToken cancellationToken = default) =>
        Task.CompletedTask;

    public void Dispose()
    {
        // Taken under the lock and deleted outside it: background work a test outlived may still be
        // making or releasing a copy.
        List<TempFolder> folders;

        lock (_making)
        {
            folders = [.. _making.Values];
            _making.Clear();
        }

        foreach (var folder in folders)
        {
            folder.Dispose();
        }
    }

    public Workspace Rebuild(
        string repository,
        string directory,
        string branch,
        string baseBranch,
        string baseCommit,
        DateTimeOffset createdAt) => new()
    {
        Id = "rebuilt0",
        Repository = repository,
        Directory = directory,
        Branch = branch,
        BaseBranch = baseBranch,
        BaseCommit = baseCommit,
        CreatedAt = createdAt,
        CachePath = directory,
    };
}
