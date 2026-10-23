using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.IntegrationTests.Runs.Coordination;

/// <summary>
/// The review loop with the second reviewer: the sign-off, a round with both, and the two reviewers
/// of a round running one after the other (ADR-013 §4, §5).
/// </summary>
public sealed partial class RunCoordinatorTests
{
    private static readonly Flag TooBroad = new() { Category = "scope", Question = "Is this too broad?" };

    private static readonly Flag Unrecorded = new() { Category = "adr", Question = "May I change the record?" };

    [Fact]
    public async Task StartAsync_BalancedCleanReview_IsFollowedByTheSecondReviewerAndEndsWhenBothAreClean()
    {
        var steps = ReviewedByTwo((role, count, fine) => fine);
        var landing = new PretendLanding();

        var run = await RunToCompletion(steps, landing, request: Request(ReviewLevels.BalancedName));

        run.Steps.Select(step => step.Name).ShouldBe(
            ["Prepare", "Plan", "Edit", "Check", "Review", "Review", "Land"]);
        steps.Ran.ToArray().ShouldBe(["Plan", "Edit", "Check", "Review", "Review"]);

        // Straight after the journey reviewer's review, in its round and with no Fix before it.
        var second = run.Steps[5];

        (second.ReviewerRole, second.Origin, second.Round, second.BlockPart).ShouldBe(
            (ReviewerRole.Second, RunStepOrigin.ReviewLoop, 0, RunStepBlockPart.Reviews));
        run.State.ShouldBe(RunState.Finished);
        landing.WasAsked.ShouldBeTrue();
    }

    [Fact]
    public async Task StartAsync_SecondReviewerObjects_OneFixAnswersAndBothReviewAgain()
    {
        var steps = ReviewedByTwo((role, count, fine) =>
            role == ReviewerRole.Second && count == 0 ? fine with { Verdict = ReviewVerdict.Revise } : fine);

        var run = await RunToCompletion(steps, request: Request(ReviewLevels.BalancedName));

        run.Steps.Select(step => step.Name).ShouldBe(
        [
            "Prepare", "Plan", "Edit", "Check", "Review", "Review", "Fix", "Review", "Review", "Check", "Land",
        ]);
        run.Steps.Skip(4).Take(5).Select(step => step.ReviewerRole).ShouldBe(
            [null, ReviewerRole.Second, null, ReviewerRole.Journey, ReviewerRole.Second]);
        run.Steps.Skip(5).Take(4).Select(step => step.Round).ShouldBe([0, 1, 1, 1]);
        run.State.ShouldBe(RunState.Finished);
    }

    [Fact]
    public async Task StartAsync_TestFixAfterTheSignOff_BothReviewersReviewOnceTheCheckPasses()
    {
        // The sign-off follows a Fix, so the Check runs again; it fails, a test Fix answers it, and
        // once the Check passes the test Fix is reviewed by both.
        var checks = 0;

        var steps = new PretendSteps((run, position) =>
        {
            var step = run.Steps[position];

            if (step.Kind == RunStepKind.Check && ++checks == 2)
            {
                return new AgentStepResult
                {
                    Succeeded = false,
                    Detail = "The check step failed: check 2 fails.",
                    Commit = "abcdef1234567890",
                    CheckVerdict = CheckVerdict.Fail,
                };
            }

            return step.Kind == RunStepKind.Review
                ? PretendSteps.Fine(step.Name) with
                {
                    Verdict = step.ReviewerRole is null && step.Round is null ? ReviewVerdict.Revise : ReviewVerdict.Pass,
                }
                : PretendSteps.Fine(step.Name);
        });

        var run = await RunToCompletion(steps, request: Request(ReviewLevels.BalancedName));

        run.Steps.Select(step => step.Name).ShouldBe(
        [
            "Prepare", "Plan", "Edit", "Check", "Review", "Fix", "Review", "Review",
            "Check", "Fix", "Check", "Review", "Review", "Land",
        ]);
        run.Steps.Skip(11).Take(2).Select(step => step.ReviewerRole).ShouldBe(
            [ReviewerRole.Journey, ReviewerRole.Second]);
        run.Steps[11].Origin.ShouldBe(RunStepOrigin.ReviewLoop);
        run.State.ShouldBe(RunState.Finished);
    }

    [Fact]
    public async Task StartAsync_JourneyReviewerFailsInARoundWithBoth_TheSecondDoesNotRunUntilARetry()
    {
        // Until the two run side by side, a reviewer that does not succeed stops the run at its step.
        // The sign-off objects, so the next round has both; its journey review fails.
        var steps = ReviewedByTwo((role, count, fine) => (role, count) switch
        {
            (ReviewerRole.Second, 0) => fine with { Verdict = ReviewVerdict.Revise },
            (ReviewerRole.Journey, 1) => new AgentStepResult
            {
                Succeeded = false,
                Detail = "The review step failed: the reviewer finished without giving a verdict.",
            },
            _ => fine,
        });

        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .Build();

            var started = await coordinator.StartAsync(Request(ReviewLevels.BalancedName));
            var failed = await WaitUntil(store, started.Id, run => run.State == RunState.Failed);

            // Prepare 0, Plan 1, Edit 2, Check 3, Review 4, sign-off 5, Fix 6, then the round's two reviews.
            failed.Steps[7].State.ShouldBe(RunStepState.Failed);
            failed.Steps[8].State.ShouldBe(RunStepState.Waiting);
            failed.Steps[8].ReviewerRole.ShouldBe(ReviewerRole.Second);
            steps.RanAt.ToArray().ShouldNotContain(8);

            await WaitUntilNoPassUnderWay(coordinator);

            (await coordinator.RetryAsync(started.Id))!.Succeeded.ShouldBeTrue();

            var finished = await WaitForEnd(store, started.Id);

            finished.State.ShouldBe(RunState.Finished);
            finished.Steps[7].Attempt.ShouldBe(2);

            // The retried journey review ran again, then the second reviewer, which judged the round.
            steps.RanAt.ToArray().SkipWhile(at => at != 7).Skip(1).Take(2).ShouldBe([7, 8]);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_SecondReviewerFails_RetryRunsItAgainAndJudgesWithTheJourneyReviewersStoredFlag()
    {
        var steps = ReviewedByTwo((role, count, fine) => (role, count) switch
        {
            (ReviewerRole.Second, 0) => fine with { Verdict = ReviewVerdict.Revise },
            (ReviewerRole.Journey, 1) => fine with { Flag = TooBroad },
            (ReviewerRole.Second, 1) => new AgentStepResult
            {
                Succeeded = false,
                Detail = "The review step failed: the reviewer timed out.",
            },
            _ => fine,
        });

        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .Build();

            var started = await coordinator.StartAsync(Request(ReviewLevels.BalancedName));
            var failed = await WaitUntil(store, started.Id, run => run.State == RunState.Failed);

            // Prepare 0, Plan 1, Edit 2, Check 3, Review 4, sign-off 5, Fix 6, then the round's two reviews.
            // The journey reviewer's flag waited: nothing was asked before the round was judged.
            failed.Steps[7].Flag.ShouldBe(TooBroad);
            failed.Steps[8].State.ShouldBe(RunStepState.Failed);
            failed.Steps.ShouldNotContain(step => step.Name == "Decide");

            await WaitUntilNoPassUnderWay(coordinator);

            (await coordinator.RetryAsync(started.Id))!.Succeeded.ShouldBeTrue();

            var waiting = await WaitForDecide(store, started.Id);
            var decide = waiting.Steps.Single(step => step.Name == "Decide");

            decide.Detail.ShouldBe(LoopRules.ReviewersAskSentence);

            var concern = decide.Concerns.ShouldNotBeNull().ShouldHaveSingleItem();

            (concern.Id, concern.Kind, concern.Sentence).ShouldBe(
                ($"{decide.Id}.1", PauseConcernKind.ReviewerQuestion, "Reviewer: scope: Is this too broad?"));
            waiting.Steps[8].Attempt.ShouldBe(2);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_ReviewerFlagsOutsideARoundWithTwo_MakesTodaysDecisionWithNoStoredConcerns()
    {
        var steps = ReviewedByTwo((role, count, fine) => fine with { Flag = TooBroad });

        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .Build();

            var started = await coordinator.StartAsync(Request(ReviewLevels.BalancedName));
            var waiting = await WaitForDecide(store, started.Id);
            var decide = waiting.Steps.Single(step => step.Name == "Decide");

            decide.Detail.ShouldBe("scope: Is this too broad?");
            decide.Concerns.ShouldBeNull();
            steps.Ran.ToArray().ShouldBe(["Plan", "Edit", "Check", "Review"]);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_OnlyTheSecondReviewerFlags_AsksOneQuestionThatNamesIt()
    {
        var steps = ReviewedByTwo((role, count, fine) =>
            role == ReviewerRole.Second ? fine with { Flag = Unrecorded } : fine);

        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .Build();

            var started = await coordinator.StartAsync(Request(ReviewLevels.BalancedName));
            var waiting = await WaitForDecide(store, started.Id);
            var decide = waiting.Steps.Single(step => step.Name == "Decide");

            decide.Detail.ShouldBe(LoopRules.ReviewersAskSentence);
            decide.Concerns.ShouldNotBeNull().ShouldHaveSingleItem().Sentence.ShouldBe(
                "Second reviewer: adr: May I change the record?");

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_BothReviewersFlagInOneRound_AskOneDecisionWithAConcernEachAndAJudgesQuestionAfterThem()
    {
        // The journey reviewer's flag pauses only once the second has run; the one decision holds
        // both questions, numbered from the id the decision was given, and the judge's question
        // asked after the round joins it as the next.
        var steps = ReviewedByTwo((role, count, fine) => (role, count) switch
        {
            (ReviewerRole.Second, 0) => fine with { Verdict = ReviewVerdict.Revise },
            (ReviewerRole.Journey, 1) => fine with { Flag = TooBroad },
            (ReviewerRole.Second, 1) => fine with { Flag = Unrecorded },
            _ => fine,
        });

        await WithFreshStore(async store =>
        {
            // Prepare 0, Plan 1, Edit 2, Check 3, Review 4, sign-off 5, Fix 6, the round's two reviews 7 and 8.
            var judge = new RecordingJudge(
                asked: [Question()], askAt: JudgeMoment.AfterRound, askOnce: true, askWhenFollowed: 8);

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithJudge(judge)
                .WithJudgeSessions(store)
                .WithJudgeOptions(Judging())
                .Build();

            var started = await coordinator.StartAsync(Request(ReviewLevels.BalancedName));
            var waiting = await WaitForDecide(store, started.Id);
            var decide = waiting.Steps.Single(step => step.Name == "Decide");

            // The second reviewer ran before anything was asked.
            steps.RanAt.ToArray().ShouldContain(8);
            waiting.Steps.ToList().IndexOf(decide).ShouldBe(9);

            decide.Origin.ShouldBe(RunStepOrigin.ReviewLoop);
            decide.Detail.ShouldBe(LoopRules.ReviewersAskSentence);

            var concerns = decide.Concerns.ShouldNotBeNull();

            concerns.Select(concern => (concern.Id, concern.Kind)).ShouldBe(
            [
                ($"{decide.Id}.1", PauseConcernKind.ReviewerQuestion),
                ($"{decide.Id}.2", PauseConcernKind.ReviewerQuestion),
                ($"{decide.Id}.3", PauseConcernKind.JudgeQuestion),
            ]);
            concerns[0].Sentence.ShouldBe("Reviewer: scope: Is this too broad?");
            concerns[1].Sentence.ShouldBe("Second reviewer: adr: May I change the record?");

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_RoundWithTwoReviewers_RunsOneJudgeSessionAfterTheSecondAndNoneBetween()
    {
        // The sign-off objects, so the next round has both and its end changes the list.
        var steps = ReviewedByTwo((role, count, fine) =>
            role == ReviewerRole.Second && count == 0 ? fine with { Verdict = ReviewVerdict.Revise } : fine);
        var judge = new RecordingJudge();

        var run = await RunToCompletion(
            steps,
            request: Request(ReviewLevels.BalancedName),
            judge: judge,
            judgeOptions: Judging());

        run.State.ShouldBe(RunState.Finished);

        // After the Check, after the sign-off, and after the second reviewer of the round with both;
        // never after the journey reviewer, whose partner comes after it. Prepare 0, Plan 1, Edit 2,
        // Check 3, Review 4, sign-off 5, Fix 6, Review 7, Review 8.
        judge.Calls
            .Where(call => call.Moment == JudgeMoment.AfterRound)
            .Select(call => (call.Followed, call.Round))
            .ShouldBe([(3, (int?)null), (5, 0), (8, 1)]);
    }

    /// <summary>
    /// Steps that go fine, each Review pressing PASS unless the test changes what it said: the
    /// function is given the Review's role, how many Reviews of that role ran before it (a retried
    /// one counted again) and the fine result.
    /// </summary>
    private static PretendSteps ReviewedByTwo(Func<ReviewerRole, int, AgentStepResult, AgentStepResult> review)
    {
        var ran = new Dictionary<ReviewerRole, int>();

        return new PretendSteps((run, position) =>
        {
            var step = run.Steps[position];
            var fine = PretendSteps.Fine(step.Name);

            if (step.Kind != RunStepKind.Review)
            {
                return fine;
            }

            var role = step.ReviewerRole ?? ReviewerRole.Journey;
            var before = ran.GetValueOrDefault(role);

            ran[role] = before + 1;

            return review(role, before, fine with { Verdict = ReviewVerdict.Pass });
        });
    }
}
