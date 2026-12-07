using KnowledgeNetworkCode.Orchestration.Runs.PullRequestText;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.TestSupport.Builders;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Runs.PullRequestText;

/// <summary>The six words a run block may carry for the run's state.</summary>
public sealed class RunBlockStateTests
{
    public static TheoryData<string, string> Rows => new()
    {
        { "a step running", "under-way" },
        { "idle at an agent's step", "under-way" },
        { "queued", "under-way" },
        { "idle at a decision", "waiting-on-a-person" },
        { "a decision not yet marked reached", "waiting-on-a-person" },
        { "paused", "waiting-on-a-person" },
        { "interrupted by the allowance", "interrupted" },
        { "interrupted by the tool", "interrupted" },
        { "failed", "failed" },
        { "cancelled", "cancelled" },
        { "finished", "finished" },
    };

    [Theory]
    [MemberData(nameof(Rows))]
    public void Of_EachKindOfRun_IsItsRowOfTheTable(string kind, string expected)
    {
        RunBlockState.Of(RunOf(kind)).ShouldBe(expected);
    }

    private static Run RunOf(string kind)
    {
        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Approve(),
                StepBuilder.Land())
            .Build();

        return kind switch
        {
            "a step running" => run.Starting(1),
            "idle at an agent's step" => run.Succeeded(0, "Prepared."),
            "queued" => run,
            "idle at a decision" => run
                .Succeeded(0, "Prepared.")
                .Succeeded(1, "Planned.")
                .WithStep(2, step => step with { StartedAt = DateTimeOffset.UtcNow }),
            "a decision not yet marked reached" => run
                .Succeeded(0, "Prepared.")
                .Succeeded(1, "Planned."),
            "paused" => run
                .Succeeded(0, "Prepared.")
                .Succeeded(1, "Planned.")
                .Paused(2),
            "interrupted by the allowance" => run.Succeeded(0, "Prepared.").Interrupted(1, "Out of allowance."),
            "interrupted by the tool" => run.Succeeded(0, "Prepared.").Interrupted(1, "The tool stopped."),
            "failed" => run.Succeeded(0, "Prepared.").Failed(1, "The plan failed."),
            "cancelled" => run
                .Succeeded(0, "Prepared.")
                .WithStep(1, step => step with { State = RunStepState.Cancelled }),
            "finished" => run
                .Succeeded(0, "Prepared.")
                .Succeeded(1, "Planned.")
                .Succeeded(2, "Approved.")
                .Succeeded(3, "Landed."),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "No such row."),
        };
    }
}
