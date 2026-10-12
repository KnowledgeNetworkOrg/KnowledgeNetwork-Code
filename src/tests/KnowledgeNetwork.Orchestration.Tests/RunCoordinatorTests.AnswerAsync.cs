using System.Collections.Concurrent;
using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.GitHub;
using KnowledgeNetwork.Orchestration.Power;
using KnowledgeNetwork.Orchestration.Processes;
using KnowledgeNetwork.Orchestration.Runs;
using KnowledgeNetwork.Orchestration.Workspaces;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace KnowledgeNetwork.Orchestration.Tests;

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

            using var coordinator = Coordinated(
                store, steps, person, landing, new PretendWorkspaces(), new DefaultWorkflowSource());

            var started = await coordinator.StartAsync(Request());
            await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide" && step.StartedAt is not null));

            var answer = await coordinator.AnswerAsync(started.Id, "Stay inside the card.", DecideAnswer.ContinueWithFeedback);

            Assert.NotNull(answer);
            Assert.True(answer.Succeeded);

            // The words reach the Decide step at its own position.
            var answered = Assert.Single(person.Answered);
            Assert.Equal("Stay inside the card.", answered.Words);

            var finished = await WaitUntil(
                store, started.Id, run => run.State is RunState.Finished or RunState.Failed);

            Assert.Equal(RunState.Finished, finished.State);

            // A Fix and a Review follow the Decide, and the run ends cleanly.
            var decideAt = finished.Steps.ToList().FindIndex(step => step.Name == "Decide");

            Assert.Equal(("Fix", RunStepKind.Edit), (finished.Steps[decideAt + 1].Name, finished.Steps[decideAt + 1].Kind));
            Assert.Equal(RunStepKind.Review, finished.Steps[decideAt + 2].Kind);
            Assert.True(landing.WasAsked);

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

            using var coordinator = Coordinated(
                store, steps, person, new PretendLanding(), new PretendWorkspaces(),
                new ListSource(
                [
                    new() { Kind = RunStepKind.Prepare, Name = "Prepare", Performer = RunPerformer.Tool },
                    new() { Kind = RunStepKind.Plan, Name = "Plan", Performer = RunPerformer.Agent },
                    new() { Kind = RunStepKind.Edit, Name = "Edit", Performer = RunPerformer.Agent },
                    new() { Kind = RunStepKind.Review, Name = "Review", Performer = RunPerformer.Agent, MaxFixes = 2 },
                    new() { Kind = RunStepKind.Check, Name = "Check", Performer = RunPerformer.Agent },
                    new() { Kind = RunStepKind.Land, Name = "Land", Performer = RunPerformer.Tool },
                ]));

            var started = await coordinator.StartAsync(Request());
            await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide" && step.StartedAt is not null));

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

            Assert.Equal(2, fixes);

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

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), landing,
                new PretendWorkspaces(), new DefaultWorkflowSource());

            var started = await coordinator.StartAsync(Request());
            await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide" && step.StartedAt is not null));

            var answer = await coordinator.AnswerAsync(started.Id, "", DecideAnswer.ContinueWithoutResolution);

            Assert.NotNull(answer);
            Assert.True(answer.Succeeded);

            var finished = await WaitUntil(
                store, started.Id, run => run.State is RunState.Finished or RunState.Failed);

            Assert.Equal(RunState.Finished, finished.State);

            var decide = finished.Steps.Single(step => step.Name == "Decide");

            Assert.Equal(DecideAnswer.ContinueWithoutResolution, decide.Decision);
            Assert.True(landing.WasAsked);

            // No Fix or Review was inserted after the decision: the next step is straight to Check.
            var decideAt = finished.Steps.ToList().FindIndex(step => step.Name == "Decide");
            Assert.Equal(RunStepKind.Check, finished.Steps[decideAt + 1].Kind);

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

            using var coordinator = Coordinated(
                store, steps, person, landing, new PretendWorkspaces(), new DefaultWorkflowSource());

            var started = await coordinator.StartAsync(Request());
            await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide" && step.StartedAt is not null));

            var answer = await coordinator.AnswerAsync(started.Id, "Stay inside the card.", DecideAnswer.ContinueWithFeedback);

            Assert.NotNull(answer);
            Assert.True(answer.Succeeded);

            Assert.Equal("Stay inside the card.", Assert.Single(person.Answered).Words);

            var finished = await WaitUntil(
                store, started.Id, run => run.State is RunState.Finished or RunState.Failed);

            Assert.Equal(RunState.Finished, finished.State);

            var decideAt = finished.Steps.ToList().FindIndex(step => step.Name == "Decide");

            Assert.Equal(("Fix", RunStepKind.Edit), (finished.Steps[decideAt + 1].Name, finished.Steps[decideAt + 1].Kind));
            Assert.Equal(RunStepKind.Review, finished.Steps[decideAt + 2].Kind);
            Assert.True(landing.WasAsked);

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

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), landing,
                new PretendWorkspaces(), new DefaultWorkflowSource());

            var started = await coordinator.StartAsync(Request());
            await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide" && step.StartedAt is not null));

            var answer = await coordinator.AnswerAsync(started.Id, "", DecideAnswer.ContinueWithoutResolution);

            Assert.NotNull(answer);
            Assert.True(answer.Succeeded);

            var finished = await WaitUntil(
                store, started.Id, run => run.State is RunState.Finished or RunState.Failed);

            Assert.Equal(RunState.Finished, finished.State);

            var decide = finished.Steps.Single(step => step.Name == "Decide");

            Assert.Equal(DecideAnswer.ContinueWithoutResolution, decide.Decision);

            // The waiting Review that the fixer's flag left behind is gone: the next step is Check.
            var decideAt = finished.Steps.ToList().FindIndex(step => step.Name == "Decide");
            Assert.Equal(RunStepKind.Check, finished.Steps[decideAt + 1].Kind);
            Assert.True(landing.WasAsked);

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
            using var coordinator = Coordinated(
                store, FlaggingFixOnce(), new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), new DefaultWorkflowSource());

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitUntil(
                store, started.Id, run => run.Steps.Any(step => step.Name == "Decide" && step.StartedAt is not null));

            var moves = store.Moves(started.Id);
            var review = waiting.Steps[waiting.Steps.ToList().FindIndex(step => step.Name == "Decide") + 1];

            Assert.Equal((RunStepKind.Review, RunStepState.Waiting), (review.Kind, review.State));

            Assert.True((await coordinator.AnswerAsync(started.Id, "", DecideAnswer.ContinueWithoutResolution))!.Succeeded);

            var finished = await WaitUntil(
                store, started.Id, run => run.State is RunState.Finished or RunState.Failed);

            Assert.Equal(moves, store.Moves(started.Id).Take(moves.Count));
            Assert.DoesNotContain(finished.Steps, step => step.Id == review.Id);
            Assert.Equal(review, Assert.Single(finished.DroppedSteps));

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

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), new PretendLanding(),
                workspaces, new DefaultWorkflowSource(), pullRequests: pullRequests);

            var started = await coordinator.StartAsync(Request());
            await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide" && step.StartedAt is not null));

            var answer = await coordinator.AnswerAsync(started.Id, "", DecideAnswer.Pause);

            Assert.NotNull(answer);
            Assert.True(answer.Succeeded);

            var paused = store.Find(started.Id);

            Assert.NotNull(paused);
            Assert.Equal(RunState.Paused, paused.State);
            Assert.Equal(RunStepState.Paused, State(paused, "Decide"));
            Assert.Equal(RunStepState.Waiting, State(paused, "Land"));
            Assert.Empty(workspaces.Released);

            // A person's step has no agent to end and nothing of its own to commit.
            Assert.Empty(steps.CancelledAt);

            Assert.Null(pullRequests.Closed);

            // A paused run is still live, so Discard refuses it until it is cancelled.
            var refused = await coordinator.DiscardAsync(started.Id);

            Assert.NotNull(refused);
            Assert.False(refused.Succeeded);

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

            using var coordinator = Coordinated(
                store, steps, person, new PretendLanding(), new PretendWorkspaces(), new DefaultWorkflowSource());

            var started = await coordinator.StartAsync(Request());
            await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide" && step.StartedAt is not null));

            Assert.True((await coordinator.AnswerAsync(started.Id, "", DecideAnswer.Pause))!.Succeeded);

            var resumed = await coordinator.ResumeAsync(started.Id);

            Assert.NotNull(resumed);
            Assert.True(resumed.Succeeded);
            Assert.Equal(RunStepState.Waiting, State(store.Find(started.Id)!, "Decide"));

            Assert.True((await coordinator.AnswerAsync(started.Id, "Go again.", DecideAnswer.ContinueWithFeedback))!.Succeeded);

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

            using var coordinator = Coordinated(
                store, FlaggingOnce(), person, new PretendLanding(),
                new PretendWorkspaces(), new DefaultWorkflowSource());

            var paused = await PausedAtADecide(coordinator, store);
            var before = store.Moves(paused.Id).Count;

            var answer = await coordinator.AnswerAsync(paused.Id, "Go on.", DecideAnswer.ContinueWithFeedback);

            Assert.NotNull(answer);
            Assert.False(answer.Succeeded);
            Assert.Contains("not waiting for a person", answer.Detail);
            Assert.Empty(person.Answered);
            Assert.Equal(before, store.Moves(paused.Id).Count);
            Assert.Equal(RunState.Paused, store.Find(paused.Id)!.State);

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
            using var coordinator = Coordinated(
                store, FlaggingOnce(), new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), new DefaultWorkflowSource());

            var (id, decideAt) = await PausedCancelledAndRetried(coordinator, store);

            Assert.True((await coordinator.AnswerAsync(id, "Words.", answer))!.Succeeded);

            var ended = await WaitUntil(store, id, run => run.State == ends || run.State == RunState.Failed);

            Assert.Equal(ends, ended.State);
            Assert.Equal(
                (decideAt, RunStepState.Waiting, recorded, to),
                Tuples(store.Moves(id)).Where(move => move.PositionWhenWritten == decideAt).Last());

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

            using var coordinator = Coordinated(
                store, steps, person, landing, new PretendWorkspaces(), new DefaultWorkflowSource());

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide" && step.StartedAt is not null));
            var decideAt = waiting.Steps.ToList().FindIndex(step => step.Name == "Decide");

            Assert.True((await coordinator.AnswerAsync(started.Id, "Keep going.", DecideAnswer.ContinueWithFeedback))!.Succeeded);

            var finished = await WaitUntil(store, started.Id, run => run.State is RunState.Finished or RunState.Failed);

            Assert.Equal(RunState.Finished, finished.State);

            var fix = finished.Steps[decideAt + 1];
            var check = finished.Steps[decideAt + 2];
            var failingCheck = waiting.Steps[decideAt - 1];
            var editBefore = waiting.Steps.Take(decideAt).Last(step => step.Kind == RunStepKind.Edit);

            Assert.Equal(("Fix", RunStepKind.Edit, RunStepOrigin.CheckLoop, 4), (fix.Name, fix.Kind, fix.Origin, fix.Round));
            Assert.Equal((editBefore.Agent, editBefore.Model), (fix.Agent, fix.Model));
            Assert.Equal(
                ("Check", RunStepKind.Check, RunStepOrigin.CheckLoop, 4),
                (check.Name, check.Kind, check.Origin, check.Round));
            Assert.Equal((failingCheck.Agent, failingCheck.Model), (check.Agent, check.Model));
            Assert.Equal("Keep going.", Assert.Single(person.Answered).Words);
            Assert.True(landing.WasAsked);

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
            using var coordinator = Coordinated(
                store, Checking(CheckVerdict.Fail), new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), new DefaultWorkflowSource());

            var started = await coordinator.StartAsync(Request());
            await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide" && step.StartedAt is not null));

            await coordinator.AnswerAsync(started.Id, "Go again.", DecideAnswer.ContinueWithFeedback);

            var waiting = await WaitUntil(
                store, started.Id, run => run.Steps.Count(step => step.Name == "Decide" && step.StartedAt is not null) == 2);

            var decideAt = waiting.Steps.ToList().FindLastIndex(step => step.Name == "Decide");
            var decide = waiting.Steps[decideAt];

            Assert.Equal(RunStepOrigin.CheckLoop, decide.Origin);
            Assert.Equal(6, decide.Round);
            Assert.Equal(RunState.Idle, waiting.State);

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

            using var coordinator = Coordinated(
                store, Checking(CheckVerdict.Blocked, CheckVerdict.Pass), new PretendPersonSteps(), landing,
                new PretendWorkspaces(), NoReviewList());

            var started = await coordinator.StartAsync(Request());
            await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide" && step.StartedAt is not null));

            Assert.True((await coordinator.AnswerAsync(started.Id, "The machine is fixed.", DecideAnswer.ContinueWithFeedback))!.Succeeded);

            var finished = await WaitUntil(store, started.Id, run => run.State is RunState.Finished or RunState.Failed);

            var checks = finished.Steps.Where(step => step.Kind == RunStepKind.Check).ToList();

            Assert.Equal(RunState.Finished, finished.State);
            Assert.Equal(2, checks.Count);
            Assert.Equal((RunStepOrigin.CheckLoop, 0), (checks[1].Origin, checks[1].Round));
            Assert.DoesNotContain(finished.Steps, step => step.Name == "Fix");
            Assert.True(landing.WasAsked);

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
            using var coordinator = Coordinated(
                store, Checking(CheckVerdict.Blocked, CheckVerdict.Fail), new PretendPersonSteps(),
                new PretendLanding(), new PretendWorkspaces(), NoReviewList());

            var started = await coordinator.StartAsync(Request());
            await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide" && step.StartedAt is not null));
            await coordinator.AnswerAsync(started.Id, "The machine is fixed.", DecideAnswer.ContinueWithFeedback);

            var waiting = await WaitUntil(
                store, started.Id, run => run.Steps.Count(step => step.Name == "Decide" && step.StartedAt is not null) == 2);

            Assert.Equal(3, waiting.Steps.Count(step => step.Name == "Fix"));
            Assert.Equal(RunState.Idle, waiting.State);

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

            using var coordinator = Coordinated(
                store, Checking(CheckVerdict.Blocked), new PretendPersonSteps(), landing,
                new PretendWorkspaces(), NoReviewList());

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide" && step.StartedAt is not null));
            var decideAt = waiting.Steps.ToList().FindIndex(step => step.Name == "Decide");

            Assert.True((await coordinator.AnswerAsync(started.Id, "", DecideAnswer.ContinueWithoutResolution))!.Succeeded);

            var finished = await WaitUntil(store, started.Id, run => run.State is RunState.Finished or RunState.Failed);

            Assert.Equal(RunState.Finished, finished.State);
            Assert.Equal(DecideAnswer.ContinueWithoutResolution, finished.Steps[decideAt].Decision);
            Assert.True(landing.WasAsked);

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

            using var coordinator = Coordinated(
                store, Checking(CheckVerdict.Fail), new PretendPersonSteps(), landing,
                new PretendWorkspaces(), new DefaultWorkflowSource());

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide" && step.StartedAt is not null));
            var decideAt = waiting.Steps.ToList().FindIndex(step => step.Name == "Decide");
            var count = waiting.Steps.Count;

            Assert.True((await coordinator.AnswerAsync(started.Id, "", DecideAnswer.ContinueWithoutResolution))!.Succeeded);

            var finished = await WaitUntil(store, started.Id, run => run.State is RunState.Finished or RunState.Failed);

            Assert.Equal(RunState.Finished, finished.State);
            Assert.Equal(DecideAnswer.ContinueWithoutResolution, finished.Steps[decideAt].Decision);
            Assert.Equal(count, finished.Steps.Count);
            Assert.True(landing.WasAsked);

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

            using var coordinator = Coordinated(
                store, Checking(CheckVerdict.Fail), new PretendPersonSteps(), new PretendLanding(),
                workspaces, new DefaultWorkflowSource(),
                reporter: reporter, events: events, pullRequests: pullRequests);

            var started = await coordinator.StartAsync(Request());
            await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide" && step.StartedAt is not null));

            var toldBefore = reporter.Told.ToList();

            Assert.True((await coordinator.AnswerAsync(started.Id, "", DecideAnswer.Pause))!.Succeeded);

            var paused = store.Find(started.Id)!;

            Assert.Equal(RunState.Paused, paused.State);
            Assert.Equal(RunStepState.Paused, State(paused, "Decide"));
            Assert.Null(pullRequests.Closed);
            Assert.DoesNotContain(started.Id, events.Closed);
            // The reporter is not called by a pause at all: it moves no card.
            Assert.Equal(toldBefore, reporter.Told);

            // A paused run is still live, so Discard refuses it until it is cancelled.
            var refused = await coordinator.DiscardAsync(started.Id);

            Assert.NotNull(refused);
            Assert.False(refused.Succeeded);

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
            using var coordinator = Coordinated(
                store, Reviewing(ReviewVerdict.Revise), new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), OneReview(maxFixes: 2));

            var started = await coordinator.StartAsync(Request());
            await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide" && step.StartedAt is not null));

            Assert.True((await coordinator.AnswerAsync(started.Id, "Go again.", DecideAnswer.ContinueWithFeedback))!.Succeeded);

            var waiting = await WaitUntil(
                store, started.Id, run => run.Steps.Count(step => step.Name == "Decide" && step.StartedAt is not null) == 2);

            Assert.Equal(
                [
                    ("Review", W, null),
                    ("Fix", RL, 1), ("Review", RL, 1),
                    ("Fix", RL, 2), ("Review", RL, 2),
                    ("Decide", RL, 2),
                    ("Fix", RL, 3), ("Review", RL, 3),
                    ("Fix", RL, 4), ("Review", RL, 4),
                    ("Decide", RL, 4),
                    ("Check", W, null), ("Land", W, null),
                ],
                Marks(waiting));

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
            using var coordinator = Coordinated(
                store, FlaggingFixOnce(), new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), new DefaultWorkflowSource());

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide" && step.StartedAt is not null));

            Assert.Equal(
                [
                    ("Review", W, null),
                    ("Fix", RL, 1), ("Decide", RL, 1), ("Review", RL, 1),
                    ("Check", W, null), ("Land", W, null),
                ],
                Marks(waiting));

            Assert.True((await coordinator.AnswerAsync(started.Id, "Stay inside the card.", DecideAnswer.ContinueWithFeedback))!.Succeeded);

            var finished = await WaitUntil(store, started.Id, run => run.State is RunState.Finished or RunState.Failed);

            Assert.Equal(RunState.Finished, finished.State);
            Assert.Equal(
                [
                    ("Review", W, null),
                    ("Fix", RL, 1), ("Decide", RL, 1),
                    ("Fix", RL, 2), ("Review", RL, 2),
                    ("Check", W, null), ("Land", W, null),
                ],
                Marks(finished));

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
            using var coordinator = Coordinated(
                store, FlaggingOnce(), new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), new DefaultWorkflowSource());

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide" && step.StartedAt is not null));

            Assert.Null(Step(waiting, "Decide").Decision);

            Assert.True((await coordinator.AnswerAsync(started.Id, "Go on.", DecideAnswer.ContinueWithFeedback))!.Succeeded);

            var finished = await WaitUntil(store, started.Id, run => run.State is RunState.Finished or RunState.Failed);

            Assert.Equal(DecideAnswer.ContinueWithFeedback, Step(finished, "Decide").Decision);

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
            using var coordinator = Coordinated(
                store, FlaggingOnce(), new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), new DefaultWorkflowSource());

            var started = await coordinator.StartAsync(Request());
            await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide" && step.StartedAt is not null));

            Assert.True((await coordinator.AnswerAsync(started.Id, "Go on.", DecideAnswer.ContinueWithFeedback))!.Succeeded);

            var finished = await WaitUntil(store, started.Id, run => run.State is RunState.Finished or RunState.Failed);

            Assert.Equal(
                "scope: Is this too broad? — Continued with feedback.",
                Step(finished, "Decide").Detail);

            var pause = Assert.Single(finished.Pauses);
            Assert.Equal("scope: Is this too broad?", pause.Reason);
            Assert.Equal(DecideAnswer.ContinueWithFeedback, pause.Answer);

            await coordinator.DiscardAsync(started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_ContinueWithoutResolutionAtAReviewDecision_KeepsTheReasonThenTheChoice()
    {
        // Each choice has its own ending; neither replaces the reason.
        await WithFreshStore(async store =>
        {
            using var coordinator = Coordinated(
                store, FlaggingOnce(), new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), new DefaultWorkflowSource());

            var started = await coordinator.StartAsync(Request());
            await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide" && step.StartedAt is not null));

            Assert.True((await coordinator.AnswerAsync(started.Id, "", DecideAnswer.ContinueWithoutResolution))!.Succeeded);

            var finished = await WaitUntil(store, started.Id, run => run.State is RunState.Finished or RunState.Failed);

            Assert.Equal(
                "scope: Is this too broad? — Continued without resolution.",
                Step(finished, "Decide").Detail);

            var pause = Assert.Single(finished.Pauses);
            Assert.Equal("scope: Is this too broad?", pause.Reason);
            Assert.Equal(DecideAnswer.ContinueWithoutResolution, pause.Answer);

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

            using var coordinator = Coordinated(
                store, new PretendSteps(PretendSteps.Fine), person, new PretendLanding(),
                new PretendWorkspaces(), ApproveList());

            var started = await coordinator.StartAsync(Request());
            await WaitUntil(store, started.Id, run => Step(run, "Approve").StartedAt is not null);

            Assert.True((await coordinator.AnswerAsync(started.Id, "Looks good."))!.Succeeded);

            var finished = await WaitUntil(store, started.Id, run => run.State is RunState.Finished or RunState.Failed);

            Assert.Equal(PretendPersonSteps.Detail, Step(finished, "Approve").Detail);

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

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), TwoWorkflowReviews());

            var started = await coordinator.StartAsync(Request());
            await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide" && step.StartedAt is not null));

            Assert.True((await coordinator.AnswerAsync(started.Id, "", DecideAnswer.ContinueWithoutResolution))!.Succeeded);

            var finished = await WaitUntil(store, started.Id, run => run.State is RunState.Finished or RunState.Failed);

            Assert.Equal(RunState.Finished, finished.State);
            Assert.Equal(
                [("Review", W, null), ("Decide", RL, 0), ("Review", W, null), ("Check", W, null), ("Land", W, null)],
                Marks(finished));
            Assert.Equal(DecideAnswer.ContinueWithoutResolution, Step(finished, "Decide").Decision);
            Assert.Equal(["Plan", "Edit", "Review", "Review", "Check"], steps.Ran.ToArray());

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

            using var coordinator = Coordinated(
                store, FlaggingOnce(), new PretendPersonSteps(), landing,
                new PretendWorkspaces(), TwoWorkflowReviews());

            var started = await coordinator.StartAsync(Request());
            await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide" && step.StartedAt is not null));

            Assert.True((await coordinator.AnswerAsync(started.Id, "Go on.", DecideAnswer.ContinueWithFeedback))!.Succeeded);

            var finished = await WaitUntil(store, started.Id, run => run.State is RunState.Finished or RunState.Failed);

            Assert.Equal(RunState.Finished, finished.State);

            var decideAt = finished.Steps.ToList().FindIndex(step => step.Name == "Decide");

            // The loop's round 1 sits between the decision and the workflow's own second Review, which
            // is still there and still a workflow step.
            Assert.Equal(
                [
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
                ],
                finished.Steps.Select(step => (step.Name, step.Origin, step.Round)));
            Assert.True(landing.WasAsked);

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

            using var coordinator = Coordinated(
                store, FlaggingFixOnce(), new PretendPersonSteps(), landing,
                new PretendWorkspaces(), TwoWorkflowReviews());

            var started = await coordinator.StartAsync(Request());
            await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide" && step.StartedAt is not null));

            Assert.True((await coordinator.AnswerAsync(started.Id, "", DecideAnswer.ContinueWithoutResolution))!.Succeeded);

            var finished = await WaitUntil(store, started.Id, run => run.State is RunState.Finished or RunState.Failed);

            Assert.Equal(RunState.Finished, finished.State);

            var decideAt = finished.Steps.ToList().FindIndex(step => step.Name == "Decide");

            // The queued loop Review is gone; the workflow's own Review is next and is kept.
            Assert.Equal(
                (RunStepKind.Review, RunStepOrigin.Workflow),
                (finished.Steps[decideAt + 1].Kind, finished.Steps[decideAt + 1].Origin));
            Assert.True(landing.WasAsked);

            // Only the loop's own queued Review is dropped; the workflow's second Review keeps its
            // Workflow origin and no round.
            Assert.Equal(
                [
                    ("Prepare", RunStepOrigin.Workflow, (int?)null),
                    ("Plan", RunStepOrigin.Workflow, (int?)null),
                    ("Edit", RunStepOrigin.Workflow, (int?)null),
                    ("Review", RunStepOrigin.Workflow, (int?)null),
                    ("Fix", RunStepOrigin.ReviewLoop, (int?)1),
                    ("Decide", RunStepOrigin.ReviewLoop, (int?)1),
                    ("Review", RunStepOrigin.Workflow, (int?)null),
                    ("Check", RunStepOrigin.Workflow, (int?)null),
                    ("Land", RunStepOrigin.Workflow, (int?)null),
                ],
                finished.Steps.Select(step => (step.Name, step.Origin, step.Round)));

            await coordinator.DiscardAsync(started.Id);
        });
    }

    public static TheoryData<DecideAnswer?> EveryChoice() => new()
    {
        null,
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
            using var coordinator = Coordinated(
                store, new PretendSteps(PretendSteps.Fine), new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), PlanThenApprove("Decide"));

            var started = await coordinator.StartAsync(Request());
            await WaitUntil(store, started.Id, run => Step(run, "Decide").StartedAt is not null);

            Assert.True((await coordinator.AnswerAsync(started.Id, "Looks good.", choice))!.Succeeded);

            var finished = await WaitUntil(
                store, started.Id, run => run.State is RunState.Finished or RunState.Failed or RunState.Cancelled);

            Assert.Equal(RunState.Finished, finished.State);
            Assert.Equal(StepEvent.Answer, store.Moves(started.Id).Last(move => move.PositionWhenWritten == 2).Event);
            Assert.Null(Step(finished, "Decide").Decision);
            Assert.Equal(6, finished.Steps.Count);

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

            using var coordinator = Coordinated(
                store, new PretendSteps(PretendSteps.Fine), new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), PlanThenApprove("Approve"), logger: logger);

            var started = AtADecisionByHand(store, "Decide");

            Assert.True((await coordinator.AnswerAsync(started.Id, "Go on.", DecideAnswer.ContinueWithFeedback))!.Succeeded);

            var finished = await WaitUntil(store, started.Id, run => run.State is RunState.Finished or RunState.Failed);

            Assert.Equal(RunState.Finished, finished.State);
            Assert.Equal(6, finished.Steps.Count);
            Assert.Contains("no review", Assert.Single(logger.Entries, entry => entry.Level == LogLevel.Warning).Message);

            // The loop took no change, so only the answer's own move recorded the choice.
            var pause = Assert.Single(finished.Pauses);
            Assert.Equal(DecideAnswer.ContinueWithFeedback, pause.Answer);
            Assert.DoesNotContain(LoopRules.ContinueWithFeedbackEnding, pause.Reason);

            await coordinator.DiscardAsync(started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_DecisionWithAnotherName_IsStillADecision()
    {
        // A decision is recognised by its origin and never by its name.
        await WithFreshStore(async store =>
        {
            using var coordinator = Coordinated(
                store, new PretendSteps(PretendSteps.Fine), new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), PlanThenApprove("Approve"));

            var started = AtADecisionByHand(store, "Wait here");

            Assert.True((await coordinator.AnswerAsync(started.Id, "Take it as it is.", DecideAnswer.ContinueWithoutResolution))!.Succeeded);

            var finished = await WaitUntil(store, started.Id, run => run.State is RunState.Finished or RunState.Failed);

            Assert.Equal(StepEvent.ContinueWithoutResolution, store.Moves(started.Id).Last(move => move.PositionWhenWritten == 2).Event);
            Assert.Equal(DecideAnswer.ContinueWithoutResolution, Step(finished, "Wait here").Decision);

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

            using var coordinator = Coordinated(
                store, steps, person, landing, workspaces, ApproveList());

            var started = await coordinator.StartAsync(Request());

            await WaitUntil(store, started.Id, run => Step(run, "Approve").StartedAt is not null);

            var answer = await coordinator.AnswerAsync(started.Id, "Looks good.");

            Assert.NotNull(answer);
            Assert.True(answer.Succeeded);

            // The words reach the step that waits for them, at its own position.
            Assert.Equal((2, "Looks good."), Assert.Single(person.Answered));

            var finished = await WaitUntil(
                store, started.Id, run => run.State is RunState.Finished or RunState.Failed);

            Assert.Equal(RunState.Finished, finished.State);

            var approve = Step(finished, "Approve");

            Assert.Equal(RunStepState.Succeeded, approve.State);
            Assert.Equal(PretendPersonSteps.Commit, approve.Commit);
            Assert.Equal(PretendPersonSteps.Detail, approve.Detail);

            // The run carries on from the answer, through the steps after it, to landing.
            Assert.Equal(["Plan", "Edit", "Check"], steps.Ran.ToArray());
            Assert.True(landing.WasAsked);

            await coordinator.DiscardAsync(started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_RunNotWaitingAtAPerson_Refused()
    {
        await WithFreshStore(async store =>
        {
            var person = new PretendPersonSteps();

            using var coordinator = Coordinated(
                store,
                new PretendSteps(PretendSteps.Fine),
                person,
                new PretendLanding(),
                new PretendWorkspaces(),
                new DefaultWorkflowSource());

            // The default list sits at prepare, and prepare is the tool's own step.
            var run = NewStoredRun();

            store.Add(run);

            var answer = await coordinator.AnswerAsync(run.Id, "Go ahead.");

            Assert.NotNull(answer);
            Assert.False(answer.Succeeded);
            Assert.Contains("not waiting", answer.Detail);

            // Nothing was written and the run is exactly where it was.
            Assert.Empty(person.Answered);
            Assert.Equal(RunStepState.Running, store.Find(run.Id)!.Steps[0].State);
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

            using var coordinator = Coordinated(
                store, new PretendSteps(PretendSteps.Fine), person, new PretendLanding(),
                new PretendWorkspaces(), list);

            var started = await coordinator.StartAsync(Request());
            var reached = await WaitUntil(store, started.Id, run => Step(run, "Approve").StartedAt is not null);
            var approve = reached.Steps.Select(step => step.Name).ToList().IndexOf("Approve");

            Assert.True((await coordinator.CancelAsync(started.Id))!.Succeeded);
            Assert.IsType<MoveResult.Moved>(store.Move(started.Id, approve, StepEvent.Retry));

            var answer = await coordinator.AnswerAsync(started.Id, "Go ahead.");

            Assert.NotNull(answer);
            Assert.True(answer.Succeeded);
            Assert.Equal(
                [
                    (approve, RunStepState.Waiting, StepEvent.Cancel, RunStepState.Cancelled),
                    (approve, RunStepState.Cancelled, StepEvent.Retry, RunStepState.Waiting),
                    (approve, RunStepState.Waiting, StepEvent.Answer, RunStepState.Succeeded),
                ],
                Tuples(store.Moves(started.Id)).Where(move => move.PositionWhenWritten == approve));

            await WaitUntil(store, started.Id, run => run.State is RunState.Finished);
            await coordinator.DiscardAsync(started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_NoSuchRun_ReturnsNull()
    {
        await WithFreshStore(async store =>
        {
            using var coordinator = NewCoordinator(store);

            Assert.Null(await coordinator.AnswerAsync("nope", "Go ahead."));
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

            using (var before = Coordinated(
                store, beforeSteps, person, new PretendLanding(),
                new PretendWorkspaces(), list))
            {
                var started = await before.StartAsync(Request());

                await WaitUntil(store, started.Id, run => Step(run, "Approve").StartedAt is not null);

                Assert.Equal(["Plan"], beforeSteps.Ran.ToArray());

                // What the tool does as it starts: the waiting step is left alone.
                await before.EndInterruptedRunsAsync();

                var stillWaiting = store.Find(started.Id)!;

                Assert.Equal(RunState.Idle, stillWaiting.State);
                Assert.Equal(RunStepState.Waiting, State(stillWaiting, "Approve"));
            }

            // A second coordinator on the same store is what the tool looks like after a restart.
            var steps = new PretendSteps(PretendSteps.Fine);
            var landing = new PretendLanding();

            using var after = Coordinated(
                store, steps, person, landing, new PretendWorkspaces(), list);

            var waiting = Assert.Single(store.All());
            var answer = await after.AnswerAsync(waiting.Id, "Go ahead.");

            Assert.NotNull(answer);
            Assert.True(answer.Succeeded);

            var finished = await WaitUntil(
                store, waiting.Id, run => run.State is RunState.Finished or RunState.Failed);

            Assert.Equal(RunState.Finished, finished.State);
            Assert.Equal(["Edit", "Check"], steps.Ran.ToArray());
            Assert.True(landing.WasAsked);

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

            using var coordinator = Coordinated(
                store,
                new PretendSteps(PretendSteps.Fine),
                person,
                new PretendLanding(),
                new PretendWorkspaces(),
                ApproveList());

            var run = NewStoredRun() with
            {
                Steps = Workflow.NewSteps(AgentStepRunnerTests.Kinds(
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

            Assert.NotNull(answer);
            Assert.False(answer.Succeeded);
            Assert.Contains("not waiting", answer.Detail);

            // Nothing was taken, and the second gate is exactly as the walk left it: never reached.
            Assert.Empty(person.Answered);
            Assert.Null(store.Find(answeredFirstGate.Id)!.Steps[3].StartedAt);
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
            using var coordinator = Coordinated(
                store,
                new PretendSteps(PretendSteps.Fine),
                new ExplodingPersonSteps(),
                new PretendLanding(),
                new PretendWorkspaces(),
                ApproveList());

            var started = await coordinator.StartAsync(Request());

            await WaitUntil(store, started.Id, run => Step(run, "Approve").StartedAt is not null);

            var answer = await coordinator.AnswerAsync(started.Id, "Go ahead.");

            Assert.NotNull(answer);
            Assert.False(answer.Succeeded);
            Assert.Contains("still waiting", answer.Detail);

            var waiting = store.Find(started.Id)!;

            Assert.Equal(RunState.Idle, waiting.State);
            Assert.Equal(RunStepState.Waiting, State(waiting, "Approve"));

            // The one-writer lock was released, so the gate can be tried again rather than staying
            // shut for good.
            var again = await coordinator.AnswerAsync(started.Id, "Go ahead.");

            Assert.NotNull(again);
            Assert.False(again.Succeeded);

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

        var run = NewStoredRun() with
        {
            Directory = @"C:\work\a3f21b9c",
            Branch = "run/31-the-agent-steps-aaaaaaaa",
            BaseBranch = "main",
            BaseCommit = PretendCommits.Head,
            Steps = steps,
        };

        var stored = StoredRuns.AddWithMoves(
            store, run.Succeeded(0, "Copied the repository and cut a branch.").Succeeded(1, "Wrote a plan."));

        store.Update(stored.Id, current => current.Waiting(2));

        return store.Find(stored.Id)!;
    }

    [Fact]
    public async Task AnswerAsync_AnsweredGate_RefreshesTheDraftDescription()
    {
        await WithFreshStore(async store =>
        {
            var pullRequests = new PretendPullRequests();
            var person = new PretendPersonSteps();

            using var coordinator = Coordinated(
                store,
                new PretendSteps(PretendSteps.Fine),
                person,
                new PretendLanding(),
                new PretendWorkspaces(),
                ApproveList(),
                pullRequests: pullRequests);

            var started = await coordinator.StartAsync(Request());

            await WaitUntil(store, started.Id, run => Step(run, "Approve").StartedAt is not null);

            var answer = await coordinator.AnswerAsync(started.Id, "Looks good.");

            Assert.True(answer!.Succeeded);

            var finished = await WaitUntil(
                store, started.Id, run => run.State is RunState.Finished or RunState.Failed);

            Assert.Equal(RunState.Finished, finished.State);

            // The answer is a step that wrote a commit, so the draft's account is rebuilt from it,
            // then from each step the run carried on with — the edit and the check — and once more
            // after landing, from the finished run.
            await Eventually(() => pullRequests.Updated.Count >= 4);

            Assert.Equal(4, pullRequests.Updated.Count);

            Assert.Contains("The person answered", pullRequests.Updated[0].Body);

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

            using var coordinator = Coordinated(
                store,
                new PretendSteps(PretendSteps.Fine),
                person,
                new PretendLanding(),
                new PretendWorkspaces(),
                ApproveList(),
                pullRequests: pullRequests);

            var started = await coordinator.StartAsync(Request());

            await WaitUntil(store, started.Id, run => Step(run, "Approve").StartedAt is not null);

            // The answer comes back while GitHub is still being waited on: the rebuild, and the
            // agent steps after it, happen after the person's request is over.
            var answer = await coordinator.AnswerAsync(started.Id, "Looks good.")
                .WaitAsync(TimeSpan.FromSeconds(5));

            Assert.True(answer!.Succeeded);

            // Once GitHub answers, the run carries on, and the answer's own rebuild is the first
            // thing the description is asked for.
            slow.SetResult();

            var finished = await WaitUntil(
                store, started.Id, run => run.State is RunState.Finished or RunState.Failed);

            Assert.Equal(RunState.Finished, finished.State);
            Assert.Contains("The person answered", pullRequests.Updated[0].Body);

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

            using var coordinator = Coordinated(
                store, new PretendSteps(PretendSteps.Fine), new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(),
                new ListSource(AgentStepRunnerTests.Kinds(
                    RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Approve, RunStepKind.Approve,
                    RunStepKind.Edit, RunStepKind.Land)),
                events: events,
                briefs: new ThrowingBriefs(() =>
                {
                    if (Interlocked.Increment(ref built) > 1)
                    {
                        throw new InvalidOperationException("The brief went wrong.");
                    }
                }));

            var started = await coordinator.StartAsync(Request());
            await WaitUntil(store, started.Id, run => run.Steps[2].StartedAt is not null);

            Assert.True((await coordinator.AnswerAsync(started.Id, "Go ahead."))!.Succeeded);

            var failed = await WaitUntil(store, started.Id, run => events.Closed.Contains(run.Id));

            Assert.Equal(RunState.Failed, failed.State);
            Assert.Equal(RunStepState.Failed, failed.Steps[3].State);
            Assert.Equal(
                "The card could not be read: The brief went wrong. The draft pull request was closed.",
                failed.Steps[3].Detail);
            Assert.Equal(
                [(3, RunStepState.Waiting, StepEvent.Fail, RunStepState.Failed)],
                Tuples(store.Moves(started.Id)).Where(move => move.PositionWhenWritten == 3));
            Assert.DoesNotContain(store.Moves(started.Id), move => move.PositionWhenWritten > 3);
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

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), new DefaultWorkflowSource(), events: hub);

            var started = await coordinator.StartAsync(Request());
            await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide" && step.StartedAt is not null));

            // What the tool does as it starts: every transcript is closed, this run's included.
            await coordinator.EndInterruptedRunsAsync();

            Assert.Contains(started.Id, hub.Closed);
            Assert.DoesNotContain(started.Id, hub.Reopened);

            Assert.True((await coordinator.AnswerAsync(started.Id, "Go again.", DecideAnswer.ContinueWithFeedback))!.Succeeded);

            var finished = await WaitUntil(store, started.Id, run => run.State is RunState.Finished or RunState.Failed);

            Assert.Equal(RunState.Finished, finished.State);
            Assert.Contains(started.Id, hub.Reopened);

            // Reopened before the Fix the answer asked for ran, not after it.
            Assert.Equal(1, reopenedWhenTheFixRan);

            await coordinator.DiscardAsync(started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_WaitingAtAnApprove_RecordsAnswer()
    {
        await WithFreshStore(async store =>
        {
            using var coordinator = Coordinated(
                store, new PretendSteps(PretendSteps.Fine), new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), ApproveList());

            var started = await coordinator.StartAsync(Request());
            await WaitUntil(store, started.Id, run => Step(run, "Approve").StartedAt is not null);

            Assert.True((await coordinator.AnswerAsync(started.Id, "Looks good."))!.Succeeded);

            await WaitUntil(store, started.Id, run => run.State is RunState.Finished);

            var move = store.Moves(started.Id).Single(move => move.PositionWhenWritten == 2);

            Assert.Equal((RunStepState.Waiting, StepEvent.Answer, RunStepState.Succeeded), (move.FromState, move.Event, move.ToState));

            // The answer's own commit is where it ended.
            Assert.Equal(PretendPersonSteps.Commit, move.BranchCommit);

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
            using var coordinator = Coordinated(
                store, FlaggingOnce(), new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), new DefaultWorkflowSource());

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide" && step.StartedAt is not null));
            var decideAt = waiting.Steps.ToList().FindIndex(step => step.Name == "Decide");

            Assert.True((await coordinator.AnswerAsync(started.Id, "Words.", answer))!.Succeeded);

            await WaitUntil(store, started.Id, run => run.State is RunState.Finished or RunState.Cancelled or RunState.Paused);

            Assert.Equal(
                [(decideAt, RunStepState.Waiting, recorded, to)],
                Tuples(store.Moves(started.Id)).Where(move => move.PositionWhenWritten == decideAt));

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

            using var coordinator = Coordinated(
                store, FlaggingOnce(), person, new PretendLanding(),
                new PretendWorkspaces(), new DefaultWorkflowSource());

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide" && step.StartedAt is not null));
            var decideAt = waiting.Steps.ToList().FindIndex(step => step.Name == "Decide");

            var answer = await coordinator.AnswerAsync(started.Id, "Words.");

            Assert.NotNull(answer);
            Assert.False(answer.Succeeded);
            Assert.Contains("This run is at a decision: choose continue with feedback, continue without resolution or pause.", answer.Detail);

            Assert.Empty(person.Answered);
            Assert.Equal(RunStepState.Waiting, store.Find(started.Id)!.Steps[decideAt].State);
            Assert.DoesNotContain(store.Moves(started.Id), move => move.PositionWhenWritten == decideAt);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_LimitReached_CarriesOnAnyway()
    {
        // An answer is a person's own action, so it never queues behind another run: here the limit is
        // one, one run holds the slot, and the answered run still carries on to the end.
        await WithFreshStore(async store =>
        {
            var steps = new HeldSteps("Edit");

            using var coordinator = Limited(store, steps, Limit(1), workflows: ApproveList());

            var first = await coordinator.StartAsync(Request());
            await WaitUntil(store, first.Id, run => Step(run, "Approve").StartedAt is not null);

            var second = await coordinator.StartAsync(Request());
            await WaitUntil(store, second.Id, run => Step(run, "Approve").StartedAt is not null);

            // The first run carries on into Edit, where the test holds it, and takes the only slot.
            var firstAnswer = await coordinator.AnswerAsync(first.Id, "Go ahead.");

            Assert.NotNull(firstAnswer);
            Assert.True(firstAnswer.Succeeded);

            await steps.Holding.WaitAsync(TimeSpan.FromSeconds(10));

            var secondAnswer = await coordinator.AnswerAsync(second.Id, "Go ahead.");

            Assert.NotNull(secondAnswer);
            Assert.True(secondAnswer.Succeeded);

            var finished = await WaitUntil(
                store, second.Id, run => run.State is RunState.Finished or RunState.Failed);

            Assert.Equal(RunState.Finished, finished.State);
            Assert.Equal(RunState.Working, store.Find(first.Id)!.State);

            steps.Release();
            await EndedAndDiscarded(coordinator, store, first.Id, second.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_BeforeTheLastPassHasUnwound_KeepsTheNewPassesSlot()
    {
        // The pass that reached the gate is held just after recording it, the answer launches the next
        // pass, and only then does the old one finish. Its ending must give up only its own slot:
        // freeing the new pass's would let the waiting run start over the limit of one.
        await WithFreshStore(async store =>
        {
            var pausing = new PausingStore(
                store, run => run.Steps.Any(step => step.Kind == RunStepKind.Approve && step.StartedAt is not null));
            var steps = new HeldSteps("Edit");

            using var coordinator = Coordinated(
                pausing, steps, new PretendPersonSteps(), new PretendLanding(), new PretendWorkspaces(),
                ApproveList(), runOptions: Limit(1));

            var first = await coordinator.StartAsync(Request());
            await pausing.Paused.WaitAsync(TimeSpan.FromSeconds(10));

            var second = await coordinator.StartAsync(Request());

            Assert.Equal(RunState.Queued, store.Find(second.Id)!.State);

            var answer = await coordinator.AnswerAsync(first.Id, "Go ahead.");

            Assert.NotNull(answer);
            Assert.True(answer.Succeeded);

            await steps.Holding.WaitAsync(TimeSpan.FromSeconds(10));

            pausing.Carry();
            await Task.Delay(200);

            Assert.Equal(1, coordinator.Queue().Working);
            Assert.Equal(RunState.Queued, store.Find(second.Id)!.State);

            steps.Release();
            await WaitUntil(store, first.Id, run => run.State.IsEnded());
            await WaitUntil(store, second.Id, run => Step(run, "Approve").StartedAt is not null);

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
            var baseMerge = new PretendBaseMerge(["README.md"]);
            var person = new PretendPersonSteps();

            using var coordinator = Coordinated(
                store, new PretendSteps(PretendSteps.Fine), person, new PretendLanding(),
                new PretendWorkspaces(), new DefaultWorkflowSource(), baseMerge: baseMerge);

            var started = await coordinator.StartAsync(Request());

            await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide" && step.StartedAt is not null));

            Assert.True((await coordinator.AnswerAsync(started.Id, "Go again.", DecideAnswer.ContinueWithFeedback))!.Succeeded);

            var continued = await WaitUntil(
                store, started.Id, run => run.Steps.Count(step => step.Name == "Decide" && step.StartedAt is not null) == 2);

            var firstDecideAt = continued.Steps.ToList().FindIndex(step => step.Name == "Decide");
            var resolve = continued.Steps[firstDecideAt + 1];

            Assert.Equal(
                ("Resolve", RunStepKind.Edit, RunStepOrigin.LandLoop, 4),
                (resolve.Name, resolve.Kind, resolve.Origin, resolve.Round));
            Assert.Equal("Go again.", Assert.Single(person.Answered).Words);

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

            using var coordinator = Coordinated(
                store, new PretendSteps(PretendSteps.Fine), new PretendPersonSteps(), landing,
                new PretendWorkspaces(), new DefaultWorkflowSource(), baseMerge: baseMerge);

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide" && step.StartedAt is not null));
            var trials = baseMerge.Trials;

            Assert.True((await coordinator.AnswerAsync(started.Id, "", DecideAnswer.ContinueWithoutResolution))!.Succeeded);

            var finished = await WaitUntil(
                store, started.Id, run => run.State is RunState.Finished or RunState.Failed);

            Assert.Equal(RunState.Finished, finished.State);
            Assert.True(landing.WasAsked);
            Assert.Equal(trials, baseMerge.Trials);

            var decide = finished.Steps.Single(step => step.Name == "Decide");

            Assert.Equal(DecideAnswer.ContinueWithoutResolution, decide.Decision);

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
