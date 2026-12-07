using KnowledgeNetworkCode.Orchestration.Git;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Runs.StepRunning;

namespace KnowledgeNetworkCode.Orchestration.TestSupport.Fakes;

/// <summary>
/// A base merge that reports a scripted list of conflicts per trial and touches no git.
/// </summary>
/// <remarks>
/// The last entry a script gives is repeated once the script runs out, so a run that keeps
/// conflicting needs to name the files once. An empty script always reports no conflict, which is
/// what every construction that does not care about the trial gets.
/// </remarks>
internal sealed class PretendBaseMerge(params IReadOnlyList<string>[] trials) : IBaseMerge
{
    private readonly Queue<IReadOnlyList<string>> _scripted = new(trials);

    private IReadOnlyList<string> _last = [];

    /// <summary>How many times the trial was asked, so a test can see it was not skipped.</summary>
    public int Trials { get; private set; }

    /// <summary>How many times a merge was started, so a test can see it was not skipped.</summary>
    public int Starts { get; private set; }

    /// <summary>How many times an open merge was closed, so a test can see it was.</summary>
    public int Closes { get; private set; }

    /// <summary>
    /// The files a started merge reports as conflicted. Null keeps the last trial's answer, which is
    /// what a run whose Land loop trials and then starts the merge expects.
    /// </summary>
    public IReadOnlyList<string>? StartConflicts { get; set; }

    /// <summary>Set to make the trial throw the way a failed fetch does.</summary>
    public bool RefuseFetch { get; set; }

    public Task<IReadOnlyList<string>> TrialAsync(Run run, CancellationToken cancellationToken = default)
    {
        Trials++;

        if (RefuseFetch)
        {
            throw new GitCommandException(
                "git fetch origin main exited with code 128", GitFailure.NetworkUnreachable);
        }

        if (_scripted.Count > 0)
        {
            _last = _scripted.Dequeue();
        }

        return Task.FromResult(_last);
    }

    public Task<IReadOnlyList<string>> StartAsync(Run run, CancellationToken cancellationToken = default)
    {
        Starts++;

        return Task.FromResult(StartConflicts ?? _last);
    }

    public Task AbortAsync(string directory, CancellationToken cancellationToken = default) =>
        Task.CompletedTask;

    public Task CloseAnyAsync(string directory, CancellationToken cancellationToken = default)
    {
        Closes++;

        return Task.CompletedTask;
    }

    public IReadOnlyList<string> MarkersIn(string directory, IReadOnlyList<string> files) => [];
}
