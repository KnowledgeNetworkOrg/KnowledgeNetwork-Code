using System.Runtime.CompilerServices;
using KnowledgeNetwork.Orchestration.Processes;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace KnowledgeNetwork.Orchestration.Agents;

/// <summary>
/// Runs opencode inside a working copy and reports what it does, as it does it.
/// </summary>
/// <remarks>
/// The second <see cref="IAgentHarness"/>. opencode produces the same shape of streamed events that
/// Claude Code does, and the same denial of git, the GitHub CLI, docker and questions. The rules
/// live in an agent handed over in <see cref="OpencodeConfig"/> rather than in flags, so the
/// differences are the <c>--format json</c> output, the prompt handed over on standard input, and
/// the reader that turns its events into this project's own.
/// </remarks>
public sealed class OpencodeHarness(
    IStreamingProcessRunner processes,
    IProcessRunner collect,
    IOptions<OpencodeOptions> options,
    ILogger<OpencodeHarness> logger) : IAgentHarness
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

    private readonly OpencodeOptions _options = options.Value;

    /// <summary>Worked out once. The version does not change while the application is running.</summary>
    private string? _description;

    public async IAsyncEnumerable<AgentEvent> RunAsync(
        AgentRunRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var model = request.Model ?? _options.Model;
        var reader = new OpencodeEventReader(model);
        var sawFinish = false;

        var launch = new StreamingProcessRequest
        {
            FileName = OpencodeExecutable.Resolve(_options.Executable),
            Arguments = Arguments(request.WorkingDirectory),
            WorkingDirectory = request.WorkingDirectory,
            StandardInput = request.Prompt,
            Timeout = request.Timeout ?? _options.StepTimeout,
            Environment = new Dictionary<string, string>
            {
                [OpencodeConfig.Variable] = OpencodeConfig.Content(_options.AgentName, model),

                // Both halves of saying the same thing twice — see Arguments.
                [WorkingDirectoryVariable] = request.WorkingDirectory,
            },
        };

        logger.LogInformation(
            "Launching opencode ({Model}, agent {Agent}) in {Directory}",
            model, _options.AgentName, request.WorkingDirectory);

        await foreach (var next in processes.StreamAsync(launch, cancellationToken).AsJsonLines(logger, cancellationToken))
        {
            switch (next)
            {
                case JsonOutputLine json:
                    foreach (var translated in reader.Translate(json.Json))
                    {
                        sawFinish |= translated is AgentRunFinished;

                        Note(translated);

                        yield return translated;
                    }

                    break;

                case MalformedOutputLine bad:
                    yield return new AgentTrouble($"A line of agent output did not parse: {bad.Reason}");
                    break;

                case ProcessErrorLine error:
                    yield return new AgentTrouble(error.Text);
                    break;

                case ProcessEnded ended when ended.Outcome == ProcessOutcome.TimedOut:
                    yield return Stopped(AgentOutcome.TimedOut, ended, "The agent ran out of time and was stopped.");
                    break;

                case ProcessEnded ended when !sawFinish:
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
                    FileName = OpencodeExecutable.Resolve(_options.Executable),
                    Arguments = ["--version"],
                    Timeout = TimeSpan.FromSeconds(30),
                },
                cancellationToken);

            // It answers with a plain version number, e.g. "1.18.31".
            var version = result.StandardOutput.Trim().Split(' ').FirstOrDefault() ?? "";

            return _description = version.Length > 0 ? $"opencode {version}" : "opencode";
        }
        catch (ProcessRunException ex)
        {
            logger.LogDebug(ex, "Could not read the agent's version.");

            return _description = "opencode";
        }
    }

    /// <summary>The configured variant, opencode's word for effort, or null when none is set.</summary>
    public string? Effort => string.IsNullOrWhiteSpace(_options.Variant) ? null : _options.Variant.Trim();

    /// <summary>
    /// The command line, including the working copy said out loud as <c>--dir</c>.
    /// </summary>
    /// <remarks>
    /// <b>Starting the process in the folder is not enough.</b> opencode re-reads the inherited
    /// <c>PWD</c> variable and moves its work there, so a server started somewhere else hands every
    /// agent a stale folder and the run edits the wrong repository. Observed 2026-09-19: a run
    /// launched correctly in its own working copy created a second instance in the folder the
    /// server had been started from, a fraction of a second later, and committed nothing.
    /// <para>
    /// Both halves are deliberate. <c>--dir</c> is what opencode documents and what was measured to
    /// win over the inherited variable; overwriting the variable as well means anything opencode
    /// starts in turn, which does not get the flag, still sees the run's own folder. Claude Code
    /// needs neither and is unaffected.
    /// </para>
    /// </remarks>
    private IReadOnlyList<string> Arguments(string workingDirectory)
    {
        // The deny rules and the model live in the config opencode reads; --agent loads the agent
        // that carries them. --auto approves anything not denied, so an ask can never hang a run
        // nobody is watching — the explicit denies below the rules still hold.
        List<string> args =
        [
            "run",
            "--format", "json",
            "--agent", _options.AgentName,
            "--auto",
            "--dir", workingDirectory,
        ];

        // Only when one is set: with none, the provider's own default applies.
        if (Effort is { } variant)
        {
            args.AddRange(["--variant", variant]);
        }

        return args;
    }

    private static AgentRunFinished Stopped(AgentOutcome outcome, ProcessEnded ended, string text) =>
        new(outcome, text, ended.Duration, 0, null, null);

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
