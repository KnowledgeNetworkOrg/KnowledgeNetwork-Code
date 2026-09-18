using System.Diagnostics;

namespace KnowledgeNetwork.Orchestration.Tests;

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
    /// Whether the opencode CLI is available, found the way the runner finds it — a bare name does
    /// not start npm's Windows wrapper.
    /// </summary>
    internal static readonly bool HasOpencodeCli =
        CanRun(KnowledgeNetwork.Orchestration.Agents.OpencodeExecutable.Resolve("opencode"), "--version");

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

/// <summary>A test that needs Node, skipped rather than failed when Node is not installed.</summary>
internal sealed class NeedsNodeFact : FactAttribute
{
    public NeedsNodeFact()
    {
        if (!Toolchain.HasNode)
        {
            Skip = "Node is not on PATH, and these tests need a program that writes on a timer.";
        }
    }
}

/// <summary>
/// A test that needs Node on Windows, skipped anywhere else. Windows is where a batch file is run
/// through <c>cmd.exe</c>, which is the behaviour under test, and npm arrives with Node.
/// </summary>
internal sealed class NeedsWindowsNodeFact : FactAttribute
{
    public NeedsWindowsNodeFact()
    {
        if (!OperatingSystem.IsWindows())
        {
            Skip = "This is about how Windows starts a batch file.";
        }
        else if (!Toolchain.HasNode)
        {
            Skip = "Node is not on PATH, and npm comes with it.";
        }
    }
}

/// <summary>
/// A test that launches the real Claude Code CLI. Skipped unless it is asked for, because it
/// spends allowance.
/// </summary>
internal sealed class NeedsClaudeCliFact : FactAttribute
{
    public NeedsClaudeCliFact()
    {
        if (!Toolchain.AgentTestsRequested)
        {
            Skip = "Set KN_RUN_AGENT_TESTS=1 to run this: it launches a real agent and spends allowance.";
        }
        else if (!Toolchain.HasClaudeCli)
        {
            Skip = "The claude CLI is not on PATH.";
        }
    }
}

/// <summary>
/// A test that launches the real opencode CLI. Skipped unless it is asked for, because it spends
/// allowance.
/// </summary>
internal sealed class NeedsOpencodeCliFact : FactAttribute
{
    public NeedsOpencodeCliFact()
    {
        if (!Toolchain.AgentTestsRequested)
        {
            Skip = "Set KN_RUN_AGENT_TESTS=1 to run this: it launches a real agent and spends allowance.";
        }
        else if (!Toolchain.HasOpencodeCli)
        {
            Skip = "The opencode CLI is not on PATH.";
        }
    }
}

/// <summary>A test that needs git, skipped rather than failed when git is not installed.</summary>
internal sealed class NeedsGitFact : FactAttribute
{
    public NeedsGitFact()
    {
        if (!Toolchain.HasGit)
        {
            Skip = "git is not on PATH, and these tests write real commits.";
        }
    }
}
