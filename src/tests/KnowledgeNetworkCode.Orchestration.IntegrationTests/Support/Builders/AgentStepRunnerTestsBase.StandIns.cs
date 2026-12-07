using KnowledgeNetworkCode.Orchestration.Git;
using KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;

namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Support.Builders;

public abstract partial class AgentStepRunnerTestsBase
{
    /// <summary>Commits that work until a step tries to write one, where the commit is refused.</summary>
    /// <remarks>
    /// The only way to reach a step whose commit could not be written: neither git nor the store
    /// can be made to fail a commit on demand, and everything else is delegated so the step gets
    /// all the way to the write.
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

    /// <summary>The usual run with every kind, so the Review sits at position 3.</summary>
    private protected static Run AllKinds(ITestRepository repository) =>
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
