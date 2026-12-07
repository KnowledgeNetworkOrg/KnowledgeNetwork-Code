using Microsoft.Extensions.Logging;

namespace KnowledgeNetworkCode.Orchestration.Power;

/// <summary>
/// What the machine's own clock says at one moment: how long it has run since starting, and how
/// much of that this process has noticed as sleep.
/// </summary>
public readonly record struct PowerReading(TimeSpan Elapsed, TimeSpan Slept)
{
    /// <summary>How much sleep happened between an earlier reading and this one.</summary>
    public TimeSpan SleptSince(PowerReading earlier) => Slept - earlier.Slept;

    /// <summary>
    /// How much of the gap between an earlier reading and this one was spent awake, so a step
    /// measured against it is never mistaken for silent while the machine slept (#94).
    /// </summary>
    public TimeSpan AwakeSince(PowerReading earlier)
    {
        var awake = (Elapsed - earlier.Elapsed) - SleptSince(earlier);

        return awake < TimeSpan.Zero ? TimeSpan.Zero : awake;
    }
}

/// <summary>The machine's clock, and how much sleep this process has noticed.</summary>
public interface IMachinePower
{
    /// <summary>Reads the machine now.</summary>
    PowerReading Read();
}

/// <summary>
/// Notices sleep from the gap between its own beats, so it needs no clock of its own and no word
/// from Windows: a gap longer than a beat plus tolerance is sleep, whatever suspended the process.
/// </summary>
public sealed class SleepCounter
{
    /// <summary>How often a beat is expected.</summary>
    public static readonly TimeSpan BeatInterval = TimeSpan.FromSeconds(15);

    /// <summary>
    /// How late a beat may be before the gap is called sleep. Generous so that a loaded machine
    /// running a beat late is not mistaken for one that slept; a beat later still is counted as
    /// sleep, whatever delayed it, and that is accepted.
    /// </summary>
    public static readonly TimeSpan Tolerance = TimeSpan.FromSeconds(60);

    private long? _last;
    private TimeSpan _slept;

    /// <summary>The sleep counted so far.</summary>
    public TimeSpan Slept => _slept;

    /// <summary>
    /// Takes the machine's clock in milliseconds and returns the sleep the gap since the last beat
    /// revealed: the gap less one beat, once past the tolerance; otherwise nothing.
    /// </summary>
    public TimeSpan Beat(long milliseconds)
    {
        if (_last is not { } previous)
        {
            _last = milliseconds;

            return TimeSpan.Zero;
        }

        _last = milliseconds;

        var gap = TimeSpan.FromMilliseconds(milliseconds - previous);

        if (gap <= BeatInterval + Tolerance)
        {
            return TimeSpan.Zero;
        }

        var slept = gap - BeatInterval;

        _slept += slept;

        return slept;
    }
}

/// <summary>
/// The one place in the tool that knows the machine slept. Its clock is the machine's own, which
/// keeps counting through a sleep, so a beat that arrives late says how long the gap was.
/// </summary>
public sealed class MachinePower : IMachinePower, IDisposable
{
    private readonly ILogger<MachinePower> _logger;
    private readonly object _lock = new();
    private readonly SleepCounter _counter = new();
    private readonly Timer _timer;

    public MachinePower(ILogger<MachinePower> logger)
    {
        _logger = logger;

        _timer = new Timer(
            _ => Beat(),
            null,
            SleepCounter.BeatInterval,
            SleepCounter.BeatInterval);
    }

    /// <summary>
    /// Beats first, so a reading taken just after a wake already counts the sleep that preceded it.
    /// </summary>
    public PowerReading Read()
    {
        lock (_lock)
        {
            var now = Beat();

            return new PowerReading(TimeSpan.FromMilliseconds(now), _counter.Slept);
        }
    }

    public void Dispose() => _timer.Dispose();

    // The timer's tick and Read both beat here, so a sleep is logged whichever of them notices it
    // first: after a wake the timer can wait out the rest of its interval before it fires.
    private long Beat()
    {
        lock (_lock)
        {
            var now = Environment.TickCount64;
            var slept = _counter.Beat(now);

            if (slept > TimeSpan.Zero)
            {
                _logger.LogInformation("The machine slept for {Minutes} minutes.", (int)slept.TotalMinutes);
            }

            return now;
        }
    }
}
