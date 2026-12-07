using KnowledgeNetworkCode.Orchestration.Runs.RunModel;

namespace KnowledgeNetworkCode.Orchestration.TestSupport.Builders;

/// <summary>A workflow's steps, as a test lists them before any run has copied them.</summary>
internal static class WorkflowStepsBuilder
{
    /// <summary>A list of steps each named for its kind.</summary>
    public static IReadOnlyList<WorkflowStep> OfKinds(params RunStepKind[] kinds) =>
        kinds
            .Select(kind => new WorkflowStep
            {
                Kind = kind,
                Name = kind.ToString(),
                Performer = Workflow.PerformerOf(kind),
            })
            .ToList();
}
