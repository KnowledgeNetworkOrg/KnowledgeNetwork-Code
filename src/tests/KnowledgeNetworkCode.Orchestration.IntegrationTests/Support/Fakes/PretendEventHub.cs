using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Runs.LiveUpdates;

namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Support.Fakes;

/// <summary>An events hub that records what it was told and holds nothing, for tests that only
/// care whether the coordinator closes a run's transcript out at the right moments.</summary>
/// <remarks>
/// What actually flows through a real hub while a step runs is <c>RunEventHubTests</c> and
/// the agent step runner's tests' business. This file's own subject is sequencing, so PretendSteps
/// stands in for the agent entirely and never calls <see cref="Publish"/> for real — only whether
/// the coordinator remembers to close and forget is worth asserting here.
/// </remarks>
internal sealed class PretendEventHub : IRunEventHub
{
    public List<string> Closed { get; } = [];

    public List<string> Reopened { get; } = [];

    public List<string> Forgotten { get; } = [];

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, long> _published =
        new(StringComparer.OrdinalIgnoreCase);

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, System.Collections.Concurrent.ConcurrentDictionary<int, long>> _publishedByPosition =
        new(StringComparer.OrdinalIgnoreCase);

    public void Publish(string runId, int position, string step, AgentEvent @event)
    {
        _published.AddOrUpdate(runId, 1, (_, count) => count + 1);

        _publishedByPosition
            .GetOrAdd(runId, _ => new System.Collections.Concurrent.ConcurrentDictionary<int, long>())
            .AddOrUpdate(position, 1, (_, count) => count + 1);
    }

    public long Published(string runId) => _published.GetValueOrDefault(runId);

    public long Published(string runId, int position) =>
        _publishedByPosition.TryGetValue(runId, out var byPosition)
            ? byPosition.GetValueOrDefault(position)
            : 0;

    public async IAsyncEnumerable<RunPublishedEvent> WatchAsync(
        string runId, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await Task.CompletedTask;

        yield break;
    }

    public void Close(string runId) => Closed.Add(runId);

    public void Reopen(string runId) => Reopened.Add(runId);

    public void Forget(string runId) => Forgotten.Add(runId);
}
