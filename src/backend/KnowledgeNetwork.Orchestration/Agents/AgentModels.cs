using KnowledgeNetwork.Orchestration.Processes;
using Microsoft.Extensions.Options;

namespace KnowledgeNetwork.Orchestration.Agents;

/// <summary>
/// One agent as the board offers it: whether it can be run on this machine, and the models it can
/// be run with.
/// </summary>
public sealed record AgentEntry
{
    /// <summary>The name a run stores, e.g. <c>claude</c> or <c>opencode</c>.</summary>
    public required string Name { get; init; }

    /// <summary>Whether the agent can be run on this machine now. Not a check that it is signed in.</summary>
    public required bool Available { get; init; }

    /// <summary>One sentence saying why the agent is not available. Null when it is.</summary>
    public string? UnavailableReason { get; init; }

    /// <summary>The models the agent offers. Empty when the agent is not available.</summary>
    public required IReadOnlyList<string> Models { get; init; }

    /// <summary>
    /// The configured model, which a run uses when a step names none. An available agent lists it
    /// even if the agent itself does not.
    /// </summary>
    public required string DefaultModel { get; init; }

    /// <summary>The efforts the agent offers. Empty when it offers no choice, or is not available.</summary>
    public required IReadOnlyList<string> Efforts { get; init; }

    /// <summary>
    /// The configured effort, which a run uses when a step names none. Empty when the agent has no
    /// such setting.
    /// </summary>
    public required string DefaultEffort { get; init; }
}

/// <summary>What the tool knows about each agent it supports: whether it can run, and its models.</summary>
public interface IAgentModels
{
    /// <summary>
    /// One entry per agent in <see cref="IAgentHarnessRegistry.Names"/>. An agent whose list cannot
    /// be read is unavailable, with its reason, and is never an exception.
    /// </summary>
    Task<IReadOnlyList<AgentEntry>> ListAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// The concrete listing: Claude Code's fixed aliases, and whatever <c>opencode models</c> prints.
/// </summary>
/// <remarks>
/// Nothing is kept between calls. Which providers opencode has set up changes while the tool is
/// running, and a list cached at startup would offer a model that the next run cannot use.
/// </remarks>
public sealed class AgentModels(
    IAgentHarnessRegistry registry,
    IProcessRunner processes,
    IOptions<AgentOptions> claudeOptions,
    IOptions<OpencodeOptions> opencodeOptions) : IAgentModels
{
    /// <summary>
    /// Claude Code has no command that lists models, and <c>--model</c> takes an alias as readily as
    /// a full name. An alias always means the latest model of its family, so this list never goes stale.
    /// </summary>
    private static readonly string[] ClaudeAliases = ["fable", "opus", "sonnet", "haiku"];

    /// <summary>Claude Code's fixed effort levels, in the order its own help lists them.</summary>
    private static readonly string[] ClaudeEfforts = ["low", "medium", "high", "xhigh", "max"];

    /// <summary>A slow program is given up on, so one wedged agent cannot hold the board's list.</summary>
    private static readonly TimeSpan GiveUpAfter = TimeSpan.FromSeconds(10);

    public async Task<IReadOnlyList<AgentEntry>> ListAsync(CancellationToken cancellationToken = default) =>
        await Task.WhenAll(registry.Names.Select(name => EntryAsync(name, cancellationToken)));

    private Task<AgentEntry> EntryAsync(string name, CancellationToken cancellationToken) =>
        name.ToLowerInvariant() switch
        {
            "claude" => ClaudeCodeAsync(name, cancellationToken),
            "opencode" => OpencodeAsync(name, cancellationToken),
            _ => Task.FromResult(Unavailable(
                name, "", "", $"This tool does not know how to list the models of '{name}'.")),
        };

    private async Task<AgentEntry> ClaudeCodeAsync(string name, CancellationToken cancellationToken)
    {
        var configured = claudeOptions.Value.Model;

        var (_, trouble) = await AskAsync("claude", ["--version"], "claude --version", cancellationToken);

        return trouble is null
            ? Available(name, ClaudeAliases, configured, ClaudeEfforts, claudeOptions.Value.Effort)
            : Unavailable(name, configured, claudeOptions.Value.Effort, trouble);
    }

    private async Task<AgentEntry> OpencodeAsync(string name, CancellationToken cancellationToken)
    {
        var configured = opencodeOptions.Value.Model;

        // Started the way the harness starts it, so the list and a run mean the same program.
        var (result, trouble) = await AskAsync(
            OpencodeExecutable.Resolve(opencodeOptions.Value.Executable),
            ["models"],
            "opencode models",
            cancellationToken);

        if (result is null)
        {
            return Unavailable(name, configured, "", trouble!);
        }

        // One provider/model per line.
        var models = result.StandardOutput
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        return models.Length == 0
            ? Unavailable(name, configured, "", "'opencode models' printed no models.")
            : Available(name, models, configured, [], "");
    }

    /// <summary>
    /// Runs <paramref name="program"/>, and says in a sentence why it did not succeed. Exactly one of
    /// the two results is null.
    /// </summary>
    /// <remarks>
    /// <paramref name="command"/> is what a person would type, because the program is often a full path
    /// that means nothing to the reader.
    /// </remarks>
    private async Task<(ProcessResult? Result, string? Trouble)> AskAsync(
        string program,
        IReadOnlyList<string> arguments,
        string command,
        CancellationToken cancellationToken)
    {
        try
        {
            var result = await processes.RunAsync(
                new ProcessRequest { FileName = program, Arguments = arguments, Timeout = GiveUpAfter },
                cancellationToken);

            return result.Succeeded
                ? (result, null)
                : (null, $"'{command}' exited with code {result.ExitCode}.{FirstLine(result.StandardError)}");
        }
        catch (ProcessRunException ex)
        {
            // Could not be started, or did not finish in time; the message already says which.
            return (null, ex.Message);
        }
    }

    private static string FirstLine(string text)
    {
        var first = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .FirstOrDefault();

        return first is null ? "" : $" {first}";
    }

    /// <summary>
    /// An available entry. A configured model or effort the agent does not list is added, because the
    /// person's configuration is never second-guessed.
    /// </summary>
    private static AgentEntry Available(
        string name,
        IEnumerable<string> models,
        string configured,
        IEnumerable<string> efforts,
        string configuredEffort)
    {
        var listed = models.ToList();

        if (!string.IsNullOrWhiteSpace(configured) && !listed.Contains(configured))
        {
            listed.Add(configured);
        }

        var offered = efforts.ToList();

        // An effort the board preselects is sent as a choice, so one missing here would refuse
        // every start from the board.
        if (!string.IsNullOrWhiteSpace(configuredEffort) && offered.Count > 0 && !offered.Contains(configuredEffort))
        {
            offered.Add(configuredEffort);
        }

        return new AgentEntry
        {
            Name = name,
            Available = true,
            Models = listed,
            DefaultModel = configured,
            Efforts = offered,
            DefaultEffort = configuredEffort,
        };
    }

    private static AgentEntry Unavailable(
        string name, string configured, string configuredEffort, string reason) =>
        new()
        {
            Name = name,
            Available = false,
            UnavailableReason = reason,
            Models = [],
            DefaultModel = configured,
            Efforts = [],
            DefaultEffort = configuredEffort,
        };
}
