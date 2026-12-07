namespace KnowledgeNetworkCode.Orchestration.Runs.RunModel;

/// <summary>Where a new run's list of steps comes from.</summary>
/// <remarks>
/// Asked once per run, at start, and the run keeps the answer: changing the workflow afterwards
/// never rewrites a run already under way. Today the only answer is the built-in default; the card
/// that stores the workflow so a person can edit it swaps in an implementation that reads that
/// instead.
/// </remarks>
public interface IWorkflowSource
{
    /// <summary>The steps a new run should carry, in order.</summary>
    IReadOnlyList<WorkflowStep> Steps();
}

/// <summary>The built-in list, <see cref="Workflow.Default"/>.</summary>
public sealed class DefaultWorkflowSource : IWorkflowSource
{
    public IReadOnlyList<WorkflowStep> Steps() => Workflow.Default.Steps;
}
