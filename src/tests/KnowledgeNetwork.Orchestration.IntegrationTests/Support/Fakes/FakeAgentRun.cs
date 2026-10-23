using System.Diagnostics;
using KnowledgeNetwork.Orchestration.Processes;
using Microsoft.Extensions.Logging.Abstractions;

namespace KnowledgeNetwork.Orchestration.IntegrationTests.Support.Fakes;

/// <summary>
/// Runs the stand-in agent once and remembers everything it produced, along with when each piece
/// arrived.
/// </summary>
/// <remarks>
/// Shared rather than repeated per test: the stand-in deliberately takes about a second, because
/// half of what is being checked is that output arrives during that second rather than at the end
/// of it, and paying for that once is enough.
/// </remarks>
public sealed class FakeAgentRun : IAsyncLifetime
{
    public List<ProcessEvent> Events { get; } = [];

    /// <summary>How far into the run each event arrived.</summary>
    public List<TimeSpan> Arrivals { get; } = [];

    public ProcessEnded Ended => Events.OfType<ProcessEnded>().Single();

    public IReadOnlyList<ProcessOutputLine> OutputLines =>
        Events.OfType<ProcessOutputLine>().ToList();

    public async ValueTask InitializeAsync()
    {
        var runner = new StreamingProcessRunner(NullLogger<StreamingProcessRunner>.Instance);
        var script = Path.Combine(AppContext.BaseDirectory, "StandIns", "fake-agent.js");

        var clock = Stopwatch.StartNew();

        await foreach (var next in runner
            .StreamAsync(new StreamingProcessRequest
            {
                FileName = "node",
                Arguments = [script],
                Timeout = TimeSpan.FromMinutes(1),
            })
            .AsJsonLines())
        {
            Events.Add(next);
            Arrivals.Add(clock.Elapsed);
        }
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
