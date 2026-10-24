using System.Collections.Concurrent;
using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.GitHub;
using KnowledgeNetwork.Orchestration.Power;
using KnowledgeNetwork.Orchestration.Processes;
using KnowledgeNetwork.Orchestration.Runs.Coordination;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.Workspaces;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.IntegrationTests.Runs.Coordination;

public sealed class RunCoordinatorStartAsyncReviewLoopTests : RunCoordinatorTestsBase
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

        // The tests come first: a list with the Review before the Check is read as the block.
        steps.Ran.ToArray().ShouldBe(["Plan", "Edit", "Check", "Review"]);
        steps.RanAt.ToArray().ShouldBe([1, 2, 3, 4]);
        run.State.ShouldBe(RunState.Finished);
        landing.WasAsked.ShouldBeTrue();
        run.Steps.ShouldAllBe(step => step.State == RunStepState.Succeeded);
    }

    [Fact]
    public async Task StartAsync_FixStepChangesNothing_Lands()
    {
        // The second Edit found nothing to fix and changed no files, which the step runner judges a
        // success. The run must carry on to its pull request rather than stop. The block goes after
        // the last Edit, so no Edit is left untested and unreviewed.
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

        steps.Ran.ToArray().ShouldBe(["Plan", "Edit", "Edit", "Check", "Review"]);
        steps.RanAt.ToArray().ShouldBe([1, 2, 3, 4, 5]);
        run.State.ShouldBe(RunState.Finished);
        landing.WasAsked.ShouldBeTrue();
    }

    [Fact]
    public async Task StartAsync_FirstReviewPasses_InsertsNothing()
    {
        // A clean review ends the loop where it started: the Check passed before it and nothing
        // changed since, so the run moves straight on to landing, and the list is the one it began with.
        var steps = Reviewing(ReviewVerdict.Pass);
        var landing = new PretendLanding();

        var run = await RunToCompletion(steps, landing);

        run.Steps.Select(step => step.Name).ShouldBe(["Prepare", "Plan", "Edit", "Check", "Review", "Land"]);

        steps.Ran.ToArray().ShouldBe(["Plan", "Edit", "Check", "Review"]);
        run.State.ShouldBe(RunState.Finished);
        landing.WasAsked.ShouldBeTrue();
    }

    [Fact]
    public async Task StartAsync_ReviseThenMinor_InsertsOneFixAndReview()
    {
        // At Minimal, a REVISE goes round once more, directly after that review, and a MINOR ends
        // the loop: Optional findings alone are no reason for another round. The run always ends
        // the loop on a review, so no fix goes unreviewed, and a Fix that came after the Check
        // passed is checked again before Land.
        var steps = Reviewing(ReviewVerdict.Revise, ReviewVerdict.Minor);
        var landing = new PretendLanding();

        var run = await RunToCompletion(
            steps, landing, request: Request(ReviewLevels.MinimalName));

        run.Steps.Select(step => step.Name).ShouldBe(
            ["Prepare", "Plan", "Edit", "Check", "Review", "Fix", "Review", "Check", "Land"]);

        run.Steps.Skip(4).Take(3).Select(step => step.Kind).ShouldBe([RunStepKind.Review, RunStepKind.Edit, RunStepKind.Review]);

        // Everything from the Check on sits in the Review stage until Land: the run never goes back
        // to Implementation on the board.
        run.Steps.Skip(3).Select(step => step.Stage).ShouldBe(
            [RunStage.Review, RunStage.Review, RunStage.Review, RunStage.Review, RunStage.Review, RunStage.Delivery]);

        steps.Ran.ToArray().ShouldBe(["Plan", "Edit", "Check", "Review", "Fix", "Review", "Check"]);
        steps.RanAt.ToArray().ShouldBe([1, 2, 3, 4, 5, 6, 7]);
        run.Steps.ShouldAllBe(step => step.State == RunStepState.Succeeded);
        landing.WasAsked.ShouldBeTrue();
    }

    [Fact]
    public async Task StartAsync_BalancedMinorThenPass_InsertsOneFixAndReviewThenTheSignOff()
    {
        // At Balanced a MINOR means an Optional finding is open, and Balanced fixes those, so the
        // loop goes round once more. The clean review that follows is signed off by the second
        // reviewer before the reviews are done. Balanced is also the default, so the Minimal test
        // above is what shows the loop reads the level stamped on the run: the same MINOR ends the
        // loop there.
        var steps = Reviewing(ReviewVerdict.Minor, ReviewVerdict.Pass);
        var landing = new PretendLanding();

        var run = await RunToCompletion(
            steps, landing, request: Request(ReviewLevels.BalancedName));

        run.Level.ShouldBe(ReviewLevels.BalancedName);
        run.Steps.Select(step => step.Name).ShouldBe(
            ["Prepare", "Plan", "Edit", "Check", "Review", "Fix", "Review", "Review", "Check", "Land"]);
        run.Steps[7].ReviewerRole.ShouldBe(ReviewerRole.Second);
        steps.Ran.ToArray().ShouldBe(["Plan", "Edit", "Check", "Review", "Fix", "Review", "Review", "Check"]);
        run.Steps.ShouldAllBe(step => step.State == RunStepState.Succeeded);
        landing.WasAsked.ShouldBeTrue();
    }

    [Fact]
    public async Task StartAsync_ReviewFinishes_StoresItsVerdictOnTheStep()
    {
        // The verdict travels back as a value (LoopRules decides by it) and is written onto the
        // Review step, so the pull request and a restart read it back rather than searching a reply.
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(Reviewing(ReviewVerdict.Revise, ReviewVerdict.Minor))
                .Build();

            var started = await coordinator.StartAsync(Request(ReviewLevels.MinimalName));
            var finished = await WaitForEnd(store, started.Id);

            finished.State.ShouldBe(RunState.Finished);

            var stored = store.Find(started.Id)!
                .Steps.Where(step => step.Kind == RunStepKind.Review)
                .Select(step => step.ReviewVerdict)
                .ToList();

            stored.ShouldBe([ReviewVerdict.Revise, ReviewVerdict.Minor]);

            await Cleared(coordinator, started.Id);
        });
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

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithLanding(landing)
                .WithWorkspaces(workspaces)
                .WithPullRequests(pullRequests)
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);

            waiting.State.ShouldBe(RunState.Idle);

            var decide = waiting.Steps.Single(step => step.Name == "Decide");

            decide.Kind.ShouldBe(RunStepKind.Approve);
            decide.Performer.ShouldBe(RunPerformer.Person);
            decide.State.ShouldBe(RunStepState.Waiting);
            decide.StartedAt.ShouldNotBeNull();
            decide.Detail.ShouldNotBeNull().ShouldContain("Five rounds of review did not reach a clean review.", Case.Sensitive);

            // The bound asks the person rather than failing: the run has not ended, so nothing after the review
            // is drawn as skipped, and the draft is not closed — the last review's findings stay on
            // an open, readable draft.
            waiting.State.ShouldBe(RunState.Idle);
            pullRequests.Closed.ShouldBeNull();
            landing.WasAsked.ShouldBeFalse();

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

        run.State.ShouldBe(RunState.Failed);
        run.CurrentPosition.ShouldBe(7);

        var failed = run.Steps[7];

        (failed.Name, failed.Kind, failed.Stage).ShouldBe(("Fix", RunStepKind.Edit, RunStage.Review));
        failed.State.ShouldBe(RunStepState.Failed);

        // Every step before it keeps what it recorded, at the position it recorded it.
        run.Steps.Skip(4).Take(3).Select(step => step.SessionId).ShouldBe(["review-1", "sess-Fix", "review-2"]);

        run.Steps[6].MaxFixes.ShouldBe(Workflow.DefaultMaxFixes);
    }

    [Fact]
    public async Task StartAsync_ReviewRaisesAFlag_InsertsADecideAndWaits()
    {
        // A flag from the reviewer stops the loop to ask: a Decide step, performed by a person,
        // directly after the review, and the run is idle until they answer.
        await WithFreshStore(async store =>
        {
            var steps = FlaggingOnce();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);

            waiting.State.ShouldBe(RunState.Idle);

            var decide = waiting.Steps.Single(step => step.Name == "Decide");

            decide.Kind.ShouldBe(RunStepKind.Approve);
            decide.Performer.ShouldBe(RunPerformer.Person);
            decide.State.ShouldBe(RunStepState.Waiting);
            decide.StartedAt.ShouldNotBeNull();
            decide.Detail.ShouldBe("scope: Is this too broad?");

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

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(FlaggingOnce())
                .WithPullRequests(pullRequests)
                .Build();

            var started = await coordinator.StartAsync(Request());

            await WaitForDecide(store, started.Id);

            pullRequests.Asked.ShouldNotBeNull();
            pullRequests.Updated.ShouldNotBeEmpty();
            pullRequests.Updated[^1].Body.ShouldContain("scope: Is this too broad?", Case.Sensitive);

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

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);

            waiting.State.ShouldBe(RunState.Idle);

            var decide = waiting.Steps.Single(step => step.Name == "Decide");

            decide.State.ShouldBe(RunStepState.Waiting);
            decide.Detail.ShouldNotBeNull().ShouldContain("repeated an earlier finding", Case.Sensitive);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_ReviseThenMinor_MarksTheFixAndReviewAsReviewRoundOne()
    {
        var run = await RunToCompletion(
            Reviewing(ReviewVerdict.Revise, ReviewVerdict.Minor),
            request: Request(ReviewLevels.MinimalName));

        Marks(run, 0).ShouldBe([
                ("Prepare", W, null), ("Plan", W, null), ("Edit", W, null),
                ("Check", W, null),
                ("Review", W, null),
                ("Fix", RL, 1), ("Review", RL, 1),
                ("Check", RL, 1), ("Land", W, null),
            ]);
    }

    [Fact]
    public async Task StartAsync_ReviewNeverClean_WaitsAtRoundFiveWithAMarkedDecide()
    {
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(Reviewing(ReviewVerdict.Revise))
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);

            Marks(waiting).ShouldBe([
                    ("Check", W, null),
                    ("Review", W, null),
                    ("Fix", RL, 1), ("Review", RL, 1),
                    ("Fix", RL, 2), ("Review", RL, 2),
                    ("Fix", RL, 3), ("Review", RL, 3),
                    ("Fix", RL, 4), ("Review", RL, 4),
                    ("Fix", RL, 5), ("Review", RL, 5),
                    ("Decide", RL, 5),
                    ("Land", W, null),
                ]);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_FirstReviewRaisesAFlag_WaitsAtADecideAtRoundZero()
    {
        // The workflow's own Review raised the flag, before the loop's first round.
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(FlaggingOnce())
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);

            Marks(waiting).ShouldBe([("Check", W, null), ("Review", W, null), ("Decide", RL, 0), ("Land", W, null)]);
            waiting.Steps.Single(step => step.Name == "Decide").BlockPart.ShouldBe(RunStepBlockPart.Reviews);

            (await coordinator.AnswerAsync(started.Id, "Go on.", DecideAnswer.ContinueWithFeedback))!.Succeeded.ShouldBeTrue();

            var finished = await WaitForEnd(store, started.Id);

            finished.State.ShouldBe(RunState.Finished);
            Marks(finished).ShouldBe([
                    ("Check", W, null),
                    ("Review", W, null), ("Decide", RL, 0),
                    ("Fix", RL, 1), ("Review", RL, 1),
                    ("Check", RL, 1), ("Land", W, null),
                ]);

            await coordinator.DiscardAsync(started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_TwoWorkflowReviews_AreOneBlockThatAsksAfterItsOwnRounds()
    {
        // A list holds one block, so the second workflow Review is taken out and the one that stays
        // carries the bound the person's setting gave it.
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(Reviewing(ReviewVerdict.Revise))
                .WithWorkflows(TwoWorkflowReviews(maxFixes: 2))
                .WithRunOptions(Rounds(2))
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);

            Marks(waiting).ShouldBe([
                    ("Check", W, null),
                    ("Review", W, null),
                    ("Fix", RL, 1), ("Review", RL, 1),
                    ("Fix", RL, 2), ("Review", RL, 2),
                    ("Decide", RL, 2),
                    ("Land", W, null),
                ]);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_LoopLimitsInTheSettings_AreCopiedOntoTheRunsSteps()
    {
        // The person's settings decide each loop's limit, and the run keeps them from its start, so a
        // later change never moves the limit under it. The block's test Fixes take the Check's
        // setting and its review Fixes the review's.
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithWorkflows(new ListSource(
                [
                    new() { Kind = RunStepKind.Prepare, Name = "Prepare", Performer = RunPerformer.Tool },
                    new() { Kind = RunStepKind.Edit, Name = "Edit", Performer = RunPerformer.Agent },
                    new() { Kind = RunStepKind.Review, Name = "Review", Performer = RunPerformer.Agent, MaxFixes = 5 },
                    new() { Kind = RunStepKind.Review, Name = "Review", Performer = RunPerformer.Agent },
                    new() { Kind = RunStepKind.Check, Name = "Check", Performer = RunPerformer.Agent },
                    new() { Kind = RunStepKind.Land, Name = "Land", Performer = RunPerformer.Tool },
                ]))
                .WithRunOptions(new FixedOptions<RunOptions>(
                    new RunOptions { RunsAtOnce = 5, ReviewRounds = 7, CheckFixes = 4, ConflictRounds = 2 }))
                .Build();

            var started = await coordinator.StartAsync(Request());

            started.Steps.Select(step => step.MaxFixes).ShouldBe([null, null, 4, 7, 2]);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_CheckFixesSetToOne_TheBlockAsksAfterOneTestFix()
    {
        // The block's test Fixes take the person's Check setting, stamped on the run at its start
        // (ADR-013's addendum of 2026-10-13), so a lower setting asks sooner than the default three.
        await WithFreshStore(async store =>
        {
            var steps = Checking(CheckVerdict.Fail, CheckVerdict.Fail);

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithRunOptions(new FixedOptions<RunOptions>(
                    new RunOptions { RunsAtOnce = 5, ReviewRounds = 5, CheckFixes = 1, ConflictRounds = 2 }))
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);

            steps.Ran.ToArray().ShouldBe(["Plan", "Edit", "Check", "Fix", "Check"]);

            var decide = waiting.Steps.Last(step => step.Name == "Decide");

            (decide.Origin, decide.BlockPart).ShouldBe((RunStepOrigin.ReviewLoop, RunStepBlockPart.Tests));
            decide.Detail.ShouldNotBeNull().ShouldContain("One round of fixes did not make the check pass.", Case.Sensitive);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_ReviewBeforeAnyEditWithoutABound_InsertsNothing()
    {
        // A Review before any Edit reviews the plan, outside the block: it starts no loop, so a REVISE
        // lets the run move on as a review always did before the loop.
        var steps = Reviewing(ReviewVerdict.Revise);

        var run = await RunToCompletion(
            steps,
            workflows: new ListSource(WorkflowStepsBuilder.OfKinds(
                RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Review, RunStepKind.Edit, RunStepKind.Land)));

        steps.Ran.ToArray().ShouldBe(["Plan", "Review", "Edit"]);
        run.Steps.Select(step => step.Name).ShouldBe(["Prepare", "Plan", "Review", "Edit", "Land"]);
        run.State.ShouldBe(RunState.Finished);
    }

    [Fact]
    public async Task StartAsync_TestFixBeforeTheReviews_DoesNotCountTowardTheReviewsBound()
    {
        // The block's test Fix sits in the Review stage, but test rounds are not counted against the
        // reviews' bound, so the Review gets its whole bound of two Fixes.
        await WithFreshStore(async store =>
        {
            var checks = 0;

            var steps = new PretendSteps(step => step switch
            {
                "Review" => PretendSteps.Fine(step) with { Verdict = ReviewVerdict.Revise },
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

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithRunOptions(Rounds(2))
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);

            Marks(waiting).ShouldBe([
                    ("Check", W, null),
                    ("Fix", RL, 1), ("Check", RL, 1),
                    ("Review", W, null),
                    ("Fix", RL, 2), ("Review", RL, 2),
                    ("Fix", RL, 3), ("Review", RL, 3),
                    ("Decide", RL, 3),
                    ("Land", W, null),
                ]);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_TwoReviewRounds_RunsEveryStepAndLands()
    {
        // Edits between reviews are read with the block after the last of them. To the engine the
        // steps are ordinary ones, each judged by its kind, and the run lands at the end.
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

        steps.Ran.ToArray().ShouldBe(["Plan", "Edit", "Fix", "Fix", "Check", "Review"]);
        steps.RanAt.ToArray().ShouldBe([1, 2, 3, 4, 5, 6]);
        run.State.ShouldBe(RunState.Finished);
        landing.WasAsked.ShouldBeTrue();
    }

    [Fact]
    public async Task StartAsync_ReviewFixReview_LedgerFollowsEachAnswer()
    {
        // Round 0's review raises R0-1, the Fix says it is fixed, and round 1's review accepts that:
        // the ledger read back from the store says Fixed rather than the Fix's claim.
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(FindingsLedgerSteps())
                .Build();

            var started = await coordinator.StartAsync(Request());
            var finished = await WaitForEnd(store, started.Id);

            finished.State.ShouldBe(RunState.Finished);

            var finding = store.Find(started.Id)!.Findings.ShouldHaveSingleItem();

            finding.Id.ShouldBe("R0-1");
            finding.Status.ShouldBe(FindingStatus.Fixed);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_FindingsAfterARestart_KeepTheirIds()
    {
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(FindingsLedgerSteps())
                .Build();

            var started = await coordinator.StartAsync(Request());
            await WaitForEnd(store, started.Id);

            var before = store.Find(started.Id)!.Findings
                .Select(finding => (finding.Id, finding.Status))
                .ToList();

            using var restarted = new RunCoordinatorBuilder(store).Build();

            var after = restarted.Find(started.Id)!.Findings
                .Select(finding => (finding.Id, finding.Status))
                .ToList();

            after.ShouldBe(before);
            after.ShouldBe([("R0-1", FindingStatus.Fixed)]);

            await Cleared(coordinator, started.Id);
        });
    }

    /// <summary>
    /// Steps whose first review raises a finding the tool numbers R0-1, the fix claims it, and the
    /// next review closes it.
    /// </summary>
    private static PretendSteps FindingsLedgerSteps()
    {
        var reviews = 0;

        return new PretendSteps(step => step switch
        {
            "Review" when reviews++ == 0 => PretendSteps.Fine(step) with
            {
                Verdict = ReviewVerdict.Revise,
                Findings = new StepFindings
                {
                    Reports =
                    [
                        // No Id: the tool gives it R0-1 when it records the step.
                        new FindingReport
                        {
                            Bucket = FindingBucket.MustFix,
                            What = "the reader does not buffer",
                            File = "src/Reader.cs",
                            Line = 2,
                            Breaks = "the card asks for buffering",
                        },
                    ],
                },
            },
            "Review" => PretendSteps.Fine(step) with
            {
                Verdict = ReviewVerdict.Pass,
                Findings = new StepFindings
                {
                    Answers = [new FindingAnswer { Id = "R0-1", Answer = FindingAnswerKind.Fixed }],
                },
            },
            "Fix" => PretendSteps.Fine(step) with
            {
                Findings = new StepFindings
                {
                    Answers =
                    [
                        new FindingAnswer
                        {
                            Id = "R0-1",
                            Answer = FindingAnswerKind.Fixed,
                            Because = "it buffers now",
                        },
                    ],
                },
            },
            _ => PretendSteps.Fine(step),
        });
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
