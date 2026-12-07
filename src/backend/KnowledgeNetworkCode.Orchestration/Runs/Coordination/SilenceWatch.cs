using KnowledgeNetworkCode.Orchestration.Power;

namespace KnowledgeNetworkCode.Orchestration.Runs.Coordination;

/// <summary>What a look at a running agent's event count says about its silence.</summary>
public enum SilenceVerdict
{
    /// <summary>Nothing to say: the agent spoke recently, or has been quiet for less than the note length.</summary>
    Quiet,

    /// <summary>It has been quiet for the note length, and its note stands on the step.</summary>
    Note,

    /// <summary>The agent spoke again, so a note that stood comes off the step.</summary>
    Unnoted,

    /// <summary>It has been quiet for the stop length, so the step is stopped.</summary>
    Stop,
}

/// <summary>
/// Watches one agent step for silence, by the count of events it has published and the time the
/// machine has been awake since the last one.
/// </summary>
/// <remarks>
/// An agent is silent while a long command runs, the whole test suite included, so only a long
/// silence means stuck (#94). Time the machine slept never counts, because the agent was not there
/// to speak during it (#174).
/// </remarks>
public sealed class SilenceWatch(int noteMinutes, int stopMinutes, long published, PowerReading start)
{
    private long _lastPublished = published;
    private PowerReading _lastWord = start;
    private bool _noted;
    private bool _stopped;

    /// <summary>Whether the stop length has been reached, so the step is stopped.</summary>
    public bool Stopped => _stopped;

    /// <summary>
    /// The verdict for the event count and reading now, remembering the new count when the agent
    /// has spoken and clearing a note that stood.
    /// </summary>
    public SilenceVerdict Look(long published, PowerReading now)
    {
        if (published != _lastPublished)
        {
            _lastPublished = published;
            _lastWord = now;

            if (_noted)
            {
                _noted = false;

                return SilenceVerdict.Unnoted;
            }

            return SilenceVerdict.Quiet;
        }

        var silence = now.AwakeSince(_lastWord);

        if (stopMinutes > 0 && silence >= TimeSpan.FromMinutes(stopMinutes))
        {
            _stopped = true;

            return SilenceVerdict.Stop;
        }

        if (noteMinutes > 0 && !_noted && silence >= TimeSpan.FromMinutes(noteMinutes))
        {
            _noted = true;

            return SilenceVerdict.Note;
        }

        return SilenceVerdict.Quiet;
    }
}
