using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using KnowledgeNetwork.Orchestration.Processes;
using Microsoft.Extensions.Logging;

namespace KnowledgeNetwork.Orchestration.Agents;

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
    public static async IAsyncEnumerable<AgentEvent> StreamAsync(
        IStreamingProcessRunner processes,
        StreamingProcessRequest launch,
        Func<JsonNode?, IReadOnlyList<AgentEvent>> translate,
        Action<AgentEvent> note,
        ILogger logger,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var sawFinish = false;

        await foreach (var next in processes.StreamAsync(launch, cancellationToken).AsJsonLines(logger, cancellationToken))
        {
            switch (next)
            {
                case JsonOutputLine json:
                    foreach (var translated in translate(json.Json))
                    {
                        sawFinish |= translated is AgentRunFinished;

                        note(translated);

                        yield return translated;
                    }

                    break;

                case MalformedOutputLine bad:
                    // Reported rather than dropped. A line that does not parse at the moment a run
                    // gets interesting is exactly the thing worth knowing about.
                    yield return new AgentTrouble($"A line of agent output did not parse: {bad.Reason}");
                    break;

                case ProcessErrorLine error:
                    yield return new AgentTrouble(error.Text);
                    break;

                case ProcessEnded ended when ended.Outcome == ProcessOutcome.TimedOut:
                    // The time limit beats anything the agent said on its way out.
                    yield return Stopped(AgentOutcome.TimedOut, ended, "The agent ran out of time and was stopped.");
                    break;

                case ProcessEnded ended when !sawFinish:
                    // It died without a closing record. Standard error is the only account of why.
                    yield return Stopped(
                        AgentOutcome.Failed,
                        ended,
                        ended.StandardError.Length > 0
                            ? ended.StandardError
                            : $"The agent stopped without finishing (exit code {ended.ExitCode}).");
                    break;
            }
        }
    }

    /// <summary>
    /// The agent's version, as <c>&lt;label&gt; &lt;first word of the answer&gt;</c>, or just the
    /// label when the answer is empty or the probe cannot be started.
    /// </summary>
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

            var version = result.StandardOutput.Trim().Split(' ').FirstOrDefault() ?? "";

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
