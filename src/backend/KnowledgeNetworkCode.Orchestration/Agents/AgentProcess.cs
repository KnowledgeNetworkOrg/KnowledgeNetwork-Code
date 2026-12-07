using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using KnowledgeNetworkCode.Orchestration.Processes;
using Microsoft.Extensions.Logging;

namespace KnowledgeNetworkCode.Orchestration.Agents;

/// <summary>
/// The parts of running an agent CLI that both harnesses do the same way: reading its stream into
/// events, and asking it its version.
/// </summary>
/// <remarks>
/// The harnesses differ in their command line, their reader and their logging note; everything
/// else lives here, so a fix lands once rather than in each of them.
/// </remarks>
public static class AgentProcess
{
    /// <summary>
    /// Runs the process and turns its stream into events, with the ends of a run handled the same
    /// way for both agents.
    /// </summary>
    /// <param name="translate">
    /// Turns one parsed line into events. Claude's is static; opencode's belongs to a reader kept
    /// for the length of one run.
    /// </param>
    /// <param name="note">Called with every event on its way out, for the harness's own logging.</param>
    /// <remarks>An agent that always sends a closing record: a run without one failed.</remarks>
    public static IAsyncEnumerable<AgentEvent> StreamAsync(
        IStreamingProcessRunner processes,
        StreamingProcessRequest launch,
        Func<JsonNode?, IReadOnlyList<AgentEvent>> translate,
        Action<AgentEvent> note,
        ILogger logger,
        CancellationToken cancellationToken = default) =>
        StreamAsync(processes, launch, translate, note, logger, null, cancellationToken);

    /// <summary>
    /// The same, for an agent that may end a good run without a closing record.
    /// </summary>
    /// <param name="close">
    /// Asked when the process ends without having timed out, for a closing record the agent's reader
    /// is willing to write, whether or not one went by: an agent woken after a closing record may
    /// have said more since. Null means a run with no closing record failed.
    /// </param>
    public static async IAsyncEnumerable<AgentEvent> StreamAsync(
        IStreamingProcessRunner processes,
        StreamingProcessRequest launch,
        Func<JsonNode?, IReadOnlyList<AgentEvent>> translate,
        Action<AgentEvent> note,
        ILogger logger,
        Func<ProcessEnded, AgentRunFinished?>? close,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var sawFinish = false;

        // A provider failure often reaches the stream as its own sentence and exits silently, so
        // the last trouble is the only account of why a run died.
        string? lastTrouble = null;

        await foreach (var next in processes.StreamAsync(launch, cancellationToken).AsJsonLines(logger, cancellationToken))
        {
            switch (next)
            {
                case JsonOutputLine json:
                    foreach (var translated in translate(json.Json))
                    {
                        sawFinish |= translated is AgentRunFinished;

                        if (translated is AgentTrouble trouble)
                        {
                            lastTrouble = trouble.Reason;
                        }

                        note(translated);

                        yield return translated;
                    }

                    break;

                case MalformedOutputLine bad:
                    // Reported rather than dropped. A line that does not parse at the moment a run
                    // gets interesting is exactly the thing worth knowing about.
                    var unparsed = $"A line of agent output did not parse: {bad.Reason}";
                    lastTrouble = unparsed;
                    yield return new AgentTrouble(unparsed);
                    break;

                case ProcessErrorLine error:
                    lastTrouble = error.Text;
                    yield return new AgentTrouble(error.Text);
                    break;

                case ProcessEnded ended when ended.Outcome == ProcessOutcome.TimedOut:
                    // The time limit beats anything the agent said on its way out.
                    yield return Stopped(AgentOutcome.TimedOut, ended, "The agent ran out of time and was stopped.");
                    break;

                case ProcessEnded ended when close?.Invoke(ended) is { } closing:
                    note(closing);

                    yield return closing;
                    break;

                case ProcessEnded ended when !sawFinish:
                    // It died without a closing record. Standard error wins when there is some;
                    // otherwise the last trouble is the agent's own account of why.
                    yield return Stopped(
                        AgentOutcome.Failed,
                        ended,
                        ended.StandardError.Length > 0
                            ? ended.StandardError
                            : lastTrouble is { } reason
                                ? $"The agent stopped: {reason} (exit code {ended.ExitCode})."
                                : $"The agent stopped without finishing (exit code {ended.ExitCode}).");
                    break;
            }
        }
    }

    /// <summary>
    /// The agent's version, as <c>&lt;label&gt; &lt;the answer's first word that starts like a
    /// version&gt;</c> without a leading <c>v</c>, or just the label when the answer is empty or the
    /// probe cannot be started.
    /// </summary>
    /// <remarks>
    /// Not simply the first word: opencode 2 answers <c>opencode v2.1.4</c>. With no such word, the
    /// first word is taken.
    /// </remarks>
    public static async Task<string> VersionAsync(
        IProcessRunner collect,
        string fileName,
        string label,
        ILogger logger,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var result = await collect.RunAsync(
                new ProcessRequest
                {
                    FileName = fileName,
                    Arguments = ["--version"],
                    Timeout = TimeSpan.FromSeconds(30),
                },
                cancellationToken);

            var words = result.StandardOutput.Split(
                (char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            var version = words.FirstOrDefault(word => char.IsDigit(word.TrimStart('v').FirstOrDefault())) is { } found
                ? found.TrimStart('v')
                : words.FirstOrDefault() ?? "";

            return version.Length > 0 ? $"{label} {version}" : label;
        }
        catch (ProcessRunException ex)
        {
            logger.LogDebug(ex, "Could not read the agent's version.");

            return label;
        }
    }

    private static AgentRunFinished Stopped(AgentOutcome outcome, ProcessEnded ended, string text) =>
        new(outcome, text, ended.Duration, 0, null, null);
}
