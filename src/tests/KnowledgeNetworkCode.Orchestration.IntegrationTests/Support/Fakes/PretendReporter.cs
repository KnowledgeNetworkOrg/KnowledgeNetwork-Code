using KnowledgeNetworkCode.Orchestration.Runs.LiveUpdates;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;

namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Support.Fakes;

/// <summary>A board that records what it was told about a run, and moves nothing.</summary>
internal sealed class PretendReporter : IRunStatusReporter
{
    public List<RunMoment> Told { get; } = [];

    /// <summary>Run as each moment is told, so a test can hold a run's pass open at one.</summary>
    public Func<RunMoment, Task>? WhenTold { get; init; }

    /// <summary>The missing-branch sentence this reporter answers with, or null.</summary>
    public string? Sentence { get; init; }

    public async Task<string?> ReportAsync(Run run, RunMoment moment, CancellationToken cancellationToken = default)
    {
        Told.Add(moment);

        if (WhenTold is { } hold)
        {
            await hold(moment);
        }

        return Sentence;
    }
}
