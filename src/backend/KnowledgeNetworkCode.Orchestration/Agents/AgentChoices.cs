using KnowledgeNetworkCode.Orchestration.Processes;

namespace KnowledgeNetworkCode.Orchestration.Agents;

/// <summary>What one agent offers a run: whether it can run here, and its models and efforts.</summary>
public interface IAgentChoices
{
    /// <summary>
    /// This agent's entry, built without throwing when its program cannot be reached. It is passed
    /// the name a run stores so the entry answers under that name wherever the registry placed it.
    /// </summary>
    Task<AgentEntry> ChoicesAsync(string name, CancellationToken cancellationToken = default);
}

/// <summary>The parts every agent's listing shares.</summary>
internal static class AgentEntries
{
    /// <summary>A slow program is given up on, so one wedged agent cannot hold the board's list.</summary>
    internal static readonly TimeSpan GiveUpAfter = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Runs <paramref name="program"/>, and says in a sentence why it did not succeed. Exactly one of
    /// the two results is null.
    /// </summary>
    /// <remarks>
    /// <paramref name="command"/> is what a person would type, because the program is often a full path
    /// that means nothing to the reader.
    /// </remarks>
    internal static async Task<(ProcessResult? Result, string? Trouble)> AskAsync(
        IProcessRunner processes,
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
    internal static AgentEntry Available(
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

    internal static AgentEntry Unavailable(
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
