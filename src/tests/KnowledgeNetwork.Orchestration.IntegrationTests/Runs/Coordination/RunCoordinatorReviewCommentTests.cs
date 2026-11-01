using KnowledgeNetwork.Orchestration.Runs.LiveUpdates;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.Runs.StepRunning;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.IntegrationTests.Runs.Coordination;

public sealed class RunCoordinatorReviewCommentTests : RunCoordinatorTestsBase
{
    [Fact]
    public async Task StartAsync_ARunWithABlock_PostsOneCommentWithARowPerFinding()
    {
        var pullRequests = new PretendPullRequests();

        var run = await RunToCompletion(
            FindingsAndAFailingCheck(),
            pullRequests: pullRequests,
            discard: false);

        run.State.ShouldBe(RunState.Finished);

        pullRequests.Posted.ShouldHaveSingleItem();

        var (repository, number, body) = pullRequests.Posted[0];

        repository.ShouldBe("someone/some-repo");
        number.ShouldBe(50);
        body.ShouldContain("## Reviews", Case.Sensitive);
        body.ShouldContain("### Who reviewed", Case.Sensitive);
        body.ShouldContain("| C0-1 · must fix |", Case.Sensitive);
        body.ShouldContain("| R0-2 · optional |", Case.Sensitive);
        body.ShouldContain("## The words", Case.Sensitive);

        run.ReviewComment.ShouldNotBeNull();
        run.ReviewComment!.State.ShouldBe(ReviewCommentState.Posted);
        run.ReviewComment!.Url.ShouldNotBeNull().ShouldContain("issuecomment", Case.Sensitive);

        // A comment, never a review, an approval or a request for changes.
        pullRequests.Calls.ShouldNotContain("review");
        pullRequests.Calls.ShouldNotContain("approve");
    }

    [Fact]
    public async Task StartAsync_AFailedRun_PostsNothing()
    {
        var pullRequests = new PretendPullRequests();

        var run = await RunToCompletion(
            new PretendSteps(step => step == "Edit"
                ? new AgentStepResult
                {
                    Succeeded = false,
                    Detail = "The edit step failed: the agent changed no files.",
                }
                : PretendSteps.Fine(step)),
            pullRequests: pullRequests,
            discard: false);

        run.State.ShouldBe(RunState.Failed);
        pullRequests.Posted.ShouldBeEmpty();
        run.ReviewComment.ShouldBeNull();
    }

    [Fact]
    public async Task StartAsync_ACancelledRun_PostsNothing()
    {
        await WithFreshStore(async store =>
        {
            var pullRequests = new PretendPullRequests();
            var steps = new WaitingSteps(store, "Edit");

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithPullRequests(pullRequests)
                .Build();

            var started = await coordinator.StartAsync(Request());

            await steps.Waiting.WaitAsync(TestWaits.StuckAfter);

            (await coordinator.CancelAsync(started.Id))!.Succeeded.ShouldBeTrue();

            var cancelled = await WaitForEnd(store, started.Id);

            cancelled.State.ShouldBe(RunState.Cancelled);
            cancelled.ReviewComment.ShouldBeNull();
            pullRequests.Calls.ShouldNotContain("comment");
            pullRequests.Posted.ShouldBeEmpty();

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_ARunLandToldThereWasNothingToPublish_PostsNothing()
    {
        var pullRequests = new PretendPullRequests();
        var landing = new PretendLanding(new LandingResult
        {
            Succeeded = true,
            Detail =
                "The draft pull request was closed, because the run ended with the code exactly as it "
                + "started. There is nothing for anyone to review. The branch stays on GitHub as the record.",
        });

        var run = await RunToCompletion(
            FindingsAndAFailingCheck(),
            landing: landing,
            pullRequests: pullRequests,
            discard: false);

        run.State.ShouldBe(RunState.Finished);
        run.PullRequestNumber.ShouldBeNull();
        run.ReviewComment.ShouldBeNull();
        pullRequests.Calls.ShouldNotContain("comment");
        pullRequests.Posted.ShouldBeEmpty();
    }

    [Fact]
    public async Task RetryAsync_AfterTheCommentPosted_PostsNoSecondComment()
    {
        await WithFreshStore(async store =>
        {
            var order = new List<string>();
            var pullRequests = new PretendPullRequests
            {
                WhenUpdated = () =>
                {
                    order.Add("update");

                    return Task.CompletedTask;
                },
                WhenPosting = () =>
                {
                    order.Add("comment");

                    return Task.CompletedTask;
                },
            };

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(FindingsAndAFailingCheck())
                .WithPullRequests(pullRequests)
                .Build();

            var started = await coordinator.StartAsync(Request());
            var run = await WaitForEnd(store, started.Id);

            run.State.ShouldBe(RunState.Finished);
            pullRequests.Posted.ShouldHaveSingleItem();
            run.ReviewComment!.State.ShouldBe(ReviewCommentState.Posted);

            // The comment comes after the description it points at, and the description is written
            // once more after it to name the comment's address.
            order.IndexOf("update").ShouldBeLessThan(order.IndexOf("comment"));
            order.LastIndexOf("update").ShouldBeGreaterThan(order.IndexOf("comment"));

            var retried = await coordinator.RetryAsync(started.Id);

            retried.ShouldNotBeNull();
            retried!.Succeeded.ShouldBeFalse();
            pullRequests.Posted.ShouldHaveSingleItem();
            pullRequests.Calls.Count(call => call == "comment").ShouldBe(1);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task RetryAsync_AfterTheCommentFailed_PostsNoSecondComment()
    {
        await WithFreshStore(async store =>
        {
            var pullRequests = new PretendPullRequests { RefuseComment = "GitHub said no." };

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(FindingsAndAFailingCheck())
                .WithPullRequests(pullRequests)
                .Build();

            var started = await coordinator.StartAsync(Request());
            var run = await WaitForEnd(store, started.Id);

            run.State.ShouldBe(RunState.Finished);
            run.ReviewComment!.State.ShouldBe(ReviewCommentState.Failed);
            pullRequests.Posted.ShouldBeEmpty();

            var retried = await coordinator.RetryAsync(started.Id);

            retried.ShouldNotBeNull();
            retried!.Succeeded.ShouldBeFalse();
            pullRequests.Calls.Count(call => call == "comment").ShouldBe(1);
            store.Find(started.Id)!.ReviewComment!.State.ShouldBe(ReviewCommentState.Failed);

            await Cleared(coordinator, started.Id);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StartAsync_ARunWhoseCommentPostedOrWasRefused_LeavesItsLastDescriptionPointingOrQuoting(
        bool refused)
    {
        // Proves the Land finish writes the description in the right order around the post and the
        // board's report: the last write is made before the board is told the pull request opened.
        var pullRequests = new PretendPullRequests { RefuseComment = refused ? "GitHub said no." : null };
        List<(string Repository, int Number, string Body)>? writtenWhenTold = null;

        var reporter = new PretendReporter
        {
            WhenTold = moment =>
            {
                if (moment == RunMoment.PullRequestOpened)
                {
                    writtenWhenTold = [.. pullRequests.Updated];
                }

                return Task.CompletedTask;
            },
        };

        var run = await RunToCompletion(
            FindingsAndAFailingCheck(),
            reporter: reporter,
            pullRequests: pullRequests,
            discard: false);

        run.State.ShouldBe(RunState.Finished);
        var told = writtenWhenTold.ShouldNotBeNull();
        pullRequests.Updated.Count.ShouldBe(told.Count);

        var last = told[^1].Body;

        if (refused)
        {
            run.ReviewComment!.State.ShouldBe(ReviewCommentState.Failed);
            last.ShouldNotContain("[the review comment](", Case.Sensitive);
            last.ShouldNotContain("A long comment goes on in the comments after it.", Case.Sensitive);

            // Still quotes as before: the pretend commits read every words file back empty, so the
            // quote is the sentence saying the words could not be read back.
            last.ShouldContain("its words could not be read back from its commit.", Case.Sensitive);
        }
        else
        {
            run.ReviewComment!.State.ShouldBe(ReviewCommentState.Posted);
            last.ShouldContain($"[the review comment]({run.ReviewComment.Url})", Case.Sensitive);
            last.ShouldContain("A long comment goes on in the comments after it.", Case.Sensitive);
        }
    }

    [Theory]
    [InlineData(ReviewCommentState.Posted, 2)]
    [InlineData(ReviewCommentState.Failed, 2)]
    public async Task RetryAsync_ALandRunAgainWithARecord_PostsNoSecondComment(ReviewCommentState state, int writes)
    {
        await WithFreshStore(async store =>
        {
            using var folder = WorkingCopy();

            var run = RunBuilder.InTheReviewBlock()
                .InDirectory(folder.Path)
                .OnBranch("run/31-the-agent-steps-0badcafe")
                .CutFrom("main", PretendCommits.Head)
                .OpeningPullRequest(50)
                .Build();

            for (var at = 0; at < run.Steps.Count - 1; at++)
            {
                run = run.Succeeded(at, "Done.");
            }

            run = run
                .Failed(run.Steps.Count - 1, "The work could not be published: GitHub refused.")
                .WithStep(run.Steps.Count - 1, step => step with { StartCommit = PretendCommits.Head })
                with
                {
                    ReviewComment = state == ReviewCommentState.Posted
                        ? ReviewComment.Posted("https://github.com/someone/some-repo/pull/50#issuecomment-1")
                        : ReviewComment.Failed("GitHub said no."),
                };

            StoredRuns.AddWithMoves(store, run);

            var landing = new PretendLanding();
            var pullRequests = new PretendPullRequests();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(FindingsAndAFailingCheck())
                .WithLanding(landing)
                .WithCommits(new PretendCommits())
                .WithPullRequests(pullRequests)
                .Build();

            var retried = (await coordinator.RetryAsync(run.Id))!;

            retried.Succeeded.ShouldBeTrue(retried.Detail);

            var ended = await WaitForEnd(store, run.Id);

            ended.State.ShouldBe(RunState.Finished);
            landing.WasAsked.ShouldBeTrue();
            pullRequests.Calls.ShouldNotContain("comment");
            pullRequests.Posted.ShouldBeEmpty();
            ended.ReviewComment!.State.ShouldBe(state);

            // The same writes whatever the record says: a record that is already there costs no
            // extra description, and the last one points at the comment only when it was posted.
            pullRequests.Updated.Count.ShouldBe(writes);

            if (state == ReviewCommentState.Posted)
            {
                var last = pullRequests.Updated[^1].Body;
                last.ShouldContain(
                    "[the review comment](https://github.com/someone/some-repo/pull/50#issuecomment-1)",
                    Case.Sensitive);
                last.ShouldContain("A long comment goes on in the comments after it.", Case.Sensitive);
            }
            else
            {
                pullRequests.Updated[^1].Body.ShouldNotContain("[the review comment](", Case.Sensitive);
            }

            await Cleared(coordinator, run.Id);
        });
    }

    [Fact]
    public async Task StartAsync_ARunWithNoReviewBlock_PostsNothing()
    {
        var pullRequests = new PretendPullRequests();

        var run = await RunToCompletion(
            new PretendSteps(PretendSteps.Fine),
            pullRequests: pullRequests,
            workflows: NoBlockList(),
            discard: false);

        run.State.ShouldBe(RunState.Finished);
        pullRequests.Posted.ShouldBeEmpty();
        run.ReviewComment.ShouldBeNull();
    }

    /// <summary>A folder that only looks like a working copy, for a test that never goes back with real git.</summary>
    private static TempFolder WorkingCopy()
    {
        var folder = new TempFolder("kn-comment-");
        File.WriteAllText(Path.Combine(folder.Path, ".git"), "gitdir: pretend");

        return folder;
    }

    /// <summary>
    /// A Check that fails once and passes next, a Fix, and a Review that reports a finding: two
    /// rows in the ledger, the Check's failure included.
    /// </summary>
    private static PretendSteps FindingsAndAFailingCheck()
    {
        var checks = 0;

        return new PretendSteps((run, position) =>
        {
            var name = run.Steps[position].Name;

            if (name == "Check")
            {
                checks++;

                return checks == 1
                    ? new AgentStepResult
                    {
                        Succeeded = false,
                        Detail = "The check step failed: one test fails.",
                        Commit = "checkcommit",
                        CheckVerdict = CheckVerdict.Fail,
                        Findings = new StepFindings
                        {
                            Reports =
                            [
                                new FindingReport
                                {
                                    Bucket = FindingBucket.MustFix,
                                    What = "The test for the change fails.",
                                    Failure = "TheTestForTheChange",
                                    File = "src/Code.cs",
                                    Line = 4,
                                },
                            ],
                        },
                    }
                    : PretendSteps.Fine(name) with
                    {
                        CheckVerdict = CheckVerdict.Pass,
                        Findings = new StepFindings(),
                    };
            }

            if (name == "Review")
            {
                return PretendSteps.Fine(name) with
                {
                    Verdict = ReviewVerdict.Pass,
                    Findings = new StepFindings
                    {
                        Reports =
                        [
                            new FindingReport
                            {
                                Bucket = FindingBucket.Optional,
                                What = "The code does not explain itself.",
                                File = "src/Code.cs",
                                Line = 8,
                            },
                        ],
                    },
                };
            }

            return PretendSteps.Fine(name);
        });
    }
}
