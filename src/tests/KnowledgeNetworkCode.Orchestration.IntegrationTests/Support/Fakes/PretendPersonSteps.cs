using System.Collections.Concurrent;
using KnowledgeNetworkCode.Orchestration.Runs.Coordination;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Runs.StepRunning;

namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Support.Fakes;

/// <summary>The person's step, answering with what a real one would, so sequencing is the subject.</summary>
internal sealed class PretendPersonSteps : IPersonStepRunner
{
    public const string Commit = "fedcba9876543210";

    public const string Detail = "The person answered; the run carries on.";

    public ConcurrentQueue<(int Position, string Words)> Answered { get; } = new();

    public Task<PersonStepResult> AnswerAsync(
        Run run,
        int position,
        string words,
        CancellationToken cancellationToken = default,
        DecideAnswer? answer = null,
        IReadOnlyList<HeldFileAnswer>? heldFiles = null)
    {
        Answered.Enqueue((position, words));

        return Task.FromResult(new PersonStepResult
        {
            Succeeded = true,
            Detail = Detail,
            Commit = Commit,
        });
    }
}
