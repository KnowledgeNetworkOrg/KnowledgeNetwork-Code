using KnowledgeNetwork.Orchestration.Runs;

namespace KnowledgeNetwork.Orchestration.Tests;

/// <summary>
/// What a run can say about itself from its own steps.
/// </summary>
public sealed class RunTests
{
    [Fact]
    public void CurrentPosition_Always_FirstStepNotSucceeded()
    {
        var fresh = NewRun();

        Assert.Equal(0, fresh.CurrentPosition);

        var fiveDone = fresh.Succeeded(0, "a").Succeeded(1, "b").Succeeded(2, "c").Succeeded(3, "d").Succeeded(4, "e");

        Assert.Equal(5, fiveDone.CurrentPosition);
        Assert.Null(fiveDone.Succeeded(5, "f").CurrentPosition);
    }

    private static Run NewRun() => new()
    {
        Id = "aaaaaaaa",
        Repository = "someone/some-repo",
        CardNumber = 31,
        CardTitle = "The agent steps",
        StartedAt = DateTimeOffset.UtcNow,
        Steps = Workflow.Default.NewSteps(),
    };
}
