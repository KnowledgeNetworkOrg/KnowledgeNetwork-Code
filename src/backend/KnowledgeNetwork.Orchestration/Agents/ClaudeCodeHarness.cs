using System.Runtime.CompilerServices;
using KnowledgeNetwork.Orchestration.Processes;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace KnowledgeNetwork.Orchestration.Agents;

public sealed class ClaudeCodeHarness(
    IStreamingProcessRunner processes,
    IProcessRunner collect,
    IOptions<AgentOptions> options,
    ILogger<ClaudeCodeHarness> logger) : IAgentHarness
{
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
        var settings = await IsolatedSettingsAsync(cancellationToken);
        var model = request.Model ?? _options.Model;
        var sawFinish = false;

        var launch = new StreamingProcessRequest
        {
            FileName = "claude",
            Arguments = Arguments(settings, model),
            WorkingDirectory = request.WorkingDirectory,
            StandardInput = request.Prompt,
            Timeout = request.Timeout ?? _options.StepTimeout,
        };

        logger.LogInformation(
            "Launching the agent ({Model}, effort {Effort}) in {Directory}",
            model, _options.Effort, request.WorkingDirectory);

        await foreach (var next in processes.StreamAsync(launch, cancellationToken).AsJsonLines(logger, cancellationToken))
        {
            switch (next)
            {
                case JsonOutputLine json:
                    foreach (var translated in AgentEventReader.Translate(json.Json))
                    {
                        sawFinish |= translated is AgentRunFinished;

                        Note(translated);

                        yield return translated;
                    }

                    break;

                case MalformedOutputLine bad:
                    // Reported rather than dropped. A line that does not parse at the moment a run
                    // gets interesting is exactly the thing worth knowing about.
                    yield return new AgentTrouble($"A line of agent output did not parse: {bad.Reason}");
                    break;

                case ProcessErrorLine error:
                    yield return new AgentTrouble(error.Text);
                    break;

                case ProcessEnded ended when ended.Outcome == ProcessOutcome.TimedOut:
                    // The time limit beats anything the agent said on its way out.
                    yield return Stopped(AgentOutcome.TimedOut, ended, "The agent ran out of time and was stopped.");
                    break;

                case ProcessEnded ended when !sawFinish:
                    // It died without a closing record. Standard error is the only account of why.
                    yield return Stopped(
                        AgentOutcome.Failed,
                        ended,
                        ended.StandardError.Length > 0
                            ? ended.StandardError
                            : $"The agent stopped without finishing (exit code {ended.ExitCode}).");
                    break;
            }
        }
    }

    /// <summary>The effort every launch passes as <c>--effort</c>.</summary>
    public string? Effort => _options.Effort;

    public async Task<string> DescribeAsync(CancellationToken cancellationToken = default)
    {
        if (_description is not null)
        {
            return _description;
        }

        try
        {
            var result = await collect.RunAsync(
                new ProcessRequest
                {
                    FileName = "claude",
                    Arguments = ["--version"],
                    Timeout = TimeSpan.FromSeconds(30),
                },
                cancellationToken);

            // It answers "2.1.265 (Claude Code)". The number is the part worth recording.
            var version = result.StandardOutput.Trim().Split(' ').FirstOrDefault() ?? "";

            return _description = version.Length > 0 ? $"claude-code {version}" : "claude-code";
        }
        catch (ProcessRunException ex)
        {
            logger.LogDebug(ex, "Could not read the agent's version.");

            return _description = "claude-code";
        }
    }

    private IReadOnlyList<string> Arguments(string settings, string model)
    {
        var args = new List<string>
        {
            "-p",
            "--output-format", "stream-json",
            "--verbose",
        };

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
            "--effort", _options.Effort,
            "--disallowedTools", .. Denied,

            // The three that stop the machine's own configuration leaking into a run.
            "--disable-slash-commands",
            "--strict-mcp-config",
            "--settings", settings,
        ]);

        return args;
    }

    /// <summary>
    /// An empty settings file, kept well away from any working copy.
    /// </summary>
    /// <remarks>
    /// Clearing environment variables does not stop the agent inheriting the machine's settings,
    /// because the inheritance comes from a file on disk. Pointing it at an empty one does.
    /// <para>
    /// It deliberately does not live in the working copy: a stray file there would show up as an
    /// uncommitted change and be swept into whatever the run commits next.
    /// </para>
    /// </remarks>
    private static async Task<string> IsolatedSettingsAsync(CancellationToken cancellationToken)
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var baseFolder = string.IsNullOrWhiteSpace(appData) ? Path.GetTempPath() : appData;
        var path = Path.Combine(baseFolder, "KnowledgeNetwork-Code", "agent-settings.json");

        if (!File.Exists(path))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);

            await File.WriteAllTextAsync(path, "{}", cancellationToken);
        }

        return path;
    }

    private static AgentRunFinished Stopped(AgentOutcome outcome, ProcessEnded ended, string text) =>
        new(outcome, text, ended.Duration, 0, null, null);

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
