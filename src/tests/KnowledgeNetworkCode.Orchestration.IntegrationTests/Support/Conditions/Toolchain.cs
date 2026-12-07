using System.Diagnostics;

namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Support.Conditions;

/// <summary>
/// What is on this machine, worked out once, so a missing tool skips a test instead of failing it
/// in a way that looks like the code is broken.
/// </summary>
internal static class Toolchain
{
    /// <summary>
    /// Whether Node is available. The streaming tests need a program that writes on a timer, and
    /// Node is already a hard requirement of this repository — the front end is built with it —
    /// so a stand-in written in JavaScript adds no dependency that was not already there.
    /// </summary>
    internal static readonly bool HasNode = CanRun("node", "--version");

    /// <summary>Whether the Claude Code CLI is available.</summary>
    internal static readonly bool HasClaudeCli = CanRun("claude", "--version");

    /// <summary>
    /// Whether the opencode CLI is available, found the way the harness finds it — a bare name does
    /// not start npm's Windows wrapper.
    /// </summary>
    internal static readonly bool HasOpencodeCli =
        CanRun(KnowledgeNetworkCode.Orchestration.Agents.OpencodeExecutable.Resolve("opencode"), "--version");

    /// <summary>Whether git is available. Step commits are written with the real thing.</summary>
    internal static readonly bool HasGit = CanRun("git", "--version");

    /// <summary>
    /// Whether the test that launches a real agent has been asked for, by setting
    /// <c>KN_RUN_AGENT_TESTS=1</c>.
    /// </summary>
    /// <remarks>
    /// Off by default on purpose. It costs real allowance and takes seconds rather than
    /// milliseconds, so it is something you ask for when you want to know the CLI still behaves,
    /// not something every build pays for.
    /// </remarks>
    internal static readonly bool AgentTestsRequested =
        Environment.GetEnvironmentVariable("KN_RUN_AGENT_TESTS") is "1" or "true";

    private static bool CanRun(string fileName, string argument)
    {
        try
        {
            using var probe = Process.Start(new ProcessStartInfo
            {
                FileName = fileName,
                ArgumentList = { argument },
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            });

            if (probe is null)
            {
                return false;
            }

            return probe.WaitForExit(TimeSpan.FromSeconds(20)) && probe.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }
}
