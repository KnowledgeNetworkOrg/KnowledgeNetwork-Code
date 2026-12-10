using KnowledgeNetworkCode.Orchestration.Runs.RunModel;

namespace KnowledgeNetworkCode.Orchestration.Commands;

public sealed record WaitingRun
{
    public required string Run { get; init; }

    public required string Repository { get; init; }

    public int? CardNumber { get; init; }

    public required string CardTitle { get; init; }

    public required RunState State { get; init; }

    public required StandstillKind Standstill { get; init; }

    public StandstillStep? Step { get; init; }

    public PauseFacts? Pause { get; init; }
}
