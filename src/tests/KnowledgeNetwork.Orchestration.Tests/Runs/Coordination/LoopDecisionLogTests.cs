using KnowledgeNetwork.Orchestration.Runs.Coordination;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.Tests.Support.Fakes;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.Tests.Runs.Coordination;

public sealed class LoopDecisionLogTests
{
    private const string RunId = "run-1";

    [Fact]
    public void LogAfterStep_EachKindOfAStep_WritesItsOwnSentence()
    {
        var table = new (LoopDecisionKind Kind, string Line)[]
        {
            (LoopDecisionKind.AsksThePerson, "Run run-1 decides at a Decide step after 7."),
            (LoopDecisionKind.FixAndCheckAgain, "Run run-1 fixes what Check found and checks again."),
            (LoopDecisionKind.CheckAgain, "Run run-1 checks again after Check."),
            (LoopDecisionKind.SecondReviewerSignsOff, "Run run-1 asks the second reviewer to sign off after Check."),
            (LoopDecisionKind.ReviewAgain, "Run run-1 reviews again after Check, to read the fixes the tests asked for."),
            (LoopDecisionKind.BothReviewersAgain, "Run run-1 reviews again with both reviewers after Check, to read the fixes the tests asked for."),
            (LoopDecisionKind.FixAndBothReviewers, "Run run-1 adds a Fix and a review by both reviewers after Check."),
            (LoopDecisionKind.FixAndReviewAgain, "Run run-1 adds a Fix and another review after Check."),
        };

        foreach (var (kind, line) in table)
        {
            AfterStep(kind).ShouldBe([line]);
        }

        table.Select(row => row.Line).Distinct().Count().ShouldBe(table.Length);
    }

    [Fact]
    public void LogAfterAnswer_EachKindOfAnAnswer_WritesItsOwnSentence()
    {
        var table = new (LoopDecisionKind Kind, string Line)[]
        {
            (LoopDecisionKind.EndedWithoutAPassingCheck, "Run run-1 continued without resolution, without a passing check."),
            (LoopDecisionKind.CheckAgainAfterBlocked, "Run run-1 checks again after a blocked check, with no fix."),
            (LoopDecisionKind.FixAndCheckFromTheDecision, "Run run-1 carries on from the check decision with a Fix and a Check."),
            (LoopDecisionKind.EndedWithOpenFindings, "Run run-1 continued without resolution, with its review's open findings."),
            (LoopDecisionKind.FixAndReviewFromTheDecision, "Run run-1 carries on from the decision with a Fix and a Review."),
            (LoopDecisionKind.FixAndBothReviewersFromTheDecision, "Run run-1 carries on from the decision with a Fix and a review by both reviewers."),
            (LoopDecisionKind.LandedWithoutTheBase, "Run run-1 continued without resolution, landing without the base merged in."),
            (LoopDecisionKind.ResolveAgain, "Run run-1 resolves its conflict again from the decision."),
            (LoopDecisionKind.LockedFilesAnswered, "Run run-1 carries on with its change to locked files allowed."),
            (LoopDecisionKind.JudgeContinuedWithoutResolution, "Run run-1 continued without resolution from the conflict judge's decision."),
            (LoopDecisionKind.JudgeFeedback, "Run run-1 carries on from the conflict judge's decision with feedback."),
        };

        foreach (var (kind, line) in table)
        {
            AfterAnswer(kind).ShouldBe([line]);
        }

        table.Select(row => row.Line).Distinct().Count().ShouldBe(table.Length);
    }

    [Fact]
    public void LogAfterAnswer_LockedFilesDropped_WritesDropped()
    {
        var logger = new RecordingLogger<LoopDecisionLog>();

        new LoopDecisionLog(logger).LogAfterAnswer(
            RunId, DecideAnswer.Drop, Decision(LoopDecisionKind.LockedFilesAnswered));

        logger.Entries.Select(entry => entry.Message).ShouldBe(
            ["Run run-1 carries on with its change to locked files dropped."]);
    }

    [Fact]
    public void LogAfterStep_Nothing_WritesNothing()
    {
        AfterStep(LoopDecisionKind.Nothing).ShouldBeEmpty();
    }

    [Fact]
    public void LogAfterAnswer_Nothing_WritesNothing()
    {
        AfterAnswer(LoopDecisionKind.Nothing).ShouldBeEmpty();
    }

    [Fact]
    public void LogAfterStep_EveryKindButNothing_IsLoggedByExactlyOneOfTheTwoLogs()
    {
        var unlogged = new List<string>();

        foreach (var kind in Enum.GetValues<LoopDecisionKind>())
        {
            if (kind == LoopDecisionKind.Nothing)
            {
                continue;
            }

            var loggedByOne = AfterStep(kind).Count > 0 ^ AfterAnswer(kind).Count > 0;

            if (!loggedByOne)
            {
                unlogged.Add(kind.ToString());
            }
        }

        unlogged.ShouldBeEmpty();
    }

    private static IReadOnlyList<string> AfterStep(LoopDecisionKind kind)
    {
        var logger = new RecordingLogger<LoopDecisionLog>();

        new LoopDecisionLog(logger).LogAfterStep(
            RunId,
            new RunStep { Name = "Check", Kind = RunStepKind.Check, Performer = RunPerformer.Agent },
            Decision(kind, withChange: kind == LoopDecisionKind.AsksThePerson));

        return [.. logger.Entries.Select(entry => entry.Message)];
    }

    private static IReadOnlyList<string> AfterAnswer(LoopDecisionKind kind)
    {
        var logger = new RecordingLogger<LoopDecisionLog>();

        new LoopDecisionLog(logger).LogAfterAnswer(RunId, DecideAnswer.Allow, Decision(kind));

        return [.. logger.Entries.Select(entry => entry.Message)];
    }

    private static LoopDecision Decision(LoopDecisionKind kind, bool withChange = false) => new()
    {
        Kind = kind,
        Outcome = LoopOutcome.Passes,
        Change = withChange
            ? new LoopChange
            {
                InsertAfterPosition = 7,
                StepCountWhenDecided = 8,
                KindAtInsertPosition = RunStepKind.Check,
                Stage = RunStage.Review,
            }
            : null,
    };
}
