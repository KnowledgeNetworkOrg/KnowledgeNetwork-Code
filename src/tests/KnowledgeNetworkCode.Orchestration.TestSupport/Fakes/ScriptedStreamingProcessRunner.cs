using System.Runtime.CompilerServices;
using KnowledgeNetworkCode.Orchestration.Processes;

namespace KnowledgeNetworkCode.Orchestration.TestSupport.Fakes;

/// <summary>
/// A streaming process runner that starts nothing and plays back a scripted list of events.
/// </summary>
/// <remarks>
/// The shared loop reads a process's events, so those events are the input a test controls. Nothing
/// here needs a real program, and the script is the only thing that decides how the run ends.
/// </remarks>
internal sealed class ScriptedStreamingProcessRunner(params ProcessEvent[] events) : IStreamingProcessRunner
{
    public async IAsyncEnumerable<ProcessEvent> StreamAsync(
        StreamingProcessRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        foreach (var next in events)
        {
            yield return next;
        }

        await Task.CompletedTask;
    }
}
