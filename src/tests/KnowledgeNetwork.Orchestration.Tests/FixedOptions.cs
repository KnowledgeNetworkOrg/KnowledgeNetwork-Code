using Microsoft.Extensions.Options;

namespace KnowledgeNetwork.Orchestration.Tests;

/// <summary>An options value a test can change, standing in for the settings file being edited.</summary>
internal sealed class FixedOptions<T>(T value) : IOptionsMonitor<T>
{
    public T CurrentValue { get; set; } = value;

    public T Get(string? name) => CurrentValue;

    public IDisposable? OnChange(Action<T, string?> listener) => null;
}
