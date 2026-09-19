using KnowledgeNetwork.Orchestration.Runs;

namespace KnowledgeNetwork.Orchestration.Tests;

/// <summary>A board that records what it was told about a run, and moves nothing.</summary>
internal sealed class PretendReporter : IRunStatusReporter
{
    public List<RunMoment> Told { get; } = [];

    public Task ReportAsync(Run run, RunMoment moment, CancellationToken cancellationToken = default)
    {
        Told.Add(moment);

        return Task.CompletedTask;
    }
}
