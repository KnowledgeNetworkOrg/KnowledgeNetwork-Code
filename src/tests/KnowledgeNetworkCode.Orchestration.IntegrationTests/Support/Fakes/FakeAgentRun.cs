using KnowledgeNetworkCode.Orchestration.Processes;
using Microsoft.Extensions.Logging.Abstractions;

namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Support.Fakes;

/// <summary>
/// Runs the stand-in agent once and remembers everything it produced.
/// </summary>
/// <remarks>
/// Shared rather than repeated per test: the stand-in deliberately takes about a second, and paying
/// for that once is enough.
/// </remarks>
public sealed class FakeAgentRun : IAsyncLifetime
{
    public List<ProcessEvent> Events { get; } = [];

    public ProcessEnded Ended => Events.OfType<ProcessEnded>().Single();

    public IReadOnlyList<ProcessOutputLine> OutputLines =>
        Events.OfType<ProcessOutputLine>().ToList();

    public async ValueTask InitializeAsync()
    {
        var runner = new StreamingProcessRunner(NullLogger<StreamingProcessRunner>.Instance);
        var script = Path.Combine(AppContext.BaseDirectory, "StandIns", "fake-agent.js");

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
        }
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
