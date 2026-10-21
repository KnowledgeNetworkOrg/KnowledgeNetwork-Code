using System.Collections.Concurrent;
using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.GitHub;
using KnowledgeNetwork.Orchestration.Power;
using KnowledgeNetwork.Orchestration.Processes;
using KnowledgeNetwork.Orchestration.Runs.Coordination;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.Runs.StepMoves;
using KnowledgeNetwork.Orchestration.Runs.Storage;
using KnowledgeNetwork.Orchestration.Workspaces;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.Tests.Runs.Coordination;

public sealed partial class RunCoordinatorTests
{
    [Fact]
    public async Task AnswerAsync_ContinueWithFeedback_CarriesOnWithAFixAndReview()
    {
        // Continue with feedback is the answer box itself: the person's words are sealed to the
        // Decide step, and the loop carries on with a Fix and then a fresh Review, so a clean review
        // lets the run land.
        await WithFreshStore(async store =>
        {
            var steps = FlaggingOnce();
            var person = new PretendPersonSteps();
            var landing = new PretendLanding();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithPersonSteps(person)
                .WithLanding(landing)
                .Build();

            var started = await coordinator.StartAsync(Request());
            await WaitForDecide(store, started.Id);

            var answer = await coordinator.AnswerAsync(started.Id, "Stay inside the card.", DecideAnswer.ContinueWithFeedback);

            answer.ShouldNotBeNull();
            answer.Succeeded.ShouldBeTrue();

            // The words reach the Decide step at its own position.
            var answered = person.Answered.ShouldHaveSingleItem();
            answered.Words.ShouldBe("Stay inside the card.");

            var finished = await WaitForEnd(store, started.Id);

            finished.State.ShouldBe(RunState.Finished);

            // A Fix and a Review follow the Decide, and the run ends cleanly.
            var decideAt = finished.Steps.ToList().FindIndex(step => step.Name == "Decide");

            (finished.Steps[decideAt + 1].Name, finished.Steps[decideAt + 1].Kind).ShouldBe(("Fix", RunStepKind.Edit));
            finished.Steps[decideAt + 2].Kind.ShouldBe(RunStepKind.Review);
            landing.WasAsked.ShouldBeTrue();

            await coordinator.DiscardAsync(started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_ContinueWithFeedback_RestartsTheBoundCount()
    {
        // After a decision the bound counts fixes from the decision, not from the start: with a
        // bound of two, a run that had already used both of its fixes asks the person, and continuing
        // with one fresh fix must not hit the bound again — it goes round once more before the next
        // decision.
        await WithFreshStore(async store =>
        {
            var steps = Reviewing(ReviewVerdict.Revise);
            var person = new PretendPersonSteps();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithPersonSteps(person)
                .WithWorkflows(new ListSource(
                [
                    new() { Kind = RunStepKind.Prepare, Name = "Prepare", Performer = RunPerformer.Tool },
                    new() { Kind = RunStepKind.Plan, Name = "Plan", Performer = RunPerformer.Agent },
                    new() { Kind = RunStepKind.Edit, Name = "Edit", Performer = RunPerformer.Agent },
                    new() { Kind = RunStepKind.Review, Name = "Review", Performer = RunPerformer.Agent, MaxFixes = 2 },
                    new() { Kind = RunStepKind.Check, Name = "Check", Performer = RunPerformer.Agent },
                    new() { Kind = RunStepKind.Land, Name = "Land", Performer = RunPerformer.Tool },
                ]))
                .WithRunOptions(Rounds(2))
                .Build();

            var started = await coordinator.StartAsync(Request());
            await WaitForDecide(store, started.Id);

            await coordinator.AnswerAsync(started.Id, "Go again.", DecideAnswer.ContinueWithFeedback);

            // A second Decide is the bound being reached again: one fresh fix and review round ran
            // before it, which is what restarting the count means.
            await WaitUntil(
                store, started.Id, run => run.Steps.Count(step => step.Name == "Decide" && step.StartedAt is not null) == 2);

            var waiting = store.Find(started.Id)!;

            var firstDecide = waiting.Steps.ToList().FindIndex(step => step.Name == "Decide");
            var lastDecide = waiting.Steps.ToList().FindLastIndex(step => step.Name == "Decide");

            var fixes = waiting.Steps.Skip(firstDecide + 1).Take(lastDecide - firstDecide - 1)
                .Count(step => step.Name == "Fix");

            fixes.ShouldBe(2);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_ContinueWithoutResolution_EndsTheLoopAndNotesOpenFindings()
    {
        // Continue without resolution ends the loop: no Fix or Review follows, the run moves on to
        // Check and lands, and the Decide step records the answer, which is what lists the findings
        // left open.
        await WithFreshStore(async store =>
        {
            var steps = FlaggingOnce();
            var landing = new PretendLanding();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithLanding(landing)
                .Build();

            var started = await coordinator.StartAsync(Request());
            await WaitForDecide(store, started.Id);

            var answer = await coordinator.AnswerAsync(started.Id, "", DecideAnswer.ContinueWithoutResolution);

            answer.ShouldNotBeNull();
            answer.Succeeded.ShouldBeTrue();

            var finished = await WaitForEnd(store, started.Id);

            finished.State.ShouldBe(RunState.Finished);

            var decide = finished.Steps.Single(step => step.Name == "Decide");

            decide.Decision.ShouldBe(DecideAnswer.ContinueWithoutResolution);
            landing.WasAsked.ShouldBeTrue();

            // No Fix or Review was inserted after the decision: the next step is straight to Check.
            var decideAt = finished.Steps.ToList().FindIndex(step => step.Name == "Decide");
            finished.Steps[decideAt + 1].Kind.ShouldBe(RunStepKind.Check);

            await coordinator.DiscardAsync(started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_FromAFixersFlag_ContinueWithFeedbackInsertsAFixBeforeTheWaitingReview()
    {
        // A flag raised by the fixer stops the loop between the fix and the review that was already
        // queued to re-read it. Continuing sends the person's answer to a fresh Fix, and that waiting
        // review then judges the Fix's work, so a Fix is inserted before it rather than nothing.
        await WithFreshStore(async store =>
        {
            var steps = FlaggingFixOnce();
            var person = new PretendPersonSteps();
            var landing = new PretendLanding();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithPersonSteps(person)
                .WithLanding(landing)
                .Build();

            var started = await coordinator.StartAsync(Request());
            await WaitForDecide(store, started.Id);

            var answer = await coordinator.AnswerAsync(started.Id, "Stay inside the card.", DecideAnswer.ContinueWithFeedback);

            answer.ShouldNotBeNull();
            answer.Succeeded.ShouldBeTrue();

            person.Answered.ShouldHaveSingleItem().Words.ShouldBe("Stay inside the card.");

            var finished = await WaitForEnd(store, started.Id);

            finished.State.ShouldBe(RunState.Finished);

            var decideAt = finished.Steps.ToList().FindIndex(step => step.Name == "Decide");

            (finished.Steps[decideAt + 1].Name, finished.Steps[decideAt + 1].Kind).ShouldBe(("Fix", RunStepKind.Edit));
            finished.Steps[decideAt + 2].Kind.ShouldBe(RunStepKind.Review);
            landing.WasAsked.ShouldBeTrue();

            await coordinator.DiscardAsync(started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_FromAFixersFlag_ContinueWithoutResolutionSkipsToCheck()
    {
        // Continuing without resolution at a fixer-raised flag ends the loop: the review queued to
        // re-read the fix is dropped, and the run moves straight on to Check rather than running
        // that queued review.
        await WithFreshStore(async store =>
        {
            var steps = FlaggingFixOnce();
            var landing = new PretendLanding();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithLanding(landing)
                .Build();

            var started = await coordinator.StartAsync(Request());
            await WaitForDecide(store, started.Id);

            var answer = await coordinator.AnswerAsync(started.Id, "", DecideAnswer.ContinueWithoutResolution);

            answer.ShouldNotBeNull();
            answer.Succeeded.ShouldBeTrue();

            var finished = await WaitForEnd(store, started.Id);

            finished.State.ShouldBe(RunState.Finished);

            var decide = finished.Steps.Single(step => step.Name == "Decide");

            decide.Decision.ShouldBe(DecideAnswer.ContinueWithoutResolution);

            // The waiting Review that the fixer's flag left behind is gone: the next step is Check.
            var decideAt = finished.Steps.ToList().FindIndex(step => step.Name == "Decide");
            finished.Steps[decideAt + 1].Kind.ShouldBe(RunStepKind.Check);
            landing.WasAsked.ShouldBeTrue();

            await coordinator.DiscardAsync(started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_ContinueWithoutResolutionDropsTheWaitingReview_KeepsItAndEveryEarlierMove()
    {
        // The drop is a list change, never a history edit (#373): every move written before the
        // answer stays as it was, and the run keeps the dropped Review as it was when dropped.
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(FlaggingFixOnce())
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);

            var moves = store.Moves(started.Id);
            var review = waiting.Steps[waiting.Steps.ToList().FindIndex(step => step.Name == "Decide") + 1];

            (review.Kind, review.State).ShouldBe((RunStepKind.Review, RunStepState.Waiting));

            (await coordinator.AnswerAsync(started.Id, "", DecideAnswer.ContinueWithoutResolution))!.Succeeded.ShouldBeTrue();

            var finished = await WaitForEnd(store, started.Id);

            finished.State.ShouldBe(RunState.Finished);

            store.Moves(started.Id).Take(moves.Count).ShouldBe(moves);
            finished.Steps.ShouldNotContain(step => step.Id == review.Id);
            finished.DroppedSteps.ShouldHaveSingleItem().ShouldBe(review);

            await coordinator.DiscardAsync(started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_Pause_RestsTheRunWithoutCancellingIt()
    {
        // Pause is not a cancel: the run rests, still live, with its working copy and draft kept.
        await WithFreshStore(async store =>
        {
            var steps = FlaggingOnce();
            var workspaces = new PretendWorkspaces();
            var pullRequests = new PretendPullRequests();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithWorkspaces(workspaces)
                .WithPullRequests(pullRequests)
                .Build();

            var started = await coordinator.StartAsync(Request());
            await WaitForDecide(store, started.Id);

            var answer = await coordinator.AnswerAsync(started.Id, "", DecideAnswer.Pause);

            answer.ShouldNotBeNull();
            answer.Succeeded.ShouldBeTrue();

            var paused = store.Find(started.Id);

            paused.ShouldNotBeNull();
            paused.State.ShouldBe(RunState.Paused);
            State(paused, "Decide").ShouldBe(RunStepState.Paused);
            State(paused, "Land").ShouldBe(RunStepState.Waiting);
            workspaces.Released.ShouldBeEmpty();

            // A person's step has no agent to end and nothing of its own to commit.
            steps.CancelledAt.ShouldBeEmpty();

            pullRequests.Closed.ShouldBeNull();

            // A paused run is still live, so Discard refuses it until it is cancelled.
            var refused = await coordinator.DiscardAsync(started.Id);

            refused.ShouldNotBeNull();
            refused.Succeeded.ShouldBeFalse();

            await coordinator.CancelAsync(started.Id);
            await coordinator.DiscardAsync(started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_PauseThenResume_WaitsAtTheDecisionAgain()
    {
        // Resume puts the decision back to waiting, so the person can answer it as before.
        await WithFreshStore(async store =>
        {
            var steps = FlaggingOnce();
            var person = new PretendPersonSteps();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithPersonSteps(person)
                .Build();

            var started = await coordinator.StartAsync(Request());
            await WaitForDecide(store, started.Id);

            (await coordinator.AnswerAsync(started.Id, "", DecideAnswer.Pause))!.Succeeded.ShouldBeTrue();

            var resumed = await coordinator.ResumeAsync(started.Id);

            resumed.ShouldNotBeNull();
            resumed.Succeeded.ShouldBeTrue();
            State(store.Find(started.Id)!, "Decide").ShouldBe(RunStepState.Waiting);

            (await coordinator.AnswerAsync(started.Id, "Go again.", DecideAnswer.ContinueWithFeedback))!.Succeeded.ShouldBeTrue();

            await coordinator.DiscardAsync(started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_PausedRun_Refuses()
    {
        // A paused decision is not waiting, so an answer must wait for Resume rather than seal it.
        await WithFreshStore(async store =>
        {
            var person = new PretendPersonSteps();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(FlaggingOnce())
                .WithPersonSteps(person)
                .Build();

            var paused = await PausedAtADecide(coordinator, store);
            var before = store.Moves(paused.Id).Count;

            var answer = await coordinator.AnswerAsync(paused.Id, "Go on.", DecideAnswer.ContinueWithFeedback);

            answer.ShouldNotBeNull();
            answer.Succeeded.ShouldBeFalse();
            answer.Detail.ShouldContain("not waiting for a person", Case.Sensitive);
            person.Answered.ShouldBeEmpty();
            store.Moves(paused.Id).Count.ShouldBe(before);
            store.Find(paused.Id)!.State.ShouldBe(RunState.Paused);

            await Cleared(coordinator, paused.Id);
        });
    }

    [Theory]
    [InlineData(DecideAnswer.ContinueWithFeedback, StepEvent.ContinueWithFeedback, RunStepState.Succeeded, RunState.Finished)]
    [InlineData(DecideAnswer.ContinueWithoutResolution, StepEvent.ContinueWithoutResolution, RunStepState.Succeeded, RunState.Finished)]
    [InlineData(DecideAnswer.Pause, StepEvent.Pause, RunStepState.Paused, RunState.Paused)]
    public async Task AnswerAsync_DecisionRetriedAfterAPauseAndACancel_TakesEachChoice(
        DecideAnswer answer, StepEvent recorded, RunStepState to, RunState ends)
    {
        // The retried decision is the one the person left, so each choice must work from there.
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(FlaggingOnce())
                .Build();

            var (id, decideAt) = await PausedCancelledAndRetried(coordinator, store);

            (await coordinator.AnswerAsync(id, "Words.", answer))!.Succeeded.ShouldBeTrue();

            var ended = await WaitUntil(store, id, run => run.State == ends || run.State == RunState.Failed);

            ended.State.ShouldBe(ends);
            Tuples(store.Moves(id)).Where(move => move.PositionWhenWritten == decideAt).Last().ShouldBe((decideAt, RunStepState.Waiting, recorded, to));

            await Cleared(coordinator, id);
        });
    }

    [Fact]
    public async Task AnswerAsync_ContinueWithFeedbackAtACheckDecision_InsertsAFixAndACheckOfTheNextRound()
    {
        // Continue with feedback at a check decision inserts a Fix and a Check of the next round
        // after the decision, each carrying the check loop's origin and round, and copying agent and
        // model as the loop's own insertion does.
        await WithFreshStore(async store =>
        {
            var steps = Checking(
                CheckVerdict.Fail, CheckVerdict.Fail, CheckVerdict.Fail, CheckVerdict.Fail, CheckVerdict.Pass);
            var person = new PretendPersonSteps();
            var landing = new PretendLanding();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithPersonSteps(person)
                .WithLanding(landing)
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);
            var decideAt = waiting.Steps.ToList().FindIndex(step => step.Name == "Decide");

            (await coordinator.AnswerAsync(started.Id, "Keep going.", DecideAnswer.ContinueWithFeedback))!.Succeeded.ShouldBeTrue();

            var finished = await WaitForEnd(store, started.Id);

            finished.State.ShouldBe(RunState.Finished);

            var fix = finished.Steps[decideAt + 1];
            var check = finished.Steps[decideAt + 2];
            var failingCheck = waiting.Steps[decideAt - 1];
            var editBefore = waiting.Steps.Take(decideAt).Last(step => step.Kind == RunStepKind.Edit);

            (fix.Name, fix.Kind, fix.Origin, fix.Round).ShouldBe(("Fix", RunStepKind.Edit, RunStepOrigin.CheckLoop, 4));
            (fix.Agent, fix.Model).ShouldBe((editBefore.Agent, editBefore.Model));
            (check.Name, check.Kind, check.Origin, check.Round).ShouldBe(("Check", RunStepKind.Check, RunStepOrigin.CheckLoop, 4));
            (check.Agent, check.Model).ShouldBe((failingCheck.Agent, failingCheck.Model));
            person.Answered.ShouldHaveSingleItem().Words.ShouldBe("Keep going.");
            landing.WasAsked.ShouldBeTrue();

            await coordinator.DiscardAsync(started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_ContinueWithFeedbackAtACheckDecision_RestartsTheBoundCount()
    {
        // Continue with feedback grants a fresh three fixes: the run asks again after three more, at
        // a Decide of round 6, rather than at the bound it had already reached.
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(Checking(CheckVerdict.Fail))
                .Build();

            var started = await coordinator.StartAsync(Request());
            await WaitForDecide(store, started.Id);

            await coordinator.AnswerAsync(started.Id, "Go again.", DecideAnswer.ContinueWithFeedback);

            var waiting = await WaitUntil(
                store, started.Id, run => run.Steps.Count(step => step.Name == "Decide" && step.StartedAt is not null) == 2);

            var decideAt = waiting.Steps.ToList().FindLastIndex(step => step.Name == "Decide");
            var decide = waiting.Steps[decideAt];

            decide.Origin.ShouldBe(RunStepOrigin.CheckLoop);
            decide.Round.ShouldBe(6);
            waiting.State.ShouldBe(RunState.Idle);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_ContinueWithFeedbackAfterABlockedCheck_RunsOnlyTheCheckAgain()
    {
        // Continue with feedback after a blocked Check inserts the Check alone, with no Fix and the
        // decision's round, so the bound counts from the decision; the re-check then passes and the
        // run lands.
        await WithFreshStore(async store =>
        {
            var landing = new PretendLanding();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(Checking(CheckVerdict.Blocked, CheckVerdict.Pass))
                .WithLanding(landing)
                .WithWorkflows(NoReviewList())
                .Build();

            var started = await coordinator.StartAsync(Request());
            await WaitForDecide(store, started.Id);

            (await coordinator.AnswerAsync(started.Id, "The machine is fixed.", DecideAnswer.ContinueWithFeedback))!.Succeeded.ShouldBeTrue();

            var finished = await WaitForEnd(store, started.Id);

            var checks = finished.Steps.Where(step => step.Kind == RunStepKind.Check).ToList();

            finished.State.ShouldBe(RunState.Finished);
            checks.Count.ShouldBe(2);
            (checks[1].Origin, checks[1].Round).ShouldBe((RunStepOrigin.CheckLoop, 0));
            finished.Steps.ShouldNotContain(step => step.Name == "Fix");
            landing.WasAsked.ShouldBeTrue();

            await coordinator.DiscardAsync(started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_ContinueWithFeedbackAfterABlockedCheckThatThenFails_GetsThreeFixes()
    {
        // The re-check keeps the decision's round, so the bound counts from the decision: three Fixes
        // answer it before a second Decide, exactly as a Check that failed at round zero would.
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(Checking(CheckVerdict.Blocked, CheckVerdict.Fail))
                .WithWorkflows(NoReviewList())
                .Build();

            var started = await coordinator.StartAsync(Request());
            await WaitForDecide(store, started.Id);
            await coordinator.AnswerAsync(started.Id, "The machine is fixed.", DecideAnswer.ContinueWithFeedback);

            var waiting = await WaitUntil(
                store, started.Id, run => run.Steps.Count(step => step.Name == "Decide" && step.StartedAt is not null) == 2);

            waiting.Steps.Count(step => step.Name == "Fix").ShouldBe(3);
            waiting.State.ShouldBe(RunState.Idle);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_ContinueWithoutResolutionAfterABlockedCheck_Lands()
    {
        // Continue without resolution ends the loop as it is: the Decide records the answer and the
        // run walks on to Land without a passing check.
        await WithFreshStore(async store =>
        {
            var landing = new PretendLanding();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(Checking(CheckVerdict.Blocked))
                .WithLanding(landing)
                .WithWorkflows(NoReviewList())
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);
            var decideAt = waiting.Steps.ToList().FindIndex(step => step.Name == "Decide");

            (await coordinator.AnswerAsync(started.Id, "", DecideAnswer.ContinueWithoutResolution))!.Succeeded.ShouldBeTrue();

            var finished = await WaitForEnd(store, started.Id);

            finished.State.ShouldBe(RunState.Finished);
            finished.Steps[decideAt].Decision.ShouldBe(DecideAnswer.ContinueWithoutResolution);
            landing.WasAsked.ShouldBeTrue();

            await coordinator.DiscardAsync(started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_ContinueWithoutResolutionAtACheckDecision_Lands()
    {
        // Continue without resolution ends the loop as it is: the Decide records the answer, nothing
        // is inserted, and the run walks on to Land and finishes without a passing check.
        await WithFreshStore(async store =>
        {
            var landing = new PretendLanding();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(Checking(CheckVerdict.Fail))
                .WithLanding(landing)
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);
            var decideAt = waiting.Steps.ToList().FindIndex(step => step.Name == "Decide");
            var count = waiting.Steps.Count;

            (await coordinator.AnswerAsync(started.Id, "", DecideAnswer.ContinueWithoutResolution))!.Succeeded.ShouldBeTrue();

            var finished = await WaitForEnd(store, started.Id);

            finished.State.ShouldBe(RunState.Finished);
            finished.Steps[decideAt].Decision.ShouldBe(DecideAnswer.ContinueWithoutResolution);
            finished.Steps.Count.ShouldBe(count);
            landing.WasAsked.ShouldBeTrue();

            await coordinator.DiscardAsync(started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_PauseAtACheckDecision_RestsTheRunWithoutCancellingIt()
    {
        // Pause at a check decision closes nothing and tells the board nothing, as at any decision.
        await WithFreshStore(async store =>
        {
            var reporter = new PretendReporter();
            var workspaces = new PretendWorkspaces();
            var pullRequests = new PretendPullRequests();
            var events = new PretendEventHub();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(Checking(CheckVerdict.Fail))
                .WithWorkspaces(workspaces)
                .WithReporter(reporter)
                .WithEvents(events)
                .WithPullRequests(pullRequests)
                .Build();

            var started = await coordinator.StartAsync(Request());
            await WaitForDecide(store, started.Id);

            var toldBefore = reporter.Told.ToList();

            (await coordinator.AnswerAsync(started.Id, "", DecideAnswer.Pause))!.Succeeded.ShouldBeTrue();

            var paused = store.Find(started.Id)!;

            paused.State.ShouldBe(RunState.Paused);
            State(paused, "Decide").ShouldBe(RunStepState.Paused);
            pullRequests.Closed.ShouldBeNull();
            events.Closed.ShouldNotContain(started.Id);
            // The reporter is not called by a pause at all: it moves no card.
            reporter.Told.ShouldBe(toldBefore);

            // A paused run is still live, so Discard refuses it until it is cancelled.
            var refused = await coordinator.DiscardAsync(started.Id);

            refused.ShouldNotBeNull();
            refused.Succeeded.ShouldBeFalse();

            await coordinator.CancelAsync(started.Id);
            await coordinator.DiscardAsync(started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_ContinueWithFeedback_KeepsCountingRounds()
    {
        // The rounds go on counting across a decision; only the bound counts from the decision.
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(Reviewing(ReviewVerdict.Revise))
                .WithWorkflows(OneReview(maxFixes: 2))
                .WithRunOptions(Rounds(2))
                .Build();

            var started = await coordinator.StartAsync(Request());
            await WaitForDecide(store, started.Id);

            (await coordinator.AnswerAsync(started.Id, "Go again.", DecideAnswer.ContinueWithFeedback))!.Succeeded.ShouldBeTrue();

            var waiting = await WaitUntil(
                store, started.Id, run => run.Steps.Count(step => step.Name == "Decide" && step.StartedAt is not null) == 2);

            Marks(waiting).ShouldBe([
                    ("Review", W, null),
                    ("Fix", RL, 1), ("Review", RL, 1),
                    ("Fix", RL, 2), ("Review", RL, 2),
                    ("Decide", RL, 2),
                    ("Fix", RL, 3), ("Review", RL, 3),
                    ("Fix", RL, 4), ("Review", RL, 4),
                    ("Decide", RL, 4),
                    ("Check", W, null), ("Land", W, null),
                ]);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_FromAFixersFlag_ContinueWithFeedbackMarksTheNewFixAndTheWaitingReviewAsTheNextRound()
    {
        // The Review queued behind the flagging Fix is moved to the new round with the Fix inserted
        // before it; left at round 1 it would repeat the decision's round.
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(FlaggingFixOnce())
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);

            Marks(waiting).ShouldBe([
                    ("Review", W, null),
                    ("Fix", RL, 1), ("Decide", RL, 1), ("Review", RL, 1),
                    ("Check", W, null), ("Land", W, null),
                ]);

            (await coordinator.AnswerAsync(started.Id, "Stay inside the card.", DecideAnswer.ContinueWithFeedback))!.Succeeded.ShouldBeTrue();

            var finished = await WaitForEnd(store, started.Id);

            finished.State.ShouldBe(RunState.Finished);
            Marks(finished).ShouldBe([
                    ("Review", W, null),
                    ("Fix", RL, 1), ("Decide", RL, 1),
                    ("Fix", RL, 2), ("Review", RL, 2),
                    ("Check", W, null), ("Land", W, null),
                ]);

            await coordinator.DiscardAsync(started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_ContinueWithFeedbackAtAReviewDecision_RecordsTheAnswerOnTheDecision()
    {
        // The answer is stored as a word on the decision, in the same write as the steps it adds, so
        // Continue with feedback outlives the process as Continue without resolution does.
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(FlaggingOnce())
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);

            Step(waiting, "Decide").Decision.ShouldBeNull();

            (await coordinator.AnswerAsync(started.Id, "Go on.", DecideAnswer.ContinueWithFeedback))!.Succeeded.ShouldBeTrue();

            var finished = await WaitForEnd(store, started.Id);

            finished.State.ShouldBe(RunState.Finished);

            Step(finished, "Decide").Decision.ShouldBe(DecideAnswer.ContinueWithFeedback);

            await coordinator.DiscardAsync(started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_ContinueWithFeedbackAtAReviewDecision_KeepsTheReasonThenTheChoice()
    {
        // The decision's sentence is its reason; the answer adds the choice rather than replacing it,
        // so the card, the pull request and the branch all keep why it paused.
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(FlaggingOnce())
                .Build();

            var started = await coordinator.StartAsync(Request());
            await WaitForDecide(store, started.Id);

            (await coordinator.AnswerAsync(started.Id, "Go on.", DecideAnswer.ContinueWithFeedback))!.Succeeded.ShouldBeTrue();

            var finished = await WaitForEnd(store, started.Id);

            finished.State.ShouldBe(RunState.Finished);

            Step(finished, "Decide").Detail.ShouldBe("scope: Is this too broad? — Continued with feedback.");

            var pause = finished.Pauses.ShouldHaveSingleItem();
            pause.Reason.ShouldBe("scope: Is this too broad?");
            pause.Answer.ShouldBe(DecideAnswer.ContinueWithFeedback);

            await coordinator.DiscardAsync(started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_ContinueWithoutResolutionAtAReviewDecision_KeepsTheReasonThenTheChoice()
    {
        // Each choice has its own ending; neither replaces the reason.
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(FlaggingOnce())
                .Build();

            var started = await coordinator.StartAsync(Request());
            await WaitForDecide(store, started.Id);

            (await coordinator.AnswerAsync(started.Id, "", DecideAnswer.ContinueWithoutResolution))!.Succeeded.ShouldBeTrue();

            var finished = await WaitForEnd(store, started.Id);

            finished.State.ShouldBe(RunState.Finished);

            Step(finished, "Decide").Detail.ShouldBe("scope: Is this too broad? — Continued without resolution.");

            var pause = finished.Pauses.ShouldHaveSingleItem();
            pause.Reason.ShouldBe("scope: Is this too broad?");
            pause.Answer.ShouldBe(DecideAnswer.ContinueWithoutResolution);

            await coordinator.DiscardAsync(started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_AtAnOrdinaryGate_KeepsTheCarriesOnSentence()
    {
        // A workflow's own approve step has no reason to keep, so its sentence is unchanged.
        await WithFreshStore(async store =>
        {
            var person = new PretendPersonSteps();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithPersonSteps(person)
                .WithWorkflows(ApproveList())
                .Build();

            var started = await coordinator.StartAsync(Request());
            await WaitForApprove(store, started.Id);

            (await coordinator.AnswerAsync(started.Id, "Looks good."))!.Succeeded.ShouldBeTrue();

            var finished = await WaitForEnd(store, started.Id);

            finished.State.ShouldBe(RunState.Finished);

            Step(finished, "Approve").Detail.ShouldBe(PretendPersonSteps.Detail);

            await coordinator.DiscardAsync(started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_ContinueWithoutResolution_KeepsAWorkflowsSecondReview()
    {
        // Continue without resolution drops only the loop's own queued steps, and the decision
        // directly before the second Review has none: the workflow's second Review still runs
        // (#183 §4).
        await WithFreshStore(async store =>
        {
            var steps = FlaggingOnce();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithWorkflows(TwoWorkflowReviews())
                .Build();

            var started = await coordinator.StartAsync(Request());
            await WaitForDecide(store, started.Id);

            (await coordinator.AnswerAsync(started.Id, "", DecideAnswer.ContinueWithoutResolution))!.Succeeded.ShouldBeTrue();

            var finished = await WaitForEnd(store, started.Id);

            finished.State.ShouldBe(RunState.Finished);
            Marks(finished).ShouldBe([("Review", W, null), ("Decide", RL, 0), ("Review", W, null), ("Check", W, null), ("Land", W, null)]);
            Step(finished, "Decide").Decision.ShouldBe(DecideAnswer.ContinueWithoutResolution);
            steps.Ran.ToArray().ShouldBe(["Plan", "Edit", "Review", "Review", "Check"]);

            await coordinator.DiscardAsync(started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_ContinueWithFeedbackWithTwoReviewsOnTheList_InsertsAFullRound()
    {
        // A workflow Review directly after the decision is not the loop's queued Review, so Continue
        // with feedback starts a full new round after the decision rather than inserting only a Fix
        // before it (#183 §4).
        await WithFreshStore(async store =>
        {
            var landing = new PretendLanding();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(FlaggingOnce())
                .WithLanding(landing)
                .WithWorkflows(TwoWorkflowReviews())
                .Build();

            var started = await coordinator.StartAsync(Request());
            await WaitForDecide(store, started.Id);

            (await coordinator.AnswerAsync(started.Id, "Go on.", DecideAnswer.ContinueWithFeedback))!.Succeeded.ShouldBeTrue();

            var finished = await WaitForEnd(store, started.Id);

            finished.State.ShouldBe(RunState.Finished);

            var decideAt = finished.Steps.ToList().FindIndex(step => step.Name == "Decide");

            // The loop's round 1 sits between the decision and the workflow's own second Review, which
            // is still there and still a workflow step.
            finished.Steps.Select(step => (step.Name, step.Origin, step.Round)).ShouldBe([
                    ("Prepare", RunStepOrigin.Workflow, (int?)null),
                    ("Plan", RunStepOrigin.Workflow, (int?)null),
                    ("Edit", RunStepOrigin.Workflow, (int?)null),
                    ("Review", RunStepOrigin.Workflow, (int?)null),
                    ("Decide", RunStepOrigin.ReviewLoop, (int?)0),
                    ("Fix", RunStepOrigin.ReviewLoop, (int?)1),
                    ("Review", RunStepOrigin.ReviewLoop, (int?)1),
                    ("Review", RunStepOrigin.Workflow, (int?)null),
                    ("Check", RunStepOrigin.Workflow, (int?)null),
                    ("Land", RunStepOrigin.Workflow, (int?)null),
                ]);
            landing.WasAsked.ShouldBeTrue();

            await coordinator.DiscardAsync(started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_ContinueWithoutResolutionWithTwoWorkflowReviews_KeepsTheWorkflowReview()
    {
        // With two Reviews on the workflow's list, Continue without resolution drops only the loop's
        // own queued steps: the workflow's second Review is kept, so the run still reaches it
        // (#183 §4).
        await WithFreshStore(async store =>
        {
            var landing = new PretendLanding();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(FlaggingFixOnce())
                .WithLanding(landing)
                .WithWorkflows(TwoWorkflowReviews())
                .Build();

            var started = await coordinator.StartAsync(Request());
            await WaitForDecide(store, started.Id);

            (await coordinator.AnswerAsync(started.Id, "", DecideAnswer.ContinueWithoutResolution))!.Succeeded.ShouldBeTrue();

            var finished = await WaitForEnd(store, started.Id);

            finished.State.ShouldBe(RunState.Finished);

            var decideAt = finished.Steps.ToList().FindIndex(step => step.Name == "Decide");

            // The queued loop Review is gone; the workflow's own Review is next and is kept.
            (finished.Steps[decideAt + 1].Kind, finished.Steps[decideAt + 1].Origin).ShouldBe((RunStepKind.Review, RunStepOrigin.Workflow));
            landing.WasAsked.ShouldBeTrue();

            // Only the loop's own queued Review is dropped; the workflow's second Review keeps its
            // Workflow origin and no round.
            finished.Steps.Select(step => (step.Name, step.Origin, step.Round)).ShouldBe([
                    ("Prepare", RunStepOrigin.Workflow, (int?)null),
                    ("Plan", RunStepOrigin.Workflow, (int?)null),
                    ("Edit", RunStepOrigin.Workflow, (int?)null),
                    ("Review", RunStepOrigin.Workflow, (int?)null),
                    ("Fix", RunStepOrigin.ReviewLoop, (int?)1),
                    ("Decide", RunStepOrigin.ReviewLoop, (int?)1),
                    ("Review", RunStepOrigin.Workflow, (int?)null),
                    ("Check", RunStepOrigin.Workflow, (int?)null),
                    ("Land", RunStepOrigin.Workflow, (int?)null),
                ]);

            await coordinator.DiscardAsync(started.Id);
        });
    }

    public static TheoryData<DecideAnswer?> EveryChoice() => new()
    {
        (DecideAnswer?)null,
        DecideAnswer.ContinueWithFeedback,
        DecideAnswer.ContinueWithoutResolution,
        DecideAnswer.Pause,
    };

    [Theory]
    [MemberData(nameof(EveryChoice))]
    public async Task AnswerAsync_AtAWorkflowStepNamedDecide_IsAnOrdinaryAnswer(DecideAnswer? choice)
    {
        // A decision is known by its origin, not its name, so Pause sent to a workflow's own Decide
        // must not rest the run.
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithWorkflows(PlanThenApprove("Decide"))
                .Build();

            var started = await coordinator.StartAsync(Request());
            await WaitUntil(store, started.Id, run => Step(run, "Decide").StartedAt is not null);

            (await coordinator.AnswerAsync(started.Id, "Looks good.", choice))!.Succeeded.ShouldBeTrue();

            var finished = await WaitUntil(
                store, started.Id, run => run.State is RunState.Finished or RunState.Failed or RunState.Cancelled);

            finished.State.ShouldBe(RunState.Finished);
            store.Moves(started.Id).Last(move => move.PositionWhenWritten == 2).Event.ShouldBe(StepEvent.Answer);
            Step(finished, "Decide").Decision.ShouldBeNull();
            finished.Steps.Count.ShouldBe(6);

            await coordinator.DiscardAsync(started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_ContinueWithFeedbackWithNoReviewBeforeTheDecision_WalksOn()
    {
        // A decision with no review before it has no round to start. Continue with feedback says so
        // and carries on rather than throwing, which is what stranded a run at a workflow's own
        // Decide (#183 §2).
        await WithFreshStore(async store =>
        {
            var logger = new RecordingLogger<RunCoordinator>();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithWorkflows(PlanThenApprove("Approve"))
                .WithLogger(logger)
                .Build();

            var started = AtADecisionByHand(store, "Decide");

            (await coordinator.AnswerAsync(started.Id, "Go on.", DecideAnswer.ContinueWithFeedback))!.Succeeded.ShouldBeTrue();

            var finished = await WaitForEnd(store, started.Id);

            finished.State.ShouldBe(RunState.Finished);
            finished.Steps.Count.ShouldBe(6);
            logger.Entries.Where(entry => entry.Level == LogLevel.Warning).ShouldHaveSingleItem().Message.ShouldContain("no review", Case.Sensitive);

            // The loop took no change, so only the answer's own move recorded the choice.
            var pause = finished.Pauses.ShouldHaveSingleItem();
            pause.Answer.ShouldBe(DecideAnswer.ContinueWithFeedback);
            pause.Reason.ShouldNotContain(LoopRules.ContinueWithFeedbackEnding, Case.Sensitive);

            await coordinator.DiscardAsync(started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_DecisionWithAnotherName_IsStillADecision()
    {
        // A decision is recognised by its origin and never by its name.
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithWorkflows(PlanThenApprove("Approve"))
                .Build();

            var started = AtADecisionByHand(store, "Wait here");

            (await coordinator.AnswerAsync(started.Id, "Take it as it is.", DecideAnswer.ContinueWithoutResolution))!.Succeeded.ShouldBeTrue();

            var finished = await WaitForEnd(store, started.Id);

            finished.State.ShouldBe(RunState.Finished);

            store.Moves(started.Id).Last(move => move.PositionWhenWritten == 2).Event.ShouldBe(StepEvent.ContinueWithoutResolution);
            Step(finished, "Wait here").Decision.ShouldBe(DecideAnswer.ContinueWithoutResolution);

            await coordinator.DiscardAsync(started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_WaitingPersonStep_SealsTheAnswerAndCarriesOnToLand()
    {
        await WithFreshStore(async store =>
        {
            var steps = new PretendSteps(PretendSteps.Fine);
            var person = new PretendPersonSteps();
            var landing = new PretendLanding();
            var workspaces = new PretendWorkspaces();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithPersonSteps(person)
                .WithLanding(landing)
                .WithWorkspaces(workspaces)
                .WithWorkflows(ApproveList())
                .Build();

            var started = await coordinator.StartAsync(Request());

            await WaitForApprove(store, started.Id);

            var answer = await coordinator.AnswerAsync(started.Id, "Looks good.");

            answer.ShouldNotBeNull();
            answer.Succeeded.ShouldBeTrue();

            // The words reach the step that waits for them, at its own position.
            person.Answered.ShouldHaveSingleItem().ShouldBe((2, "Looks good."));

            var finished = await WaitForEnd(store, started.Id);

            finished.State.ShouldBe(RunState.Finished);

            var approve = Step(finished, "Approve");

            approve.State.ShouldBe(RunStepState.Succeeded);
            approve.Commit.ShouldBe(PretendPersonSteps.Commit);
            approve.Detail.ShouldBe(PretendPersonSteps.Detail);

            // The run carries on from the answer, through the steps after it, to landing.
            steps.Ran.ToArray().ShouldBe(["Plan", "Edit", "Check"]);
            landing.WasAsked.ShouldBeTrue();

            await coordinator.DiscardAsync(started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_RunNotWaitingAtAPerson_Refused()
    {
        await WithFreshStore(async store =>
        {
            var person = new PretendPersonSteps();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithPersonSteps(person)
                .Build();

            // The default list sits at prepare, and prepare is the tool's own step.
            var run = RunBuilder.Usual().Build();

            store.Add(run);

            var answer = await coordinator.AnswerAsync(run.Id, "Go ahead.");

            answer.ShouldNotBeNull();
            answer.Succeeded.ShouldBeFalse();
            answer.Detail.ShouldContain("not waiting", Case.Sensitive);

            // Nothing was written and the run is exactly where it was.
            person.Answered.ShouldBeEmpty();
            store.Find(run.Id)!.Steps[0].State.ShouldBe(RunStepState.Running);
        });
    }

    /// <summary>
    /// A retry puts a person's step back to waiting, where it can be answered again
    /// (<c>STEP_MOVES_SPEC.md</c> §2). The store's retry stands in for the one #74 builds.
    /// </summary>
    [Fact]
    public async Task AnswerAsync_PersonsStepRetriedAfterACancel_AnswersIt()
    {
        await WithFreshStore(async store =>
        {
            var person = new PretendPersonSteps();
            var list = ApproveList();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithPersonSteps(person)
                .WithWorkflows(list)
                .Build();

            var started = await coordinator.StartAsync(Request());
            var reached = await WaitForApprove(store, started.Id);
            var approve = reached.Steps.Select(step => step.Name).ToList().IndexOf("Approve");

            (await coordinator.CancelAsync(started.Id))!.Succeeded.ShouldBeTrue();
            store.Move(started.Id, approve, StepEvent.Retry).ShouldBeOfType<MoveResult.Moved>();

            var answer = await coordinator.AnswerAsync(started.Id, "Go ahead.");

            answer.ShouldNotBeNull();
            answer.Succeeded.ShouldBeTrue();
            Tuples(store.Moves(started.Id)).Where(move => move.PositionWhenWritten == approve).ShouldBe([
                    (approve, RunStepState.Waiting, StepEvent.Cancel, RunStepState.Cancelled),
                    (approve, RunStepState.Cancelled, StepEvent.Retry, RunStepState.Waiting),
                    (approve, RunStepState.Waiting, StepEvent.Answer, RunStepState.Succeeded),
                ]);

            await WaitUntil(store, started.Id, run => run.State is RunState.Finished);
            await coordinator.DiscardAsync(started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_NoSuchRun_ReturnsNull()
    {
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .Build();

            (await coordinator.AnswerAsync("nope", "Go ahead.")).ShouldBeNull();
        });
    }

    /// <summary>
    /// A restart ends nothing at a person's step, because nothing was lost: the run is idle and
    /// still waiting, and an answer after the restart moves it exactly as one before would have.
    /// </summary>
    [Fact]
    public async Task AnswerAsync_AfterRestart_StillAnswersTheWaitingRun()
    {
        await WithFreshStore(async store =>
        {
            var person = new PretendPersonSteps();
            var list = ApproveList();
            var beforeSteps = new PretendSteps(PretendSteps.Fine);

            using (var before = new RunCoordinatorBuilder(store)
                .WithAgentSteps(beforeSteps)
                .WithPersonSteps(person)
                .WithWorkflows(list)
                .Build())
            {
                var started = await before.StartAsync(Request());

                await WaitForApprove(store, started.Id);

                beforeSteps.Ran.ToArray().ShouldBe(["Plan"]);

                // What the tool does as it starts: the waiting step is left alone.
                await before.EndInterruptedRunsAsync();

                var stillWaiting = store.Find(started.Id)!;

                stillWaiting.State.ShouldBe(RunState.Idle);
                State(stillWaiting, "Approve").ShouldBe(RunStepState.Waiting);
            }

            // A second coordinator on the same store is what the tool looks like after a restart.
            var steps = new PretendSteps(PretendSteps.Fine);
            var landing = new PretendLanding();

            using var after = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithPersonSteps(person)
                .WithLanding(landing)
                .WithWorkflows(list)
                .Build();

            var waiting = store.All().ShouldHaveSingleItem();
            var answer = await after.AnswerAsync(waiting.Id, "Go ahead.");

            answer.ShouldNotBeNull();
            answer.Succeeded.ShouldBeTrue();

            var finished = await WaitForEnd(store, waiting.Id);

            finished.State.ShouldBe(RunState.Finished);
            steps.Ran.ToArray().ShouldBe(["Edit", "Check"]);
            landing.WasAsked.ShouldBeTrue();

            await after.DiscardAsync(waiting.Id);
        });
    }

    /// <summary>
    /// Two gates in one list: answering the first leaves the second as the current step at once,
    /// because "not succeeded" is what makes a step current — but the run has not walked to it, and
    /// an answer arriving in that moment must not seal a gate it never reached.
    /// </summary>
    [Fact]
    public async Task AnswerAsync_NextGateNotReachedYet_Refused()
    {
        await WithFreshStore(async store =>
        {
            var person = new PretendPersonSteps();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithPersonSteps(person)
                .WithWorkflows(ApproveList())
                .Build();

            var run = RunBuilder.Usual().Build() with
            {
                Steps = Workflow.NewSteps(WorkflowStepsBuilder.OfKinds(
                    RunStepKind.Prepare,
                    RunStepKind.Plan,
                    RunStepKind.Approve,
                    RunStepKind.Approve,
                    RunStepKind.Edit,
                    RunStepKind.Land)),
            };

            var answeredFirstGate = run
                .Succeeded(0, "Copied the repository and cut a branch.")
                .Succeeded(1, "Wrote a plan.")
                .Succeeded(2, "The person answered the first gate.");

            StoredRuns.AddWithMoves(store, answeredFirstGate);

            var answer = await coordinator.AnswerAsync(answeredFirstGate.Id, "Go ahead.");

            answer.ShouldNotBeNull();
            answer.Succeeded.ShouldBeFalse();
            answer.Detail.ShouldContain("not waiting", Case.Sensitive);

            // Nothing was taken, and the second gate is exactly as the walk left it: never reached.
            person.Answered.ShouldBeEmpty();
            store.Find(answeredFirstGate.Id)!.Steps[3].StartedAt.ShouldBeNull();
        });
    }

    /// <summary>
    /// A runner can still throw at that boundary — a git call that is not a refusal, a record that
    /// could not be written. The endpoint's promise is a sentence either way: the run keeps waiting
    /// and the gate is not left locked.
    /// </summary>
    [Fact]
    public async Task AnswerAsync_PersonStepThrows_RefusesAndLeavesTheRunWaiting()
    {
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithPersonSteps(new ExplodingPersonSteps())
                .WithWorkflows(ApproveList())
                .Build();

            var started = await coordinator.StartAsync(Request());

            await WaitForApprove(store, started.Id);

            var answer = await coordinator.AnswerAsync(started.Id, "Go ahead.");

            answer.ShouldNotBeNull();
            answer.Succeeded.ShouldBeFalse();
            answer.Detail.ShouldContain("still waiting", Case.Sensitive);

            var waiting = store.Find(started.Id)!;

            waiting.State.ShouldBe(RunState.Idle);
            State(waiting, "Approve").ShouldBe(RunStepState.Waiting);

            // The one-writer lock was released, so the gate can be tried again rather than staying
            // shut for good.
            var again = await coordinator.AnswerAsync(started.Id, "Go ahead.");

            again.ShouldNotBeNull();
            again.Succeeded.ShouldBeFalse();

            await Cleared(coordinator, started.Id);
        });
    }

    /// <summary>The default list with its one Review bounded at <paramref name="maxFixes"/>.</summary>
    private static ListSource OneReview(int maxFixes) => new(
    [
        new() { Kind = RunStepKind.Prepare, Name = "Prepare", Performer = RunPerformer.Tool },
        new() { Kind = RunStepKind.Plan, Name = "Plan", Performer = RunPerformer.Agent },
        new() { Kind = RunStepKind.Edit, Name = "Edit", Performer = RunPerformer.Agent },
        new() { Kind = RunStepKind.Review, Name = "Review", Performer = RunPerformer.Agent, MaxFixes = maxFixes },
        new() { Kind = RunStepKind.Check, Name = "Check", Performer = RunPerformer.Agent },
        new() { Kind = RunStepKind.Land, Name = "Land", Performer = RunPerformer.Tool },
    ]);

    /// <summary>Prepare, Plan, an Approve named <paramref name="approve"/> at position 2, Edit, Check, Land.</summary>
    private static ListSource PlanThenApprove(string approve) => new(
    [
        new() { Kind = RunStepKind.Prepare, Name = "Prepare", Performer = RunPerformer.Tool },
        new() { Kind = RunStepKind.Plan, Name = "Plan", Performer = RunPerformer.Agent },
        new() { Kind = RunStepKind.Approve, Name = approve, Performer = RunPerformer.Person },
        new() { Kind = RunStepKind.Edit, Name = "Edit", Performer = RunPerformer.Agent },
        new() { Kind = RunStepKind.Check, Name = "Check", Performer = RunPerformer.Agent },
        new() { Kind = RunStepKind.Land, Name = "Land", Performer = RunPerformer.Tool },
    ]);

    /// <summary>
    /// A stored run walked to a review loop's decision at position 2, reached and unanswered, so a
    /// test can answer it through the coordinator.
    /// </summary>
    private static Run AtADecisionByHand(SqliteRunStore store, string name)
    {
        var steps = Workflow.NewSteps(
        [
            new() { Kind = RunStepKind.Prepare, Name = "Prepare", Performer = RunPerformer.Tool },
            new() { Kind = RunStepKind.Plan, Name = "Plan", Performer = RunPerformer.Agent },
            new() { Kind = RunStepKind.Approve, Name = name, Performer = RunPerformer.Person },
            new() { Kind = RunStepKind.Edit, Name = "Edit", Performer = RunPerformer.Agent },
            new() { Kind = RunStepKind.Check, Name = "Check", Performer = RunPerformer.Agent },
            new() { Kind = RunStepKind.Land, Name = "Land", Performer = RunPerformer.Tool },
        ])
        .Select(step => step.Kind == RunStepKind.Approve
            ? step with { Origin = RunStepOrigin.ReviewLoop, Round = 0 }
            : step)
        .ToList();

        var run = RunBuilder.Usual().Build() with
        {
            Directory = @"C:\work\a3f21b9c",
            Branch = "run/31-the-agent-steps-aaaaaaaa",
            BaseBranch = "main",
            BaseCommit = PretendCommits.Head,
            Steps = steps,
        };

        var stored = StoredRuns.AddWithMoves(
            store, run.Succeeded(0, "Copied the repository and cut a branch.").Succeeded(1, "Wrote a plan."));

        store.Update(stored.Id, current => current.Waiting(2, DateTimeOffset.UtcNow));

        return store.Find(stored.Id)!;
    }

    [Fact]
    public async Task AnswerAsync_AnsweredGate_RefreshesTheDraftDescription()
    {
        await WithFreshStore(async store =>
        {
            var pullRequests = new PretendPullRequests();
            var person = new PretendPersonSteps();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithPersonSteps(person)
                .WithWorkflows(ApproveList())
                .WithPullRequests(pullRequests)
                .Build();

            var started = await coordinator.StartAsync(Request());

            await WaitForApprove(store, started.Id);

            var answer = await coordinator.AnswerAsync(started.Id, "Looks good.");

            answer!.Succeeded.ShouldBeTrue();

            var finished = await WaitForEnd(store, started.Id);

            finished.State.ShouldBe(RunState.Finished);

            // The answer is a step that wrote a commit, so the draft's account is rebuilt from it,
            // then from each step the run carried on with — the edit and the check — and once more
            // after landing, from the finished run.
            await Eventually(() => pullRequests.Updated.Count >= 4);

            pullRequests.Updated.Count.ShouldBe(4);

            pullRequests.Updated[0].Body.ShouldContain("The person answered", Case.Sensitive);

            await coordinator.DiscardAsync(started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_DraftRebuildIsSlow_DoesNotHoldTheAnswerOpen()
    {
        await WithFreshStore(async store =>
        {
            // A GitHub that takes the draft's rebuild slowly, so what waits on it is visible.
            var slow = new TaskCompletionSource();
            var pullRequests = new PretendPullRequests { WhenUpdated = () => slow.Task };
            var person = new PretendPersonSteps();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithPersonSteps(person)
                .WithWorkflows(ApproveList())
                .WithPullRequests(pullRequests)
                .Build();

            var started = await coordinator.StartAsync(Request());

            await WaitForApprove(store, started.Id);

            // The answer comes back while GitHub is still being waited on: the rebuild, and the
            // agent steps after it, happen after the person's request is over.
            var answer = await coordinator.AnswerAsync(started.Id, "Looks good.")
                .WaitAsync(TimeSpan.FromSeconds(5));

            answer!.Succeeded.ShouldBeTrue();

            // Once GitHub answers, the run carries on, and the answer's own rebuild is the first
            // thing the description is asked for.
            slow.SetResult();

            var finished = await WaitForEnd(store, started.Id);

            finished.State.ShouldBe(RunState.Finished);
            pullRequests.Updated[0].Body.ShouldContain("The person answered", Case.Sensitive);

            await coordinator.DiscardAsync(started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_BriefThrowsBeforeTheNextPersonsStep_RecordsFailFromWaitingOnIt()
    {
        // B2 at a gate: a pass after an answer begins by building the brief, and when the step it
        // was about to take is a person's, that step is the one charged.
        await WithFreshStore(async store =>
        {
            var built = 0;
            var events = new PretendEventHub();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithWorkflows(new ListSource(WorkflowStepsBuilder.OfKinds(
                    RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Approve, RunStepKind.Approve,
                    RunStepKind.Edit, RunStepKind.Land)))
                .WithEvents(events)
                .WithBriefs(new ThrowingBriefs(() =>
                {
                    if (Interlocked.Increment(ref built) > 1)
                    {
                        throw new InvalidOperationException("The brief went wrong.");
                    }
                }))
                .Build();

            var started = await coordinator.StartAsync(Request());
            await WaitUntil(store, started.Id, run => run.Steps[2].StartedAt is not null);

            (await coordinator.AnswerAsync(started.Id, "Go ahead."))!.Succeeded.ShouldBeTrue();

            var failed = await WaitUntil(store, started.Id, run => events.Closed.Contains(run.Id));

            failed.State.ShouldBe(RunState.Failed);
            failed.Steps[3].State.ShouldBe(RunStepState.Failed);
            failed.Steps[3].Detail.ShouldBe("The card could not be read: The brief went wrong. The draft pull request was closed.");
            Tuples(store.Moves(started.Id)).Where(move => move.PositionWhenWritten == 3).ShouldBe([(3, RunStepState.Waiting, StepEvent.Fail, RunStepState.Failed)]);
            store.Moves(started.Id).ShouldNotContain(move => move.PositionWhenWritten > 3);
        });
    }

    [Fact]
    public async Task AnswerAsync_AfterTheRestartClosedTheTranscript_ReopensItBeforeTheNextPass()
    {
        // A restart closes every transcript and a closed one drops what is published, so an answer
        // reopens it first.
        await WithFreshStore(async store =>
        {
            var hub = new PretendEventHub();
            var raised = false;
            var reopenedWhenTheFixRan = -1;

            var steps = new PretendSteps(step =>
            {
                if (step == "Fix")
                {
                    reopenedWhenTheFixRan = hub.Reopened.Count;
                }

                if (step != "Review")
                {
                    return PretendSteps.Fine(step);
                }

                if (!raised)
                {
                    raised = true;

                    return PretendSteps.Fine(step) with
                    {
                        Verdict = ReviewVerdict.Revise,
                        Flag = new Flag { Category = "scope", Question = "Is this too broad?" },
                    };
                }

                return PretendSteps.Fine(step) with { Verdict = ReviewVerdict.Pass };
            });

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithEvents(hub)
                .Build();

            var started = await coordinator.StartAsync(Request());
            await WaitForDecide(store, started.Id);

            // What the tool does as it starts: every transcript is closed, this run's included.
            await coordinator.EndInterruptedRunsAsync();

            hub.Closed.ShouldContain(started.Id);
            hub.Reopened.ShouldNotContain(started.Id);

            (await coordinator.AnswerAsync(started.Id, "Go again.", DecideAnswer.ContinueWithFeedback))!.Succeeded.ShouldBeTrue();

            var finished = await WaitForEnd(store, started.Id);

            finished.State.ShouldBe(RunState.Finished);
            hub.Reopened.ShouldContain(started.Id);

            // Reopened before the Fix the answer asked for ran, not after it.
            reopenedWhenTheFixRan.ShouldBe(1);

            await coordinator.DiscardAsync(started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_WaitingAtAnApprove_RecordsAnswer()
    {
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithWorkflows(ApproveList())
                .Build();

            var started = await coordinator.StartAsync(Request());
            await WaitForApprove(store, started.Id);

            (await coordinator.AnswerAsync(started.Id, "Looks good."))!.Succeeded.ShouldBeTrue();

            await WaitUntil(store, started.Id, run => run.State is RunState.Finished);

            var move = store.Moves(started.Id).Single(move => move.PositionWhenWritten == 2);

            (move.FromState, move.Event, move.ToState).ShouldBe((RunStepState.Waiting, StepEvent.Answer, RunStepState.Succeeded));

            // The answer's own commit is where it ended.
            move.BranchCommit.ShouldBe(PretendPersonSteps.Commit);

            await coordinator.DiscardAsync(started.Id);
        });
    }

    [Theory]
    [InlineData(DecideAnswer.ContinueWithFeedback, StepEvent.ContinueWithFeedback, RunStepState.Succeeded)]
    [InlineData(DecideAnswer.ContinueWithoutResolution, StepEvent.ContinueWithoutResolution, RunStepState.Succeeded)]
    [InlineData(DecideAnswer.Pause, StepEvent.Pause, RunStepState.Paused)]
    public async Task AnswerAsync_AtADecide_RecordsTheAnswerItself(DecideAnswer answer, StepEvent recorded, RunStepState to)
    {
        // A decision's move names the answer, so the choice outlives the process (ADR-009 §5).
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(FlaggingOnce())
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);
            var decideAt = waiting.Steps.ToList().FindIndex(step => step.Name == "Decide");

            (await coordinator.AnswerAsync(started.Id, "Words.", answer))!.Succeeded.ShouldBeTrue();

            await WaitUntil(store, started.Id, run => run.State is RunState.Finished or RunState.Cancelled or RunState.Paused);

            Tuples(store.Moves(started.Id)).Where(move => move.PositionWhenWritten == decideAt).ShouldBe([(decideAt, RunStepState.Waiting, recorded, to)]);

            await coordinator.CancelAsync(started.Id);
            await coordinator.DiscardAsync(started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_DecisionWithoutAChoice_RefusesAndKeepsWaiting()
    {
        // A decision's move names its choice, so words alone there are refused rather than recorded
        // as an answer that carries the loop neither on nor out.
        await WithFreshStore(async store =>
        {
            var person = new PretendPersonSteps();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(FlaggingOnce())
                .WithPersonSteps(person)
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);
            var decideAt = waiting.Steps.ToList().FindIndex(step => step.Name == "Decide");

            var answer = await coordinator.AnswerAsync(started.Id, "Words.");

            answer.ShouldNotBeNull();
            answer.Succeeded.ShouldBeFalse();
            answer.Detail.ShouldContain("This run is at a decision: choose continue with feedback, continue without resolution or pause.", Case.Sensitive);

            person.Answered.ShouldBeEmpty();
            store.Find(started.Id)!.Steps[decideAt].State.ShouldBe(RunStepState.Waiting);
            store.Moves(started.Id).ShouldNotContain(move => move.PositionWhenWritten == decideAt);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_LimitReached_CarriesOnAnyway()
    {
        // An answer is a person's own action, so it never queues behind another run: both runs are
        // answered and carry on even though two places are held under a limit of one.
        await WithFreshStore(async store =>
        {
            var options = Limit(2);
            var steps = new HeldSteps("Edit");

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithRunOptions(options)
                .WithWorkflows(ApproveList())
                .Build();

            var first = await coordinator.StartAsync(Request());
            await WaitForApprove(store, first.Id);

            var second = await coordinator.StartAsync(Request());
            await WaitForApprove(store, second.Id);

            // Lowered beneath the two places already held: it must not make an answer wait.
            options.Set(new RunOptions { RunsAtOnce = 1 });

            // The first run carries on into Edit, where the test holds it, and holds its place.
            var firstAnswer = await coordinator.AnswerAsync(first.Id, "Go ahead.");

            firstAnswer.ShouldNotBeNull();
            firstAnswer.Succeeded.ShouldBeTrue();

            await steps.Holding.WaitAsync(TimeSpan.FromSeconds(10));

            var secondAnswer = await coordinator.AnswerAsync(second.Id, "Go ahead.");

            secondAnswer.ShouldNotBeNull();
            secondAnswer.Succeeded.ShouldBeTrue();

            var finished = await WaitForEnd(store, second.Id);

            finished.State.ShouldBe(RunState.Finished);
            store.Find(first.Id)!.State.ShouldBe(RunState.Working);

            steps.Release();
            await EndedAndDiscarded(coordinator, store, first.Id, second.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_BeforeTheLastPassHasUnwound_StillHoldsOnePlace()
    {
        // The pass that reached the gate is held just after recording it, the answer launches the next
        // pass, and only then does the old one finish. The old pass ending must not make the run look
        // as if it had ended, or the waiting run would start over the limit of one.
        await WithFreshStore(async store =>
        {
            var pausing = new PausingStore(
                store, run => run.Steps.Any(step => step.Kind == RunStepKind.Approve && step.StartedAt is not null));
            var steps = new HeldSteps("Edit");

            using var coordinator = new RunCoordinatorBuilder(pausing)
                .WithAgentSteps(steps)
                .WithWorkflows(ApproveList())
                .WithRunOptions(Limit(1))
                .Build();

            var first = await coordinator.StartAsync(Request());
            await pausing.Paused.WaitAsync(TimeSpan.FromSeconds(10));

            var second = await coordinator.StartAsync(Request());

            store.Find(second.Id)!.State.ShouldBe(RunState.Queued);

            var answer = await coordinator.AnswerAsync(first.Id, "Go ahead.");

            answer.ShouldNotBeNull();
            answer.Succeeded.ShouldBeTrue();

            await steps.Holding.WaitAsync(TimeSpan.FromSeconds(10));

            pausing.Carry();
            await Task.Delay(200);

            coordinator.Queue().Working.ShouldBe(1);
            store.Find(second.Id)!.State.ShouldBe(RunState.Queued);

            steps.Release();
            await WaitForEnd(store, first.Id);
            await WaitForApprove(store, second.Id);

            await coordinator.DiscardAsync(first.Id);
            await Cleared(coordinator, second.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_ContinueWithFeedbackAtALandDecision_InsertsOneResolveOfTheNextRound()
    {
        // Continue with feedback at a Land decision inserts one Resolve of the next round directly
        // after the Decide, and the count starts again, so the person gets a full new bound.
        await WithFreshStore(async store =>
        {
            // Each trial names new files, so neither Decide is the repeat rule's.
            var baseMerge = new PretendBaseMerge(
                ["README.md"], ["one.txt"], ["two.txt"], ["three.txt"], ["four.txt"], ["five.txt"], ["six.txt"]);
            var person = new PretendPersonSteps();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithPersonSteps(person)
                .WithBaseMerge(baseMerge)
                .Build();

            var started = await coordinator.StartAsync(Request());

            await WaitForDecide(store, started.Id);

            (await coordinator.AnswerAsync(started.Id, "Go again.", DecideAnswer.ContinueWithFeedback))!.Succeeded.ShouldBeTrue();

            var continued = await WaitUntil(
                store, started.Id, run => run.Steps.Count(step => step.Name == "Decide" && step.StartedAt is not null) == 2);

            var firstDecideAt = continued.Steps.ToList().FindIndex(step => step.Name == "Decide");
            var resolve = continued.Steps[firstDecideAt + 1];

            (resolve.Name, resolve.Kind, resolve.Origin, resolve.Round).ShouldBe(("Resolve", RunStepKind.Edit, RunStepOrigin.LandLoop, 4));
            person.Answered.ShouldHaveSingleItem().Words.ShouldBe("Go again.");
            continued.Steps.Last(step => step.Name == "Decide").Detail.ShouldContain("three rounds of resolving it");

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_ContinueWithoutResolutionAtALandDecision_LandsWithoutATrial()
    {
        // Continue without resolution lands the branch as it is: the Decide records the answer, and
        // Land runs without trying the base merge again, because the conflict is resolved on GitHub.
        await WithFreshStore(async store =>
        {
            var landing = new PretendLanding();
            var baseMerge = new PretendBaseMerge(["README.md"]);

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithLanding(landing)
                .WithBaseMerge(baseMerge)
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);
            var trials = baseMerge.Trials;

            (await coordinator.AnswerAsync(started.Id, "", DecideAnswer.ContinueWithoutResolution))!.Succeeded.ShouldBeTrue();

            var finished = await WaitForEnd(store, started.Id);

            finished.State.ShouldBe(RunState.Finished);
            landing.WasAsked.ShouldBeTrue();
            baseMerge.Trials.ShouldBe(trials);

            var decide = finished.Steps.Single(step => step.Name == "Decide");

            decide.Decision.ShouldBe(DecideAnswer.ContinueWithoutResolution);

            await coordinator.DiscardAsync(started.Id);
        });
    }

    /// <summary>
    /// Steps whose first Fix raises a flag while the first Review hands back a REVISE that starts the
    /// loop, so a test can watch the loop stop on the fixer rather than the reviewer, then answer.
    /// Every later Review passes and every later Fix just goes fine.
    /// </summary>
    private static PretendSteps FlaggingFixOnce()
    {
        var reviews = 0;
        var fixes = 0;

        return new PretendSteps(step => step switch
        {
            "Review" => PretendSteps.Fine(step) with
            {
                Verdict = reviews++ == 0 ? ReviewVerdict.Revise : ReviewVerdict.Pass,
            },
            "Fix" when ++fixes == 1 => PretendSteps.Fine(step) with
            {
                Flag = new Flag { Category = "scope", Question = "Is this too broad?" },
            },
            _ => PretendSteps.Fine(step),
        });
    }
}
