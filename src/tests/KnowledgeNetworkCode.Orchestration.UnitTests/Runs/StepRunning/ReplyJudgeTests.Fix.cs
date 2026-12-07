using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Runs.StepRunning;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Runs.StepRunning;

/// <summary>
/// Whether a Fix did its job: a change is enough, and changing nothing is enough only when the Fix
/// said something.
/// </summary>
public sealed partial class ReplyJudgeTests
{
    [Theory]
    [InlineData(StepRole.FixReview, true, "", true, null)]
    [InlineData(StepRole.FixReview, true, "1. fixed", true, null)]
    [InlineData(StepRole.FixReview, false, "Nothing to fix.", true, null)]
    [InlineData(StepRole.FixReview, false, "", false, "the agent said nothing")]
    [InlineData(StepRole.FixCheck, true, "", true, null)]
    [InlineData(StepRole.FixCheck, true, "1. fixed", true, null)]
    [InlineData(StepRole.FixCheck, false, "Nothing to fix.", true, null)]
    [InlineData(StepRole.FixCheck, false, "", false, "the agent said nothing")]
    public void Judge_FixRole_JudgesTheChangeAndTheWords(
        StepRole role,
        bool touchedFiles,
        string reply,
        bool expectedSucceeded,
        string? expectedBecause)
    {
        var watched = new WatchedAgent
        {
            Outcome = AgentOutcome.Succeeded,
            Message = reply,
        };

        var judged = ReplyJudge.Judge(role, watched, touchedFiles, pressed: null);

        judged.Succeeded.ShouldBe(expectedSucceeded);
        judged.StageEverything.ShouldBeTrue();
        judged.Because.ShouldBe(expectedBecause);
    }
}
