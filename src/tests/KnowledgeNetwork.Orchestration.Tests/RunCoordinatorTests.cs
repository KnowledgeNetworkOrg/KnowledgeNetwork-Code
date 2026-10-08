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

/// <summary>
/// How a run walks its five steps.
/// </summary>
/// <remarks>
/// The sequencing is the whole subject here, so everything a step actually does is replaced by
/// something that reports an answer immediately. What must hold is that the steps happen in order,
/// and that a failure stops the run <em>visibly</em>: a step nobody will now reach has to look
/// different from one still coming. What one step hands the next is no longer this class's business
/// — the words travel in files, read by the step runner itself.
/// </remarks>
public sealed class RunCoordinatorTests
{
    // Short names for the three origins, so a run's list of steps reads a round to a line.
    private const RunStepOrigin W = RunStepOrigin.Workflow;

    private const RunStepOrigin RL = RunStepOrigin.ReviewLoop;

    private const RunStepOrigin CL = RunStepOrigin.CheckLoop;

    [Fact]
    public async Task StartAsync_EveryStepSucceeds_FinishesWithPullRequest()
    {
        var steps = new PretendSteps(PretendSteps.Fine);
        var landing = new PretendLanding();
        var run = await RunToCompletion(steps, landing);

        Assert.Equal(
            ["Plan", "Edit", "Review", "Check"],
            steps.Ran.ToArray());

        // Everything between prepare, the first step, and land, the last.
        Assert.Equal([1, 2, 3, 4], steps.RanAt.ToArray());

        foreach (var step in run.Steps)
        {
            Assert.Equal(RunStepState.Succeeded, step.State);
        }

        Assert.True(landing.WasAsked);
        Assert.Equal(RunState.Finished, run.State);
        Assert.Null(run.CurrentStep);

        // The pull request is kept on the run rather than only in a sentence, because a link is
        // the one thing a person wants from a finished run and reading it out of prose is silly.
        Assert.Equal(50, run.PullRequestNumber);
        Assert.Equal("https://github.com/someone/some-repo/pull/50", run.PullRequestUrl);

        Assert.Equal("run/31-the-agent-steps-0badcafe", run.Branch);

        // Landing has to know which branch to ask GitHub to merge into, so prepare records it.
        Assert.Equal("main", run.BaseBranch);

        // Land records the commit the branch ended at, asked of the working copy rather than
        // taken from anything landing said, and no session id because it is the tool's own step.
        Assert.Equal(PretendCommits.Head, Step(run, "Land").Commit);
        Assert.Null(Step(run, "Land").SessionId);
    }

    [Fact]
    public async Task StartAsync_LandingFails_FailsRun()
    {
        // Failed rather than finished: calling the run finished would hide that nothing was
        // published.
        var landing = new PretendLanding(new LandingResult
        {
            Succeeded = false,
            Detail = "The branch could not be pushed to GitHub, so nothing was published.",
        });

        // A list with no review, so no draft was opened on the way and any pull request on the run
        // could only have come from landing.
        var run = await RunToCompletion(new PretendSteps(PretendSteps.Fine), landing, workflows: NoReviewList());

        Assert.Equal(RunStepState.Failed, State(run, "Land"));
        Assert.Equal(RunState.Failed, run.State);
        Assert.Null(run.PullRequestUrl);
        Assert.Contains("could not be pushed", Step(run, "Land").Detail);
    }

    [Fact]
    public async Task StartAsync_CheckFails_NeverAsksLanding()
    {
        var landing = new PretendLanding();

        var steps = new PretendSteps(step => step == "Check"
            ? new AgentStepResult { Succeeded = false, Detail = "The check step failed: two tests fail." }
            : PretendSteps.Fine(step));

        var run = await RunToCompletion(steps, landing);

        // The step that makes work public is never even reached. Landing refuses on its own
        // account as well, but a run that failed should not get as far as asking.
        Assert.False(landing.WasAsked);
        Assert.Equal(RunStepState.Waiting, State(run, "Land"));
    }

    [Fact]
    public async Task StartAsync_StepSucceeds_RecordsCommitAndSession()
    {
        var run = await RunToCompletion(new PretendSteps(PretendSteps.Fine));

        var understand = Step(run, "Plan");

        Assert.Equal("abcdef1234567890", understand.Commit);
        Assert.Equal("sess-Plan", understand.SessionId);
    }

    [Fact]
    public async Task StartAsync_StepFails_RecordsCommitAndSession()
    {
        var steps = new PretendSteps(step => step == "Edit"
            ? new AgentStepResult
            {
                Succeeded = false,
                Detail = "The change step failed: the agent finished but changed no files.",
                Commit = "1234567890abcdef",
                SessionId = "sess-failed",
            }
            : PretendSteps.Fine(step));

        var run = await RunToCompletion(steps);

        var change = Step(run, "Edit");

        Assert.Equal("1234567890abcdef", change.Commit);
        Assert.Equal("sess-failed", change.SessionId);
    }

    [Fact]
    public async Task StartAsync_StepThrows_MarksStepFailed()
    {
        // Recorded as a failed step rather than letting the exception lose the run.
        var steps = new PretendSteps(step => step == "Plan"
            ? throw new InvalidOperationException("something unexpected")
            : PretendSteps.Fine(step));

        var run = await RunToCompletion(steps);

        Assert.Equal(RunStepState.Failed, State(run, "Plan"));
        Assert.Contains("something unexpected", Step(run, "Plan").Detail);
    }

    [Fact]
    public async Task StartAsync_MachineSleptDuringAStep_SaysSoInItsSentence()
    {
        // A step that ran while the machine slept must say so, or its long time reads as a slow
        // agent.
        var power = new PretendMachinePower();

        var steps = new PretendSteps(step =>
        {
            if (step == "Plan")
            {
                power.Sleep(TimeSpan.FromHours(6) + TimeSpan.FromMinutes(36));
            }

            return PretendSteps.Fine(step);
        });

        var run = await RunToCompletion(steps, power: power);

        Assert.Equal(
            "The Plan step went fine. The machine slept for 6h 36m during this step.",
            Step(run, "Plan").Detail);
        // Each step is measured from its own start, so the steps after the sleep say nothing.
        Assert.DoesNotContain("slept", Step(run, "Edit").Detail);
    }

    [Fact]
    public async Task StartAsync_SleptUnderAnHour_SaysMinutesOnly()
    {
        var power = new PretendMachinePower();

        var steps = new PretendSteps(step =>
        {
            if (step == "Plan")
            {
                power.Sleep(TimeSpan.FromMinutes(45) + TimeSpan.FromSeconds(50));
            }

            return PretendSteps.Fine(step);
        });

        var run = await RunToCompletion(steps, power: power);

        Assert.EndsWith(" The machine slept for 45m during this step.", Step(run, "Plan").Detail);
    }

    [Fact]
    public async Task StartAsync_SleptUnderAMinute_SaysNothingOfIt()
    {
        // A gap shorter than a person would notice is not worth a sentence.
        var power = new PretendMachinePower();

        var steps = new PretendSteps(step =>
        {
            if (step == "Plan")
            {
                power.Sleep(TimeSpan.FromSeconds(30));
            }

            return PretendSteps.Fine(step);
        });

        var run = await RunToCompletion(steps, power: power);

        Assert.DoesNotContain("slept", Step(run, "Plan").Detail);
    }

    [Fact]
    public async Task StartAsync_StepFailsAfterTheMachineSlept_SaysSoInItsSentence()
    {
        // A step that failed after a sleep still carries the clause, so a person recovering it can
        // tell a long sleep from a slow agent.
        var power = new PretendMachinePower();

        var steps = new PretendSteps(step =>
        {
            if (step == "Plan")
            {
                power.Sleep(TimeSpan.FromHours(6) + TimeSpan.FromMinutes(36));

                return new AgentStepResult
                {
                    Succeeded = false,
                    Detail = "The Plan step could not be run: the agent's connection did not survive.",
                };
            }

            return PretendSteps.Fine(step);
        });

        var run = await RunToCompletion(steps, power: power);

        Assert.Equal(RunStepState.Failed, State(run, "Plan"));
        Assert.EndsWith(
            "The machine slept for 6h 36m during this step.", Step(run, "Plan").Detail);
    }

    [Fact]
    public async Task StartAsync_MachineSleptDuringAStep_RunGoesOn()
    {
        // The agent's process resumes at the wake, so nothing is restarted and the next step runs
        // as it would have without the sleep.
        var power = new PretendMachinePower();

        var steps = new PretendSteps(step =>
        {
            if (step == "Plan")
            {
                power.Sleep(TimeSpan.FromHours(6) + TimeSpan.FromMinutes(36));
            }

            return PretendSteps.Fine(step);
        });

        var run = await RunToCompletion(steps, power: power);

        Assert.Equal(RunState.Finished, run.State);
        Assert.Equal(["Plan", "Edit", "Review", "Check"], steps.Ran.ToArray());
    }

    [Fact]
    public async Task StartAsync_RunLands_ReportsStartedThenPullRequestOpened()
    {
        var reporter = new PretendReporter();

        await RunToCompletion(new PretendSteps(PretendSteps.Fine), new PretendLanding(), reporter);

        // The two moments a person reading the project board cares about. Nothing says Done:
        // merging the pull request closes the issue and GitHub's own automation moves it.
        Assert.Equal([RunMoment.Started, RunMoment.PullRequestOpened], reporter.Told);
    }

    [Fact]
    public async Task StartAsync_StepFails_ReportsStartedThenFailed()
    {
        var reporter = new PretendReporter();

        var steps = new PretendSteps(step => step == "Edit"
            ? new AgentStepResult { Succeeded = false, Detail = "The change step failed." }
            : PretendSteps.Fine(step));

        await RunToCompletion(steps, new PretendLanding(), reporter);

        Assert.Equal([RunMoment.Started, RunMoment.Failed], reporter.Told);
    }

    [Fact]
    public async Task StartAsync_NoPullRequestOpened_ReportsOnlyStarted()
    {
        var reporter = new PretendReporter();

        var landing = new PretendLanding(new LandingResult
        {
            Succeeded = true,
            Detail = "No pull request was opened, because the run ended where it started.",
        });

        await RunToCompletion(new PretendSteps(PretendSteps.Fine), landing, reporter);

        // The run finished correctly and produced nothing to read. Moving the card to a review
        // column would be an invitation to look at something that does not exist.
        Assert.Equal([RunMoment.Started], reporter.Told);
    }

    [Fact]
    public async Task StartAsync_RunFinishes_ClosesEventHub()
    {
        // So a browser tab watching this run's transcript is told the story is over, rather than
        // left waiting on a live tail that will now never arrive.
        var hub = new PretendEventHub();

        var run = await RunToCompletion(new PretendSteps(PretendSteps.Fine), events: hub);

        Assert.Contains(run.Id, hub.Closed);
    }

    [Fact]
    public async Task StartAsync_RunFails_ClosesEventHub()
    {
        var hub = new PretendEventHub();

        var steps = new PretendSteps(step => step == "Edit"
            ? new AgentStepResult { Succeeded = false, Detail = "The change step failed." }
            : PretendSteps.Fine(step));

        var run = await RunToCompletion(steps, events: hub);

        Assert.Contains(run.Id, hub.Closed);
    }

    [Fact]
    public async Task DiscardAsync_FinishedRun_ForgetsEventHub()
    {
        // RunToCompletion always discards the run on its way out, which is what this exercises.
        var hub = new PretendEventHub();

        var run = await RunToCompletion(new PretendSteps(PretendSteps.Fine), events: hub);

        Assert.Contains(run.Id, hub.Forgotten);
    }

    [Fact]
    public async Task StartAsync_DefaultWorkflow_CarriesDefaultList()
    {
        var run = await RunToCompletion(new PretendSteps(PretendSteps.Fine));

        Assert.Equal(
            Workflow.Default.Steps.Select(step => (step.Kind, step.Name, step.Performer)),
            run.Steps.Select(step => (step.Kind, step.Name, step.Performer)));
    }

    [Fact]
    public async Task StartAsync_ListWithTwoChecks_RunsCheckAtEachPosition()
    {
        var steps = new PretendSteps(PretendSteps.Fine);

        var run = await RunToCompletion(
            steps,
            workflows: new ListSource(AgentStepRunnerTests.Kinds(
                RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Check, RunStepKind.Check, RunStepKind.Land)));

        Assert.Equal(["Plan", "Check", "Check"], steps.Ran.ToArray());
        Assert.Equal([1, 2, 3], steps.RanAt.ToArray());
        Assert.Equal(RunState.Finished, run.State);
    }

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
            workflows: new ListSource(AgentStepRunnerTests.Kinds(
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
            workflows: new ListSource(AgentStepRunnerTests.Kinds(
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
            var waiting = await WaitUntil(
                store, started.Id, run => run.Steps.Any(step => step.Name == "Decide"));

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
            var waiting = await WaitUntil(
                store, started.Id, run => run.Steps.Any(step => step.Name == "Decide"));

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
            var waiting = await WaitUntil(
                store, started.Id, run => run.Steps.Any(step => step.Name == "Decide"));

            Assert.Equal(RunState.Idle, waiting.State);

            var decide = waiting.Steps.Single(step => step.Name == "Decide");

            Assert.Equal(RunStepState.Waiting, decide.State);
            Assert.Contains("repeated an earlier finding", decide.Detail);

            await Cleared(coordinator, started.Id);
        });
    }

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
            await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide"));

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
            await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide"));

            await coordinator.AnswerAsync(started.Id, "Go again.", DecideAnswer.ContinueWithFeedback);

            // A second Decide is the bound being reached again: one fresh fix and review round ran
            // before it, which is what restarting the count means.
            await WaitUntil(
                store, started.Id, run => run.Steps.Count(step => step.Name == "Decide") == 2);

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
            await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide"));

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
            await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide"));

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
            await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide"));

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
            await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide"));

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
            await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide"));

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
    public async Task CancelAsync_PausedRun_CancelsFromPausedAndClosesTheDraft()
    {
        // A paused run is still live, so Cancel ends it as any other cancel does (D8): the draft closes.
        await WithFreshStore(async store =>
        {
            var steps = FlaggingOnce();
            var pullRequests = new PretendPullRequests();

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), new DefaultWorkflowSource(), pullRequests: pullRequests);

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide"));

            Assert.True((await coordinator.AnswerAsync(started.Id, "", DecideAnswer.Pause))!.Succeeded);
            Assert.Equal(RunState.Paused, store.Find(started.Id)!.State);

            var decideAt = waiting.Steps.ToList().FindIndex(step => step.Name == "Decide");
            var result = await coordinator.CancelAsync(started.Id);
            var run = store.Find(started.Id)!;

            Assert.True(result!.Succeeded);
            Assert.Equal(RunState.Cancelled, run.State);
            Assert.Equal(
                (decideAt, RunStepState.Paused, StepEvent.Cancel, RunStepState.Cancelled),
                Tuples(store.Moves(run.Id))[^1]);
            Assert.NotNull(pullRequests.Closed);

            await coordinator.DiscardAsync(run.Id);
        });
    }

    [Fact]
    public async Task ResumeAsync_UnknownRun_ReturnsNull()
    {
        // The controller turns null into a 404.
        await WithFreshStore(async store =>
        {
            using var coordinator = NewCoordinator(store);

            Assert.Null(await coordinator.ResumeAsync("nope"));
        });
    }

    [Fact]
    public async Task ResumeAsync_WorkingRun_Refuses()
    {
        // Only a paused run is resting, so a run that is working has nothing to resume.
        await WithFreshStore(async store =>
        {
            using var coordinator = NewCoordinator(store);

            var run = NewStoredRun();
            store.Add(run);

            await AssertResumeRefusedAsync(coordinator, store, run.Id);
        });
    }

    [Fact]
    public async Task ResumeAsync_FailedRun_Refuses()
    {
        // A failed run has ended: Retry brings it back, and Resume must not do it by another name.
        await WithFreshStore(async store =>
        {
            using var coordinator = NewCoordinator(store);

            var run = NewStoredRun().Failed(0, "Preparing the working copy failed.");
            StoredRuns.AddWithMoves(store, run);

            await AssertResumeRefusedAsync(coordinator, store, run.Id);
        });
    }

    [Fact]
    public async Task ResumeAsync_RunWaitingAtADecision_Refuses()
    {
        // A decision that was never paused already offers its three choices, so there is nothing to
        // put back.
        await WithFreshStore(async store =>
        {
            using var coordinator = Coordinated(
                store, FlaggingOnce(), new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), new DefaultWorkflowSource());

            var started = await coordinator.StartAsync(Request());
            await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide"));

            await AssertResumeRefusedAsync(coordinator, store, started.Id);

            Assert.Equal(RunStepState.Waiting, State(store.Find(started.Id)!, "Decide"));

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task RetryAsync_PausedRun_Refuses()
    {
        // A paused run has not ended, so Retry must not reopen its draft: only Resume leaves Paused.
        await WithFreshStore(async store =>
        {
            using var coordinator = Coordinated(
                store, FlaggingOnce(), new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), new DefaultWorkflowSource());

            var paused = await PausedAtADecide(coordinator, store);
            var before = store.Moves(paused.Id).Count;

            var result = await coordinator.RetryAsync(paused.Id);

            Assert.NotNull(result);
            Assert.False(result.Succeeded);
            Assert.Contains("has not ended", result.Detail);
            Assert.Equal(before, store.Moves(paused.Id).Count);
            Assert.Equal(RunState.Paused, store.Find(paused.Id)!.State);

            await Cleared(coordinator, paused.Id);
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

    [Fact]
    public async Task RetryAsync_RunCancelledWhilePaused_ReturnsToItsDecision()
    {
        // A run cancelled while paused comes back to its decision, not to a step it never ran.
        await WithFreshStore(async store =>
        {
            var steps = FlaggingOnce();
            var pullRequests = new PretendPullRequests();

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), new DefaultWorkflowSource(), pullRequests: pullRequests);

            var (id, decideAt) = await PausedCancelledAndRetried(coordinator, store);
            var run = store.Find(id)!;

            Assert.Equal(RunState.Idle, run.State);
            Assert.Equal(RunStepState.Waiting, run.Steps[decideAt].State);
            Assert.Equal(2, run.Steps[decideAt].Attempt);
            Assert.NotNull(run.Steps[decideAt].StartedAt);
            Assert.Equal("scope: Is this too broad?", run.Steps[decideAt].Detail);
            Assert.Equal(
                [
                    (decideAt, RunStepState.Waiting, StepEvent.Pause, RunStepState.Paused),
                    (decideAt, RunStepState.Paused, StepEvent.Cancel, RunStepState.Cancelled),
                    (decideAt, RunStepState.Cancelled, StepEvent.Retry, RunStepState.Waiting),
                ],
                Tuples(store.Moves(id)).Where(move => move.Position == decideAt));
            Assert.Equal(("someone/some-repo", 50), pullRequests.Reopened);
            Assert.Equal(["Plan", "Edit", "Review"], steps.Ran.ToArray());

            await Cleared(coordinator, id);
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
                Tuples(store.Moves(id)).Where(move => move.Position == decideAt).Last());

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
            var waiting = await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide"));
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
            await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide"));

            await coordinator.AnswerAsync(started.Id, "Go again.", DecideAnswer.ContinueWithFeedback);

            var waiting = await WaitUntil(
                store, started.Id, run => run.Steps.Count(step => step.Name == "Decide") == 2);

            var decideAt = waiting.Steps.ToList().FindLastIndex(step => step.Name == "Decide");
            var decide = waiting.Steps[decideAt];

            Assert.Equal(RunStepOrigin.CheckLoop, decide.Origin);
            Assert.Equal(6, decide.Round);
            Assert.Equal(RunState.Idle, waiting.State);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_CheckSaysBlocked_WaitsAtADecideWithoutAFix()
    {
        // A Check blocked by the machine runs no Fix: the run goes straight to the check loop's
        // Decide, whatever the round, because no fix can help.
        await WithFreshStore(async store =>
        {
            var landing = new PretendLanding();

            using var coordinator = Coordinated(
                store, Checking(CheckVerdict.Blocked), new PretendPersonSteps(), landing,
                new PretendWorkspaces(), NoReviewList());

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide"));

            var checkAt = waiting.Steps.ToList().FindIndex(step => step.Kind == RunStepKind.Check);
            var decideAt = waiting.Steps.ToList().FindIndex(step => step.Name == "Decide");

            Assert.Equal(RunStepState.FixRequested, waiting.Steps[checkAt].State);
            Assert.Equal(CheckVerdict.Blocked, waiting.Steps[checkAt].CheckVerdict);
            Assert.Equal(
                [
                    (checkAt, RunStepState.Waiting, StepEvent.Start, RunStepState.Running),
                    (checkAt, RunStepState.Running, StepEvent.RequestFix, RunStepState.FixRequested),
                ],
                Tuples(store.Moves(started.Id)).Where(move => move.Position == checkAt));

            // The Decide sits directly after the Check: no Fix was inserted between them.
            Assert.Equal(checkAt + 1, decideAt);
            Assert.Equal(RunStepOrigin.CheckLoop, waiting.Steps[decideAt].Origin);
            Assert.Equal(0, waiting.Steps[decideAt].Round);
            Assert.Equal(
                "The check was blocked by something outside the change, so no fix was tried.",
                waiting.Steps[decideAt].Detail);
            Assert.Equal(RunState.Idle, waiting.State);
            Assert.False(landing.WasAsked);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_CheckEnds_RecordsItsVerdict()
    {
        // The Check's answer is stored on its step, so a restart can tell a decision raised by a
        // blocked Check from one raised by a failed one without reading the Check's words back.
        await WithFreshStore(async store =>
        {
            using var coordinator = Coordinated(
                store, Checking(CheckVerdict.Fail, CheckVerdict.Pass), new PretendPersonSteps(),
                new PretendLanding(), new PretendWorkspaces(), NoReviewList());

            var started = await coordinator.StartAsync(Request());
            var finished = await WaitUntil(store, started.Id, run => run.State is RunState.Finished or RunState.Failed);

            var checks = finished.Steps.Where(step => step.Kind == RunStepKind.Check).ToList();

            Assert.Equal(RunState.Finished, finished.State);
            Assert.Equal([CheckVerdict.Fail, CheckVerdict.Pass], checks.Select(step => step.CheckVerdict));

            await coordinator.DiscardAsync(started.Id);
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
            await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide"));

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
            await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide"));
            await coordinator.AnswerAsync(started.Id, "The machine is fixed.", DecideAnswer.ContinueWithFeedback);

            var waiting = await WaitUntil(
                store, started.Id, run => run.Steps.Count(step => step.Name == "Decide") == 2);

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
            var waiting = await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide"));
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
            var waiting = await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide"));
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
            await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide"));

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
    public async Task CancelAsync_WaitingAtADecide_CancelsTheRun()
    {
        // The decision is a person's step like any gate: Cancel reaches it, and leaves the run
        // cancelled, not failed.
        await WithFreshStore(async store =>
        {
            var steps = FlaggingOnce();
            var workspaces = new PretendWorkspaces();
            var pullRequests = new PretendPullRequests();
            var events = new PretendEventHub();

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), new PretendLanding(),
                workspaces, new DefaultWorkflowSource(), events: events, pullRequests: pullRequests);

            var started = await coordinator.StartAsync(Request());
            await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide"));

            var result = await coordinator.CancelAsync(started.Id);

            Assert.NotNull(result);
            Assert.True(result.Succeeded);

            var cancelled = store.Find(started.Id)!;

            Assert.Equal(RunState.Cancelled, cancelled.State);
            Assert.Equal(RunStepState.Cancelled, State(cancelled, "Decide"));
            Assert.Empty(steps.CancelledAt);
            Assert.Empty(workspaces.Released);
            Assert.Equal(("someone/some-repo", 50), pullRequests.Closed);
            Assert.Contains(started.Id, events.Closed);

            // Nothing answers a cancelled decision afterwards.
            var answer = await coordinator.AnswerAsync(started.Id, "Go on.", DecideAnswer.ContinueWithFeedback);

            Assert.NotNull(answer);
            Assert.False(answer.Succeeded);

            await coordinator.DiscardAsync(started.Id);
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
            var waiting = await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide"));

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
    public async Task AnswerAsync_ContinueWithFeedback_KeepsCountingRounds()
    {
        // The rounds go on counting across a decision; only the bound counts from the decision.
        await WithFreshStore(async store =>
        {
            using var coordinator = Coordinated(
                store, Reviewing(ReviewVerdict.Revise), new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), OneReview(maxFixes: 2));

            var started = await coordinator.StartAsync(Request());
            await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide"));

            Assert.True((await coordinator.AnswerAsync(started.Id, "Go again.", DecideAnswer.ContinueWithFeedback))!.Succeeded);

            var waiting = await WaitUntil(
                store, started.Id, run => run.Steps.Count(step => step.Name == "Decide") == 2);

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
            var waiting = await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide"));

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
    public async Task StartAsync_FirstReviewRaisesAFlag_WaitsAtADecideAtRoundZero()
    {
        // The workflow's own Review raised the flag, before the loop's first round.
        await WithFreshStore(async store =>
        {
            using var coordinator = Coordinated(
                store, FlaggingOnce(), new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), new DefaultWorkflowSource());

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide"));

            Assert.Equal(
                [("Review", W, null), ("Decide", RL, 0), ("Check", W, null), ("Land", W, null)],
                Marks(waiting));

            Assert.True((await coordinator.AnswerAsync(started.Id, "Go on.", DecideAnswer.ContinueWithFeedback))!.Succeeded);

            var finished = await WaitUntil(store, started.Id, run => run.State is RunState.Finished or RunState.Failed);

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
            var waiting = await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide"));

            Assert.Null(Step(waiting, "Decide").Decision);

            Assert.True((await coordinator.AnswerAsync(started.Id, "Go on.", DecideAnswer.ContinueWithFeedback))!.Succeeded);

            var finished = await WaitUntil(store, started.Id, run => run.State is RunState.Finished or RunState.Failed);

            Assert.Equal(DecideAnswer.ContinueWithFeedback, Step(finished, "Decide").Decision);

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
            await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide"));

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
            await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide"));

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
            await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide"));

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
            Assert.Equal(StepEvent.Answer, store.Moves(started.Id).Last(move => move.Position == 2).Event);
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

            var started = await AtADecisionByHand(coordinator, store, "Decide");

            Assert.True((await coordinator.AnswerAsync(started.Id, "Go on.", DecideAnswer.ContinueWithFeedback))!.Succeeded);

            var finished = await WaitUntil(store, started.Id, run => run.State is RunState.Finished or RunState.Failed);

            Assert.Equal(RunState.Finished, finished.State);
            Assert.Equal(6, finished.Steps.Count);
            Assert.Contains("no review", Assert.Single(logger.Entries, entry => entry.Level == LogLevel.Warning).Message);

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

            var started = await AtADecisionByHand(coordinator, store, "Wait here");

            Assert.True((await coordinator.AnswerAsync(started.Id, "Take it as it is.", DecideAnswer.ContinueWithoutResolution))!.Succeeded);

            var finished = await WaitUntil(store, started.Id, run => run.State is RunState.Finished or RunState.Failed);

            Assert.Equal(StepEvent.ContinueWithoutResolution, store.Moves(started.Id).Last(move => move.Position == 2).Event);
            Assert.Equal(DecideAnswer.ContinueWithoutResolution, Step(finished, "Wait here").Decision);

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
                new PretendWorkspaces(), TwoWorkflowReviews(maxFixes: 2));

            var started = await coordinator.StartAsync(Request());
            await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide"));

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
    public async Task StartAsync_ReviewAsksForChanges_InsertedStepsCopyAgentAndModel()
    {
        // Whoever a person chose to fix and to review keeps doing so every round: each inserted
        // step takes its agent and model from the step of its kind before it.
        var steps = Reviewing(ReviewVerdict.Revise, ReviewVerdict.Pass);

        var run = await RunToCompletion(
            steps,
            workflows: new ListSource(
            [
                new() { Kind = RunStepKind.Prepare, Name = "Prepare", Performer = RunPerformer.Tool },
                new() { Kind = RunStepKind.Edit, Name = "Edit", Performer = RunPerformer.Agent, Model = "haiku" },
                new()
                {
                    Kind = RunStepKind.Review,
                    Name = "Review",
                    Performer = RunPerformer.Agent,
                    Agent = "claude",
                    Model = "reviewer",
                    MaxFixes = 5,
                },
                new() { Kind = RunStepKind.Land, Name = "Land", Performer = RunPerformer.Tool },
            ]));

        Assert.Equal(
            new (string?, string?)[] { ("claude", "haiku"), ("claude", "reviewer") },
            run.Steps.Skip(3).Take(2).Select(step => (step.Agent, step.Model)));
    }

    [Fact]
    public async Task StartAsync_NoChoiceBothAvailable_ReviewsUnderOpencodeAndTheRestUnderClaudeSonnet()
    {
        // The review is independent of the writing by default: the other agent reviews, each with
        // its own configured model, and the board's preselection is the same rule.
        var run = await RunToCompletion(
            new PretendSteps(PretendSteps.Fine), agents: BothAgents(), agentModels: BothListed());

        Assert.Equal("claude", run.Agent);
        Assert.Equal(("opencode", "opencode/big-pickle"), AskedFor(run, "Review"));

        foreach (var name in new[] { "Plan", "Edit", "Check" })
        {
            Assert.Equal(("claude", "sonnet"), AskedFor(run, name));
        }
    }

    [Fact]
    public async Task StartAsync_OpencodeUnavailable_ReviewsFallBackToClaude()
    {
        // With no other agent to ask, the reviewer is a fresh session of the same one.
        var run = await RunToCompletion(
            new PretendSteps(PretendSteps.Fine),
            agents: BothAgents(),
            agentModels: new PretendAgentModels(
                PretendAgentModels.Claude,
                PretendAgentModels.Unavailable(PretendAgentModels.Opencode, "'opencode models' printed no models.")));

        Assert.Equal(("claude", "sonnet"), AskedFor(run, "Review"));
        Assert.Equal(("claude", "sonnet"), AskedFor(run, "Edit"));
    }

    [Fact]
    public async Task StartAsync_AgentIsOpencodeAndNoReviewer_ReviewsUnderClaude()
    {
        // "The other agent" is the other way round when opencode writes.
        var run = await RunToCompletion(
            new PretendSteps(PretendSteps.Fine),
            request: Request() with { Agent = "opencode" },
            agents: BothAgents(),
            agentModels: BothListed());

        Assert.Equal("opencode", run.Agent);
        Assert.Equal(("opencode", "opencode/big-pickle"), AskedFor(run, "Edit"));
        Assert.Equal(("claude", "sonnet"), AskedFor(run, "Review"));
    }

    [Fact]
    public async Task StartAsync_ClaudeUnavailableAndAgentIsOpencode_EveryAgentStepAsksOpencode()
    {
        // The startup check says a run that uses opencode can still start without Claude Code; the
        // reviewer follows to opencode too, because there is no other available agent to ask.
        var run = await RunToCompletion(
            new PretendSteps(PretendSteps.Fine),
            request: Request() with { Agent = "opencode" },
            agents: BothAgents(),
            agentModels: new PretendAgentModels(
                PretendAgentModels.Unavailable(
                    PretendAgentModels.Claude, "Could not start 'claude'. Is it installed and on PATH?"),
                PretendAgentModels.Opencode));

        Assert.Equal("opencode", run.Agent);

        foreach (var name in new[] { "Plan", "Edit", "Review", "Check" })
        {
            Assert.Equal(("opencode", "opencode/big-pickle"), AskedFor(run, name));
        }
    }

    [Fact]
    public async Task StartAsync_ClaudeUnavailableAndNoAgentNamed_RefusedNamingClaude()
    {
        // Claude Code is the default agent, so a start that names none is refused while it is missing.
        await WithFreshStore(async store =>
        {
            using var coordinator = NewCoordinator(
                store,
                agents: BothAgents(),
                agentModels: new PretendAgentModels(
                    PretendAgentModels.Unavailable(
                        PretendAgentModels.Claude, "Could not start 'claude'. Is it installed and on PATH?"),
                    PretendAgentModels.Opencode));

            var refused = await Assert.ThrowsAsync<ArgumentException>(() => coordinator.StartAsync(Request()));

            Assert.Equal(
                "Agent 'claude' is not available. Could not start 'claude'. Is it installed and on PATH?",
                refused.Message);
            Assert.Empty(store.All());
        });
    }

    [Fact]
    public async Task StartAsync_ExplicitChoice_StampedAsGiven()
    {
        // What "Done when" asks for: opencode and one of its models write, Claude Code with opus
        // reviews, and each step says so.
        var run = await RunToCompletion(
            new PretendSteps(PretendSteps.Fine),
            request: Request() with
            {
                Agent = "opencode",
                Model = "anthropic/claude-sonnet-4-5",
                Reviewer = "claude",
                ReviewerModel = "opus",
            },
            agents: BothAgents(),
            agentModels: BothListed());

        Assert.Equal("opencode", run.Agent);
        Assert.Equal(("claude", "opus"), AskedFor(run, "Review"));

        foreach (var name in new[] { "Plan", "Edit", "Check" })
        {
            Assert.Equal(("opencode", "anthropic/claude-sonnet-4-5"), AskedFor(run, name));
        }

        // Tool steps are not the agent's, so the choice is not written on them.
        Assert.Equal((null, null), AskedFor(run, "Prepare"));
        Assert.Equal((null, null), AskedFor(run, "Land"));
    }

    [Fact]
    public async Task StartAsync_ModelInAnotherCase_StoredAsTheAgentSpellsIt()
    {
        var run = await RunToCompletion(
            new PretendSteps(PretendSteps.Fine),
            request: Request() with { Model = "Opus" },
            agents: BothAgents(),
            agentModels: BothListed());

        Assert.Equal(("claude", "opus"), AskedFor(run, "Edit"));
    }

    [Fact]
    public async Task StartAsync_StepNamesItsOwnAgent_KeepsItsAgentAndModel()
    {
        // The step's own name wins over the choice made at start. A model belongs to its agent, so
        // a step that names only its agent keeps a null model, meaning that agent's own default.
        var run = await RunToCompletion(
            new PretendSteps(PretendSteps.Fine),
            request: Request() with { Agent = "opencode", Reviewer = "opencode" },
            agents: BothAgents(),
            agentModels: BothListed(),
            workflows: new ListSource(
            [
                new() { Kind = RunStepKind.Prepare, Name = "Prepare", Performer = RunPerformer.Tool },
                new() { Kind = RunStepKind.Plan, Name = "Plan", Performer = RunPerformer.Agent },
                new() { Kind = RunStepKind.Edit, Name = "Edit", Performer = RunPerformer.Agent, Agent = "claude", Model = "haiku" },
                new() { Kind = RunStepKind.Review, Name = "Review", Performer = RunPerformer.Agent, Agent = "claude" },
                new() { Kind = RunStepKind.Land, Name = "Land", Performer = RunPerformer.Tool },
            ]));

        Assert.Equal(("opencode", "opencode/big-pickle"), AskedFor(run, "Plan"));
        Assert.Equal(("claude", "haiku"), AskedFor(run, "Edit"));
        Assert.Equal(("claude", null), AskedFor(run, "Review"));
    }

    [Fact]
    public async Task StartAsync_StepNamesOnlyItsOwnModel_KeepsItUnderTheChosenAgent()
    {
        var run = await RunToCompletion(
            new PretendSteps(PretendSteps.Fine),
            agents: BothAgents(),
            agentModels: BothListed(),
            workflows: new ListSource(
            [
                new() { Kind = RunStepKind.Prepare, Name = "Prepare", Performer = RunPerformer.Tool },
                new() { Kind = RunStepKind.Edit, Name = "Edit", Performer = RunPerformer.Agent, Model = "haiku" },
                new() { Kind = RunStepKind.Land, Name = "Land", Performer = RunPerformer.Tool },
            ]));

        Assert.Equal(("claude", "haiku"), AskedFor(run, "Edit"));
    }

    [Fact]
    public async Task StartAsync_StepNamesOnlyAModelInAnotherCase_StoredAsTheAgentSpellsIt()
    {
        // Matched without case, like a model chosen at start, and stored the same way: opencode
        // does not take "OpenCode/Big-Pickle" for "opencode/big-pickle", so the step must not keep
        // the workflow's spelling.
        var run = await RunToCompletion(
            new PretendSteps(PretendSteps.Fine),
            request: Request() with { Agent = "opencode" },
            agents: BothAgents(),
            agentModels: BothListed(),
            workflows: new ListSource(
            [
                new() { Kind = RunStepKind.Prepare, Name = "Prepare", Performer = RunPerformer.Tool },
                new() { Kind = RunStepKind.Edit, Name = "Edit", Performer = RunPerformer.Agent, Model = " OpenCode/Big-Pickle " },
                new() { Kind = RunStepKind.Review, Name = "Review", Performer = RunPerformer.Agent, Model = "SONNET" },
                new() { Kind = RunStepKind.Land, Name = "Land", Performer = RunPerformer.Tool },
            ]));

        Assert.Equal(("opencode", "opencode/big-pickle"), AskedFor(run, "Edit"));
        Assert.Equal(("claude", "sonnet"), AskedFor(run, "Review"));
    }

    [Fact]
    public async Task StartAsync_StepNamesItsOwnAgentAndAModelItLacks_StillStarts()
    {
        // The workflow configured that pairing itself, so it is not second-guessed: the step goes
        // ahead as written and fails at the step if it must.
        var run = await RunToCompletion(
            new PretendSteps(PretendSteps.Fine),
            agents: BothAgents(),
            agentModels: BothListed(),
            workflows: new ListSource(
            [
                new() { Kind = RunStepKind.Prepare, Name = "Prepare", Performer = RunPerformer.Tool },
                new() { Kind = RunStepKind.Edit, Name = "Edit", Performer = RunPerformer.Agent, Agent = "opencode", Model = "opus" },
                new() { Kind = RunStepKind.Land, Name = "Land", Performer = RunPerformer.Tool },
            ]));

        Assert.Equal(("opencode", "opus"), AskedFor(run, "Edit"));
    }

    [Fact]
    public async Task StartAsync_ReviewWithoutABound_InsertsNothing()
    {
        // Only a Review that carries a bound starts a loop. Any other lets a REVISE stand, as a
        // review always did before the loop, and the run moves on.
        var steps = Reviewing(ReviewVerdict.Revise);

        var run = await RunToCompletion(
            steps,
            workflows: new ListSource(AgentStepRunnerTests.Kinds(
                RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Edit, RunStepKind.Review, RunStepKind.Land)));

        Assert.Equal(["Plan", "Edit", "Review"], steps.Ran.ToArray());
        Assert.Equal(RunState.Finished, run.State);
    }

    [Fact]
    public async Task StartAsync_CheckFailsThenPasses_InsertsOneFixAndCheck()
    {
        // A Check that says FAIL is fixed and checked again, directly after it and in its stage,
        // and a PASS ends the loop. The failed Check is recorded as fix requested, which is not failed,
        // so the run can still land; its sentence says what comes next.
        var steps = Checking(CheckVerdict.Fail, CheckVerdict.Pass);
        var landing = new PretendLanding();

        var run = await RunToCompletion(steps, landing);

        Assert.Equal(
            ["Prepare", "Plan", "Edit", "Review", "Check", "Fix", "Check", "Land"],
            run.Steps.Select(step => step.Name));

        Assert.Equal(
            [RunStepKind.Check, RunStepKind.Edit, RunStepKind.Check],
            run.Steps.Skip(4).Take(3).Select(step => step.Kind));

        Assert.Equal(
            [RunStage.Review, RunStage.Review, RunStage.Review, RunStage.Delivery],
            run.Steps.Skip(4).Select(step => step.Stage));

        Assert.Equal(["Plan", "Edit", "Review", "Check", "Fix", "Check"], steps.Ran.ToArray());
        Assert.Equal([1, 2, 3, 4, 5, 6], steps.RanAt.ToArray());

        Assert.Equal(
            "The check step failed: check 1 fails. A fix and another check follow.",
            run.Steps[4].Detail);

        Assert.Equal(RunStepState.FixRequested, run.Steps[4].State);
        Assert.All(
            run.Steps.Where((_, position) => position != 4),
            step => Assert.Equal(RunStepState.Succeeded, step.State));
        Assert.Equal(RunState.Finished, run.State);
        Assert.Null(run.CurrentPosition);
        Assert.True(landing.WasAsked);
    }

    [Fact]
    public async Task StartAsync_CheckNeverPasses_WaitsAtADecideAfterTheThirdFixIsChecked()
    {
        // Three fixes, then the Check after the third stops the run at a Decide rather than failing
        // it (#195): every Check is fix requested, the Decide carries the check loop's origin and
        // round, the run is idle, and the draft and transcript stay open.
        await WithFreshStore(async store =>
        {
            var steps = Checking(CheckVerdict.Fail);
            var landing = new PretendLanding();
            var pullRequests = new PretendPullRequests();
            var events = new PretendEventHub();

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), landing,
                new PretendWorkspaces(), new DefaultWorkflowSource(),
                events: events, pullRequests: pullRequests);

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide"));

            Assert.Equal(
                ["Plan", "Edit", "Review", "Check", "Fix", "Check", "Fix", "Check", "Fix", "Check"],
                steps.Ran.ToArray());

            Assert.All(
                waiting.Steps.Where(step => step.Kind == RunStepKind.Check),
                check => Assert.Equal(RunStepState.FixRequested, check.State));

            var decideAt = waiting.Steps.ToList().FindIndex(step => step.Name == "Decide");
            var decide = waiting.Steps[decideAt];

            Assert.Equal(RunStepKind.Approve, decide.Kind);
            Assert.Equal(RunPerformer.Person, decide.Performer);
            Assert.Equal(RunStepOrigin.CheckLoop, decide.Origin);
            Assert.Equal(3, decide.Round);
            Assert.Equal(waiting.Steps[decideAt - 1].Stage, decide.Stage);
            Assert.Equal(RunStepState.Waiting, decide.State);
            Assert.NotNull(decide.StartedAt);
            Assert.Equal("Three rounds of fixes did not make the check pass.", decide.Detail);

            Assert.Equal(RunState.Idle, waiting.State);
            Assert.False(landing.WasAsked);
            Assert.Null(pullRequests.Closed);
            Assert.DoesNotContain(started.Id, events.Closed);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_CheckGivesNoVerdict_FailsWithoutInserting()
    {
        // Only a FAIL is retried. A check that said neither PASS nor FAIL fails the run at once,
        // because running it again would not change anything.
        var steps = Checking(verdicts: null);
        var landing = new PretendLanding();

        var run = await RunToCompletion(steps, landing);

        Assert.Equal(
            ["Prepare", "Plan", "Edit", "Review", "Check", "Land"],
            run.Steps.Select(step => step.Name));

        Assert.Equal(["Plan", "Edit", "Review", "Check"], steps.Ran.ToArray());
        Assert.Equal(RunStepState.Failed, State(run, "Check"));
        Assert.Equal(RunStepState.Waiting, State(run, "Land"));
        Assert.False(landing.WasAsked);
    }

    [Fact]
    public async Task StartAsync_CheckFails_InsertedStepsCopyAgentAndModel()
    {
        // Whoever was chosen to write fixes what the check found, and the check runs again as it
        // was chosen: each inserted step takes its agent and model from the step of its kind
        // before it.
        var steps = Checking(CheckVerdict.Fail, CheckVerdict.Pass);

        var run = await RunToCompletion(
            steps,
            workflows: new ListSource(
            [
                new() { Kind = RunStepKind.Prepare, Name = "Prepare", Performer = RunPerformer.Tool },
                new() { Kind = RunStepKind.Edit, Name = "Edit", Performer = RunPerformer.Agent, Model = "haiku" },
                new()
                {
                    Kind = RunStepKind.Check,
                    Name = "Check",
                    Performer = RunPerformer.Agent,
                    Agent = "claude",
                    Model = "checker",
                },
                new() { Kind = RunStepKind.Land, Name = "Land", Performer = RunPerformer.Tool },
            ]));

        Assert.Equal(
            new (string?, string?)[] { ("claude", "haiku"), ("claude", "checker") },
            run.Steps.Skip(3).Take(2).Select(step => (step.Agent, step.Model)));

        // The Check sat in Implementation, with no review before it, and its loop stays there.
        Assert.Equal(
            [RunStage.Implementation, RunStage.Implementation, RunStage.Implementation],
            run.Steps.Skip(2).Take(3).Select(step => step.Stage));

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
                ]));

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide"));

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
    public async Task StartAsync_CheckLoop_MarksItsRounds()
    {
        var run = await RunToCompletion(Checking(CheckVerdict.Fail, CheckVerdict.Fail, CheckVerdict.Pass));

        Assert.Equal(RunState.Finished, run.State);
        Assert.Equal(
            [
                ("Check", W, null),
                ("Fix", CL, 1), ("Check", CL, 1),
                ("Fix", CL, 2), ("Check", CL, 2),
                ("Land", W, null),
            ],
            Marks(run, 4));
    }

    [Fact]
    public async Task StartAsync_WorkflowCheckEditCheck_GetsAFullCheckLoop()
    {
        // The workflow's Edit between two Checks is not a round the Check loop spent, so the second
        // Check gets all three Fixes, then asks the person at its bound (#195).
        await WithFreshStore(async store =>
        {
            var steps = Checking(CheckVerdict.Pass, CheckVerdict.Fail);
            var landing = new PretendLanding();

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), landing, new PretendWorkspaces(),
                new ListSource(AgentStepRunnerTests.Kinds(
                    RunStepKind.Prepare,
                    RunStepKind.Plan,
                    RunStepKind.Check,
                    RunStepKind.Edit,
                    RunStepKind.Check,
                    RunStepKind.Land)));

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide"));

            Assert.Equal(
                ["Plan", "Check", "Edit", "Check", "Fix", "Check", "Fix", "Check", "Fix", "Check"],
                steps.Ran.ToArray());
            Assert.Equal(RunState.Idle, waiting.State);
            Assert.False(landing.WasAsked);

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
    /// A run with an approve step stops where it is: the step waits, the run is idle, and nothing
    /// after it has happened. Only an answer moves it.
    /// </summary>
    [Fact]
    public async Task StartAsync_ListWithAnApprove_StopsThereWaitingAndIdle()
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
            var waiting = await WaitUntil(
                store, started.Id, run => Step(run, "Approve").StartedAt is not null);

            Assert.Equal(RunState.Idle, waiting.State);
            Assert.Equal(RunStepState.Waiting, State(waiting, "Approve"));
            Assert.NotNull(Step(waiting, "Approve").StartedAt);

            // Nothing after the gate has run, and the machine never answers it itself.
            Assert.Equal(["Plan"], steps.Ran.ToArray());
            Assert.False(landing.WasAsked);
            Assert.Empty(person.Answered);
            Assert.Equal(RunStepState.Waiting, State(waiting, "Edit"));

            await Cleared(coordinator, started.Id);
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
                Tuples(store.Moves(started.Id)).Where(move => move.Position == approve));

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

    [Fact]
    public async Task CancelAsync_DuringEdit_CancelsEditAndLeavesTheRestWaiting()
    {
        // A cancel is an ending, not a fault: Edit reads cancelled with its sentence, nothing after
        // it will happen, nothing is published, and the working copy stays for a person to look
        // inside — and for a retry to start from.
        await WithFreshStore(async store =>
        {
            var steps = new WaitingSteps(store, "Edit");
            var landing = new PretendLanding();
            var workspaces = new PretendWorkspaces();
            var events = new PretendEventHub();

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), landing, workspaces,
                new DefaultWorkflowSource(), events: events);

            var (run, result) = await CancelDuringEdit(store, coordinator, steps);

            Assert.NotNull(result);
            Assert.True(result.Succeeded);

            Assert.Equal(RunState.Cancelled, run.State);
            Assert.NotNull(run.FinishedAt);
            Assert.Equal(RunStepState.Succeeded, State(run, "Plan"));
            Assert.Equal(RunStepState.Cancelled, State(run, "Edit"));
            Assert.Equal(RunEdits.CancelledByAPerson, Step(run, "Edit").Detail);
            Assert.Equal(RunStepState.Waiting, State(run, "Review"));
            Assert.Equal(RunStepState.Waiting, State(run, "Check"));
            Assert.Equal(RunStepState.Waiting, State(run, "Land"));

            Assert.False(landing.WasAsked);
            Assert.Empty(workspaces.Released);
            Assert.Contains(run.Id, events.Closed);

            // D1: the cancel is the last move, and its commit is where the attempt ended.
            Assert.Equal(
                (2, RunStepState.Running, StepEvent.Cancel, RunStepState.Cancelled),
                Tuples(store.Moves(run.Id))[^1]);
            Assert.Equal(WaitingSteps.CancelCommit, store.Moves(run.Id)[^1].BranchCommit);

            await coordinator.DiscardAsync(run.Id);
        });
    }

    [Fact]
    public async Task CancelAsync_DuringEdit_CancelsTheStepsOwnToken()
    {
        // The cancel reaches the work, not only the record: the token the agent step was handed is
        // the one cancelled, and cancelling it is what kills the agent's process tree.
        await WithFreshStore(async store =>
        {
            var steps = new WaitingSteps(store, "Edit");

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), new PretendLanding(), new PretendWorkspaces(),
                new DefaultWorkflowSource());

            var (run, _) = await CancelDuringEdit(store, coordinator, steps);

            Assert.True(steps.Handed.IsCancellationRequested);
            Assert.True(steps.Rested);

            await coordinator.DiscardAsync(run.Id);
        });
    }

    [Fact]
    public async Task CancelAsync_DuringEdit_RecordsOnlyOnceTheWorkIsAtRest()
    {
        // Recorded any earlier, a step still unwinding could write over the cancel, or publish into
        // a transcript that had already been closed.
        await WithFreshStore(async store =>
        {
            var steps = new WaitingSteps(store, "Edit");

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), new PretendLanding(), new PretendWorkspaces(),
                new DefaultWorkflowSource());

            var (run, _) = await CancelDuringEdit(store, coordinator, steps);

            Assert.Equal(RunStepState.Running, steps.StoredWhileUnwinding);
            Assert.True(steps.RestedWhenAskedToRecord);
            Assert.Equal(RunStepState.Cancelled, State(run, "Edit"));

            await coordinator.DiscardAsync(run.Id);
        });
    }

    [Fact]
    public async Task CancelAsync_DuringEdit_CommitsWhatTheAgentLeftBeforeTheRowRecordsIt()
    {
        // Nothing an attempt did is thrown away (ADR-003): what the agent left is committed before
        // the row says cancelled, and the step keeps that commit as its checkpoint.
        await WithFreshStore(async store =>
        {
            var steps = new WaitingSteps(store, "Edit");

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), new PretendLanding(), new PretendWorkspaces(),
                new DefaultWorkflowSource());

            var (run, _) = await CancelDuringEdit(store, coordinator, steps);

            Assert.Equal([2], steps.CancelledAt.ToArray());
            Assert.Equal(RunStepState.Running, steps.StoredWhenAskedToRecord);
            Assert.Equal(WaitingSteps.CancelCommit, Step(run, "Edit").Commit);

            await coordinator.DiscardAsync(run.Id);
        });
    }

    [Fact]
    public async Task CancelAsync_DuringEdit_ReportsNoMoment()
    {
        // A cancel is not one of the mapped moments, so the card stays where the run's start put it.
        await WithFreshStore(async store =>
        {
            var steps = new WaitingSteps(store, "Edit");
            var reporter = new PretendReporter();

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), new PretendLanding(), new PretendWorkspaces(),
                new DefaultWorkflowSource(), reporter);

            var (run, _) = await CancelDuringEdit(store, coordinator, steps);

            Assert.Equal([RunMoment.Started], reporter.Told);

            await coordinator.DiscardAsync(run.Id);
        });
    }

    [Fact]
    public async Task CancelAsync_DraftOpen_ClosesIt()
    {
        // No pull request is opened by a cancel, and a draft already open is closed the way a
        // failure closes it (#144), rather than left asking to be reviewed.
        await WithFreshStore(async store =>
        {
            var steps = new WaitingSteps(store, "Edit");
            var pullRequests = new PretendPullRequests();

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), new PretendLanding(), new PretendWorkspaces(),
                new ListSource(AgentStepRunnerTests.Kinds(
                    RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Review, RunStepKind.Edit, RunStepKind.Land)),
                pullRequests: pullRequests);

            var (run, _) = await CancelDuringEdit(store, coordinator, steps);

            Assert.Equal(("someone/some-repo", 50), pullRequests.Closed);
            Assert.DoesNotContain("ready", pullRequests.Calls);
            Assert.Equal(RunStepState.Cancelled, State(run, "Edit"));
            Assert.Contains("The draft pull request was closed.", Step(run, "Edit").Detail);

            await coordinator.DiscardAsync(run.Id);
        });
    }

    [Fact]
    public async Task CancelAsync_WhileTheDraftOpens_LetsItOpenThenClosesIt()
    {
        // gh cut off part-way would open a draft nothing records, so nothing would close it.
        await WithFreshStore(async store =>
        {
            var opening = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var steps = new PretendSteps(PretendSteps.Fine);

            var pullRequests = new PretendPullRequests
            {
                WhenAsked = async () =>
                {
                    opening.TrySetResult();
                    await release.Task;
                },
            };

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), new PretendLanding(), new PretendWorkspaces(),
                new ListSource(AgentStepRunnerTests.Kinds(
                    RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Review, RunStepKind.Edit, RunStepKind.Land)),
                pullRequests: pullRequests);

            var started = await coordinator.StartAsync(Request());

            await opening.Task.WaitAsync(TimeSpan.FromSeconds(10));

            // Cancels the run's token before it returns, then waits for the work.
            var cancelling = coordinator.CancelAsync(started.Id);

            Assert.False(pullRequests.OpenedWith.IsCancellationRequested);

            release.SetResult();

            var result = await cancelling;
            var run = store.Find(started.Id)!;

            Assert.True(result!.Succeeded);
            Assert.Equal(50, run.PullRequestNumber);
            Assert.Equal(("someone/some-repo", 50), pullRequests.Closed);
            Assert.Equal(RunStepState.Succeeded, State(run, "Plan"));
            Assert.Equal(RunStepState.Cancelled, State(run, "Review"));
            Assert.StartsWith(RunEdits.CancelledBeforeItStarted, Step(run, "Review").Detail);
            Assert.Empty(steps.CancelledAt);

            await coordinator.DiscardAsync(run.Id);
        });
    }

    [Fact]
    public async Task CancelAsync_AfterTheAgentFinished_KeepsTheStepsResultAndCancelsTheNextStep()
    {
        await WithFreshStore(async store =>
        {
            var steps = new FinishingSteps("Edit");

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), new PretendLanding(), new PretendWorkspaces(),
                new ListSource(AgentStepRunnerTests.Kinds(
                    RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Edit, RunStepKind.Check, RunStepKind.Land)));

            var started = await coordinator.StartAsync(Request());

            await steps.AgentFinished.WaitAsync(TimeSpan.FromSeconds(10));

            var result = await coordinator.CancelAsync(started.Id);
            var run = store.Find(started.Id)!;

            Assert.True(result!.Succeeded);
            Assert.False(steps.StoppingCancelled);
            Assert.Equal(RunState.Cancelled, run.State);
            Assert.Equal(RunStepState.Succeeded, State(run, "Edit"));
            Assert.Equal(PretendSteps.Fine("Edit").Detail, Step(run, "Edit").Detail);
            Assert.Equal(RunStepState.Cancelled, State(run, "Check"));
            Assert.Equal(RunEdits.CancelledBeforeItStarted, Step(run, "Check").Detail);
            Assert.Equal(RunStepState.Waiting, State(run, "Land"));
            Assert.Empty(steps.CancelledAt);

            await coordinator.DiscardAsync(run.Id);
        });
    }

    [Fact]
    public async Task CancelAsync_WaitingAtAnApprove_CancelsTheGate()
    {
        await WithFreshStore(async store =>
        {
            var steps = new PretendSteps(PretendSteps.Fine);
            var pullRequests = new PretendPullRequests();

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), new PretendLanding(), new PretendWorkspaces(),
                ApproveList(), pullRequests: pullRequests);

            var started = await coordinator.StartAsync(Request());
            await WaitUntil(store, started.Id, run => Step(run, "Approve").StartedAt is not null);

            var result = await coordinator.CancelAsync(started.Id);
            var run = store.Find(started.Id)!;

            Assert.True(result!.Succeeded);
            Assert.Equal(RunState.Cancelled, run.State);
            Assert.Equal(RunStepState.Cancelled, State(run, "Approve"));
            Assert.StartsWith(RunEdits.CancelledByAPerson, Step(run, "Approve").Detail);
            Assert.Equal(RunStepState.Waiting, State(run, "Edit"));
            Assert.Empty(steps.CancelledAt);
            Assert.Equal(("someone/some-repo", 50), pullRequests.Closed);

            await coordinator.DiscardAsync(run.Id);
        });
    }

    [Fact]
    public async Task CancelAsync_DuringAStepAfterAnAnswer_EndsThatStepsAgent()
    {
        await WithFreshStore(async store =>
        {
            var steps = new WaitingSteps(store, "Edit");

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), new PretendLanding(), new PretendWorkspaces(),
                ApproveList());

            var started = await coordinator.StartAsync(Request());
            await WaitUntil(store, started.Id, run => Step(run, "Approve").StartedAt is not null);

            var answer = await coordinator.AnswerAsync(started.Id, "Go ahead.");

            Assert.True(answer!.Succeeded);

            await steps.Waiting.WaitAsync(TimeSpan.FromSeconds(10));

            var result = await coordinator.CancelAsync(started.Id);
            var run = store.Find(started.Id)!;

            Assert.True(result!.Succeeded);
            Assert.True(steps.Handed.IsCancellationRequested);
            Assert.Equal(RunStepState.Succeeded, State(run, "Approve"));
            Assert.Equal(RunStepState.Cancelled, State(run, "Edit"));
            Assert.StartsWith(RunEdits.CancelledByAPerson, Step(run, "Edit").Detail);
            Assert.Equal([3], steps.CancelledAt.ToArray());

            await coordinator.DiscardAsync(run.Id);
        });
    }

    [Fact]
    public async Task CancelAsync_DuringPrepare_LetsTheCopyFinishThenCancelsBeforePlan()
    {
        // Git cut off part-way through the shared clone would still be running when the next run
        // takes the clone's gate.
        await WithFreshStore(async store =>
        {
            var steps = new PretendSteps(PretendSteps.Fine);
            var workspaces = new HeldWorkspaces();

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), new PretendLanding(), workspaces,
                new DefaultWorkflowSource());

            var started = await coordinator.StartAsync(Request());

            await workspaces.Creating.WaitAsync(TimeSpan.FromSeconds(10));

            var cancelling = coordinator.CancelAsync(started.Id);

            Assert.False(workspaces.Handed.IsCancellationRequested);

            workspaces.Release();

            var result = await cancelling;
            var run = store.Find(started.Id)!;

            Assert.True(result!.Succeeded);
            Assert.Equal(RunState.Cancelled, run.State);
            Assert.Equal(RunStepState.Succeeded, run.Steps[0].State);
            Assert.Equal(RunStepState.Cancelled, State(run, "Plan"));
            Assert.Equal(RunEdits.CancelledBeforeItStarted, Step(run, "Plan").Detail);
            Assert.All(run.Steps.Skip(2), step => Assert.Equal(RunStepState.Waiting, step.State));
            Assert.Empty(steps.Ran);
            Assert.Empty(steps.CancelledAt);
            Assert.Empty(workspaces.Released);

            await coordinator.DiscardAsync(run.Id);
        });
    }

    [Fact]
    public async Task CancelAsync_CancelAlreadyUnderWay_RefusesTheSecond()
    {
        await WithFreshStore(async store =>
        {
            var steps = new WaitingSteps(store, "Edit");

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), new PretendLanding(), new PretendWorkspaces(),
                new DefaultWorkflowSource());

            var started = await coordinator.StartAsync(Request());

            await steps.Waiting.WaitAsync(TimeSpan.FromSeconds(10));

            var first = coordinator.CancelAsync(started.Id);
            var second = await coordinator.CancelAsync(started.Id);

            Assert.NotNull(second);
            Assert.False(second.Succeeded);
            Assert.Contains("already being answered or cancelled", second.Detail);

            Assert.True((await first)!.Succeeded);
            Assert.Equal([2], steps.CancelledAt.ToArray());
            Assert.Equal(RunState.Cancelled, store.Find(started.Id)!.State);

            await coordinator.DiscardAsync(started.Id);
        });
    }

    [Fact]
    public async Task CancelAsync_NoSuchRun_ReturnsNull()
    {
        await WithFreshStore(async store =>
        {
            using var coordinator = NewCoordinator(store);

            Assert.Null(await coordinator.CancelAsync("nope"));
        });
    }

    [Fact]
    public async Task CancelAsync_FinishedRun_Refused()
    {
        await WithFreshStore(async store =>
        {
            using var coordinator = NewCoordinator(store);

            var run = FinishedRun();
            StoredRuns.AddWithMoves(store, run);

            var before = store.Moves(run.Id).Count;
            var result = await coordinator.CancelAsync(run.Id);

            Assert.NotNull(result);
            Assert.False(result.Succeeded);
            Assert.Contains("already ended", result.Detail);
            Assert.Equal(RunState.Finished, store.Find(run.Id)!.State);

            // D6: refused, so no move.
            Assert.Equal(before, store.Moves(run.Id).Count);
        });
    }

    [Fact]
    public async Task CancelAsync_StepFailsWhileTheCancelWaits_RefusedAndKeepsTheFailure()
    {
        // D6 as it happens: the cancel is under way, and the step it waits for ends by failing
        // rather than by being cancelled. That ending is what happened, so the cancel moves nothing.
        await WithFreshStore(async store =>
        {
            var events = new PretendEventHub();

            var steps = new CancellableSteps((step, token) =>
            {
                if (step != "Edit")
                {
                    return PretendSteps.Fine(step);
                }

                token.WaitHandle.WaitOne(TimeSpan.FromSeconds(10));

                return new AgentStepResult { Succeeded = false, Detail = "The change step failed." };
            });

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), NoReviewList(), events: events);

            var started = await coordinator.StartAsync(Request());
            await WaitUntil(store, started.Id, run => State(run, "Edit") == RunStepState.Running);

            var result = await coordinator.CancelAsync(started.Id);

            Assert.NotNull(result);
            Assert.False(result.Succeeded);
            Assert.Equal("This run ended by itself before it could be cancelled.", result.Detail);

            var ended = store.Find(started.Id)!;

            Assert.Equal(RunState.Failed, ended.State);
            Assert.Equal(
                (2, RunStepState.Running, StepEvent.Fail, RunStepState.Failed), Tuples(store.Moves(started.Id))[^1]);
            Assert.DoesNotContain(store.Moves(started.Id), move => move.Event == StepEvent.Cancel);
        });
    }

    [Fact]
    public async Task CancelAsync_LandStarted_Refused()
    {
        // Publishing is short, and publishing half the work is worse than finishing it.
        await WithFreshStore(async store =>
        {
            using var coordinator = NewCoordinator(store);

            var landing = NewStoredRun()
                .Succeeded(0, "Copied the repository and cut a branch.")
                .Succeeded(1, "Wrote a plan.")
                .Succeeded(2, "Made the change.")
                .Succeeded(3, "Reviewed the change: PASS.")
                .Succeeded(4, "The checks passed.")
                .Starting(5);

            StoredRuns.AddWithMoves(store, landing);

            var before = store.Moves(landing.Id).Count;
            var result = await coordinator.CancelAsync(landing.Id);

            Assert.NotNull(result);
            Assert.False(result.Succeeded);
            Assert.Contains("publishing", result.Detail);

            var after = store.Find(landing.Id)!;

            Assert.Equal(RunState.Working, after.State);
            Assert.Equal(RunStepState.Running, State(after, "Land"));

            // D5: refused, so no move.
            Assert.Equal(before, store.Moves(landing.Id).Count);
        });
    }

    [Fact]
    public async Task Dispose_StepWaitingOnItsToken_InterruptsWithTheStoppingSentence()
    {
        // The tool stopping is not a person's decision about a run: the step it cut off is
        // interrupted, with the sentence it always had, and no cancel is recorded.
        await WithFreshStore(async store =>
        {
            var steps = new WaitingSteps(store, "Edit");
            var events = new PretendEventHub();

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), new PretendLanding(), new PretendWorkspaces(),
                new DefaultWorkflowSource(), events: events);

            var started = await coordinator.StartAsync(Request());

            await steps.Waiting.WaitAsync(TimeSpan.FromSeconds(10));

            coordinator.Dispose();

            var stopped = await WaitUntil(store, started.Id, run => events.Closed.Contains(run.Id));

            Assert.Equal(RunState.Interrupted, stopped.State);
            Assert.Equal("The application stopped before the step finished.", Step(stopped, "Edit").Detail);
            Assert.Empty(steps.CancelledAt);

            await coordinator.DiscardAsync(started.Id);
        });
    }

    /// <summary>
    /// Starts a run whose Edit waits on its token, and cancels it once Edit is under way.
    /// </summary>
    /// <returns>The run as stored after the cancel, and what the cancel said.</returns>
    private static async Task<(Run Run, CancelResult? Result)> CancelDuringEdit(
        SqliteRunStore store,
        RunCoordinator coordinator,
        WaitingSteps steps)
    {
        var started = await coordinator.StartAsync(Request());

        await steps.Waiting.WaitAsync(TimeSpan.FromSeconds(10));

        var result = await coordinator.CancelAsync(started.Id);

        return (store.Find(started.Id)!, result);
    }

    /// <summary>A list with neither a review nor an approve, so no draft pull request opens.</summary>
    private static ListSource NoReviewList() => new(AgentStepRunnerTests.Kinds(
        RunStepKind.Prepare,
        RunStepKind.Plan,
        RunStepKind.Edit,
        RunStepKind.Check,
        RunStepKind.Land));

    /// <summary>The list the approval tests run: a plan, the gate, then the rest.</summary>
    private static ListSource ApproveList() => new(AgentStepRunnerTests.Kinds(
        RunStepKind.Prepare,
        RunStepKind.Plan,
        RunStepKind.Approve,
        RunStepKind.Edit,
        RunStepKind.Check,
        RunStepKind.Land));

    /// <summary>A list with two Reviews on the workflow's list, both able to start the loop.</summary>
    private static ListSource TwoWorkflowReviews(int maxFixes = Workflow.DefaultMaxFixes) => new(
    [
        new() { Kind = RunStepKind.Prepare, Name = "Prepare", Performer = RunPerformer.Tool },
        new() { Kind = RunStepKind.Plan, Name = "Plan", Performer = RunPerformer.Agent },
        new() { Kind = RunStepKind.Edit, Name = "Edit", Performer = RunPerformer.Agent },
        new()
        {
            Kind = RunStepKind.Review,
            Name = "Review",
            Performer = RunPerformer.Agent,
            MaxFixes = maxFixes,
        },
        new()
        {
            Kind = RunStepKind.Review,
            Name = "Review",
            Performer = RunPerformer.Agent,
            MaxFixes = maxFixes,
        },
        new() { Kind = RunStepKind.Check, Name = "Check", Performer = RunPerformer.Agent },
        new() { Kind = RunStepKind.Land, Name = "Land", Performer = RunPerformer.Tool },
    ]);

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
    /// Starts a run on <see cref="FlaggingOnce"/>'s steps, waits for its Decide, and answers it with
    /// Pause, so the run rests there. The coordinator must be built with those steps.
    /// </summary>
    private static async Task<Run> PausedAtADecide(RunCoordinator coordinator, SqliteRunStore store)
    {
        var started = await coordinator.StartAsync(Request());
        await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide"));

        Assert.True((await coordinator.AnswerAsync(started.Id, "", DecideAnswer.Pause))!.Succeeded);

        return store.Find(started.Id)!;
    }

    /// <summary>
    /// Pauses a run at its Decide, cancels it and retries it, as a person would, so it waits at that
    /// decision again. Built with <see cref="FlaggingOnce"/>'s steps, like <see cref="PausedAtADecide"/>.
    /// </summary>
    private static async Task<(string Id, int DecideAt)> PausedCancelledAndRetried(
        RunCoordinator coordinator, SqliteRunStore store)
    {
        var paused = await PausedAtADecide(coordinator, store);
        var decideAt = paused.Steps.ToList().FindIndex(step => step.Name == "Decide");

        // The pass that reached the decision has to come to rest before a cancel and a retry follow it.
        await WaitUntilNoneWorking(coordinator);

        Assert.True((await coordinator.CancelAsync(paused.Id))!.Succeeded);

        var retried = await coordinator.RetryAsync(paused.Id);

        Assert.True(retried!.Succeeded, retried.Detail);

        return (paused.Id, decideAt);
    }

    /// <summary>Checks that Resume is refused for a run that is not paused, and writes nothing.</summary>
    private static async Task AssertResumeRefusedAsync(RunCoordinator coordinator, SqliteRunStore store, string id)
    {
        var before = store.Moves(id).Count;
        var result = await coordinator.ResumeAsync(id);

        Assert.NotNull(result);
        Assert.False(result.Succeeded);
        Assert.Contains("not paused", result.Detail);
        Assert.Equal(before, store.Moves(id).Count);
    }

    /// <summary>
    /// Starts a run on <see cref="PlanThenApprove"/>, waits at its Approve, and makes that step a
    /// review loop's decision at round 0 named <paramref name="name"/>. No state moves, so the store
    /// allows it.
    /// </summary>
    private static async Task<Run> AtADecisionByHand(RunCoordinator coordinator, SqliteRunStore store, string name)
    {
        var started = await coordinator.StartAsync(Request());
        await WaitUntil(store, started.Id, run => run.Steps[2].StartedAt is not null);

        store.Update(started.Id, run => run.WithStep(2, step => step with
        {
            Name = name,
            Origin = RunStepOrigin.ReviewLoop,
            Round = 0,
        }));

        return started;
    }

    /// <summary>Each step from <paramref name="from"/> on, as its name, origin and round.</summary>
    private static List<(string Name, RunStepOrigin Origin, int? Round)> Marks(Run run, int from = 3) =>
        [.. run.Steps.Skip(from).Select(step => (step.Name, step.Origin, step.Round))];

    public static TheoryData<RunStepKind[]> Unrunnable() => new()
    {
        Array.Empty<RunStepKind>(),
        new[] { RunStepKind.Plan, RunStepKind.Edit, RunStepKind.Land },
        new[] { RunStepKind.Prepare, RunStepKind.Edit, RunStepKind.Check },

        // The first review or approve is the step right after prepare, so nothing has been pushed
        // for the draft pull request to point at (#144).
        new[] { RunStepKind.Prepare, RunStepKind.Review, RunStepKind.Land },
        new[] { RunStepKind.Prepare, RunStepKind.Approve, RunStepKind.Land },
    };

    [Theory]
    [MemberData(nameof(Unrunnable))]
    public async Task StartAsync_ListNotRunnable_ThrowsBeforeStoring(RunStepKind[] kinds)
    {
        await WithFreshStore(async store =>
        {
            using var coordinator = NewCoordinator(
                store, workflows: new ListSource(AgentStepRunnerTests.Kinds(kinds)));

            var refused = await Assert.ThrowsAsync<ArgumentException>(() =>
                coordinator.StartAsync(new StartRunRequest { Repository = "someone/some-repo" }));

            // A sentence a person can read, not a parameter name.
            Assert.EndsWith(".", refused.Message);
            Assert.Null(refused.ParamName);
            Assert.Empty(store.All());
        });
    }

    [Fact]
    public async Task StartAsync_FirstGateRightAfterPrepare_RefusedWithASentence()
    {
        // Nothing has been pushed for a draft pull request to point at, so the list is refused
        // before any run exists rather than failing later at a step that cannot do its job.
        await WithFreshStore(async store =>
        {
            using var coordinator = NewCoordinator(
                store,
                workflows: new ListSource(AgentStepRunnerTests.Kinds(
                    RunStepKind.Prepare, RunStepKind.Approve, RunStepKind.Land)));

            var refused = await Assert.ThrowsAsync<ArgumentException>(() =>
                coordinator.StartAsync(new StartRunRequest { Repository = "someone/some-repo" }));

            Assert.Contains("nothing has been pushed", refused.Message);
            Assert.EndsWith(".", refused.Message);
            Assert.Empty(store.All());
        });
    }

    /// <summary>
    /// The draft pull request of #144: opened once the step before the first review or approve has
    /// been pushed, kept on the run while it works, and closed if the run then fails.
    /// </summary>
    [Fact]
    public async Task StartAsync_RunWithAnApprove_OpensADraftAndKeepsItWhileItWaits()
    {
        await WithFreshStore(async store =>
        {
            var pullRequests = new PretendPullRequests();

            using var coordinator = Coordinated(
                store,
                new PretendSteps(PretendSteps.Fine),
                new PretendPersonSteps(),
                new PretendLanding(),
                new PretendWorkspaces(),
                ApproveList(),
                pullRequests: pullRequests);

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitUntil(
                store, started.Id, run => Step(run, "Approve").StartedAt is not null);

            // Opened as a draft once the plan was pushed, which is before the gate the person is
            // at — and stored on the run, so the board shows it while the run is under way.
            Assert.NotNull(pullRequests.Asked);
            Assert.True(pullRequests.Asked.Draft);
            Assert.Equal(50, waiting.PullRequestNumber);
            Assert.Equal("https://github.com/someone/some-repo/pull/50", waiting.PullRequestUrl);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_RunWithAReview_OpensTheDraftBeforeThatStepRuns()
    {
        var reviewRan = false;
        var openBeforeReview = false;

        var pullRequests = new PretendPullRequests
        {
            WhenAsked = () =>
            {
                openBeforeReview = !reviewRan;
                return Task.CompletedTask;
            },
        };

        var steps = new PretendSteps(step =>
        {
            if (step == "Review")
            {
                reviewRan = true;
            }

            return PretendSteps.Fine(step);
        });

        var run = await RunToCompletion(
            steps,
            pullRequests: pullRequests,
            workflows: new ListSource(AgentStepRunnerTests.Kinds(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Land)));

        // The review reads the diff on GitHub as well as in the working copy, so the draft has to
        // be there before the step begins, not after it ends.
        Assert.True(openBeforeReview, "the draft opened after the review step had run");
        Assert.True(pullRequests.Asked!.Draft);
        Assert.Equal(RunState.Finished, run.State);
    }

    [Fact]
    public async Task StartAsync_StepFailsBeforeTheDraftOpened_OpensNothing()
    {
        var pullRequests = new PretendPullRequests();

        var steps = new PretendSteps(step => step == "Plan"
            ? new AgentStepResult
            {
                Succeeded = false,
                Detail = "The plan step failed: the agent finished without a plan.",
            }
            : PretendSteps.Fine(step));

        var run = await RunToCompletion(
            steps,
            pullRequests: pullRequests,
            workflows: new ListSource(AgentStepRunnerTests.Kinds(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Land)));

        Assert.Equal(RunState.Failed, run.State);

        // The step before the boundary never pushed anything, so there was never a branch for a
        // draft to point at — and a run that failed early leaves no abandoned draft behind.
        Assert.Null(pullRequests.Asked);
        Assert.Null(pullRequests.Closed);
    }

    [Fact]
    public async Task StartAsync_DraftOpenRefused_RunCarriesOnAndTriesAgain()
    {
        var pullRequests = new PretendPullRequests { Refuse = "GitHub said no." };

        var run = await RunToCompletion(
            new PretendSteps(PretendSteps.Fine),
            pullRequests: pullRequests,
            workflows: new ListSource(AgentStepRunnerTests.Kinds(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Land)),
            discard: false);

        // A GitHub that refused the draft is not a step failure: the run's own work carries on,
        // and the step after the boundary tries the draft again.
        Assert.Equal(RunState.Finished, run.State);
        Assert.Equal(["open", "open"], pullRequests.Calls);
    }

    [Fact]
    public async Task StartAsync_StepsAfterTheDraft_RefreshItsDescription()
    {
        var pullRequests = new PretendPullRequests();

        await RunToCompletion(
            new PretendSteps(PretendSteps.Fine),
            pullRequests: pullRequests,
            workflows: new ListSource(AgentStepRunnerTests.Kinds(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Land)));

        // The draft opened after the edit; the review's own commit is the one step after it, so
        // one rebuild carries it — and the body is the run's account, not a placeholder.
        var updated = Assert.Single(pullRequests.Updated);

        Assert.Equal(("someone/some-repo", 50), (updated.Repository, updated.Number));
        Assert.Contains("## What the run did", updated.Body);
        Assert.Contains("## What the reviewer found", updated.Body);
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
            // and then from each step the run carried on with: the edit and the check.
            Assert.Equal(3, pullRequests.Updated.Count);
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
    public async Task StartAsync_StepFailsAfterTheDraftOpened_ClosesItAndSaysSo()
    {
        var pullRequests = new PretendPullRequests();

        var steps = new PretendSteps(step => step == "Edit"
            ? new AgentStepResult
            {
                Succeeded = false,
                Detail = "The edit step failed: the agent finished but changed no files.",
            }
            : PretendSteps.Fine(step));

        var run = await RunToCompletion(
            steps,
            pullRequests: pullRequests,
            workflows: new ListSource(AgentStepRunnerTests.Kinds(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Review,
                RunStepKind.Edit,
                RunStepKind.Land)));

        Assert.Equal(RunState.Failed, run.State);

        // A draft nobody will finish must not be left asking to be reviewed. Closed by the failure,
        // before the cleanup's Discard asked for its state, which would close it otherwise.
        Assert.Equal(("someone/some-repo", 50), pullRequests.Closed);
        Assert.Equal("close", pullRequests.Calls.First(call => call is "close" or "state"));
        Assert.Contains("The draft pull request was closed.", Step(run, "Edit").Detail);
    }

    [Fact]
    public async Task StartAsync_ReviewFailsAfterTheDraftOpened_RebuildsTheDescriptionWithItsSentence()
    {
        // A run that opened a draft and then failed at its review must rebuild the draft's account,
        // so the pull request says what happened rather than that the review never ran: the close
        // leaves the body as the last successful step rebuilt it (#217).
        const string sentence =
            "The review step failed: the reviewer answered, but the tool could not read a verdict "
            + "from its answer. Recorded as e8577c5.";

        var pullRequests = new PretendPullRequests();

        var steps = new PretendSteps(step => step == "Review"
            ? new AgentStepResult
            {
                Succeeded = false,
                Detail = sentence,
            }
            : PretendSteps.Fine(step));

        var run = await RunToCompletion(
            steps,
            pullRequests: pullRequests,
            workflows: new ListSource(AgentStepRunnerTests.Kinds(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Land)));

        Assert.Equal(RunState.Failed, run.State);

        // The draft nobody will finish is closed, and its account is rebuilt first or alongside.
        Assert.Equal(("someone/some-repo", 50), pullRequests.Closed);
        Assert.Equal("close", pullRequests.Calls.First(call => call is "close" or "state"));
        Assert.NotEmpty(pullRequests.Updated);

        var reviewerSection = ReviewerSectionOf(pullRequests.Updated[^1].Body);

        Assert.Contains(sentence, reviewerSection);
        Assert.DoesNotContain("The review step did not run.", reviewerSection);
    }

    [Fact]
    public async Task StartAsync_CloseRefusedAfterTheReviewFailed_StillRebuildsTheDescription()
    {
        // A draft GitHub would not close is still the run's account, so it must still say what failed.
        const string sentence = "The review step failed: the reviewer said nothing. Recorded as e8577c5.";

        var pullRequests = new PretendPullRequests { RefuseClose = "GraphQL: Could not close the pull request." };

        var run = await RunToCompletion(
            new PretendSteps(step => step == "Review"
                ? new AgentStepResult { Succeeded = false, Detail = sentence }
                : PretendSteps.Fine(step)),
            pullRequests: pullRequests,
            workflows: new ListSource(AgentStepRunnerTests.Kinds(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Land)));

        Assert.Equal(RunState.Failed, run.State);
        Assert.Null(pullRequests.Closed);
        Assert.NotEmpty(pullRequests.Updated);
        Assert.Contains(sentence, ReviewerSectionOf(pullRequests.Updated[^1].Body));
    }

    [Fact]
    public async Task StartAsync_FixFailsAfterARevise_KeepsTheReviewInTheDescription()
    {
        // The Review the loop queued after the fix never ran, and must not stand in for the one whose
        // findings the fix was working on.
        var pullRequests = new PretendPullRequests();

        var steps = new PretendSteps(step => step switch
        {
            "Review" => PretendSteps.Fine(step) with { Verdict = ReviewVerdict.Revise },
            "Fix" => new AgentStepResult { Succeeded = false, Detail = "The fix step failed: the agent said nothing." },
            _ => PretendSteps.Fine(step),
        });

        var run = await RunToCompletion(steps, pullRequests: pullRequests);

        Assert.Equal(RunState.Failed, run.State);
        Assert.Equal(RunStepState.Waiting, run.Steps.Last(step => step.Name == "Review").State);
        Assert.NotEmpty(pullRequests.Updated);
        Assert.DoesNotContain(
            "The review step did not run.", ReviewerSectionOf(pullRequests.Updated[^1].Body));
    }

    [Fact]
    public async Task StartAsync_LandingFailsAfterTheDraftOpened_LeavesTheDescriptionAlone()
    {
        // Landing's own sentence already says what is and is not published, as with the close.
        var landing = new PretendLanding(new LandingResult
        {
            Succeeded = false,
            Detail = "The branch could not be pushed to GitHub, so nothing was published.",
        });

        var updatedAfterLanding = false;

        var pullRequests = new PretendPullRequests
        {
            WhenUpdated = () =>
            {
                updatedAfterLanding |= landing.WasAsked;

                return Task.CompletedTask;
            },
        };

        var run = await RunToCompletion(
            new PretendSteps(PretendSteps.Fine),
            landing,
            pullRequests: pullRequests,
            workflows: new ListSource(AgentStepRunnerTests.Kinds(
                RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Review, RunStepKind.Land)));

        Assert.Equal(RunState.Failed, run.State);
        Assert.NotEmpty(pullRequests.Updated);
        Assert.False(updatedAfterLanding);
    }

    [Fact]
    public async Task StartAsync_StepFailsWhileTheToolStops_LeavesTheDescriptionAlone()
    {
        // A rebuild sent while the tool stops could only be cancelled on its way to GitHub.
        await WithFreshStore(async store =>
        {
            RunCoordinator? coordinator = null;
            var stopping = false;
            var updatedWhileStopping = false;

            var pullRequests = new PretendPullRequests
            {
                WhenUpdated = () =>
                {
                    updatedWhileStopping |= stopping;

                    return Task.CompletedTask;
                },
            };

            var steps = new PretendSteps(step =>
            {
                if (step == "Edit")
                {
                    stopping = true;
                    coordinator!.Dispose();

                    return new AgentStepResult { Succeeded = false, Detail = "The edit step failed: it broke." };
                }

                return PretendSteps.Fine(step);
            });

            coordinator = Coordinated(
                store,
                steps,
                new PretendPersonSteps(),
                new PretendLanding(),
                new PretendWorkspaces(),
                new ListSource(AgentStepRunnerTests.Kinds(
                    RunStepKind.Prepare,
                    RunStepKind.Plan,
                    RunStepKind.Review,
                    RunStepKind.Edit,
                    RunStepKind.Land)),
                pullRequests: pullRequests);

            var started = await coordinator.StartAsync(Request());

            await WaitUntil(store, started.Id, run => run.State is RunState.Failed);

            Assert.NotEmpty(pullRequests.Updated);
            Assert.False(updatedWhileStopping);
        });
    }

    [Fact]
    public async Task StartAsync_ToolStopsAfterTheDraftOpened_SaysItWasLeftOpen()
    {
        await WithFreshStore(async store =>
        {
            var pullRequests = new PretendPullRequests();

            // The run is stopped the way a shutdown stops it: the tool's stopping source is
            // cancelled while a step is in flight, and that step comes back cancelled.
            RunCoordinator? coordinator = null;

            var steps = new PretendSteps(step =>
            {
                if (step == "Edit")
                {
                    coordinator!.Dispose();

                    throw new OperationCanceledException();
                }

                return PretendSteps.Fine(step);
            });

            coordinator = Coordinated(
                store,
                steps,
                new PretendPersonSteps(),
                new PretendLanding(),
                new PretendWorkspaces(),
                new ListSource(AgentStepRunnerTests.Kinds(
                    RunStepKind.Prepare,
                    RunStepKind.Plan,
                    RunStepKind.Review,
                    RunStepKind.Edit,
                    RunStepKind.Land)),
                pullRequests: pullRequests);

            var started = await coordinator.StartAsync(Request());

            var stopped = await WaitUntil(store, started.Id, run => run.State is RunState.Interrupted);

            // A close attempted now could only be cancelled on the way to GitHub and recorded as a
            // close that failed, so the run says the draft was left open instead.
            Assert.Contains("The application stopped before the step finished.", Step(stopped, "Edit").Detail);
            Assert.Contains("Its draft pull request was left open.", Step(stopped, "Edit").Detail);

            // GitHub was never asked to close it.
            Assert.DoesNotContain("close", pullRequests.Calls);
            Assert.Null(pullRequests.Closed);
        });
    }

    [Fact]
    public async Task StartAsync_StepRunsOutOfAllowance_RecordsStartThenRunOutOfAllowance()
    {
        // B5 since 2026-10-02 (#197): the step is interrupted by its own event, so the board reads
        // the grey state and #200 can tell an allowance interruption apart from the tool stopping.
        await WithFreshStore(async store =>
        {
            var events = new PretendEventHub();

            var steps = new PretendSteps(step => step == "Edit"
                ? new AgentStepResult
                {
                    Succeeded = false,
                    Detail = "Interrupted because the account's allowance ran out. Nothing is wrong "
                        + "with the work; retry the run once the allowance resets.",
                    Outcome = AgentOutcome.OutOfAllowance,
                }
                : PretendSteps.Fine(step));

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), NoReviewList(), events: events);

            var started = await coordinator.StartAsync(Request());
            var stopped = await WaitUntil(store, started.Id, run => events.Closed.Contains(run.Id));

            Assert.Equal(
                [
                    (2, RunStepState.Waiting, StepEvent.Start, RunStepState.Running),
                    (2, RunStepState.Running, StepEvent.RunOutOfAllowance, RunStepState.Interrupted),
                ],
                Tuples(store.Moves(started.Id)).Where(move => move.Position == 2));

            Assert.Equal(RunState.Interrupted, stopped.State);
            Assert.All(stopped.Steps.Skip(3), step => Assert.Equal(RunStepState.Waiting, step.State));
            Assert.DoesNotContain(store.Moves(started.Id), move => move.Position > 2);
            Assert.DoesNotContain("Check", steps.Ran);

            await coordinator.DiscardAsync(started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_StepRunsOutOfAllowance_DoesNotTellTheBoard()
    {
        await WithFreshStore(async store =>
        {
            var reporter = new PretendReporter();
            var events = new PretendEventHub();
            var logger = new RecordingLogger<RunCoordinator>();

            var steps = new PretendSteps(step => step == "Edit"
                ? new AgentStepResult
                {
                    Succeeded = false,
                    Detail = "Interrupted because the account's allowance ran out. Nothing is wrong "
                        + "with the work; retry the run once the allowance resets.",
                    Outcome = AgentOutcome.OutOfAllowance,
                }
                : PretendSteps.Fine(step));

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), NoReviewList(), reporter, events, logger: logger);

            var started = await coordinator.StartAsync(Request());
            await WaitUntil(store, started.Id, run => events.Closed.Contains(run.Id));

            // Started is the only thing the board was told: an allowance ending is not the card failing.
            Assert.Equal(new[] { RunMoment.Started }, reporter.Told);
            Assert.Contains(
                logger.Entries,
                entry => entry.Message.Contains("ran out of allowance at")
                    && entry.Message.Contains("so the board was not told"));

            await coordinator.DiscardAsync(started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_StepRunsOutOfAllowanceAfterTheDraftOpened_LeavesItOpenAndSaysSo()
    {
        await WithFreshStore(async store =>
        {
            var pullRequests = new PretendPullRequests();
            var events = new PretendEventHub();

            var steps = new PretendSteps(step => step == "Edit"
                ? new AgentStepResult
                {
                    Succeeded = false,
                    Detail = "Interrupted because the account's allowance ran out. Nothing is wrong "
                        + "with the work; retry the run once the allowance resets.",
                    Outcome = AgentOutcome.OutOfAllowance,
                }
                : PretendSteps.Fine(step));

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(),
                new ListSource(AgentStepRunnerTests.Kinds(
                    RunStepKind.Prepare,
                    RunStepKind.Plan,
                    RunStepKind.Review,
                    RunStepKind.Edit,
                    RunStepKind.Land)),
                events: events,
                pullRequests: pullRequests);

            var started = await coordinator.StartAsync(Request());
            var stopped = await WaitUntil(store, started.Id, run => events.Closed.Contains(run.Id));

            // The draft is left open for a retry to pick up, and the step's sentence says so.
            Assert.Null(pullRequests.Closed);
            Assert.EndsWith("Its draft pull request was left open.", Step(stopped, "Edit").Detail);
            Assert.Contains(stopped.Id, events.Closed);

            await coordinator.DiscardAsync(started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_AgentSilentPastTheNote_SaysSoOnTheStep()
    {
        await WithFreshStore(async store =>
        {
            var events = new PretendEventHub();
            var power = new PretendMachinePower();
            var steps = new SilentSteps(events);

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), new PretendLanding(), new PretendWorkspaces(),
                new DefaultWorkflowSource(), events: events, power: power,
                runOptions: Silence(note: 1, stop: 5), time: new HurriedTime());

            var started = await coordinator.StartAsync(Request());
            await steps.Running.WaitAsync(TimeSpan.FromSeconds(10));

            power.Pass(TimeSpan.FromMinutes(1));

            var said = await WaitUntil(
                store, started.Id, run => Step(run, "Plan").Detail == "No word from the agent for 1 minute.");

            Assert.Equal(RunStepState.Running, Step(said, "Plan").State);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_AgentSpeaksAfterTheNote_ClearsIt()
    {
        await WithFreshStore(async store =>
        {
            var events = new PretendEventHub();
            var power = new PretendMachinePower();
            var steps = new SilentSteps(events);

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), new PretendLanding(), new PretendWorkspaces(),
                new DefaultWorkflowSource(), events: events, power: power,
                runOptions: Silence(note: 1, stop: 5), time: new HurriedTime());

            var started = await coordinator.StartAsync(Request());
            await steps.Running.WaitAsync(TimeSpan.FromSeconds(10));

            power.Pass(TimeSpan.FromMinutes(1));

            await WaitUntil(store, started.Id, run => Step(run, "Plan").Detail is not null);

            steps.Speak(started.Id, 1);

            var cleared = await WaitUntil(store, started.Id, run => Step(run, "Plan").Detail is null);

            Assert.Equal(RunStepState.Running, Step(cleared, "Plan").State);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_AgentSilentPastTheStop_InterruptsTheStep()
    {
        await WithFreshStore(async store =>
        {
            var reporter = new PretendReporter();
            var events = new PretendEventHub();
            var power = new PretendMachinePower();
            var pullRequests = new PretendPullRequests();
            var steps = new SilentSteps(events, silent: "Edit");

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), new PretendLanding(), new PretendWorkspaces(),
                new ListSource(AgentStepRunnerTests.Kinds(
                    RunStepKind.Prepare,
                    RunStepKind.Plan,
                    RunStepKind.Review,
                    RunStepKind.Edit,
                    RunStepKind.Land)),
                reporter, events, pullRequests: pullRequests, power: power,
                runOptions: Silence(note: 1, stop: 2), time: new HurriedTime());

            var started = await coordinator.StartAsync(Request());
            await steps.Running.WaitAsync(TimeSpan.FromSeconds(10));

            power.Pass(TimeSpan.FromMinutes(2));

            var stopped = await WaitUntil(store, started.Id, run => events.Closed.Contains(run.Id));

            Assert.Equal(RunState.Interrupted, stopped.State);
            Assert.Equal(
                [
                    (3, RunStepState.Waiting, StepEvent.Start, RunStepState.Running),
                    (3, RunStepState.Running, StepEvent.Interrupt, RunStepState.Interrupted),
                ],
                Tuples(store.Moves(started.Id)).Where(move => move.Position == 3));

            Assert.StartsWith(
                "No word from the agent for 2 minutes, so this step was stopped.",
                Step(stopped, "Edit").Detail);
            Assert.Equal(new[] { RunMoment.Started }, reporter.Told);
            Assert.NotNull(pullRequests.Asked);
            Assert.Null(pullRequests.Closed);

            await Discarded(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_StepThrowsAfterASilence_KeepsItsFailureSentence()
    {
        // Ending a failed step tells GitHub, which takes seconds; a watch still polling then would
        // write its note over the failure.
        await WithFreshStore(async store =>
        {
            var events = new PretendEventHub();
            var power = new PretendMachinePower();
            var steps = new SilentSteps(events);
            var telling = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var told = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var reporter = new PretendReporter
            {
                WhenTold = async moment =>
                {
                    if (moment == RunMoment.Failed)
                    {
                        telling.TrySetResult();
                        await told.Task;
                    }
                },
            };

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), new PretendLanding(), new PretendWorkspaces(),
                new DefaultWorkflowSource(), reporter, events, power: power,
                runOptions: Silence(note: 1, stop: 5), time: new HurriedTime());

            var started = await coordinator.StartAsync(Request());
            await steps.Running.WaitAsync(TimeSpan.FromSeconds(10));

            steps.Break();
            await telling.Task.WaitAsync(TimeSpan.FromSeconds(10));

            power.Pass(TimeSpan.FromMinutes(1));
            await Task.Delay(200);
            told.SetResult();

            var failed = await WaitUntil(store, started.Id, run => run.State == RunState.Failed);

            Assert.Equal("The plan step could not be run: boom", Step(failed, "Plan").Detail);

            await Discarded(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_MachineSleptThroughTheSilence_DoesNotStop()
    {
        await WithFreshStore(async store =>
        {
            var events = new PretendEventHub();
            var power = new PretendMachinePower();
            var steps = new SilentSteps(events);

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), new PretendLanding(), new PretendWorkspaces(),
                new DefaultWorkflowSource(), events: events, power: power,
                runOptions: Silence(note: 1, stop: 2), time: new HurriedTime());

            var started = await coordinator.StartAsync(Request());
            await steps.Running.WaitAsync(TimeSpan.FromSeconds(10));

            power.Sleep(TimeSpan.FromMinutes(2));

            await Task.Delay(200);

            var running = store.Find(started.Id)!;

            Assert.Equal(RunState.Working, running.State);
            Assert.NotEqual("No word from the agent for 1 minute.", Step(running, "Plan").Detail);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_SilenceWatchOff_NeverStops()
    {
        await WithFreshStore(async store =>
        {
            var events = new PretendEventHub();
            var power = new PretendMachinePower();
            var steps = new SilentSteps(events);

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), new PretendLanding(), new PretendWorkspaces(),
                new DefaultWorkflowSource(), events: events, power: power,
                runOptions: Silence(note: 0, stop: 0), time: new HurriedTime());

            var started = await coordinator.StartAsync(Request());
            await steps.Running.WaitAsync(TimeSpan.FromSeconds(10));

            power.Pass(TimeSpan.FromMinutes(100));

            await Task.Delay(200);

            Assert.Equal(RunState.Working, store.Find(started.Id)!.State);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_SilentStepStopped_StartsTheQueuedRun()
    {
        await WithFreshStore(async store =>
        {
            var events = new PretendEventHub();
            var power = new PretendMachinePower();
            var steps = new SilentSteps(events);

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), new PretendLanding(), new PretendWorkspaces(),
                new DefaultWorkflowSource(), events: events, power: power,
                runOptions: Silence(note: 1, stop: 2, runsAtOnce: 1), time: new HurriedTime());

            var first = await coordinator.StartAsync(Request());
            await steps.Running.WaitAsync(TimeSpan.FromSeconds(10));

            var second = await coordinator.StartAsync(Request());
            Assert.Equal(RunState.Queued, store.Find(second.Id)!.State);

            power.Pass(TimeSpan.FromMinutes(2));

            await WaitUntil(store, first.Id, run => run.State == RunState.Interrupted);

            var started = await WaitUntil(store, second.Id, run => run.State == RunState.Working);

            Assert.True(started.State == RunState.Working);
            Assert.False(coordinator.Queue().Held);

            await Discarded(coordinator, first.Id);
            await Cleared(coordinator, second.Id);
        });
    }

    [Fact]
    public async Task Dispose_StepFinishesAfterIt_InterruptsTheNextBeforeItBegins()
    {
        // A step that finishes after the tool began stopping hands on to the next one. Disposing
        // the source made reading its token throw, and the run was failed with an
        // ObjectDisposedException's words instead of the stopping sentence (#160). The next step
        // now never starts: the tool stopping is found before it does (STEP_MOVES_SPEC.md §4, C3).
        await WithFreshStore(async store =>
        {
            var events = new PretendEventHub();

            RunCoordinator? coordinator = null;

            var steps = new CancellableSteps((step, token) =>
            {
                if (step == "Edit")
                {
                    coordinator!.Dispose();

                    return PretendSteps.Fine(step);
                }

                token.ThrowIfCancellationRequested();

                return PretendSteps.Fine(step);
            });

            coordinator = Coordinated(
                store,
                steps,
                new PretendPersonSteps(),
                new PretendLanding(),
                new PretendWorkspaces(),
                new DefaultWorkflowSource(),
                events: events);

            var started = await coordinator.StartAsync(Request());

            var stopped = await WaitUntil(store, started.Id, run => events.Closed.Contains(run.Id));

            // The default list's Review follows Edit (ADR-008). The draft it opened is left open
            // while the tool stops, and the sentence says so after the stopping sentence.
            Assert.Equal(RunStepState.Succeeded, State(stopped, "Edit"));
            Assert.Equal(RunStepState.Interrupted, State(stopped, "Review"));
            Assert.StartsWith("The tool stopped before this step began.", Step(stopped, "Review").Detail);
            Assert.Null(Step(stopped, "Review").StartedAt);
            Assert.DoesNotContain(store.Moves(started.Id), move => move.Position == 3 && move.Event == StepEvent.Start);
        });
    }

    [Fact]
    public async Task Dispose_StepInFlight_InterruptsRunWithoutReportingIt()
    {
        await WithFreshStore(async store =>
        {
            var reporter = new PretendReporter();
            var events = new PretendEventHub();
            var logger = new RecordingLogger<RunCoordinator>();

            RunCoordinator? coordinator = null;

            var steps = new PretendSteps(step =>
            {
                if (step == "Edit")
                {
                    coordinator!.Dispose();

                    throw new OperationCanceledException();
                }

                return PretendSteps.Fine(step);
            });

            coordinator = Coordinated(
                store,
                steps,
                new PretendPersonSteps(),
                new PretendLanding(),
                new PretendWorkspaces(),
                new DefaultWorkflowSource(),
                reporter,
                events,
                logger: logger);

            var started = await coordinator.StartAsync(Request());

            // Closed last, after the interrupt is recorded and the report is decided, so reaching it
            // also says nothing threw on the way there.
            var stopped = await WaitUntil(store, started.Id, run => events.Closed.Contains(run.Id));

            // C1: the tool shutting down while a step works is an interrupt, not a failure.
            Assert.Equal(RunState.Interrupted, stopped.State);
            Assert.Equal(RunStepState.Interrupted, State(stopped, "Edit"));
            Assert.Equal("The application stopped before the step finished.", Step(stopped, "Edit").Detail);
            Assert.Equal(
                (2, RunStepState.Running, StepEvent.Interrupt, RunStepState.Interrupted),
                Tuples(store.Moves(started.Id))[^1]);

            // A machine stopping is not the person's run failing, and a report sent with a
            // cancelled token could only be cancelled on its way to GitHub.
            Assert.DoesNotContain(RunMoment.Failed, reporter.Told);
            Assert.Contains(logger.Entries, entry => entry.Message.Contains("so the board was not told"));
        });
    }

    [Fact]
    public async Task Dispose_LandingInFlight_InterruptsRunWithoutReportingIt()
    {
        await WithFreshStore(async store =>
        {
            var reporter = new PretendReporter();
            var events = new PretendEventHub();
            var logger = new RecordingLogger<RunCoordinator>();

            RunCoordinator? coordinator = null;

            coordinator = Coordinated(
                store,
                new PretendSteps(PretendSteps.Fine),
                new PretendPersonSteps(),
                new StoppingLanding(() => coordinator!.Dispose()),
                new PretendWorkspaces(),
                new DefaultWorkflowSource(),
                reporter,
                events,
                logger: logger);

            var started = await coordinator.StartAsync(Request());

            var stopped = await WaitUntil(store, started.Id, run => events.Closed.Contains(run.Id));

            Assert.Equal(RunState.Interrupted, stopped.State);
            Assert.Equal(
                "The application stopped before the work could be published.", Step(stopped, "Land").Detail);
            Assert.Equal(
                (stopped.Steps.Count - 1, RunStepState.Running, StepEvent.Interrupt, RunStepState.Interrupted),
                Tuples(store.Moves(started.Id))[^1]);

            Assert.DoesNotContain(RunMoment.Failed, reporter.Told);
            Assert.Contains(logger.Entries, entry => entry.Message.Contains("so the board was not told"));
        });
    }

    [Fact]
    public async Task Dispose_TrialInFlight_InterruptsLandWithoutReportingIt()
    {
        // The tool stopping while the trial runs records Land as interrupted, so the run stays
        // retryable rather than sitting as an idle run nothing can pick up.
        await WithFreshStore(async store =>
        {
            var reporter = new PretendReporter();
            var events = new PretendEventHub();
            var logger = new RecordingLogger<RunCoordinator>();

            RunCoordinator? coordinator = null;

            coordinator = Coordinated(
                store,
                new PretendSteps(PretendSteps.Fine),
                new PretendPersonSteps(),
                new PretendLanding(),
                new PretendWorkspaces(),
                new DefaultWorkflowSource(),
                reporter,
                events,
                logger: logger,
                baseMerge: new StoppingBaseMerge(() => coordinator!.Dispose()));

            var started = await coordinator.StartAsync(Request());

            var stopped = await WaitUntil(store, started.Id, run => events.Closed.Contains(run.Id));

            Assert.Equal(RunState.Interrupted, stopped.State);
            Assert.Equal(RunStepState.Interrupted, State(stopped, "Land"));
            Assert.Equal(
                (stopped.Steps.Count - 1, RunStepState.Waiting, StepEvent.Interrupt, RunStepState.Interrupted),
                Tuples(store.Moves(started.Id))[^1]);

            Assert.DoesNotContain(RunMoment.Failed, reporter.Told);
            Assert.Contains(logger.Entries, entry => entry.Message.Contains("so the board was not told"));
        });
    }

    [Fact]
    public async Task StartAsync_LandingFailsAfterTheDraftOpened_LeavesTheDraftAlone()
    {
        var pullRequests = new PretendPullRequests();

        var landing = new PretendLanding(new LandingResult
        {
            Succeeded = false,
            Detail = "The branch could not be pushed to GitHub, so nothing was published.",
        });

        var run = await RunToCompletion(
            new PretendSteps(PretendSteps.Fine),
            landing,
            pullRequests: pullRequests,
            workflows: new ListSource(AgentStepRunnerTests.Kinds(
                RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Review, RunStepKind.Land)),
            discard: false);

        Assert.Equal(RunState.Failed, run.State);

        // The one exception to closing a failed run's draft: landing's own sentence already says
        // what is and is not published, and the draft is where the run's work can be looked at. It
        // is Discard, not the failure, that later closes it.
        Assert.Null(pullRequests.Closed);
    }

    [Fact]
    public async Task StartAsync_RunWithNoReviewOrApprove_OpensNoDraft()
    {
        var pullRequests = new PretendPullRequests();

        await RunToCompletion(new PretendSteps(PretendSteps.Fine), pullRequests: pullRequests, workflows: NoReviewList());

        // A run whose list has neither kind asks for its pull request at landing, exactly as it
        // did before #144: the coordinator opens nothing on its own.
        Assert.Null(pullRequests.Asked);
        Assert.Empty(pullRequests.Updated);
    }

    [Fact]
    public async Task StartAsync_UnknownAgent_ThrowsBeforeStoring()
    {
        await WithFreshStore(async store =>
        {
            using var coordinator = NewCoordinator(store);

            var refused = await Assert.ThrowsAsync<ArgumentException>(() =>
                coordinator.StartAsync(new StartRunRequest { Repository = "someone/some-repo", Agent = "codex" }));

            // A sentence a person can read, naming what they asked for and what there is.
            Assert.Contains("codex", refused.Message);
            Assert.Contains("claude", refused.Message);
            Assert.Null(refused.ParamName);
            Assert.Empty(store.All());
        });
    }

    [Fact]
    public async Task StartAsync_StepNamesUnknownAgent_RefusedBeforeAnyRunExists()
    {
        // A step may name its own agent (ADR-006). It has to be one this tool can run, checked at
        // start in the same sentence as the run's own, before any run exists.
        await WithFreshStore(async store =>
        {
            var list = new List<WorkflowStep>
            {
                new() { Kind = RunStepKind.Prepare, Name = "Prepare", Performer = RunPerformer.Tool },
                new() { Kind = RunStepKind.Plan, Name = "Plan", Performer = RunPerformer.Agent, Agent = "codex" },
                new() { Kind = RunStepKind.Land, Name = "Land", Performer = RunPerformer.Tool },
            };

            using var coordinator = NewCoordinator(store, workflows: new ListSource(list));

            var refused = await Assert.ThrowsAsync<ArgumentException>(() =>
                coordinator.StartAsync(new StartRunRequest { Repository = "someone/some-repo" }));

            Assert.Contains("codex", refused.Message);
            Assert.Contains("claude", refused.Message);
            Assert.Null(refused.ParamName);
            Assert.Empty(store.All());
        });
    }

    [Fact]
    public async Task StartAsync_UnknownReviewer_RefusedBeforeAgentsAreAsked()
    {
        // Asking the agents starts their own programs, so a name that can never be run is refused
        // before that is paid for.
        await WithFreshStore(async store =>
        {
            var listed = BothListed();

            using var coordinator = NewCoordinator(store, agents: BothAgents(), agentModels: listed);

            var refused = await Assert.ThrowsAsync<ArgumentException>(() =>
                coordinator.StartAsync(Request() with { Reviewer = "codex" }));

            Assert.Equal("Unknown agent 'codex'. Known agents: claude, opencode.", refused.Message);
            Assert.Equal(0, listed.Asked);
            Assert.Empty(store.All());
        });
    }

    [Fact]
    public async Task StartAsync_ChosenAgentUnavailable_RefusedBeforeAnyRunExists()
    {
        await WithFreshStore(async store =>
        {
            using var coordinator = NewCoordinator(
                store,
                agents: BothAgents(),
                agentModels: new PretendAgentModels(
                    PretendAgentModels.Claude,
                    PretendAgentModels.Unavailable(PretendAgentModels.Opencode, "'opencode models' printed no models.")));

            var refused = await Assert.ThrowsAsync<ArgumentException>(() =>
                coordinator.StartAsync(Request() with { Agent = "opencode" }));

            // Named, with the listing's own reason, so the person knows what to fix.
            Assert.Equal(
                "Agent 'opencode' is not available. 'opencode models' printed no models.",
                refused.Message);
            Assert.Null(refused.ParamName);
            Assert.Empty(store.All());
        });
    }

    [Fact]
    public async Task StartAsync_ModelNotOffered_RefusedBeforeAnyRunExists()
    {
        await WithFreshStore(async store =>
        {
            using var coordinator = NewCoordinator(store, agents: BothAgents(), agentModels: BothListed());

            var refused = await Assert.ThrowsAsync<ArgumentException>(() =>
                coordinator.StartAsync(Request() with { Model = "gpt-5" }));

            Assert.Equal(
                "Agent 'claude' does not offer the model 'gpt-5'. Its models: fable, opus, sonnet, haiku.",
                refused.Message);
            Assert.Empty(store.All());
        });
    }

    [Fact]
    public async Task StartAsync_ReviewerModelNotOffered_RefusedBeforeAnyRunExists()
    {
        // The defaulted reviewer is judged like a named one: opencode here, which has no opus.
        await WithFreshStore(async store =>
        {
            using var coordinator = NewCoordinator(store, agents: BothAgents(), agentModels: BothListed());

            var refused = await Assert.ThrowsAsync<ArgumentException>(() =>
                coordinator.StartAsync(Request() with { ReviewerModel = "opus" }));

            Assert.StartsWith("Agent 'opencode' does not offer the model 'opus'.", refused.Message);
            Assert.Empty(store.All());
        });
    }

    [Fact]
    public async Task StartAsync_ModelNotOfferedByALongList_NamesEightAndCountsTheRest()
    {
        // opencode can offer hundreds of models, and a refusal is one sentence a person reads.
        await WithFreshStore(async store =>
        {
            var many = PretendAgentModels.Opencode with
            {
                Models = Enumerable.Range(1, 20).Select(number => $"provider/model-{number}").ToList(),
            };

            using var coordinator = NewCoordinator(
                store, agents: BothAgents(), agentModels: new PretendAgentModels(PretendAgentModels.Claude, many));

            var refused = await Assert.ThrowsAsync<ArgumentException>(() =>
                coordinator.StartAsync(Request() with { Agent = "opencode", Model = "provider/other" }));

            Assert.EndsWith("provider/model-8 and 12 more.", refused.Message);
            Assert.DoesNotContain("provider/model-9", refused.Message);
        });
    }

    [Fact]
    public async Task StartAsync_StepNamesUnavailableAgent_RefusedBeforeAnyRunExists()
    {
        // A step's own agent has to be able to run as much as the chosen one does, or the run would
        // only find out when it reached that step.
        await WithFreshStore(async store =>
        {
            var list = new List<WorkflowStep>
            {
                new() { Kind = RunStepKind.Prepare, Name = "Prepare", Performer = RunPerformer.Tool },
                new() { Kind = RunStepKind.Plan, Name = "Plan", Performer = RunPerformer.Agent, Agent = "opencode" },
                new() { Kind = RunStepKind.Land, Name = "Land", Performer = RunPerformer.Tool },
            };

            using var coordinator = NewCoordinator(
                store,
                workflows: new ListSource(list),
                agents: BothAgents(),
                agentModels: new PretendAgentModels(
                    PretendAgentModels.Claude,
                    PretendAgentModels.Unavailable(PretendAgentModels.Opencode, "'opencode models' printed no models.")));

            var refused = await Assert.ThrowsAsync<ArgumentException>(() => coordinator.StartAsync(Request()));

            Assert.StartsWith("Agent 'opencode' is not available.", refused.Message);
            Assert.Empty(store.All());
        });
    }

    [Fact]
    public async Task StartAsync_StepNamesOnlyAModelTheChosenAgentLacks_RefusedBeforeAnyRunExists()
    {
        // The agent came from the choice made at start, so nobody configured this pairing, and the
        // run would only find out when it reached the step.
        await WithFreshStore(async store =>
        {
            var list = new List<WorkflowStep>
            {
                new() { Kind = RunStepKind.Prepare, Name = "Prepare", Performer = RunPerformer.Tool },
                new() { Kind = RunStepKind.Edit, Name = "Edit", Performer = RunPerformer.Agent, Model = "opus" },
                new() { Kind = RunStepKind.Land, Name = "Land", Performer = RunPerformer.Tool },
            };

            using var coordinator = NewCoordinator(
                store, workflows: new ListSource(list), agents: BothAgents(), agentModels: BothListed());

            var refused = await Assert.ThrowsAsync<ArgumentException>(() =>
                coordinator.StartAsync(Request() with { Agent = "opencode" }));

            Assert.Equal(
                "Step 'Edit' names the model 'opus' but no agent, so it would run under 'opencode', "
                + "which does not offer that model. Its models: opencode/big-pickle, anthropic/claude-sonnet-4-5.",
                refused.Message);
            Assert.Null(refused.ParamName);
            Assert.Empty(store.All());
        });
    }

    [Fact]
    public async Task StartAsync_ReviewNamesOnlyAModelTheDefaultReviewerLacks_RefusedBeforeAnyRunExists()
    {
        // A Review takes the reviewer, which is opencode here because Claude writes, so it is the
        // reviewer's list that the step's model is judged against.
        await WithFreshStore(async store =>
        {
            var list = new List<WorkflowStep>
            {
                new() { Kind = RunStepKind.Prepare, Name = "Prepare", Performer = RunPerformer.Tool },
                new() { Kind = RunStepKind.Edit, Name = "Edit", Performer = RunPerformer.Agent },
                new() { Kind = RunStepKind.Review, Name = "Review", Performer = RunPerformer.Agent, Model = "opus" },
                new() { Kind = RunStepKind.Land, Name = "Land", Performer = RunPerformer.Tool },
            };

            using var coordinator = NewCoordinator(
                store, workflows: new ListSource(list), agents: BothAgents(), agentModels: BothListed());

            var refused = await Assert.ThrowsAsync<ArgumentException>(() => coordinator.StartAsync(Request()));

            // The person never chose opencode, so the sentence says where it came from.
            Assert.Equal(
                "Step 'Review' names the model 'opus' but no agent, so it would run under the reviewer, "
                + "'opencode', which does not offer that model. Its models: opencode/big-pickle, "
                + "anthropic/claude-sonnet-4-5. No reviewer was chosen, so the review goes to the agent "
                + "that is not writing the change.",
                refused.Message);
            Assert.Empty(store.All());
        });
    }

    [Fact]
    public async Task StartAsync_ReviewNamesOnlyAModelTheNamedReviewerLacks_RefusedWithoutSayingWhy()
    {
        // The person named the reviewer, so the sentence has nothing to explain about where it
        // came from.
        await WithFreshStore(async store =>
        {
            var list = new List<WorkflowStep>
            {
                new() { Kind = RunStepKind.Prepare, Name = "Prepare", Performer = RunPerformer.Tool },
                new() { Kind = RunStepKind.Edit, Name = "Edit", Performer = RunPerformer.Agent },
                new() { Kind = RunStepKind.Review, Name = "Review", Performer = RunPerformer.Agent, Model = "opus" },
                new() { Kind = RunStepKind.Land, Name = "Land", Performer = RunPerformer.Tool },
            };

            using var coordinator = NewCoordinator(
                store, workflows: new ListSource(list), agents: BothAgents(), agentModels: BothListed());

            var refused = await Assert.ThrowsAsync<ArgumentException>(() =>
                coordinator.StartAsync(Request() with { Reviewer = "opencode" }));

            Assert.Equal(
                "Step 'Review' names the model 'opus' but no agent, so it would run under the reviewer, "
                + "'opencode', which does not offer that model. Its models: opencode/big-pickle, "
                + "anthropic/claude-sonnet-4-5.",
                refused.Message);
            Assert.Empty(store.All());
        });
    }

    [Fact]
    public async Task StartAsync_ReviewNamesOnlyAModelAndTheReviewerFellBack_RefusalSaysTheOtherWasUnavailable()
    {
        // The model was written for opencode, which cannot run here, so the review fell back to
        // Claude. A refusal naming only Claude would leave the person wondering why.
        await WithFreshStore(async store =>
        {
            var list = new List<WorkflowStep>
            {
                new() { Kind = RunStepKind.Prepare, Name = "Prepare", Performer = RunPerformer.Tool },
                new() { Kind = RunStepKind.Edit, Name = "Edit", Performer = RunPerformer.Agent },
                new() { Kind = RunStepKind.Review, Name = "Review", Performer = RunPerformer.Agent, Model = "anthropic/claude-sonnet-4-5" },
                new() { Kind = RunStepKind.Land, Name = "Land", Performer = RunPerformer.Tool },
            };

            using var coordinator = NewCoordinator(
                store,
                workflows: new ListSource(list),
                agents: BothAgents(),
                agentModels: new PretendAgentModels(
                    PretendAgentModels.Claude,
                    PretendAgentModels.Unavailable(PretendAgentModels.Opencode, "'opencode models' printed no models.")));

            var refused = await Assert.ThrowsAsync<ArgumentException>(() => coordinator.StartAsync(Request()));

            Assert.Equal(
                "Step 'Review' names the model 'anthropic/claude-sonnet-4-5' but no agent, so it would run "
                + "under the reviewer, 'claude', which does not offer that model. Its models: fable, opus, "
                + "sonnet, haiku. No reviewer was chosen and no other agent is available, so the writing "
                + "agent reviews too. Agent 'opencode' is not available. 'opencode models' printed no models.",
                refused.Message);
            Assert.Empty(store.All());
        });
    }

    [Fact]
    public async Task StartAsync_StagesGoBackwards_ThrowsBeforeStoring()
    {
        await WithFreshStore(async store =>
        {
            var kinds = AgentStepRunnerTests.Kinds(
                RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Edit, RunStepKind.Check, RunStepKind.Land);

            var backwards = kinds
                .Select((step, index) => index switch
                {
                    2 => step with { Stage = RunStage.Review },
                    3 => step with { Stage = RunStage.Implementation },
                    _ => step,
                })
                .ToList();

            using var coordinator = NewCoordinator(store, workflows: new ListSource(backwards));

            var refused = await Assert.ThrowsAsync<ArgumentException>(() =>
                coordinator.StartAsync(new StartRunRequest { Repository = "someone/some-repo" }));

            Assert.EndsWith(".", refused.Message);
            Assert.Empty(store.All());
        });
    }

    [Fact]
    public async Task StartAsync_LastStepNotInDeliveryStage_ThrowsBeforeStoring()
    {
        await WithFreshStore(async store =>
        {
            var kinds = AgentStepRunnerTests.Kinds(
                RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Edit, RunStepKind.Check, RunStepKind.Land);

            var landOutOfStage = kinds
                .Select((step, index) => index == 4 ? step with { Stage = RunStage.Review } : step)
                .ToList();

            using var coordinator = NewCoordinator(store, workflows: new ListSource(landOutOfStage));

            var refused = await Assert.ThrowsAsync<ArgumentException>(() =>
                coordinator.StartAsync(new StartRunRequest { Repository = "someone/some-repo" }));

            Assert.EndsWith(".", refused.Message);
            Assert.Empty(store.All());
        });
    }

    /// <summary>
    /// A restart loses every working-copy handle held in memory, while the folders stay on disk.
    /// Discard has to give those folders back all the same.
    /// </summary>
    [Fact]
    public async Task DiscardAsync_AfterRestart_ReleasesStoredWorkingCopy()
    {
        var folder = Directory.CreateTempSubdirectory("kn-coordinator-").FullName;
        var database = Path.Combine(folder, "runs.db");

        try
        {
            var run = NewStoredRun()
                .Succeeded(0, "Copied the repository and cut a branch.")
                .Failed(1, "The plan step failed.")
                with
                {
                    Directory = Path.Combine(folder, "runs", "31-aaaaaaaa"),
                    Branch = "run/31-the-agent-steps-aaaaaaaa",
                    BaseBranch = "main",
                    BaseCommit = PretendCommits.Head,
                };

            var first = new SqliteRunStore(database, NullLogger<SqliteRunStore>.Instance);

            using (NewCoordinator(first))
            {
                StoredRuns.AddWithMoves(first, run);
            }

            // A second coordinator on the same file is what the tool looks like after a restart:
            // the run is stored, but no handle to its working copy is held anywhere.
            var store = new SqliteRunStore(database, NullLogger<SqliteRunStore>.Instance);
            var workspaces = new PretendWorkspaces();

            using var after = NewCoordinator(store, workspaces: workspaces);

            Assert.True((await after.DiscardAsync(run.Id))!.Succeeded);

            var released = Assert.Single(workspaces.Released);

            Assert.Equal(run.Directory, released.Directory);
            Assert.Equal(run.Branch, released.Branch);
            Assert.Equal(run.BaseCommit, released.BaseCommit);
            Assert.Null(store.Find(run.Id));
        }
        finally
        {
            SqliteConnection.ClearAllPools();

            try
            {
                Directory.Delete(folder, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    [Fact]
    public async Task DiscardAsync_NoWorkingCopy_ReleasesNothing()
    {
        await WithFreshStore(async store =>
        {
            var workspaces = new PretendWorkspaces();

            using var coordinator = NewCoordinator(store, workspaces: workspaces);

            var run = NewStoredRun().Failed(0, "The repository could not be copied.");

            StoredRuns.AddWithMoves(store, run);

            Assert.True((await coordinator.DiscardAsync(run.Id))!.Succeeded);

            Assert.Empty(workspaces.Released);
            Assert.Null(store.Find(run.Id));
        });
    }

    /// <summary>
    /// The case the card was written for: Discard pressed on a run an agent is still working is
    /// refused and tears nothing out from under it; once cancelled and at rest, it succeeds.
    /// </summary>
    [Fact]
    public async Task DiscardAsync_WorkingAtCheck_RefusesAndKeepsTheRun()
    {
        await WithFreshStore(async store =>
        {
            var steps = new HeldSteps("Check");
            var workspaces = new PretendWorkspaces();

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), new PretendLanding(), workspaces,
                new DefaultWorkflowSource());

            var started = await coordinator.StartAsync(Request());

            await steps.Holding.WaitAsync(TimeSpan.FromSeconds(10));

            var refused = await coordinator.DiscardAsync(started.Id);

            Assert.NotNull(refused);
            Assert.False(refused.Succeeded);
            Assert.Contains("has not ended", refused.Detail);

            var running = store.Find(started.Id);

            Assert.NotNull(running);
            Assert.Equal(RunState.Working, running.State);
            Assert.True(Directory.Exists(running.Directory!));
            Assert.Empty(workspaces.Released);
            Assert.True(steps.IsHolding);

            Assert.True((await coordinator.CancelAsync(started.Id))!.Succeeded);

            await WaitUntil(store, started.Id, run => run.State is RunState.Cancelled);

            await Discarded(coordinator, started.Id);

            Assert.Null(store.Find(started.Id));
        });
    }

    /// <summary>A run waiting at a person's step has not ended, so Discard refuses it too.</summary>
    [Fact]
    public async Task DiscardAsync_WaitingAtAPersonsStep_RefusesAndKeepsTheRun()
    {
        await WithFreshStore(async store =>
        {
            using var coordinator = Coordinated(
                store, FlaggingOnce(), new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), new DefaultWorkflowSource());

            var started = await coordinator.StartAsync(Request());

            await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide"));

            Assert.Equal(RunState.Idle, store.Find(started.Id)!.State);

            var refused = await coordinator.DiscardAsync(started.Id);

            Assert.NotNull(refused);
            Assert.False(refused.Succeeded);
            Assert.Contains("has not ended", refused.Detail);
            Assert.NotNull(store.Find(started.Id));

            await Cleared(coordinator, started.Id);
        });
    }

    /// <summary>
    /// A run stuck between two steps (C4) has no person's step to answer and is refused a Discard,
    /// so Cancel is its only way off the board, and the run board offers it on that rule.
    /// </summary>
    [Fact]
    public async Task CancelAsync_RunStuckBetweenSteps_EndsItSoItCanBeDiscarded()
    {
        await WithFreshStore(async store =>
        {
            using var coordinator = NewCoordinator(store);

            var stuck = NewStoredRun().Succeeded(0, "Copied the repository and cut a branch.") with
            {
                Branch = "run/31-the-agent-steps-aaaaaaaa",
                Directory = Path.Combine(Path.GetTempPath(), "kn-discard-stuck"),
                BaseBranch = "main",
                BaseCommit = PretendCommits.Head,
            };

            StoredRuns.AddWithMoves(store, stuck);

            Assert.Equal(RunState.Idle, store.Find(stuck.Id)!.State);
            Assert.False((await coordinator.DiscardAsync(stuck.Id))!.Succeeded);

            Assert.True((await coordinator.CancelAsync(stuck.Id))!.Succeeded);
            Assert.True((await coordinator.DiscardAsync(stuck.Id))!.Succeeded);
            Assert.Null(store.Find(stuck.Id));
        });
    }

    /// <summary>
    /// A failure is recorded before its pass has finished, and a Discard then would race the pass's
    /// tail. The rebuild of the draft after the failure is held, because the close comes before the
    /// failure is recorded.
    /// </summary>
    [Fact]
    public async Task DiscardAsync_FailureRecordedButPassUnwinding_RefusesUntilThePassRests()
    {
        await WithFreshStore(async store =>
        {
            var updating = new TaskCompletionSource();
            var release = new TaskCompletionSource();

            var pullRequests = new PretendPullRequests
            {
                WhenUpdated = () =>
                {
                    updating.TrySetResult();

                    return release.Task;
                },
            };

            var steps = new PretendSteps(step => step == "Review"
                ? new AgentStepResult { Succeeded = false, Detail = "The review step failed." }
                : PretendSteps.Fine(step));

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), new PretendLanding(), new PretendWorkspaces(),
                new ListSource(AgentStepRunnerTests.Kinds(
                    RunStepKind.Prepare,
                    RunStepKind.Plan,
                    RunStepKind.Edit,
                    RunStepKind.Review,
                    RunStepKind.Land)),
                pullRequests: pullRequests);

            var started = await coordinator.StartAsync(Request());

            await WaitUntil(store, started.Id, run => run.State is RunState.Failed);
            await updating.Task.WaitAsync(TimeSpan.FromSeconds(10));

            var refused = await coordinator.DiscardAsync(started.Id);

            Assert.NotNull(refused);
            Assert.False(refused.Succeeded);
            Assert.Contains("still stopping", refused.Detail);
            Assert.NotNull(store.Find(started.Id));

            release.SetResult();

            await Discarded(coordinator, started.Id);

            Assert.Null(store.Find(started.Id));
        });
    }

    /// <summary>Discarding while an answer is sealed would delete the working copy it writes into.</summary>
    [Fact]
    public async Task DiscardAsync_AnAnswerHoldsTheSlot_Refuses()
    {
        await WithFreshStore(async store =>
        {
            var start = new TaskCompletionSource();
            var release = new TaskCompletionSource();

            using var coordinator = Coordinated(
                store, FlaggingOnce(), new HoldingPersonSteps(start, release.Task), new PretendLanding(),
                new PretendWorkspaces(), new DefaultWorkflowSource());

            var started = await coordinator.StartAsync(Request());

            await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide"));

            var answering = coordinator.AnswerAsync(started.Id, "Go again.", DecideAnswer.ContinueWithFeedback);

            await start.Task.WaitAsync(TimeSpan.FromSeconds(10));

            var refused = await coordinator.DiscardAsync(started.Id);

            Assert.NotNull(refused);
            Assert.False(refused.Succeeded);
            Assert.Contains("already being answered or cancelled", refused.Detail);

            release.SetResult();

            Assert.True((await answering)!.Succeeded);

            await Cleared(coordinator, started.Id);
        });
    }

    /// <summary>
    /// A cancel commits and pushes what the agent left, so a discard in the middle of it would delete
    /// the working copy under that commit.
    /// </summary>
    [Fact]
    public async Task DiscardAsync_ACancelHoldsTheSlot_Refuses()
    {
        await WithFreshStore(async store =>
        {
            var recording = new TaskCompletionSource();
            var release = new TaskCompletionSource();

            var steps = new HeldSteps("Check")
            {
                WhenRecordingCancel = () =>
                {
                    recording.TrySetResult();

                    return release.Task;
                },
            };

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), new PretendLanding(), new PretendWorkspaces(),
                new DefaultWorkflowSource());

            var started = await coordinator.StartAsync(Request());

            await steps.Holding.WaitAsync(TimeSpan.FromSeconds(10));

            var cancelling = coordinator.CancelAsync(started.Id);

            await recording.Task.WaitAsync(TimeSpan.FromSeconds(10));

            var refused = await coordinator.DiscardAsync(started.Id);

            Assert.NotNull(refused);
            Assert.False(refused.Succeeded);
            Assert.Contains("already being answered or cancelled", refused.Detail);
            Assert.NotNull(store.Find(started.Id));

            release.SetResult();

            Assert.True((await cancelling)!.Succeeded);

            await Discarded(coordinator, started.Id);
        });
    }

    /// <summary>
    /// A discard in the middle of a merge would read the pull request as open and undo the work
    /// being merged.
    /// </summary>
    [Fact]
    public async Task DiscardAsync_AMergeHoldsTheSlot_Refuses()
    {
        await WithFreshStore(async store =>
        {
            var merging = new TaskCompletionSource();
            var release = new TaskCompletionSource();

            var pullRequests = new PretendPullRequests
            {
                WhenMerging = () =>
                {
                    merging.TrySetResult();

                    return release.Task;
                },
            };

            var branches = new PretendBranches();

            using var coordinator = NewCoordinator(store, pullRequests: pullRequests, branches: branches);

            var run = FinishedRunWithCard();

            StoredRuns.AddWithMoves(store, run);

            var merge = coordinator.MergeAsync(run.Id);

            await merging.Task.WaitAsync(TimeSpan.FromSeconds(10));

            var refused = await coordinator.DiscardAsync(run.Id);

            Assert.NotNull(refused);
            Assert.False(refused.Succeeded);

            release.SetResult();

            Assert.True((await merge)!.Succeeded);
            Assert.Null(pullRequests.Closed);
            Assert.Empty(branches.Deleted);
            Assert.Null(store.Find(run.Id));
        });
    }

    /// <summary>
    /// Undoing a run takes several GitHub calls, and the tool stopping cuts them short. Forgetting
    /// the run then would leave its draft open with no row to discard it from again.
    /// </summary>
    [Fact]
    public async Task DiscardAsync_ToolStopsDuringTheUndo_KeepsTheRun()
    {
        await WithFreshStore(async store =>
        {
            var asked = new TaskCompletionSource();
            var release = new TaskCompletionSource();

            var pullRequests = new PretendPullRequests
            {
                WhenStateAsked = () =>
                {
                    asked.TrySetResult();

                    return release.Task;
                },
            };

            var workspaces = new PretendWorkspaces();

            using var coordinator = NewCoordinator(store, workspaces: workspaces, pullRequests: pullRequests);

            var run = FinishedRunWithCard();

            StoredRuns.AddWithMoves(store, run);

            var discarding = coordinator.DiscardAsync(run.Id);

            await asked.Task.WaitAsync(TimeSpan.FromSeconds(10));

            coordinator.Dispose();
            release.SetResult();

            var refused = await discarding;

            Assert.NotNull(refused);
            Assert.False(refused.Succeeded);
            Assert.Contains("stopping", refused.Detail);
            Assert.NotNull(store.Find(run.Id));
            Assert.Empty(workspaces.Released);
        });
    }

    /// <summary>
    /// A finished run with an open pull request: Discard closes it, never merges it, deletes its
    /// branch, puts the card back, and forgets the run.
    /// </summary>
    [Fact]
    public async Task DiscardAsync_FinishedRunWithAnOpenPullRequest_ClosesDeletesMovesAndForgets()
    {
        await WithFreshStore(async store =>
        {
            var pullRequests = new PretendPullRequests();
            var branches = new PretendBranches();
            var board = new PretendBoardWriter();

            using var coordinator = NewCoordinator(
                store, pullRequests: pullRequests, branches: branches, board: board);

            var run = FinishedRunWithCard();

            StoredRuns.AddWithMoves(store, run);

            var result = await coordinator.DiscardAsync(run.Id);

            Assert.True(result!.Succeeded);
            Assert.Equal(["state", "close"], pullRequests.Calls);
            Assert.Equal(("someone/some-repo", 50), pullRequests.Closed);
            Assert.Equal(("someone/some-repo", run.Branch!), Assert.Single(branches.Deleted));
            Assert.Equal(("PVTI_abc123", "In progress"), Assert.Single(board.Moves));
            Assert.Null(store.Find(run.Id));
        });
    }

    /// <summary>
    /// A draft already closed, which most failed or cancelled runs leave, is not closed again, and
    /// its branch and card are still undone.
    /// </summary>
    [Fact]
    public async Task DiscardAsync_PullRequestAlreadyClosed_DeletesAndMovesWithoutClosing()
    {
        await WithFreshStore(async store =>
        {
            var pullRequests = new PretendPullRequests { State = PullRequestState.Closed };
            var branches = new PretendBranches();
            var board = new PretendBoardWriter();

            using var coordinator = NewCoordinator(
                store, pullRequests: pullRequests, branches: branches, board: board);

            var run = FinishedRunWithCard();

            StoredRuns.AddWithMoves(store, run);

            Assert.True((await coordinator.DiscardAsync(run.Id))!.Succeeded);

            Assert.Equal(["state"], pullRequests.Calls);
            Assert.Single(branches.Deleted);
            Assert.Single(board.Moves);
            Assert.Null(store.Find(run.Id));
        });
    }

    /// <summary>
    /// A failed run that never opened a pull request still has a branch to delete, and GitHub is
    /// never asked about a pull request.
    /// </summary>
    [Fact]
    public async Task DiscardAsync_FailedRunWithNoPullRequest_DeletesTheBranchAndAsksNoPullRequest()
    {
        await WithFreshStore(async store =>
        {
            var pullRequests = new PretendPullRequests();
            var branches = new PretendBranches();

            using var coordinator = NewCoordinator(
                store, pullRequests: pullRequests, branches: branches);

            var run = NewStoredRun()
                .Succeeded(0, "Copied the repository and cut a branch.")
                .Failed(1, "The plan step failed.")
                with
                {
                    Branch = "run/31-the-agent-steps-aaaaaaaa",
                    Directory = Path.Combine(Path.GetTempPath(), "kn-discard-failed"),
                    BaseBranch = "main",
                    BaseCommit = PretendCommits.Head,
                };

            StoredRuns.AddWithMoves(store, run);

            Assert.True((await coordinator.DiscardAsync(run.Id))!.Succeeded);

            Assert.Empty(pullRequests.Calls);
            Assert.Equal(("someone/some-repo", run.Branch), Assert.Single(branches.Deleted));
            Assert.Null(store.Find(run.Id));
        });
    }

    /// <summary>
    /// A pull request already merged is the one exception: nothing is closed or deleted, the card
    /// stays put, and only the run is forgotten.
    /// </summary>
    [Fact]
    public async Task DiscardAsync_MergedPullRequest_TouchesNothingPublishedAndStillForgets()
    {
        await WithFreshStore(async store =>
        {
            var pullRequests = new PretendPullRequests { State = PullRequestState.Merged };
            var branches = new PretendBranches();
            var board = new PretendBoardWriter();
            var workspaces = new PretendWorkspaces();

            using var coordinator = NewCoordinator(
                store, workspaces: workspaces, pullRequests: pullRequests, branches: branches, board: board);

            var run = FinishedRunWithCard();

            StoredRuns.AddWithMoves(store, run);

            Assert.True((await coordinator.DiscardAsync(run.Id))!.Succeeded);

            Assert.Equal(["state"], pullRequests.Calls);
            Assert.Empty(branches.Deleted);
            Assert.Empty(board.Moves);
            Assert.Null(store.Find(run.Id));
            Assert.Single(workspaces.Released);
        });
    }

    /// <summary>
    /// Unread, a merged pull request cannot be told from an open one, so nothing is undone, and the
    /// run is still forgotten.
    /// </summary>
    [Fact]
    public async Task DiscardAsync_StateUnreadable_UndoesNothingAndStillForgets()
    {
        await WithFreshStore(async store =>
        {
            var pullRequests = new PretendPullRequests { RefuseState = "GitHub could not be reached." };
            var branches = new PretendBranches();
            var board = new PretendBoardWriter();
            var workspaces = new PretendWorkspaces();

            using var coordinator = NewCoordinator(
                store, workspaces: workspaces, pullRequests: pullRequests, branches: branches, board: board);

            var run = FinishedRunWithCard();

            StoredRuns.AddWithMoves(store, run);

            Assert.True((await coordinator.DiscardAsync(run.Id))!.Succeeded);

            Assert.Null(pullRequests.Closed);
            Assert.Empty(branches.Deleted);
            Assert.Empty(board.Moves);
            Assert.Null(store.Find(run.Id));
            Assert.Single(workspaces.Released);
        });
    }

    /// <summary>
    /// A card run again while earlier runs of it are on the board sits where they moved it, so the
    /// column to go back to is the earliest recorded one, not the column the card was in.
    /// </summary>
    [Fact]
    public async Task StartAsync_EarlierRunsOfTheCardOnTheBoard_KeepsTheEarliestStartingColumn()
    {
        await WithFreshStore(async store =>
        {
            using var coordinator = NewCoordinator(store);

            var now = DateTimeOffset.UtcNow;

            // The oldest was stored before columns were recorded, so it has none to give.
            StoredRuns.AddWithMoves(store, FinishedRunWithCard("aaaaaa01") with
            {
                StartedFromStatus = null,
                StartedAt = now.AddHours(-3),
            });
            StoredRuns.AddWithMoves(store, FinishedRunWithCard("aaaaaa02") with
            {
                StartedFromStatus = "Todo",
                StartedAt = now.AddHours(-2),
            });
            StoredRuns.AddWithMoves(store, FinishedRunWithCard("aaaaaa03") with
            {
                StartedFromStatus = "In progress",
                StartedAt = now.AddHours(-1),
            });

            var again = await coordinator.StartAsync(
                Request() with { ItemId = "PVTI_abc123", StartedFromStatus = "In review" });

            Assert.Equal("Todo", again.StartedFromStatus);

            await Cleared(coordinator, again.Id);
        });
    }

    /// <summary>
    /// Discarding one run of a card while another is under way leaves the card where it is: moving
    /// it back would make a card that is being worked look ready to start.
    /// </summary>
    [Fact]
    public async Task DiscardAsync_AnotherRunOfTheCardUnderWay_LeavesTheCard()
    {
        await WithFreshStore(async store =>
        {
            var board = new PretendBoardWriter();

            using var coordinator = NewCoordinator(store, board: board);

            var ended = FinishedRunWithCard("aaaaaa01");
            var underWay = NewStoredRun("aaaaaa02").Succeeded(0, "Copied the repository and cut a branch.") with
            {
                ItemId = ended.ItemId,
                StartedFromStatus = ended.StartedFromStatus,
            };

            StoredRuns.AddWithMoves(store, ended);
            StoredRuns.AddWithMoves(store, underWay);

            Assert.False(store.Find(underWay.Id)!.State.IsEnded());
            Assert.True((await coordinator.DiscardAsync(ended.Id))!.Succeeded);
            Assert.Empty(board.Moves);
        });
    }

    /// <summary>
    /// Another run of the card that has ended does not hold it: it may never move the card itself,
    /// being merged or stored before columns were, and two discarded at once must not each wait on
    /// the other.
    /// </summary>
    [Fact]
    public async Task DiscardAsync_AnotherRunOfTheCardEnded_StillMovesTheCard()
    {
        await WithFreshStore(async store =>
        {
            var board = new PretendBoardWriter();

            using var coordinator = NewCoordinator(store, board: board);

            var first = FinishedRunWithCard("aaaaaa01");
            var second = FinishedRunWithCard("aaaaaa02");

            StoredRuns.AddWithMoves(store, first);
            StoredRuns.AddWithMoves(store, second);

            Assert.True((await coordinator.DiscardAsync(first.Id))!.Succeeded);
            Assert.Equal(("PVTI_abc123", "In progress"), Assert.Single(board.Moves));
        });
    }

    /// <summary>
    /// Merge still merges and then discards, and the discard undoes nothing: it never asks GitHub,
    /// which may still read the pull request as open, and leaves the card where the merge put it.
    /// </summary>
    [Fact]
    public async Task MergeAsync_FinishedRunWithACard_DiscardsWithoutUndoingAnything()
    {
        await WithFreshStore(async store =>
        {
            var pullRequests = new PretendPullRequests();
            var branches = new PretendBranches();
            var board = new PretendBoardWriter();
            var reporter = new PretendReporter();

            using var coordinator = NewCoordinator(
                store, reporter: reporter, pullRequests: pullRequests, branches: branches, board: board);

            var run = FinishedRunWithCard();

            StoredRuns.AddWithMoves(store, run);

            Assert.True((await coordinator.MergeAsync(run.Id))!.Succeeded);

            Assert.Equal(["merge"], pullRequests.Calls);
            Assert.Contains(RunMoment.PullRequestMerged, reporter.Told);
            Assert.Empty(branches.Deleted);
            Assert.Empty(board.Moves);
            Assert.Null(store.Find(run.Id));
        });
    }

    /// <summary>
    /// A merge in the middle of a discard would merge work the discard is about to undo.
    /// </summary>
    [Fact]
    public async Task MergeAsync_ADiscardHoldsTheSlot_Refuses()
    {
        await WithFreshStore(async store =>
        {
            var asked = new TaskCompletionSource();
            var release = new TaskCompletionSource();

            var pullRequests = new PretendPullRequests
            {
                WhenStateAsked = () =>
                {
                    asked.TrySetResult();

                    return release.Task;
                },
            };

            using var coordinator = NewCoordinator(store, pullRequests: pullRequests);

            var run = FinishedRunWithCard();

            StoredRuns.AddWithMoves(store, run);

            var discarding = coordinator.DiscardAsync(run.Id);

            await asked.Task.WaitAsync(TimeSpan.FromSeconds(10));

            var refused = await coordinator.MergeAsync(run.Id);

            Assert.NotNull(refused);
            Assert.False(refused.Succeeded);
            Assert.Null(pullRequests.Merged);

            release.SetResult();

            Assert.True((await discarding)!.Succeeded);
        });
    }

    /// <summary>
    /// A finished run's pass still tells the board its pull request opened. Merging then would leave
    /// the discard after the merge refused, so the merge is refused first and nothing is merged.
    /// </summary>
    [Fact]
    public async Task MergeAsync_PassStillUnwinding_RefusesUntilThePassRests()
    {
        await WithFreshStore(async store =>
        {
            var telling = new TaskCompletionSource();
            var release = new TaskCompletionSource();

            var reporter = new PretendReporter
            {
                WhenTold = moment =>
                {
                    if (moment is not RunMoment.PullRequestOpened)
                    {
                        return Task.CompletedTask;
                    }

                    telling.TrySetResult();

                    return release.Task;
                },
            };

            var pullRequests = new PretendPullRequests();

            using var coordinator = Coordinated(
                store, new PretendSteps(PretendSteps.Fine), new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), new DefaultWorkflowSource(), reporter, pullRequests: pullRequests);

            var started = await coordinator.StartAsync(Request());

            await telling.Task.WaitAsync(TimeSpan.FromSeconds(10));

            Assert.Equal(RunState.Finished, store.Find(started.Id)!.State);

            var refused = await coordinator.MergeAsync(started.Id);

            Assert.NotNull(refused);
            Assert.False(refused.Succeeded);
            Assert.Contains("still stopping", refused.Detail);
            Assert.Null(pullRequests.Merged);

            release.SetResult();

            await Discarded(coordinator, started.Id);
        });
    }

    /// <summary>
    /// A run stored before the column was recorded has nowhere to go back to, and a run started off
    /// the board has no card, so neither asks the board to move anything.
    /// </summary>
    [Fact]
    public async Task DiscardAsync_NoCardOrNoStartingColumn_NeverMovesTheBoard()
    {
        await WithFreshStore(async store =>
        {
            var board = new PretendBoardWriter();

            using var coordinator = NewCoordinator(store, board: board);

            var noColumn = FinishedRunWithCard("aaaaaa01") with { StartedFromStatus = null };
            var noCard = FinishedRunWithCard("aaaaaa02") with { ItemId = null };

            StoredRuns.AddWithMoves(store, noColumn);
            StoredRuns.AddWithMoves(store, noCard);

            Assert.True((await coordinator.DiscardAsync(noColumn.Id))!.Succeeded);
            Assert.True((await coordinator.DiscardAsync(noCard.Id))!.Succeeded);

            Assert.Empty(board.Moves);
        });
    }

    /// <summary>
    /// A run that cannot be cleared from the board is worse than a branch left behind, so a close,
    /// branch deletion or card move that throws lets the steps after it run, and the run still goes.
    /// </summary>
    [Fact]
    public async Task DiscardAsync_AStandInThrows_CarriesOnAndForgets()
    {
        await WithFreshStore(async store =>
        {
            var branches = new PretendBranches();
            var board = new PretendBoardWriter();

            using (var coordinator = NewCoordinator(
                store, pullRequests: new PretendPullRequests { RefuseClose = "GitHub said no." }, branches: branches, board: board))
            {
                var run = FinishedRunWithCard("aaaaaa01");

                StoredRuns.AddWithMoves(store, run);

                Assert.True((await coordinator.DiscardAsync(run.Id))!.Succeeded);
                Assert.Single(branches.Deleted);
                Assert.Single(board.Moves);
                Assert.Null(store.Find(run.Id));
            }

            board = new PretendBoardWriter();

            using (var coordinator = NewCoordinator(store, branches: new PretendBranches("GitHub said no."), board: board))
            {
                var run = FinishedRunWithCard("aaaaaa02");

                StoredRuns.AddWithMoves(store, run);

                Assert.True((await coordinator.DiscardAsync(run.Id))!.Succeeded);
                Assert.Single(board.Moves);
                Assert.Null(store.Find(run.Id));
            }

            var workspaces = new PretendWorkspaces();

            using (var coordinator = NewCoordinator(
                store, workspaces: workspaces, board: new PretendBoardWriter(refuse: "GitHub said no.")))
            {
                var run = FinishedRunWithCard("aaaaaa03");

                StoredRuns.AddWithMoves(store, run);

                Assert.True((await coordinator.DiscardAsync(run.Id))!.Succeeded);
                Assert.Single(workspaces.Released);
                Assert.Null(store.Find(run.Id));
            }
        });
    }

    /// <summary>
    /// The column a card started from is recorded at start, and a run stored without it reads as
    /// none, so its card is never moved.
    /// </summary>
    [Fact]
    public async Task StartAsync_RequestNamesTheStartingColumn_CopiesItOntoTheRun()
    {
        var run = await RunToCompletion(
            new PretendSteps(PretendSteps.Fine),
            request: Request() with { StartedFromStatus = "In progress" });

        Assert.Equal("In progress", run.StartedFromStatus);

        await WithFreshStore(store =>
        {
            var stored = StoredRuns.AddWithMoves(store, NewStoredRun().Failed(0, "The repository could not be copied."));

            Assert.Null(store.Find(stored.Id)!.StartedFromStatus);

            return Task.CompletedTask;
        });
    }

    /// <summary>
    /// The startup visit that ends whatever a restart left mid-step. No agent survives a
    /// restart, so a run left "running" would otherwise sit that way forever.
    /// </summary>
    [Fact]
    public async Task EndInterruptedRunsAsync_StepRunning_InterruptsItAndLeavesTheRestWaiting()
    {
        await WithFreshStore(async store =>
        {
            var reporter = new PretendReporter();

            using var coordinator = NewCoordinator(store, reporter);

            var run = NewStoredRun()
                .Succeeded(0, "Copied the repository and cut a branch.")
                .Starting(1);

            StoredRuns.AddWithMoves(store, run);

            await coordinator.EndInterruptedRunsAsync();

            var after = store.Find(run.Id)!;

            // C2: found at the next start.
            Assert.Equal(RunState.Interrupted, after.State);
            Assert.Equal(RunStepState.Succeeded, State(after, "Prepare"));
            Assert.Equal(RunStepState.Interrupted, State(after, "Plan"));
            Assert.Equal(
                "The tool was stopped before this step finished.",
                Step(after, "Plan").Detail);
            Assert.Equal(
                (1, RunStepState.Running, StepEvent.Interrupt, RunStepState.Interrupted),
                Tuples(store.Moves(run.Id))[^1]);

            // The steps after it stay waiting, with no move; the page draws a waiting step of an
            // ended run as skipped, so a step nobody will now reach does not look like it is coming.
            Assert.Equal(RunStepState.Waiting, State(after, "Edit"));
            Assert.Equal(RunStepState.Waiting, State(after, "Check"));
            Assert.Equal(RunStepState.Waiting, State(after, "Land"));

            // Moving a card because a machine had a bad minute is worse than leaving it where its
            // owner put it, so the board is never told about this.
            Assert.Empty(reporter.Told);
        });
    }

    [Fact]
    public async Task EndInterruptedRunsAsync_FinishedRun_LeavesItUnchanged()
    {
        await WithFreshStore(async store =>
        {
            var reporter = new PretendReporter();

            using var coordinator = NewCoordinator(store, reporter);

            var finished = NewStoredRun()
                .Succeeded(0, "Copied the repository and cut a branch.")
                .Succeeded(1, "Wrote a plan.")
                .Succeeded(2, "Made the change.")
                .Succeeded(3, "Reviewed the change: PASS.")
                .Succeeded(4, "The checks passed.")
                .Succeeded(5, "Pushed the branch and opened pull request #50.") with
            {
                PullRequestNumber = 50,
                PullRequestUrl = "https://github.com/someone/some-repo/pull/50",
            };

            StoredRuns.AddWithMoves(store, finished);

            await coordinator.EndInterruptedRunsAsync();

            var after = store.Find(finished.Id)!;

            Assert.Equal(RunState.Finished, after.State);
            Assert.Equal(50, after.PullRequestNumber);
            Assert.Equal("https://github.com/someone/some-repo/pull/50", after.PullRequestUrl);

            foreach (var step in after.Steps)
            {
                Assert.Equal(RunStepState.Succeeded, step.State);
            }

            Assert.Empty(reporter.Told);
        });
    }

    [Fact]
    public async Task EndInterruptedRunsAsync_Always_ClosesEveryTranscript()
    {
        await WithFreshStore(async store =>
        {
            var hub = new PretendEventHub();

            using var coordinator = NewCoordinator(store, events: hub);

            var running = NewStoredRun("aaaaaaaa").Succeeded(0, "Copied the repository and cut a branch.").Starting(1);
            var finished = NewStoredRun("bbbbbbbb")
                .Succeeded(0, "Copied the repository and cut a branch.")
                .Succeeded(1, "Wrote a plan.")
                .Succeeded(2, "Made the change.")
                .Succeeded(3, "Reviewed the change: PASS.")
                .Succeeded(4, "The checks passed.")
                .Succeeded(5, "Pushed the branch and opened pull request #50.");

            StoredRuns.AddWithMoves(store, running);
            StoredRuns.AddWithMoves(store, finished);

            await coordinator.EndInterruptedRunsAsync();

            Assert.Contains(running.Id, hub.Closed);
            Assert.Contains(finished.Id, hub.Closed);
        });
    }

    [Fact]
    public async Task EndInterruptedRunsAsync_EmptyStore_DoesNothing()
    {
        await WithFreshStore(async store =>
        {
            var reporter = new PretendReporter();

            using var coordinator = NewCoordinator(store, reporter);

            await coordinator.EndInterruptedRunsAsync();

            Assert.Empty(store.All());
            Assert.Empty(reporter.Told);
        });
    }

    /// <summary>
    /// A run that fails while its working copy is made has no branch to write down why, so the
    /// store is the only place that sentence is kept. After a restart it has to be the same one
    /// the board showed at the time.
    /// </summary>
    [Fact]
    public async Task EndInterruptedRunsAsync_PrepareFailed_KeepsItsSentence()
    {
        var folder = Directory.CreateTempSubdirectory("kn-coordinator-").FullName;
        var database = Path.Combine(folder, "runs.db");

        try
        {
            // The real provider, whose own name check refuses the repository before git is run,
            // so the sentence under test is one the tool actually writes.
            var provider = new WorkspaceProvider(
                new GitRunner(new ProcessRunner(), NullLogger<GitRunner>.Instance),
                Options.Create(new WorkspaceOptions { Root = Path.Combine(folder, "workspaces") }),
                NullLogger<WorkspaceProvider>.Instance);

            var first = new SqliteRunStore(database, NullLogger<SqliteRunStore>.Instance);

            Run failed;

            using (var coordinator = NewCoordinator(first, workspaces: provider))
            {
                var started = await coordinator.StartAsync(Request() with { Repository = "not-a-repository" });

                failed = await WaitUntil(first, started.Id, run => run.State == RunState.Failed);
            }

            // Read from the run rather than typed here, or this would test the provider's wording
            // instead of what survives.
            var sentence = Step(failed, "Prepare").Detail;

            Assert.Equal(RunStepState.Failed, State(failed, "Prepare"));
            Assert.False(string.IsNullOrWhiteSpace(sentence));

            // A second store and coordinator on the same file is what the tool looks like after a
            // restart, and the startup visit is the first thing it does.
            var second = new SqliteRunStore(database, NullLogger<SqliteRunStore>.Instance);

            using var after = NewCoordinator(second);

            await after.EndInterruptedRunsAsync();

            var kept = after.Find(failed.Id)!;

            Assert.Equal(RunStepState.Failed, State(kept, "Prepare"));
            Assert.Equal(sentence, Step(kept, "Prepare").Detail);

            foreach (var step in kept.Steps.SkipWhile(step => step.Name != "Prepare").Skip(1))
            {
                Assert.Equal(RunStepState.Waiting, step.State);
            }

            // The startup visit only ends steps still running, so it left this run as it was.
            Assert.Equal(
                failed.Steps.Select(step => step.State),
                kept.Steps.Select(step => step.State));
        }
        finally
        {
            SqliteConnection.ClearAllPools();

            try
            {
                Directory.Delete(folder, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    /// <summary>
    /// Merging is the last thing a person does with a run, and the only act here they trigger
    /// rather than watch. The pull request is merged, the card may move, and the run goes.
    /// </summary>
    [Fact]
    public async Task MergeAsync_FinishedRun_MergesReportsAndDiscards()
    {
        await WithFreshStore(async store =>
        {
            var pullRequests = new PretendPullRequests();
            var reporter = new PretendReporter();

            using var coordinator = NewCoordinator(store, reporter, pullRequests: pullRequests);

            var run = FinishedRun();
            StoredRuns.AddWithMoves(store, run);

            var result = await coordinator.MergeAsync(run.Id);

            Assert.NotNull(result);
            Assert.True(result.Succeeded);

            // The merge names the repository and the pull request, and nothing else.
            Assert.Equal(("someone/some-repo", 50), pullRequests.Merged);

            // The one moment the tool writes because a person chose it: the card is done.
            Assert.Equal([RunMoment.PullRequestMerged], reporter.Told);

            // Nothing is left on the run board. The pull request it was waiting on is merged.
            Assert.Null(store.Find(run.Id));
        });
    }

    [Fact]
    public async Task MergeAsync_RunWithoutPullRequest_RefusesAndKeepsRun()
    {
        await WithFreshStore(async store =>
        {
            var pullRequests = new PretendPullRequests();

            using var coordinator = NewCoordinator(store, pullRequests: pullRequests);

            var run = NewStoredRun();
            store.Add(run);

            var result = await coordinator.MergeAsync(run.Id);

            Assert.NotNull(result);
            Assert.False(result.Succeeded);
            Assert.Contains("no pull request", result.Detail);

            // GitHub was never asked, and the run is still there.
            Assert.Null(pullRequests.Merged);
            Assert.NotNull(store.Find(run.Id));
        });
    }

    [Fact]
    public async Task MergeAsync_FailedRunWithADraft_RefusesAndKeepsRun()
    {
        await WithFreshStore(async store =>
        {
            var pullRequests = new PretendPullRequests();

            using var coordinator = NewCoordinator(store, pullRequests: pullRequests);

            // What a run that failed after its draft opened looks like: the number stays on it, so
            // the board keeps linking to the draft it closed, and the state is Failed.
            var run = NewStoredRun()
                .Succeeded(0, "Copied the repository and cut a branch.")
                .Succeeded(1, "Wrote a plan.")
                .Failed(2, "The edit step failed.") with
            {
                PullRequestNumber = 50,
                PullRequestUrl = "https://github.com/someone/some-repo/pull/50",
            };

            StoredRuns.AddWithMoves(store, run);

            var result = await coordinator.MergeAsync(run.Id);

            Assert.NotNull(result);
            Assert.False(result.Succeeded);
            Assert.Contains("did not finish", result.Detail);

            // GitHub was never asked, and the run is still there.
            Assert.Null(pullRequests.Merged);
            Assert.NotNull(store.Find(run.Id));
        });
    }

    [Fact]
    public async Task MergeAsync_GitHubRefuses_LeavesRunAlone()
    {
        await WithFreshStore(async store =>
        {
            var pullRequests = new PretendPullRequests { RefuseMerge = "Pull request is not mergeable." };
            var reporter = new PretendReporter();

            using var coordinator = NewCoordinator(store, reporter, pullRequests: pullRequests);

            var run = FinishedRun();
            StoredRuns.AddWithMoves(store, run);

            await Assert.ThrowsAsync<GitHubCliException>(() => coordinator.MergeAsync(run.Id));

            // A refused merge changes nothing: the card is not moved and the run is not forgotten,
            // so the person can see why and try again.
            Assert.Empty(reporter.Told);
            Assert.NotNull(store.Find(run.Id));
        });
    }

    [Fact]
    public async Task MergeAsync_NoSuchRun_ReturnsNull()
    {
        await WithFreshStore(async store =>
        {
            using var coordinator = NewCoordinator(store);

            Assert.Null(await coordinator.MergeAsync("nope"));
        });
    }

    /// <summary>
    /// The page's material for a gate: every step that has words, in order, each read out of the
    /// commit that sealed its file rather than out of the working copy.
    /// </summary>
    [Fact]
    public async Task WordsAsync_StepsWithFiles_ReturnsEachStepsWordsInOrder()
    {
        using var folder = new TempFolder();

        await WithFreshStore(async store =>
        {
            var run = (NewStoredRun() with { Directory = folder.Path })
                .Succeeded(0, "Copied the repository and cut a branch.")
                .Succeeded(1, "Wrote a plan.")
                .Recording(1, "c1", null)
                .Succeeded(2, "Made the change.")
                .Recording(2, "c2", null);

            StoredRuns.AddWithMoves(store, run);

            var commits = new WordsCommits((commit, _) => commit switch
            {
                "c1" => "The plan's words.",
                "c2" => "The change's words.",
                _ => "",
            });

            using var coordinator = NewCoordinator(store, commits: commits);

            var words = await coordinator.WordsAsync(run.Id);

            Assert.NotNull(words);
            Assert.Equal(2, words.Count);

            // Position and name travel with the text, because the name alone identifies nothing.
            Assert.Equal((1, "Plan", "The plan's words."), (words[0].Position, words[0].Name, words[0].Words));
            Assert.Equal((2, "Edit", "The change's words."), (words[1].Position, words[1].Name, words[1].Words));

            // Each step's own commit was asked for its own file, and the steps with no commit —
            // the ones not reached yet — were never asked at all.
            Assert.Equal(
                [
                    ("c1", StepFiles.PathOf(run, 1, run.Steps[1])),
                    ("c2", StepFiles.PathOf(run, 2, run.Steps[2])),
                ],
                commits.Asked);
        });
    }

    /// <summary>
    /// A step whose file is not in its commit has no words — a run stored before files existed, or
    /// one whose file could not be written — and the page must show nothing rather than an empty
    /// step to explain.
    /// </summary>
    [Fact]
    public async Task WordsAsync_CommitWithoutFile_SkipsTheStep()
    {
        using var folder = new TempFolder();

        await WithFreshStore(async store =>
        {
            var run = (NewStoredRun() with { Directory = folder.Path })
                .Succeeded(0, "Copied the repository and cut a branch.")
                .Succeeded(1, "Wrote a plan.")
                .Recording(1, "c1", null);

            StoredRuns.AddWithMoves(store, run);

            var commits = new WordsCommits((_, _) => "");

            using var coordinator = NewCoordinator(store, commits: commits);

            var words = await coordinator.WordsAsync(run.Id);

            Assert.NotNull(words);
            Assert.Empty(words);

            // It was asked — the step has a commit — and answered with nothing.
            Assert.Single(commits.Asked);
        });
    }

    /// <summary>A run whose working copy never got made has no words, but is still a run to draw.</summary>
    [Fact]
    public async Task WordsAsync_RunWithoutWorkingCopy_ReturnsEmpty()
    {
        await WithFreshStore(async store =>
        {
            var run = NewStoredRun();
            store.Add(run);

            var commits = new WordsCommits((_, _) => "Words that must not be read.");

            using var coordinator = NewCoordinator(store, commits: commits);

            Assert.Empty(await coordinator.WordsAsync(run.Id) ?? []);
            Assert.Empty(commits.Asked);
        });
    }

    /// <summary>
    /// A run whose working copy is gone — deleted by hand, lost on a restart, or released by a
    /// Discard racing this read — has no words rather than a failure. Git cannot be asked anything
    /// in a folder that is not there, and a page watching a run being cleared away must not be
    /// shown a 500 instead.
    /// </summary>
    [NeedsGitFact]
    public async Task WordsAsync_WorkingCopyGone_ReturnsEmpty()
    {
        using var repository = await TempRepository.NewAsync();

        await WithFreshStore(async store =>
        {
            var run = (NewStoredRun() with { Directory = Path.Combine(repository.Path, "gone") })
                .Succeeded(0, "Copied the repository and cut a branch.")
                .Succeeded(1, "Wrote a plan.")
                .Recording(1, "c1", null);

            StoredRuns.AddWithMoves(store, run);

            using var coordinator = NewCoordinator(store, commits: repository.Commits);

            Assert.Empty(await coordinator.WordsAsync(run.Id) ?? []);
        });
    }

    /// <summary>
    /// A read that fails on its own costs only the steps it can no longer reach: one git that took
    /// too long loses its own step while the steps around it still read, and a working copy
    /// released partway through by a Discard empties the steps after it. Either way the page
    /// watching a run being cleared away must not be shown a 500.
    /// </summary>
    [Fact]
    public async Task WordsAsync_OneReadFails_LosesOnlyItsStep()
    {
        using var folder = new TempFolder();

        await WithFreshStore(async store =>
        {
            var run = (NewStoredRun() with { Directory = folder.Path })
                .Succeeded(0, "Copied the repository and cut a branch.")
                .Succeeded(1, "Wrote a plan.")
                .Recording(1, "c1", null)
                .Succeeded(2, "Made the change.")
                .Recording(2, "c2", null)
                .Succeeded(3, "Reviewed the change.")
                .Recording(3, "c3", null);

            StoredRuns.AddWithMoves(store, run);

            // The real FileAsync turns a git that cannot start — the copy gone, or a read that
            // timed out — into a GitCommandException, so that is what the middle read throws.
            var commits = new WordsCommits((commit, _) => commit switch
            {
                "c1" => "The plan's words.",
                "c3" => "The review's words.",
                _ => throw new GitCommandException("The working copy is gone.", GitFailure.CouldNotRunGit),
            });

            using var coordinator = NewCoordinator(store, commits: commits);

            var words = await coordinator.WordsAsync(run.Id);

            Assert.NotNull(words);
            Assert.Equal(2, words.Count);
            Assert.Equal((1, "Plan", "The plan's words."), (words[0].Position, words[0].Name, words[0].Words));
            Assert.Equal((3, "Review", "The review's words."), (words[1].Position, words[1].Name, words[1].Words));
        });
    }

    [Fact]
    public async Task WordsAsync_NoSuchRun_ReturnsNull()
    {
        await WithFreshStore(async store =>
        {
            using var coordinator = NewCoordinator(store);

            Assert.Null(await coordinator.WordsAsync("nope"));
        });
    }

    [Fact]
    public async Task StartAsync_EveryStepSucceeds_RecordsEveryMoveInOrder()
    {
        // Every state change is a recorded move, and every start after Prepare carries the commit
        // the working copy stood at that moment (STEP_MOVES_SPEC.md §3).
        await WithFreshStore(async store =>
        {
            var commits = new CountingCommits();
            var events = new PretendEventHub();

            using var coordinator = Coordinated(
                store, new PretendSteps(PretendSteps.Fine), new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), NoReviewList(), events: events, commits: commits);

            var started = await coordinator.StartAsync(Request());
            var finished = await WaitUntil(store, started.Id, run => events.Closed.Contains(run.Id));

            Assert.Equal(RunState.Finished, finished.State);

            var moves = store.Moves(started.Id);

            Assert.Equal(
            [
                (0, RunStepState.Waiting, StepEvent.Start, RunStepState.Running),
                (0, RunStepState.Running, StepEvent.Finish, RunStepState.Succeeded),
                (1, RunStepState.Waiting, StepEvent.Start, RunStepState.Running),
                (1, RunStepState.Running, StepEvent.Finish, RunStepState.Succeeded),
                (2, RunStepState.Waiting, StepEvent.Start, RunStepState.Running),
                (2, RunStepState.Running, StepEvent.Finish, RunStepState.Succeeded),
                (3, RunStepState.Waiting, StepEvent.Start, RunStepState.Running),
                (3, RunStepState.Running, StepEvent.Finish, RunStepState.Succeeded),
                (4, RunStepState.Waiting, StepEvent.Start, RunStepState.Running),
                (4, RunStepState.Running, StepEvent.Finish, RunStepState.Succeeded),
            ],
            Tuples(moves));

            Assert.Equal(Enumerable.Range(1, moves.Count), moves.Select(move => move.Number));

            // Prepare has no working copy to start from. Each later start reads the copy once, in
            // order, so the heads it was handed are the ones recorded.
            var starts = moves.Where(move => move.Event == StepEvent.Start).ToList();

            Assert.Null(starts[0].BranchCommit);
            Assert.Equal(["head-1", "head-2", "head-3", "head-4"], starts.Skip(1).Select(move => move.BranchCommit));
            Assert.Equal(
                ["head-1", "head-2", "head-3", "head-4"],
                finished.Steps.Skip(1).Select(step => step.StartCommit));

            // A step's ending carries the commit it ended on; Land's is read after it published.
            Assert.Equal("abcdef1234567890", moves[3].BranchCommit);
            Assert.Equal("head-5", moves[^1].BranchCommit);

            await coordinator.DiscardAsync(started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_StepReportsFailure_RecordsStartThenFail()
    {
        // A1–A4, B3 and B7 all reach the coordinator as a step that did not succeed, with the
        // sentence the step runner wrote.
        await WithFreshStore(async store =>
        {
            var steps = new PretendSteps(step => step == "Edit"
                ? new AgentStepResult { Succeeded = false, Detail = "The edit step failed: the agent finished but changed no files." }
                : PretendSteps.Fine(step));

            var run = await RunAndKeep(store, steps, NoReviewList());

            Assert.Equal(
                [(2, RunStepState.Waiting, StepEvent.Start, RunStepState.Running), (2, RunStepState.Running, StepEvent.Fail, RunStepState.Failed)],
                Tuples(store.Moves(run.Id)).Where(move => move.Position == 2));

            Assert.Equal("The edit step failed: the agent finished but changed no files.", Step(run, "Edit").Detail);
            Assert.Equal(RunStepState.Succeeded, State(run, "Plan"));
            Assert.Equal(RunState.Failed, run.State);

            // The steps after it stay waiting, and nothing moved them; the page draws a waiting step
            // of an ended run as skipped, so a run that failed at step three does not leave two steps
            // looking like they are coming.
            Assert.All(run.Steps.Skip(3), step => Assert.Equal(RunStepState.Waiting, step.State));
            Assert.DoesNotContain(store.Moves(run.Id), move => move.Position > 2);

            // Check never ran, rather than running and being ignored.
            Assert.DoesNotContain("Check", steps.Ran);
        });
    }

    [Fact]
    public async Task StartAsync_StepThrows_RecordsStartThenFail()
    {
        // B6: anything the tool did not expect while running the step.
        await WithFreshStore(async store =>
        {
            var steps = new PretendSteps(step => step == "Plan"
                ? throw new InvalidOperationException("Something nobody expected.")
                : PretendSteps.Fine(step));

            var run = await RunAndKeep(store, steps, NoReviewList());

            Assert.Equal(
                [(1, RunStepState.Waiting, StepEvent.Start, RunStepState.Running), (1, RunStepState.Running, StepEvent.Fail, RunStepState.Failed)],
                Tuples(store.Moves(run.Id)).Where(move => move.Position == 1));

            Assert.Equal("The plan step could not be run: Something nobody expected.", Step(run, "Plan").Detail);
            Assert.DoesNotContain(store.Moves(run.Id), move => move.Position > 1);
        });
    }

    [Fact]
    public async Task StartAsync_StepOfAKindItCannotRun_RecordsStartThenFail()
    {
        // B4: a list with a kind the tool cannot run in the middle of it.
        await WithFreshStore(async store =>
        {
            var run = await RunAndKeep(
                store,
                new PretendSteps(PretendSteps.Fine),
                new ListSource(AgentStepRunnerTests.Kinds(
                    RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Prepare, RunStepKind.Land)));

            Assert.Equal(
                [(2, RunStepState.Waiting, StepEvent.Start, RunStepState.Running), (2, RunStepState.Running, StepEvent.Fail, RunStepState.Failed)],
                Tuples(store.Moves(run.Id)).Where(move => move.Position == 2));

            Assert.Equal("This tool cannot run a step of kind Prepare yet.", run.Steps[2].Detail);
            Assert.DoesNotContain(store.Moves(run.Id), move => move.Position > 2);
        });
    }

    [Fact]
    public async Task StartAsync_LandingRefuses_RecordsStartThenFail()
    {
        // A5: publishing was refused.
        await WithFreshStore(async store =>
        {
            var landing = new PretendLanding(new LandingResult
            {
                Succeeded = false,
                Detail = "The branch could not be pushed to GitHub, so nothing was published.",
            });

            var run = await RunAndKeep(store, new PretendSteps(PretendSteps.Fine), NoReviewList(), landing);

            Assert.Equal(
                [(4, RunStepState.Waiting, StepEvent.Start, RunStepState.Running), (4, RunStepState.Running, StepEvent.Fail, RunStepState.Failed)],
                Tuples(store.Moves(run.Id)).Where(move => move.Position == 4));

            Assert.Equal("The branch could not be pushed to GitHub, so nothing was published.", Step(run, "Land").Detail);
        });
    }

    [Fact]
    public async Task StartAsync_LandingThrows_RecordsStartThenFail()
    {
        // A5: publishing went wrong.
        await WithFreshStore(async store =>
        {
            var run = await RunAndKeep(
                store, new PretendSteps(PretendSteps.Fine), NoReviewList(), new ThrowingLanding("GitHub is down."));

            Assert.Equal(
                [(4, RunStepState.Waiting, StepEvent.Start, RunStepState.Running), (4, RunStepState.Running, StepEvent.Fail, RunStepState.Failed)],
                Tuples(store.Moves(run.Id)).Where(move => move.Position == 4));

            Assert.Equal("The work could not be published: GitHub is down.", Step(run, "Land").Detail);
        });
    }

    [Fact]
    public async Task StartAsync_PrepareFails_RecordsFailOnTheRunningPrepare()
    {
        // B1: Prepare is already running when the run is created, so its failure is one move.
        await WithFreshStore(async store =>
        {
            var run = await RunAndKeep(
                store,
                new PretendSteps(PretendSteps.Fine),
                NoReviewList(),
                workspaces: new RefusingWorkspaces("The repository name is not owner/name."));

            Assert.Equal(
            [
                (0, RunStepState.Waiting, StepEvent.Start, RunStepState.Running),
                (0, RunStepState.Running, StepEvent.Fail, RunStepState.Failed),
            ],
            Tuples(store.Moves(run.Id)));

            Assert.Equal("The repository name is not owner/name.", Step(run, "Prepare").Detail);
        });
    }

    [Fact]
    public async Task StartAsync_BriefThrowsWhileTheToolRuns_RecordsFailFromWaiting()
    {
        // B2: charged to the step the run was about to take, which never started.
        await WithFreshStore(async store =>
        {
            var run = await RunAndKeep(
                store,
                new PretendSteps(PretendSteps.Fine),
                NoReviewList(),
                briefs: new ThrowingBriefs(() => throw new InvalidOperationException("The brief went wrong.")));

            Assert.Equal(
                [(1, RunStepState.Waiting, StepEvent.Fail, RunStepState.Failed)],
                Tuples(store.Moves(run.Id)).Where(move => move.Position == 1));

            Assert.Equal("The card could not be read: The brief went wrong.", Step(run, "Plan").Detail);
            Assert.DoesNotContain(store.Moves(run.Id), move => move.Position > 1);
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
                Tuples(store.Moves(started.Id)).Where(move => move.Position == 3));
            Assert.DoesNotContain(store.Moves(started.Id), move => move.Position > 3);
        });
    }

    [Fact]
    public async Task StartAsync_CheckFailsWithRoundsLeft_RecordsRequestFix()
    {
        // E1: not an ending. The Check asked for a fix, and a Fix and a new Check follow it.
        await WithFreshStore(async store =>
        {
            var events = new PretendEventHub();

            using var coordinator = Coordinated(
                store, Checking(CheckVerdict.Fail, CheckVerdict.Pass), new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), NoReviewList(), events: events);

            var started = await coordinator.StartAsync(Request());
            var finished = await WaitUntil(store, started.Id, run => events.Closed.Contains(run.Id));

            Assert.Equal(RunState.Finished, finished.State);
            Assert.Equal(RunStepState.FixRequested, finished.Steps[3].State);
            Assert.Contains(
                (3, RunStepState.Running, StepEvent.RequestFix, RunStepState.FixRequested),
                Tuples(store.Moves(started.Id)));

            await coordinator.DiscardAsync(started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_StartRefusedOnALiveRun_LogsAnErrorAndClosesTheTranscript()
    {
        // No row of the table leads here: a refusal on a run that has not ended is a bug. The run is
        // left as it stands, and a tab watching it is told nothing more is coming.
        await WithFreshStore(async store =>
        {
            var events = new PretendEventHub();
            var logger = new RecordingLogger<RunCoordinator>();

            using var coordinator = Coordinated(
                new RefusingStore(store, position: 2, StepEvent.Start), new PretendSteps(PretendSteps.Fine),
                new PretendPersonSteps(), new PretendLanding(), new PretendWorkspaces(), NoReviewList(),
                events: events, logger: logger);

            var started = await coordinator.StartAsync(Request());
            var stuck = await WaitUntil(store, started.Id, run => events.Closed.Contains(run.Id));

            Assert.Equal(RunStepState.Waiting, State(stuck, "Edit"));
            Assert.DoesNotContain(store.Moves(started.Id), move => move.Position >= 2);
            Assert.Contains(logger.Entries, entry => entry.Level == LogLevel.Error && entry.Message.Contains("could not move step 2"));

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_CheckFailsWithNoRoundsLeft_RecordsRequestFixAndWaitsAtADecide()
    {
        // E3: the last round's Check moves past with a RequestFix rather than a Fail, and a Decide
        // follows it; every Check before it asked for a fix too.
        await WithFreshStore(async store =>
        {
            using var coordinator = Coordinated(
                store, Checking(CheckVerdict.Fail), new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), NoReviewList());

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide"));

            var last = waiting.Steps.Count - 3;
            var moves = store.Moves(started.Id);

            Assert.Equal(RunStepKind.Check, waiting.Steps[last].Kind);
            Assert.Equal(RunStepState.FixRequested, waiting.Steps[last].State);
            Assert.Equal(
                [
                    (last, RunStepState.Waiting, StepEvent.Start, RunStepState.Running),
                    (last, RunStepState.Running, StepEvent.RequestFix, RunStepState.FixRequested),
                ],
                Tuples(moves).Where(move => move.Position == last));

            var earlierChecks = Enumerable.Range(0, last).Where(position => waiting.Steps[position].Kind == RunStepKind.Check).ToList();

            Assert.Equal(3, earlierChecks.Count);
            Assert.All(earlierChecks, position => Assert.Contains(
                (position, RunStepState.Running, StepEvent.RequestFix, RunStepState.FixRequested), Tuples(moves)));

            Assert.DoesNotContain(moves, move => move.Event == StepEvent.Fail);
            Assert.Equal(RunState.Idle, waiting.State);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_ReviewAsksForFixes_RecordsFinish()
    {
        // E2: not an ending. The Review did its job, and a Fix and a new Review follow it.
        await WithFreshStore(async store =>
        {
            var events = new PretendEventHub();

            using var coordinator = Coordinated(
                store, Reviewing(ReviewVerdict.Revise, ReviewVerdict.Pass), new PretendPersonSteps(),
                new PretendLanding(), new PretendWorkspaces(), new DefaultWorkflowSource(), events: events);

            var started = await coordinator.StartAsync(Request());
            var finished = await WaitUntil(store, started.Id, run => events.Closed.Contains(run.Id));

            Assert.Equal(RunState.Finished, finished.State);
            Assert.Equal(RunStepKind.Review, finished.Steps[3].Kind);
            Assert.Equal(RunStepState.Succeeded, finished.Steps[3].State);
            Assert.Equal(
                [(3, RunStepState.Waiting, StepEvent.Start, RunStepState.Running), (3, RunStepState.Running, StepEvent.Finish, RunStepState.Succeeded)],
                Tuples(store.Moves(started.Id)).Where(move => move.Position == 3));

            // What it asked for came next: a Fix, then a new Review.
            Assert.Equal(["Fix", "Review"], finished.Steps.Skip(4).Take(2).Select(step => step.Name));

            await coordinator.DiscardAsync(started.Id);
        });
    }

    [Fact]
    public async Task Dispose_WhilePrepareCopies_RecordsInterruptOnThePrepareStep()
    {
        // C1 on Prepare: already running when the run is created, so its interrupt is its one move.
        await WithFreshStore(async store =>
        {
            var reporter = new PretendReporter();
            var events = new PretendEventHub();

            RunCoordinator? coordinator = null;

            coordinator = Coordinated(
                store, new PretendSteps(PretendSteps.Fine), new PretendPersonSteps(), new PretendLanding(),
                new StoppingWorkspaces(() => coordinator!.Dispose()), NoReviewList(), reporter, events);

            var started = await coordinator.StartAsync(Request());
            var stopped = await WaitUntil(store, started.Id, run => events.Closed.Contains(run.Id));

            Assert.Equal(RunState.Interrupted, stopped.State);
            Assert.Equal("The application stopped before the copy finished.", stopped.Steps[0].Detail);
            Assert.Equal(
                [
                    (0, RunStepState.Waiting, StepEvent.Start, RunStepState.Running),
                    (0, RunStepState.Running, StepEvent.Interrupt, RunStepState.Interrupted),
                ],
                Tuples(store.Moves(started.Id)));

            Assert.DoesNotContain(RunMoment.Failed, reporter.Told);
        });
    }

    [Fact]
    public async Task Dispose_WhileTheBriefIsBuiltBeforeAnAgentsStep_InterruptsItBeforeItBegan()
    {
        // C3: the tool stopping while the brief is built is an interrupt, not an unreadable card.
        await WithFreshStore(async store =>
        {
            var reporter = new PretendReporter();
            var events = new PretendEventHub();

            RunCoordinator? coordinator = null;

            coordinator = Coordinated(
                store, new PretendSteps(PretendSteps.Fine), new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), NoReviewList(), reporter, events,
                briefs: new ThrowingBriefs(() =>
                {
                    coordinator!.Dispose();

                    throw new OperationCanceledException();
                }));

            var started = await coordinator.StartAsync(Request());
            var stopped = await WaitUntil(store, started.Id, run => events.Closed.Contains(run.Id));

            Assert.Equal(RunState.Interrupted, stopped.State);
            Assert.Equal(RunStepState.Interrupted, State(stopped, "Plan"));
            Assert.Equal("The tool stopped before this step began.", Step(stopped, "Plan").Detail);
            Assert.Equal(
                [(1, RunStepState.Waiting, StepEvent.Interrupt, RunStepState.Interrupted)],
                Tuples(store.Moves(started.Id)).Where(move => move.Position == 1));
            Assert.DoesNotContain(store.Moves(started.Id), move => move.Position > 1);

            Assert.DoesNotContain(RunMoment.Failed, reporter.Told);
        });
    }

    [Theory]
    [InlineData(2, "Edit")]
    [InlineData(4, "Land")]
    public async Task Dispose_WhileTheStartingPointIsRead_InterruptsTheStepBeforeItBegan(int position, string name)
    {
        // C3 again: the stopping cut the read short, so the step never starts, rather than
        // starting with no starting point and nothing to retry it from.
        await WithFreshStore(async store =>
        {
            var reporter = new PretendReporter();
            var events = new PretendEventHub();

            RunCoordinator? coordinator = null;

            // Prepare reads no starting point, so the read before the step at a position is the
            // position-th one.
            coordinator = Coordinated(
                store, new PretendSteps(PretendSteps.Fine), new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), NoReviewList(), reporter, events,
                commits: new HeadsThatStop(position, () => coordinator!.Dispose()));

            var started = await coordinator.StartAsync(Request());
            var stopped = await WaitUntil(store, started.Id, run => events.Closed.Contains(run.Id));

            Assert.Equal(RunState.Interrupted, stopped.State);
            Assert.Equal(RunStepState.Interrupted, State(stopped, name));
            Assert.Equal("The tool stopped before this step began.", Step(stopped, name).Detail);
            Assert.Null(Step(stopped, name).StartedAt);
            Assert.Equal(
                [(position, RunStepState.Waiting, StepEvent.Interrupt, RunStepState.Interrupted)],
                Tuples(store.Moves(started.Id)).Where(move => move.Position == position));

            Assert.DoesNotContain(RunMoment.Failed, reporter.Told);
        });
    }

    [Fact]
    public async Task Dispose_JustAfterLanding_RecordsTheLandingAndItsPullRequest()
    {
        // The work is already public, so the tool stopping as landing returns must not lose it:
        // Land ends as it did, with its pull request and the commit it landed at.
        await WithFreshStore(async store =>
        {
            var events = new PretendEventHub();

            RunCoordinator? coordinator = null;

            // Prepare reads no starting point, so after the four at Plan, Edit, Check and Land, the
            // fifth read is the one after landing.
            coordinator = Coordinated(
                store, new PretendSteps(PretendSteps.Fine), new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), NoReviewList(), new PretendReporter(), events,
                commits: new HeadsThatStop(5, () => coordinator!.Dispose()));

            var started = await coordinator.StartAsync(Request());
            var landed = await WaitUntil(store, started.Id, run => events.Closed.Contains(run.Id));

            Assert.Equal(RunState.Finished, landed.State);
            Assert.Equal(50, landed.PullRequestNumber);
            Assert.Equal(PretendCommits.Head, Step(landed, "Land").Commit);

            var moves = store.Moves(started.Id);

            Assert.Equal((4, RunStepState.Running, StepEvent.Finish, RunStepState.Succeeded), Tuples(moves)[^1]);
            Assert.Equal(PretendCommits.Head, moves[^1].BranchCommit);
        });
    }

    [Fact]
    public async Task StartAsync_LandedCommitCannotBeRead_RecordsTheLandingWithoutIt()
    {
        await WithFreshStore(async store =>
        {
            var events = new PretendEventHub();
            var logger = new RecordingLogger<RunCoordinator>();

            using var coordinator = Coordinated(
                store, new PretendSteps(PretendSteps.Fine), new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), NoReviewList(), new PretendReporter(), events, logger: logger,
                commits: new HeadsThatStop(5, () => throw new InvalidOperationException("git could not be run.")));

            var started = await coordinator.StartAsync(Request());
            var landed = await WaitUntil(store, started.Id, run => events.Closed.Contains(run.Id));

            Assert.Equal(RunState.Finished, landed.State);
            Assert.Equal(50, landed.PullRequestNumber);
            Assert.Null(Step(landed, "Land").Commit);
            Assert.Equal(
                (4, RunStepState.Running, StepEvent.Finish, RunStepState.Succeeded), Tuples(store.Moves(started.Id))[^1]);
            Assert.Contains(logger.Entries, entry => entry.Message.Contains("could not read the commit it landed at"));
        });
    }

    [Fact]
    public async Task Dispose_WhileTheBriefIsBuiltBeforeAPersonsStep_MarksItReachedAndAnswerable()
    {
        // C3 at a gate: nothing was lost, so the gate is marked reached, exactly as walking to it
        // would have, and answered after the restart.
        await WithFreshStore(async store =>
        {
            RunCoordinator? coordinator = null;
            var built = 0;

            coordinator = Coordinated(
                store, new PretendSteps(PretendSteps.Fine), new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(),
                new ListSource(AgentStepRunnerTests.Kinds(
                    RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Approve, RunStepKind.Approve,
                    RunStepKind.Edit, RunStepKind.Land)),
                briefs: new ThrowingBriefs(() =>
                {
                    if (Interlocked.Increment(ref built) == 1)
                    {
                        return;
                    }

                    coordinator!.Dispose();

                    throw new OperationCanceledException();
                }));

            var started = await coordinator.StartAsync(Request());
            await WaitUntil(store, started.Id, run => run.Steps[2].StartedAt is not null);

            Assert.True((await coordinator.AnswerAsync(started.Id, "Go ahead."))!.Succeeded);

            var reached = await WaitUntil(store, started.Id, run => run.Steps[3].StartedAt is not null);

            Assert.Equal(RunStepState.Waiting, reached.Steps[3].State);
            Assert.Equal(RunState.Idle, reached.State);
            Assert.DoesNotContain(store.Moves(started.Id), move => move.Position == 3);

            // A second coordinator on the same store is the tool after its restart.
            using var after = NewCoordinator(store);

            var answer = await after.AnswerAsync(started.Id, "Carry on.");

            Assert.NotNull(answer);
            Assert.True(answer.Succeeded);
            Assert.Contains(
                (3, RunStepState.Waiting, StepEvent.Answer, RunStepState.Succeeded),
                Tuples(store.Moves(started.Id)));

            await WaitUntil(store, started.Id, run => run.State is RunState.Finished);
            await after.DiscardAsync(started.Id);
        });
    }

    [Fact]
    public async Task EndInterruptedRunsAsync_PersonsStepReached_LeavesItWaitingWithNoMove()
    {
        // The tool stopping never moves a person's step: nothing was lost.
        await WithFreshStore(async store =>
        {
            using var coordinator = NewCoordinator(store, workflows: ApproveList());

            var run = NewStoredRun() with
            {
                Steps = Workflow.NewSteps(AgentStepRunnerTests.Kinds(
                    RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Approve, RunStepKind.Edit, RunStepKind.Land)),
            };

            var stored = StoredRuns.AddWithMoves(
                store, run.Succeeded(0, "Copied.").Succeeded(1, "Wrote a plan.").Waiting(2));

            var before = store.Moves(stored.Id).Count;

            await coordinator.EndInterruptedRunsAsync();

            var after = store.Find(stored.Id)!;

            Assert.Equal(RunStepState.Waiting, after.Steps[2].State);
            Assert.NotNull(after.Steps[2].StartedAt);
            Assert.Equal(RunState.Idle, after.State);
            Assert.Equal(before, store.Moves(stored.Id).Count);
        });
    }

    [Fact]
    public async Task EndInterruptedRunsAsync_StoppedBetweenTwoSteps_LeavesTheRunAsItWas()
    {
        // C4: no running step and an unreached current step. Ending it here is not safe yet, so it
        // stays as it was (STEP_MOVES_SPEC.md §4).
        await WithFreshStore(async store =>
        {
            using var coordinator = NewCoordinator(store);

            var stored = StoredRuns.AddWithMoves(
                store, NewStoredRun().Succeeded(0, "Copied.").Succeeded(1, "Wrote a plan."));

            var moves = store.Moves(stored.Id).Count;

            await coordinator.EndInterruptedRunsAsync();

            var after = store.Find(stored.Id)!;

            Assert.Equal(stored.Steps, after.Steps);
            Assert.Equal(RunState.Idle, after.State);
            Assert.Null(after.Steps[2].StartedAt);
            Assert.Equal(moves, store.Moves(stored.Id).Count);
        });
    }

    [Fact]
    public async Task EndInterruptedRunsAsync_PausedRun_LeavesItPausedAndStartsNothing()
    {
        // A paused run rests on purpose, so a restart must not read it as cut off or start anything
        // from it.
        await WithFreshStore(async store =>
        {
            string id;

            using (var before = Coordinated(
                store, FlaggingOnce(), new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), new DefaultWorkflowSource()))
            {
                id = (await PausedAtADecide(before, store)).Id;

                await WaitUntilNoneWorking(before);
            }

            var movesBefore = store.Moves(id).Count;

            // A second coordinator on the same store is what the tool looks like after a restart.
            var reporter = new PretendReporter();
            var steps = new PretendSteps(PretendSteps.Fine);

            using var after = Coordinated(
                store, steps, new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), new DefaultWorkflowSource(), reporter);

            await after.EndInterruptedRunsAsync();

            var kept = store.Find(id)!;

            Assert.Equal(RunState.Paused, kept.State);
            Assert.Equal(RunStepState.Paused, kept.Steps.Single(step => step.State == RunStepState.Paused).State);
            Assert.DoesNotContain(store.Moves(id), move => move.Event == StepEvent.Interrupt);
            Assert.Equal(movesBefore, store.Moves(id).Count);
            Assert.Empty(steps.Ran);
            Assert.Empty(reporter.Told);
            Assert.Equal(0, after.Queue().Working);

            await Cleared(after, id);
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
            await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide"));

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
    public async Task CancelAsync_BetweenTwoSteps_RecordsCancelFromWaiting()
    {
        // D2: charged to the step the run was about to take.
        await WithFreshStore(async store =>
        {
            var steps = new FinishingSteps("Edit");

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), new PretendLanding(), new PretendWorkspaces(), NoReviewList());

            var started = await coordinator.StartAsync(Request());

            await steps.AgentFinished.WaitAsync(TimeSpan.FromSeconds(10));

            var result = await coordinator.CancelAsync(started.Id);
            var run = store.Find(started.Id)!;

            Assert.True(result!.Succeeded);
            Assert.Equal(RunEdits.CancelledBeforeItStarted, Step(run, "Check").Detail);
            Assert.Equal(
                (3, RunStepState.Waiting, StepEvent.Cancel, RunStepState.Cancelled),
                Tuples(store.Moves(run.Id))[^1]);

            await coordinator.DiscardAsync(run.Id);
        });
    }

    [Fact]
    public async Task CancelAsync_WaitingAtAnApprove_RecordsCancelFromWaiting()
    {
        // D3: reaching the gate recorded a time, so the sentence says it had begun.
        await WithFreshStore(async store =>
        {
            using var coordinator = Coordinated(
                store, new PretendSteps(PretendSteps.Fine), new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), ApproveList());

            var started = await coordinator.StartAsync(Request());
            await WaitUntil(store, started.Id, run => Step(run, "Approve").StartedAt is not null);

            var result = await coordinator.CancelAsync(started.Id);
            var run = store.Find(started.Id)!;

            Assert.True(result!.Succeeded);
            Assert.StartsWith(RunEdits.CancelledByAPerson, Step(run, "Approve").Detail);
            Assert.Equal(
                (2, RunStepState.Waiting, StepEvent.Cancel, RunStepState.Cancelled),
                Tuples(store.Moves(run.Id))[^1]);

            await coordinator.DiscardAsync(run.Id);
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

            var move = store.Moves(started.Id).Single(move => move.Position == 2);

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
            var waiting = await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide"));
            var decideAt = waiting.Steps.ToList().FindIndex(step => step.Name == "Decide");

            Assert.True((await coordinator.AnswerAsync(started.Id, "Words.", answer))!.Succeeded);

            await WaitUntil(store, started.Id, run => run.State is RunState.Finished or RunState.Cancelled or RunState.Paused);

            Assert.Equal(
                [(decideAt, RunStepState.Waiting, recorded, to)],
                Tuples(store.Moves(started.Id)).Where(move => move.Position == decideAt));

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
            var waiting = await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide"));
            var decideAt = waiting.Steps.ToList().FindIndex(step => step.Name == "Decide");

            var answer = await coordinator.AnswerAsync(started.Id, "Words.");

            Assert.NotNull(answer);
            Assert.False(answer.Succeeded);
            Assert.Contains("This run is at a decision: choose continue with feedback, continue without resolution or pause.", answer.Detail);

            Assert.Empty(person.Answered);
            Assert.Equal(RunStepState.Waiting, store.Find(started.Id)!.Steps[decideAt].State);
            Assert.DoesNotContain(store.Moves(started.Id), move => move.Position == decideAt);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task Dispose_WhileADecisionIsAnswered_AppliesTheChoiceAndInterruptsTheNextStep()
    {
        // The tool stopping as the answer is sealed still lets the work after it begin: the choice
        // is applied, so the Fix it asked for is there, and that Fix is interrupted before it began.
        await WithFreshStore(async store =>
        {
            var events = new PretendEventHub();

            RunCoordinator? coordinator = null;

            coordinator = Coordinated(
                store, FlaggingOnce(), new StoppingPersonSteps(() => coordinator!.Dispose()), new PretendLanding(),
                new PretendWorkspaces(), new DefaultWorkflowSource(), events: events);

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide"));
            var decideAt = waiting.Steps.ToList().FindIndex(step => step.Name == "Decide");

            Assert.True((await coordinator.AnswerAsync(started.Id, "Go again.", DecideAnswer.ContinueWithFeedback))!.Succeeded);

            var stopped = await WaitUntil(store, started.Id, run => events.Closed.Contains(run.Id));

            Assert.Equal(RunState.Interrupted, stopped.State);
            Assert.Equal(RunStepState.Succeeded, stopped.Steps[decideAt].State);
            Assert.Equal(("Fix", RunStepState.Interrupted), (stopped.Steps[decideAt + 1].Name, stopped.Steps[decideAt + 1].State));
            Assert.Equal(
                "The tool stopped before this step began. Its draft pull request was left open.",
                stopped.Steps[decideAt + 1].Detail);
            Assert.Equal(
                (decideAt + 1, RunStepState.Waiting, StepEvent.Interrupt, RunStepState.Interrupted),
                Tuples(store.Moves(started.Id))[^1]);
        });
    }

    [NeedsGitFact]
    public async Task RetryAsync_FailedEdit_GoesBackToItsStartingPointAsAttemptTwo()
    {
        // The branch reads starting point → failed commit → Retry commit, with nothing reset.
        using var repository = await TempRepository.NewAsync();

        var start = await RevAsync(repository, "HEAD");

        await repository.WriteAsync("src/Reader.cs", "half written\n");

        var failed = await repository.Commits.WriteAsync(new StepCommitRequest
        {
            Directory = repository.Path,
            Subject = "Failed to change #31 — The agent steps",
            StageEverything = true,
        });

        var run = FailedEdit(repository, start, failed);

        await WithFreshStore(async store =>
        {
            StoredRuns.AddWithMoves(store, run);

            var steps = new PretendSteps(PretendSteps.Fine);

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), new DefaultWorkflowSource(), commits: repository.Commits);

            var result = await coordinator.RetryAsync(run.Id);

            Assert.NotNull(result);
            Assert.True(result.Succeeded);

            var ended = await WaitUntil(store, run.Id, current => current.State is RunState.Finished or RunState.Failed);

            Assert.Equal(RunState.Finished, ended.State);

            // Edit ran again, as its second attempt.
            Assert.Equal(2, Step(store.Find(run.Id)!, "Edit").Attempt);
            Assert.Contains(2, steps.RanAt);

            // The branch reads starting point → failed commit → Retry commit, whose tree equals the
            // starting point's, and the old tip is an ancestor of the new one.
            var retry = await RevAsync(repository, "HEAD");

            Assert.Equal(failed, await RevAsync(repository, $"{retry}^"));
            Assert.Equal(
                await RevAsync(repository, $"{start}^{{tree}}"),
                await RevAsync(repository, $"{retry}^{{tree}}"));
            Assert.True((await repository.Git.TryRunAsync(
                repository.Path, ["merge-base", "--is-ancestor", failed, "HEAD"])).Succeeded);

            // The files on disk match the starting point.
            Assert.False(File.Exists(Path.Combine(repository.Path, "src", "Reader.cs")));
            Assert.Equal("start\n", await File.ReadAllTextAsync(Path.Combine(repository.Path, "README.md")));

            // The move is Failed → Running and records the Retry commit.
            var move = store.Moves(run.Id).Single(one => one.Event == StepEvent.Retry);

            Assert.Equal(
                (2, RunStepState.Failed, StepEvent.Retry, RunStepState.Running),
                (move.Position, move.FromState, move.Event, move.ToState));
            Assert.Equal(retry, move.BranchCommit);

            await coordinator.DiscardAsync(run.Id);
        });
    }

    [NeedsGitFact]
    public async Task RetryAsync_InterruptedEditWithAnUncommittedFile_CommitsItBeforeGoingBack()
    {
        // What an interrupted attempt left is committed under its own outcome and attempt, never thrown away.
        using var repository = await TempRepository.NewAsync();

        var start = await RevAsync(repository, "HEAD");

        var run = TempRun(repository) with { BaseCommit = start };

        run = run
            .Succeeded(0, "Copied the repository and cut a branch.")
            .Succeeded(1, "Wrote a plan.")
            .Interrupted(2, "The tool was stopped before this step finished.")
            .WithStep(2, step => step with { StartedAt = DateTimeOffset.UtcNow, StartCommit = start });

        await WithFreshStore(async store =>
        {
            StoredRuns.AddWithMoves(store, run);

            // What the interrupted attempt left in the working copy.
            await repository.WriteAsync("src/Left.cs", "unfinished\n");

            var steps = new PretendSteps(PretendSteps.Fine);

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), new DefaultWorkflowSource(), commits: repository.Commits);

            Assert.True((await coordinator.RetryAsync(run.Id))!.Succeeded);

            var ended = await WaitUntil(store, run.Id, current => current.State is RunState.Finished or RunState.Failed);

            Assert.Equal(RunState.Finished, ended.State);

            Assert.Equal("Retry edit #31 — The agent steps — attempt 2", await SubjectOfAsync(repository, "HEAD"));

            var leftTrailers = await TrailersOfAsync(repository, "HEAD^");

            Assert.Equal("edit", leftTrailers["Step"]);
            Assert.Equal("interrupted", leftTrailers["Outcome"]);
            Assert.Equal("1", leftTrailers["Attempt"]);
            Assert.Equal("card", leftTrailers["Cause"]);

            var retryTrailers = await TrailersOfAsync(repository, "HEAD");

            Assert.Equal("2", retryTrailers["Attempt"]);
            Assert.Equal("person", retryTrailers["Cause"]);
            Assert.Equal(start, retryTrailers["Step-Base"]);

            Assert.Equal(
                "Left behind by edit #31 — The agent steps — attempt 1",
                await SubjectOfAsync(repository, "HEAD^"));

            await coordinator.DiscardAsync(run.Id);
        });
    }

    [NeedsGitFact]
    public async Task RetryAsync_FailedCheck_RetriesAtTheCheckAndLeavesTheEditAlone()
    {
        // A retry goes back only to the ended step's own starting point.
        using var repository = await TempRepository.NewAsync();

        var start = await RevAsync(repository, "HEAD");
        var run = TempRun(repository) with { BaseCommit = start };

        run = run
            .Succeeded(0, "Copied the repository and cut a branch.")
            .Succeeded(1, "Wrote a plan.")
            .Succeeded(2, "Made the change.")
            .Succeeded(3, "Reviewed the change: PASS.")
            .Failed(4, "The check step failed: check 1 fails.")
            .WithStep(4, step => step with { StartedAt = DateTimeOffset.UtcNow, StartCommit = start });

        await WithFreshStore(async store =>
        {
            StoredRuns.AddWithMoves(store, run);

            var steps = new PretendSteps(PretendSteps.Fine);

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), new DefaultWorkflowSource(), commits: repository.Commits);

            Assert.True((await coordinator.RetryAsync(run.Id))!.Succeeded);

            var ended = await WaitUntil(store, run.Id, current => current.State is RunState.Finished or RunState.Failed);

            Assert.Equal(RunState.Finished, ended.State);

            Assert.Contains(4, steps.RanAt);
            Assert.DoesNotContain(2, steps.RanAt);
            Assert.Equal(2, Step(store.Find(run.Id)!, "Check").Attempt);

            await coordinator.DiscardAsync(run.Id);
        });
    }

    [NeedsGitFact]
    public async Task RetryAsync_FailedFixTheReviewLoopAdded_KeepsItsOriginAndRound()
    {
        // A retried run counts its loop exactly as one that never stopped.
        using var repository = await TempRepository.NewAsync();

        var start = await RevAsync(repository, "HEAD");
        var baseSteps = Workflow.Default.NewSteps();

        RunStep fix = new()
        {
            Name = "Fix",
            Kind = RunStepKind.Edit,
            Performer = RunPerformer.Agent,
            Stage = RunStage.Review,
            Origin = RunStepOrigin.ReviewLoop,
            Round = 1,
        };

        RunStep review = new()
        {
            Name = "Review",
            Kind = RunStepKind.Review,
            Performer = RunPerformer.Agent,
            Stage = RunStage.Review,
            Origin = RunStepOrigin.ReviewLoop,
            Round = 1,
            MaxFixes = 2,
        };

        var run = TempRun(repository) with
        {
            BaseCommit = start,
            Steps = [baseSteps[0], baseSteps[1], baseSteps[2], baseSteps[3], fix, review, baseSteps[4], baseSteps[5]],
        };

        run = run
            .Succeeded(0, "Copied the repository and cut a branch.")
            .Succeeded(1, "Wrote a plan.")
            .Succeeded(2, "Made the change.")
            .Succeeded(3, "Reviewed the change: REVISE.")
            .Failed(4, "The fix step failed: the agent said nothing.")
            .WithStep(4, step => step with { StartedAt = DateTimeOffset.UtcNow, StartCommit = start });

        await WithFreshStore(async store =>
        {
            StoredRuns.AddWithMoves(store, run);

            var steps = new PretendSteps(PretendSteps.Fine);

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), new DefaultWorkflowSource(), commits: repository.Commits);

            Assert.True((await coordinator.RetryAsync(run.Id))!.Succeeded);

            var ended = await WaitUntil(store, run.Id, current => current.State is RunState.Finished or RunState.Failed);

            Assert.Equal(RunState.Finished, ended.State);

            var retried = store.Find(run.Id)!;

            Assert.Equal(8, retried.Steps.Count);

            var retriedFix = retried.Steps[4];

            Assert.Equal(("Fix", RunStepOrigin.ReviewLoop, (int?)1, 2),
                (retriedFix.Name, retriedFix.Origin, retriedFix.Round, retriedFix.Attempt));

            await coordinator.DiscardAsync(run.Id);
        });
    }

    [NeedsGitFact]
    public async Task RetryAsync_RetriedReviewAtTheBound_AddsTheDecisionAsIfItNeverStopped()
    {
        // The loop counts from the marks, so a review retried at its last round asks the person
        // rather than adding one.
        using var repository = await TempRepository.NewAsync();

        var start = await RevAsync(repository, "HEAD");
        var baseSteps = Workflow.Default.NewSteps();

        RunStep workflowReview = baseSteps[3] with { MaxFixes = 2 };

        RunStep Loop(string name, RunStepKind kind, int round) => new()
        {
            Name = name,
            Kind = kind,
            Performer = RunPerformer.Agent,
            Stage = RunStage.Review,
            Origin = RunStepOrigin.ReviewLoop,
            Round = round,
            MaxFixes = kind == RunStepKind.Review ? 2 : null,
        };

        var run = TempRun(repository) with
        {
            BaseCommit = start,
            Steps =
            [
                baseSteps[0], baseSteps[1], baseSteps[2], workflowReview,
                Loop("Fix", RunStepKind.Edit, 1), Loop("Review", RunStepKind.Review, 1),
                Loop("Fix", RunStepKind.Edit, 2), Loop("Review", RunStepKind.Review, 2),
                baseSteps[4], baseSteps[5],
            ],
        };

        run = run
            .Succeeded(0, "Copied the repository and cut a branch.")
            .Succeeded(1, "Wrote a plan.")
            .Succeeded(2, "Made the change.")
            .Succeeded(3, "Reviewed the change: REVISE.")
            .Succeeded(4, "Fixed the review.")
            .Succeeded(5, "Reviewed the change: REVISE.")
            .Succeeded(6, "Fixed the review.")
            .Failed(7, "The review step failed.")
            .WithStep(7, step => step with { StartedAt = DateTimeOffset.UtcNow, StartCommit = start });

        await WithFreshStore(async store =>
        {
            StoredRuns.AddWithMoves(store, run);

            var steps = Reviewing(ReviewVerdict.Revise);

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), new DefaultWorkflowSource(), commits: repository.Commits);

            Assert.True((await coordinator.RetryAsync(run.Id))!.Succeeded);

            var waiting = await WaitUntil(store, run.Id, current => current.Steps.Any(step => step.Name == "Decide"));

            Assert.Equal(RunState.Idle, waiting.State);

            // No new Fix or Review was inserted: one Decide sits directly after the retried Review.
            Assert.Equal(11, waiting.Steps.Count);

            var decide = waiting.Steps[8];

            Assert.Equal(("Decide", RunStepOrigin.ReviewLoop, (int?)2),
                (decide.Name, decide.Origin, decide.Round));
            Assert.Equal(RunStepState.Waiting, decide.State);

            await Cleared(coordinator, run.Id);
        });
    }

    [NeedsGitFact]
    public async Task RetryAsync_FailedLand_LandsWithoutRunningAnAgentStep()
    {
        // A retried Land has nothing to walk.
        using var repository = await TempRepository.NewAsync();

        var start = await RevAsync(repository, "HEAD");
        var run = TempRun(repository) with { BaseCommit = start };

        run = run
            .Succeeded(0, "Copied the repository and cut a branch.")
            .Succeeded(1, "Wrote a plan.")
            .Succeeded(2, "Made the change.")
            .Succeeded(3, "Reviewed the change: PASS.")
            .Succeeded(4, "The checks passed.")
            .Failed(5, "The work could not be published: GitHub refused.")
            .WithStep(5, step => step with { StartedAt = DateTimeOffset.UtcNow, StartCommit = start });

        await WithFreshStore(async store =>
        {
            StoredRuns.AddWithMoves(store, run);

            var steps = new PretendSteps(PretendSteps.Fine);
            var landing = new PretendLanding();

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), landing,
                new PretendWorkspaces(), new DefaultWorkflowSource(), commits: repository.Commits);

            Assert.True((await coordinator.RetryAsync(run.Id))!.Succeeded);

            var ended = await WaitUntil(store, run.Id, current => current.State is RunState.Finished or RunState.Failed);

            Assert.Equal(RunState.Finished, ended.State);

            Assert.True(landing.WasAsked);
            Assert.Empty(steps.Ran);
            Assert.Equal(2, Step(store.Find(run.Id)!, "Land").Attempt);

            await coordinator.DiscardAsync(run.Id);
        });
    }

    [NeedsGitFact]
    public async Task RetryAsync_StepCancelledBeforeItBegan_RunsItWithoutGoingBack()
    {
        // A step that never began changed nothing, so there is nothing to restore and no Retry commit.
        using var repository = await TempRepository.NewAsync();

        var start = await RevAsync(repository, "HEAD");
        var run = TempRun(repository) with { BaseCommit = start };

        run = run
            .Succeeded(0, "Copied the repository and cut a branch.")
            .Succeeded(1, "Wrote a plan.")
            .Cancelled(2, RunEdits.CancelledBeforeItStarted);

        await WithFreshStore(async store =>
        {
            StoredRuns.AddWithMoves(store, run);

            var steps = new PretendSteps(PretendSteps.Fine);

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), new DefaultWorkflowSource(), commits: repository.Commits);

            Assert.True((await coordinator.RetryAsync(run.Id))!.Succeeded);

            var ended = await WaitUntil(store, run.Id, current => current.State is RunState.Finished or RunState.Failed);

            Assert.Equal(RunState.Finished, ended.State);

            // Nothing was committed: HEAD is where it was, and the move recorded it.
            Assert.Equal(start, await RevAsync(repository, "HEAD"));

            var move = store.Moves(run.Id).Single(one => one.Event == StepEvent.Retry);

            Assert.Equal(
                (2, RunStepState.Cancelled, StepEvent.Retry, RunStepState.Running),
                (move.Position, move.FromState, move.Event, move.ToState));
            Assert.Equal(start, move.BranchCommit);

            Assert.Contains(2, steps.RanAt);

            await coordinator.DiscardAsync(run.Id);
        });
    }

    [NeedsGitFact]
    public async Task RetryAsync_CancelledDecision_WaitsForAnAnswerAgain()
    {
        // A person's step goes back to waiting, and no agent runs until it is answered.
        using var repository = await TempRepository.NewAsync();

        var start = await RevAsync(repository, "HEAD");
        var baseSteps = Workflow.Default.NewSteps();

        RunStep decision = new()
        {
            Name = "Decide",
            Kind = RunStepKind.Approve,
            Performer = RunPerformer.Person,
            Stage = RunStage.Review,
            Origin = RunStepOrigin.ReviewLoop,
            Round = 1,
        };

        RunStep waitingReview = new()
        {
            Name = "Review",
            Kind = RunStepKind.Review,
            Performer = RunPerformer.Agent,
            Stage = RunStage.Review,
            Origin = RunStepOrigin.ReviewLoop,
            Round = 1,
            MaxFixes = 2,
        };

        var run = TempRun(repository) with
        {
            BaseCommit = start,
            Steps =
            [
                baseSteps[0], baseSteps[1], baseSteps[2],
                baseSteps[3] with { MaxFixes = 2 },
                decision, waitingReview, baseSteps[4], baseSteps[5],
            ],
        };

        run = run
            .Succeeded(0, "Copied the repository and cut a branch.")
            .Succeeded(1, "Wrote a plan.")
            .Succeeded(2, "Made the change.")
            .Succeeded(3, "Fixed nothing; reviewed the change: REVISE.")
            .Cancelled(4, RunEdits.CancelledByAPerson);

        await WithFreshStore(async store =>
        {
            StoredRuns.AddWithMoves(store, run);

            var steps = new PretendSteps(PretendSteps.Fine);
            var person = new PretendPersonSteps();

            using var coordinator = Coordinated(
                store, steps, person, new PretendLanding(),
                new PretendWorkspaces(), new DefaultWorkflowSource(), commits: repository.Commits);

            Assert.True((await coordinator.RetryAsync(run.Id))!.Succeeded);

            var retried = store.Find(run.Id)!;
            var decide = Step(retried, "Decide");

            Assert.Equal(RunStepState.Waiting, decide.State);
            Assert.NotNull(decide.StartedAt);
            Assert.Equal(2, decide.Attempt);
            Assert.Empty(steps.Ran);

            // Continue with feedback is taken, and the loop carries on from the decision.
            Assert.True((await coordinator.AnswerAsync(run.Id, "Go again.", DecideAnswer.ContinueWithFeedback))!.Succeeded);

            var ended = await WaitUntil(store, run.Id, current => current.State is RunState.Finished or RunState.Failed);

            Assert.Equal(RunState.Finished, ended.State);

            Assert.NotEmpty(person.Answered);

            await coordinator.DiscardAsync(run.Id);
        });
    }

    [NeedsGitFact]
    public async Task RetryAsync_RunWithAPullRequest_ReopensIt()
    {
        // A failure or a cancel closed the run's draft; retrying the same run reopens it.
        using var repository = await TempRepository.NewAsync();

        var start = await RevAsync(repository, "HEAD");
        var run = FailedEdit(repository, start, failed: await FailedCommitAsync(repository)) with
        {
            PullRequestNumber = 50,
            PullRequestUrl = "https://github.com/someone/some-repo/pull/50",
        };

        await WithFreshStore(async store =>
        {
            StoredRuns.AddWithMoves(store, run);

            var pullRequests = new PretendPullRequests();

            using var coordinator = Coordinated(
                store, new PretendSteps(PretendSteps.Fine), new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), new DefaultWorkflowSource(),
                commits: repository.Commits, pullRequests: pullRequests);

            Assert.True((await coordinator.RetryAsync(run.Id))!.Succeeded);

            Assert.Equal(("someone/some-repo", 50), pullRequests.Reopened);

            await WaitUntil(store, run.Id, current => current.State is RunState.Finished or RunState.Failed);

            await coordinator.DiscardAsync(run.Id);
        });
    }

    [NeedsGitFact]
    public async Task RetryAsync_RunWithoutAPullRequest_ReopensNothing()
    {
        // A run with no draft gets one only as a fresh run would: here, never.
        using var repository = await TempRepository.NewAsync();

        var start = await RevAsync(repository, "HEAD");
        var baseSteps = Workflow.Default.NewSteps();

        var run = TempRun(repository) with
        {
            BaseCommit = start,
            Steps = [baseSteps[0], baseSteps[1], baseSteps[2], baseSteps[5]],
        };

        run = run
            .Succeeded(0, "Copied the repository and cut a branch.")
            .Succeeded(1, "Wrote a plan.")
            .Failed(2, "The change step failed.")
            .WithStep(2, step => step with { StartedAt = DateTimeOffset.UtcNow, StartCommit = start });

        await WithFreshStore(async store =>
        {
            StoredRuns.AddWithMoves(store, run);

            var pullRequests = new PretendPullRequests();

            using var coordinator = Coordinated(
                store, new PretendSteps(PretendSteps.Fine), new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), new DefaultWorkflowSource(),
                commits: repository.Commits, pullRequests: pullRequests);

            Assert.True((await coordinator.RetryAsync(run.Id))!.Succeeded);

            Assert.Null(pullRequests.Reopened);
            Assert.Null(pullRequests.Asked);

            await WaitUntil(store, run.Id, current => current.State is RunState.Finished or RunState.Failed);

            await coordinator.DiscardAsync(run.Id);
        });
    }

    [NeedsGitFact]
    public async Task RetryAsync_EditBeforeTheDraftPoint_OpensNoDraftEarly()
    {
        // A retry stands where a fresh run stood, so a step before the draft point opens no draft.
        using var repository = await TempRepository.NewAsync();

        var start = await RevAsync(repository, "HEAD");
        var run = FailedEdit(repository, start, failed: await FailedCommitAsync(repository));

        await WithFreshStore(async store =>
        {
            StoredRuns.AddWithMoves(store, run);

            var pullRequests = new PretendPullRequests();

            // Edit holds, so the retried walk cannot reach the draft point before the assertion.
            using var coordinator = Coordinated(
                store, new WaitingSteps(store, "Edit"), new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), new DefaultWorkflowSource(),
                commits: repository.Commits, pullRequests: pullRequests);

            Assert.True((await coordinator.RetryAsync(run.Id))!.Succeeded);

            Assert.Null(pullRequests.Asked);

            await coordinator.CancelAsync(run.Id);
            await coordinator.DiscardAsync(run.Id);
        });
    }

    [NeedsGitFact]
    public async Task RetryAsync_EndedRun_ReportsStartedAndReopensTheTranscript()
    {
        // Retrying is work happening again, for the board and the transcript alike.
        using var repository = await TempRepository.NewAsync();

        var start = await RevAsync(repository, "HEAD");
        var run = FailedEdit(repository, start, failed: await FailedCommitAsync(repository));

        await WithFreshStore(async store =>
        {
            StoredRuns.AddWithMoves(store, run);

            var reporter = new PretendReporter();
            var events = new PretendEventHub();

            using var coordinator = Coordinated(
                store, new PretendSteps(PretendSteps.Fine), new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), new DefaultWorkflowSource(),
                reporter, events, repository.Commits);

            Assert.True((await coordinator.RetryAsync(run.Id))!.Succeeded);

            Assert.Contains(RunMoment.Started, reporter.Told);
            Assert.Contains(run.Id, events.Reopened);

            await WaitUntil(store, run.Id, current => current.State is RunState.Finished or RunState.Failed);

            await coordinator.DiscardAsync(run.Id);
        });
    }

    [Fact]
    public async Task RetryAsync_UnknownRun_ReturnsNull()
    {
        // The controller turns null into a 404.
        await WithFreshStore(async store =>
        {
            using var coordinator = NewCoordinator(store);

            Assert.Null(await coordinator.RetryAsync("nope"));
        });
    }

    [Fact]
    public async Task RetryAsync_WorkingRun_Refuses()
    {
        // A run that is still working has nothing to retry.
        await WithFreshStore(async store =>
        {
            using var coordinator = NewCoordinator(store);

            var run = NewStoredRun();
            store.Add(run);

            var before = store.Moves(run.Id).Count;
            var result = await coordinator.RetryAsync(run.Id);

            Assert.NotNull(result);
            Assert.False(result.Succeeded);
            Assert.Contains("has not ended", result.Detail);
            Assert.Equal(before, store.Moves(run.Id).Count);
        });
    }

    [Fact]
    public async Task RetryAsync_RunWaitingAtAPersonsStep_Refuses()
    {
        // A run waiting for a person has not ended.
        await WithFreshStore(async store =>
        {
            using var coordinator = NewCoordinator(store);

            var run = NewStoredRun() with
            {
                Steps = Workflow.NewSteps(AgentStepRunnerTests.Kinds(
                    RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Approve, RunStepKind.Edit, RunStepKind.Land)),
            };

            run = run
                .Succeeded(0, "Copied the repository and cut a branch.")
                .Succeeded(1, "Wrote a plan.")
                .WithStep(2, step => step with { StartedAt = DateTimeOffset.UtcNow });

            StoredRuns.AddWithMoves(store, run);

            var before = store.Moves(run.Id).Count;
            var result = await coordinator.RetryAsync(run.Id);

            Assert.NotNull(result);
            Assert.False(result.Succeeded);
            Assert.Contains("has not ended", result.Detail);
            Assert.Equal(before, store.Moves(run.Id).Count);
        });
    }

    [Fact]
    public async Task RetryAsync_FinishedRun_Refuses()
    {
        // A finished run has nothing to go back to.
        await WithFreshStore(async store =>
        {
            using var coordinator = NewCoordinator(store);

            var run = FinishedRun();
            StoredRuns.AddWithMoves(store, run);

            var before = store.Moves(run.Id).Count;
            var result = await coordinator.RetryAsync(run.Id);

            Assert.NotNull(result);
            Assert.False(result.Succeeded);
            Assert.Contains("has finished", result.Detail);
            Assert.Equal(before, store.Moves(run.Id).Count);
        });
    }

    [Fact]
    public async Task RetryAsync_RunEndedAtPrepare_Refuses()
    {
        // Prepare has no working copy to go back to.
        await WithFreshStore(async store =>
        {
            using var coordinator = NewCoordinator(store);

            var run = NewStoredRun().Failed(0, "Preparing the working copy failed.");
            StoredRuns.AddWithMoves(store, run);

            var before = store.Moves(run.Id).Count;
            var result = await coordinator.RetryAsync(run.Id);

            Assert.NotNull(result);
            Assert.False(result.Succeeded);
            Assert.Contains("run the card again", result.Detail);
            Assert.Equal(before, store.Moves(run.Id).Count);
        });
    }

    [Fact]
    public async Task RetryAsync_WorkingCopyGone_Refuses()
    {
        // With the working copy gone, only running the card again can help.
        await WithFreshStore(async store =>
        {
            using var coordinator = NewCoordinator(store);

            var run = NewStoredRun() with
            {
                Directory = Path.Combine(Path.GetTempPath(), $"kn-gone-{Guid.NewGuid():N}"),
                Branch = "run/31-the-agent-steps-0badcafe",
                BaseBranch = "main",
                BaseCommit = "basec0mmit",
            };

            run = run
                .Succeeded(0, "Copied the repository and cut a branch.")
                .Succeeded(1, "Wrote a plan.")
                .Failed(2, "The change step failed.")
                .WithStep(2, step => step with { StartedAt = DateTimeOffset.UtcNow, StartCommit = "c0ffee1" });

            StoredRuns.AddWithMoves(store, run);

            var before = store.Moves(run.Id).Count;
            var result = await coordinator.RetryAsync(run.Id);

            Assert.NotNull(result);
            Assert.False(result.Succeeded);
            Assert.Contains("working copy is gone", result.Detail);
            Assert.Equal(before, store.Moves(run.Id).Count);
        });
    }

    [NeedsGitFact]
    public async Task RetryAsync_StartedStepWithNoStartCommit_Refuses()
    {
        // A step whose starting point was never read (#190) is refused rather than guessed at.
        using var repository = await TempRepository.NewAsync();

        var start = await RevAsync(repository, "HEAD");
        var run = TempRun(repository) with { BaseCommit = start };

        run = run
            .Succeeded(0, "Copied the repository and cut a branch.")
            .Succeeded(1, "Wrote a plan.")
            .Failed(2, "The change step failed.")
            .WithStep(2, step => step with { StartedAt = DateTimeOffset.UtcNow, StartCommit = null });

        await WithFreshStore(async store =>
        {
            StoredRuns.AddWithMoves(store, run);

            var steps = new PretendSteps(PretendSteps.Fine);

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), new DefaultWorkflowSource(), commits: repository.Commits);

            var before = store.Moves(run.Id).Count;
            var result = await coordinator.RetryAsync(run.Id);

            Assert.NotNull(result);
            Assert.False(result.Succeeded);
            Assert.Contains("starting point", result.Detail);
            Assert.Equal(before, store.Moves(run.Id).Count);
            Assert.Empty(steps.Ran);
        });
    }

    [NeedsGitFact]
    public async Task RetryAsync_RetryCommitFails_PutsTheFilesBackAndRetriesCleanlyNextTime()
    {
        // A half-done go-back must not be committed by the next retry as the ended attempt's leftovers.
        using var repository = await TempRepository.NewAsync();

        var start = await RevAsync(repository, "HEAD");

        await repository.WriteAsync("src/Reader.cs", "half written\n");

        var failed = await repository.Commits.WriteAsync(new StepCommitRequest
        {
            Directory = repository.Path,
            Subject = "Failed to change #31 — The agent steps",
            StageEverything = true,
        });

        var run = FailedEdit(repository, start, failed);

        await WithFreshStore(async store =>
        {
            StoredRuns.AddWithMoves(store, run);

            var commits = new FailingCommits(repository.Commits)
            {
                FailWrite = request => request.Subject.StartsWith("Retry", StringComparison.Ordinal),
            };

            using var coordinator = Coordinated(
                store, new PretendSteps(PretendSteps.Fine), new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), new DefaultWorkflowSource(), commits: commits);

            var refused = await coordinator.RetryAsync(run.Id);

            Assert.False(refused!.Succeeded);
            Assert.True(File.Exists(Path.Combine(repository.Path, "src", "Reader.cs")));
            Assert.False(await repository.Commits.AnythingChangedAsync(repository.Path));
            Assert.DoesNotContain(store.Moves(run.Id), move => move.Event == StepEvent.Retry);

            commits.FailWrite = null;

            Assert.True((await coordinator.RetryAsync(run.Id))!.Succeeded);

            var ended = await WaitUntil(store, run.Id, current => current.State is RunState.Finished or RunState.Failed);

            Assert.Equal(RunState.Finished, ended.State);
            Assert.Equal(failed, await RevAsync(repository, "HEAD^"));

            await coordinator.DiscardAsync(run.Id);
        });
    }

    [NeedsGitFact]
    public async Task RetryAsync_ReadingHeadFails_RefusesWithoutMoving()
    {
        // A git failure is a refusal the person can read, not a bare error from the API.
        using var repository = await TempRepository.NewAsync();

        var run = (TempRun(repository) with { BaseCommit = await RevAsync(repository, "HEAD") })
            .Succeeded(0, "Copied the repository and cut a branch.")
            .Succeeded(1, "Wrote a plan.")
            .Cancelled(2, RunEdits.CancelledBeforeItStarted);

        await WithFreshStore(async store =>
        {
            StoredRuns.AddWithMoves(store, run);

            using var coordinator = Coordinated(
                store, new PretendSteps(PretendSteps.Fine), new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), new DefaultWorkflowSource(),
                commits: new FailingCommits(new PretendCommits()) { FailHead = true });

            var before = store.Moves(run.Id).Count;
            var result = await coordinator.RetryAsync(run.Id);

            Assert.NotNull(result);
            Assert.False(result.Succeeded);
            Assert.Equal(before, store.Moves(run.Id).Count);
        });
    }

    [NeedsGitFact]
    public async Task RetryAsync_ReopenRefused_RetriesAnyway()
    {
        // GitHub refusing to reopen a draft an interrupt left open must not stop a retry already moved.
        using var repository = await TempRepository.NewAsync();

        var start = await RevAsync(repository, "HEAD");
        var run = FailedEdit(repository, start, failed: await FailedCommitAsync(repository)) with
        {
            PullRequestNumber = 50,
            PullRequestUrl = "https://github.com/someone/some-repo/pull/50",
        };

        await WithFreshStore(async store =>
        {
            StoredRuns.AddWithMoves(store, run);

            using var coordinator = Coordinated(
                store, new PretendSteps(PretendSteps.Fine), new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), new DefaultWorkflowSource(), commits: repository.Commits,
                pullRequests: new PretendPullRequests { RefuseReopen = "Pull request is already open." });

            Assert.True((await coordinator.RetryAsync(run.Id))!.Succeeded);

            var ended = await WaitUntil(store, run.Id, current => current.State is RunState.Finished or RunState.Failed);

            Assert.Equal(RunState.Finished, ended.State);

            await coordinator.DiscardAsync(run.Id);
        });
    }

    [Fact]
    public async Task RetryAsync_WorkingCopyCannotBeRebuilt_Refuses()
    {
        // A run that recorded no branch cannot have its working copy rebuilt after a restart.
        var directory = Directory.CreateTempSubdirectory("kn-retry-").FullName;

        try
        {
            await WithFreshStore(async store =>
            {
                using var coordinator = NewCoordinator(store);

                var run = (NewStoredRun() with { Directory = directory, Branch = null })
                    .Succeeded(0, "Copied the repository and cut a branch.")
                    .Succeeded(1, "Wrote a plan.")
                    .Failed(2, "The change step failed.")
                    .WithStep(2, step => step with { StartedAt = DateTimeOffset.UtcNow, StartCommit = "c0ffee1" });

                StoredRuns.AddWithMoves(store, run);

                var before = store.Moves(run.Id).Count;
                var result = await coordinator.RetryAsync(run.Id);

                Assert.NotNull(result);
                Assert.False(result.Succeeded);
                Assert.Contains("cannot be rebuilt", result.Detail);
                Assert.Equal(before, store.Moves(run.Id).Count);
            });
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task StartAsync_RoomToStart_StartsAtOnce()
    {
        await WithFreshStore(async store =>
        {
            using var coordinator = Limited(store, new PretendSteps(PretendSteps.Fine), Limit(5));

            var started = await coordinator.StartAsync(Request());

            // The store makes Prepare's move in the same write that saves the run, so a run with room
            // is never seen waiting to start.
            Assert.Equal(
                (0, RunStepState.Waiting, StepEvent.Start, RunStepState.Running),
                Tuples(store.Moves(started.Id))[0]);

            await EndedAndDiscarded(coordinator, store, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_LimitReached_RecordsTheRunAsQueued()
    {
        // The second run is saved and shown, but nothing of it starts: no move, no step run, and the
        // board is not told that a card was taken.
        await WithFreshStore(async store =>
        {
            var steps = new HeldSteps("Plan");
            var reporter = new PretendReporter();

            using var coordinator = Limited(store, steps, Limit(1), reporter: reporter);

            var first = await coordinator.StartAsync(Request());
            await steps.Holding.WaitAsync(TimeSpan.FromSeconds(10));

            var second = await coordinator.StartAsync(Request());

            Assert.Equal(RunState.Queued, second.State);
            Assert.Equal(RunState.Queued, store.Find(second.Id)!.State);
            Assert.Empty(store.Moves(second.Id));
            Assert.DoesNotContain(second.Id, steps.RanFor);

            // Started was told once, for the first run.
            Assert.Equal(new[] { RunMoment.Started }, reporter.Told);

            steps.Release();
            await EndedAndDiscarded(coordinator, store, first.Id, second.Id);
        });
    }

    [Fact]
    public async Task StartAsync_FirstRunEnds_StartsTheQueuedRun()
    {
        await WithFreshStore(async store =>
        {
            var steps = new HeldSteps("Plan");

            using var coordinator = Limited(store, steps, Limit(1));

            var first = await coordinator.StartAsync(Request());
            await steps.Holding.WaitAsync(TimeSpan.FromSeconds(10));

            var second = await coordinator.StartAsync(Request());

            steps.Release();

            var finished = await WaitUntil(
                store, second.Id, run => run.State is RunState.Finished or RunState.Failed);

            Assert.Equal(RunState.Finished, finished.State);

            // Started by the ordinary move, as any run's Prepare is.
            Assert.Equal(
                (0, RunStepState.Waiting, StepEvent.Start, RunStepState.Running),
                Tuples(store.Moves(second.Id))[0]);

            await EndedAndDiscarded(coordinator, store, first.Id, second.Id);
        });
    }

    [Fact]
    public async Task StartAsync_TwoRunsQueued_StartsTheLongestWaitingFirst()
    {
        // Only one run can start when the first ends, and it must be the one asked for first.
        await WithFreshStore(async store =>
        {
            var steps = new HeldSteps("Plan");

            using var coordinator = Limited(store, steps, Limit(1));

            var first = await coordinator.StartAsync(Request());
            await steps.Holding.WaitAsync(TimeSpan.FromSeconds(10));

            var second = await coordinator.StartAsync(Request());
            var third = await coordinator.StartAsync(Request());

            steps.Release();

            await WaitUntil(store, third.Id, run => run.State.IsEnded());

            Assert.Equal([first.Id, second.Id, third.Id], steps.RanFor.Distinct().ToArray());

            await EndedAndDiscarded(coordinator, store, first.Id, second.Id, third.Id);
        });
    }

    [Fact]
    public async Task StartAsync_RunWaitsAtAPersonsStep_FreesItsSlot()
    {
        // A run waiting for a person is not working, so it must not keep another run from starting.
        await WithFreshStore(async store =>
        {
            using var coordinator = Limited(
                store, new PretendSteps(PretendSteps.Fine), Limit(1), workflows: ApproveList());

            var first = await coordinator.StartAsync(Request());
            await WaitUntil(store, first.Id, run => Step(run, "Approve").StartedAt is not null);

            var second = await coordinator.StartAsync(Request());

            // With the first run's slot still taken, the second would wait in the queue for ever.
            var waiting = await WaitUntil(store, second.Id, run => Step(run, "Approve").StartedAt is not null);

            Assert.Equal(RunState.Idle, waiting.State);
            Assert.Equal(RunState.Idle, store.Find(first.Id)!.State);

            await Cleared(coordinator, first.Id);
            await Cleared(coordinator, second.Id);
        });
    }

    [Fact]
    public async Task Queue_RunPausedAtADecision_HoldsNoSlot()
    {
        // A paused run rests, so under the run limit it must not keep another run waiting (#200).
        await WithFreshStore(async store =>
        {
            using var coordinator = Limited(store, FlaggingOnce(), Limit(1));

            var first = await PausedAtADecide(coordinator, store);

            await WaitUntilNoneWorking(coordinator);

            var queue = coordinator.Queue();

            Assert.Equal(0, queue.Working);
            Assert.Empty(queue.Waiting);

            // With the one slot free, a second run starts at once and walks to its end.
            var second = await coordinator.StartAsync(Request());
            var finished = await WaitUntil(store, second.Id, run => run.State is RunState.Finished or RunState.Failed);

            Assert.Equal(RunState.Finished, finished.State);
            Assert.Equal(RunState.Paused, store.Find(first.Id)!.State);

            await Cleared(coordinator, first.Id);
            await Discarded(coordinator, second.Id);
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
    public async Task CancelAsync_QueuedRun_NeverStartsIt()
    {
        await WithFreshStore(async store =>
        {
            var steps = new HeldSteps("Plan");
            var events = new PretendEventHub();

            using var coordinator = Limited(store, steps, Limit(1), events: events);

            var first = await coordinator.StartAsync(Request());
            await steps.Holding.WaitAsync(TimeSpan.FromSeconds(10));

            var second = await coordinator.StartAsync(Request());

            var result = await coordinator.CancelAsync(second.Id);

            Assert.NotNull(result);
            Assert.True(result.Succeeded);

            var cancelled = store.Find(second.Id)!;

            // D7: cancelled from waiting, before Prepare began.
            Assert.Equal(RunState.Cancelled, cancelled.State);
            Assert.Equal(RunStepState.Cancelled, cancelled.Steps[0].State);
            Assert.Equal(RunEdits.CancelledBeforeItStarted, cancelled.Steps[0].Detail);
            Assert.Equal(
                (0, RunStepState.Waiting, StepEvent.Cancel, RunStepState.Cancelled),
                Assert.Single(Tuples(store.Moves(second.Id))));
            Assert.DoesNotContain(second.Id, steps.RanFor);

            steps.Release();
            await WaitUntil(store, first.Id, run => run.State.IsEnded());
            await WaitUntilNoneWorking(coordinator);

            // Cancelled, not waiting: the first run ending has nobody to hand its slot to.
            Assert.Equal(RunState.Cancelled, store.Find(second.Id)!.State);
            Assert.DoesNotContain(store.Moves(second.Id), move => move.Event == StepEvent.Start);
            Assert.DoesNotContain(second.Id, steps.RanFor);

            await EndedAndDiscarded(coordinator, store, first.Id, second.Id);
        });
    }

    [Fact]
    public async Task StartAsync_StepRunsOutOfAllowance_HoldsTheQueue()
    {
        // Starting another run now would spend the same allowance, so none starts, even with a free slot.
        await WithFreshStore(async store =>
        {
            var steps = new HeldSteps("Plan", RanOutOfAllowance());

            using var coordinator = Limited(store, steps, Limit(1));

            var first = await coordinator.StartAsync(Request());
            await steps.Holding.WaitAsync(TimeSpan.FromSeconds(10));

            var second = await coordinator.StartAsync(Request());

            steps.Release();

            await WaitUntil(store, first.Id, run => run.State == RunState.Interrupted);
            await WaitUntilNoneWorking(coordinator);

            var queue = coordinator.Queue();

            Assert.True(queue.Held);
            Assert.Equal([second.Id], queue.Waiting.ToArray());
            Assert.Equal(RunState.Queued, store.Find(second.Id)!.State);
            Assert.Empty(store.Moves(second.Id));

            await Cleared(coordinator, second.Id);
            await Cleared(coordinator, first.Id);
        });
    }

    [Fact]
    public async Task StartAsync_StepFails_StartsTheQueuedRun()
    {
        // A failure frees the slot and holds nothing: only an allowance ending holds the queue.
        await WithFreshStore(async store =>
        {
            var steps = new HeldSteps(
                "Plan",
                new AgentStepResult { Succeeded = false, Detail = "The plan step failed: the agent said nothing." });

            using var coordinator = Limited(store, steps, Limit(1));

            var first = await coordinator.StartAsync(Request());
            await steps.Holding.WaitAsync(TimeSpan.FromSeconds(10));

            var second = await coordinator.StartAsync(Request());

            steps.Release();

            var finished = await WaitUntil(
                store, second.Id, run => run.State is RunState.Finished or RunState.Failed);

            Assert.Equal(RunState.Failed, store.Find(first.Id)!.State);
            Assert.Equal(RunState.Finished, finished.State);
            Assert.False(coordinator.Queue().Held);

            await EndedAndDiscarded(coordinator, store, first.Id, second.Id);
        });
    }

    [Fact]
    public async Task StartAsync_QueueHeld_QueuesEvenWithRoom()
    {
        await WithFreshStore(async store =>
        {
            HoldingRun(store);

            var steps = new PretendSteps(PretendSteps.Fine);

            using var coordinator = Limited(store, steps, Limit(5));

            var started = await coordinator.StartAsync(Request());

            Assert.Equal(RunState.Queued, started.State);
            Assert.Empty(store.Moves(started.Id));
            Assert.Empty(steps.Ran);
            Assert.True(coordinator.Queue().Held);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task ReleaseQueue_HeldQueue_StartsTheQueuedRun()
    {
        await WithFreshStore(async store =>
        {
            var holder = HoldingRun(store);

            using var coordinator = Limited(store, new PretendSteps(PretendSteps.Fine), Limit(5));

            var queued = await coordinator.StartAsync(Request());

            Assert.True(coordinator.ReleaseQueue());

            var finished = await WaitUntil(
                store, queued.Id, run => run.State is RunState.Finished or RunState.Failed);

            Assert.Equal(RunState.Finished, finished.State);

            // The mark sits on the step that held the queue, so the same run running out again after
            // a retry holds it again.
            Assert.NotNull(store.Find(holder.Id)!.Steps[1].QueueReleasedAt);
            Assert.False(coordinator.Queue().Held);

            await EndedAndDiscarded(coordinator, store, holder.Id, queued.Id);
        });
    }

    [Fact]
    public Task ReleaseQueue_NothingHeld_ReturnsFalse() =>
        WithFreshStore(store =>
        {
            using var coordinator = NewCoordinator(store);

            Assert.False(coordinator.ReleaseQueue());

            // A run the tool stopping interrupted holds nothing: only the allowance event does.
            StoredRuns.AddWithMoves(
                store,
                NewStoredRun()
                    .Succeeded(0, "Copied the repository and cut a branch.")
                    .Interrupted(1, "The tool was stopped before this step finished."));

            Assert.False(coordinator.ReleaseQueue());

            return Task.CompletedTask;
        });

    [Fact]
    public async Task StartAsync_LimitRaisedWhileRunsWait_StartsThem()
    {
        await WithFreshStore(async store =>
        {
            var steps = new HeldSteps("Plan");
            var options = Limit(1);

            using var coordinator = Limited(store, steps, options);

            var first = await coordinator.StartAsync(Request());
            await steps.Holding.WaitAsync(TimeSpan.FromSeconds(10));

            var second = await coordinator.StartAsync(Request());

            Assert.Equal(RunState.Queued, store.Find(second.Id)!.State);

            // The settings file being rewritten, which the coordinator hears without being asked.
            options.Set(new RunOptions { RunsAtOnce = 2 });

            await WaitUntil(store, second.Id, run => run.State != RunState.Queued);

            // The first run is still held, so the second started beside it rather than after it.
            Assert.Equal(RunState.Working, store.Find(first.Id)!.State);

            steps.Release();
            await EndedAndDiscarded(coordinator, store, first.Id, second.Id);
        });
    }

    [Fact]
    public async Task Queue_TwoQueued_ListsThemInOrder()
    {
        await WithFreshStore(async store =>
        {
            var steps = new HeldSteps("Plan");

            using var coordinator = Limited(store, steps, Limit(1));

            var first = await coordinator.StartAsync(Request());
            await steps.Holding.WaitAsync(TimeSpan.FromSeconds(10));

            var second = await coordinator.StartAsync(Request());
            var third = await coordinator.StartAsync(Request());

            var queue = coordinator.Queue();

            Assert.Equal(1, queue.RunsAtOnce);
            Assert.Equal(1, queue.Working);
            Assert.False(queue.Held);
            Assert.Equal([second.Id, third.Id], queue.Waiting.ToArray());

            steps.Release();
            await EndedAndDiscarded(coordinator, store, first.Id, second.Id, third.Id);
        });
    }

    [Fact]
    public async Task EndInterruptedRunsAsync_QueuedRunWithRoom_StartsIt()
    {
        await WithFreshStore(async store =>
        {
            var steps = new HeldSteps("Plan");
            var events = new PretendEventHub();

            var queued = store.Add(NewStoredRun(), start: false);

            using var coordinator = Limited(store, steps, Limit(5), events: events);

            await coordinator.EndInterruptedRunsAsync();
            await steps.Holding.WaitAsync(TimeSpan.FromSeconds(10));

            Assert.Equal(RunState.Working, store.Find(queued.Id)!.State);

            // A closed transcript drops every later event, so closing this one would leave the run's
            // transcript empty for the whole of its life.
            Assert.DoesNotContain(queued.Id, events.Closed);

            steps.Release();
            await EndedAndDiscarded(coordinator, store, queued.Id);
        });
    }

    [Fact]
    public async Task EndInterruptedRunsAsync_Always_SweepsAllButTheStoredFolders()
    {
        await WithFreshStore(async store =>
        {
            var workspaces = new SweepingWorkspaces();
            var owned = Path.Combine(Path.GetTempPath(), "kn-owned-folder");

            StoredRuns.AddWithMoves(store, FinishedRun() with { Id = "aaaaaaaa", Directory = owned });
            StoredRuns.AddWithMoves(store, FinishedRun() with { Id = "bbbbbbbb", Directory = null });

            using var coordinator = NewCoordinator(store, workspaces: workspaces);

            workspaces.Release();
            await coordinator.EndInterruptedRunsAsync();

            Assert.Equal(new[] { owned }, workspaces.Owned!);
        });
    }

    [Fact]
    public async Task EndInterruptedRunsAsync_QueuedRunWithRoom_SweepsBeforeStartingIt()
    {
        await WithFreshStore(async store =>
        {
            var workspaces = new SweepingWorkspaces();
            var queued = store.Add(NewStoredRun(), start: false);

            using var coordinator = NewCoordinator(store, workspaces: workspaces);

            // A queued run records its folder only once Prepare finishes, so a sweep that ran after
            // it started could delete the folder it is making.
            var visit = coordinator.EndInterruptedRunsAsync();
            await workspaces.Sweeping.WaitAsync(TimeSpan.FromSeconds(10));

            Assert.Empty(store.Moves(queued.Id));

            workspaces.Release();
            await visit;

            Assert.NotEmpty(store.Moves(queued.Id));

            await EndedAndDiscarded(coordinator, store, queued.Id);
        });
    }

    [Fact]
    public async Task EndInterruptedRunsAsync_SweepThrows_StillStartsQueuedRuns()
    {
        await WithFreshStore(async store =>
        {
            var workspaces = new SweepingWorkspaces(fails: true);
            var queued = store.Add(NewStoredRun(), start: false);

            using var coordinator = NewCoordinator(store, workspaces: workspaces);

            workspaces.Release();
            await coordinator.EndInterruptedRunsAsync();

            Assert.NotEmpty(store.Moves(queued.Id));

            await EndedAndDiscarded(coordinator, store, queued.Id);
        });
    }

    [Fact]
    public async Task EndInterruptedRunsAsync_QueuedRunAndHeldQueue_LeavesItQueued()
    {
        await WithFreshStore(async store =>
        {
            var events = new PretendEventHub();

            HoldingRun(store, "bbbbbbbb");

            var queued = store.Add(NewStoredRun("aaaaaaaa"), start: false);

            using var coordinator = NewCoordinator(store, events: events);

            await coordinator.EndInterruptedRunsAsync();

            // Starting a waiting run makes its first move before the visit returns, so a run that was
            // wrongly started would already show it.
            Assert.Equal(RunState.Queued, store.Find(queued.Id)!.State);
            Assert.Empty(store.Moves(queued.Id));
            Assert.DoesNotContain(queued.Id, events.Closed);
        });
    }

    [Fact]
    public async Task StartAsync_ManyAtOnceWithShortSteps_NeverGoesOverTheLimitAndStrandsNone()
    {
        // Forty presses of Run at the same moment, two slots: the one lock deciding start or wait is
        // all that keeps a third run from starting, and every run must still get its turn.
        await WithFreshStore(async store =>
        {
            var steps = new CountingSteps();

            using var coordinator = Limited(store, steps, Limit(2));

            var started = await Task.WhenAll(
                Enumerable.Range(0, 40).Select(_ => Task.Run(() => coordinator.StartAsync(Request()))));

            foreach (var run in started)
            {
                var ended = await WaitUntil(store, run.Id, current => current.State.IsEnded());

                Assert.Equal(RunState.Finished, ended.State);
            }

            Assert.InRange(steps.MostAtOnce, 1, 2);
            Assert.Empty(coordinator.Queue().Waiting);

            await EndedAndDiscarded(coordinator, store, [.. started.Select(run => run.Id)]);
        });
    }

    [Fact]
    public async Task StartAsync_ManyAtOnceWithStepsHeld_StartsTheLimitAndQueuesTheRest()
    {
        await WithFreshStore(async store =>
        {
            var steps = new GatedSteps("Plan");

            using var coordinator = Limited(store, steps, Limit(3));

            var started = await Task.WhenAll(
                Enumerable.Range(0, 12).Select(_ => Task.Run(() => coordinator.StartAsync(Request()))));

            await steps.Arrived(3);

            var queue = coordinator.Queue();
            var states = started.Select(run => store.Find(run.Id)!.State).ToList();

            Assert.Equal(3, queue.Working);
            Assert.Equal(9, queue.Waiting.Count);
            Assert.Equal(3, states.Count(state => state == RunState.Working));
            Assert.Equal(9, states.Count(state => state == RunState.Queued));

            steps.Release();
            await EndedAndDiscarded(coordinator, store, [.. started.Select(run => run.Id)]);
        });
    }

    [Fact]
    public async Task StartAsync_QueuedRunBesideFreeSlots_StartsBothRatherThanWaitingForARunToEnd()
    {
        // A run left waiting beside free slots, as one failed offer of the queue would leave it.
        // Nothing is working, so no run ending will offer the slots again: the next press must.
        await WithFreshStore(async store =>
        {
            var stranded = store.Add(NewStoredRun(), start: false);

            using var coordinator = Limited(store, new PretendSteps(PretendSteps.Fine), Limit(5));

            var pressed = await coordinator.StartAsync(Request());

            Assert.Equal(
                RunState.Finished,
                (await WaitUntil(store, stranded.Id, run => run.State.IsEnded())).State);
            Assert.Equal(
                RunState.Finished,
                (await WaitUntil(store, pressed.Id, run => run.State.IsEnded())).State);

            await EndedAndDiscarded(coordinator, store, stranded.Id, pressed.Id);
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
    public async Task ReleaseQueue_SameRunRunsOutAgainAfterARetry_HoldsTheQueueAgain()
    {
        // The release is marked on the step, and only a release later than the allowance move ends
        // the hold: a second running out, after the retry, is a new move and holds it again.
        await WithFreshStore(store =>
        {
            var holder = HoldingRun(store);

            using var coordinator = NewCoordinator(store);

            Assert.True(coordinator.Queue().Held);
            Assert.True(coordinator.ReleaseQueue());
            Assert.False(coordinator.Queue().Held);

            Assert.IsType<MoveResult.Moved>(store.Move(holder.Id, 1, StepEvent.Retry));
            Assert.IsType<MoveResult.Moved>(
                store.Move(holder.Id, 1, StepEvent.RunOutOfAllowance, "The account's allowance ran out."));

            Assert.True(coordinator.Queue().Held);

            return Task.CompletedTask;
        });
    }

    [Fact]
    public async Task ReleaseQueue_AnotherRunRunsOutAfterIt_HoldsTheQueueAgain()
    {
        await WithFreshStore(async store =>
        {
            var holder = HoldingRun(store);
            var steps = new HeldSteps("Plan", RanOutOfAllowance());

            using var coordinator = Limited(store, steps, Limit(5));

            Assert.True(coordinator.ReleaseQueue());

            var second = await coordinator.StartAsync(Request());
            await steps.Holding.WaitAsync(TimeSpan.FromSeconds(10));

            steps.Release();
            await WaitUntil(store, second.Id, run => run.State == RunState.Interrupted);

            Assert.True(coordinator.Queue().Held);

            var third = await coordinator.StartAsync(Request());

            Assert.Equal(RunState.Queued, third.State);

            await Cleared(coordinator, third.Id);
            await Cleared(coordinator, second.Id);
            await Cleared(coordinator, holder.Id);
        });
    }

    [Fact]
    public async Task DiscardAsync_RunHoldingTheQueue_StartsTheQueuedRun()
    {
        await WithFreshStore(async store =>
        {
            var holder = HoldingRun(store);

            using var coordinator = Limited(store, new PretendSteps(PretendSteps.Fine), Limit(5));

            var queued = await coordinator.StartAsync(Request());

            Assert.Equal(RunState.Queued, queued.State);

            Assert.True((await coordinator.DiscardAsync(holder.Id))!.Succeeded);

            var finished = await WaitUntil(store, queued.Id, run => run.State.IsEnded());

            Assert.Equal(RunState.Finished, finished.State);
            Assert.False(coordinator.Queue().Held);

            await EndedAndDiscarded(coordinator, store, queued.Id);
        });
    }

    [Fact]
    public Task Queue_LookedAtAgain_ReadsAnInterruptedRunsMovesOnce() =>
        WithFreshStore(store =>
        {
            // The run board asks every few seconds; an interrupted run's ending cannot change until it
            // is retried, so reading its whole history on every ask is work thrown away.
            var holder = HoldingRun(store);
            var counting = new CountingStore(store);

            using var coordinator = Coordinated(
                counting, new PretendSteps(PretendSteps.Fine), new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), new DefaultWorkflowSource());

            for (var ask = 0; ask < 5; ask++)
            {
                Assert.True(coordinator.Queue().Held);
            }

            Assert.Equal(1, counting.MovesReadFor(holder.Id));

            return Task.CompletedTask;
        });

    /// <summary>A run whose Edit failed, with a real working copy at the repository it was given.</summary>
    private static Run FailedEdit(TempRepository repository, string start, string failed)
    {
        var run = TempRun(repository) with { BaseCommit = start };

        return run
            .Succeeded(0, "Copied the repository and cut a branch.")
            .Succeeded(1, "Wrote a plan.")
            .Failed(2, "The change step failed: the agent finished but changed no files.")
            .WithStep(2, step => step with { StartedAt = DateTimeOffset.UtcNow, StartCommit = start, Commit = failed });
    }

    /// <summary>Writes a failed edit's commit into the repository and returns it.</summary>
    private static async Task<string> FailedCommitAsync(TempRepository repository)
    {
        await repository.WriteAsync("src/Reader.cs", "half written\n");

        return await repository.Commits.WriteAsync(new StepCommitRequest
        {
            Directory = repository.Path,
            Subject = "Failed to change #31 — The agent steps",
            StageEverything = true,
        });
    }

    /// <summary>A run in a real working copy, its branch cut from the repository it is given.</summary>
    private static Run TempRun(TempRepository repository) => new()
    {
        Id = "aaaaaaaa",
        Repository = "someone/some-repo",
        CardNumber = 31,
        CardTitle = "The agent steps",
        StartedAt = DateTimeOffset.UtcNow,
        Steps = Workflow.Default.NewSteps(),
        Directory = repository.Path,
        Branch = "run/31-the-agent-steps-0badcafe",
        BaseBranch = "main",
        BaseCommit = "basec0mmit",
    };

    private static async Task<string> RevAsync(TempRepository repository, string revision) =>
        (await repository.Git.RunAsync(repository.Path, ["rev-parse", revision])).StandardOutput.Trim();

    private static async Task<string> SubjectOfAsync(TempRepository repository, string revision) =>
        (await repository.Git.RunAsync(repository.Path, ["log", "-1", "--format=%s", revision]))
            .StandardOutput.Trim();

    private static async Task<IReadOnlyDictionary<string, string>> TrailersOfAsync(
        TempRepository repository, string revision)
    {
        var result = await repository.Git.RunAsync(
            repository.Path,
            ["log", "-1", "--format=%(trailers:only=true,unfold=true)", revision]);

        return result.StandardOutput
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Split(':', 2))
            .Where(parts => parts.Length == 2)
            .ToDictionary(parts => parts[0].Trim(), parts => parts[1].Trim());
    }

    /// <summary>Starts a run, waits for it to end, and returns it without discarding it, so its moves can be read.</summary>
    [Fact]
    public async Task StartAsync_NoConflict_LandsWithoutAResolve()
    {
        var landing = new PretendLanding();
        var baseMerge = new PretendBaseMerge();

        var run = await RunToCompletion(new PretendSteps(PretendSteps.Fine), landing, baseMerge: baseMerge);

        Assert.Equal(RunState.Finished, run.State);
        Assert.True(landing.WasAsked);
        Assert.DoesNotContain(run.Steps, step => step.Name == "Resolve");
        Assert.Equal(1, baseMerge.Trials);
    }

    [Fact]
    public async Task StartAsync_Conflict_InsertsAResolveThenACheckBeforeLand()
    {
        // The base conflicts, so a Resolve is inserted directly before Land, and the Check inserted
        // after it runs before Land is reached again. The second trial is clean, so it lands.
        var landing = new PretendLanding();
        var baseMerge = new PretendBaseMerge(["README.md"], []);

        var run = await RunToCompletion(new PretendSteps(PretendSteps.Fine), landing, baseMerge: baseMerge);

        Assert.Equal(RunState.Finished, run.State);

        var names = run.Steps.Select(step => step.Name).ToList();
        var resolveAt = names.IndexOf("Resolve");

        Assert.True(resolveAt >= 0, "no Resolve was inserted");
        Assert.Equal("Check", names[resolveAt + 1]);
        Assert.Equal("Land", names[resolveAt + 2]);

        Assert.Equal((RunStepOrigin.LandLoop, 1), (run.Steps[resolveAt].Origin, run.Steps[resolveAt].Round));
        Assert.Equal((RunStepOrigin.LandLoop, 1), (run.Steps[resolveAt + 1].Origin, run.Steps[resolveAt + 1].Round));
        Assert.True(baseMerge.Trials >= 2);
    }

    [Fact]
    public async Task StartAsync_ConflictAfterThreeResolves_WaitsAtADecideBeforeLand()
    {
        // Three is the bound: a conflict after three Resolves stops at a Decide directly before
        // Land rather than resolving again, and the reason names the files.
        await WithFreshStore(async store =>
        {
            var landing = new PretendLanding();
            var baseMerge = new PretendBaseMerge(["README.md"]);

            using var coordinator = Coordinated(
                store, new PretendSteps(PretendSteps.Fine), new PretendPersonSteps(), landing,
                new PretendWorkspaces(), new DefaultWorkflowSource(), baseMerge: baseMerge);

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide"));

            Assert.Equal(RunState.Idle, waiting.State);
            Assert.Equal(3, waiting.Steps.Count(step => step.Name == "Resolve"));

            var decide = waiting.Steps.Single(step => step.Name == "Decide");

            Assert.Equal(RunStepKind.Approve, decide.Kind);
            Assert.Equal(RunPerformer.Person, decide.Performer);
            Assert.Equal(RunStepOrigin.LandLoop, decide.Origin);
            Assert.Equal(3, decide.Round);
            Assert.Contains("README.md", decide.Detail);
            Assert.Contains("three rounds", decide.Detail);
            Assert.False(landing.WasAsked);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_CheckAfterAResolveFails_GoesRoundTheCheckLoop()
    {
        // The Check inserted after a Resolve is an ordinary Check: a FAIL is the check loop's, a Fix
        // and another Check, not a fourth Resolve.
        await WithFreshStore(async store =>
        {
            var landing = new PretendLanding();
            var baseMerge = new PretendBaseMerge(["README.md"], []);
            var landChecks = 0;

            var steps = new ShapedSteps((run, position) =>
            {
                var step = run.Steps[position];

                if (step is { Kind: RunStepKind.Check, Origin: RunStepOrigin.LandLoop })
                {
                    landChecks++;

                    return landChecks == 1
                        ? new AgentStepResult
                        {
                            Succeeded = false,
                            Detail = "The check step failed: the resolution broke the build.",
                            Commit = "abcdef1234567890",
                            CheckVerdict = CheckVerdict.Fail,
                        }
                        : PretendSteps.Fine(step.Name) with { CheckVerdict = CheckVerdict.Pass };
                }

                return PretendSteps.Fine(step.Name);
            });

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), landing,
                new PretendWorkspaces(), new DefaultWorkflowSource(), baseMerge: baseMerge);

            var started = await coordinator.StartAsync(Request());
            var finished = await WaitUntil(
                store, started.Id, run => run.State is RunState.Finished or RunState.Failed);

            Assert.Equal(RunState.Finished, finished.State);
            Assert.True(landing.WasAsked);

            var landCheckAt = finished.Steps.ToList().FindIndex(
                step => step is { Kind: RunStepKind.Check, Origin: RunStepOrigin.LandLoop });
            var next = finished.Steps[landCheckAt + 1];

            Assert.Equal((RunStepKind.Edit, RunStepOrigin.CheckLoop), (next.Kind, next.Origin));

            await coordinator.DiscardAsync(started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_FetchFails_StopsWithoutLanding()
    {
        // The conflict could not be checked, so nothing is published: the same shape as a failed
        // push, and a retry tries the trial again.
        await WithFreshStore(async store =>
        {
            var landing = new PretendLanding();
            var baseMerge = new PretendBaseMerge { RefuseFetch = true };

            using var coordinator = Coordinated(
                store, new PretendSteps(PretendSteps.Fine), new PretendPersonSteps(), landing,
                new PretendWorkspaces(), new DefaultWorkflowSource(), baseMerge: baseMerge);

            var started = await coordinator.StartAsync(Request());
            var stopped = await WaitUntil(store, started.Id, run => run.State is RunState.Failed);

            Assert.False(landing.WasAsked);
            Assert.Equal(RunStepState.Failed, State(stopped, "Land"));
            Assert.Contains("could not be checked", Step(stopped, "Land").Detail);

            await coordinator.DiscardAsync(started.Id);
        });
    }

    [Fact]
    public async Task RetryAsync_FailedLandWhoseTrialCouldNotFetch_TriesTheTrialAgain()
    {
        // The trial's fetch failed, so Land never started. Retrying does not publish unchecked: it
        // tries the base merge again, finds the conflict, and inserts a Resolve.
        await WithFreshStore(async store =>
        {
            var events = new PretendEventHub();
            var landing = new PretendLanding();
            var baseMerge = new PretendBaseMerge(["README.md"], []) { RefuseFetch = true };
            string id;

            using (var first = Coordinated(
                store, new PretendSteps(PretendSteps.Fine), new PretendPersonSteps(), landing,
                new PretendWorkspaces(), new DefaultWorkflowSource(), events: events, baseMerge: baseMerge))
            {
                var started = await first.StartAsync(Request());
                id = started.Id;

                var stopped = await WaitUntil(store, id, run => run.State is RunState.Failed);

                Assert.False(landing.WasAsked);
                Assert.Equal(RunStepState.Failed, State(stopped, "Land"));
                Assert.Null(Step(stopped, "Land").StartedAt);
            }

            baseMerge.RefuseFetch = false;

            using var second = Coordinated(
                store, new PretendSteps(PretendSteps.Fine), new PretendPersonSteps(), landing,
                new PretendWorkspaces(), new DefaultWorkflowSource(), baseMerge: baseMerge);

            var result = await second.RetryAsync(id);

            Assert.True(result!.Succeeded, result.Detail);

            // Until the run ends, not until the Resolve appears: Land runs after it, and is checked below.
            var retried = await WaitUntil(
                store,
                id,
                current => current.State.IsEnded());

            var move = store.Moves(id).Single(one => one.Event == StepEvent.Retry);

            Assert.Equal(
                (5, RunStepState.Failed, StepEvent.Retry, RunStepState.Waiting),
                (move.Position, move.FromState, move.Event, move.ToState));

            Assert.Contains(retried.Steps, step => step.Name == "Resolve");
            Assert.Equal(3, baseMerge.Trials);
            Assert.True(landing.WasAsked);

            await Cleared(second, id);
        });
    }

    [Fact]
    public async Task RetryAsync_FailedLandWhoseTrialCouldNotFetchTwice_StillTriesTheTrialAgain()
    {
        // The first retry's fetch failed too, so Land still never started. A second retry must
        // still put it back to waiting and try the trial, not publish unchecked.
        await WithFreshStore(async store =>
        {
            var events = new PretendEventHub();
            var landing = new PretendLanding();
            var baseMerge = new PretendBaseMerge(["README.md"], []) { RefuseFetch = true };
            string id;

            using (var first = Coordinated(
                store, new PretendSteps(PretendSteps.Fine), new PretendPersonSteps(), landing,
                new PretendWorkspaces(), new DefaultWorkflowSource(), events: events, baseMerge: baseMerge))
            {
                var started = await first.StartAsync(Request());
                id = started.Id;

                var stopped = await WaitUntil(store, id, run => run.State is RunState.Failed);

                Assert.Equal(RunStepState.Failed, State(stopped, "Land"));
                Assert.Null(Step(stopped, "Land").StartedAt);
            }

            // The fetch fails again on the first retry, and Land still never starts.
            using (var second = Coordinated(
                store, new PretendSteps(PretendSteps.Fine), new PretendPersonSteps(), landing,
                new PretendWorkspaces(), new DefaultWorkflowSource(), events: events, baseMerge: baseMerge))
            {
                Assert.True((await second.RetryAsync(id))!.Succeeded);

                var stopped = await WaitUntil(store, id, run => run.State is RunState.Failed);

                Assert.Equal(RunStepState.Failed, State(stopped, "Land"));
                Assert.Null(Step(stopped, "Land").StartedAt);
                Assert.False(landing.WasAsked);
            }

            baseMerge.RefuseFetch = false;

            // The second retry has a start time to clear and no starting point: it must still go
            // back to waiting and run the trial, then insert a Resolve before Land.
            using var third = Coordinated(
                store, new PretendSteps(PretendSteps.Fine), new PretendPersonSteps(), landing,
                new PretendWorkspaces(), new DefaultWorkflowSource(), baseMerge: baseMerge);

            Assert.True((await third.RetryAsync(id))!.Succeeded);

            // Until the run ends, not until the Resolve appears: Land runs after it, and is checked below.
            var retried = await WaitUntil(
                store,
                id,
                current => current.State.IsEnded());

            var moves = store.Moves(id).Where(one => one.Event == StepEvent.Retry).ToList();

            Assert.Equal(2, moves.Count);
            Assert.All(moves, move => Assert.Equal(
                (5, RunStepState.Failed, StepEvent.Retry, RunStepState.Waiting),
                (move.Position, move.FromState, move.Event, move.ToState)));

            Assert.Contains(retried.Steps, step => step.Name == "Resolve");
            Assert.Equal(4, baseMerge.Trials);
            Assert.True(landing.WasAsked);

            await Cleared(third, id);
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

            await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide"));

            Assert.True((await coordinator.AnswerAsync(started.Id, "Go again.", DecideAnswer.ContinueWithFeedback))!.Succeeded);

            var continued = await WaitUntil(
                store, started.Id, run => run.Steps.Count(step => step.Name == "Decide") == 2);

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
            var waiting = await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide"));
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

    [Fact]
    public async Task MergeAsync_GitHubRefusesForAConflict_SaysSo()
    {
        // GitHub refusing a merge for a conflict is the one refusal the person can act on, so it is
        // said in a sentence about the conflict rather than left as the command-line error.
        await WithFreshStore(async store =>
        {
            // gh 2.95's own words for a conflict, as GhCliRunner wraps them.
            var pullRequests = new PretendPullRequests
            {
                RefuseMerge = "The GitHub CLI exited with code 1: Pull request someone/some-repo#7 is not "
                    + "mergeable: the merge commit cannot be cleanly created.",
            };

            using var coordinator = Coordinated(
                store, new PretendSteps(PretendSteps.Fine), new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), new DefaultWorkflowSource(), pullRequests: pullRequests);

            var run = FinishedRun() with { BaseBranch = "main" };

            StoredRuns.AddWithMoves(store, run);

            var result = await coordinator.MergeAsync(run.Id);

            Assert.NotNull(result);
            Assert.False(result.Succeeded);
            Assert.Contains("conflicts with main", result.Detail);
        });
    }

    [Theory]
    [InlineData("the base branch policy prohibits the merge")]
    [InlineData("the head branch is not up to date with the base branch")]
    public async Task MergeAsync_GitHubRefusesForAnotherReason_DoesNotCallItAConflict(string reason)
    {
        // gh says "is not mergeable" for these too; calling them a conflict would send the person
        // looking for one that is not there.
        await WithFreshStore(async store =>
        {
            var pullRequests = new PretendPullRequests
            {
                RefuseMerge = $"The GitHub CLI exited with code 1: Pull request someone/some-repo#7 is not "
                    + $"mergeable: {reason}.",
            };

            using var coordinator = Coordinated(
                store, new PretendSteps(PretendSteps.Fine), new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), new DefaultWorkflowSource(), pullRequests: pullRequests);

            var run = FinishedRun() with { BaseBranch = "main" };

            StoredRuns.AddWithMoves(store, run);

            await Assert.ThrowsAsync<GitHubCliException>(() => coordinator.MergeAsync(run.Id));
            Assert.NotNull(store.Find(run.Id));
        });
    }

    /// <summary>Steps that see the whole run, so one can answer by a step's origin as well as its name.</summary>
    private sealed class ShapedSteps(Func<Run, int, AgentStepResult> answer) : IAgentStepRunner
    {
        public Task<AgentStepResult> RunAsync(
            Run run,
            int position,
            TaskBrief brief,
            CancellationToken cancellationToken = default,
            CancellationToken stoppingToken = default) =>
            Task.FromResult(answer(run, position));

        public Task<string?> RecordCancelAsync(
            Run run,
            int position,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<string?>(PretendSteps.CancelCommit);
    }

    private static async Task<Run> RunAndKeep(
        SqliteRunStore store,
        IAgentStepRunner steps,
        IWorkflowSource workflows,
        ILandingStep? landing = null,
        IWorkspaceProvider? workspaces = null,
        ITaskBriefBuilder? briefs = null)
    {
        var events = new PretendEventHub();

        using var coordinator = Coordinated(
            store, steps, new PretendPersonSteps(), landing ?? new PretendLanding(),
            workspaces ?? new PretendWorkspaces(), workflows, events: events, briefs: briefs);

        var started = await coordinator.StartAsync(Request());

        return await WaitUntil(store, started.Id, run => events.Closed.Contains(run.Id));
    }

    /// <summary>A run's moves as position, from-state, event and to-state, in order.</summary>
    private static List<(int Position, RunStepState From, StepEvent Event, RunStepState To)> Tuples(
        IEnumerable<StepMove> moves) =>
        [.. moves.Select(move => (move.Position, move.FromState, move.Event, move.ToState))];

    private static async Task<Run> RunToCompletion(
        IAgentStepRunner steps,
        ILandingStep? landing = null,
        IRunStatusReporter? reporter = null,
        IRunEventHub? events = null,
        IStepCommits? commits = null,
        IWorkflowSource? workflows = null,
        IPullRequestClient? pullRequests = null,
        StartRunRequest? request = null,
        IAgentHarnessRegistry? agents = null,
        IAgentModels? agentModels = null,
        IBaseMerge? baseMerge = null,
        IMachinePower? power = null,
        bool discard = true)
    {
        return await WithFreshStore(async store =>
        {
            var workspaces = new PretendWorkspaces();

            using var coordinator = Coordinated(
                store,
                steps,
                new PretendPersonSteps(),
                landing ?? new PretendLanding(),
                workspaces,
                workflows ?? new DefaultWorkflowSource(),
                reporter,
                events,
                commits,
                pullRequests,
                agents: agents,
                agentModels: agentModels,
                baseMerge: baseMerge,
                power: power);

            var started = await coordinator.StartAsync(request ?? Request());

            // The run happens on its own task, because a first clone takes minutes and nothing
            // should wait on that to draw a card. So this waits for it rather than assuming it is
            // done.
            var current = await WaitUntil(store, started.Id, run => run.State is RunState.Failed or RunState.Finished);

            // Normally also the only place the pretend working copy gets cleaned up, which exercises
            // discarding a run at the same time. A test that reads what the run published before any
            // discard passes false.
            if (discard)
            {
                await Discarded(coordinator, started.Id);

                Assert.Single(workspaces.Released);
            }

            return current;
        });
    }

    /// <summary>
    /// A fresh <see cref="SqliteRunStore"/> on its own temporary file, per the rule that tests
    /// never touch this machine's own <c>%LocalAppData%\KnowledgeNetwork-Code</c>.
    /// </summary>
    private static Task WithFreshStore(Func<SqliteRunStore, Task> body) =>
        WithFreshStore(async store =>
        {
            await body(store);

            return true;
        });

    private static async Task<T> WithFreshStore<T>(Func<SqliteRunStore, Task<T>> body)
    {
        var folder = Directory.CreateTempSubdirectory("kn-coordinator-").FullName;

        try
        {
            var store = new SqliteRunStore(
                Path.Combine(folder, "runs.db"), NullLogger<SqliteRunStore>.Instance);

            return await body(store);
        }
        finally
        {
            // The pool otherwise keeps the file open and the delete below fails.
            SqliteConnection.ClearAllPools();

            try
            {
                Directory.Delete(folder, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    private static Run NewStoredRun(string id = "aaaaaaaa") => new()
    {
        Id = id,
        Repository = "someone/some-repo",
        CardNumber = 31,
        CardTitle = "The agent steps",
        StartedAt = DateTimeOffset.UtcNow,
        Steps = Workflow.Default.NewSteps(),
    };

    /// <summary>A run that walked every step and opened a pull request — what Merge acts on.</summary>
    private static Run FinishedRun() => NewStoredRun()
        .Succeeded(0, "Copied the repository and cut a branch.")
        .Succeeded(1, "Wrote a plan.")
        .Succeeded(2, "Made the change.")
        .Succeeded(3, "Reviewed the change: PASS.")
        .Succeeded(4, "The checks passed.")
        .Succeeded(5, "Pushed the branch and opened pull request #50.") with
    {
        PullRequestNumber = 50,
        PullRequestUrl = "https://github.com/someone/some-repo/pull/50",
    };

    /// <summary>
    /// A finished run with everything Discard can act on: a pull request, a branch, a working copy,
    /// and the card and column it started from.
    /// </summary>
    private static Run FinishedRunWithCard(string id = "aaaaaaaa") =>
        FinishedRun() with
        {
            Id = id,
            Branch = $"run/31-the-agent-steps-{id}",
            Directory = Path.Combine(Path.GetTempPath(), $"kn-discard-{id}"),
            BaseBranch = "main",
            BaseCommit = PretendCommits.Head,
            ItemId = "PVTI_abc123",
            StartedFromStatus = "In progress",
        };

    /// <summary>A coordinator whose only interesting dependency is the store it is given — for
    /// tests of <see cref="RunCoordinator.EndInterruptedRunsAsync"/>, which never launches a step.</summary>
    private static RunCoordinator NewCoordinator(
        IRunStore store,
        IRunStatusReporter? reporter = null,
        IRunEventHub? events = null,
        IWorkspaceProvider? workspaces = null,
        IWorkflowSource? workflows = null,
        IStepCommits? commits = null,
        IPullRequestClient? pullRequests = null,
        IAgentHarnessRegistry? agents = null,
        IAgentModels? agentModels = null,
        IOptionsMonitor<RunOptions>? runOptions = null,
        IBranchClient? branches = null,
        IBoardStatusWriter? board = null,
        IMachinePower? power = null,
        TimeProvider? time = null) =>
        Coordinated(
            store,
            new PretendSteps(PretendSteps.Fine),
            new PretendPersonSteps(),
            new PretendLanding(),
            workspaces ?? new PretendWorkspaces(),
            workflows ?? new DefaultWorkflowSource(),
            reporter,
            events,
            commits,
            pullRequests: pullRequests,
            agents: agents,
            agentModels: agentModels,
            runOptions: runOptions,
            branches: branches,
            board: board,
            power: power,
            time: time);

    /// <summary>
    /// A coordinator with every collaborator supplied, so a test states only the ones it cares
    /// about and the rest are the quiet stand-ins.
    /// </summary>
    private static RunCoordinator Coordinated(
        IRunStore store,
        IAgentStepRunner steps,
        IPersonStepRunner personSteps,
        ILandingStep landing,
        IWorkspaceProvider workspaces,
        IWorkflowSource workflows,
        IRunStatusReporter? reporter = null,
        IRunEventHub? events = null,
        IStepCommits? commits = null,
        IPullRequestClient? pullRequests = null,
        ILogger<RunCoordinator>? logger = null,
        IAgentHarnessRegistry? agents = null,
        IAgentModels? agentModels = null,
        ITaskBriefBuilder? briefs = null,
        IOptionsMonitor<RunOptions>? runOptions = null,
        IBaseMerge? baseMerge = null,
        IBranchClient? branches = null,
        IBoardStatusWriter? board = null,
        IMachinePower? power = null,
        TimeProvider? time = null)
    {
        var stepCommits = commits ?? new PretendCommits();

        return new(
            store,
            workspaces,
            briefs ?? new PretendBriefs(),
            steps,
            personSteps,
            agents ?? new TestAgentRegistry(ScriptedAgent.Saying("")),
            agentModels ?? new PretendAgentModels(PretendAgentModels.Claude),
            landing,
            baseMerge ?? new PretendBaseMerge(),
            pullRequests ?? new PretendPullRequests(),
            branches ?? new PretendBranches(),
            stepCommits,
            new PullRequestWords(stepCommits, NullLogger<PullRequestWords>.Instance),
            reporter ?? new PretendReporter(),
            board ?? new PretendBoardWriter(),
            events ?? new PretendEventHub(),
            workflows ?? new DefaultWorkflowSource(),
            power ?? new PretendMachinePower(),
            runOptions ?? new FixedOptions<RunOptions>(new RunOptions { RunsAtOnce = 5 }),
            time ?? TimeProvider.System,
            logger ?? NullLogger<RunCoordinator>.Instance);
    }

    /// <summary>
    /// Steps that all go fine, with each Review in turn giving the next verdict scripted, and the
    /// last one again once the script runs out.
    /// </summary>
    private static PretendSteps Reviewing(params ReviewVerdict[] verdicts)
    {
        var reviews = 0;

        return new PretendSteps(step => step == "Review"
            ? PretendSteps.Fine(step) with { Verdict = verdicts[Math.Min(reviews++, verdicts.Length - 1)] }
            : PretendSteps.Fine(step));
    }

    /// <summary>
    /// Steps whose first Review raises a flag, then every later Review passes, so a test can watch a
    /// run wait at a decision and then answer it.
    /// </summary>
    private static PretendSteps FlaggingOnce(string category = "scope", string question = "Is this too broad?")
    {
        var raised = false;

        return new PretendSteps(step =>
        {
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
                    Flag = new Flag { Category = category, Question = question },
                };
            }

            return PretendSteps.Fine(step) with { Verdict = ReviewVerdict.Pass };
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

    /// <summary>
    /// Steps that all go fine, with each Check in turn giving the next verdict scripted, and the
    /// last one again once the script runs out. A null script is a check that gave no verdict.
    /// </summary>
    /// <remarks>
    /// A FAIL fails the step the way the step runner does, with a line naming what failed in its
    /// sentence, numbered so a test can tell which Check a sentence came from. The real step runner
    /// reads that line from the check's reply; this one makes it up.
    /// </remarks>
    private static PretendSteps Checking(params CheckVerdict[]? verdicts)
    {
        var checks = 0;

        return new PretendSteps(step =>
        {
            if (step != "Check")
            {
                return PretendSteps.Fine(step);
            }

            checks++;

            if (verdicts is null)
            {
                return new AgentStepResult
                {
                    Succeeded = false,
                    Detail = "The check step failed: the agent did not say whether the check passed.",
                };
            }

            return verdicts[Math.Min(checks - 1, verdicts.Length - 1)] switch
            {
                CheckVerdict.Pass => PretendSteps.Fine(step) with { CheckVerdict = CheckVerdict.Pass },
                CheckVerdict.Blocked => new AgentStepResult
                {
                    Succeeded = false,
                    Detail = $"The check was blocked by something outside the change: check {checks} was blocked.",
                    Commit = "abcdef1234567890",
                    CheckVerdict = CheckVerdict.Blocked,
                },
                _ => new AgentStepResult
                {
                    Succeeded = false,
                    Detail = $"The check step failed: check {checks} fails.",
                    Commit = "abcdef1234567890",
                    CheckVerdict = CheckVerdict.Fail,
                },
            };
        });
    }

    private static StartRunRequest Request() => new()
    {
        Repository = "someone/some-repo",
        CardNumber = 31,
        CardTitle = "The agent steps",
    };

    /// <summary>
    /// Waits for a run to reach a state the test is waiting on, rather than assuming a background
    /// task finished. Throws on timeout, so a run that never settles fails loudly.
    /// </summary>
    private static async Task<Run> WaitUntil(SqliteRunStore store, string id, Func<Run, bool> ready)
    {
        for (var attempt = 0; attempt < 100; attempt++)
        {
            var current = store.Find(id)!;

            if (ready(current))
            {
                return current;
            }

            await Task.Delay(50);
        }

        throw new TimeoutException("The run never settled.");
    }

    /// <summary>The setting a test changes, standing in for the settings file.</summary>
    private static FixedOptions<RunOptions> Limit(int runsAtOnce) =>
        new(new RunOptions { RunsAtOnce = runsAtOnce });

    /// <summary>The silence settings a test chooses, standing in for the settings file.</summary>
    private static FixedOptions<RunOptions> Silence(int note, int stop, int runsAtOnce = 5) =>
        new(new RunOptions
        {
            RunsAtOnce = runsAtOnce,
            SilenceNoteMinutes = note,
            SilenceStopMinutes = stop,
        });

    /// <summary>A coordinator for the queue's tests: its own steps, and the limit of runs the test chose.</summary>
    private static RunCoordinator Limited(
        SqliteRunStore store,
        IAgentStepRunner steps,
        IOptionsMonitor<RunOptions> runOptions,
        IRunStatusReporter? reporter = null,
        IRunEventHub? events = null,
        IWorkflowSource? workflows = null) =>
        Coordinated(
            store, steps, new PretendPersonSteps(), new PretendLanding(), new PretendWorkspaces(),
            workflows ?? new DefaultWorkflowSource(), reporter, events, runOptions: runOptions);

    /// <summary>
    /// Waits for each run to end, then discards it, which also releases its pretend working copy.
    /// </summary>
    private static async Task EndedAndDiscarded(
        RunCoordinator coordinator,
        SqliteRunStore store,
        params string[] ids)
    {
        foreach (var id in ids)
        {
            await WaitUntil(store, id, run => run.State.IsEnded());
            await Discarded(coordinator, id);
        }
    }

    /// <summary>
    /// Discards a run, retrying while the pass that ended it is still unwinding, when Discard
    /// refuses for a moment. With <paramref name="cancel"/>, a run not yet ended is cancelled first.
    /// </summary>
    private static async Task Discarded(RunCoordinator coordinator, string id, bool cancel = false)
    {
        for (var attempt = 0; attempt < 100; attempt++)
        {
            if (await coordinator.DiscardAsync(id) is null or { Succeeded: true })
            {
                return;
            }

            if (cancel)
            {
                await coordinator.CancelAsync(id);
            }

            await Task.Delay(50);
        }

        Assert.Fail($"Run {id} was never discarded.");
    }

    /// <summary>Clears away a run a test is done with, cancelling it first if it has not ended.</summary>
    private static Task Cleared(RunCoordinator coordinator, string id) => Discarded(coordinator, id, cancel: true);

    /// <summary>
    /// Waits until no run holds a slot, then a moment longer: a pass gives its slot up and only then
    /// offers it to the runs waiting, so a test that expects nothing to start has to let that offer
    /// be made before it looks.
    /// </summary>
    private static async Task WaitUntilNoneWorking(RunCoordinator coordinator)
    {
        for (var attempt = 0; attempt < 100; attempt++)
        {
            if (coordinator.Queue().Working == 0)
            {
                await Task.Delay(200);

                return;
            }

            await Task.Delay(50);
        }

        throw new TimeoutException("A run kept its slot.");
    }

    /// <summary>
    /// A run stored as the coordinator leaves one whose Plan ran out of the account's allowance: the
    /// step is interrupted by that event, which is what holds the queue.
    /// </summary>
    private static Run HoldingRun(SqliteRunStore store, string id = "aaaaaaaa")
    {
        StoredRuns.AddWithMoves(store, NewStoredRun(id).Succeeded(0, "Copied the repository and cut a branch.").Starting(1));

        Assert.IsType<MoveResult.Moved>(
            store.Move(id, 1, StepEvent.RunOutOfAllowance, "The account's allowance ran out."));

        return store.Find(id)!;
    }

    /// <summary>What an agent step reports when the account's allowance ran out.</summary>
    private static AgentStepResult RanOutOfAllowance() => new()
    {
        Succeeded = false,
        Detail = "Interrupted because the account's allowance ran out. Nothing is wrong "
            + "with the work; retry the run once the allowance resets.",
        Outcome = AgentOutcome.OutOfAllowance,
    };

    private static RunStep Step(Run run, string name) =>
        run.Steps.Single(step => step.Name == name);

    private static RunStepState State(Run run, string name) => Step(run, name).State;

    /// <summary>A pull request's body from its reviewer section on.</summary>
    private static string ReviewerSectionOf(string body)
    {
        Assert.Contains("## What the reviewer found", body);

        return body[body.IndexOf("## What the reviewer found", StringComparison.Ordinal)..];
    }

    /// <summary>The agent and model the one step called <paramref name="name"/> asked for.</summary>
    private static (string? Agent, string? Model) AskedFor(Run run, string name) =>
        (Step(run, name).Agent, Step(run, name).Model);

    /// <summary>A registry that knows both agents, as the real one does.</summary>
    private static TestAgentRegistry BothAgents() =>
        new(ScriptedAgent.Saying(""), ScriptedAgent.Saying(""));

    /// <summary>Both agents available, each with its configured default.</summary>
    private static PretendAgentModels BothListed() =>
        new(PretendAgentModels.Claude, PretendAgentModels.Opencode);

    /// <summary>A workflow source that answers with a list the test chose.</summary>
    private sealed class ListSource(IReadOnlyList<WorkflowStep> steps) : IWorkflowSource
    {
        public IReadOnlyList<WorkflowStep> Steps() => steps;
    }

    /// <summary>
    /// Steps that are handed the token, so one can give up on a cancelled token the way a real step
    /// runner does.
    /// </summary>
    private sealed class CancellableSteps(Func<string, CancellationToken, AgentStepResult> answer)
        : IAgentStepRunner
    {
        public Task<AgentStepResult> RunAsync(
            Run run,
            int position,
            TaskBrief brief,
            CancellationToken cancellationToken = default,
            CancellationToken stoppingToken = default) =>
            Task.FromResult(answer(run.Steps[position].Name, cancellationToken));

        public Task<string?> RecordCancelAsync(
            Run run, int position, CancellationToken cancellationToken = default) =>
            Task.FromResult<string?>(null);
    }

    /// <summary>
    /// Steps that go fine except one, which waits until its token is cancelled, then takes a moment
    /// to come to rest — the way an agent whose process tree is being killed does.
    /// </summary>
    /// <remarks>
    /// Remembers what a test needs to see the order a cancel keeps: the token it was handed, what
    /// the stored row said while it was still unwinding, whether it had come to rest by the time it
    /// was asked to record the cancel, and what the stored row said at that moment.
    /// </remarks>
    private sealed class WaitingSteps(SqliteRunStore store, string waitAt) : IAgentStepRunner
    {
        /// <summary>The commit a recorded cancel says it wrote.</summary>
        public const string CancelCommit = "cancel1234567890";

        private readonly TaskCompletionSource _waiting = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>Finishes once the waiting step is under way and holding its token.</summary>
        public Task Waiting => _waiting.Task;

        public CancellationToken Handed { get; private set; }

        public RunStepState? StoredWhileUnwinding { get; private set; }

        public bool Rested { get; private set; }

        public bool RestedWhenAskedToRecord { get; private set; }

        public RunStepState? StoredWhenAskedToRecord { get; private set; }

        public ConcurrentQueue<int> CancelledAt { get; } = new();

        public async Task<AgentStepResult> RunAsync(
            Run run,
            int position,
            TaskBrief brief,
            CancellationToken cancellationToken = default,
            CancellationToken stoppingToken = default)
        {
            var step = run.Steps[position].Name;

            if (step != waitAt)
            {
                return PretendSteps.Fine(step);
            }

            Handed = cancellationToken;
            _waiting.TrySetResult();

            try
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);

                return PretendSteps.Fine(step);
            }
            finally
            {
                await Task.Delay(200, CancellationToken.None);

                StoredWhileUnwinding = store.Find(run.Id)?.Steps[position].State;
                Rested = true;
            }
        }

        public Task<string?> RecordCancelAsync(
            Run run, int position, CancellationToken cancellationToken = default)
        {
            RestedWhenAskedToRecord = Rested;
            StoredWhenAskedToRecord = store.Find(run.Id)?.Steps[position].State;
            CancelledAt.Enqueue(position);

            return Task.FromResult<string?>(CancelCommit);
        }
    }

    /// <summary>Steps that go fine, one of which is still recording when the cancel arrives.</summary>
    private sealed class FinishingSteps(string finishAt) : IAgentStepRunner
    {
        private readonly TaskCompletionSource _agentFinished = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task AgentFinished => _agentFinished.Task;

        public bool StoppingCancelled { get; private set; }

        public ConcurrentQueue<int> CancelledAt { get; } = new();

        public async Task<AgentStepResult> RunAsync(
            Run run,
            int position,
            TaskBrief brief,
            CancellationToken cancellationToken = default,
            CancellationToken stoppingToken = default)
        {
            var step = run.Steps[position].Name;

            if (step != finishAt)
            {
                return PretendSteps.Fine(step);
            }

            _agentFinished.TrySetResult();

            try
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }
            catch (OperationCanceledException)
            {
            }

            StoppingCancelled = stoppingToken.IsCancellationRequested;

            return PretendSteps.Fine(step);
        }

        public Task<string?> RecordCancelAsync(
            Run run, int position, CancellationToken cancellationToken = default)
        {
            CancelledAt.Enqueue(position);

            return Task.FromResult<string?>(PretendSteps.CancelCommit);
        }
    }

    /// <summary>
    /// Steps that go fine, except that the first run to reach the named step holds there until the
    /// test releases it, and then reports what the test chose.
    /// </summary>
    /// <remarks>
    /// Only the first run to arrive is held, so a run that starts later passes the same step: a test
    /// can hold one run while another walks past it.
    /// </remarks>
    private sealed class HeldSteps(string holdAt, AgentStepResult? afterRelease = null) : IAgentStepRunner
    {
        private readonly TaskCompletionSource _holding = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private int _arrivals;

        /// <summary>Finishes once the first run to reach the held step is holding there.</summary>
        public Task Holding => _holding.Task;

        /// <summary>Whether the held step is still running: neither released nor cancelled.</summary>
        public bool IsHolding { get; private set; }

        /// <summary>Run while a cancel is being recorded, so a test can hold a cancel open.</summary>
        public Func<Task>? WhenRecordingCancel { get; init; }

        /// <summary>The id of the run every step was run for, in order.</summary>
        public ConcurrentQueue<string> RanFor { get; } = new();

        public void Release() => _released.TrySetResult();

        public async Task<AgentStepResult> RunAsync(
            Run run,
            int position,
            TaskBrief brief,
            CancellationToken cancellationToken = default,
            CancellationToken stoppingToken = default)
        {
            var step = run.Steps[position].Name;

            RanFor.Enqueue(run.Id);

            if (step != holdAt || Interlocked.Increment(ref _arrivals) != 1)
            {
                return PretendSteps.Fine(step);
            }

            IsHolding = true;
            _holding.TrySetResult();

            try
            {
                await _released.Task.WaitAsync(cancellationToken);
            }
            finally
            {
                IsHolding = false;
            }

            return afterRelease ?? PretendSteps.Fine(step);
        }

        public async Task<string?> RecordCancelAsync(
            Run run, int position, CancellationToken cancellationToken = default)
        {
            if (WhenRecordingCancel is { } hold)
            {
                await hold();
            }

            return PretendSteps.CancelCommit;
        }
    }

    /// <summary>
    /// Steps that go fine after a moment, counting how many are under way at once across every run.
    /// </summary>
    private sealed class CountingSteps : IAgentStepRunner
    {
        private int _underWay;

        private int _mostAtOnce;

        /// <summary>The most steps that were ever under way at the same time.</summary>
        public int MostAtOnce => Volatile.Read(ref _mostAtOnce);

        public async Task<AgentStepResult> RunAsync(
            Run run,
            int position,
            TaskBrief brief,
            CancellationToken cancellationToken = default,
            CancellationToken stoppingToken = default)
        {
            var now = Interlocked.Increment(ref _underWay);

            int most;

            while (now > (most = Volatile.Read(ref _mostAtOnce))
                   && Interlocked.CompareExchange(ref _mostAtOnce, now, most) != most)
            {
            }

            try
            {
                // Long enough for runs that wrongly started together to be seen together.
                await Task.Delay(5, cancellationToken);

                return PretendSteps.Fine(run.Steps[position].Name);
            }
            finally
            {
                Interlocked.Decrement(ref _underWay);
            }
        }

        public Task<string?> RecordCancelAsync(
            Run run, int position, CancellationToken cancellationToken = default) =>
            Task.FromResult<string?>(PretendSteps.CancelCommit);
    }

    /// <summary>
    /// Steps that go fine, except that every run reaching the named step holds there until the test
    /// releases them all.
    /// </summary>
    private sealed class GatedSteps(string holdAt) : IAgentStepRunner
    {
        private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private int _arrivals;

        public void Release() => _released.TrySetResult();

        /// <summary>
        /// Waits until this many runs are holding, then a moment longer, so a run that should not have
        /// started has the time to arrive and be counted.
        /// </summary>
        public async Task Arrived(int count)
        {
            for (var attempt = 0; attempt < 100 && Volatile.Read(ref _arrivals) < count; attempt++)
            {
                await Task.Delay(50);
            }

            await Task.Delay(200);
        }

        public async Task<AgentStepResult> RunAsync(
            Run run,
            int position,
            TaskBrief brief,
            CancellationToken cancellationToken = default,
            CancellationToken stoppingToken = default)
        {
            var step = run.Steps[position].Name;

            if (step == holdAt)
            {
                Interlocked.Increment(ref _arrivals);

                await _released.Task.WaitAsync(cancellationToken);
            }

            return PretendSteps.Fine(step);
        }

        public Task<string?> RecordCancelAsync(
            Run run, int position, CancellationToken cancellationToken = default) =>
            Task.FromResult<string?>(PretendSteps.CancelCommit);
    }

    /// <summary>
    /// The store, except that the first update leaving a run as the test describes holds the thread
    /// that made it, after the write, until the test lets it carry on.
    /// </summary>
    /// <remarks>
    /// The write has landed, so everything else sees the run as it now stands while the work that
    /// wrote it is kept from going any further.
    /// </remarks>
    private sealed class PausingStore(IRunStore inner, Func<Run, bool> pauseAfter) : IRunStore
    {
        private readonly TaskCompletionSource _paused = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private readonly ManualResetEventSlim _carryOn = new();

        private int _pauses;

        /// <summary>Finishes once a thread is held after the update.</summary>
        public Task Paused => _paused.Task;

        public void Carry() => _carryOn.Set();

        public Run Add(Run run, bool start = true) => inner.Add(run, start);

        public Run? Find(string id) => inner.Find(id);

        public IReadOnlyList<Run> All() => inner.All();

        public IReadOnlyList<string> Directories() => inner.Directories();

        public Run? Update(string id, Func<Run, Run> change)
        {
            var updated = inner.Update(id, change);

            if (updated is not null && pauseAfter(updated) && Interlocked.Increment(ref _pauses) == 1)
            {
                _paused.TrySetResult();
                _carryOn.Wait(TimeSpan.FromSeconds(10));
            }

            return updated;
        }

        public MoveResult Move(
            string id,
            int at,
            StepEvent @event,
            string? detail = null,
            string? startCommit = null,
            Func<Run, Run>? otherChanges = null) =>
            inner.Move(id, at, @event, detail, startCommit, otherChanges);

        public IReadOnlyList<StepMove> Moves(string id) => inner.Moves(id);

        public bool Remove(string id) => inner.Remove(id);
    }

    /// <summary>The store, counting how often each run's moves are read.</summary>
    private sealed class CountingStore(IRunStore inner) : IRunStore
    {
        private readonly ConcurrentDictionary<string, int> _movesRead = new(StringComparer.OrdinalIgnoreCase);

        public int MovesReadFor(string id) => _movesRead.GetValueOrDefault(id);

        public Run Add(Run run, bool start = true) => inner.Add(run, start);

        public Run? Find(string id) => inner.Find(id);

        public IReadOnlyList<Run> All() => inner.All();

        public IReadOnlyList<string> Directories() => inner.Directories();

        public Run? Update(string id, Func<Run, Run> change) => inner.Update(id, change);

        public MoveResult Move(
            string id,
            int at,
            StepEvent @event,
            string? detail = null,
            string? startCommit = null,
            Func<Run, Run>? otherChanges = null) =>
            inner.Move(id, at, @event, detail, startCommit, otherChanges);

        public IReadOnlyList<StepMove> Moves(string id)
        {
            _movesRead.AddOrUpdate(id, 1, (_, count) => count + 1);

            return inner.Moves(id);
        }

        public bool Remove(string id) => inner.Remove(id);
    }

    /// <summary>The store, except that it refuses one move as if the table did.</summary>
    private sealed class RefusingStore(IRunStore inner, int position, StepEvent refused) : IRunStore
    {
        public Run Add(Run run, bool start = true) => inner.Add(run, start);

        public Run? Find(string id) => inner.Find(id);

        public IReadOnlyList<Run> All() => inner.All();

        public IReadOnlyList<string> Directories() => inner.Directories();

        public Run? Update(string id, Func<Run, Run> change) => inner.Update(id, change);

        public MoveResult Move(
            string id,
            int at,
            StepEvent @event,
            string? detail = null,
            string? startCommit = null,
            Func<Run, Run>? otherChanges = null) =>
            at == position && @event == refused && inner.Find(id) is { } run
                ? new MoveResult.Refused(run, run.Steps[at].State, "Refused by the test.")
                : inner.Move(id, at, @event, detail, startCommit, otherChanges);

        public IReadOnlyList<StepMove> Moves(string id) => inner.Moves(id);

        public bool Remove(string id) => inner.Remove(id);
    }

    /// <summary>A working copy whose making stops the tool, and then honours its token.</summary>
    private sealed class StoppingWorkspaces(Action stop) : IWorkspaceProvider
    {
        private readonly PretendWorkspaces _inner = new();

        public Task<Workspace> CreateAsync(WorkspaceRequest request, CancellationToken cancellationToken = default)
        {
            stop();

            cancellationToken.ThrowIfCancellationRequested();

            return _inner.CreateAsync(request, cancellationToken);
        }

        public Task ReleaseAsync(Workspace workspace, CancellationToken cancellationToken = default) =>
            _inner.ReleaseAsync(workspace, cancellationToken);

        public Task SweepAsync(IReadOnlySet<string> ownedFolders, CancellationToken cancellationToken = default) =>
            _inner.SweepAsync(ownedFolders, cancellationToken);

        public Workspace Rebuild(
            string repository,
            string directory,
            string branch,
            string baseBranch,
            string baseCommit,
            DateTimeOffset createdAt) =>
            _inner.Rebuild(repository, directory, branch, baseBranch, baseCommit, createdAt);
    }

    /// <summary>A sweep the test releases, which records the folders it was told are owned.</summary>
    private sealed class SweepingWorkspaces(bool fails = false) : IWorkspaceProvider
    {
        private readonly PretendWorkspaces _inner = new();

        private readonly TaskCompletionSource _sweeping = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Sweeping => _sweeping.Task;

        public IReadOnlySet<string>? Owned { get; private set; }

        public void Release() => _released.SetResult();

        public Task<Workspace> CreateAsync(WorkspaceRequest request, CancellationToken cancellationToken = default) =>
            _inner.CreateAsync(request, cancellationToken);

        public Task ReleaseAsync(Workspace workspace, CancellationToken cancellationToken = default) =>
            _inner.ReleaseAsync(workspace, cancellationToken);

        public async Task SweepAsync(IReadOnlySet<string> ownedFolders, CancellationToken cancellationToken = default)
        {
            Owned = ownedFolders;
            _sweeping.TrySetResult();

            await _released.Task;

            if (fails)
            {
                throw new IOException("The sweep failed.");
            }
        }

        public Workspace Rebuild(
            string repository,
            string directory,
            string branch,
            string baseBranch,
            string baseCommit,
            DateTimeOffset createdAt) =>
            _inner.Rebuild(repository, directory, branch, baseBranch, baseCommit, createdAt);
    }

    /// <summary>A working copy that is made only once the test releases it.</summary>
    private sealed class HeldWorkspaces : IWorkspaceProvider
    {
        private readonly PretendWorkspaces _inner = new();

        private readonly TaskCompletionSource _creating = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Creating => _creating.Task;

        public CancellationToken Handed { get; private set; }

        public List<Workspace> Released => _inner.Released;

        public void Release() => _released.SetResult();

        public async Task<Workspace> CreateAsync(
            WorkspaceRequest request,
            CancellationToken cancellationToken = default)
        {
            Handed = cancellationToken;
            _creating.TrySetResult();

            await _released.Task;

            return await _inner.CreateAsync(request, cancellationToken);
        }

        public Task ReleaseAsync(Workspace workspace, CancellationToken cancellationToken = default) =>
            _inner.ReleaseAsync(workspace, cancellationToken);

        public Task SweepAsync(IReadOnlySet<string> ownedFolders, CancellationToken cancellationToken = default) =>
            _inner.SweepAsync(ownedFolders, cancellationToken);

        public Workspace Rebuild(
            string repository,
            string directory,
            string branch,
            string baseBranch,
            string baseCommit,
            DateTimeOffset createdAt) =>
            _inner.Rebuild(repository, directory, branch, baseBranch, baseCommit, createdAt);
    }

    /// <summary>
    /// Commit answers that go fine, whose working copy moves on each time it is asked where it
    /// stands, so each recorded starting point can be told apart.
    /// </summary>
    private sealed class CountingCommits : IStepCommits
    {
        private int _heads;

        public Task<string> HeadAsync(string directory, CancellationToken cancellationToken = default) =>
            Task.FromResult($"head-{Interlocked.Increment(ref _heads)}");

        public Task<bool> AnythingChangedAsync(string directory, CancellationToken cancellationToken = default) =>
            Task.FromResult(false);

        public Task<DiffSize> MeasureAsync(
            string directory, string from, string to, CancellationToken cancellationToken = default) =>
            Task.FromResult(DiffSize.Nothing);

        public Task<string> DiffAsync(string directory, string from, CancellationToken cancellationToken = default) =>
            Task.FromResult("");

        public Task<string> FileAsync(
            string directory, string commit, string path, CancellationToken cancellationToken = default) =>
            Task.FromResult("");

        public Task<string> WriteAsync(StepCommitRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(PretendCommits.Head);

        public Task RestoreAsync(string directory, string commit, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task<bool> PushAsync(string directory, string branch, CancellationToken cancellationToken = default) =>
            Task.FromResult(true);
    }

    /// <summary>
    /// Commit answers that go fine until the given read of where the working copy stands, which
    /// stops the tool and then honours its token, as git does when it is killed.
    /// </summary>
    private sealed class HeadsThatStop(int at, Action stop) : IStepCommits
    {
        private int _heads;

        public Task<string> HeadAsync(string directory, CancellationToken cancellationToken = default)
        {
            if (Interlocked.Increment(ref _heads) == at)
            {
                stop();
            }

            cancellationToken.ThrowIfCancellationRequested();

            return Task.FromResult(PretendCommits.Head);
        }

        public Task<bool> AnythingChangedAsync(string directory, CancellationToken cancellationToken = default) =>
            Task.FromResult(false);

        public Task<DiffSize> MeasureAsync(
            string directory, string from, string to, CancellationToken cancellationToken = default) =>
            Task.FromResult(DiffSize.Nothing);

        public Task<string> DiffAsync(string directory, string from, CancellationToken cancellationToken = default) =>
            Task.FromResult("");

        public Task<string> FileAsync(
            string directory, string commit, string path, CancellationToken cancellationToken = default) =>
            Task.FromResult("");

        public Task<string> WriteAsync(StepCommitRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(PretendCommits.Head);

        public Task RestoreAsync(string directory, string commit, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task<bool> PushAsync(string directory, string branch, CancellationToken cancellationToken = default) =>
            Task.FromResult(true);
    }

    /// <summary>Real or pretend commit answers, failing where the test says, as git does when it refuses.</summary>
    private sealed class FailingCommits(IStepCommits inner) : IStepCommits
    {
        public Func<StepCommitRequest, bool>? FailWrite { get; set; }

        public bool FailHead { get; init; }

        public Task<string> HeadAsync(string directory, CancellationToken cancellationToken = default) =>
            FailHead
                ? throw new InvalidOperationException("git could not read HEAD.")
                : inner.HeadAsync(directory, cancellationToken);

        public Task<bool> AnythingChangedAsync(string directory, CancellationToken cancellationToken = default) =>
            inner.AnythingChangedAsync(directory, cancellationToken);

        public Task<DiffSize> MeasureAsync(
            string directory, string from, string to, CancellationToken cancellationToken = default) =>
            inner.MeasureAsync(directory, from, to, cancellationToken);

        public Task<string> DiffAsync(string directory, string from, CancellationToken cancellationToken = default) =>
            inner.DiffAsync(directory, from, cancellationToken);

        public Task<string> FileAsync(
            string directory, string commit, string path, CancellationToken cancellationToken = default) =>
            inner.FileAsync(directory, commit, path, cancellationToken);

        public Task<string> WriteAsync(StepCommitRequest request, CancellationToken cancellationToken = default) =>
            FailWrite?.Invoke(request) == true
                ? throw new InvalidOperationException("git could not commit.")
                : inner.WriteAsync(request, cancellationToken);

        public Task RestoreAsync(string directory, string commit, CancellationToken cancellationToken = default) =>
            inner.RestoreAsync(directory, commit, cancellationToken);

        public Task<bool> PushAsync(string directory, string branch, CancellationToken cancellationToken = default) =>
            inner.PushAsync(directory, branch, cancellationToken);
    }

    /// <summary>Builds the brief after doing what the test asked, which may be to throw.</summary>
    private sealed class ThrowingBriefs(Action before) : ITaskBriefBuilder
    {
        public Task<TaskBrief> BuildAsync(Run run, CancellationToken cancellationToken = default)
        {
            before();

            return Task.FromResult(new TaskBrief { Repository = run.Repository, Title = run.CardTitle });
        }
    }

    /// <summary>Landing that goes wrong the way an unexpected error does.</summary>
    private sealed class ThrowingLanding(string message) : ILandingStep
    {
        public Task<LandingResult> RunAsync(Run run, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException(message);
    }

    /// <summary>A working copy that cannot be made, refused with a sentence.</summary>
    private sealed class RefusingWorkspaces(string sentence) : IWorkspaceProvider
    {
        private readonly PretendWorkspaces _inner = new();

        public Task<Workspace> CreateAsync(WorkspaceRequest request, CancellationToken cancellationToken = default) =>
            throw new WorkspaceException(sentence);

        public Task ReleaseAsync(Workspace workspace, CancellationToken cancellationToken = default) =>
            _inner.ReleaseAsync(workspace, cancellationToken);

        public Task SweepAsync(IReadOnlySet<string> ownedFolders, CancellationToken cancellationToken = default) =>
            _inner.SweepAsync(ownedFolders, cancellationToken);

        public Workspace Rebuild(
            string repository,
            string directory,
            string branch,
            string baseBranch,
            string baseCommit,
            DateTimeOffset createdAt) =>
            _inner.Rebuild(repository, directory, branch, baseBranch, baseCommit, createdAt);
    }

    /// <summary>Landing that is under way when the tool stops, and comes back cancelled.</summary>
    private sealed class StoppingLanding(Action stop) : ILandingStep
    {
        public Task<LandingResult> RunAsync(Run run, CancellationToken cancellationToken = default)
        {
            stop();

            throw new OperationCanceledException();
        }
    }

    /// <summary>A base merge that stops the tool when its trial is asked for.</summary>
    private sealed class StoppingBaseMerge(Action stop) : IBaseMerge
    {
        public Task<IReadOnlyList<string>> TrialAsync(Run run, CancellationToken cancellationToken = default)
        {
            stop();

            throw new OperationCanceledException();
        }

        public Task<IReadOnlyList<string>> StartAsync(Run run, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<string>>([]);

        public Task AbortAsync(string directory, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task CloseAnyAsync(string directory, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public IReadOnlyList<string> MarkersIn(string directory, IReadOnlyList<string> files) => [];
    }

    /// <summary>
    /// Steps that wait at Plan until their token is cancelled, and can publish an event on the
    /// test's word, so a test can make the agent speak or fall quiet.
    /// </summary>
    private sealed class SilentSteps(IRunEventHub events, string silent = "Plan") : IAgentStepRunner
    {
        private readonly TaskCompletionSource _running = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private readonly TaskCompletionSource _broken = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>Finishes once the silent step is under way and waiting on its token.</summary>
        public Task Running => _running.Task;

        /// <summary>Publishes one event as if the agent had spoken again.</summary>
        public void Speak(string runId, int position) =>
            events.Publish(runId, position, silent, new AgentSaid("still here"));

        /// <summary>Makes the silent step throw, as an agent that could not be run does.</summary>
        public void Break() => _broken.TrySetException(new InvalidOperationException("boom"));

        public async Task<AgentStepResult> RunAsync(
            Run run,
            int position,
            TaskBrief brief,
            CancellationToken cancellationToken = default,
            CancellationToken stoppingToken = default)
        {
            var step = run.Steps[position].Name;

            if (step != silent)
            {
                return PretendSteps.Fine(step);
            }

            _running.TrySetResult();

            await _broken.Task.WaitAsync(cancellationToken);

            return PretendSteps.Fine(step);
        }

        public Task<string?> RecordCancelAsync(
            Run run, int position, CancellationToken cancellationToken = default) =>
            Task.FromResult<string?>(PretendSteps.CancelCommit);
    }

    /// <summary>The person's step, answering with what a real one would, so sequencing is the subject.</summary>
    private sealed class PretendPersonSteps : IPersonStepRunner
    {
        public const string Commit = "fedcba9876543210";

        public const string Detail = "The person answered; the run carries on.";

        public ConcurrentQueue<(int Position, string Words)> Answered { get; } = new();

        public Task<PersonStepResult> AnswerAsync(
            Run run,
            int position,
            string words,
            CancellationToken cancellationToken = default)
        {
            Answered.Enqueue((position, words));

            return Task.FromResult(new PersonStepResult
            {
                Succeeded = true,
                Detail = Detail,
                Commit = Commit,
            });
        }
    }

    /// <summary>A person's step runner that seals the answer after doing what the test asked.</summary>
    private sealed class StoppingPersonSteps(Action stop) : IPersonStepRunner
    {
        public Task<PersonStepResult> AnswerAsync(
            Run run,
            int position,
            string words,
            CancellationToken cancellationToken = default)
        {
            stop();

            return Task.FromResult(new PersonStepResult
            {
                Succeeded = true,
                Detail = PretendPersonSteps.Detail,
                Commit = PretendPersonSteps.Commit,
            });
        }
    }

    /// <summary>
    /// A person's step runner that holds its answer open, so a test can make a discard race the
    /// answer holding the run's one-writer slot.
    /// </summary>
    private sealed class HoldingPersonSteps(TaskCompletionSource started, Task release) : IPersonStepRunner
    {
        public async Task<PersonStepResult> AnswerAsync(
            Run run,
            int position,
            string words,
            CancellationToken cancellationToken = default)
        {
            started.TrySetResult();

            await release.WaitAsync(cancellationToken);

            return new PersonStepResult
            {
                Succeeded = true,
                Detail = PretendPersonSteps.Detail,
                Commit = PretendPersonSteps.Commit,
            };
        }
    }

    /// <summary>A person's step runner that fails the way an unexpected error does.</summary>
    private sealed class ExplodingPersonSteps : IPersonStepRunner
    {
        public Task<PersonStepResult> AnswerAsync(
            Run run,
            int position,
            string words,
            CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("The person's step runner failed.");
    }

    /// <summary>
    /// Answers a file read with the words the test scripted, and remembers every commit and path
    /// it was asked for, so a test can tell which steps were read and which were left alone.
    /// </summary>
    private sealed class WordsCommits(Func<string, string, string> words) : IStepCommits
    {
        public List<(string Commit, string Path)> Asked { get; } = [];

        public Task<string> FileAsync(
            string directory,
            string commit,
            string path,
            CancellationToken cancellationToken = default)
        {
            Asked.Add((commit, path));

            return Task.FromResult(words(commit, path));
        }

        public Task<string> HeadAsync(string directory, CancellationToken cancellationToken = default) =>
            Task.FromResult(PretendCommits.Head);

        public Task<bool> AnythingChangedAsync(
            string directory, CancellationToken cancellationToken = default) =>
            Task.FromResult(false);

        public Task<DiffSize> MeasureAsync(
            string directory, string from, string to, CancellationToken cancellationToken = default) =>
            Task.FromResult(DiffSize.Nothing);

        public Task<string> DiffAsync(
            string directory, string from, CancellationToken cancellationToken = default) =>
            Task.FromResult("");

        public Task<string> WriteAsync(
            StepCommitRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(PretendCommits.Head);

        public Task RestoreAsync(
            string directory, string commit, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task<bool> PushAsync(
            string directory, string branch, CancellationToken cancellationToken = default) =>
            Task.FromResult(true);
    }
}
