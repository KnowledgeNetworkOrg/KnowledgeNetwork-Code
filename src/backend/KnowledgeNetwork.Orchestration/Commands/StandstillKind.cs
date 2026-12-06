namespace KnowledgeNetwork.Orchestration.Commands;

public enum StandstillKind
{
    NotStandingStill,
    WaitingToStart,
    AsksThePerson,
    NothingRunsTheNextStep,
    PausedByThePerson,
    Failed,
    Interrupted,
    Cancelled,
    Finished,
}
