using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using KnowledgeNetworkCode.Orchestration.Processes;
using KnowledgeNetworkCode.Orchestration.Settings;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace KnowledgeNetworkCode.Orchestration.Agents;

public sealed class ClaudeCodeHarness(
    IStreamingProcessRunner processes,
    IProcessRunner collect,
    IOptions<AgentOptions> options,
    ILogger<ClaudeCodeHarness> logger,
    IOptionsMonitor<HarnessOptions>? harnesses = null) : IAgentHarness, IAgentChoices, IChatAgent
{
    private const string Program = "claude";

    /// <summary>
    /// Offered only when Claude Code's own listing cannot be read, so a bad answer never leaves the
    /// board emptier than it was. An alias always means the latest model of its family.
    /// </summary>
    private static readonly string[] ClaudeAliases = ["fable", "opus", "sonnet", "haiku"];

    /// <summary>Claude Code's fixed effort levels, in the order its own help lists them.</summary>
    private static readonly string[] ClaudeEfforts = ["low", "medium", "high", "xhigh", "max"];

    /// <summary>The one control request whose answer carries the models; no prompt is sent with it.</summary>
    private const string InitializeRequest =
        """{"type":"control_request","request_id":"kncode-models","request":{"subtype":"initialize"}}""" + "\n";

    private readonly AgentOptions _options = options.Value;

    private readonly IOptionsMonitor<HarnessOptions>? _harnesses = harnesses;

    /// <summary>Worked out once. The version does not change while the application is running.</summary>
    private string? _description;

    /// <summary>
    /// The first good listing, kept because asking takes seconds and the board asks each time it
    /// opens. A fallback is not kept, so a later call tries again.
    /// </summary>
    private IReadOnlyList<AgentModelDetail>? _listing;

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
            Arguments = Arguments(model, effort, request.CompactAt, request.ButtonsAddress, request.ResumeSessionId),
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

    /// <summary>
    /// Holds one chat's conversation: the tool's commands are the agent's only tools, and the
    /// person's settings, plugins, skills and instructions are all kept out.
    /// </summary>
    public async IAsyncEnumerable<AgentEvent> ChatAsync(
        ChatTurn turn,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var asked = turn.Effort?.Trim();
        var effort = KnownChatEffort(asked);

        if (asked is { Length: > 0 } && effort is null)
        {
            logger.LogWarning(
                "The chat effort level '{Effort}' is not one of {Efforts}, so the turn goes without one.",
                asked.Shortened(40),
                string.Join(", ", ClaudeEfforts));
        }

        var launch = new StreamingProcessRequest
        {
            FileName = Program,
            Arguments = ChatArguments(turn, effort),
            WorkingDirectory = turn.Folder,
            StandardInput = turn.Message,
            Timeout = turn.Timeout,
        };

        // Nothing of a chat's output is logged here: the engine is the one place that logs, so the
        // secret is taken out in one place.
        await foreach (var next in AgentProcess.StreamAsync(
            processes, launch, AgentEventReader.Translate, static _ => { }, NullLogger.Instance, cancellationToken))
        {
            yield return next;
        }
    }

    /// <summary>The one place that says which words a chat sends.</summary>
    public static string? KnownChatEffort(string? text)
    {
        var trimmed = text?.Trim();

        return trimmed is null
            ? null
            : ClaudeEfforts.FirstOrDefault(word => word.Equals(trimmed, StringComparison.OrdinalIgnoreCase));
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

        if (trouble is not null)
        {
            return AgentEntries.Unavailable(name, configured, _options.Effort, trouble);
        }

        var listing = _listing ?? await AskForModelsAsync(cancellationToken);

        if (listing is null)
        {
            return AgentEntries.Available(name, ClaudeAliases, configured, ClaudeEfforts, _options.Effort);
        }

        _listing = listing;

        return AgentEntries.Available(
                name, listing.Select(model => model.Value), configured, ClaudeEfforts, _options.Effort)
            with { ModelDetails = listing };
    }

    private async Task<IReadOnlyList<AgentModelDetail>?> AskForModelsAsync(CancellationToken cancellationToken)
    {
        var launch = new StreamingProcessRequest
        {
            FileName = Program,
            Arguments = ListingArguments(),
            WorkingDirectory = Path.GetTempPath(),
            StandardInput = InitializeRequest,
            Timeout = AgentEntries.GiveUpAfter,
        };

        IReadOnlyList<AgentModelDetail>? listing = null;
        var sawResponse = false;
        var answered = false;

        try
        {
            await foreach (var next in processes.StreamAsync(launch, cancellationToken))
            {
                if (next is ProcessOutputLine line)
                {
                    if (Parse(line.Text) is not { } parsed)
                    {
                        continue;
                    }

                    sawResponse |= ClaudeModelListing.IsControlResponse(parsed);
                    answered |= ClaudeModelListing.IsResponse(parsed);
                    listing ??= ClaudeModelListing.Read(parsed);
                    continue;
                }

                if (next is not ProcessEnded ended)
                {
                    continue;
                }

                if (ended.Outcome == ProcessOutcome.TimedOut)
                {
                    return Unusable("did not finish in time");
                }

                if (!ended.Succeeded)
                {
                    return Unusable($"exited with code {ended.ExitCode}");
                }

                return listing ?? Unusable(WhyUnusable(sawResponse, answered));
            }
        }
        catch (ProcessRunException ex)
        {
            return Unusable($"could not be started: {ex.Message}");
        }

        return listing ?? Unusable(WhyUnusable(sawResponse, answered));
    }

    private static string WhyUnusable(bool sawResponse, bool answered) =>
        answered ? "carried no usable models"
        : sawResponse ? "carried no response for this request"
        : "printed no control_response line";

    private IReadOnlyList<AgentModelDetail>? Unusable(string reason)
    {
        logger.LogWarning(
            "Claude Code's model listing {Reason}; offering the four aliases.", reason);

        return null;
    }

    private static JsonNode? Parse(string text)
    {
        try
        {
            return JsonNode.Parse(text);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static IReadOnlyList<string> ListingArguments()
    {
        var args = new List<string>
        {
            "-p",
            "--input-format", "stream-json",
            "--output-format", "stream-json",
            "--verbose",
        };

        args.AddRange(IsolationArguments());

        return args;
    }

    /// <summary>
    /// The four that keep the person's own setup out of a launch: their slash commands, their MCP
    /// servers, their settings (reply style and plugins) and their CLAUDE.md. The repository's own
    /// settings and instructions still load (ADR-010 §6).
    /// </summary>
    private static IReadOnlyList<string> IsolationArguments() =>
    [
        "--disable-slash-commands",
        "--strict-mcp-config",
        "--setting-sources", "project",
        "--settings", Settings(),
    ];

    /// <summary>
    /// A chat's command line: no permissions to bypass, no deny list and no setting sources,
    /// because the tool's commands are the agent's only tools.
    /// </summary>
    private static IReadOnlyList<string> ChatArguments(ChatTurn turn, string? effort)
    {
        var args = new List<string>
        {
            "-p",
            "--output-format", "stream-json",
            "--verbose",
        };

        if (turn.ResumeSessionId is { Length: > 0 })
        {
            args.AddRange(["--resume", turn.ResumeSessionId]);
        }

        args.AddRange(["--model", turn.Model]);

        if (effort is not null)
        {
            args.AddRange(["--effort", effort]);
        }

        // --allowedTools takes a list, so it is last: anything after it would be read as another
        // allowed tool. The one server is inline, never a file, so nothing lands in the folder.
        args.AddRange(
        [
            "--tools", "",
            "--strict-mcp-config",
            "--mcp-config", JsonSerializer.Serialize(new Dictionary<string, object>
            {
                ["mcpServers"] = new Dictionary<string, object>
                {
                    [ChatTurn.ServerName] = new Dictionary<string, object>
                    {
                        ["type"] = "http",
                        ["url"] = turn.McpAddress,
                        ["headers"] = new Dictionary<string, object>
                        {
                            ["Authorization"] = $"Bearer {turn.Secret}",
                        },
                    },
                },
            }),
            "--setting-sources", "",
            "--disable-slash-commands",
            "--allowedTools", $"mcp__{ChatTurn.ServerName}",
        ]);

        return args;
    }

    private IReadOnlyList<string> Arguments(
        string model,
        string effort,
        int? compactAt,
        string? buttonsAddress,
        string? resumeSessionId)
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
            "--autocompact", Autocompact(compactAt),
            "--disallowedTools", .. Denied,
        ]);

        args.AddRange(IsolationArguments());

        // Beside --strict-mcp-config, so this step's buttons are the only MCP server the agent
        // loads: inline, never a file, so nothing lands in the working copy (ADR-010 §3).
        if (buttonsAddress is { Length: > 0 })
        {
            args.AddRange(["--mcp-config", McpConfig(buttonsAddress)]);
        }

        return args;
    }

    /// <summary>
    /// The point Claude Code budgets its context against. A run's own point wins over the harness's
    /// setting; "auto" is its own choice, and Claude caps a number at the model's real window.
    /// </summary>
    private string Autocompact(int? chosen)
    {
        var point = HarnessOptions.Normalise(chosen ?? _harnesses?.CurrentValue.For("claude") ?? 0);

        return point > 0 ? point.ToString(CultureInfo.InvariantCulture) : "auto";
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
