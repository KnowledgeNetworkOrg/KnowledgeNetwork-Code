using KnowledgeNetworkCode.Orchestration.Processes;

namespace KnowledgeNetworkCode.Orchestration.Startup;

/// <summary>What one check of the machine found.</summary>
/// <param name="Name">The thing being looked for, in the words a person would use for it.</param>
/// <param name="Satisfied">Whether it is there and usable.</param>
/// <param name="Blocking">
/// Whether the tool is unusable without it. A missing agent CLI is not blocking: the board still
/// draws, and looking at the board is a real thing to want. A missing Node is blocking, because
/// there is then no page to look at.
/// </param>
/// <param name="Detail">
/// One sentence saying what was found and, when something is wrong, what to do about it. This is
/// the whole point of the check: a person who has just double-clicked a file is owed a sentence,
/// not a stack trace.
/// </param>
public sealed record ToolchainFinding(string Name, bool Satisfied, bool Blocking, string Detail);

/// <summary>Everything the checks found, together.</summary>
/// <remarks>
/// All checks run even after one fails, so a machine missing three things is told about three
/// things. Being sent back to fix one item at a time is the failure mode this exists to avoid.
/// </remarks>
public sealed record ToolchainReport(IReadOnlyList<ToolchainFinding> Findings)
{
    /// <summary>Findings that stop the tool from running at all.</summary>
    public IReadOnlyList<ToolchainFinding> Blockers =>
        [.. Findings.Where(f => !f.Satisfied && f.Blocking)];

    /// <summary>Findings worth saying out loud that do not stop anything.</summary>
    public IReadOnlyList<ToolchainFinding> Warnings =>
        [.. Findings.Where(f => !f.Satisfied && !f.Blocking)];

    public bool CanStart => Blockers.Count == 0;
}

public interface IToolchainCheck
{
    Task<ToolchainReport> RunAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Looks for the outside programs this tool drives, before anything tries to use one.
/// </summary>
/// <remarks>
/// <b>Why this exists as code rather than as a line in the README.</b> The failures they prevent
/// are all of the same unhelpful kind: the board comes up empty, or a run dies several steps in,
/// and the reason is somewhere else entirely. Checking at the start turns each of those into a
/// sentence.
///
/// <b>The GitHub check is two checks.</b> Being signed in is not enough — reading a project board
/// needs a token carrying project permission, which is granted separately and is absent by
/// default. Signed in without it fails later, at the board, saying nothing useful.
/// </remarks>
public sealed class ToolchainCheck(IProcessRunner processes) : IToolchainCheck
{
    /// <summary>The oldest Node the browser-side dev server will start on.</summary>
    /// <remarks>
    /// Vite 7 asks for 20.19 or 22.12 and newer. Only the major version is enforced here, because
    /// a wrong minor is rare, Vite says so itself in words, and its own words end up in the log
    /// this start reports from. A check that is nearly right and brittle is worse than one that is
    /// roughly right and never wrong.
    /// </remarks>
    private const int OldestNodeMajor = 20;

    public async Task<ToolchainReport> RunAsync(CancellationToken cancellationToken = default)
    {
        var findings = new List<ToolchainFinding>
        {
            await CheckNodeAsync(cancellationToken),
            await CheckGitHubCliAsync(cancellationToken),
            await CheckAgentCliAsync(cancellationToken),
        };

        return new ToolchainReport(findings);
    }

    private async Task<ToolchainFinding> CheckNodeAsync(CancellationToken cancellationToken)
    {
        const string name = "Node";
        var result = await TryRunAsync("node", ["--version"], cancellationToken);

        if (result is null)
        {
            return new ToolchainFinding(name, false, true,
                "Not installed, or not on PATH. The page you look at is served by a small Node " +
                "program, so there is nothing to show without it. Install it from https://nodejs.org.");
        }

        var version = result.StandardOutput.Trim();
        var major = MajorVersionOf(version);

        if (major is null)
        {
            // Present but unreadable. Let it through rather than guess: the dev server says so
            // itself if it really cannot run, and that message is better than this one would be.
            return new ToolchainFinding(name, true, true, $"present, version reported as '{version}'");
        }

        return major >= OldestNodeMajor
            ? new ToolchainFinding(name, true, true, version)
            : new ToolchainFinding(name, false, true,
                $"Version {version} is too old. The browser-side dev server needs {OldestNodeMajor} " +
                "or newer. Install a current version from https://nodejs.org.");
    }

    private async Task<ToolchainFinding> CheckGitHubCliAsync(CancellationToken cancellationToken)
    {
        const string name = "GitHub CLI";
        var result = await TryRunAsync("gh", ["auth", "status"], cancellationToken);

        if (result is null)
        {
            return new ToolchainFinding(name, false, true,
                "Not installed, or not on PATH. Your board, your issues and your pull requests all " +
                "come through it. Install it from https://cli.github.com.");
        }

        // Which stream this lands on has moved between versions of the tool, so both are read.
        // Guessing wrong would report a signed-in machine as signed out.
        var output = result.StandardOutput + result.StandardError;

        if (result.ExitCode != 0 || !output.Contains("Logged in", StringComparison.OrdinalIgnoreCase))
        {
            return new ToolchainFinding(name, false, true,
                "Installed but not signed in, so your board cannot be read. Run: gh auth login");
        }

        if (!output.Contains("'project'", StringComparison.OrdinalIgnoreCase))
        {
            return new ToolchainFinding(name, false, true,
                "Signed in, but without permission to read project boards — which is where your " +
                "cards live, so the board would come up empty. Run: gh auth refresh -s project");
        }

        return new ToolchainFinding(name, true, true, "signed in, with permission to read boards");
    }

    private async Task<ToolchainFinding> CheckAgentCliAsync(CancellationToken cancellationToken)
    {
        const string name = "Claude Code";
        var result = await TryRunAsync("claude", ["--version"], cancellationToken);

        // Deliberately not blocking. Without it, a run that does not name another agent cannot
        // start, but the board still opens and reads, and refusing the whole tool over a
        // capability you were not about to use would be the wrong trade.
        // Only Claude Code is looked for: it is the agent a run uses unless another is chosen.
        // Whether opencode can run is asked when a run starts (IAgentModels), and whether the
        // startup should say so too is #114's question, so this does not guess at it.
        return result is null
            ? new ToolchainFinding(name, false, false,
                "Not installed, or not on PATH. The board will still open. A run that uses Claude Code, " +
                "the default agent, cannot start until it is installed, but a run can still use opencode " +
                "if it is set up. Install Claude Code from https://claude.com/claude-code.")
            : new ToolchainFinding(name, true, false, result.StandardOutput.Trim());
    }

    /// <summary>Runs a short command, treating "could not start it" as an answer rather than a fault.</summary>
    /// <remarks>
    /// A missing program is exactly what this class is looking for, so the exception reporting one
    /// is not exceptional here. Everything else is left to throw.
    /// </remarks>
    private async Task<ProcessResult?> TryRunAsync(
        string fileName,
        string[] arguments,
        CancellationToken cancellationToken)
    {
        try
        {
            return await processes.RunAsync(
                new ProcessRequest
                {
                    FileName = fileName,
                    Arguments = arguments,
                    Timeout = TimeSpan.FromSeconds(20),
                },
                cancellationToken);
        }
        catch (ProcessRunException)
        {
            return null;
        }
    }

    /// <summary>Reads the leading number out of a version string such as "v22.23.1".</summary>
    private static int? MajorVersionOf(string version)
    {
        var digits = new string([.. version.TrimStart('v', 'V').TakeWhile(char.IsDigit)]);

        return digits.Length > 0 && int.TryParse(digits, out var major) ? major : null;
    }
}
