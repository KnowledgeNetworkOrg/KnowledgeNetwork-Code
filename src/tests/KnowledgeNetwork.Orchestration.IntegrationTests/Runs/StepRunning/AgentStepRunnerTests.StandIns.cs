using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.Processes;
using KnowledgeNetwork.Orchestration.Runs.BranchRecord;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace KnowledgeNetwork.Orchestration.IntegrationTests.Runs.StepRunning;

public sealed partial class AgentStepRunnerTests
{
    /// <summary>Commits that work until a step tries to write one, where git cannot be started.</summary>
    /// <remarks>
    /// The only way to reach a step whose commit could not be written: a real repository cannot be
    /// made to fail a commit on demand, and everything else is delegated so the step gets all the
    /// way to the write.
    /// </remarks>
    private sealed class CommitsThatCannotWrite(IStepCommits real) : DelegatingStepCommits(real)
    {
        public override Task<string> WriteAsync(
            StepCommitRequest request, CancellationToken cancellationToken = default) =>
            throw new GitCommandException("git could not be started", GitFailure.CouldNotRunGit);
    }

    /// <summary>Commits that work, except that the step's own commit waits until its token ends.</summary>
    private sealed class HoldingCommits(IStepCommits inner, TaskCompletionSource holding)
        : DelegatingStepCommits(inner)
    {
        public override async Task<string> WriteAsync(
            StepCommitRequest request,
            CancellationToken cancellationToken = default)
        {
            holding.TrySetResult();

            await Task.Delay(Timeout.Infinite, cancellationToken);

            return await Inner.WriteAsync(request, cancellationToken);
        }
    }

    /// <summary>Commits that work, except that a push is only remembered rather than sent.</summary>
    /// <remarks>
    /// A test repository has no remote, so whether a push was asked for is the question that can be
    /// answered; whether one arrives is <c>RunAsync_StepSucceeds_PushesBranch</c>'s business.
    /// </remarks>
    private sealed class CommitsThatRecordPushes(IStepCommits real) : DelegatingStepCommits(real)
    {
        public List<string> Pushed { get; } = [];

        public override Task<bool> PushAsync(
            string directory, string branch, CancellationToken cancellationToken = default)
        {
            Pushed.Add(branch);

            return Task.FromResult(true);
        }
    }

    /// <summary>
    /// Real commits, except that one step's file reads as missing from its commit, which is how
    /// <see cref="IStepCommits.FileAsync"/> answers a lost file: with nothing, not an exception.
    /// </summary>
    private sealed class CommitsThatLoseAFile(IStepCommits real, string lost) : DelegatingStepCommits(real)
    {
        public override Task<string> FileAsync(
            string directory, string commit, string path, CancellationToken cancellationToken = default) =>
            path == lost
                ? Task.FromResult("")
                : Inner.FileAsync(directory, commit, path, cancellationToken);
    }

    /// <summary>Commits that work except when a person's answer is read, where git cannot be started.</summary>
    /// <remarks>
    /// The real reader turns a missing file into an empty answer, so a read that fails outright can
    /// only be reached by standing in for it. Every other read is delegated, so the plan and the
    /// agents' words still arrive and the only thing missing from the prompt is the answer.
    /// </remarks>
    private sealed class CommitsThatCannotReadAnswers(IStepCommits real) : DelegatingStepCommits(real)
    {
        public override Task<string> FileAsync(
            string directory, string commit, string path, CancellationToken cancellationToken = default) =>
            path.EndsWith("-person.md", StringComparison.Ordinal)
                ? throw new GitCommandException("git could not be started", GitFailure.CouldNotRunGit)
                : Inner.FileAsync(directory, commit, path, cancellationToken);
    }
}
