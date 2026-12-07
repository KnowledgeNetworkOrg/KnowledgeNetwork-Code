using KnowledgeNetworkCode.Orchestration.Git;
using KnowledgeNetworkCode.Orchestration.Processes;

namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Support.Fakes;

/// <summary>
/// Real git, except that a call naming a repository's GitHub URL is pointed at a local bare
/// repository instead, so a working copy can be provisioned with no network and no sign-in.
/// </summary>
internal sealed class LocalOriginGitRunner(IGitRunner inner, string upstreamUrl, string localOrigin)
    : IGitRunner
{
    public Task<ProcessResult> RunAsync(
        string workingDirectory,
        IReadOnlyList<string> args,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default) =>
        inner.RunAsync(workingDirectory, Swapped(args), timeout, cancellationToken);

    public Task<ProcessResult> TryRunAsync(
        string workingDirectory,
        IReadOnlyList<string> args,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default) =>
        inner.TryRunAsync(workingDirectory, Swapped(args), timeout, cancellationToken);

    private IReadOnlyList<string> Swapped(IReadOnlyList<string> args) =>
        [.. args.Select(arg => arg == upstreamUrl ? localOrigin : arg)];
}
