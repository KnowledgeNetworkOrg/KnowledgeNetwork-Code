using System.Diagnostics;

namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Support.Fakes;

/// <summary>Whether a process id no longer names a running process.</summary>
internal static class StoppedProcess
{
    public static async Task<bool> HasStopped(int processId)
    {
        // Killing a process tree is not instant, so give it a moment rather than racing it.
        for (var attempt = 0; attempt < 50; attempt++)
        {
            try
            {
                using var found = Process.GetProcessById(processId);

                if (found.HasExited)
                {
                    return true;
                }
            }
            catch (ArgumentException)
            {
                // No such process: it is gone.
                return true;
            }

            await Task.Delay(100);
        }

        return false;
    }
}
