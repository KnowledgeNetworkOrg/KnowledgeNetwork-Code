using KnowledgeNetwork.Orchestration.Runs.Coordination;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.UnitTests.Runs.Coordination;

/// <summary>The clause a step's sentence carries when the machine slept during it.</summary>
public sealed class StepStoppingTests
{
    [Theory]
    [InlineData(30, "")]
    [InlineData(59, "")]
    [InlineData(60, " The machine slept for 1m during this step.")]
    [InlineData(2730, " The machine slept for 45m during this step.")]
    [InlineData(3599, " The machine slept for 59m during this step.")]
    [InlineData(3600, " The machine slept for 1h 0m during this step.")]
    [InlineData(23760, " The machine slept for 6h 36m during this step.")]
    public void SleepClause_ASleepOfEachLength_SaysWholeMinutesOnlyFromAMinuteUp(
        int seconds, string expected) =>
        StepStopping.SleepClause(TimeSpan.FromSeconds(seconds)).ShouldBe(expected);
}
