using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.Processes;
using KnowledgeNetwork.Orchestration.Runs.BranchRecord;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace KnowledgeNetwork.Orchestration.IntegrationTests.Support.Builders;

public abstract partial class AgentStepRunnerTestsBase
{
    /// <summary>Commits that work until a step tries to write one, where git cannot be started.</summary>
    /// <remarks>
    /// The only way to reach a step whose commit could not be written: a real repository cannot be
    /// made to fail a commit on demand, and everything else is delegated so the step gets all the
    /// way to the write.
    /// </remarks>
    private protected sealed class CommitsThatCannotWrite(IStepCommits real) : DelegatingStepCommits(real)
    {
        public override Task<string> WriteAsync(
            StepCommitRequest request, CancellationToken cancellationToken = default) =>
            throw new GitCommandException("git could not be started", GitFailure.CouldNotRunGit);
    }

    /// <summary>Commits that work, except that the step's own commit waits until its token ends.</summary>
    private protected sealed class HoldingCommits(IStepCommits inner, TaskCompletionSource holding)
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
    private protected sealed class CommitsThatRecordPushes(IStepCommits real) : DelegatingStepCommits(real)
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
    private protected sealed class CommitsThatLoseAFile(IStepCommits real, string lost) : DelegatingStepCommits(real)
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
    private protected sealed class CommitsThatCannotReadAnswers(IStepCommits real) : DelegatingStepCommits(real)
    {
        public override Task<string> FileAsync(
            string directory, string commit, string path, CancellationToken cancellationToken = default) =>
            path.EndsWith("-person.md", StringComparison.Ordinal)
                ? throw new GitCommandException("git could not be started", GitFailure.CouldNotRunGit)
                : Inner.FileAsync(directory, commit, path, cancellationToken);
    }

    /// <summary>The usual run with every kind, so the Review sits at position 3.</summary>
    private protected static Run AllKinds(TempRepository repository) =>
        RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                StepBuilder.Review(),
                StepBuilder.Check(),
                StepBuilder.Land())
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .Build();

    /// <summary>How many times some text appears in a prompt.</summary>
    private protected static int CountOf(string text, string prompt)
    {
        var count = 0;

        for (var at = prompt.IndexOf(text, StringComparison.Ordinal);
            at >= 0;
            at = prompt.IndexOf(text, at + 1, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }

    /// <summary>
    /// A run whose workflow Review at 3 is followed by the review loop's steps, alternating Fix and
    /// Review from 4, each with the origin and round given, then Check and Land.
    /// </summary>
    /// <remarks>
    /// The builders state one step at a time, and this expands a caller's <c>params</c> loop into an
    /// alternating Fix and Review list, which they cannot.
    /// </remarks>
    private protected static Run RunWithALoop(
        string? directory,
        string? baseCommit,
        params (RunStepOrigin Origin, int Round)[] loop)
    {
        var steps = new List<StepBuilder>
        {
            StepBuilder.Prepare(), StepBuilder.Plan(), StepBuilder.Edit(), StepBuilder.Review(),
        };

        steps.AddRange(loop.Select((entry, index) =>
            (index % 2 == 0 ? StepBuilder.Edit() : StepBuilder.Review()).InsertedBy(entry.Origin, entry.Round)));
        steps.Add(StepBuilder.Check());
        steps.Add(StepBuilder.Land());

        return RunBuilder.WithSteps([.. steps])
            .InDirectory(directory)
            .OnBranch(RunBranch)
            .CutFrom("main", baseCommit)
            .Build();
    }
}
