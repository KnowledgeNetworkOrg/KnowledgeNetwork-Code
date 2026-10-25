using System.Runtime.CompilerServices;

namespace KnowledgeNetwork.Orchestration.IntegrationTests.Support.Conditions;

/// <summary>
/// Turns git's background tidy-up off for every git program the tests start.
/// </summary>
/// <remarks>
/// After a commit, merge, fetch or clone, git otherwise starts a second program to see whether it
/// should tidy up. Setting this once in the test process's environment covers every repository,
/// including the product's own clones, and saves that program on each commit. <c>gc.auto=0</c> is
/// not enough: the second program still starts with it.
/// </remarks>
internal static class GitBackgroundTidyUpOff
{
    [ModuleInitializer]
    internal static void Off()
    {
        Environment.SetEnvironmentVariable("GIT_CONFIG_COUNT", "1");
        Environment.SetEnvironmentVariable("GIT_CONFIG_KEY_0", "maintenance.auto");
        Environment.SetEnvironmentVariable("GIT_CONFIG_VALUE_0", "false");
    }
}
