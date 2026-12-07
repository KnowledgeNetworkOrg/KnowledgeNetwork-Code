using System.Runtime.CompilerServices;
using KnowledgeNetworkCode.Orchestration.Processes;

namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Support.Fakes;

/// <summary>
/// Runs a real streaming process and keeps every line it wrote.
/// </summary>
/// <remarks>
/// A real-agent test that has to read a raw line — the <c>init</c> record, say — cannot do that
/// from the translated events alone, so it wraps the real runner rather than replacing it.
/// </remarks>
internal sealed class TeeStreamingProcessRunner(IStreamingProcessRunner inner) : IStreamingProcessRunner
{
    private readonly List<string> _lines = [];

    /// <summary>Every line the wrapped process wrote to standard output, in the order it wrote them.</summary>
    public IReadOnlyList<string> Lines => _lines;

    public async IAsyncEnumerable<ProcessEvent> StreamAsync(
        StreamingProcessRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await foreach (var next in inner.StreamAsync(request, cancellationToken))
        {
            if (next is ProcessOutputLine line)
            {
                _lines.Add(line.Text);
            }

            yield return next;
        }
    }
}
