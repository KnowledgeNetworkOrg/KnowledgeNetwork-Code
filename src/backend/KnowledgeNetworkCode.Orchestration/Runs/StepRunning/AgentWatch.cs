using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Processes;
using KnowledgeNetworkCode.Orchestration.Runs.LiveUpdates;
using Microsoft.Extensions.Logging;

namespace KnowledgeNetworkCode.Orchestration.Runs.StepRunning;

/// <summary>Following the agent program while it works, and passing each of its events to the live feed.</summary>
public sealed class AgentWatch(IRunEventHub events, ILogger<AgentWatch> logger)
{
    internal async Task<WatchedAgent> WatchAsync(
        IAgentHarness agent,
        string runId,
        int position,
        string step,
        string directory,
        string prompt,
        string? model,
        string? effort,
        int? compactAt,
        string? buttonsAddress,
        CancellationToken cancellationToken,
        string? resumeSessionId = null,
        TimeSpan? timeout = null)
    {
        var outcome = AgentOutcome.Failed;
        var message = "";
        var duration = TimeSpan.Zero;
        var turns = 0;
        decimal? size = null;
        AgentUsage? usage = null;
        var refusals = 0;
        double? allowance = null;
        string? sessionId = null;
        string? ranModel = null;

        try
        {
            await foreach (var next in agent.RunAsync(
                new AgentRunRequest
                {
                    WorkingDirectory = directory,
                    Prompt = prompt,
                    Model = model,
                    Effort = effort,
                    CompactAt = compactAt,
                    ButtonsAddress = buttonsAddress,
                    ResumeSessionId = resumeSessionId,
                    Timeout = timeout,
                },
                cancellationToken))
            {
                // Every event, not only the three kinds below that this step's own verdict needs.
                // Until this existed that was the whole gap: a run's narration was translated into
                // this project's own words and then read by nobody but this switch.
                events.Publish(runId, position, step, next);

                switch (next)
                {
                    case AgentRunStarted started:
                        sessionId ??= started.SessionId;
                        ranModel ??= started.Model is { Length: > 0 } said ? said : null;
                        break;

                    case AgentRefused:
                        refusals++;
                        break;

                    case AgentAllowance used:
                        allowance = used.FiveHourUsed ?? allowance;
                        break;

                    case AgentRunFinished finished:
                        outcome = finished.Outcome;
                        message = finished.Text;
                        duration = finished.Duration;
                        turns = finished.Turns;
                        size = finished.SizeInDollars;
                        usage = finished.Usage;
                        sessionId ??= finished.SessionId;
                        break;
                }
            }
        }
        catch (ProcessRunException ex)
        {
            // The agent could not be started at all. There was no run, so there is nothing to
            // report except why.
            logger.LogError(ex, "The agent could not be started.");

            // Published as well as logged, so opening this step shows why nothing happened rather
            // than an empty transcript. AgentTrouble already exists for exactly this situation.
            events.Publish(runId, position, step, new AgentTrouble(ex.Message));

            return new WatchedAgent
            {
                Outcome = AgentOutcome.CouldNotRun,
                Message = ex.Message,
            };
        }

        return new WatchedAgent
        {
            Outcome = outcome,
            Message = message.Trim(),
            Duration = duration,
            Turns = turns,
            SizeInDollars = size,
            Usage = usage,
            Refusals = refusals,
            AllowanceUsed = allowance,
            SessionId = sessionId,
            Model = ranModel,
        };
    }
}
