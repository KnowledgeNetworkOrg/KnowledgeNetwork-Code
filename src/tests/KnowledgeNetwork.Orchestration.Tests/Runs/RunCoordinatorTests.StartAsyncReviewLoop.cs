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

namespace KnowledgeNetwork.Orchestration.Tests.Runs;

public sealed partial class RunCoordinatorTests
{
    [Fact]
    public async Task StartAsync_RunWithAReview_RunsItAndLands()
    {
        // The writer/reviewer loop the review rounds build on: a Review step in the list runs like
        // any other agent step and never stops the run by itself — a verdict's effect on the run is
        // the step runner's business, tested there.
        var steps = new PretendSteps(PretendSteps.Fine);

        var landing = new PretendLanding();

        var run = await RunToCompletion(
            steps,
            landing,
            workflows: new ListSource(WorkflowStepsBuilder.OfKinds(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Check,
                RunStepKind.Land)));

        Assert.Equal(["Plan", "Edit", "Review", "Check"], steps.Ran.ToArray());
        Assert.Equal([1, 2, 3, 4], steps.RanAt.ToArray());
        Assert.Equal(RunState.Finished, run.State);
        Assert.True(landing.WasAsked);
        Assert.All(run.Steps, step => Assert.Equal(RunStepState.Succeeded, step.State));
    }

    [Fact]
    public async Task StartAsync_FixStepChangesNothing_Lands()
    {
        // The second Edit is the fix: it found nothing to fix and changed no files, which the step
        // runner judges a success. The run must carry on to its pull request rather than stop.
        var edits = 0;

        var steps = new PretendSteps(step => step == "Edit" && ++edits == 2
            ? new AgentStepResult
            {
                Succeeded = true,
                Detail = "Nothing to fix. Recorded as abcdef1.",
                Commit = "abcdef1234567890",
            }
            : PretendSteps.Fine(step));

        var landing = new PretendLanding();

        var run = await RunToCompletion(
            steps,
            landing,
            workflows: new ListSource(WorkflowStepsBuilder.OfKinds(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Check,
                RunStepKind.Review,
                RunStepKind.Edit,
                RunStepKind.Check,
                RunStepKind.Land)));

        Assert.Equal(["Plan", "Edit", "Check", "Review", "Edit", "Check"], steps.Ran.ToArray());
        Assert.Equal([1, 2, 3, 4, 5, 6], steps.RanAt.ToArray());
        Assert.Equal(RunState.Finished, run.State);
        Assert.True(landing.WasAsked);
    }

    [Fact]
    public async Task StartAsync_FirstReviewPasses_InsertsNothing()
    {
        // A clean review ends the loop where it started: the run moves straight on to the check
        // and to landing, and the list is the one it began with.
        var steps = Reviewing(ReviewVerdict.Pass);
        var landing = new PretendLanding();

        var run = await RunToCompletion(steps, landing);

        Assert.Equal(
            ["Prepare", "Plan", "Edit", "Review", "Check", "Land"],
            run.Steps.Select(step => step.Name));

        Assert.Equal(["Plan", "Edit", "Review", "Check"], steps.Ran.ToArray());
        Assert.Equal(RunState.Finished, run.State);
        Assert.True(landing.WasAsked);
    }

    [Fact]
    public async Task StartAsync_ReviseThenMinor_InsertsOneFixAndReview()
    {
        // A REVISE goes round once more, directly after that review, and a MINOR ends the loop:
        // Optional findings alone are no reason for another round. The run always ends the loop on
        // a review, so no fix goes unreviewed, and nothing is skipped along the way.
        var steps = Reviewing(ReviewVerdict.Revise, ReviewVerdict.Minor);
        var landing = new PretendLanding();

        var run = await RunToCompletion(steps, landing);

        Assert.Equal(
            ["Prepare", "Plan", "Edit", "Review", "Fix", "Review", "Check", "Land"],
            run.Steps.Select(step => step.Name));

        Assert.Equal(
            [RunStepKind.Review, RunStepKind.Edit, RunStepKind.Review],
            run.Steps.Skip(3).Take(3).Select(step => step.Kind));

        // Everything from the first review on sits in the Review stage, the check included, until
        // Land: the run never goes back to Implementation on the board.
        Assert.Equal(
            [RunStage.Review, RunStage.Review, RunStage.Review, RunStage.Review, RunStage.Delivery],
            run.Steps.Skip(3).Select(step => step.Stage));

        Assert.Equal(["Plan", "Edit", "Review", "Fix", "Review", "Check"], steps.Ran.ToArray());
        Assert.Equal([1, 2, 3, 4, 5, 6], steps.RanAt.ToArray());
        Assert.All(run.Steps, step => Assert.Equal(RunStepState.Succeeded, step.State));
        Assert.True(landing.WasAsked);
    }

    [Fact]
    public async Task StartAsync_ReviewNeverClean_WaitsAtADecideAfterTheFifthFix()
    {
        // Five is a ceiling, not a target. Reaching it asks a person rather than failing the run
        // (#165, #171): the draft stays open, and nothing after the review is skipped.
        await WithFreshStore(async store =>
        {
            var steps = Reviewing(ReviewVerdict.Revise);
            var landing = new PretendLanding();
            var workspaces = new PretendWorkspaces();
            var pullRequests = new PretendPullRequests();

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), landing,
                workspaces, new DefaultWorkflowSource(), pullRequests: pullRequests);

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);

            Assert.Equal(RunState.Idle, waiting.State);

            var decide = waiting.Steps.Single(step => step.Name == "Decide");

            Assert.Equal(RunStepKind.Approve, decide.Kind);
            Assert.Equal(RunPerformer.Person, decide.Performer);
            Assert.Equal(RunStepState.Waiting, decide.State);
            Assert.NotNull(decide.StartedAt);
            Assert.Contains("Five rounds of review did not reach a clean review.", decide.Detail);

            // The bound asks the person rather than failing: the run has not ended, so nothing after the review
            // is drawn as skipped, and the draft is not closed — the last review's findings stay on
            // an open, readable draft.
            Assert.Equal(RunState.Idle, waiting.State);
            Assert.Null(pullRequests.Closed);
            Assert.False(landing.WasAsked);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_InsertedFixFails_StopsAtItsPosition()
    {
        // An inserted step is an ordinary step with a position of its own, so a run that failed
        // at one is sitting exactly there — which is the position retrying a run (#74) continues
        // from. The steps the loop inserted are stored with the run, stage and bound included, so
        // a retried run counts its rounds from the same list.
        var fixes = 0;
        var reviews = 0;

        var steps = new PretendSteps(step => step switch
        {
            "Fix" when ++fixes == 2 => new AgentStepResult
            {
                Succeeded = false,
                Detail = "The fix step failed: the agent said nothing.",
            },
            "Review" => PretendSteps.Fine(step) with { Verdict = ReviewVerdict.Revise, SessionId = $"review-{++reviews}" },
            _ => PretendSteps.Fine(step),
        });

        var run = await RunToCompletion(steps);

        Assert.Equal(RunState.Failed, run.State);
        Assert.Equal(6, run.CurrentPosition);

        var failed = run.Steps[6];

        Assert.Equal(("Fix", RunStepKind.Edit, RunStage.Review), (failed.Name, failed.Kind, failed.Stage));
        Assert.Equal(RunStepState.Failed, failed.State);

        // Every step before it keeps what it recorded, at the position it recorded it.
        Assert.Equal(
            ["review-1", "sess-Fix", "review-2"],
            run.Steps.Skip(3).Take(3).Select(step => step.SessionId));

        Assert.Equal(Workflow.DefaultMaxFixes, run.Steps[5].MaxFixes);
    }

    [Fact]
    public async Task StartAsync_ReviewRaisesAFlag_InsertsADecideAndWaits()
    {
        // A flag from the reviewer stops the loop to ask: a Decide step, performed by a person,
        // directly after the review, and the run is idle until they answer.
        await WithFreshStore(async store =>
        {
            var steps = FlaggingOnce();

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), new DefaultWorkflowSource());

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);

            Assert.Equal(RunState.Idle, waiting.State);

            var decide = waiting.Steps.Single(step => step.Name == "Decide");

            Assert.Equal(RunStepKind.Approve, decide.Kind);
            Assert.Equal(RunPerformer.Person, decide.Performer);
            Assert.Equal(RunStepState.Waiting, decide.State);
            Assert.NotNull(decide.StartedAt);
            Assert.Equal("scope: Is this too broad?", decide.Detail);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_ReviewRaisesAFlag_RebuildsTheDraftWithTheReason()
    {
        // The draft opened before the first Review; when the Review flags, its account is rebuilt with
        // the pause's reason, so the person reads why the run stopped while it waits there (#268, #194).
        await WithFreshStore(async store =>
        {
            var pullRequests = new PretendPullRequests();

            using var coordinator = Coordinated(
                store, FlaggingOnce(), new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), new DefaultWorkflowSource(), pullRequests: pullRequests);

            var started = await coordinator.StartAsync(Request());

            await WaitForDecide(store, started.Id);

            Assert.NotNull(pullRequests.Asked);
            Assert.NotEmpty(pullRequests.Updated);
            Assert.Contains("scope: Is this too broad?", pullRequests.Updated[^1].Body);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_ReviewReportsNoProgress_InsertsADecideAndWaits()
    {
        // A repeat review that marks a finding `(again)` asks the person rather than going round:
        // another round would not change it.
        await WithFreshStore(async store =>
        {
            var steps = NoProgressOnce();

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), new DefaultWorkflowSource());

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);

            Assert.Equal(RunState.Idle, waiting.State);

            var decide = waiting.Steps.Single(step => step.Name == "Decide");

            Assert.Equal(RunStepState.Waiting, decide.State);
            Assert.Contains("repeated an earlier finding", decide.Detail);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_ReviseThenMinor_MarksTheFixAndReviewAsReviewRoundOne()
    {
        var run = await RunToCompletion(Reviewing(ReviewVerdict.Revise, ReviewVerdict.Minor));

        Assert.Equal(
            [
                ("Prepare", W, null), ("Plan", W, null), ("Edit", W, null),
                ("Review", W, null),
                ("Fix", RL, 1), ("Review", RL, 1),
                ("Check", W, null), ("Land", W, null),
            ],
            Marks(run, 0));
    }

    [Fact]
    public async Task StartAsync_ReviewNeverClean_WaitsAtRoundFiveWithAMarkedDecide()
    {
        await WithFreshStore(async store =>
        {
            using var coordinator = Coordinated(
                store, Reviewing(ReviewVerdict.Revise), new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), new DefaultWorkflowSource());

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);

            Assert.Equal(
                [
                    ("Review", W, null),
                    ("Fix", RL, 1), ("Review", RL, 1),
                    ("Fix", RL, 2), ("Review", RL, 2),
                    ("Fix", RL, 3), ("Review", RL, 3),
                    ("Fix", RL, 4), ("Review", RL, 4),
                    ("Fix", RL, 5), ("Review", RL, 5),
                    ("Decide", RL, 5),
                    ("Check", W, null), ("Land", W, null),
                ],
                Marks(waiting));

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_FirstReviewRaisesAFlag_WaitsAtADecideAtRoundZero()
    {
        // The workflow's own Review raised the flag, before the loop's first round.
        await WithFreshStore(async store =>
        {
            using var coordinator = Coordinated(
                store, FlaggingOnce(), new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), new DefaultWorkflowSource());

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);

            Assert.Equal(
                [("Review", W, null), ("Decide", RL, 0), ("Check", W, null), ("Land", W, null)],
                Marks(waiting));

            Assert.True((await coordinator.AnswerAsync(started.Id, "Go on.", DecideAnswer.ContinueWithFeedback))!.Succeeded);

            var finished = await WaitForEnd(store, started.Id);

            Assert.Equal(RunState.Finished, finished.State);
            Assert.Equal(
                [
                    ("Review", W, null), ("Decide", RL, 0),
                    ("Fix", RL, 1), ("Review", RL, 1),
                    ("Check", W, null), ("Land", W, null),
                ],
                Marks(finished));

            await coordinator.DiscardAsync(started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_SecondReviewLoop_CountsItsOwnRounds()
    {
        // Each workflow Review starts a loop of its own, so the second restarts at round 1 and asks
        // the person after its own two rounds, whatever the first loop used.
        await WithFreshStore(async store =>
        {
            var steps = Reviewing(
                ReviewVerdict.Revise, ReviewVerdict.Revise, ReviewVerdict.Revise, ReviewVerdict.Pass, ReviewVerdict.Revise);

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), TwoWorkflowReviews(maxFixes: 2), runOptions: Rounds(2));

            var started = await coordinator.StartAsync(Request());
            await WaitForDecide(store, started.Id);

            Assert.True((await coordinator.AnswerAsync(started.Id, "Go on.", DecideAnswer.ContinueWithFeedback))!.Succeeded);

            var waiting = await WaitUntil(
                store, started.Id, run => run.Steps.Count(step => step.Name == "Decide" && step.StartedAt is not null) == 2);

            Assert.Equal(
                [
                    ("Review", W, null),
                    ("Fix", RL, 1), ("Review", RL, 1),
                    ("Fix", RL, 2), ("Review", RL, 2),
                    ("Decide", RL, 2),
                    ("Fix", RL, 3), ("Review", RL, 3),
                    ("Review", W, null),
                    ("Fix", RL, 1), ("Review", RL, 1),
                    ("Fix", RL, 2), ("Review", RL, 2),
                    ("Decide", RL, 2),
                    ("Check", W, null), ("Land", W, null),
                ],
                Marks(waiting));

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_LoopLimitsInTheSettings_AreCopiedOntoTheRunsSteps()
    {
        // The person's settings decide each loop's limit, and the run keeps them from its start, so a
        // later change never moves the limit under it. A Review the workflow gives no bound still
        // starts no loop.
        await WithFreshStore(async store =>
        {
            using var coordinator = Coordinated(
                store, new PretendSteps(PretendSteps.Fine), new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(),
                new ListSource(
                [
                    new() { Kind = RunStepKind.Prepare, Name = "Prepare", Performer = RunPerformer.Tool },
                    new() { Kind = RunStepKind.Edit, Name = "Edit", Performer = RunPerformer.Agent },
                    new() { Kind = RunStepKind.Review, Name = "Review", Performer = RunPerformer.Agent, MaxFixes = 5 },
                    new() { Kind = RunStepKind.Review, Name = "Review", Performer = RunPerformer.Agent },
                    new() { Kind = RunStepKind.Check, Name = "Check", Performer = RunPerformer.Agent },
                    new() { Kind = RunStepKind.Land, Name = "Land", Performer = RunPerformer.Tool },
                ]),
                runOptions: new FixedOptions<RunOptions>(
                    new RunOptions { RunsAtOnce = 5, ReviewRounds = 7, CheckFixes = 4, ConflictRounds = 2 }));

            var started = await coordinator.StartAsync(Request());

            Assert.Equal(
                [null, null, 7, null, 4, 2],
                started.Steps.Select(step => step.MaxFixes));

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_ReviewWithoutABound_InsertsNothing()
    {
        // Only a Review that carries a bound starts a loop. Any other lets a REVISE stand, as a
        // review always did before the loop, and the run moves on.
        var steps = Reviewing(ReviewVerdict.Revise);

        var run = await RunToCompletion(
            steps,
            workflows: new ListSource(WorkflowStepsBuilder.OfKinds(
                RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Edit, RunStepKind.Review, RunStepKind.Land)));

        Assert.Equal(["Plan", "Edit", "Review"], steps.Ran.ToArray());
        Assert.Equal(RunState.Finished, run.State);
    }

    [Fact]
    public async Task StartAsync_CheckFixBeforeALaterReview_DoesNotCountTowardItsBound()
    {
        // The Check loop's Fix sits in the Review stage, but it is not the review loop's, so the
        // later Review gets its whole bound.
        await WithFreshStore(async store =>
        {
            var reviews = 0;
            var checks = 0;

            var steps = new PretendSteps(step => step switch
            {
                "Review" => PretendSteps.Fine(step) with
                {
                    Verdict = reviews++ == 0 ? ReviewVerdict.Pass : ReviewVerdict.Revise,
                },
                "Check" when ++checks == 1 => new AgentStepResult
                {
                    Succeeded = false,
                    Detail = "The check step failed: check 1 fails.",
                    Commit = "abcdef1234567890",
                    CheckVerdict = CheckVerdict.Fail,
                },
                "Check" => PretendSteps.Fine(step) with { CheckVerdict = CheckVerdict.Pass },
                _ => PretendSteps.Fine(step),
            });

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), new PretendLanding(), new PretendWorkspaces(),
                new ListSource(
                [
                    new() { Kind = RunStepKind.Prepare, Name = "Prepare", Performer = RunPerformer.Tool },
                    new() { Kind = RunStepKind.Plan, Name = "Plan", Performer = RunPerformer.Agent },
                    new() { Kind = RunStepKind.Edit, Name = "Edit", Performer = RunPerformer.Agent },
                    new() { Kind = RunStepKind.Review, Name = "Review", Performer = RunPerformer.Agent, MaxFixes = 5 },
                    new() { Kind = RunStepKind.Check, Name = "Check", Performer = RunPerformer.Agent },
                    new() { Kind = RunStepKind.Review, Name = "Review", Performer = RunPerformer.Agent, MaxFixes = 2 },
                    new() { Kind = RunStepKind.Land, Name = "Land", Performer = RunPerformer.Tool },
                ]),
                runOptions: Rounds(2));

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);

            Assert.Equal(
                [
                    ("Check", W, null),
                    ("Fix", CL, 1), ("Check", CL, 1),
                    ("Review", W, null),
                    ("Fix", RL, 1), ("Review", RL, 1),
                    ("Fix", RL, 2), ("Review", RL, 2),
                    ("Decide", RL, 2),
                    ("Land", W, null),
                ],
                Marks(waiting, 4));

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_TwoReviewRounds_RunsEveryStepAndLands()
    {
        // Two rounds of Review and Fix in one list. To the engine the rounds are ordinary steps,
        // each judged by its kind, and the run lands at the end of the second.
        var steps = new PretendSteps(PretendSteps.Fine);
        var landing = new PretendLanding();

        var run = await RunToCompletion(
            steps,
            landing,
            workflows: new ListSource(
            [
                new() { Kind = RunStepKind.Prepare, Name = "Prepare", Performer = RunPerformer.Tool },
                new() { Kind = RunStepKind.Plan, Name = "Plan", Performer = RunPerformer.Agent },
                new() { Kind = RunStepKind.Edit, Name = "Edit", Performer = RunPerformer.Agent },
                new() { Kind = RunStepKind.Review, Name = "Review", Performer = RunPerformer.Agent },
                new() { Kind = RunStepKind.Edit, Name = "Fix", Performer = RunPerformer.Agent },
                new() { Kind = RunStepKind.Review, Name = "Review", Performer = RunPerformer.Agent },
                new() { Kind = RunStepKind.Edit, Name = "Fix", Performer = RunPerformer.Agent },
                new() { Kind = RunStepKind.Check, Name = "Check", Performer = RunPerformer.Agent },
                new() { Kind = RunStepKind.Land, Name = "Land", Performer = RunPerformer.Tool },
            ]));

        Assert.Equal(["Plan", "Edit", "Review", "Fix", "Review", "Fix", "Check"], steps.Ran.ToArray());
        Assert.Equal([1, 2, 3, 4, 5, 6, 7], steps.RanAt.ToArray());
        Assert.Equal(RunState.Finished, run.State);
        Assert.True(landing.WasAsked);
    }

    /// <summary>
    /// Steps whose first Review reports no progress — a Must fix finding marked <c>(again)</c> —
    /// then every later Review passes.
    /// </summary>
    private static PretendSteps NoProgressOnce()
    {
        var marked = false;

        return new PretendSteps(step =>
        {
            if (step != "Review")
            {
                return PretendSteps.Fine(step);
            }

            if (!marked)
            {
                marked = true;

                return PretendSteps.Fine(step) with
                {
                    Verdict = ReviewVerdict.Revise,
                    HadNoProgress = true,
                };
            }

            return PretendSteps.Fine(step) with { Verdict = ReviewVerdict.Pass };
        });
    }
}
