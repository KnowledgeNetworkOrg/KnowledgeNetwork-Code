using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Support.Fakes;

/// <summary>
/// A logger factory giving each category one recording logger, and keeping every line any of them
/// was told, in the order it was written.
/// </summary>
/// <remarks>
/// Several classes log at once from different threads, so the shared list is written through a
/// thread-safe collection. A test may swap a category for a logger of its own with
/// <see cref="Use{T}"/>, for a class it wants to do something other than record.
/// </remarks>
internal sealed class RecordingLoggerFactory : ILoggerFactory
{
    private readonly ConcurrentDictionary<string, ILogger> _loggers = new();
    private readonly ConcurrentQueue<(LogLevel Level, string Message)> _entries = new();

    /// <summary>Every line from every category, in the order written.</summary>
    public IReadOnlyList<(LogLevel Level, string Message)> Entries => _entries.ToArray();

    /// <summary>One class's lines, in the order written.</summary>
    public IReadOnlyList<(LogLevel Level, string Message)> EntriesOf<T>() =>
        CreateLogger(CategoryOf<T>()) is RecordingCategoryLogger recording ? recording.Entries : [];

    /// <summary>Makes the factory hand out <paramref name="logger"/> for class <typeparamref name="T"/>.</summary>
    public void Use<T>(ILogger logger) => _loggers[CategoryOf<T>()] = logger;

    public ILogger CreateLogger(string categoryName) =>
        _loggers.GetOrAdd(
            categoryName,
            _ => new RecordingCategoryLogger((level, message) => _entries.Enqueue((level, message))));

    public void AddProvider(ILoggerProvider provider)
    {
    }

    public void Dispose()
    {
    }

    private static string CategoryOf<T>() => typeof(T).FullName ?? typeof(T).Name;

    private sealed class RecordingCategoryLogger(Action<LogLevel, string> alsoWrite) : ILogger
    {
        private readonly Lock _gate = new();
        private readonly List<(LogLevel Level, string Message)> _entries = [];

        public IReadOnlyList<(LogLevel Level, string Message)> Entries
        {
            get
            {
                lock (_gate)
                {
                    return _entries.ToList();
                }
            }
        }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            var message = formatter(state, exception);

            // Both lists are written under one lock, so a class's lines keep the same order in each.
            lock (_gate)
            {
                _entries.Add((logLevel, message));
                alsoWrite(logLevel, message);
            }
        }
    }
}
