using KnowledgeNetworkCode.Orchestration.Power;

namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Support.Fakes;

/// <summary>A machine power a test moves by hand, so a sleep can be made to happen during a step.</summary>
internal sealed class PretendMachinePower : IMachinePower
{
    private readonly object _lock = new();
    private TimeSpan _elapsed;
    private TimeSpan _slept;

    /// <summary>Moves the clock on, counting the time as sleep.</summary>
    public void Sleep(TimeSpan howLong)
    {
        lock (_lock)
        {
            _elapsed += howLong;
            _slept += howLong;
        }
    }

    /// <summary>Moves the clock on without counting any sleep.</summary>
    public void Pass(TimeSpan howLong)
    {
        lock (_lock)
        {
            _elapsed += howLong;
        }
    }

    public PowerReading Read()
    {
        lock (_lock)
        {
            return new PowerReading(_elapsed, _slept);
        }
    }
}
