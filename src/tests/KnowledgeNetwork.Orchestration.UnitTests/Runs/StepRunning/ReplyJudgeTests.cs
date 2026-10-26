using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.Runs.StepRunning;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.UnitTests.Runs.StepRunning;

public sealed partial class ReplyJudgeTests
{
    public static TheoryData<StepRole> Roles
    {
        get
        {
            var roles = new TheoryData<StepRole>();

            foreach (var role in Enum.GetValues<StepRole>())
            {
                roles.Add(role);
            }

            return roles;
        }
    }

    [Theory]
    [MemberData(nameof(Roles))]
    public void Judge_EachRole_GivesAJudgementWithoutThrowing(StepRole role)
    {
        var watched = new WatchedAgent
        {
            Outcome = AgentOutcome.Succeeded,
            Message = "1. Done.\nAssumptions: none",
        };

        var judged = ReplyJudge.Judge(
            role,
            watched,
            touchedFiles: true,
            pressed: ReviewVerdict.Pass,
            checkVerdict: CheckVerdict.Pass);

        judged.ShouldNotBeNull();
    }
}
