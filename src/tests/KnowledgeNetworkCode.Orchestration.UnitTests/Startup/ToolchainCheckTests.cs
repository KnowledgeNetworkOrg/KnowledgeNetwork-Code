using KnowledgeNetworkCode.Orchestration.Processes;
using KnowledgeNetworkCode.Orchestration.Startup;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Startup;

/// <summary>
/// The check that runs before anything else when the tool is started from one file.
/// </summary>
/// <remarks>
/// Worth testing because its whole value is the wording. Anybody can detect a missing program; the
/// point here is that what comes back is a sentence a person can act on, and that the two failures
/// most likely on a real machine — signed in to GitHub without permission to read boards, and no
/// agent installed — are told apart rather than both becoming "something is wrong".
/// </remarks>
public sealed class ToolchainCheckTests
{
    /// <summary>What a machine with everything on it says, taken from a real one.</summary>
    private const string SignedInWithBoardAccess =
        """
        github.com
          ✓ Logged in to github.com account alwaysmiddle (keyring)
          - Active account: true
          - Token scopes: 'project', 'read:org', 'repo', 'workflow'
        """;

    private const string SignedInWithoutBoardAccess =
        """
        github.com
          ✓ Logged in to github.com account alwaysmiddle (keyring)
          - Active account: true
          - Token scopes: 'gist', 'read:org', 'repo', 'workflow'
        """;

    [Fact]
    public async Task RunAsync_EverythingInstalled_CanStart()
    {
        var report = await HealthyMachine().RunAsync();

        report.CanStart.ShouldBeTrue();
        report.Blockers.ShouldBeEmpty();
        report.Warnings.ShouldBeEmpty();
    }

    [Fact]
    public async Task RunAsync_SignedInWithoutProjectScope_AsksForScopeNotSignIn()
    {
        var machine = HealthyMachine()
            .Answers("gh", new ProcessResult(0, SignedInWithoutBoardAccess, string.Empty));

        var report = await machine.Build().RunAsync();

        var blocker = report.Blockers.ShouldHaveSingleItem();
        blocker.Name.ShouldBe("GitHub CLI");

        // The distinction is the entire point: signing in again would not fix this, and being told
        // to do so would send somebody round a loop that cannot end.
        blocker.Detail.ShouldContain("gh auth refresh -s project", Case.Sensitive);
        blocker.Detail.ShouldNotContain("gh auth login", Case.Sensitive);
    }

    [Fact]
    public async Task RunAsync_SignedOut_AsksToSignIn()
    {
        var machine = HealthyMachine()
            .Answers("gh", new ProcessResult(1, string.Empty, "You are not logged into any GitHub hosts."));

        var report = await machine.Build().RunAsync();

        var blocker = report.Blockers.ShouldHaveSingleItem();
        blocker.Detail.ShouldContain("gh auth login", Case.Sensitive);
    }

    [Fact]
    public async Task RunAsync_AgentMissing_CanStillStart()
    {
        // Deliberate: reading the board is a real thing to want, and it needs no agent. Refusing
        // to start would be refusing a capability that was not being asked for.
        var machine = HealthyMachine().Missing("claude");

        var report = await machine.Build().RunAsync();

        report.CanStart.ShouldBeTrue();
        var warning = report.Warnings.ShouldHaveSingleItem();
        warning.Name.ShouldBe("Claude Code");
    }

    [Fact]
    public async Task RunAsync_AgentMissing_SaysOpencodeCanStillRun()
    {
        // The check only looks for claude, but a run that uses opencode can start without it, so a
        // sentence saying no run can start would send a person with opencode away from a tool that
        // works for them.
        var machine = HealthyMachine().Missing("claude");

        var report = await machine.Build().RunAsync();

        var warning = report.Warnings.ShouldHaveSingleItem();
        warning.Detail.ShouldBe(
            "Not installed, or not on PATH. The board will still open. A run that uses Claude Code, " +
            "the default agent, cannot start until it is installed, but a run can still use opencode " +
            "if it is set up. Install Claude Code from https://claude.com/claude-code.");
        warning.Detail.ShouldNotContain("no run can be started", Case.Sensitive);
    }

    [Fact]
    public async Task RunAsync_NodeMissing_CannotStart()
    {
        // Without Node there would be no page to open.
        var report = await HealthyMachine().Missing("node").Build().RunAsync();

        report.CanStart.ShouldBeFalse();
        report.Blockers.ShouldHaveSingleItem().Name.ShouldBe("Node");
    }

    [Fact]
    public async Task RunAsync_NodeTooOld_BlocksStart()
    {
        // Said before anything starts, rather than as a dev server that fails later.
        var machine = HealthyMachine()
            .Answers("node", new ProcessResult(0, "v18.20.4", string.Empty));

        var report = await machine.Build().RunAsync();

        var blocker = report.Blockers.ShouldHaveSingleItem();
        blocker.Name.ShouldBe("Node");
        blocker.Detail.ShouldContain("v18.20.4", Case.Sensitive);
        blocker.Detail.ShouldContain("too old", Case.Sensitive);
    }

    [Fact]
    public async Task RunAsync_SeveralProblems_ReportsAllAtOnce()
    {
        // The failure this avoids is being sent away to fix one thing, coming back, and being told
        // about the next one. Three round trips for three problems is the worst version of this.
        var machine = HealthyMachine()
            .Missing("node")
            .Missing("gh")
            .Missing("claude");

        var report = await machine.Build().RunAsync();

        report.Blockers.Count.ShouldBe(2);
        report.Warnings.ShouldHaveSingleItem();
        report.Findings.ShouldAllBe(finding => !string.IsNullOrWhiteSpace(finding.Detail));
    }

    private static MachineBuilder HealthyMachine() =>
        new MachineBuilder()
            .Answers("node", new ProcessResult(0, "v22.23.1", string.Empty))
            .Answers("gh", new ProcessResult(0, SignedInWithBoardAccess, string.Empty))
            .Answers("claude", new ProcessResult(0, "2.1.269 (Claude Code)", string.Empty));

    /// <summary>A machine described by what each program on it answers, or that it is not there.</summary>
    private sealed class MachineBuilder
    {
        private readonly Dictionary<string, ProcessResult?> _answers =
            new(StringComparer.OrdinalIgnoreCase);

        public MachineBuilder Answers(string program, ProcessResult result)
        {
            _answers[program] = result;
            return this;
        }

        public MachineBuilder Missing(string program)
        {
            _answers[program] = null;
            return this;
        }

        public ToolchainCheck Build() => new(new ScriptedProcesses(_answers));

        public Task<ToolchainReport> RunAsync() => Build().RunAsync();
    }

    private sealed class ScriptedProcesses(IReadOnlyDictionary<string, ProcessResult?> answers)
        : IProcessRunner
    {
        public Task<ProcessResult> RunAsync(
            ProcessRequest request,
            CancellationToken cancellationToken = default)
        {
            if (!answers.TryGetValue(request.FileName, out var result) || result is null)
            {
                // Exactly what the real runner does for a program that is not installed, which is
                // the case this class spends most of its time distinguishing.
                throw new ProcessRunException(
                    $"Could not start '{request.FileName}'. Is it installed and on PATH?");
            }

            return Task.FromResult(result);
        }
    }
}
