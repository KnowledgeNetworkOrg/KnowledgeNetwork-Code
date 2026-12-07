namespace KnowledgeNetworkCode.Orchestration.Runs.RunModel;

/// <summary>How many times the review block went from its reviews back to its tests.</summary>
public static class BlockReturns
{
    /// <summary>Each block Check in the tests that follows a block Review with no block Check or Review between.</summary>
    public static int Count(Run run)
    {
        var count = 0;
        var afterAReview = false;

        foreach (var step in run.Steps)
        {
            if (step is { Kind: RunStepKind.Review, BlockPart: RunStepBlockPart.Reviews })
            {
                afterAReview = true;
            }
            else if (step is { Kind: RunStepKind.Check, BlockPart: RunStepBlockPart.Tests })
            {
                if (afterAReview)
                {
                    count++;
                }

                afterAReview = false;
            }
        }

        return count;
    }
}
