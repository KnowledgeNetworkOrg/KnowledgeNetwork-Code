using KnowledgeNetworkCode.Orchestration.Git;
using KnowledgeNetworkCode.Orchestration.Processes;
using Microsoft.Extensions.Logging.Abstractions;

namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Support.Builders;

/// <summary>
/// The one place the tests build the real git runner.
/// </summary>
/// <remarks>
/// Counting is off unless <c>KN_COUNT_LAUNCHES</c> names an output folder, so an ordinary run
/// builds exactly what it did before and writes nothing.
/// </remarks>
internal static class RealGitRunnerBuilder
{
    internal static IGitRunner Build()
    {
        IProcessRunner processes = new ProcessRunner();
        var folder = Environment.GetEnvironmentVariable("KN_COUNT_LAUNCHES");

        if (!string.IsNullOrWhiteSpace(folder))
        {
            processes = new LaunchCountingProcessRunner(processes, folder);
        }

        return new GitRunner(processes, NullLogger<GitRunner>.Instance);
    }

    /// <summary>
    /// The real runner with no counting, for a fixture's once-per-process work: the counter charges
    /// a program to whichever test is running, so a build of a whole repository would put an
    /// accident of test order over a test's allowance.
    /// </summary>
    internal static IGitRunner BuildUncounted() =>
        new GitRunner(new ProcessRunner(), NullLogger<GitRunner>.Instance);
}
