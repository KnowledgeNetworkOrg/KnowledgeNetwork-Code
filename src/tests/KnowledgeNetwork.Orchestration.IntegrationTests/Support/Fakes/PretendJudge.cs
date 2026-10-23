using System.Collections.Concurrent;
using KnowledgeNetwork.Orchestration.Runs.Coordination;
using KnowledgeNetwork.Orchestration.Runs.RunModel;

namespace KnowledgeNetwork.Orchestration.IntegrationTests.Support.Fakes;

/// <summary>A judge that asks nothing, records where it was called, and removes nothing.</summary>
internal sealed class PretendJudge : IConflictJudge
{
    public ConcurrentQueue<JudgeMoment> Calls { get; } = new();

    public Task<IReadOnlyList<JudgeQuestion>> RunAsync(
        string runId,
        JudgeMoment moment,
        int followedPosition,
        JudgeRound? round,
        CancellationToken cancellationToken = default)
    {
        Calls.Enqueue(moment);

        return Task.FromResult<IReadOnlyList<JudgeQuestion>>([]);
    }

    public Task<AnswerReading> ReadAnswerAsync(
        string runId,
        int decisionPosition,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(AnswerReading.NotRead);

    public void RemoveLeftoverFolders()
    {
    }
}
