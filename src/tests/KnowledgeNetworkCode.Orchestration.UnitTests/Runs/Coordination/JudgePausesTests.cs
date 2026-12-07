using KnowledgeNetworkCode.Orchestration.Runs.Coordination;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Runs.Storage;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Runs.Coordination;

/// <summary>
/// What a judge's pause writes: the questions gathered from every session, where the decision goes,
/// which part it holds back, the moment it began waiting, and what an answer asks again.
/// </summary>
public sealed class JudgePausesTests
{
    private const string RunId = "a3f21b9c";

    /// <summary>The moment the fake clock stands at, so a pause's start time is checked exactly.</summary>
    private static readonly DateTimeOffset Now = new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);

    [Fact]
    public void Gather_CurrentAndDoneSessionQuestions_AddsEachOnceInOrder()
    {
        var pauses = PausesOf(
            SixSteps(),
            Session(1, Asked("The first"), Asked("The second")),
            Session(2, Asked("An unfinished one")) with { Outcome = JudgeSessionOutcome.DidNotRun });

        var questions = pauses.Judge.Gather(RunId, SixSteps(), [Question(3, 0, "From the current ask"), Question(1, 0, "The first")]);

        questions.Select(question => (question.Session, question.Place)).ShouldBe([(3, 0), (1, 0), (1, 1)]);
        questions[0].Question.ShouldBe("From the current ask");
        questions[1].Question.ShouldBe("The first");
        questions[2].Question.ShouldBe("The second");
    }

    [Fact]
    public void Gather_QuestionAlreadyCarried_AsksItNoMore()
    {
        var run = SixSteps().WithStep(3, step => step with { Concerns = [JudgeConcern(step.Id, 1, 0)] });
        var pauses = PausesOf(run, Session(1, Asked()));

        pauses.Judge.Gather(RunId, run, [Question(1, 0)]).ShouldBeEmpty();
    }

    [Fact]
    public void Gather_NothingAsked_ReturnsNothing()
    {
        var pauses = PausesOf(SixSteps());

        pauses.Judge.Gather(RunId, SixSteps(), []).ShouldBeEmpty();
    }

    [Fact]
    public void AfterRound_NothingToAsk_ReturnsNullAndWritesNothing()
    {
        var run = RunWithFixAndReview();
        var pauses = PausesOf(run);

        var pause = pauses.Judge.AfterRound(RunId, run, 3, RoundAdded(run, 3, 2), []);

        pause.ShouldBeNull();
        pauses.Updated.ShouldBeFalse();
    }

    [Fact]
    public void AfterRound_RoundWithNoDecision_InsertsADecisionAfterTheRoundsStep()
    {
        var run = RunWithFixAndReview();
        var pauses = PausesOf(run);

        var pause = pauses.Judge.AfterRound(RunId, run, 3, RoundAdded(run, 3, 2), [Question()]);

        pause!.Position.ShouldBe(4);

        var decision = pauses.Changed!.Steps[4];

        decision.Name.ShouldBe(LoopRules.DecisionName);
        decision.Kind.ShouldBe(RunStepKind.Approve);
        decision.Performer.ShouldBe(RunPerformer.Person);
        decision.Origin.ShouldBe(RunStepOrigin.ConflictJudge);
        decision.Stage.ShouldBe(RunStage.Review);
        decision.Concerns!.ShouldHaveSingleItem().ShouldBe(ConcernOf(decision.Id, 1, Question()));
    }

    [Fact]
    public void AfterRound_InsertsADecision_CarriesTheMomentItBeganWaiting()
    {
        var run = RunWithFixAndReview();
        var pauses = PausesOf(run);

        var pause = pauses.Judge.AfterRound(RunId, run, 3, RoundAdded(run, 3, 2), [Question()]);

        pauses.Changed!.Steps[pause!.Position].StartedAt.ShouldBe(Now);
    }

    [Fact]
    public void AfterRound_RoundAddedItsOwnDecision_JoinsItInsteadOfInserting()
    {
        var run = RunWithFixAndDecision();
        var pauses = PausesOf(run);
        var before = run.Steps.Count;

        var pause = pauses.Judge.AfterRound(RunId, run, 3, RoundAdded(run, 3, 2), [Question()]);

        pause!.Position.ShouldBe(5);
        pauses.Changed!.Steps.Count.ShouldBe(before);

        var decision = pauses.Changed.Steps[5];

        decision.Concerns!.Count.ShouldBe(2);
        decision.Concerns[1].ShouldBe(ConcernOf(decision.Id, 2, Question()));
    }

    [Fact]
    public void AfterRound_HeldFilesOnly_InsertsALockedFilesDecision()
    {
        var run = RunWithFixAndReview();
        var pauses = PausesOf(run);

        var pause = pauses.Judge.AfterRound(
            RunId,
            run,
            3,
            RoundAdded(run, 3, 2),
            [],
            [new HeldFileFact("CLAUDE.md", true)]);

        var decision = pauses.Changed!.Steps[pause!.Position];

        decision.Origin.ShouldBe(RunStepOrigin.LockedFiles);
        var detail = decision.Detail!;

        detail.ShouldContain("CLAUDE.md");
        decision.BlockPart.ShouldBeNull();
        decision.Concerns!.ShouldHaveSingleItem().ShouldBe(new PauseConcern
        {
            Id = $"{decision.Id}.1",
            Kind = PauseConcernKind.LockedFiles,
            Sentence = "`CLAUDE.md` differs from the version you last allowed.",
            File = "CLAUDE.md",
            EarlierAllowNoLongerApplies = true,
        });
    }

    [Fact]
    public void AfterRound_QuestionsAndHeldFiles_AreOneConflictDecisionWithTwoConcerns()
    {
        var run = RunWithFixAndReview();
        var pauses = PausesOf(run);

        var pause = pauses.Judge.AfterRound(
            RunId,
            run,
            3,
            RoundAdded(run, 3, 2),
            [Question()],
            [new HeldFileFact("CLAUDE.md", false)]);

        var decision = pauses.Changed!.Steps[pause!.Position];

        decision.Origin.ShouldBe(RunStepOrigin.ConflictJudge);
        decision.Concerns!.Select(concern => concern.Kind).ShouldBe(
            [PauseConcernKind.JudgeQuestion, PauseConcernKind.LockedFiles]);
    }

    [Fact]
    public void AfterRound_RoundPutALockedFilesDecisionFirst_InsertsAfterIt()
    {
        var run = RunWithLockedFilesDecisionAndLand();
        var pauses = PausesOf(run);

        var pause = pauses.Judge.AfterRound(RunId, run, 3, RoundAdded(run, 3, 1), [Question()]);

        pause!.Position.ShouldBe(5);
        pauses.Changed!.Steps[4].Origin.ShouldBe(RunStepOrigin.LockedFiles);
        pauses.Changed.Steps[5].Origin.ShouldBe(RunStepOrigin.ConflictJudge);
    }

    [Theory]
    [InlineData(RunStepOrigin.ReviewLoop, RunStepBlockPart.Tests)]
    [InlineData(RunStepOrigin.Workflow, null)]
    public void AfterRound_StepAfterTheDecision_SetsItsBlockPartOnlyForAReviewLoopStep(
        RunStepOrigin origin, RunStepBlockPart? expected)
    {
        var run = origin == RunStepOrigin.ReviewLoop
            ? RunWithFixAndReview()
            : RunWithWorkflowReview();
        var pauses = PausesOf(run);

        var pause = pauses.Judge.AfterRound(RunId, run, 3, RoundAdded(run, 3, 1), [Question()]);

        pauses.Changed!.Steps[pause!.Position].BlockPart.ShouldBe(expected);
    }

    [Fact]
    public void BeforeLand_Questions_InsertsADecisionDirectlyBeforeLand()
    {
        var run = SixSteps();
        var pauses = PausesOf(run);

        var pause = pauses.Judge.BeforeLand(RunId, run, [Question()]);

        pause!.Position.ShouldBe(5);
        pauses.Changed!.Steps[5].Origin.ShouldBe(RunStepOrigin.ConflictJudge);
        pauses.Changed.Steps[5].Stage.ShouldBe(RunStage.Delivery);
        pauses.Changed.Steps[6].Kind.ShouldBe(RunStepKind.Land);
    }

    [Fact]
    public void BeforeLand_NothingToAsk_ReturnsNull()
    {
        var run = SixSteps();
        var pauses = PausesOf(run);

        pauses.Judge.BeforeLand(RunId, run, []).ShouldBeNull();
        pauses.Updated.ShouldBeFalse();
    }

    [Fact]
    public void BeforeLand_HeldFileOnly_IsALockedFilesDecision()
    {
        var run = SixSteps();
        var pauses = PausesOf(run);

        var pause = pauses.Judge.BeforeLand(
            RunId,
            run,
            [],
            [new HeldFileFact("CLAUDE.md", false)]);

        pauses.Changed!.Steps[pause!.Position].Origin.ShouldBe(RunStepOrigin.LockedFiles);
    }

    [Fact]
    public void BeforeStep_NoEarlierOutsideCardConcern_NamesTheNewDecision()
    {
        var run = SixSteps();
        var pauses = PausesOf(run);

        var pause = pauses.Judge.BeforeStep(RunId, run, 4, "A card from outside.", "version", "The text");

        pause!.Position.ShouldBe(4);

        var decision = pauses.Changed!.Steps[4];

        decision.Origin.ShouldBe(RunStepOrigin.OutsideCard);
        decision.Detail.ShouldBe("A card from outside.");
        decision.Concerns!.ShouldHaveSingleItem().ShouldBe(new PauseConcern
        {
            Id = $"{decision.Id}.1",
            Kind = PauseConcernKind.OutsideCard,
            Sentence = "A card from outside.",
            CardVersion = "version",
            CardText = "The text",
        });
    }

    [Fact]
    public void BeforeStep_AnEarlierOutsideCardConcern_KeepsItsId()
    {
        var earlier = new PauseConcern
        {
            Id = "3.1",
            Kind = PauseConcernKind.OutsideCard,
            Sentence = "Asked before.",
        };
        var run = SixSteps().WithStep(2, step => step with { Concerns = [earlier] });
        var pauses = PausesOf(run);

        pauses.Judge.BeforeStep(RunId, run, 4, "Asked again.", "version", "The text");

        pauses.Changed!.Steps[4].Concerns!.ShouldHaveSingleItem().Id.ShouldBe("3.1");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(6)]
    public void BeforeStep_PositionOutsideTheSteps_ReturnsNull(int position)
    {
        var run = SixSteps();
        var pauses = PausesOf(run);

        pauses.Judge.BeforeStep(RunId, run, position, "A card.", "version", "The text").ShouldBeNull();
        pauses.Updated.ShouldBeFalse();
    }

    [Fact]
    public void AfterAnswer_OpenQuestionOnTheDecision_AddsADecisionDirectlyAfterIt()
    {
        var run = DecisionAt(4, JudgeConcern(5, 1, 0));
        var pauses = PausesOf(run);

        var pause = pauses.Judge.AfterAnswer(RunId, 4, [new OpenQuestion("5.1", "Say why.")], false);

        pause!.Position.ShouldBe(5);

        var added = pauses.Changed!.Steps[5];

        added.Origin.ShouldBe(RunStepOrigin.ConflictJudge);
        added.Detail.ShouldBe("The conflict judge read your answer and found it left some questions open.");
        added.Concerns!.ShouldHaveSingleItem().ShouldBe(JudgeConcern(5, 1, 0) with
        {
            Answer = null,
            Missing = "Say why.",
        });
    }

    [Fact]
    public void AfterAnswer_AddsADecision_CarriesTheMomentItBeganWaiting()
    {
        var run = DecisionAt(4, JudgeConcern(5, 1, 0));
        var pauses = PausesOf(run);

        var pause = pauses.Judge.AfterAnswer(RunId, 4, [new OpenQuestion("5.1", "Say why.")], false);

        pauses.Changed!.Steps[pause!.Position].StartedAt.ShouldBe(Now);
    }

    [Fact]
    public void AfterAnswer_TheAnswerAddedAHeldPause_AddsTheQuestionsToIt()
    {
        var held = new PauseConcern
        {
            Id = "6.1",
            Kind = PauseConcernKind.LockedFiles,
            Sentence = "`CLAUDE.md` differs from the version you last allowed.",
            File = "CLAUDE.md",
        };
        var run = DecisionAt(4, JudgeConcern(5, 1, 0))
            .WithStep(5, step => step with
            {
                Origin = RunStepOrigin.LockedFiles,
                Concerns = [held],
            });
        var pauses = PausesOf(run);

        var pause = pauses.Judge.AfterAnswer(RunId, 4, [new OpenQuestion("5.1", "Say why.")], true);

        pause!.Position.ShouldBe(5);

        var answer = pauses.Changed!.Steps[5];

        var detail = answer.Detail!;

        detail.ShouldContain("CLAUDE.md");
        detail.ShouldContain("left some questions open");
        answer.Concerns!.Select(concern => concern.Kind).ShouldBe(
            [PauseConcernKind.JudgeQuestion, PauseConcernKind.LockedFiles]);
        answer.StartedAt.ShouldBe(Now);
    }

    [Fact]
    public void AfterAnswer_NoOpenQuestionNamesTheDecision_ReturnsNullAndWritesNothing()
    {
        var run = DecisionAt(4, JudgeConcern(5, 1, 0));
        var pauses = PausesOf(run);

        pauses.Judge.AfterAnswer(RunId, 4, [new OpenQuestion("6.1", "Say why.")], false).ShouldBeNull();
        pauses.Changed.ShouldBeSameAs(run);
    }

    [Fact]
    public void AfterAnswer_DecisionWithOnlyALoopsReason_AddsNothing()
    {
        var run = DecisionAt(4);
        var pauses = PausesOf(run);

        pauses.Judge.AfterAnswer(RunId, 4, [new OpenQuestion("5.1", "Say why.")], false).ShouldBeNull();
        pauses.Changed.ShouldBeSameAs(run);
    }

    [Fact]
    public void Carried_QuestionsOnAnyStep_AreCollected()
    {
        var run = SixSteps()
            .WithStep(2, step => step with { Concerns = [JudgeConcern(step.Id, 1, 0)] })
            .WithStep(4, step => step with
            {
                Concerns =
                [
                    JudgeConcern(step.Id, 2, 3),
                    new PauseConcern { Id = $"{step.Id}.2", Kind = PauseConcernKind.LoopReason, Sentence = "Why." },
                ],
            });

        var carried = JudgePauses.Carried(run);

        carried.Count.ShouldBe(2);
        carried.ShouldContain((1, 0));
        carried.ShouldContain((2, 3));
    }

    [Fact]
    public void RoundDecision_RoundAddedADecision_SkipsALockedFilesOne()
    {
        var run = RunWithLockedFilesAndRoundDecision();

        var found = JudgePauses.RoundDecision(run, RoundAdded(run, 3, 2));

        found!.Value.Position.ShouldBe(5);
        found.Value.Step.Origin.ShouldBe(RunStepOrigin.ReviewLoop);
    }

    [Fact]
    public void RoundDecision_RoundAddedNoDecision_ReturnsNull()
    {
        var run = RunWithFixAndReview();

        JudgePauses.RoundDecision(run, RoundAdded(run, 3, 2)).ShouldBeNull();
    }

    [Fact]
    public void RoundDecision_NoChange_ReturnsNull()
    {
        JudgePauses.RoundDecision(SixSteps(), RoundDecisionWithoutAChange()).ShouldBeNull();
    }

    [Fact]
    public void InsertAfter_RoundPutALockedFilesDecisionFirst_ReturnsItsPosition()
    {
        var run = RunWithLockedFilesDecisionAndLand();

        JudgePauses.InsertAfter(run, 3, RoundAdded(run, 3, 1)).ShouldBe(4);
    }

    [Fact]
    public void InsertAfter_RoundAddedNoLockedFilesDecision_ReturnsTheFollowedPosition()
    {
        var run = RunWithFixAndReview();

        JudgePauses.InsertAfter(run, 3, RoundAdded(run, 3, 2)).ShouldBe(3);
    }

    [Theory]
    [InlineData(true, RunStepBlockPart.Tests)]
    [InlineData(false, null)]
    public void PartHeldBack_StepAfterTheDecision_ReturnsItsPartOnlyForAReviewLoopStep(
        bool reviewLoop, RunStepBlockPart? expected)
    {
        var run = reviewLoop ? RunWithFixAndReview() : RunWithWorkflowReview();

        JudgePauses.PartHeldBack(run, 3).ShouldBe(expected);
    }

    [Fact]
    public void PartHeldBack_NoStepAfterTheDecision_ReturnsNull()
    {
        var run = RunWithFixAndReview();

        JudgePauses.PartHeldBack(run, run.Steps.Count - 1).ShouldBeNull();
    }

    [Fact]
    public void Joined_StoredConcernsAndNewOnes_KeepsTheStoredAndAddsOnlyNewOnes()
    {
        var stored = new PauseConcern
        {
            Id = "6.1",
            Kind = PauseConcernKind.ReviewerQuestion,
            Sentence = "A reviewer asked.",
        };
        var carried = JudgeConcern(6, 1, 0) with { Id = "6.2" };
        var file = new PauseConcern
        {
            Id = "6.3",
            Kind = PauseConcernKind.LockedFiles,
            Sentence = "`CLAUDE.md` differs from the version you last allowed.",
            File = "CLAUDE.md",
        };
        var step = Step(6) with { Concerns = [stored, carried, file] };

        var concerns = JudgePauses.Joined(
            step,
            [Question(1, 0), Question(2, 0)],
            [new HeldFileFact("CLAUDE.md", false), new HeldFileFact("README.md", false)]);

        concerns.Select(concern => concern.Id).ShouldBe(["6.1", "6.2", "6.3", "6.4", "6.5"]);
        concerns.Select(concern => concern.Kind).ShouldBe(
            [
                PauseConcernKind.ReviewerQuestion,
                PauseConcernKind.JudgeQuestion,
                PauseConcernKind.LockedFiles,
                PauseConcernKind.JudgeQuestion,
                PauseConcernKind.LockedFiles,
            ]);
        concerns[3].Sentence.ShouldBe(Question(2, 0).Question);
        concerns[4].File.ShouldBe("README.md");
    }

    private static Captured PausesOf(Run run, params JudgeSession[] sessions)
    {
        var store = Substitute.For<IRunStore>();
        var judgeSessions = Substitute.For<IJudgeSessions>();
        var captured = new Captured();

        judgeSessions.Of(Arg.Any<string>()).Returns(sessions);

        store.Update(Arg.Any<string>(), Arg.Any<Func<Run, Run>>()).Returns(call =>
        {
            captured.Updated = true;
            captured.Changed = call.Arg<Func<Run, Run>>()(run);

            return captured.Changed;
        });

        captured.Judge = new JudgePauses(store, judgeSessions, new FakeTimeProvider(Now));

        return captured;
    }

    private sealed class Captured
    {
        public JudgePauses Judge { get; set; } = null!;

        public bool Updated { get; set; }

        public Run? Changed { get; set; }
    }

    private static Run SixSteps() => RunOf(
        StepBuilder.Prepare(),
        StepBuilder.Plan(),
        StepBuilder.Edit(),
        StepBuilder.Check(),
        StepBuilder.Review(),
        StepBuilder.Land());

    private static Run RunWithFixAndReview() => RunOf(
        StepBuilder.Prepare(),
        StepBuilder.Plan(),
        StepBuilder.Edit(),
        StepBuilder.Check(),
        Fix(),
        LoopReview(),
        StepBuilder.Land());

    private static Run RunWithFixAndDecision() => RunOf(
        StepBuilder.Prepare(),
        StepBuilder.Plan(),
        StepBuilder.Edit(),
        StepBuilder.Check(),
        Fix(),
        StepBuilder.Decide(RunStepOrigin.ReviewLoop, 1).InStage(RunStage.Review),
        StepBuilder.Land());

    private static Run RunWithWorkflowReview() => RunOf(
        StepBuilder.Prepare(),
        StepBuilder.Plan(),
        StepBuilder.Edit(),
        StepBuilder.Check(),
        StepBuilder.Review().InTheBlock(RunStepBlockPart.Reviews),
        StepBuilder.Land());

    private static Run RunWithLockedFilesDecisionAndLand() => RunOf(
        StepBuilder.Prepare(),
        StepBuilder.Plan(),
        StepBuilder.Edit(),
        StepBuilder.Check(),
        StepBuilder.Decide(RunStepOrigin.LockedFiles).InStage(RunStage.Review),
        StepBuilder.Land());

    private static Run RunWithLockedFilesAndRoundDecision() => RunOf(
        StepBuilder.Prepare(),
        StepBuilder.Plan(),
        StepBuilder.Edit(),
        StepBuilder.Check(),
        StepBuilder.Decide(RunStepOrigin.LockedFiles).InStage(RunStage.Review),
        StepBuilder.Decide(RunStepOrigin.ReviewLoop, 1).InStage(RunStage.Review),
        StepBuilder.Land());

    private static Run DecisionAt(int position, params PauseConcern[] concerns)
    {
        var run = SixSteps();

        return run.WithStep(position, step => step with
        {
            Name = LoopRules.DecisionName,
            Kind = RunStepKind.Approve,
            Performer = RunPerformer.Person,
            Origin = RunStepOrigin.ConflictJudge,
            Concerns = concerns.Length == 0 ? null : concerns,
        });
    }

    private static StepBuilder Fix() =>
        StepBuilder.Of(RunStepKind.Edit)
            .Named("Fix")
            .InsertedBy(RunStepOrigin.ReviewLoop, 1)
            .InTheBlock(RunStepBlockPart.Tests);

    private static StepBuilder LoopReview() =>
        StepBuilder.Of(RunStepKind.Review)
            .Named("Review")
            .InsertedBy(RunStepOrigin.ReviewLoop, 1)
            .InTheBlock(RunStepBlockPart.Reviews);

    private static Run RunOf(params StepBuilder[] steps) =>
        RunBuilder.WithSteps(steps).Identified(RunId).Build();

    private static RunStep Step(int id) => new()
    {
        Id = id,
        Name = LoopRules.DecisionName,
        Kind = RunStepKind.Approve,
        Performer = RunPerformer.Person,
        Origin = RunStepOrigin.ConflictJudge,
    };

    private static LoopDecision RoundAdded(Run run, int insertAfter, int count) => new()
    {
        Loop = RunStepOrigin.ReviewLoop,
        Kind = LoopDecisionKind.FixAndCheckAgain,
        Outcome = LoopOutcome.Again,
        Change = new LoopChange
        {
            InsertAfterPosition = insertAfter,
            StepCountWhenDecided = run.Steps.Count,
            KindAtInsertPosition = run.Steps[insertAfter].Kind,
            Stage = run.Steps[insertAfter + 1].Stage,
            Added = [.. run.Steps.Skip(insertAfter + 1).Take(count)],
        },
    };

    private static LoopDecision RoundDecisionWithoutAChange() => new()
    {
        Loop = RunStepOrigin.ReviewLoop,
        Kind = LoopDecisionKind.Nothing,
        Outcome = LoopOutcome.Passes,
    };

    private static JudgeQuestion Question(int session = 1, int place = 0, string text = "Should the run go on?") => new()
    {
        Session = session,
        Place = place,
        Question = text,
        Reason = "The criterion",
        Seen = "What the judge saw",
        Evidence = "The evidence",
    };

    private static PauseConcern JudgeConcern(int decision, int session, int place) => new()
    {
        Id = $"{decision}.{session}",
        Kind = PauseConcernKind.JudgeQuestion,
        Sentence = Question(session, place).Question,
        Session = session,
        Place = place,
    };

    private static PauseConcern ConcernOf(int decision, int number, JudgeQuestion question) => new()
    {
        Id = $"{decision}.{number}",
        Kind = PauseConcernKind.JudgeQuestion,
        Sentence = question.Question,
        Seen = question.Seen,
        Reason = question.Reason,
        Session = question.Session,
        Place = question.Place,
    };

    private static JudgeSession Session(int number, params JudgeSituation[] situations) => new()
    {
        RunId = RunId,
        Number = number,
        Moment = JudgeMoment.AfterRound,
        StepId = 4,
        StepAttempt = 1,
        StartedAt = DateTimeOffset.UnixEpoch,
        Agent = "claude",
        Outcome = JudgeSessionOutcome.Done,
        Situations = situations,
    };

    private static JudgeSituation Asked(string question = "Should the run go on?") => new()
    {
        Criterion = "The criterion",
        Seen = "What the judge saw",
        Evidence = "The evidence",
        WrittenBy = "judge",
        Asked = true,
        Question = question,
    };
}
