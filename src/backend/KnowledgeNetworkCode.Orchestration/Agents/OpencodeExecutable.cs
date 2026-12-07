using KnowledgeNetworkCode.Orchestration.Processes;

namespace KnowledgeNetworkCode.Orchestration.Agents;

/// <summary>
/// Finds the opencode program to start.
/// </summary>
/// <remarks>
/// Starting a program by bare name only finds a real executable: on Windows that means
/// <c>opencode.exe</c>, never the <c>opencode.cmd</c> wrapper npm puts on PATH when opencode is
/// installed with <c>npm install -g @opencode/cli</c> (opencode 2; opencode 1's package, <c>opencode-ai</c>,
/// is not looked for, because the launch command is opencode 2's). So a bare "opencode" fails to
/// start on a machine where the command works fine in a terminal, which is what happened on
/// 2026-09-18. The wrapper does nothing but call a real <c>opencode.exe</c> inside npm's package
/// folder, so this starts that directly — no shell in between, which would otherwise have to carry
/// the prompt on standard input and be killed along with the agent.
/// </remarks>
public static class OpencodeExecutable
{
    /// <summary>
    /// The program to start for <paramref name="configured"/>: a full path as given, else a real
    /// executable on PATH, else the one npm's Windows wrapper points to, else the name unchanged so
    /// the failure to start says what was looked for.
    /// </summary>
    public static string Resolve(string configured) => Resolve(configured, SearchPath.Folders());

    /// <summary>The same, looking in <paramref name="folders"/> rather than on PATH.</summary>
    internal static string Resolve(string configured, IEnumerable<string> folders)
    {
        if (Path.IsPathRooted(configured) || !OperatingSystem.IsWindows())
        {
            return configured;
        }

        var name = Path.GetFileNameWithoutExtension(configured);

        foreach (var directory in folders)
        {
            if (File.Exists(Path.Combine(directory, name + ".exe")))
            {
                return Path.Combine(directory, name + ".exe");
            }

            var npmPackaged = Path.Combine(directory, "node_modules", "@opencode", "cli", "bin", "opencode.exe");

            if (File.Exists(Path.Combine(directory, name + ".cmd")) && File.Exists(npmPackaged))
            {
                return npmPackaged;
            }
        }

        return configured;
    }
}
