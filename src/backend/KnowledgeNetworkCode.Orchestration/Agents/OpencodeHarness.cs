using System.Runtime.CompilerServices;
using KnowledgeNetworkCode.Orchestration.Processes;
using KnowledgeNetworkCode.Orchestration.Settings;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace KnowledgeNetworkCode.Orchestration.Agents;

/// <summary>
/// Runs opencode inside a working copy and reports what it does, as it does it.
/// </summary>
/// <remarks>
/// The second <see cref="IAgentHarness"/>. opencode produces the same shape of streamed events that
/// Claude Code does, and the same denial of git, the GitHub CLI, docker and questions. The rules
/// live in an agent handed over in <see cref="OpencodeConfig"/> rather than in flags, so the
/// differences are the <c>--format json</c> output, the prompt handed over on standard input, and
/// the reader that turns its events into this project's own.
/// <para>
/// The launch points opencode at a configuration home of the tool's own, and copies in only the
/// person's providers (ADR-010 §6). The person's sign-ins live in opencode's data folder, which
/// does not move.
/// </para>
/// </remarks>
public sealed class OpencodeHarness(
    IStreamingProcessRunner processes,
    IProcessRunner collect,
    IOptions<OpencodeOptions> options,
    ILogger<OpencodeHarness> logger,
    TimeProvider? time = null,
    IOptionsMonitor<HarnessOptions>? harnesses = null) : IAgentHarness, IAgentChoices, IChatAgent
{
    /// <summary>
    /// The environment variable a shell keeps its current directory in, which opencode reads.
    /// </summary>
    /// <remarks>
    /// Not a Windows variable — a POSIX one, carried by the Node runtime opencode is written for,
    /// and inherited by every child of a process that has one. See <see cref="Arguments"/> for why
    /// this harness overwrites it.
    /// </remarks>
    private const string WorkingDirectoryVariable = "PWD";

    /// <summary>The variable opencode takes its configuration home from.</summary>
    private const string ConfigHomeVariable = "XDG_CONFIG_HOME";

    private readonly OpencodeOptions _options = options.Value;

    private readonly IOptionsMonitor<HarnessOptions>? _harnesses = harnesses;

    private string? _description;

    private string Program => OpencodeExecutable.Resolve(_options.Executable);

    public async IAsyncEnumerable<AgentEvent> RunAsync(
        AgentRunRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var model = request.Model ?? _options.Model;
        var effort = request.Effort ?? Effort;
        var compactAt = HarnessOptions.Normalise(
            request.CompactAt ?? _harnesses?.CurrentValue.For("opencode") ?? 0);
        var reader = new OpencodeEventReader(model, time);

        var home = _options.ResolveHome();
        var personal = OpencodeConfig.PersonalProviders(PersonalConfigFolder(), logger);
        EnsureOwnInstructions(home);

        var launch = new StreamingProcessRequest
        {
            FileName = Program,
            Arguments = Arguments(model, effort, request.ResumeSessionId),
            WorkingDirectory = request.WorkingDirectory,
            StandardInput = request.Prompt,
            Timeout = request.Timeout ?? _options.StepTimeout,
            Environment = new Dictionary<string, string>
            {
                [OpencodeConfig.Variable] = OpencodeConfig.Content(
                    _options.AgentName, model, personal, request.ButtonsAddress, compactAt, logger),

                // A home of the tool's own, so the person's instructions, commands and plugins
                // are never read. Claude Code's skills are turned off by name; the others are
                // denied to the agent (see OpencodeConfig).
                [ConfigHomeVariable] = home,
                ["OPENCODE_DISABLE_CLAUDE_CODE_SKILLS"] = "1",

                // The only way opencode 2 is told the folder — see Arguments.
                [WorkingDirectoryVariable] = request.WorkingDirectory,
            },
        };

        logger.LogInformation(
            "Launching opencode ({Model}, effort {Effort}, agent {Agent}) in {Directory}",
            model, effort, _options.AgentName, request.WorkingDirectory);

        await foreach (var next in AgentProcess.StreamAsync(
            processes, launch, reader.Translate, Note, logger, reader.Closing, cancellationToken))
        {
            yield return next;
        }
    }

    /// <summary>
    /// Holds one chat's conversation: the tool's commands are the agent's only tools, and the
    /// person's instructions, skills and plugins are all kept out.
    /// </summary>
    public async IAsyncEnumerable<AgentEvent> ChatAsync(
        ChatTurn turn,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var reader = new OpencodeEventReader(turn.Model, time);

        var home = _options.ResolveHome();
        var personal = OpencodeConfig.PersonalProviders(PersonalConfigFolder());
        EnsureOwnInstructions(home);

        var launch = new StreamingProcessRequest
        {
            FileName = Program,
            Arguments = ChatArguments(turn),
            WorkingDirectory = turn.Folder,
            StandardInput = turn.Message,
            Timeout = turn.Timeout,
            Environment = new Dictionary<string, string>
            {
                [OpencodeConfig.Variable] = OpencodeConfig.ChatContent(turn.McpAddress, turn.Secret, personal),
                [ConfigHomeVariable] = home,
                ["OPENCODE_DISABLE_CLAUDE_CODE_SKILLS"] = "1",
                [WorkingDirectoryVariable] = turn.Folder,
            },
        };

        // Nothing of a chat's output is logged here: the engine is the one place that logs, so the
        // secret is taken out in one place. The secret travels in the environment only.
        await foreach (var next in AgentProcess.StreamAsync(
            processes, launch, reader.Translate, static _ => { }, NullLogger.Instance, reader.Closing, cancellationToken))
        {
            yield return next;
        }
    }

    public async Task<string> DescribeAsync(CancellationToken cancellationToken = default)
    {
        if (_description is not null)
        {
            return _description;
        }

        // It answers with its name and a version, e.g. "opencode v2.1.4".
        return _description = await AgentProcess.VersionAsync(
            collect, Program, "opencode", logger, cancellationToken);
    }

    public async Task<AgentEntry> ChoicesAsync(string name, CancellationToken cancellationToken = default)
    {
        var configured = _options.Model;
        var variant = Effort;

        var (result, trouble) = await AgentEntries.AskAsync(
            collect, Program, ["models", "--standalone"], "opencode models", cancellationToken);

        if (result is null)
        {
            return AgentEntries.Unavailable(name, configured, variant ?? "", trouble!);
        }

        // One provider/model per line.
        var models = result.StandardOutput
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        return models.Length == 0
            ? AgentEntries.Unavailable(name, configured, variant ?? "", "'opencode models' printed no models.")
            : AgentEntries.Available(
                name, models, configured, variant is null ? [] : [variant], variant ?? "");
    }

    /// <summary>The configured variant, opencode's word for effort, or null when none is set.</summary>
    public string? Effort => string.IsNullOrWhiteSpace(_options.Variant) ? null : _options.Variant.Trim();

    /// <summary>
    /// The command line, for opencode 2. Which folder the run works in is not on it but in the
    /// environment: see <see cref="WorkingDirectoryVariable"/> in <see cref="RunAsync"/>.
    /// </summary>
    /// <remarks>
    /// <b>Starting the process in the folder is not enough.</b> opencode follows the inherited
    /// <c>PWD</c> variable over the folder it was started in, so a stale one hands the agent the
    /// wrong repository (observed 2026-09-19, and again against opencode 2.1.4, which has no
    /// <c>--dir</c>). The harness therefore overwrites the variable with the run's own folder.
    /// <para>
    /// <c>--standalone</c> gives the run a server of its own. Without it opencode 2 hands the work
    /// to one shared background service, which ignores this run's environment — the configuration
    /// home, the deny rules and the buttons — and so runs on the person's own setup.
    /// </para>
    /// </remarks>
    private IReadOnlyList<string> Arguments(string model, string? effort, string? resumeSessionId)
    {
        // The deny rules and the model live in the config opencode reads; --agent loads the agent
        // that carries them. --auto approves anything not denied, so an ask can never hang a run
        // nobody is watching — the explicit denies below the rules still hold.
        List<string> args =
        [
            "run",
            "--standalone",
            "--format", "json",
            "--agent", _options.AgentName,
            "--auto",
        ];

        // Only when one is set: with none, the provider's own default applies. opencode 2 has no
        // --variant; the variant is the part of the model after a '#'.
        if (effort is { } variant)
        {
            args.AddRange(["--model", $"{model}#{variant}"]);
        }

        // The one extra ask continues the session the step already ran; the agent, the directory and
        // the configuration handed over in the environment stay those of the first run.
        if (resumeSessionId is { Length: > 0 })
        {
            args.AddRange(["--session", resumeSessionId]);
        }

        return args;
    }

    /// <summary>
    /// A chat's command line. No agent of the step's and no <c>--auto</c>: the chat's rules are in
    /// the configuration the environment carries, and nothing is left for it to ask about.
    /// </summary>
    private static IReadOnlyList<string> ChatArguments(ChatTurn turn)
    {
        List<string> args =
        [
            "run",
            "--standalone",
            "--format", "json",
            "--model", turn.Model,
        ];

        if (turn.ResumeSessionId is { Length: > 0 })
        {
            args.AddRange(["--session", turn.ResumeSessionId]);
        }

        return args;
    }

    /// <summary>The folder the person's own opencode configuration lives in.</summary>
    private static string PersonalConfigFolder()
    {
        var configured = Environment.GetEnvironmentVariable(ConfigHomeVariable);
        var root = string.IsNullOrWhiteSpace(configured)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config")
            : configured;

        return Path.Combine(root, "opencode");
    }

    /// <summary>
    /// Puts an empty instruction file in the tool's own configuration home when it is missing.
    /// </summary>
    /// <remarks>
    /// opencode reads one global instruction file, <c>AGENTS.md</c> in its configuration folder, so
    /// an empty one of the tool's own stands in for the person's. (opencode 2 reads no
    /// <c>CLAUDE.md</c>, global or in a repository.) The home also holds the <c>node_modules</c>
    /// opencode writes for itself; those are left alone.
    /// <para>
    /// Every run shares the one home, so two first launches can race to create the file; whichever
    /// loses finds it already there, which is all it wanted.
    /// </para>
    /// </remarks>
    private static void EnsureOwnInstructions(string home)
    {
        var folder = Path.Combine(home, "opencode");
        var path = Path.Combine(folder, "AGENTS.md");

        if (File.Exists(path))
        {
            return;
        }

        Directory.CreateDirectory(folder);

        try
        {
            using var created = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.ReadWrite);
        }
        catch (IOException) when (File.Exists(path))
        {
        }
    }

    private void Note(AgentEvent next)
    {
        switch (next)
        {
            case AgentRunStarted started:
                logger.LogInformation(
                    "Agent running as {Model}, session {Session}",
                    started.Model, started.SessionId);
                break;

            case AgentUsedTool used:
                logger.LogDebug("Agent used {Tool}: {Summary}", used.Tool, used.Summary);
                break;

            case AgentRefused refused:
                logger.LogInformation("Agent refused: {Reason}", refused.Reason);
                break;

            case AgentRunFinished finished:
                logger.LogInformation(
                    "Agent finished {Outcome} after {Seconds:0.#}s and {Turns} turns",
                    finished.Outcome, finished.Duration.TotalSeconds, finished.Turns);
                break;
        }
    }
}
