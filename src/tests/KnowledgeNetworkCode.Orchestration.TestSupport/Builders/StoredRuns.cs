using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Runs.StepMoves;
using KnowledgeNetworkCode.Orchestration.Runs.Storage;

namespace KnowledgeNetworkCode.Orchestration.TestSupport.Builders;

/// <summary>
/// Stores a run built part-way through, as the coordinator would have left it, by the moves that
/// would have got it there.
/// </summary>
/// <remarks>
/// <see cref="IRunStore.Add"/> takes only a run whose steps are all waiting, and a state changes only
/// by a move, so a test that wants a run stored at a failed Edit walks it there. The stored run is
/// the one described, except that a started step's start and finish times are its moves' own, since
/// only a move changes them. Its moves are real.
/// </remarks>
internal static class StoredRuns
{
    /// <summary>Stores <paramref name="run"/>, every step moved to the state it has there.</summary>
    /// <returns>The run as stored.</returns>
    /// <exception cref="ArgumentException">
    /// The run's prepare step is waiting, which no move leads back to once the run is stored, or a
    /// step is in a state its performer never reaches.
    /// </exception>
    public static Run AddWithMoves(IRunStore store, Run run)
    {
        run = run.Numbered();

        store.Add(run with { Steps = [.. run.Steps.Select(step => step with { State = RunStepState.Waiting })] });

        for (var position = 0; position < run.Steps.Count; position++)
        {
            var step = run.Steps[position];

            foreach (var @event in EventsTo(step, position))
            {
                var moved = store.Move(
                    run.Id,
                    position,
                    @event,
                    step.Detail,
                    step.StartCommit,
                    current => current.Recording(position, step.Commit, step.SessionId, step.RanWith));

                if (moved is not MoveResult.Moved)
                {
                    throw new ArgumentException(
                        $"Step {position} could not be moved by {@event}: {moved}.", nameof(run));
                }
            }
        }

        return store.Find(run.Id)
            ?? throw new InvalidOperationException("The run was stored and is gone.");
    }

    /// <summary>
    /// The run as the tool would have numbered it: each step without an identity given the next one
    /// in list order, and the run's next identity past them all.
    /// </summary>
    /// <remarks>
    /// For a run a test builds by hand. The store numbers nothing and refuses a step without an
    /// identity, so the test gives them, as <c>Workflow.NewSteps</c> does when a run starts.
    /// </remarks>
    public static Run Numbered(this Run run)
    {
        var next = Math.Max(run.NextStepId, run.Steps.Select(step => step.Id).DefaultIfEmpty(0).Max() + 1);
        var steps = new List<RunStep>(run.Steps.Count);

        foreach (var step in run.Steps)
        {
            steps.Add(step.Id == 0 ? step with { Id = next++ } : step);
        }

        return run with { Steps = steps, NextStepId = next };
    }

    /// <summary>The events that take a step from where it stands once added to its state in the run.</summary>
    private static StepEvent[] EventsTo(RunStep step, int position)
    {
        // Add has already started Prepare, and nothing leads back to waiting.
        if (position == 0)
        {
            return step.State switch
            {
                RunStepState.Running => [],
                RunStepState.Succeeded => [StepEvent.Finish],
                RunStepState.Failed => [StepEvent.Fail],
                RunStepState.Interrupted => [StepEvent.Interrupt],
                RunStepState.Cancelled => [StepEvent.Cancel],
                _ => throw new ArgumentException(
                    $"A stored run's prepare step cannot be {step.State}: Add starts it."),
            };
        }

        if (step.Performer == RunPerformer.Person)
        {
            return step.State switch
            {
                RunStepState.Waiting => [],
                RunStepState.Succeeded => [StepEvent.Answer],
                RunStepState.Failed => [StepEvent.Fail],
                RunStepState.Interrupted => [StepEvent.Interrupt],
                RunStepState.Cancelled => [StepEvent.Cancel],
                _ => throw new ArgumentException($"A person's step is never {step.State}."),
            };
        }

        return step.State switch
        {
            RunStepState.Waiting => [],
            RunStepState.Running => [StepEvent.Start],
            RunStepState.Succeeded => [StepEvent.Start, StepEvent.Finish],
            RunStepState.FixRequested => [StepEvent.Start, StepEvent.RequestFix],
            RunStepState.Failed => [StepEvent.Start, StepEvent.Fail],
            RunStepState.Interrupted => [StepEvent.Start, StepEvent.Interrupt],

            // The Land step cannot be cancelled once it has started, so a cancelled one never started.
            RunStepState.Cancelled when step.Kind == RunStepKind.Land => [StepEvent.Cancel],

            // A step the run cancelled before it began (D2): a described step with no started time
            // never started, so it is cancelled straight from waiting.
            RunStepState.Cancelled when step.StartedAt is null => [StepEvent.Cancel],
            RunStepState.Cancelled => [StepEvent.Start, StepEvent.Cancel],
            _ => throw new ArgumentException($"A stored run's step cannot be {step.State}."),
        };
    }
}
