using KnowledgeNetworkCode.Orchestration.Agents;

namespace KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;

/// <summary>What an agent step spent, as its commit's trailers say it.</summary>
/// <remarks>
/// The figures are the agent's own report: the tool keeps no price list. Duration and Turns are
/// plain values that stay at zero when no run reported them; the dollars and each token count are
/// null when the agent said nothing.
/// </remarks>
public sealed record StepSpending(decimal? SizeInDollars, TimeSpan Duration, int Turns, AgentUsage? Usage);
