using KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;

namespace KnowledgeNetworkCode.Orchestration.TestSupport.Fakes;

/// <summary>An <see cref="IStepCommits"/> that hands every member to another, so a stand-in over it changes only what it must.</summary>
internal abstract class DelegatingStepCommits : IStepCommits
{
    protected DelegatingStepCommits(IStepCommits inner) => Inner = inner;

    protected IStepCommits Inner { get; }

    public virtual Task<string> HeadAsync(string directory, CancellationToken cancellationToken = default) =>
        Inner.HeadAsync(directory, cancellationToken);

    public virtual Task<bool> AnythingChangedAsync(string directory, CancellationToken cancellationToken = default) =>
        Inner.AnythingChangedAsync(directory, cancellationToken);

    public virtual Task<IReadOnlyList<string>> ChangedPathsAsync(
        string directory, CancellationToken cancellationToken = default) =>
        Inner.ChangedPathsAsync(directory, cancellationToken);

    public virtual Task<IReadOnlyList<ChangedFile>> ChangedFilesAsync(
        string directory,
        string baseBranch,
        string baseCommit,
        CancellationToken cancellationToken = default) =>
        Inner.ChangedFilesAsync(directory, baseBranch, baseCommit, cancellationToken);

    public virtual Task<DiffSize> MeasureAsync(
        string directory, string from, string to, CancellationToken cancellationToken = default) =>
        Inner.MeasureAsync(directory, from, to, cancellationToken);

    public virtual Task<string> DiffAsync(
        string directory, string from, CancellationToken cancellationToken = default) =>
        Inner.DiffAsync(directory, from, cancellationToken);

    public virtual Task<string> CommitChangeAsync(
        string directory, string commit, CancellationToken cancellationToken = default) =>
        Inner.CommitChangeAsync(directory, commit, cancellationToken);

    public virtual Task<IReadOnlyList<string>> MergeSideChangesAsync(
        string directory,
        string commit,
        IReadOnlyList<string> paths,
        CancellationToken cancellationToken = default) =>
        Inner.MergeSideChangesAsync(directory, commit, paths, cancellationToken);

    public virtual Task<MergeHistory> MergeHistoryAsync(
        string directory,
        string first,
        string second,
        IReadOnlyList<string> paths,
        int newest,
        CancellationToken cancellationToken = default) =>
        Inner.MergeHistoryAsync(directory, first, second, paths, newest, cancellationToken);

    public virtual Task<string> FileAsync(
        string directory, string commit, string path, CancellationToken cancellationToken = default) =>
        Inner.FileAsync(directory, commit, path, cancellationToken);

    public virtual Task<string> WriteAsync(
        StepCommitRequest request, CancellationToken cancellationToken = default) =>
        Inner.WriteAsync(request, cancellationToken);

    public virtual Task RestoreAsync(
        string directory, string commit, CancellationToken cancellationToken = default) =>
        Inner.RestoreAsync(directory, commit, cancellationToken);

    public virtual Task RestoreFilesAsync(
        string directory,
        string commit,
        IReadOnlyList<string> paths,
        CancellationToken cancellationToken = default) =>
        Inner.RestoreFilesAsync(directory, commit, paths, cancellationToken);

    public virtual Task PushOrThrowAsync(
        string directory, string branch, CancellationToken cancellationToken = default) =>
        Inner.PushOrThrowAsync(directory, branch, cancellationToken);

    public virtual Task<bool> PushAsync(
        string directory, string branch, CancellationToken cancellationToken = default) =>
        Inner.PushAsync(directory, branch, cancellationToken);
}
