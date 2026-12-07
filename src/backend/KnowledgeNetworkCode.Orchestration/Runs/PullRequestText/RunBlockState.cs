using KnowledgeNetworkCode.Orchestration.Runs.RunModel;

namespace KnowledgeNetworkCode.Orchestration.Runs.PullRequestText;

/// <summary>The run's state as its pull request's run block says it, in six words.</summary>
public static class RunBlockState
{
    /// <summary>The block's word for this run, worked out from the run alone.</summary>
    /// <remarks>
    /// A person's step counts as waiting before it is marked reached, because the walk rebuilds the
    /// description before it does that (#194). A pause and a resume need no rebuild of their own:
    /// both say the same word.
    /// </remarks>
    public static string Of(Run run) => run.State switch
    {
        RunState.Cancelled => "cancelled",
        RunState.Failed => "failed",
        RunState.Finished => "finished",
        RunState.Interrupted => "interrupted",
        RunState.Paused => "waiting-on-a-person",
        _ => run.CurrentPosition is { } position
            && run.Steps[position].Performer == RunPerformer.Person
            ? "waiting-on-a-person"
            : "under-way",
    };
}
