using System.Runtime.CompilerServices;
using System.Text.Json;
using KnowledgeNetwork.Orchestration.Processes;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace KnowledgeNetwork.Orchestration.Agents;

public sealed class ClaudeCodeHarness(
    IStreamingProcessRunner processes,
    IProcessRunner collect,
    IOptions<AgentOptions> options,
    ILogger<ClaudeCodeHarness> logger) : IAgentHarness, IAgentChoices
{
    private const string Program = "claude";

    /// <summary>
    /// Claude Code has no command that lists models, and <c>--model</c> takes an alias as readily as
    /// a full name. An alias always means the latest model of its family, so this list never goes stale.
    /// </summary>
    private static readonly string[] ClaudeAliases = ["fable", "opus", "sonnet", "haiku"];

    /// <summary>Claude Code's fixed effort levels, in the order its own help lists them.</summary>
    private static readonly string[] ClaudeEfforts = ["low", "medium", "high", "xhigh", "max"];

    private readonly AgentOptions _options = options.Value;

    /// <summary>Worked out once. The version does not change while the application is running.</summary>
    private string? _description;

    /// <summary>
    /// Tools the agent is denied, whatever else it is told.
    /// </summary>
    /// <remarks>
    /// The first three are the central rule: every git, GitHub and container action belongs to
    /// deterministic code, so an agent that could reach them could take a decision nobody
    /// reviewed. The fourth stops the agent asking a question, because on a run nobody is
    /// watching a question is a run that hangs until someone notices.
    /// <para>
    /// The cost of that fourth one is real and worth naming: an agent that does not understand a
    /// card cannot ask, so it guesses, and the guess is only caught at review. That is the right
    /// trade for an unattended run and the wrong one for a watched run.
    /// </para>
    /// </remarks>
    private static readonly string[] Denied =
        ["Bash(git *)", "Bash(gh *)", "Bash(docker *)", "AskUserQuestion"];

    public async IAsyncEnumerable<AgentEvent> RunAsync(
        AgentRunRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var model = request.Model ?? _options.Model;
        var effort = request.Effort ?? _options.Effort;

        var launch = new StreamingProcessRequest
        {
            FileName = Program,
            Arguments = Arguments(model, effort, request.ButtonsAddress, request.ResumeSessionId),
            WorkingDirectory = request.WorkingDirectory,
            StandardInput = request.Prompt,
            Timeout = request.Timeout ?? _options.StepTimeout,

            // Without it Claude Code lists MCP tools by name only, and the agent must search for
            // the button first, which it may skip (ADR-010 §6).
            Environment = new Dictionary<string, string> { ["ENABLE_TOOL_SEARCH"] = "false" },
        };

        logger.LogInformation(
            "Launching the agent ({Model}, effort {Effort}) in {Directory}",
            model, effort, request.WorkingDirectory);

        await foreach (var next in AgentProcess.StreamAsync(
            processes, launch, AgentEventReader.Translate, Note, logger, cancellationToken))
        {
            yield return next;
        }
    }

    /// <summary>The configured effort, which a launch uses when the request names none.</summary>
    public string? Effort => _options.Effort;

    public async Task<string> DescribeAsync(CancellationToken cancellationToken = default)
    {
        if (_description is not null)
        {
            return _description;
        }

        // "claude" answers "2.1.265 (Claude Code)"; the number is the part worth recording.
        return _description = await AgentProcess.VersionAsync(
            collect, Program, "claude-code", logger, cancellationToken);
    }

    public async Task<AgentEntry> ChoicesAsync(string name, CancellationToken cancellationToken = default)
    {
        var configured = _options.Model;

        var (_, trouble) = await AgentEntries.AskAsync(
            collect, Program, ["--version"], $"{Program} --version", cancellationToken);

        return trouble is null
            ? AgentEntries.Available(name, ClaudeAliases, configured, ClaudeEfforts, _options.Effort)
            : AgentEntries.Unavailable(name, configured, _options.Effort, trouble);
    }

    private IReadOnlyList<string> Arguments(string model, string effort, string? buttonsAddress, string? resumeSessionId)
    {
        var args = new List<string>
        {
            "-p",
            "--output-format", "stream-json",
            "--verbose",
        };

        // The one extra ask continues the session the step already ran; every flag below is the
        // same as for that first run, so the isolation and the buttons address hold for it too.
        if (resumeSessionId is { Length: > 0 })
        {
            args.AddRange(["--resume", resumeSessionId]);
        }

        if (_options.IncludePartialMessages)
        {
            args.Add("--include-partial-messages");
        }

        args.AddRange(
        [
            "--permission-mode", "bypassPermissions",

            // The agent-side half of the rule the git side already enforces: anything that
            // would stop and ask a person is refused instead of waited on.
            "--permission-prompts", "none",

            "--model", model,
            "--effort", effort,
            "--disallowedTools", .. Denied,

            // The four that keep the person's own setup out of a run: their slash commands, their
            // MCP servers, their settings (reply style and plugins) and their CLAUDE.md. The
            // repository's own settings and instructions still load (ADR-010 §6). The step's own
            // buttons travel in --mcp-config below, and ENABLE_TOOL_SEARCH=false lists them whole
            // (ADR-010 §3).
            "--disable-slash-commands",
            "--strict-mcp-config",
            "--setting-sources", "project",
            "--settings", Settings(),
        ]);

        // Beside --strict-mcp-config, so this step's buttons are the only MCP server the agent
        // loads: inline, never a file, so nothing lands in the working copy (ADR-010 §3).
        if (buttonsAddress is { Length: > 0 })
        {
            args.AddRange(["--mcp-config", McpConfig(buttonsAddress)]);
        }

        return args;
    }

    /// <summary>The one MCP server this step's agent may reach, serialised inline.</summary>
    private static string McpConfig(string address) =>
        JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["mcpServers"] = new Dictionary<string, object>
            {
                ["kncode"] = new Dictionary<string, object>
                {
                    ["type"] = "http",
                    ["url"] = address,
                },
            },
        });

    /// <summary>
    /// The settings handed over inline, never as a file path.
    /// </summary>
    /// <remarks>
    /// <c>--setting-sources project</c> already keeps the person's own settings out; this carries
    /// the two exclusions only a settings value can make, their own <c>CLAUDE.md</c> and its
    /// automatic memory. Claude Code ignores a settings value that fails validation here without a
    /// word, so a real-agent test is what proves it took.
    /// </remarks>
    private static string Settings()
    {
        var settings = new Dictionary<string, object?>
        {
            ["claudeMdExcludes"] = new[] { PersonalClaudeMd() },
            ["autoMemoryEnabled"] = false,
        };

        return JsonSerializer.Serialize(settings);
    }

    /// <summary>
    /// The person's own <c>CLAUDE.md</c>, wherever their configuration keeps it.
    /// </summary>
    /// <remarks>
    /// Forward slashes on every platform, the one form the trial measured: a path that does not
    /// pass validation is ignored without a word.
    /// </remarks>
    private static string PersonalClaudeMd()
    {
        var configured = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR");
        var folder = string.IsNullOrWhiteSpace(configured)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude")
            : configured;

        return Path.Combine(folder, "CLAUDE.md").Replace('\\', '/');
    }

    private void Note(AgentEvent next)
    {
        switch (next)
        {
            case AgentRunStarted started:
                logger.LogInformation(
                    "Agent running as {Model} with {ToolCount} tools, session {Session}",
                    started.Model, started.ToolCount, started.SessionId);
                break;

            case AgentUsedTool used:
                logger.LogDebug("Agent used {Tool}: {Summary}", used.Tool, used.Summary);
                break;

            case AgentRefused refused:
                // Information rather than a warning: this is the rule working, not a fault.
                logger.LogInformation("Agent refused: {Reason}", refused.Reason);
                break;

            case AgentAllowance allowance:
                logger.LogDebug(
                    "Allowance used: {FiveHour:P0} of five hours, {SevenDay:P0} of seven days",
                    allowance.FiveHourUsed ?? 0, allowance.SevenDayUsed ?? 0);
                break;

            case AgentRunFinished finished:
                logger.LogInformation(
                    "Agent finished {Outcome} after {Seconds:0.#}s and {Turns} turns",
                    finished.Outcome, finished.Duration.TotalSeconds, finished.Turns);
                break;
        }
    }
}
