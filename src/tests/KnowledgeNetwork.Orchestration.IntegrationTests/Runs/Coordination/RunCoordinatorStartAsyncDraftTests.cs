using System.Collections.Concurrent;
using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.GitHub;
using KnowledgeNetwork.Orchestration.Power;
using KnowledgeNetwork.Orchestration.Processes;
using KnowledgeNetwork.Orchestration.Runs.Coordination;
using KnowledgeNetwork.Orchestration.Runs.PullRequestText;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.Runs.StepRunning;
using KnowledgeNetwork.Orchestration.Workspaces;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.IntegrationTests.Runs.Coordination;

public sealed class RunCoordinatorStartAsyncDraftTests : RunCoordinatorTestsBase
{
    /// <summary>
    /// The draft pull request of #144: opened once a step after Prepare has pushed, kept on the run
    /// while it works, and closed if the run then fails.
    /// </summary>
    [Fact]
    public async Task StartAsync_RunWithAnApprove_OpensADraftAndKeepsItWhileItWaits()
    {
        await WithFreshStore(async store =>
        {
            var pullRequests = new PretendPullRequests();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithWorkflows(ApproveList())
                .WithPullRequests(pullRequests)
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForApprove(store, started.Id);

            // Opened as a draft once the plan was pushed, which is before the gate the person is
            // at — and stored on the run, so the board shows it while the run is under way.
            pullRequests.Asked.ShouldNotBeNull();
            pullRequests.Asked.Draft.ShouldBeTrue();
            waiting.PullRequestNumber.ShouldBe(50);
            waiting.PullRequestUrl.ShouldBe("https://github.com/someone/some-repo/pull/50");

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_DraftAlreadyOpen_AdoptsItInsteadOfOpeningAnother()
    {
        // A stop between creating the draft and writing its number down leaves an open pull request
        // the run does not know about; the next attempt finds and adopts it (#194).
        await WithFreshStore(async store =>
        {
            var pullRequests = new PretendPullRequests
            {
                Found = new PullRequest(50, "https://github.com/someone/some-repo/pull/50"),
            };

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithWorkflows(ApproveList())
                .WithPullRequests(pullRequests)
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForApprove(store, started.Id);

            pullRequests.Asked.ShouldBeNull();
            pullRequests.Calls.ShouldNotContain("open");
            pullRequests.Calls.ShouldContain("find");
            waiting.PullRequestNumber.ShouldBe(50);
            waiting.PullRequestUrl.ShouldBe("https://github.com/someone/some-repo/pull/50");

            // An adopted draft keeps the account it was opened with until the next step rebuilds it,
            // so the adoption itself refreshes its body (#194).
            pullRequests.Updated.ShouldNotBeEmpty();

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_DraftAlreadyOpenAndBodyUpdateRefused_StillHoldsItsNumber()
    {
        // The adopted draft's number is saved before its body is asked for, so a GitHub that
        // refuses the body still leaves the run holding a draft it can close (#194).
        await WithFreshStore(async store =>
        {
            var pullRequests = new PretendPullRequests
            {
                Found = new PullRequest(50, "https://github.com/someone/some-repo/pull/50"),
                RefuseUpdate = "GitHub said no.",
            };

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithWorkflows(ApproveList())
                .WithPullRequests(pullRequests)
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForApprove(store, started.Id);

            pullRequests.Calls.Take(2).ShouldBe(["find", "update"]);
            pullRequests.Updated.ShouldBeEmpty();
            waiting.PullRequestNumber.ShouldBe(50);
            waiting.PullRequestUrl.ShouldBe("https://github.com/someone/some-repo/pull/50");

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_LookingForADraftRefused_OpensNoneAndCarriesOn()
    {
        // Opening without looking could make a second draft, so a find that failed opens nothing;
        // the run's own step is not undone, and it carries on to the gate (#194).
        await WithFreshStore(async store =>
        {
            var pullRequests = new PretendPullRequests { RefuseFind = "GitHub said no." };

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithWorkflows(ApproveList())
                .WithPullRequests(pullRequests)
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForApprove(store, started.Id);

            pullRequests.Asked.ShouldBeNull();
            pullRequests.Calls.ShouldNotContain("open");
            waiting.PullRequestNumber.ShouldBeNull();
            waiting.State.ShouldBe(RunState.Idle);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_RunWithAReview_OpensTheDraftAfterItsFirstStep()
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
            workflows: new ListSource(WorkflowStepsBuilder.OfKinds(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Land)));

        // The plan pushes first, so the draft is there before the review begins, not after it ends.
        openBeforeReview.ShouldBeTrue("the draft opened after the review step had run");
        pullRequests.Asked!.Draft.ShouldBeTrue();
        run.State.ShouldBe(RunState.Finished);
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
            workflows: new ListSource(WorkflowStepsBuilder.OfKinds(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Land)));

        run.State.ShouldBe(RunState.Failed);

        // The first step after Prepare wrote no commit, so there is no branch for a draft to point
        // at — and a run that failed early leaves no abandoned draft behind.
        pullRequests.Asked.ShouldBeNull();
        pullRequests.Closed.ShouldBeNull();
    }

    [Fact]
    public async Task StartAsync_FirstPushedStepFailsWithACommit_OpensTheDraftThenClosesItAsFailed()
    {
        var pullRequests = new PretendPullRequests();

        var steps = new PretendSteps(step => step == "Plan"
            ? new AgentStepResult
            {
                Succeeded = false,
                Detail = "The plan step failed: the agent finished without a plan.",
                Commit = "abcdef1234567890",
            }
            : PretendSteps.Fine(step));

        var run = await RunToCompletion(
            steps,
            pullRequests: pullRequests,
            workflows: new ListSource(WorkflowStepsBuilder.OfKinds(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Land)));

        run.State.ShouldBe(RunState.Failed);

        // The ending pushed a commit, so the draft opens first and the failure then closes it.
        pullRequests.Asked.ShouldNotBeNull();
        pullRequests.Closed.ShouldBe(("someone/some-repo", 50));
        RunBlockReader.Read(pullRequests.Updated[^1].Body)!.State.ShouldBe("failed");
    }

    [Fact]
    public async Task StartAsync_FirstStepFailsWithNoCommit_OpensNoDraftAndLogsNoWarning()
    {
        var pullRequests = new PretendPullRequests();
        var factory = new RecordingLoggerFactory();

        var steps = new PretendSteps(step => step == "Plan"
            ? new AgentStepResult
            {
                Succeeded = false,
                Detail = "The plan step could not be run: There is no working copy to run in.",
            }
            : PretendSteps.Fine(step));

        var run = await RunToCompletion(
            steps,
            pullRequests: pullRequests,
            workflows: new ListSource(WorkflowStepsBuilder.OfKinds(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Land)),
            loggerFactory: factory);

        run.State.ShouldBe(RunState.Failed);
        pullRequests.Asked.ShouldBeNull();
        pullRequests.Closed.ShouldBeNull();
        factory.Entries.ShouldNotContain(entry =>
            entry.Level >= LogLevel.Warning
            && entry.Message.Contains("draft pull request", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task StartAsync_DraftOpenRefused_RunCarriesOnAndTriesAgain()
    {
        var pullRequests = new PretendPullRequests { Refuse = "GitHub said no." };

        var run = await RunToCompletion(
            new PretendSteps(PretendSteps.Fine),
            pullRequests: pullRequests,
            workflows: new ListSource(WorkflowStepsBuilder.OfKinds(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Land)),
            discard: false);

        // A GitHub that refused the draft is not a step failure: the run's own work carries on,
        // and each later step tries the draft again. Each attempt finds first, then opens (#194).
        // The writes after the last open are the rebuild of the run block after landing, against the
        // pull request landing reported, then the reviews' one comment (#421), then the rebuild that
        // names the comment's address.
        run.State.ShouldBe(RunState.Finished);

        pullRequests.Calls.ShouldBe([
            "find", "open", "find", "open", "find", "open", "find", "open", "update", "comment", "update",
        ]);
    }

    [Fact]
    public async Task StartAsync_StepsAfterTheDraft_RefreshItsDescription()
    {
        var pullRequests = new PretendPullRequests();

        await RunToCompletion(
            new PretendSteps(PretendSteps.Fine),
            pullRequests: pullRequests,
            workflows: new ListSource(WorkflowStepsBuilder.OfKinds(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Land)));

        // The draft opened after the plan, and each step after it rebuilds the description, then
        // once more after the reviews' comment, to name its address.
        pullRequests.Updated.Count.ShouldBe(5);

        var updated = pullRequests.Updated[0];

        (updated.Repository, updated.Number).ShouldBe(("someone/some-repo", 50));
        updated.Body.ShouldContain("## What the run did", Case.Sensitive);
        updated.Body.ShouldContain("## What the reviewer found", Case.Sensitive);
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
            workflows: new ListSource(WorkflowStepsBuilder.OfKinds(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Review,
                RunStepKind.Edit,
                RunStepKind.Land)));

        run.State.ShouldBe(RunState.Failed);

        // A draft nobody will finish must not be left asking to be reviewed. Closed by the failure,
        // before the cleanup's Discard asked for its state, which would close it otherwise.
        pullRequests.Closed.ShouldBe(("someone/some-repo", 50));
        pullRequests.Calls.First(call => call is "close" or "state").ShouldBe("close");
        Step(run, "Edit").Detail.ShouldNotBeNull().ShouldContain("The draft pull request was closed.", Case.Sensitive);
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
            workflows: new ListSource(WorkflowStepsBuilder.OfKinds(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Land)));

        run.State.ShouldBe(RunState.Failed);

        // The draft nobody will finish is closed, and its account is rebuilt first or alongside.
        pullRequests.Closed.ShouldBe(("someone/some-repo", 50));
        pullRequests.Calls.First(call => call is "close" or "state").ShouldBe("close");
        pullRequests.Updated.ShouldNotBeEmpty();

        var reviewerSection = ReviewerSectionOf(pullRequests.Updated[^1].Body);

        reviewerSection.ShouldContain(sentence, Case.Sensitive);
        reviewerSection.ShouldNotContain("The review step did not run.", Case.Sensitive);
    }

    [Fact]
    public async Task StartAsync_CloseRefusedAfterTheReviewFailed_StillRebuildsTheDescription()
    {
        // A draft GitHub would not close is still the run's account, so it must still say what failed.
        // The open draft also makes the cleanup's Discard keep the run rather than forget it, so this
        // reads what was published before any discard, like the landing-failed test.
        const string sentence = "The review step failed: the reviewer said nothing. Recorded as e8577c5.";

        var pullRequests = new PretendPullRequests { RefuseClose = "GraphQL: Could not close the pull request." };

        var run = await RunToCompletion(
            new PretendSteps(step => step == "Review"
                ? new AgentStepResult { Succeeded = false, Detail = sentence }
                : PretendSteps.Fine(step)),
            pullRequests: pullRequests,
            workflows: new ListSource(WorkflowStepsBuilder.OfKinds(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Land)),
            discard: false);

        run.State.ShouldBe(RunState.Failed);
        pullRequests.Closed.ShouldBeNull();
        pullRequests.Updated.ShouldNotBeEmpty();
        ReviewerSectionOf(pullRequests.Updated[^1].Body).ShouldContain(sentence, Case.Sensitive);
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

        run.State.ShouldBe(RunState.Failed);
        run.Steps.Last(step => step.Name == "Review").State.ShouldBe(RunStepState.Waiting);
        pullRequests.Updated.ShouldNotBeEmpty();
        ReviewerSectionOf(pullRequests.Updated[^1].Body).ShouldNotContain("The review step did not run.", Case.Sensitive);
    }

    [Fact]
    public async Task StartAsync_LandingFailsAfterTheDraftOpened_LeavesTheDraftOpen()
    {
        var pullRequests = new PretendPullRequests();

        var run = await RunToCompletion(
            new PretendSteps(PretendSteps.Fine),
            LandingThatCannotPush(),
            pullRequests: pullRequests,
            workflows: new ListSource(WorkflowStepsBuilder.OfKinds(
                RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Review, RunStepKind.Land)),
            discard: false);

        run.State.ShouldBe(RunState.Failed);

        // The one exception to closing a failed run's draft: landing's own sentence already says
        // what is and is not published, and the draft is where the run's work can be looked at. It
        // is Discard, not the failure, that later closes it.
        pullRequests.Closed.ShouldBeNull();
    }

    [Fact]
    public async Task StartAsync_LandingFailsAfterTheDraftOpened_RebuildsTheDescriptionAsFailed()
    {
        var pullRequests = new PretendPullRequests();

        var run = await RunToCompletion(
            new PretendSteps(PretendSteps.Fine),
            LandingThatCannotPush(),
            pullRequests: pullRequests,
            workflows: new ListSource(WorkflowStepsBuilder.OfKinds(
                RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Review, RunStepKind.Land)),
            discard: false);

        run.State.ShouldBe(RunState.Failed);

        // Landing's own sentence already says what is and is not published, but the block still has
        // to say the run failed.
        pullRequests.Updated.ShouldNotBeEmpty();
        RunBlockReader.Read(pullRequests.Updated[^1].Body)!.State.ShouldBe("failed");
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

            coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithWorkflows(new ListSource(WorkflowStepsBuilder.OfKinds(
                    RunStepKind.Prepare,
                    RunStepKind.Plan,
                    RunStepKind.Review,
                    RunStepKind.Edit,
                    RunStepKind.Land)))
                .WithPullRequests(pullRequests)
                .Build();

            var started = await coordinator.StartAsync(Request());

            (await WaitForEnd(store, started.Id)).State.ShouldBe(RunState.Failed);

            pullRequests.Updated.ShouldNotBeEmpty();
            updatedWhileStopping.ShouldBeFalse();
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

            coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithWorkflows(new ListSource(WorkflowStepsBuilder.OfKinds(
                    RunStepKind.Prepare,
                    RunStepKind.Plan,
                    RunStepKind.Review,
                    RunStepKind.Edit,
                    RunStepKind.Land)))
                .WithPullRequests(pullRequests)
                .Build();

            var started = await coordinator.StartAsync(Request());

            var stopped = await WaitForEnd(store, started.Id);

            stopped.State.ShouldBe(RunState.Interrupted);

            // A close attempted now could only be cancelled on the way to GitHub and recorded as a
            // close that failed, so the run says the draft was left open instead.
            Step(stopped, "Edit").Detail.ShouldNotBeNull().ShouldContain("The application stopped before the step finished.", Case.Sensitive);
            Step(stopped, "Edit").Detail.ShouldNotBeNull().ShouldContain("Its draft pull request was left open.", Case.Sensitive);

            // GitHub was never asked to close it.
            pullRequests.Calls.ShouldNotContain("close");
            pullRequests.Closed.ShouldBeNull();
        });
    }

    [Fact]
    public async Task StartAsync_RunWithNoReviewOrApprove_OpensTheDraftAfterItsFirstStepAndFinishesTheRun()
    {
        var pullRequests = new PretendPullRequests();

        var run = await RunToCompletion(
            new PretendSteps(PretendSteps.Fine), pullRequests: pullRequests, workflows: NoBlockList());

        // A run whose list has neither kind opens its draft once the plan has pushed.
        pullRequests.Asked.ShouldNotBeNull();
        pullRequests.Asked.Draft.ShouldBeTrue();
        run.PullRequestNumber.ShouldBe(50);
        run.State.ShouldBe(RunState.Finished);
        pullRequests.Updated.ShouldNotBeEmpty();

        // Land is a stand-in here, so its own mark-ready is proved by LandingStepTests.
    }

    /// <summary>Landing that fails to push what the run built.</summary>
    private static PretendLanding LandingThatCannotPush() => new(new LandingResult
    {
        Succeeded = false,
        Detail = "The branch could not be pushed to GitHub, so nothing was published.",
    });

    /// <summary>A pull request's body from its reviewer section on.</summary>
    private static string ReviewerSectionOf(string body)
    {
        body.ShouldContain("## What the reviewer found", Case.Sensitive);

        return body[body.IndexOf("## What the reviewer found", StringComparison.Ordinal)..];
    }
}
