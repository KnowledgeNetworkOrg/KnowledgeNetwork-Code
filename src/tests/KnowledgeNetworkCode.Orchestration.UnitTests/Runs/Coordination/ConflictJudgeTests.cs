using KnowledgeNetworkCode.Orchestration.Runs.Coordination;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Runs.Coordination;

public sealed class ConflictJudgeTests
{
    [Theory]
    [InlineData(true, JudgeMoment.BeforeLand, 5, true)]
    [InlineData(true, JudgeMoment.AfterAnswer, 5, true)]
    [InlineData(true, JudgeMoment.AfterAnswer, 4, false)]
    [InlineData(true, JudgeMoment.AfterRound, 4, false)]
    [InlineData(false, JudgeMoment.BeforeLand, 5, false)]
    public void Summarizes_AMomentAndAPosition_OffersTheParagraphOnlyWhereTheTablePosts(
        bool block,
        JudgeMoment moment,
        int followedPosition,
        bool offered)
    {
        var run = Run(block);

        ConflictJudge.Summarizes(run, moment, followedPosition).ShouldBe(offered);
    }

    private static Run Run(bool block)
    {
        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                StepBuilder.Check().InTheBlock(RunStepBlockPart.Tests),
                StepBuilder.Review().InTheBlock(RunStepBlockPart.Reviews),
                StepBuilder.Decide(RunStepOrigin.ReviewLoop),
                StepBuilder.Land())
            .Build();

        return block
            ? run
            : run with { Steps = [.. run.Steps.Select(step => step with { BlockPart = null })] };
    }
}
