using KnowledgeNetwork.Orchestration.Settings;
using Microsoft.Extensions.Options;

namespace KnowledgeNetwork.Orchestration.Runs;

/// <summary>Where a new run's list of steps comes from.</summary>
/// <remarks>
/// Asked once per run, at start, and the run keeps the answer: changing a setting afterwards never
/// rewrites a run already under way. Today the only answer is the built-in default with the
/// review rounds the settings ask for; the card that stores the workflow so a person can edit it
/// swaps in an implementation that reads that instead.
/// </remarks>
public interface IWorkflowSource
{
    /// <summary>The steps a new run should carry, in order.</summary>
    IReadOnlyList<WorkflowStep> Steps();
}

/// <summary>
/// The built-in list, with a Review-and-Fix pair added for each configured round.
/// </summary>
/// <remarks>
/// The pairs go after the Edit step and before the Check step, so the build and tests judge the
/// fixed code rather than the code the review objected to. Every round runs even after a clean
/// review, because the list carries no conditions (ADR-004): a Fix step with nothing to fix
/// succeeds quickly and says so.
/// </remarks>
public sealed class DefaultWorkflowSource(IOptionsMonitor<ReviewOptions> review) : IWorkflowSource
{
    public IReadOnlyList<WorkflowStep> Steps()
    {
        // Capped here as well as refused by the API, because the settings file is a person's to
        // hand-edit, and every round is two agent sessions nobody asked to pay for.
        var rounds = Math.Clamp(review.CurrentValue.Rounds, 0, ReviewOptions.MaxRounds);

        if (rounds == 0)
        {
            return Workflow.Default.Steps;
        }

        var steps = new List<WorkflowStep>();

        foreach (var step in Workflow.Default.Steps)
        {
            if (step.Kind == RunStepKind.Check)
            {
                for (var round = 0; round < rounds; round++)
                {
                    steps.Add(new WorkflowStep
                    {
                        Kind = RunStepKind.Review,
                        Name = "Review",
                        Performer = RunPerformer.Agent,
                    });

                    // An ordinary Edit named Fix: there is no Fix kind, and none is needed.
                    steps.Add(new WorkflowStep
                    {
                        Kind = RunStepKind.Edit,
                        Name = "Fix",
                        Performer = RunPerformer.Agent,
                    });
                }
            }

            steps.Add(step);
        }

        return steps;
    }
}
