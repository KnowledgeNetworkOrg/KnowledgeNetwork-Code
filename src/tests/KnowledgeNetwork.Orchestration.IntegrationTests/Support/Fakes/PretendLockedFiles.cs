using KnowledgeNetwork.Orchestration.Runs.BranchRecord;
using KnowledgeNetwork.Orchestration.Runs.RunModel;

namespace KnowledgeNetwork.Orchestration.IntegrationTests.Support.Fakes;

/// <summary>A locked-files guard with nothing locked, so a judge session holds back no file.</summary>
internal sealed class PretendLockedFiles : ILockedFilesGuard
{
    public Task<IReadOnlyList<string>> HeldAsync(
        string directory,
        Run run,
        string card,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<string>>([]);

    public Task<AllowedVersion> AllowedVersionAsync(
        string directory,
        Run run,
        string path,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new AllowedVersion(null, false));

    public Task<IReadOnlyList<string>> UnallowedAsync(
        string directory,
        Run run,
        string card,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<string>>([]);

    public Task RestoreAllowedAsync(
        string directory,
        Run run,
        IReadOnlyList<string> paths,
        CancellationToken cancellationToken = default) =>
        Task.CompletedTask;

    public Task<IReadOnlyList<string>> HeldByAsync(
        string directory,
        string commit,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<string>>([]);

    public Task PutBackAsync(
        string directory,
        string revision,
        IReadOnlyList<string> paths,
        CancellationToken cancellationToken = default) =>
        Task.CompletedTask;
}
