using KnowledgeNetworkCode.Orchestration.GitHub;
using KnowledgeNetworkCode.Orchestration.Settings;
using KnowledgeNetworkCode.Orchestration.Startup;
using Microsoft.Extensions.Logging.Abstractions;

namespace KnowledgeNetworkCode.Orchestration.TestSupport.Builders;

/// <summary>Shared-file copies over a GitHub that refuses every read, for tests that do not read GitHub.</summary>
internal static class SharedFileCopiesBuilder
{
    public static SharedFileCopies Refusing(
        TempFolder folder,
        IRepositoryFiles? files = null,
        TimeProvider? time = null) =>
        new(
            files ?? new RepositoryFiles(new RefusingGh("GitHub is away.")),
            DataFolder.Resolve(Path.Combine(folder.Path, "data")),
            time ?? TimeProvider.System,
            NullLogger<SharedFileCopies>.Instance);
}
