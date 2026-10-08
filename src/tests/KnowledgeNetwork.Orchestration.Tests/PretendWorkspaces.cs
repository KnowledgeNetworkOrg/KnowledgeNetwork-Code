using KnowledgeNetwork.Orchestration.Workspaces;

namespace KnowledgeNetwork.Orchestration.Tests;

/// <summary>A working copy that is only a folder, so a run can be sequenced without a network.</summary>
internal sealed class PretendWorkspaces : IWorkspaceProvider
{
    public List<Workspace> Released { get; } = [];

    public Task<Workspace> CreateAsync(
        WorkspaceRequest request,
        CancellationToken cancellationToken = default)
    {
        var directory = Directory.CreateTempSubdirectory("kn-pretend-").FullName;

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

    public Task ReleaseAsync(Workspace workspace, CancellationToken cancellationToken = default)
    {
        Released.Add(workspace);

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
