using System.Runtime.CompilerServices;
using KnowledgeNetworkCode.Orchestration.Processes;

namespace KnowledgeNetworkCode.Orchestration.TestSupport.Fakes;

/// <summary>
/// A streaming process runner that starts nothing and remembers what it was asked to launch.
/// </summary>
/// <remarks>
/// Each harness builds its command line, or its configuration, before any process is started, so a
/// test can read the launch request without a real CLI and without spending allowance. The stream
/// ends at once, which the harness reports as a run that stopped without finishing.
/// </remarks>
internal sealed class CapturedStreamingProcessRunner : IStreamingProcessRunner
{
    /// <summary>The request the harness handed over, once its stream has been read.</summary>
    public StreamingProcessRequest? Launched { get; private set; }

    public async IAsyncEnumerable<ProcessEvent> StreamAsync(
        StreamingProcessRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        Launched = request;

        yield return new ProcessEnded(ProcessOutcome.Exited, 0, "", TimeSpan.Zero);

        await Task.CompletedTask;
    }
}
