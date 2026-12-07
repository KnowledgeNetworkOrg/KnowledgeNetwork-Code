using Microsoft.Extensions.Options;

namespace KnowledgeNetworkCode.Orchestration.TestSupport.Fakes;

/// <summary>An options value a test can change, standing in for the settings file being edited.</summary>
internal sealed class FixedOptions<T>(T value) : IOptionsMonitor<T>
{
    private readonly List<Action<T, string?>> _listeners = [];

    public T CurrentValue { get; set; } = value;

    public T Get(string? name) => CurrentValue;

    public IDisposable? OnChange(Action<T, string?> listener)
    {
        lock (_listeners)
        {
            _listeners.Add(listener);
        }

        return new Listening(() =>
        {
            lock (_listeners)
            {
                _listeners.Remove(listener);
            }
        });
    }

    /// <summary>Changes the value and tells every listener, as the settings file being rewritten would.</summary>
    public void Set(T value)
    {
        Action<T, string?>[] heard;

        lock (_listeners)
        {
            CurrentValue = value;
            heard = [.. _listeners];
        }

        foreach (var listener in heard)
        {
            listener(value, null);
        }
    }

    private sealed class Listening(Action stop) : IDisposable
    {
        public void Dispose() => stop();
    }
}
