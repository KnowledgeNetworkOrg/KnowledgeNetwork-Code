namespace KnowledgeNetworkCode.Orchestration.Runs.RunModel;

/// <summary>Names a step the way a reader of the record can find it.</summary>
public static class StepNaming
{
    /// <summary>The word a session file gives a loop, or null for a step the workflow started.</summary>
    public static string? LoopWord(RunStepOrigin? loop) => loop switch
    {
        RunStepOrigin.ReviewLoop => "review",
        RunStepOrigin.LandLoop => "land",
        _ => null,
    };

    /// <summary>The step with this ID in the run's steps or its dropped steps, or null when none has it.</summary>
    public static NamedStep? Of(Run run, int id)
    {
        var step = run.Steps.FirstOrDefault(one => one.Id == id)
            ?? run.DroppedSteps.FirstOrDefault(one => one.Id == id);

        return step is null
            ? null
            : new NamedStep(
                step.Id,
                step.Name,
                step.Round ?? 0,
                LoopWord(step.Origin),
                step.Kind == RunStepKind.Review ? step.ReviewerRole ?? ReviewerRole.Journey : null);
    }
}
