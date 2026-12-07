using KnowledgeNetworkCode.Orchestration.Processes;

namespace KnowledgeNetworkCode.Orchestration.Agents;

/// <summary>What to ask an agent to do, and where.</summary>
public sealed record AgentRunRequest
{
    /// <summary>The working copy the agent runs inside. It sees this directory and nothing above it.</summary>
    public required string WorkingDirectory { get; init; }

    /// <summary>
    /// The instructions. Handed over on standard input, which is then closed, so nothing needs
    /// quoting and newlines survive verbatim.
    /// </summary>
    public required string Prompt { get; init; }

    /// <summary>Overrides the configured time limit for this one run.</summary>
    public TimeSpan? Timeout { get; init; }

    /// <summary>
    /// Runs this step under a model other than the configured one. Null means the configured model.
    /// </summary>
    /// <remarks>
    /// How a step's own model reaches the harness without a second registry. Decided by
    /// <c>ADR-006-agent-identity-is-per-step.md</c>.
    /// </remarks>
    public string? Model { get; init; }

    /// <summary>
    /// Runs this step at an effort other than the configured one. Null means the configured effort,
    /// which is also what an agent that offers no choice uses.
    /// </summary>
    public string? Effort { get; init; }

    /// <summary>
    /// The point this step compacts at: 0 is the agent's own, a positive number is a token count,
    /// and null leaves the harness's own setting to decide.
    /// </summary>
    public int? CompactAt { get; init; }

    /// <summary>
    /// The address of this step's buttons, or null when the step has none (ADR-010).
    /// </summary>
    public string? ButtonsAddress { get; init; }

    /// <summary>
    /// The agent's own id of a session to continue, or null to start a new one. Set only for the one
    /// extra ask of a Check or Review that ended without pressing its answer (ADR-010).
    /// </summary>
    public string? ResumeSessionId { get; init; }
}

/// <summary>
/// Launches a coding agent inside a working copy and reports what it does, as it does it.
/// </summary>
/// <remarks>
/// The contract every coding-agent CLI is reached through, so a new terminal tool is one
/// implementation of this and one entry in <see cref="AgentHarnessRegistry"/>. The interface deals
/// only in <see cref="AgentEvent"/>, never in the vendor's own JSON, so a second agent is a second
/// implementation here rather than a change everywhere above.
/// <para>
/// <b>This is where the project's central rule becomes code.</b> "The agent edits files and
/// nothing else" is not a convention enforced by hope: each implementation denies git, the GitHub
/// CLI and docker at launch, and refuses anything that would stop to ask a person.
/// </para>
/// </remarks>
public interface IAgentHarness
{
    /// <summary>
    /// Runs the agent, handing over each event while it is still working.
    /// </summary>
    /// <remarks>
    /// Throws <see cref="ProcessRunException"/> if the agent could not be started at all — there
    /// is no subscription to report that into, so it is the one failure that is an exception.
    /// </remarks>
    IAsyncEnumerable<AgentEvent> RunAsync(
        AgentRunRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Which agent and version this is, as <c>claude-code 2.1.265</c>, for the record a step
    /// commit leaves behind.
    /// </summary>
    Task<string> DescribeAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// How hard the model is told to work, as <c>xhigh</c>, or null for an agent launched without
    /// such a setting.
    /// </summary>
    string? Effort => null;
}
