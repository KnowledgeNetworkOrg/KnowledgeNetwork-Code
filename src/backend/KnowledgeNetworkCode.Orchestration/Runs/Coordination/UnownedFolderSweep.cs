using KnowledgeNetworkCode.Orchestration.Runs.Storage;
using KnowledgeNetworkCode.Orchestration.Workspaces;
using Microsoft.Extensions.Logging;

namespace KnowledgeNetworkCode.Orchestration.Runs.Coordination;

/// <summary>Sweeps away working copies no stored run owns, at startup.</summary>
public sealed class UnownedFolderSweep(
    IRunStore runs,
    IWorkspaceProvider workspaces,
    ILogger<UnownedFolderSweep> logger)
{
    /// <summary>
    /// Removes working copies no stored run owns, before any queued run is started, so the sweep
    /// cannot race a folder a just-started run is making.
    /// </summary>
    /// <remarks>
    /// Nothing about the sweep may stop the tool from starting, so a failure is only logged.
    /// </remarks>
    internal async Task SweepUnownedAsync(CancellationToken cancellationToken)
    {
        try
        {
            var owned = new HashSet<string>(runs.Directories(), StringComparer.OrdinalIgnoreCase);

            await workspaces.SweepAsync(owned, cancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Unowned working copies could not be swept at startup");
        }
    }
}
