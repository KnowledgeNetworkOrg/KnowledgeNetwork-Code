using KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;

namespace KnowledgeNetworkCode.Orchestration.TestSupport.Fakes;

/// <summary>Answers the commit questions without touching git, for tests where sequencing is the point.</summary>
internal sealed class PretendCommits : IStepCommits
{
    public const string Head = "9f3b0cbdeadbeef0000000000000000000000000";

    /// <summary>The branches a push was asked for, in order.</summary>
    public List<string> Pushed { get; } = [];

    public Task<string> HeadAsync(string directory, CancellationToken cancellationToken = default) =>
        Task.FromResult(Head);

    public Task<bool> AnythingChangedAsync(string directory, CancellationToken cancellationToken = default) =>
        Task.FromResult(false);

    public Task<IReadOnlyList<string>> ChangedPathsAsync(string directory, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<string>>([]);

    public Task<IReadOnlyList<ChangedFile>> ChangedFilesAsync(
        string directory,
        string baseBranch,
        string baseCommit,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<ChangedFile>>([]);

    public Task<DiffSize> MeasureAsync(
        string directory, string from, string to, CancellationToken cancellationToken = default) =>
        Task.FromResult(DiffSize.Nothing);

    public Task<string> DiffAsync(string directory, string from, CancellationToken cancellationToken = default) =>
        Task.FromResult("");

    public Task<string> CommitChangeAsync(
        string directory, string commit, CancellationToken cancellationToken = default) =>
        Task.FromResult("");

    public Task<IReadOnlyList<string>> MergeSideChangesAsync(
        string directory,
        string commit,
        IReadOnlyList<string> paths,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<string>>([]);

    public Task<MergeHistory> MergeHistoryAsync(
        string directory,
        string first,
        string second,
        IReadOnlyList<string> paths,
        int newest,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(MergeHistory.Nothing);

    public Task<string> FileAsync(
        string directory, string commit, string path, CancellationToken cancellationToken = default) =>
        Task.FromResult("");

    public Task<string> WriteAsync(StepCommitRequest request, CancellationToken cancellationToken = default) =>
        Task.FromResult(Head);

    public Task RestoreAsync(string directory, string commit, CancellationToken cancellationToken = default) =>
        Task.CompletedTask;

    public Task RestoreFilesAsync(
        string directory,
        string commit,
        IReadOnlyList<string> paths,
        CancellationToken cancellationToken = default) =>
        Task.CompletedTask;

    public Task PushOrThrowAsync(string directory, string branch, CancellationToken cancellationToken = default) =>
        Task.CompletedTask;

    public Task<bool> PushAsync(string directory, string branch, CancellationToken cancellationToken = default)
    {
        Pushed.Add(branch);

        return Task.FromResult(true);
    }
}
