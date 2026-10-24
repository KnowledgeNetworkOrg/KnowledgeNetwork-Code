using KnowledgeNetwork.Orchestration.Runs.Coordination;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.Runs.Storage;
using KnowledgeNetwork.Orchestration.Settings;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.IntegrationTests.Runs.Coordination;

public sealed class RunCoordinatorAnswerAsyncReadingTests : RunCoordinatorTestsBase
{
    /// <summary>
    /// A reading that finds the first question of the pause it reads open, for its first
    /// <paramref name="times"/> readings, and nothing open after that.
    /// </summary>
    private static Func<string, int, AnswerReading> LeavingOpen(WatchedRunStore store, int times)
    {
        var read = 0;

        return (id, at) =>
        {
            var number = Interlocked.Increment(ref read);

            if (number > times)
            {
                return new AnswerReading(true, []);
            }

            var question = LoopRules.QuestionsOf(store.Find(id)!.Steps[at]).First();

            return new AnswerReading(true, [new OpenQuestion(question.Id, $"Say more, time {number}.")]);
        };
    }

    /// <summary>
    /// A judge that has CLAUDE.md held only once the flagged Review's session has run, so the file
    /// and the Review's question are asked in the one pause the round stops at.
    /// </summary>
    private static RecordingJudge HoldingAtTheFlaggedReview(
        UnallowedFiles locked, Func<string, int, AnswerReading>? reading = null) =>
        new(
            (_, moment, followed) =>
            {
                if (moment == JudgeMoment.AfterRound && followed == 4)
                {
                    locked.Files.Add("CLAUDE.md");
                }

                return Task.CompletedTask;
            },
            reading: reading);

    /// <summary>Begins the judge's session for the answer at <paramref name="at"/>, as a reading does, and leaves it open.</summary>
    private static int BeginReading(WatchedRunStore store, string id, int at)
    {
        var decision = store.Find(id)!.Steps[at];

        return store.Begin(new JudgeSessionStart
        {
            RunId = id,
            Moment = JudgeMoment.AfterAnswer,
            StepId = decision.Id,
            StepAttempt = decision.Attempt,
            StartedAt = DateTimeOffset.UtcNow,
            Agent = "claude",
        });
    }

    /// <summary>A reading whose session ends as <paramref name="outcome"/> and read nothing.</summary>
    private static Func<string, int, AnswerReading> EndedAs(WatchedRunStore store, JudgeSessionOutcome outcome) =>
        (id, at) =>
        {
            var number = BeginReading(store, id, at);

            store.Complete(id, number, new JudgeSessionEnd { FinishedAt = DateTimeOffset.UtcNow, Outcome = outcome });

            return AnswerReading.NotRead;
        };

    /// <summary>Whether the run waits at the <paramref name="times"/>-th pause it asked again, and has asked no more.</summary>
    private static bool AskedAgainReached(Run run, int times)
    {
        var pauses = run.Steps.Where(step => step.Origin == RunStepOrigin.ConflictJudge).ToList();

        return pauses.Count == times && pauses[^1] is { State: RunStepState.Waiting, StartedAt: not null };
    }

    [Fact]
    public async Task AnswerAsync_ContinueWithFeedbackToAReviewersQuestion_ReadsTheAnswerBeforeTheNextStepStarts()
    {
        await WithFreshStore(async store =>
        {
            var nextStarted = true;

            var judge = new RecordingJudge(reading: (id, at) =>
            {
                var current = store.Find(id)!;

                nextStarted = at + 1 < current.Steps.Count && current.Steps[at + 1].StartedAt is not null;

                return new AnswerReading(true, []);
            });

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(FlaggingOnce())
                .WithJudge(judge)
                .WithJudgeOptions(Judging())
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);
            var decideAt = waiting.CurrentPosition!.Value;

            (await coordinator.AnswerAsync(started.Id, "Stay inside the card.", DecideAnswer.ContinueWithFeedback))!
                .Succeeded.ShouldBeTrue();

            await WaitForEnd(store, started.Id);
            await WaitUntilNoPassUnderWay(coordinator);

            judge.Readings.ShouldBe([decideAt]);
            nextStarted.ShouldBeFalse();

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_ContinueWithFeedbackToAJudgesQuestion_ReadsTheAnswerBeforeTheNextStepStarts()
    {
        await WithFreshStore(async store =>
        {
            var nextStarted = true;

            var judge = new RecordingJudge(
                asked: [Question()],
                askAt: JudgeMoment.AfterRound,
                askOnce: true,
                askWhenFollowed: 4,
                reading: (id, at) =>
                {
                    var current = store.Find(id)!;

                    nextStarted = at + 1 < current.Steps.Count && current.Steps[at + 1].StartedAt is not null;

                    return new AnswerReading(true, []);
                });

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(Reviewing(ReviewVerdict.Revise, ReviewVerdict.Pass))
                .WithJudge(judge)
                .WithJudgeSessions(store)
                .WithJudgeOptions(Judging())
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);
            var decideAt = waiting.Steps.ToList().FindIndex(step => step.Origin == RunStepOrigin.ConflictJudge);

            LoopRules.QuestionsOf(waiting.Steps[decideAt]).ShouldHaveSingleItem().Kind
                .ShouldBe(PauseConcernKind.JudgeQuestion);

            (await coordinator.AnswerAsync(started.Id, "Carry on.", DecideAnswer.ContinueWithFeedback))!
                .Succeeded.ShouldBeTrue();

            await WaitForEnd(store, started.Id);
            await WaitUntilNoPassUnderWay(coordinator);

            judge.Readings.ShouldBe([decideAt]);
            nextStarted.ShouldBeFalse();

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_ContinueWithFeedbackToARoundOfTwoReviewersQuestions_ReadsTheAnswerBeforeTheNextStepStarts()
    {
        var steps = ReviewedByTwo((role, count, fine) => (role, count) switch
        {
            (ReviewerRole.Second, 0) => fine with { Verdict = ReviewVerdict.Revise },
            (ReviewerRole.Journey, 1) => fine with { Flag = TooBroad },
            (ReviewerRole.Second, 1) => fine with { Flag = Unrecorded },
            _ => fine,
        });

        await WithFreshStore(async store =>
        {
            var nextStarted = true;

            var judge = new RecordingJudge(reading: (id, at) =>
            {
                var current = store.Find(id)!;

                nextStarted = at + 1 < current.Steps.Count && current.Steps[at + 1].StartedAt is not null;

                return new AnswerReading(true, []);
            });

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithJudge(judge)
                .WithJudgeOptions(Judging())
                .Build();

            var started = await coordinator.StartAsync(Request(ReviewLevels.BalancedName));
            var waiting = await WaitForDecide(store, started.Id);
            var decideAt = waiting.Steps.ToList().FindIndex(step => step.Name == "Decide");

            LoopRules.QuestionsOf(waiting.Steps[decideAt]).Select(question => question.Kind).ShouldBe(
                [PauseConcernKind.ReviewerQuestion, PauseConcernKind.ReviewerQuestion]);

            (await coordinator.AnswerAsync(started.Id, "Both answered.", DecideAnswer.ContinueWithFeedback))!
                .Succeeded.ShouldBeTrue();

            await WaitForEnd(store, started.Id);
            await WaitUntilNoPassUnderWay(coordinator);

            judge.Readings.ShouldBe([decideAt]);
            nextStarted.ShouldBeFalse();

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_AReadingThatPressesOneOfTwoQuestions_AsksOnlyThatOneAgain()
    {
        await WithFreshStore(async store =>
        {
            var judge = new RecordingJudge(
                asked: [Question()],
                askAt: JudgeMoment.AfterRound,
                askOnce: true,
                askWhenFollowed: 4,
                reading: (id, at) =>
                {
                    var open = LoopRules.QuestionsOf(store.Find(id)!.Steps[at])
                        .Single(question => question.Kind == PauseConcernKind.JudgeQuestion);

                    return new AnswerReading(true, [new OpenQuestion(open.Id, "Say whether the run should go on.")]);
                });

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(FlaggingOnce())
                .WithJudge(judge)
                .WithJudgeSessions(store)
                .WithJudgeOptions(Judging())
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);
            var decideAt = waiting.CurrentPosition!.Value;
            var questions = LoopRules.QuestionsOf(waiting.Steps[decideAt]);

            questions.Count.ShouldBe(2);

            var reviewer = questions.Single(question => question.Kind == PauseConcernKind.ReviewerQuestion);
            var judged = questions.Single(question => question.Kind == PauseConcernKind.JudgeQuestion);

            (await coordinator.AnswerAsync(started.Id, "Stay inside the card.", DecideAnswer.ContinueWithFeedback))!
                .Succeeded.ShouldBeTrue();

            var again = await WaitUntil(store, started.Id, run => AskedAgainReached(run, 1));
            var asked = again.Steps[decideAt + 1].Concerns.ShouldNotBeNull().ShouldHaveSingleItem();

            asked.Id.ShouldBe(judged.Id);
            asked.Id.ShouldNotBe(reviewer.Id);
            asked.Kind.ShouldBe(PauseConcernKind.JudgeQuestion);
            (asked.Sentence, asked.Seen, asked.Reason, asked.Session, asked.Place).ShouldBe(
                (judged.Sentence, judged.Seen, judged.Reason, judged.Session, judged.Place));
            asked.Missing.ShouldBe("Say whether the run should go on.");

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_AReadingThatPressesOneOfTwoReviewersQuestions_AsksOnlyThatOneAgain()
    {
        var steps = ReviewedByTwo((role, count, fine) => (role, count) switch
        {
            (ReviewerRole.Second, 0) => fine with { Verdict = ReviewVerdict.Revise },
            (ReviewerRole.Journey, 1) => fine with { Flag = TooBroad },
            (ReviewerRole.Second, 1) => fine with { Flag = Unrecorded },
            _ => fine,
        });

        await WithFreshStore(async store =>
        {
            var judge = new RecordingJudge(reading: (id, at) =>
            {
                var second = LoopRules.QuestionsOf(store.Find(id)!.Steps[at]).Last();

                return new AnswerReading(true, [new OpenQuestion(second.Id, "Say which record.")]);
            });

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithJudge(judge)
                .WithJudgeOptions(Judging())
                .Build();

            var started = await coordinator.StartAsync(Request(ReviewLevels.BalancedName));
            var waiting = await WaitForDecide(store, started.Id);
            var decideAt = waiting.Steps.ToList().FindIndex(step => step.Name == "Decide");
            var questions = LoopRules.QuestionsOf(waiting.Steps[decideAt]);

            questions.Count.ShouldBe(2);

            (await coordinator.AnswerAsync(started.Id, "Only the first.", DecideAnswer.ContinueWithFeedback))!
                .Succeeded.ShouldBeTrue();

            var again = await WaitUntil(store, started.Id, run => AskedAgainReached(run, 1));
            var asked = again.Steps[decideAt + 1].Concerns.ShouldNotBeNull().ShouldHaveSingleItem();

            asked.Id.ShouldBe(questions[1].Id);
            asked.Sentence.ShouldBe(questions[1].Sentence);
            asked.Missing.ShouldBe("Say which record.");
            again.Steps.SelectMany(step => step.Concerns ?? [])
                .Count(concern => concern.Id == questions[0].Id)
                .ShouldBe(1);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_AReadingThatLeavesAQuestionOpen_AsksItAgainInOnePauseDirectlyAfter()
    {
        await WithFreshStore(async store =>
        {
            var judge = new RecordingJudge(reading: LeavingOpen(store, 1));

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(FlaggingOnce())
                .WithJudge(judge)
                .WithJudgeOptions(Judging())
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);
            var decideAt = waiting.CurrentPosition!.Value;
            var first = LoopRules.QuestionsOf(waiting.Steps[decideAt]).Single();

            (await coordinator.AnswerAsync(started.Id, "Stay inside the card.", DecideAnswer.ContinueWithFeedback))!
                .Succeeded.ShouldBeTrue();

            var again = await WaitUntil(store, started.Id, run => AskedAgainReached(run, 1));
            var pause = again.Steps[decideAt + 1];
            var asked = pause.Concerns.ShouldNotBeNull().ShouldHaveSingleItem();

            again.CurrentPosition.ShouldBe(decideAt + 1);
            again.Steps[decideAt].Decision.ShouldBe(DecideAnswer.ContinueWithFeedback);
            pause.Origin.ShouldBe(RunStepOrigin.ConflictJudge);
            asked.Id.ShouldBe(first.Id);
            asked.Kind.ShouldBe(PauseConcernKind.ReviewerQuestion);
            asked.Sentence.ShouldBe(first.Sentence);
            asked.Missing.ShouldBe("Say more, time 1.");
            again.Steps[decideAt + 2].Name.ShouldBe("Fix");

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_AReadingThatPressesNothing_AddsNoPause()
    {
        await WithFreshStore(async store =>
        {
            var judge = new RecordingJudge(reading: LeavingOpen(store, 0));

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(FlaggingOnce())
                .WithJudge(judge)
                .WithJudgeOptions(Judging())
                .Build();

            var started = await coordinator.StartAsync(Request());
            await WaitForDecide(store, started.Id);

            (await coordinator.AnswerAsync(started.Id, "Stay inside the card.", DecideAnswer.ContinueWithFeedback))!
                .Succeeded.ShouldBeTrue();

            var finished = await WaitForEnd(store, started.Id);

            finished.State.ShouldBe(RunState.Finished);
            finished.Steps.ShouldNotContain(step => step.Origin == RunStepOrigin.ConflictJudge);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_ContinueWithFeedbackAtEveryPauseAskedAgain_ReadsEachAnswerWithNoLimit()
    {
        await WithFreshStore(async store =>
        {
            var judge = new RecordingJudge(reading: LeavingOpen(store, 5));

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(FlaggingOnce())
                .WithJudge(judge)
                .WithJudgeOptions(Judging())
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);
            var first = LoopRules.QuestionsOf(waiting.Steps[waiting.CurrentPosition!.Value]).Single();

            (await coordinator.AnswerAsync(started.Id, "First words.", DecideAnswer.ContinueWithFeedback))!
                .Succeeded.ShouldBeTrue();

            for (var asking = 1; asking <= 5; asking++)
            {
                var asked = await WaitUntil(store, started.Id, run => AskedAgainReached(run, asking));
                var pause = asked.Steps.Last(step => step.Origin == RunStepOrigin.ConflictJudge);

                pause.Concerns.ShouldNotBeNull().ShouldHaveSingleItem().Id.ShouldBe(first.Id);

                (await coordinator.AnswerAsync(started.Id, $"More words, time {asking}.", DecideAnswer.ContinueWithFeedback))!
                    .Succeeded.ShouldBeTrue();
            }

            var finished = await WaitForEnd(store, started.Id);

            finished.State.ShouldBe(RunState.Finished);
            judge.Readings.Count.ShouldBe(6);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_ContinueWithFeedbackAtAPauseAskedAgain_AddsNoRoundFixOrResolve()
    {
        await WithFreshStore(async store =>
        {
            var judge = new RecordingJudge(reading: LeavingOpen(store, 1));

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(FlaggingOnce())
                .WithJudge(judge)
                .WithJudgeOptions(Judging())
                .Build();

            var started = await coordinator.StartAsync(Request());
            await WaitForDecide(store, started.Id);

            await coordinator.AnswerAsync(started.Id, "First words.", DecideAnswer.ContinueWithFeedback);
            await WaitUntil(store, started.Id, run => AskedAgainReached(run, 1));

            await coordinator.AnswerAsync(started.Id, "More words.", DecideAnswer.ContinueWithFeedback);

            var finished = await WaitForEnd(store, started.Id);

            // The first answer's one Fix is the only one: the second adds no round of its own.
            finished.State.ShouldBe(RunState.Finished);
            finished.Steps.Count(step => step.Name == "Fix").ShouldBe(1);
            finished.Steps.ShouldNotContain(step => LoopRules.IsResolve(step));

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_ContinueWithoutResolutionAtAPauseAskedAgain_EndsTheAskingAndNoLoop()
    {
        await WithFreshStore(async store =>
        {
            var judge = new RecordingJudge(reading: LeavingOpen(store, 1));

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(FlaggingOnce())
                .WithJudge(judge)
                .WithJudgeOptions(Judging())
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);
            var decideAt = waiting.CurrentPosition!.Value;

            await coordinator.AnswerAsync(started.Id, "First words.", DecideAnswer.ContinueWithFeedback);
            await WaitUntil(store, started.Id, run => AskedAgainReached(run, 1));

            (await coordinator.AnswerAsync(started.Id, "", DecideAnswer.ContinueWithoutResolution))!
                .Succeeded.ShouldBeTrue();

            var finished = await WaitForEnd(store, started.Id);
            var pause = finished.Steps[decideAt + 1];

            finished.State.ShouldBe(RunState.Finished);
            pause.Decision.ShouldBe(DecideAnswer.ContinueWithoutResolution);
            pause.EndedLoop.ShouldBeNull();
            finished.Steps[decideAt + 2].Name.ShouldBe("Fix");
            finished.Steps[decideAt + 2].State.ShouldBe(RunStepState.Succeeded);
            judge.Readings.ShouldBe([decideAt]);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_PauseAtAPauseAskedAgainThenResume_BringsTheSamePauseBack()
    {
        await WithFreshStore(async store =>
        {
            var judge = new RecordingJudge(reading: LeavingOpen(store, 1));

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(FlaggingOnce())
                .WithJudge(judge)
                .WithJudgeOptions(Judging())
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);
            var decideAt = waiting.CurrentPosition!.Value;

            await coordinator.AnswerAsync(started.Id, "First words.", DecideAnswer.ContinueWithFeedback);

            var asked = await WaitUntil(store, started.Id, run => AskedAgainReached(run, 1));
            var before = asked.Steps[decideAt + 1].Concerns!;

            (await coordinator.AnswerAsync(started.Id, "", DecideAnswer.Pause))!.Succeeded.ShouldBeTrue();
            (await coordinator.ResumeAsync(started.Id))!.Succeeded.ShouldBeTrue();

            var resumed = store.Find(started.Id)!;

            resumed.CurrentPosition.ShouldBe(decideAt + 1);
            resumed.Steps[decideAt + 1].State.ShouldBe(RunStepState.Waiting);
            resumed.Steps[decideAt + 1].Concerns.ShouldBe(before);
            judge.Readings.ShouldBe([decideAt]);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_ContinueWithoutResolutionToAReviewersQuestion_ReadsNothing()
    {
        await WithFreshStore(async store =>
        {
            var judge = new RecordingJudge(reading: LeavingOpen(store, 1));

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(FlaggingOnce())
                .WithJudge(judge)
                .WithJudgeOptions(Judging())
                .Build();

            var started = await coordinator.StartAsync(Request());
            await WaitForDecide(store, started.Id);

            (await coordinator.AnswerAsync(started.Id, "", DecideAnswer.ContinueWithoutResolution))!
                .Succeeded.ShouldBeTrue();

            var finished = await WaitForEnd(store, started.Id);
            await WaitUntilNoPassUnderWay(coordinator);

            judge.Readings.ShouldBeEmpty();
            finished.Steps.ShouldNotContain(step => step.Origin == RunStepOrigin.ConflictJudge);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_PauseAtAReviewersQuestion_ReadsNothing()
    {
        await WithFreshStore(async store =>
        {
            var judge = new RecordingJudge(reading: LeavingOpen(store, 1));

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(FlaggingOnce())
                .WithJudge(judge)
                .WithJudgeOptions(Judging())
                .Build();

            await PausedAtADecide(coordinator, store);
            await WaitUntilNoPassUnderWay(coordinator);

            judge.Readings.ShouldBeEmpty();
        });
    }

    [Fact]
    public async Task AnswerAsync_ARunWithNoJudge_ReadsNothingAndCountsEveryQuestionAnswered()
    {
        await WithFreshStore(async store =>
        {
            var judge = new RecordingJudge(reading: LeavingOpen(store, 1));

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(FlaggingOnce())
                .WithJudge(judge)
                .WithJudgeOptions(new FixedOptions<JudgeOptions>(new JudgeOptions { Agent = "" }))
                .Build();

            var started = await coordinator.StartAsync(Request());
            await WaitForDecide(store, started.Id);

            (await coordinator.AnswerAsync(started.Id, "Stay inside the card.", DecideAnswer.ContinueWithFeedback))!
                .Succeeded.ShouldBeTrue();

            var finished = await WaitForEnd(store, started.Id);

            finished.Judge.ShouldBeNull();
            finished.State.ShouldBe(RunState.Finished);
            judge.Readings.ShouldBeEmpty();
            finished.Steps.ShouldNotContain(step => step.Origin == RunStepOrigin.ConflictJudge);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_ADecisionWithOnlyALoopsReason_ReadsNothing()
    {
        await WithFreshStore(async store =>
        {
            var judge = new RecordingJudge(reading: LeavingOpen(store, 1));

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(Checking(CheckVerdict.Fail))
                .WithJudge(judge)
                .WithJudgeOptions(Judging())
                .Build();

            var started = await coordinator.StartAsync(Request());
            await WaitForDecide(store, started.Id);

            await coordinator.AnswerAsync(started.Id, "Go again.", DecideAnswer.ContinueWithFeedback);
            await WaitUntil(
                store, started.Id, run => run.Steps.Count(step => step.Name == "Decide" && step.StartedAt is not null) == 2);

            judge.Readings.ShouldBeEmpty();

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_ADecisionWithOnlyHeldFiles_ReadsNothing()
    {
        await WithFreshStore(async store =>
        {
            var locked = new UnallowedFiles(["CLAUDE.md"]);
            var judge = new RecordingJudge(reading: LeavingOpen(store, 1));

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithLockedFiles(locked)
                .WithJudge(judge)
                .WithJudgeOptions(Judging())
                .Build();

            var started = await coordinator.StartAsync(Request());
            await WaitForDecide(store, started.Id);

            locked.Files.Clear();

            (await coordinator.AnswerAsync(
                started.Id,
                "",
                DecideAnswer.ContinueWithFeedback,
                [new HeldFileAnswer { File = "CLAUDE.md", Answer = DecideAnswer.Allow }]))!
                .Succeeded.ShouldBeTrue();

            await WaitForEnd(store, started.Id);
            await WaitUntilNoPassUnderWay(coordinator);

            judge.Readings.ShouldBeEmpty();

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_AnOpenQuestionAndAnUnansweredHeldFile_AreAskedInOnePauseDirectlyAfter()
    {
        await WithFreshStore(async store =>
        {
            var locked = new UnallowedFiles([]);
            var judge = HoldingAtTheFlaggedReview(locked, LeavingOpen(store, 1));

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(FlaggingOnce())
                .WithLockedFiles(locked)
                .WithJudge(judge)
                .WithJudgeOptions(Judging())
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);
            var decideAt = waiting.CurrentPosition!.Value;

            waiting.Steps[decideAt].Concerns.ShouldNotBeNull().Count.ShouldBe(2);

            (await coordinator.AnswerAsync(started.Id, "Stay inside the card.", DecideAnswer.ContinueWithFeedback))!
                .Succeeded.ShouldBeTrue();

            var again = await WaitUntil(store, started.Id, run =>
                run.Steps.Count > decideAt + 1
                    && run.Steps[decideAt + 1] is { Origin: RunStepOrigin.LockedFiles, State: RunStepState.Waiting, StartedAt: not null }
                    && run.Steps[decideAt + 1].Concerns!.Any(concern => concern.Missing is not null));

            var pause = again.Steps[decideAt + 1];

            pause.Concerns!.Count.ShouldBe(2);
            pause.Concerns.ShouldContain(concern => concern.Kind == PauseConcernKind.ReviewerQuestion && concern.Missing == "Say more, time 1.");
            pause.Concerns.ShouldContain(concern => concern.File == "CLAUDE.md" && concern.Answer == null);
            pause.Detail.ShouldNotBeNull().ShouldContain("and the conflict judge read your answer");
            again.Steps.ShouldNotContain(step => step.Origin == RunStepOrigin.ConflictJudge);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_ContinueWithoutResolutionAtAPauseAskedAgainWithAHeldFileUnanswered_RefusesAndNamesIt()
    {
        await WithFreshStore(async store =>
        {
            var locked = new UnallowedFiles([]);
            var judge = HoldingAtTheFlaggedReview(locked, LeavingOpen(store, 1));

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(FlaggingOnce())
                .WithLockedFiles(locked)
                .WithJudge(judge)
                .WithJudgeOptions(Judging())
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);
            var decideAt = waiting.CurrentPosition!.Value;

            (await coordinator.AnswerAsync(started.Id, "Stay inside the card.", DecideAnswer.ContinueWithFeedback))!
                .Succeeded.ShouldBeTrue();

            await WaitUntil(store, started.Id, run =>
                run.Steps.Count > decideAt + 1
                    && run.Steps[decideAt + 1] is { Origin: RunStepOrigin.LockedFiles, State: RunStepState.Waiting, StartedAt: not null }
                    && run.Steps[decideAt + 1].Concerns!.Any(concern => concern.Missing is not null));

            var refused = await coordinator.AnswerAsync(
                started.Id, "Leave it.", DecideAnswer.ContinueWithoutResolution);

            refused!.Succeeded.ShouldBeFalse();
            refused.Detail.ShouldContain("`CLAUDE.md`");

            var after = store.Find(started.Id)!;

            after.CurrentPosition.ShouldBe(decideAt + 1);
            after.Steps[decideAt + 1].Decision.ShouldBeNull();

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_AnUnreadAnswerWithAnUnansweredHeldFile_StillAsksTheFileAgain()
    {
        await WithFreshStore(async store =>
        {
            var locked = new UnallowedFiles([]);
            var judge = HoldingAtTheFlaggedReview(locked);

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(FlaggingOnce())
                .WithLockedFiles(locked)
                .WithJudge(judge)
                .WithJudgeOptions(Judging())
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);
            var decideAt = waiting.CurrentPosition!.Value;

            (await coordinator.AnswerAsync(started.Id, "Stay inside the card.", DecideAnswer.ContinueWithFeedback))!
                .Succeeded.ShouldBeTrue();

            var again = await WaitUntil(store, started.Id, run =>
                run.Steps.Count > decideAt + 1
                    && run.Steps[decideAt + 1] is { Origin: RunStepOrigin.LockedFiles, State: RunStepState.Waiting, StartedAt: not null });

            var held = again.Steps[decideAt + 1].Concerns.ShouldNotBeNull().ShouldHaveSingleItem();

            held.File.ShouldBe("CLAUDE.md");
            held.Missing.ShouldBeNull();
            judge.Readings.ShouldBe([decideAt]);

            await Cleared(coordinator, started.Id);
        });
    }

    [Theory]
    [InlineData(JudgeSessionOutcome.DidNotRun)]
    [InlineData(JudgeSessionOutcome.Dropped)]
    public async Task AnswerAsync_AReadingThatEndsUnreadWithAnUnansweredHeldFile_AsksTheFileAgainAndPublishesNothing(
        JudgeSessionOutcome outcome)
    {
        await WithFreshStore(async store =>
        {
            var locked = new UnallowedFiles([]);
            var landing = new PretendLanding();
            var judge = HoldingAtTheFlaggedReview(locked, EndedAs(store, outcome));

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(FlaggingOnce())
                .WithLanding(landing)
                .WithLockedFiles(locked)
                .WithJudge(judge)
                .WithJudgeSessions(store)
                .WithJudgeOptions(Judging())
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);
            var decideAt = waiting.CurrentPosition!.Value;

            (await coordinator.AnswerAsync(started.Id, "Stay inside the card.", DecideAnswer.ContinueWithFeedback))!
                .Succeeded.ShouldBeTrue();

            var again = await WaitUntil(store, started.Id, run =>
                run.Steps.Count > decideAt + 1
                    && run.Steps[decideAt + 1] is { Origin: RunStepOrigin.LockedFiles, State: RunStepState.Waiting, StartedAt: not null });

            var held = again.Steps[decideAt + 1].Concerns.ShouldNotBeNull().ShouldHaveSingleItem();

            held.File.ShouldBe("CLAUDE.md");
            held.Answer.ShouldBeNull();
            held.Missing.ShouldBeNull();
            again.Steps.ShouldNotContain(step => step.Origin == RunStepOrigin.ConflictJudge);
            landing.WasAsked.ShouldBeFalse();
            judge.Readings.ShouldBe([decideAt]);
            store.Of(started.Id).ShouldHaveSingleItem().Outcome.ShouldBe(outcome);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_TheToolStoppingDuringTheReading_AsksTheHeldFileAtTheRestartAndDropsTheReading()
    {
        await WithFreshStore(async store =>
        {
            var locked = new UnallowedFiles([]);

            RunCoordinator? coordinator = null;

            // The session is left open, as a stopped tool leaves it, for the restart to close.
            var judge = HoldingAtTheFlaggedReview(locked, (id, at) =>
            {
                BeginReading(store, id, at);

                coordinator!.Dispose();

                throw new OperationCanceledException();
            });

            coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(FlaggingOnce())
                .WithLockedFiles(locked)
                .WithJudge(judge)
                .WithJudgeSessions(store)
                .WithJudgeOptions(Judging())
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);
            var decideAt = waiting.CurrentPosition!.Value;

            (await coordinator.AnswerAsync(started.Id, "Stay inside the card.", DecideAnswer.ContinueWithFeedback))!
                .Succeeded.ShouldBeTrue();

            await WaitUntil(store, started.Id, _ => store.Of(started.Id).Count == 1);
            await WaitUntilNoPassUnderWay(coordinator);

            // A second coordinator on the same store is the tool after its restart.
            using var after = new RunCoordinatorBuilder(store)
                .WithJudge(new RecordingJudge())
                .WithJudgeSessions(store)
                .WithJudgeOptions(Judging())
                .Build();

            await after.EndInterruptedRunsAsync();

            var restarted = store.Find(started.Id)!;
            var held = restarted.Steps[decideAt + 1];

            held.Origin.ShouldBe(RunStepOrigin.LockedFiles);
            held.State.ShouldBe(RunStepState.Waiting);
            held.StartedAt.ShouldNotBeNull();
            held.Concerns.ShouldNotBeNull().ShouldHaveSingleItem().File.ShouldBe("CLAUDE.md");
            restarted.Steps.ShouldNotContain(step => step.Origin == RunStepOrigin.ConflictJudge);
            store.Of(started.Id).ShouldHaveSingleItem().Outcome.ShouldBe(JudgeSessionOutcome.Dropped);

            await Cleared(after, started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_AReadingThatIsNotRead_AddsNoPauseAndTheRunFinishes()
    {
        await WithFreshStore(async store =>
        {
            var judge = new RecordingJudge();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(FlaggingOnce())
                .WithJudge(judge)
                .WithJudgeOptions(Judging())
                .Build();

            var started = await coordinator.StartAsync(Request());
            await WaitForDecide(store, started.Id);

            (await coordinator.AnswerAsync(started.Id, "Stay inside the card.", DecideAnswer.ContinueWithFeedback))!
                .Succeeded.ShouldBeTrue();

            var finished = await WaitForEnd(store, started.Id);

            finished.State.ShouldBe(RunState.Finished);
            finished.Steps.ShouldNotContain(step => step.Origin == RunStepOrigin.ConflictJudge);
            judge.Readings.Count.ShouldBe(1);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_AReadingThatThrows_AddsNoPauseAndTheRunFinishes()
    {
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(FlaggingOnce())
                .WithJudge(new ThrowingJudge())
                .WithJudgeOptions(Judging())
                .Build();

            var started = await coordinator.StartAsync(Request());
            await WaitForDecide(store, started.Id);

            (await coordinator.AnswerAsync(started.Id, "Stay inside the card.", DecideAnswer.ContinueWithFeedback))!
                .Succeeded.ShouldBeTrue();

            var finished = await WaitForEnd(store, started.Id);

            finished.State.ShouldBe(RunState.Finished);
            finished.Steps.ShouldNotContain(step => step.Origin == RunStepOrigin.ConflictJudge);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_AnotherAnswerDuringTheReading_IsRefusedAsNotWaiting()
    {
        await WithFreshStore(async store =>
        {
            var judge = new GatedJudge(JudgeMoment.AfterAnswer);

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(FlaggingOnce())
                .WithJudge(judge)
                .WithJudgeOptions(Judging())
                .Build();

            var started = await coordinator.StartAsync(Request());
            await WaitForDecide(store, started.Id);

            (await coordinator.AnswerAsync(started.Id, "Stay inside the card.", DecideAnswer.ContinueWithFeedback))!
                .Succeeded.ShouldBeTrue();

            await judge.Started.WaitAsync(TimeSpan.FromSeconds(10));

            var refused = await coordinator.AnswerAsync(started.Id, "Again.", DecideAnswer.ContinueWithFeedback);

            refused!.Succeeded.ShouldBeFalse();
            refused.Detail.ShouldBe("This run is not waiting for a person to answer.");

            judge.Release();

            await WaitForEnd(store, started.Id);
            await WaitUntilNoPassUnderWay(coordinator);
            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task CancelAsync_DuringTheReading_WritesNoPause()
    {
        await WithFreshStore(async store =>
        {
            var judge = new GatedJudge(JudgeMoment.AfterAnswer, afterCancel: LeavingOpen(store, 1));

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(FlaggingOnce())
                .WithJudge(judge)
                .WithJudgeOptions(Judging())
                .Build();

            var started = await coordinator.StartAsync(Request());
            await WaitForDecide(store, started.Id);

            (await coordinator.AnswerAsync(started.Id, "Stay inside the card.", DecideAnswer.ContinueWithFeedback))!
                .Succeeded.ShouldBeTrue();

            await judge.Started.WaitAsync(TimeSpan.FromSeconds(10));

            (await coordinator.CancelAsync(started.Id))!.Succeeded.ShouldBeTrue();

            var cancelled = await WaitUntil(store, started.Id, run => run.State.IsEnded());

            cancelled.State.ShouldBe(RunState.Cancelled);
            judge.Cancelled.ShouldBeTrue();
            cancelled.Steps.ShouldNotContain(step => step.Origin == RunStepOrigin.ConflictJudge);
        });
    }
}
