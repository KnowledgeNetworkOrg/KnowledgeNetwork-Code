using KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Runs.BranchRecord;

/// <summary>
/// Which of a run's decisions count as an Allow, and which one the allowed version is read from.
/// </summary>
public sealed class LockedFilesGuardTests
{
    [Theory]
    [InlineData(RunStepOrigin.ReviewLoop)]
    [InlineData(RunStepOrigin.ConflictJudge)]
    [InlineData(RunStepOrigin.LockedFiles)]
    public void AllowedFilesOf_AllowOnADecisionOfAnyOrigin_Counts(RunStepOrigin origin)
    {
        var run = WithDecision(
            Steps(), 2, "decision-commit", origin, Concern("CLAUDE.md", DecideAnswer.Allow));

        LockedFilesGuard.AllowedFilesOf(run, 2).ShouldBe(["CLAUDE.md"]);
    }

    [Fact]
    public void AllowedFilesOf_Drop_DoesNotCount()
    {
        var run = WithDecision(
            Steps(), 2, "decision-commit", RunStepOrigin.LockedFiles,
            Concern("CLAUDE.md", DecideAnswer.Drop));

        LockedFilesGuard.AllowedFilesOf(run, 2).ShouldBeEmpty();
    }

    [Fact]
    public void AllowedFilesOf_ConcernWithNoFile_DoesNotCount()
    {
        var run = WithDecision(
            Steps(), 2, "decision-commit", RunStepOrigin.LockedFiles,
            Concern(null, DecideAnswer.Allow));

        LockedFilesGuard.AllowedFilesOf(run, 2).ShouldBeEmpty();
    }

    [Fact]
    public void AllowedFilesOf_AllowOnAConcernAboutSomethingElse_DoesNotCount()
    {
        var run = WithDecision(
            Steps(), 2, "decision-commit", RunStepOrigin.LockedFiles,
            Concern("CLAUDE.md", DecideAnswer.Allow) with { Kind = PauseConcernKind.OutsideCard });

        LockedFilesGuard.AllowedFilesOf(run, 2).ShouldBeEmpty();
    }

    [Fact]
    public void LastAllow_StepWithNoCommit_IsSkipped()
    {
        var run = WithDecision(
            Steps(), 2, commit: null, RunStepOrigin.LockedFiles,
            Concern("CLAUDE.md", DecideAnswer.Allow));

        LockedFilesGuard.LastAllow(run, "CLAUDE.md").ShouldBeNull();
    }

    [Fact]
    public void LastAllow_SeveralAllows_ReturnsTheLast()
    {
        var run = WithDecision(
            Steps(), 2, "first-commit", RunStepOrigin.LockedFiles,
            Concern("CLAUDE.md", DecideAnswer.Allow));
        run = WithDecision(
            run, 4, "second-commit", RunStepOrigin.LockedFiles,
            Concern("CLAUDE.md", DecideAnswer.Allow));

        LockedFilesGuard.LastAllow(run, "CLAUDE.md")!.Commit.ShouldBe("second-commit");
    }

    private static Run Steps() =>
        RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Approve(),
                StepBuilder.Approve(),
                StepBuilder.Approve(),
                StepBuilder.Land())
            .Build();

    private static Run WithDecision(
        Run run,
        int position,
        string? commit,
        RunStepOrigin origin,
        params PauseConcern[] concerns) =>
        run.WithStep(position, step => step with
        {
            Origin = origin,
            Commit = commit,
            Concerns = concerns,
        });

    private static PauseConcern Concern(string? file, DecideAnswer answer) => new()
    {
        Id = "5.1",
        Kind = PauseConcernKind.LockedFiles,
        Sentence = "A locked file differs from the version you last allowed.",
        File = file,
        Answer = answer,
    };
}
