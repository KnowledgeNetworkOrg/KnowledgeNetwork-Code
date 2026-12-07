using KnowledgeNetworkCode.Orchestration.Power;
using KnowledgeNetworkCode.Orchestration.Runs.LiveUpdates;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Runs.Storage;
using Microsoft.Extensions.Logging;

namespace KnowledgeNetworkCode.Orchestration.Runs.Coordination;

/// <summary>Runs the silence watch over a step while its agent works.</summary>
public sealed class SilenceWatchLoop(
    IRunStore runs,
    IRunEventHub events,
    IMachinePower power,
    TimeProvider time,
    ILogger<SilenceWatchLoop> logger)
{
    /// <summary>How often the silence watch looks at a running agent's step.</summary>
    private static readonly TimeSpan SilencePoll = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Watches one agent step for silence while it runs: says so on the step once the note length
    /// passes, clears it when the agent speaks, and stops the step at the stop length.
    /// </summary>
    /// <remarks>
    /// Ends quietly when the step is over — the caller cancels <paramref name="until"/> — and never
    /// throws, so a watcher that went wrong cannot end a step that was otherwise fine.
    /// </remarks>
    internal async Task WatchSilenceAsync(
        string runId,
        int position,
        int noteMinutes,
        SilenceWatch watch,
        CancellationTokenSource silenced,
        CancellationToken until,
        bool note = true)
    {
        try
        {
            while (!until.IsCancellationRequested)
            {
                await Task.Delay(SilencePoll, time, until);

                switch (watch.Look(events.Published(runId, position), power.Read()))
                {
                    case SilenceVerdict.Note when note:
                        runs.Update(
                            runId,
                            run => run.WithStep(
                                position,
                                step => step with { Detail = $"No word from the agent for {Minutes(noteMinutes)}." }));

                        break;

                    case SilenceVerdict.Unnoted when note:
                        runs.Update(runId, run => run.WithStep(position, step => step with { Detail = null }));

                        break;

                    case SilenceVerdict.Stop:
                        await silenced.CancelAsync();

                        return;
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Run {RunId} could not watch for silence at step {Position}", runId, position);
        }
    }

    /// <summary>How many minutes, as a person reads it.</summary>
    internal static string Minutes(int count) => count == 1 ? "1 minute" : $"{count} minutes";
}
