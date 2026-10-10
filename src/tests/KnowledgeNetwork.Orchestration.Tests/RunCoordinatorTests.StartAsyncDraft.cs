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

            Assert.Null(pullRequests.Asked);
            Assert.DoesNotContain("open", pullRequests.Calls);
            Assert.Contains("find", pullRequests.Calls);
            Assert.Equal(50, waiting.PullRequestNumber);
            Assert.Equal("https://github.com/someone/some-repo/pull/50", waiting.PullRequestUrl);

            // An adopted draft keeps the account it was opened with until the next step rebuilds it,
            // so the adoption itself refreshes its body (#194).
            Assert.NotEmpty(pullRequests.Updated);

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

            Assert.Equal(["find", "update"], pullRequests.Calls.Take(2));
            Assert.Empty(pullRequests.Updated);
            Assert.Equal(50, waiting.PullRequestNumber);
            Assert.Equal("https://github.com/someone/some-repo/pull/50", waiting.PullRequestUrl);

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

            Assert.Null(pullRequests.Asked);
            Assert.DoesNotContain("open", pullRequests.Calls);
            Assert.Null(waiting.PullRequestNumber);
            Assert.Equal(RunState.Idle, waiting.State);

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
        // and the step after the boundary tries the draft again. Each attempt finds first, then
        // opens (#194). The last write is the rebuild of the run block after landing, against the
        // pull request landing reported.
        Assert.Equal(RunState.Finished, run.State);

        await Eventually(() => pullRequests.Calls.Count >= 5);

        Assert.Equal(["find", "open", "find", "open", "update"], pullRequests.Calls);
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
        // one rebuild carries it — and landing rebuilds once more, from the finished run.
        Assert.Equal(2, pullRequests.Updated.Count);

        var updated = pullRequests.Updated[0];

        Assert.Equal(("someone/some-repo", 50), (updated.Repository, updated.Number));
        Assert.Contains("## What the run did", updated.Body);
        Assert.Contains("## What the reviewer found", updated.Body);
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
        // did before #144: the coordinator opens nothing on its own. Its one body write is the
        // rebuild after landing, against the pull request landing reported.
        Assert.Null(pullRequests.Asked);
        Assert.Single(pullRequests.Updated);
    }

    /// <summary>A pull request's body from its reviewer section on.</summary>
    private static string ReviewerSectionOf(string body)
    {
        Assert.Contains("## What the reviewer found", body);

        return body[body.IndexOf("## What the reviewer found", StringComparison.Ordinal)..];
    }
}
