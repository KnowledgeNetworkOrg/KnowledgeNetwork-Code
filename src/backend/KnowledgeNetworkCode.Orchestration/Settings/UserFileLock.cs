using System.Collections.Concurrent;

namespace KnowledgeNetworkCode.Orchestration.Settings;

/// <summary>
/// The one lock for a settings file, so two writers that each read it, change it and write it back
/// run one after the other and neither drops the other's change.
/// </summary>
/// <remarks>
/// Kept by path, not held by a store, because the settings store and the run profile store are two
/// objects over one file.
/// </remarks>
internal static class UserFileLock
{
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> Locks =
        new(StringComparer.OrdinalIgnoreCase);

    public static async Task<IDisposable> HoldAsync(string path, CancellationToken cancellationToken)
    {
        var gate = Locks.GetOrAdd(Path.GetFullPath(path), _ => new SemaphoreSlim(1, 1));

        await gate.WaitAsync(cancellationToken);

        return new Release(gate);
    }

    private sealed class Release(SemaphoreSlim gate) : IDisposable
    {
        private int released;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref released, 1) == 0)
            {
                gate.Release();
            }
        }
    }
}
