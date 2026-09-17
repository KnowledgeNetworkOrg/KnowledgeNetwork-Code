namespace KnowledgeNetwork.Orchestration.Runs;

/// <summary>Where a new run's list of steps comes from.</summary>
/// <remarks>
/// Asked once per run, at start. Today the only answer is the built-in default; the card that
/// stores the workflow so a person can edit it swaps in an implementation that reads it.
/// </remarks>
public interface IWorkflowSource
{
    /// <summary>The steps a new run should carry, in order.</summary>
    IReadOnlyList<WorkflowStep> Steps();
}

/// <summary>Always the built-in list, <see cref="Workflow.Default"/>.</summary>
public sealed class DefaultWorkflowSource : IWorkflowSource
{
    public IReadOnlyList<WorkflowStep> Steps() => Workflow.Default.Steps;
}
