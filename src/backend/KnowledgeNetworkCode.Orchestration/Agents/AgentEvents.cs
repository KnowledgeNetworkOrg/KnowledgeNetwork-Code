namespace KnowledgeNetworkCode.Orchestration.Agents;

/// <summary>
/// Something an agent did, in this project's words rather than a vendor's.
/// </summary>
/// <remarks>
/// <b>Why this exists at all.</b> Claude Code emits its own JSON shapes. Sending those straight
/// to a browser would weld the screen to one vendor's format, and a second agent could then never
/// be added without rewriting the page. So everything a run produces is translated into this
/// small vocabulary on the way out, and nothing above the agent harness ever sees vendor JSON.
/// <para>
/// The set is deliberately short. Every kind here was observed in a real run during the streaming
/// spike (issue #29); nothing is included because it might one day be useful.
/// </para>
/// </remarks>
public abstract record AgentEvent;

/// <summary>The agent is running. First event of every run.</summary>
/// <param name="Model">
/// Which model it is actually using, as the agent reports it. Null when it reported none: nothing
/// is invented here, so a caller that needs a name falls back to the one the step asked for rather
/// than recording a placeholder as though the agent had said it.
/// </param>
/// <param name="SessionId">
/// The agent's own id for this conversation. Kept because resuming a run is the obvious next
/// thing anyone will ask for, and it cannot be recovered afterwards if it was never read.
/// </param>
/// <param name="ToolCount">
/// How many tools the agent loaded. Worth carrying because it is the number that showed the
/// launch configuration was being inherited from the machine rather than stated by the harness.
/// </param>
public sealed record AgentRunStarted(string? Model, string? SessionId, int ToolCount) : AgentEvent;

/// <summary>The agent said something a person would read.</summary>
public sealed record AgentSaid(string Text) : AgentEvent;

/// <summary>The agent's own reasoning, when the model exposes it.</summary>
/// <remarks>Kept apart from <see cref="AgentSaid"/> so a view can show it differently, or not at all.</remarks>
public sealed record AgentThought(string Text) : AgentEvent;

/// <summary>
/// The agent used a tool.
/// </summary>
/// <param name="Tool">The tool's name, as the agent names it.</param>
/// <param name="Summary">
/// The interesting argument — the command, or the file path — reduced to one line.
/// </param>
/// <remarks>
/// <b>The summary is not decoration.</b> How an agent edits files turns out to be the model's
/// habit rather than the CLI's: on identical tasks one model went through the shell with
/// <c>cat</c> while another used the file tools. So "used Bash" says nothing and
/// "used Bash (dotnet build)" says everything, and this has to read well for both habits without
/// being built around either.
/// </remarks>
public sealed record AgentUsedTool(string Tool, string Summary) : AgentEvent;

/// <summary>A tool came back.</summary>
/// <param name="Failed">
/// Whether the tool itself reported a failure. A failing tool is ordinary — a build that does not
/// compile is exactly what <c>check</c> is for — so this is a fact about the tool, never about
/// the run.
/// </param>
public sealed record AgentToolReturned(string Summary, bool Failed) : AgentEvent;

/// <summary>
/// A tool call was refused before it happened.
/// </summary>
/// <remarks>
/// <b>A refusal is not an error, and must never be shown as one.</b> It is this project's central
/// rule working exactly as designed: the agent edits files and nothing else, so git, the GitHub
/// CLI and docker are denied at launch. A run full of refusals is a run being kept honest.
/// </remarks>
public sealed record AgentRefused(string Reason) : AgentEvent;

/// <summary>
/// How much of the account's allowance has been used, as fractions between 0 and 1.
/// </summary>
/// <remarks>
/// This arrives several times <em>during</em> a run rather than at the end, which is what lets a
/// run out of allowance be seen coming instead of met as a crash. On a subscription nothing is
/// billed: exhausting the window stops runs rather than spending money.
/// </remarks>
public sealed record AgentAllowance(double? FiveHourUsed, double? SevenDayUsed) : AgentEvent;

/// <summary>
/// The agent harness itself had a problem — a line that did not parse, or the CLI complaining on
/// its error stream.
/// </summary>
/// <remarks>
/// Distinct from a step failing. This says the pipe is unhappy, not that the work went badly.
/// </remarks>
public sealed record AgentTrouble(string Reason) : AgentEvent;

/// <summary>How a whole agent run ended.</summary>
public enum AgentOutcome
{
    /// <summary>The agent finished and reported success.</summary>
    Succeeded,

    /// <summary>The agent ran and reported a failure, or exited non-zero.</summary>
    Failed,

    /// <summary>
    /// The account's allowance ran out. Nothing to do with the card, and it must not be reported
    /// as the card failing. The step ends <c>Interrupted</c> (#197).
    /// </summary>
    OutOfAllowance,

    /// <summary>It outlived the time allowed for the step and was killed.</summary>
    TimedOut,

    /// <summary>The agent could not be started at all.</summary>
    CouldNotRun,
}

/// <summary>
/// What an agent reported spending: its token counts, and the time it spent in the model.
/// </summary>
/// <remarks>
/// A number the agent did not report is null, never zero. Kept as each agent reports it, so the two
/// are not comparable one to one (<c>RUN_STORE_DESIGN.md</c> §14).
/// </remarks>
public sealed record AgentUsage(
    long? InputTokens,
    long? OutputTokens,
    long? CacheReadTokens,
    long? CacheWriteTokens,
    long? ReasoningTokens,
    TimeSpan? ModelTime);

/// <summary>
/// The agent stopped. A run's last one is its account. An opencode agent woken after a stop sends
/// another, each holding the totals so far.
/// </summary>
/// <param name="Text">The agent's closing message: its plan, its summary, or its reason for failing.</param>
/// <param name="Turns">How many exchanges the run took.</param>
/// <param name="SizeInDollars">
/// What the run would have cost at pay-as-you-go prices. On a subscription nothing is billed, so
/// this is a size measurement wearing a currency symbol — useful for comparing two runs, useless
/// as an invoice.
/// </param>
/// <param name="Usage">What the agent reported spending, or null when it reported none.</param>
public sealed record AgentRunFinished(
    AgentOutcome Outcome,
    string Text,
    TimeSpan Duration,
    int Turns,
    decimal? SizeInDollars,
    string? SessionId,
    AgentUsage? Usage = null) : AgentEvent;
