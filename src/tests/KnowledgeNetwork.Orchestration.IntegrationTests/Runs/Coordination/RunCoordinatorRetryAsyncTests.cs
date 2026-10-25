using System.Collections.Concurrent;
using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.GitHub;
using KnowledgeNetwork.Orchestration.Power;
using KnowledgeNetwork.Orchestration.Processes;
using KnowledgeNetwork.Orchestration.Runs.BranchRecord;
using KnowledgeNetwork.Orchestration.Runs.Coordination;
using KnowledgeNetwork.Orchestration.Runs.LiveUpdates;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.Runs.StepRunning;
using KnowledgeNetwork.Orchestration.Workspaces;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.IntegrationTests.Runs.Coordination;

public sealed class RunCoordinatorRetryAsyncTests : RunCoordinatorTestsBase
{
    [Fact]
    public async Task RetryAsync_PausedRun_Refuses()
    {
        // A paused run has not ended, so Retry must not reopen its draft: only Resume leaves Paused.
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(FlaggingOnce())
                .Build();

            var paused = await PausedAtADecide(coordinator, store);
            var before = store.Moves(paused.Id).Count;

            var result = await coordinator.RetryAsync(paused.Id);

            result.ShouldNotBeNull();
            result.Succeeded.ShouldBeFalse();
            result.Detail.ShouldContain("has not ended", Case.Sensitive);
            store.Moves(paused.Id).Count.ShouldBe(before);
            store.Find(paused.Id)!.State.ShouldBe(RunState.Paused);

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

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithPullRequests(pullRequests)
                .Build();

            var (id, decideAt) = await PausedCancelledAndRetried(coordinator, store);
            var run = store.Find(id)!;

            run.State.ShouldBe(RunState.Idle);
            run.Steps[decideAt].State.ShouldBe(RunStepState.Waiting);
            run.Steps[decideAt].Attempt.ShouldBe(2);
            run.Steps[decideAt].StartedAt.ShouldNotBeNull();
            run.Steps[decideAt].Detail.ShouldBe("scope: Is this too broad?");
            Tuples(store.Moves(id)).Where(move => move.PositionWhenWritten == decideAt).ShouldBe([
                    (decideAt, RunStepState.Waiting, StepEvent.Pause, RunStepState.Paused),
                    (decideAt, RunStepState.Paused, StepEvent.Cancel, RunStepState.Cancelled),
                    (decideAt, RunStepState.Cancelled, StepEvent.Retry, RunStepState.Waiting),
                ]);
            pullRequests.Reopened.ShouldBe(("someone/some-repo", 50));
            steps.Ran.ToArray().ShouldBe(["Plan", "Edit", "Check", "Review"]);

            await Cleared(coordinator, id);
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

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithCommits(repository.Commits)
                .Build();

            var result = await coordinator.RetryAsync(run.Id);

            result.ShouldNotBeNull();
            result.Succeeded.ShouldBeTrue();

            var ended = await WaitForEnd(store, run.Id);

            ended.State.ShouldBe(RunState.Finished);

            // Edit ran again, as its second attempt.
            Step(store.Find(run.Id)!, "Edit").Attempt.ShouldBe(2);
            steps.RanAt.ShouldContain(2);

            // The branch reads starting point → failed commit → Retry commit, whose tree equals the
            // starting point's, and the old tip is an ancestor of the new one.
            var retry = await RevAsync(repository, "HEAD");

            (await RevAsync(repository, $"{retry}^")).ShouldBe(failed);
            (await RevAsync(repository, $"{retry}^{{tree}}")).ShouldBe(await RevAsync(repository, $"{start}^{{tree}}"));
            (await repository.Git.TryRunAsync(
                repository.Path, ["merge-base", "--is-ancestor", failed, "HEAD"])).Succeeded.ShouldBeTrue();

            // The files on disk match the starting point.
            File.Exists(Path.Combine(repository.Path, "src", "Reader.cs")).ShouldBeFalse();
            (await File.ReadAllTextAsync(Path.Combine(repository.Path, "README.md"))).ShouldBe("start\n");

            // The move is Failed → Running and records the Retry commit.
            var move = store.Moves(run.Id).Single(one => one.Event == StepEvent.Retry);

            (move.PositionWhenWritten, move.FromState, move.Event, move.ToState).ShouldBe((2, RunStepState.Failed, StepEvent.Retry, RunStepState.Running));
            move.BranchCommit.ShouldBe(retry);

            await coordinator.DiscardAsync(run.Id);
        });
    }

    [NeedsGitFact]
    public async Task RetryAsync_EveryPlaceTaken_StartsAnyway()
    {
        // A retry of an ended run starts even when every place is taken, so for a while more runs
        // hold places than the limit allows (#505).
        using var repository = await TempRepository.NewAsync();

        var start = await RevAsync(repository, "HEAD");
        var failed = await FailedCommitAsync(repository);
        var run = FailedEdit(repository, start, failed);

        await WithFreshStore(async store =>
        {
            StoredRuns.AddWithMoves(store, run);

            var steps = new HeldSteps("Edit") { EveryArrival = true };

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithCommits(repository.Commits)
                .WithRunOptions(Limit(1))
                .Build();

            // A second run starts and holds the one place, held at its Edit.
            var second = await coordinator.StartAsync(Request());
            await steps.Holding.WaitAsync(TestWaits.StuckAfter);

            // The failed run's retry starts anyway, and its Edit is held too.
            (await coordinator.RetryAsync(run.Id))!.Succeeded.ShouldBeTrue();

            // Its background work really began, not just its stored state: the retry resumes at Edit.
            await steps.RanForRun(run.Id);

            coordinator.Queue().Working.ShouldBe(2);

            // With both places taken, a third run waits.
            var third = await coordinator.StartAsync(Request());
            third.State.ShouldBe(RunState.Queued);

            steps.Release();

            await Cleared(coordinator, run.Id);
            await Cleared(coordinator, second.Id);
            await Cleared(coordinator, third.Id);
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

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithCommits(repository.Commits)
                .Build();

            (await coordinator.RetryAsync(run.Id))!.Succeeded.ShouldBeTrue();

            var ended = await WaitForEnd(store, run.Id);

            ended.State.ShouldBe(RunState.Finished);

            (await SubjectOfAsync(repository, "HEAD")).ShouldBe("Retry edit #31 — The agent steps — attempt 2");

            var leftTrailers = await TrailersOfAsync(repository, "HEAD^");

            leftTrailers["Step"].ShouldBe("edit");
            leftTrailers["Step-Id"].ShouldBe("3");
            leftTrailers["Outcome"].ShouldBe("interrupted");
            leftTrailers["Attempt"].ShouldBe("1");
            leftTrailers["Cause"].ShouldBe("card");

            var retryTrailers = await TrailersOfAsync(repository, "HEAD");

            retryTrailers["Attempt"].ShouldBe("2");
            retryTrailers["Step-Id"].ShouldBe("3");
            retryTrailers["Cause"].ShouldBe("person");
            retryTrailers["Step-Base"].ShouldBe(start);

            (await SubjectOfAsync(repository, "HEAD^")).ShouldBe("Left behind by edit #31 — The agent steps — attempt 1");

            await coordinator.DiscardAsync(run.Id);
        });
    }

    [NeedsGitFact]
    public async Task RetryAsync_LeftBehindCommitRefusedByGit_RefusesTheRetryAndKeepsWhatWasLeft()
    {
        // A commit that could not be written must stop the retry before the go-back resets the
        // working copy over what the ended attempt left.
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

            await repository.WriteAsync("src/Left.cs", "unfinished\n");

            var commits = new FailingCommits(repository.Commits)
            {
                FailWrite = request => request.Subject.StartsWith("Left behind", StringComparison.Ordinal),
            };

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithCommits(commits)
                .Build();

            var head = await RevAsync(repository, "HEAD");
            var before = store.Moves(run.Id).Count;

            var refused = await coordinator.RetryAsync(run.Id);

            refused!.Succeeded.ShouldBeFalse();
            refused.Detail.ShouldContain("could not be committed", Case.Sensitive);
            store.Moves(run.Id).Count.ShouldBe(before);
            (await RevAsync(repository, "HEAD")).ShouldBe(head);
            File.Exists(Path.Combine(repository.Path, "src", "Left.cs")).ShouldBeTrue();
            (await repository.Commits.AnythingChangedAsync(repository.Path)).ShouldBeTrue();

            await coordinator.DiscardAsync(run.Id);
        });
    }

    [NeedsGitFact]
    public async Task RetryAsync_SecondReviewerStoppedWithItsPartnersWordsMoved_CommitsWhatItLeftWithoutThem()
    {
        // The tool stopped while the second reviewer ran: its partner's words file was moved out of the
        // working copy and the record rebuilt without the partner's ending. What the attempt left is
        // committed, and neither of those is part of it.
        using var repository = await TempRepository.NewAsync();

        var steps = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                StepBuilder.Review().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Reviews),
                StepBuilder.Review().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Reviews)
                    .InsertedBy(RunStepOrigin.ReviewLoop, 1).AsReviewer(ReviewerRole.Second),
                StepBuilder.Land())
            .Build()
            .Steps;

        var run = TempRun(repository) with { Steps = steps };
        var words = StepFiles.PathOf(run, run.Steps[3].Id, run.Steps[3]);
        var record = RunRecordFile.RelativePathOf(run);

        await repository.WriteAsync(words, "the partner's words\n");
        await repository.WriteAsync(record, "the whole page\n");
        await repository.Commits.WriteAsync(new StepCommitRequest
        {
            Directory = repository.Path,
            Subject = "Review #31",
            StageEverything = true,
        });

        var start = await RevAsync(repository, "HEAD");

        run = (run with { BaseCommit = start })
            .Succeeded(0, "Copied the repository and cut a branch.")
            .Succeeded(1, "Wrote a plan.")
            .Succeeded(2, "Made the change.")
            .Succeeded(3, "Reviewed the change: PASS.")
            .Interrupted(4, "The tool was stopped before this step finished.")
            .WithStep(4, step => step with { StartedAt = DateTimeOffset.UtcNow, StartCommit = start });

        await WithFreshStore(async store =>
        {
            StoredRuns.AddWithMoves(store, run);

            // What the stop left: the words file moved away, the page without the ending, and a file
            // the reviewer was writing.
            File.Delete(GitPaths.OnDisk(repository.Path, words));
            await repository.WriteAsync(record, "the page without the partner's ending\n");
            await repository.WriteAsync("src/Left.cs", "unfinished\n");

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithCommits(repository.Commits)
                .Build();

            (await coordinator.RetryAsync(run.Id))!.Succeeded.ShouldBeTrue();

            (await SubjectOfAsync(repository, "HEAD^")).ShouldBe("Left behind by review #31 — The agent steps — attempt 1");

            var left = await repository.Git.RunAsync(
                repository.Path, ["show", "--name-status", "--format=", "HEAD^"]);

            left.StandardOutput.ShouldContain("src/Left.cs", Case.Sensitive);
            left.StandardOutput.ShouldNotContain(".kncode", Case.Sensitive);

            await Cleared(coordinator, run.Id);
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

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithCommits(repository.Commits)
                .Build();

            (await coordinator.RetryAsync(run.Id))!.Succeeded.ShouldBeTrue();

            var ended = await WaitForEnd(store, run.Id);

            ended.State.ShouldBe(RunState.Finished);

            steps.RanAt.ShouldContain(4);
            steps.RanAt.ShouldNotContain(2);
            Step(store.Find(run.Id)!, "Check").Attempt.ShouldBe(2);

            await coordinator.DiscardAsync(run.Id);
        });
    }

    [NeedsGitFact]
    public async Task RetryAsync_FailedFixTheReviewLoopAdded_KeepsItsOriginAndRound()
    {
        // A retried run counts its loop exactly as one that never stopped.
        using var repository = await TempRepository.NewAsync();

        var start = await RevAsync(repository, "HEAD");
        var baseSteps = RunBuilder.Usual().Build().Steps;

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

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithCommits(repository.Commits)
                .Build();

            (await coordinator.RetryAsync(run.Id))!.Succeeded.ShouldBeTrue();

            var ended = await WaitForEnd(store, run.Id);

            ended.State.ShouldBe(RunState.Finished);

            var retried = store.Find(run.Id)!;

            retried.Steps.Count.ShouldBe(8);

            var retriedFix = retried.Steps[4];

            (retriedFix.Name, retriedFix.Origin, retriedFix.Round, retriedFix.Attempt).ShouldBe(("Fix", RunStepOrigin.ReviewLoop, (int?)1, 2));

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
        var baseSteps = RunBuilder.Usual().Build().Steps;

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

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithCommits(repository.Commits)
                .Build();

            (await coordinator.RetryAsync(run.Id))!.Succeeded.ShouldBeTrue();

            var waiting = await WaitForDecide(store, run.Id);

            waiting.State.ShouldBe(RunState.Idle);

            // No new Fix or Review was inserted: one Decide sits directly after the retried Review.
            waiting.Steps.Count.ShouldBe(11);

            var decide = waiting.Steps[8];

            (decide.Name, decide.Origin, decide.Round).ShouldBe(("Decide", RunStepOrigin.ReviewLoop, (int?)2));
            decide.State.ShouldBe(RunStepState.Waiting);

            await Cleared(coordinator, run.Id);
        });
    }

    [NeedsGitFact]
    public async Task RetryAsync_FailedLand_LandsWithoutRunningAnAgentStep()
    {
        // A retried Land runs no agent step: only its trial, then Land.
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

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithLanding(landing)
                .WithCommits(repository.Commits)
                .Build();

            (await coordinator.RetryAsync(run.Id))!.Succeeded.ShouldBeTrue();

            var ended = await WaitForEnd(store, run.Id);

            ended.State.ShouldBe(RunState.Finished);

            landing.WasAsked.ShouldBeTrue();
            steps.Ran.ShouldBeEmpty();
            Step(store.Find(run.Id)!, "Land").Attempt.ShouldBe(2);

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
            .Cancelled(2, RunEdits.CancelledBeforeItStarted, DateTimeOffset.UtcNow);

        await WithFreshStore(async store =>
        {
            StoredRuns.AddWithMoves(store, run);

            var steps = new PretendSteps(PretendSteps.Fine);

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithCommits(repository.Commits)
                .Build();

            (await coordinator.RetryAsync(run.Id))!.Succeeded.ShouldBeTrue();

            var ended = await WaitForEnd(store, run.Id);

            ended.State.ShouldBe(RunState.Finished);

            // Nothing was committed: HEAD is where it was, and the move recorded it.
            (await RevAsync(repository, "HEAD")).ShouldBe(start);

            var move = store.Moves(run.Id).Single(one => one.Event == StepEvent.Retry);

            (move.PositionWhenWritten, move.FromState, move.Event, move.ToState).ShouldBe((2, RunStepState.Cancelled, StepEvent.Retry, RunStepState.Running));
            move.BranchCommit.ShouldBe(start);

            steps.RanAt.ShouldContain(2);

            await coordinator.DiscardAsync(run.Id);
        });
    }

    [NeedsGitFact]
    public async Task RetryAsync_CancelledDecision_WaitsForAnAnswerAgain()
    {
        // A person's step goes back to waiting, and no agent runs until it is answered.
        using var repository = await TempRepository.NewAsync();

        var start = await RevAsync(repository, "HEAD");
        var baseSteps = RunBuilder.Usual().Build().Steps;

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
            .Cancelled(4, RunEdits.CancelledByAPerson, DateTimeOffset.UtcNow);

        await WithFreshStore(async store =>
        {
            StoredRuns.AddWithMoves(store, run);

            var steps = new PretendSteps(PretendSteps.Fine);
            var person = new PretendPersonSteps();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithPersonSteps(person)
                .WithCommits(repository.Commits)
                .Build();

            (await coordinator.RetryAsync(run.Id))!.Succeeded.ShouldBeTrue();

            var retried = store.Find(run.Id)!;
            var decide = Step(retried, "Decide");

            decide.State.ShouldBe(RunStepState.Waiting);
            decide.StartedAt.ShouldNotBeNull();
            decide.Attempt.ShouldBe(2);
            steps.Ran.ShouldBeEmpty();

            // Continue with feedback is taken, and the loop carries on from the decision.
            (await coordinator.AnswerAsync(run.Id, "Go again.", DecideAnswer.ContinueWithFeedback))!.Succeeded.ShouldBeTrue();

            var ended = await WaitForEnd(store, run.Id);

            ended.State.ShouldBe(RunState.Finished);

            person.Answered.ShouldNotBeEmpty();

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

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithCommits(repository.Commits)
                .WithPullRequests(pullRequests)
                .Build();

            (await coordinator.RetryAsync(run.Id))!.Succeeded.ShouldBeTrue();

            pullRequests.Reopened.ShouldBe(("someone/some-repo", 50));

            var ended = await WaitForEnd(store, run.Id);

            ended.State.ShouldBe(RunState.Finished);

            await coordinator.DiscardAsync(run.Id);
        });
    }

    [NeedsGitFact]
    public async Task RetryAsync_RunWithoutAPullRequest_ReopensNothing()
    {
        // A run with no draft gets one only as a fresh run would: here, never.
        using var repository = await TempRepository.NewAsync();

        var start = await RevAsync(repository, "HEAD");
        var baseSteps = RunBuilder.Usual().Build().Steps;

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

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithCommits(repository.Commits)
                .WithPullRequests(pullRequests)
                .Build();

            (await coordinator.RetryAsync(run.Id))!.Succeeded.ShouldBeTrue();

            pullRequests.Reopened.ShouldBeNull();
            pullRequests.Asked.ShouldBeNull();

            var ended = await WaitForEnd(store, run.Id);

            ended.State.ShouldBe(RunState.Finished);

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
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new WaitingSteps(store, "Edit"))
                .WithCommits(repository.Commits)
                .WithPullRequests(pullRequests)
                .Build();

            (await coordinator.RetryAsync(run.Id))!.Succeeded.ShouldBeTrue();

            pullRequests.Asked.ShouldBeNull();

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

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithReporter(reporter)
                .WithEvents(events)
                .WithCommits(repository.Commits)
                .Build();

            (await coordinator.RetryAsync(run.Id))!.Succeeded.ShouldBeTrue();

            reporter.Told.ShouldContain(RunMoment.Started);
            events.Reopened.ShouldContain(run.Id);

            var ended = await WaitForEnd(store, run.Id);

            ended.State.ShouldBe(RunState.Finished);

            await coordinator.DiscardAsync(run.Id);
        });
    }

    [Fact]
    public async Task RetryAsync_UnknownRun_ReturnsNull()
    {
        // The controller turns null into a 404.
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .Build();

            (await coordinator.RetryAsync("nope")).ShouldBeNull();
        });
    }

    [Fact]
    public async Task RetryAsync_FailurePassStillUnwinding_WaitsForItThenRetries()
    {
        // A failure is recorded before its pass has finished, so a Retry waits for the pass as a
        // Discard does rather than refusing and needing a second press.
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

            var steps = FailingReview();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithWorkflows(ReviewThenLand())
                .WithPullRequests(pullRequests)
                .Build();

            var started = await coordinator.StartAsync(Request());

            await WaitUntil(store, started.Id, run => run.State is RunState.Failed);
            await updating.Task.WaitAsync(TestWaits.StuckAfter);

            var retrying = coordinator.RetryAsync(started.Id);

            await Task.Delay(200);

            retrying.IsCompleted.ShouldBeFalse();

            release.SetResult();

            var result = await retrying;

            result.ShouldNotBeNull();
            result.Succeeded.ShouldBeTrue(result.Detail);
            Step(store.Find(started.Id)!, "Review").Attempt.ShouldBe(2);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task RetryAsync_PassStillUnwindingAfterTheWait_RefusesWithTheStillStoppingSentence()
    {
        // A stuck pass would hold the retry forever, so after the wait it is refused like a discard.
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

            var clock = new FakeTimeProvider();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(FailingReview())
                .WithWorkflows(ReviewThenLand())
                .WithPullRequests(pullRequests)
                .WithTime(clock)
                .Build();

            var started = await coordinator.StartAsync(Request());

            await WaitUntil(store, started.Id, run => run.State is RunState.Failed);
            await updating.Task.WaitAsync(TestWaits.StuckAfter);

            var before = Step(store.Find(started.Id)!, "Review").Attempt;

            var retrying = coordinator.RetryAsync(started.Id);

            // The retry's ten-second wait ends only when the fake clock moves past it.
            clock.Advance(TimeSpan.FromSeconds(11));

            var refused = await retrying.WaitAsync(TestWaits.StuckAfter);

            refused.ShouldNotBeNull();
            refused.Succeeded.ShouldBeFalse();
            refused.Detail.ShouldBe(PersonActionResult.NotAtRest.Detail);
            Step(store.Find(started.Id)!, "Review").Attempt.ShouldBe(before);

            release.SetResult();

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task RetryAsync_WaitGivenUp_RefusesAtOnceAndRetriesNothing()
    {
        // A browser hanging up or the tool stopping must not be held by a stuck pass.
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

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(FailingReview())
                .WithWorkflows(ReviewThenLand())
                .WithPullRequests(pullRequests)
                .Build();

            var started = await coordinator.StartAsync(Request());

            await WaitUntil(store, started.Id, run => run.State is RunState.Failed);
            await updating.Task.WaitAsync(TestWaits.StuckAfter);

            var before = Step(store.Find(started.Id)!, "Review").Attempt;

            using var givingUp = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));

            var refused = await coordinator.RetryAsync(started.Id, givingUp.Token).WaitAsync(TestWaits.StuckAfter);

            refused.ShouldNotBeNull();
            refused.Succeeded.ShouldBeFalse();
            refused.Detail.ShouldBe(PersonActionResult.NotAtRest.Detail);
            Step(store.Find(started.Id)!, "Review").Attempt.ShouldBe(before);

            release.SetResult();

            await Cleared(coordinator, started.Id);
        });
    }

    private static PretendSteps FailingReview() => new(step => step == "Review"
        ? new AgentStepResult { Succeeded = false, Detail = "The review step failed." }
        : PretendSteps.Fine(step));

    private static ListSource ReviewThenLand() => new(WorkflowStepsBuilder.OfKinds(
        RunStepKind.Prepare,
        RunStepKind.Plan,
        RunStepKind.Edit,
        RunStepKind.Review,
        RunStepKind.Land));

    [Fact]
    public async Task RetryAsync_WorkingRun_Refuses()
    {
        // A run that is still working has nothing to retry.
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .Build();

            var run = RunBuilder.Usual().Build();
            store.Add(run);

            var before = store.Moves(run.Id).Count;
            var result = await coordinator.RetryAsync(run.Id);

            result.ShouldNotBeNull();
            result.Succeeded.ShouldBeFalse();
            result.Detail.ShouldContain("has not ended", Case.Sensitive);
            store.Moves(run.Id).Count.ShouldBe(before);
        });
    }

    [Fact]
    public async Task RetryAsync_RunWaitingAtAPersonsStep_Refuses()
    {
        // A run waiting for a person has not ended.
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .Build();

            var run = RunBuilder.Usual().Build() with
            {
                Steps = Workflow.NewSteps(WorkflowStepsBuilder.OfKinds(
                    RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Approve, RunStepKind.Edit, RunStepKind.Land)),
            };

            run = run
                .Succeeded(0, "Copied the repository and cut a branch.")
                .Succeeded(1, "Wrote a plan.")
                .WithStep(2, step => step with { StartedAt = DateTimeOffset.UtcNow });

            StoredRuns.AddWithMoves(store, run);

            var before = store.Moves(run.Id).Count;
            var result = await coordinator.RetryAsync(run.Id);

            result.ShouldNotBeNull();
            result.Succeeded.ShouldBeFalse();
            result.Detail.ShouldContain("has not ended", Case.Sensitive);
            store.Moves(run.Id).Count.ShouldBe(before);
        });
    }

    [Fact]
    public async Task RetryAsync_FinishedRun_Refuses()
    {
        // A finished run has nothing to go back to.
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .Build();

            var run = FinishedRun();
            StoredRuns.AddWithMoves(store, run);

            var before = store.Moves(run.Id).Count;
            var result = await coordinator.RetryAsync(run.Id);

            result.ShouldNotBeNull();
            result.Succeeded.ShouldBeFalse();
            result.Detail.ShouldContain("has finished", Case.Sensitive);
            store.Moves(run.Id).Count.ShouldBe(before);
        });
    }

    [Fact]
    public async Task RetryAsync_RunEndedAtPrepare_Refuses()
    {
        // Prepare has no working copy to go back to.
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .Build();

            var run = RunBuilder.Usual().Build().Failed(0, "Preparing the working copy failed.");
            StoredRuns.AddWithMoves(store, run);

            var before = store.Moves(run.Id).Count;
            var result = await coordinator.RetryAsync(run.Id);

            result.ShouldNotBeNull();
            result.Succeeded.ShouldBeFalse();
            result.Detail.ShouldContain("run the card again", Case.Sensitive);
            store.Moves(run.Id).Count.ShouldBe(before);
        });
    }

    [Fact]
    public async Task RetryAsync_WorkingCopyGone_Refuses()
    {
        // With the working copy gone, only running the card again can help.
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .Build();

            var run = RunBuilder.Usual().Build() with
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

            result.ShouldNotBeNull();
            result.Succeeded.ShouldBeFalse();
            result.Detail.ShouldContain("working copy is gone", Case.Sensitive);
            store.Moves(run.Id).Count.ShouldBe(before);
        });
    }

    [Fact]
    public async Task RetryAsync_FolderLeftWithoutGit_RefusesAsGone()
    {
        // A folder a clean-up left behind is no working copy, and git can be asked nothing there (#538).
        using var directory = new TempFolder("kn-retry-");
        Directory.CreateDirectory(Path.Combine(directory.Path, "bin"));
        var commits = Substitute.For<IStepCommits>();

        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithCommits(commits)
                .Build();

            var run = (RunBuilder.Usual().Build() with { Directory = directory.Path })
                .Succeeded(0, "Copied the repository and cut a branch.")
                .Succeeded(1, "Wrote a plan.")
                .Failed(2, "The change step failed.")
                .WithStep(2, step => step with { StartedAt = DateTimeOffset.UtcNow, StartCommit = "c0ffee1" });

            StoredRuns.AddWithMoves(store, run);

            var before = store.Moves(run.Id).Count;
            var result = await coordinator.RetryAsync(run.Id);

            result.ShouldNotBeNull();
            result.Succeeded.ShouldBeFalse();
            result.Detail.ShouldBe("This run's working copy is gone, so run the card again.");
            store.Moves(run.Id).Count.ShouldBe(before);
            commits.ShouldHaveReceivedNoCallsBut();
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

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithCommits(repository.Commits)
                .Build();

            var before = store.Moves(run.Id).Count;
            var result = await coordinator.RetryAsync(run.Id);

            result.ShouldNotBeNull();
            result.Succeeded.ShouldBeFalse();
            result.Detail.ShouldContain("starting point", Case.Sensitive);
            store.Moves(run.Id).Count.ShouldBe(before);
            steps.Ran.ShouldBeEmpty();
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

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithCommits(commits)
                .Build();

            var refused = await coordinator.RetryAsync(run.Id);

            refused!.Succeeded.ShouldBeFalse();
            File.Exists(Path.Combine(repository.Path, "src", "Reader.cs")).ShouldBeTrue();
            (await repository.Commits.AnythingChangedAsync(repository.Path)).ShouldBeFalse();
            store.Moves(run.Id).ShouldNotContain(move => move.Event == StepEvent.Retry);

            commits.FailWrite = null;

            (await coordinator.RetryAsync(run.Id))!.Succeeded.ShouldBeTrue();

            var ended = await WaitForEnd(store, run.Id);

            ended.State.ShouldBe(RunState.Finished);
            (await RevAsync(repository, "HEAD^")).ShouldBe(failed);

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
            .Cancelled(2, RunEdits.CancelledBeforeItStarted, DateTimeOffset.UtcNow);

        await WithFreshStore(async store =>
        {
            StoredRuns.AddWithMoves(store, run);

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithCommits(new FailingCommits(new PretendCommits()) { FailHead = true })
                .Build();

            var before = store.Moves(run.Id).Count;
            var result = await coordinator.RetryAsync(run.Id);

            result.ShouldNotBeNull();
            result.Succeeded.ShouldBeFalse();
            store.Moves(run.Id).Count.ShouldBe(before);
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

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithCommits(repository.Commits)
                .WithPullRequests(new PretendPullRequests { RefuseReopen = "Pull request is already open." })
                .Build();

            (await coordinator.RetryAsync(run.Id))!.Succeeded.ShouldBeTrue();

            var ended = await WaitForEnd(store, run.Id);

            ended.State.ShouldBe(RunState.Finished);

            await coordinator.DiscardAsync(run.Id);
        });
    }

    [Fact]
    public async Task RetryAsync_WorkingCopyCannotBeRebuilt_Refuses()
    {
        // A run that recorded no branch cannot have its working copy rebuilt after a restart.
        using var directory = new TempFolder("kn-retry-");
        File.WriteAllText(Path.Combine(directory.Path, ".git"), "gitdir: elsewhere");

        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .Build();

            var run = (RunBuilder.Usual().Build() with { Directory = directory.Path, Branch = null })
                .Succeeded(0, "Copied the repository and cut a branch.")
                .Succeeded(1, "Wrote a plan.")
                .Failed(2, "The change step failed.")
                .WithStep(2, step => step with { StartedAt = DateTimeOffset.UtcNow, StartCommit = "c0ffee1" });

            StoredRuns.AddWithMoves(store, run);

            var before = store.Moves(run.Id).Count;
            var result = await coordinator.RetryAsync(run.Id);

            result.ShouldNotBeNull();
            result.Succeeded.ShouldBeFalse();
            result.Detail.ShouldContain("cannot be rebuilt", Case.Sensitive);
            store.Moves(run.Id).Count.ShouldBe(before);
        });
    }

    [Fact]
    public async Task RetryAsync_StepThatHoldsAFileAndFails_PushesItAndClosesTheDraft()
    {
        await WithFreshStore(async store =>
        {
            var commits = new PretendCommits();
            var pullRequests = new PretendPullRequests();
            var landing = new PretendLanding();
            var steps = new PushingSteps(commits, step => step == "Review"
                ? new AgentStepResult
                {
                    Succeeded = false,
                    Detail = "The review step failed.",
                    Commit = "heldcommit",
                    Held = ["CLAUDE.md"],
                }
                : PretendSteps.Fine(step));

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithCommits(commits)
                .WithPullRequests(pullRequests)
                .WithLanding(landing)
                .Build();

            var started = await coordinator.StartAsync(Request());
            var ended = await WaitForEnd(store, started.Id);

            ended.State.ShouldBe(RunState.Failed);
            commits.Pushed.ShouldNotBeEmpty();
            pullRequests.Closed.ShouldNotBeNull();
            landing.WasAsked.ShouldBeFalse();

            await coordinator.DiscardAsync(started.Id);
        });
    }

    [NeedsGitFact]
    public async Task RetryAsync_ALaterFailedStep_LeavesAnEarlierHeldFileAndLandStillHoldsIt()
    {
        using var repository = await TempRepository.NewAsync();

        await repository.WriteAsync(LockedFiles.ListPath, "[locked]\nCLAUDE.md\n");
        await repository.WriteAsync("CLAUDE.md", "rules\n");
        await repository.Git.RunAsync(repository.Path, ["add", "--all"]);
        await repository.Git.RunAsync(repository.Path, ["commit", "--message", "The list"]);

        var basis = await RevAsync(repository, "HEAD");

        await repository.WriteAsync("CLAUDE.md", "rules, earlier\n");
        var earlier = await repository.Commits.WriteAsync(new StepCommitRequest
        {
            Directory = repository.Path,
            Subject = "An earlier change",
            StageEverything = true,
        });

        await repository.WriteAsync("src/Later.cs", "the failed step's own file\n");
        var failed = await repository.Commits.WriteAsync(new StepCommitRequest
        {
            Directory = repository.Path,
            Subject = "The failed check's own change",
            StageEverything = true,
        });

        var run = TempRun(repository) with { BaseCommit = basis };

        run = run
            .Succeeded(0, "Copied the repository and cut a branch.")
            .Succeeded(1, "Wrote a plan.")
            .Succeeded(2, "Made the change.")
            .Succeeded(3, "Reviewed the change: PASS.")
            .Failed(4, "The check step failed.")
            .WithStep(2, step => step with { Commit = earlier })
            .WithStep(4, step => step with
            {
                Commit = failed,
                StartedAt = DateTimeOffset.UtcNow,
                StartCommit = earlier,
            });

        await WithFreshStore(async store =>
        {
            StoredRuns.AddWithMoves(store, run);

            var landing = new PretendLanding();
            var steps = new PretendSteps(step => step == "Check"
                ? PretendSteps.Fine(step) with { CheckVerdict = CheckVerdict.Pass }
                : PretendSteps.Fine(step));

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithLanding(landing)
                .WithCommits(repository.Commits)
                .WithLockedFiles(new LockedFilesGuard(repository.Git))
                .Build();

            (await coordinator.RetryAsync(run.Id))!.Succeeded.ShouldBeTrue();

            var waiting = await WaitForDecide(store, run.Id);

            var decision = waiting.Steps[waiting.CurrentPosition!.Value];

            waiting.Steps.Any(step => step.Origin == RunStepOrigin.LockedFiles).ShouldBeTrue();
            decision.Concerns!.ShouldContain(concern =>
                concern.Kind == PauseConcernKind.LockedFiles && concern.File == "CLAUDE.md");
            landing.WasAsked.ShouldBeFalse();

            // The earlier step's change stays; only the failed step's own file is put back.
            (await File.ReadAllTextAsync(Path.Combine(repository.Path, "CLAUDE.md")))
                .ShouldBe("rules, earlier\n");
            File.Exists(Path.Combine(repository.Path, "src", "Later.cs")).ShouldBeFalse();

            await Cleared(coordinator, run.Id);
        });
    }

    [Fact]
    public async Task RetryAsync_RunCancelledWithAHeldFile_ClosesItsDraftAndPublishesNothing()
    {
        await WithFreshStore(async store =>
        {
            var commits = new PretendCommits();
            var pullRequests = new PretendPullRequests();
            var landing = new PretendLanding();
            var steps = new PushingSteps(commits, step => step == "Edit"
                ? PretendSteps.Fine(step) with { Held = ["CLAUDE.md"] }
                : PretendSteps.Fine(step));

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithCommits(commits)
                .WithPullRequests(pullRequests)
                .WithLanding(landing)
                .WithLockedFiles(new UnallowedFiles(["CLAUDE.md"]))
                .Build();

            var started = await coordinator.StartAsync(Request());
            await WaitForDecide(store, started.Id);

            (await coordinator.CancelAsync(started.Id))!.Succeeded.ShouldBeTrue();

            var cancelled = store.Find(started.Id)!;

            cancelled.State.ShouldBe(RunState.Cancelled);
            pullRequests.Closed.ShouldNotBeNull();
            landing.WasAsked.ShouldBeFalse();
            pullRequests.Calls.ShouldNotContain("ready");

            await coordinator.DiscardAsync(started.Id);
        });
    }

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

            using (var first = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithLanding(landing)
                .WithEvents(events)
                .WithBaseMerge(baseMerge)
                .Build())
            {
                var started = await first.StartAsync(Request());
                id = started.Id;

                var stopped = await WaitUntil(store, id, run => run.State is RunState.Failed);

                landing.WasAsked.ShouldBeFalse();
                State(stopped, "Land").ShouldBe(RunStepState.Failed);
                Step(stopped, "Land").StartedAt.ShouldBeNull();
            }

            baseMerge.RefuseFetch = false;

            using var second = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithLanding(landing)
                .WithBaseMerge(baseMerge)
                .Build();

            var result = await second.RetryAsync(id);

            result!.Succeeded.ShouldBeTrue(result.Detail);

            // Until the run ends, not until the Resolve appears: Land runs after it, and is checked below.
            var retried = await WaitForEnd(store, id);

            var move = store.Moves(id).Single(one => one.Event == StepEvent.Retry);

            // The Resolve and its Check are inserted before Land, and Land keeps the move it made:
            // filed by its identity, at the position it held at the time (#373).
            move.StepId.ShouldBe(Step(retried, "Land").Id);
            (move.PositionWhenWritten, move.FromState, move.Event, move.ToState).ShouldBe((5, RunStepState.Failed, StepEvent.Retry, RunStepState.Waiting));

            retried.Steps.ShouldContain(step => step.Name == "Resolve");
            baseMerge.Trials.ShouldBe(3);
            landing.WasAsked.ShouldBeTrue();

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

            using (var first = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithLanding(landing)
                .WithEvents(events)
                .WithBaseMerge(baseMerge)
                .Build())
            {
                var started = await first.StartAsync(Request());
                id = started.Id;

                var stopped = await WaitUntil(store, id, run => run.State is RunState.Failed);

                State(stopped, "Land").ShouldBe(RunStepState.Failed);
                Step(stopped, "Land").StartedAt.ShouldBeNull();
            }

            // The fetch fails again on the first retry, and Land still never starts.
            using (var second = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithLanding(landing)
                .WithEvents(events)
                .WithBaseMerge(baseMerge)
                .Build())
            {
                (await second.RetryAsync(id))!.Succeeded.ShouldBeTrue();

                var stopped = await WaitUntil(store, id, run => run.State is RunState.Failed);

                State(stopped, "Land").ShouldBe(RunStepState.Failed);
                Step(stopped, "Land").StartedAt.ShouldBeNull();
                landing.WasAsked.ShouldBeFalse();
            }

            baseMerge.RefuseFetch = false;

            // The second retry has a start time to clear and no starting point: it must still go
            // back to waiting and run the trial, then insert a Resolve before Land.
            using var third = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithLanding(landing)
                .WithBaseMerge(baseMerge)
                .Build();

            (await third.RetryAsync(id))!.Succeeded.ShouldBeTrue();

            // Until the run ends, not until the Resolve appears: Land runs after it, and is checked below.
            var retried = await WaitForEnd(store, id);

            var moves = store.Moves(id).Where(one => one.Event == StepEvent.Retry).ToList();

            // The Resolve and its Check are inserted before Land, and each retry keeps the position
            // it was made at: history is filed by identity, never renumbered (#373).
            moves.Count.ShouldBe(2);
            moves.ShouldAllBe(move => move.StepId == Step(retried, "Land").Id);
            foreach (var move in moves)
            {
                (move.PositionWhenWritten, move.FromState, move.Event, move.ToState).ShouldBe((5, RunStepState.Failed, StepEvent.Retry, RunStepState.Waiting));
            }

            retried.Steps.ShouldContain(step => step.Name == "Resolve");
            baseMerge.Trials.ShouldBe(4);
            landing.WasAsked.ShouldBeTrue();

            await Cleared(third, id);
        });
    }

    [NeedsGitFact]
    public async Task RetryAsync_FailedLandThatStarted_TriesTheTrialAndLands()
    {
        // A Land that had started still runs the trial merge when it is retried, so a base that
        // moved on is caught before it publishes rather than at the merge button.
        using var repository = await TempRepository.NewAsync();

        var start = await RevAsync(repository, "HEAD");
        var run = FailedLand(repository, start);

        await WithFreshStore(async store =>
        {
            StoredRuns.AddWithMoves(store, run);

            var landing = new PretendLanding();
            var baseMerge = new PretendBaseMerge();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithLanding(landing)
                .WithCommits(repository.Commits)
                .WithBaseMerge(baseMerge)
                .Build();

            (await coordinator.RetryAsync(run.Id))!.Succeeded.ShouldBeTrue();

            var ended = await WaitForEnd(store, run.Id);

            ended.State.ShouldBe(RunState.Finished);

            // The retry put Land back to waiting before the trial ran.
            var move = store.Moves(run.Id).Single(one => one.Event == StepEvent.Retry);

            (move.PositionWhenWritten, move.FromState, move.Event, move.ToState).ShouldBe((5, RunStepState.Failed, StepEvent.Retry, RunStepState.Waiting));
            baseMerge.Trials.ShouldBe(1);
            landing.WasAsked.ShouldBeTrue();
            ended.Steps.ShouldNotContain(step => step.Name == "Resolve");

            await coordinator.DiscardAsync(run.Id);
        });
    }

    [NeedsGitFact]
    public async Task RetryAsync_FailedLandThatStartedAndConflicts_InsertsAResolveWithLandsMovesReadBack()
    {
        // A started Land retried against a base that moved on runs the trial, finds the conflict,
        // and gets a Resolve in front of it; Land's own earlier moves are read back under its
        // identity (#373).
        using var repository = await TempRepository.NewAsync();

        var start = await RevAsync(repository, "HEAD");
        var run = FailedLand(repository, start);

        await WithFreshStore(async store =>
        {
            StoredRuns.AddWithMoves(store, run);

            var landing = new PretendLanding();
            var baseMerge = new PretendBaseMerge(["README.md"], []);

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithLanding(landing)
                .WithCommits(repository.Commits)
                .WithBaseMerge(baseMerge)
                .Build();

            (await coordinator.RetryAsync(run.Id))!.Succeeded.ShouldBeTrue();

            var ended = await WaitForEnd(store, run.Id);

            ended.State.ShouldBe(RunState.Finished);

            var names = ended.Steps.Select(step => step.Name).ToList();
            var resolveAt = names.IndexOf("Resolve");

            (resolveAt >= 0).ShouldBeTrue("no Resolve was inserted");
            names[resolveAt + 1].ShouldBe("Check");
            names[resolveAt + 2].ShouldBe("Land");

            // Land's history is whole and filed under Land's identity, whatever position each move
            // was made at: the retry stays at 5 where Land stood then, never renumbered (#373).
            var land = Step(ended, "Land");

            var moves = store.Moves(run.Id).Where(one => one.StepId == land.Id).ToList();

            moves.Select(one => one.Event).Take(3).ShouldBe([StepEvent.Start, StepEvent.Fail, StepEvent.Retry]);
            moves.Take(3).Select(one => one.PositionWhenWritten).ShouldBe([5, 5, 5]);
            store.Moves(run.Id).Where(one => one.Event == StepEvent.Fail).ShouldHaveSingleItem();
            landing.WasAsked.ShouldBeTrue();

            await coordinator.DiscardAsync(run.Id);
        });
    }

    [NeedsGitFact]
    public async Task RetryAsync_FailedLandWithAPullRequest_HandsTheSameNumberToLand()
    {
        // A Land that failed after its pull request opened is retried, and the run reaches Land
        // still carrying that number, so it marks the same one ready rather than opening a second.
        // What Land then does with the number is LandingStepTests' (RunAsync_DraftAlreadyOpen_*).
        using var repository = await TempRepository.NewAsync();

        var start = await RevAsync(repository, "HEAD");
        var run = FailedLand(repository, start) with
        {
            PullRequestNumber = 50,
            PullRequestUrl = "https://github.com/someone/some-repo/pull/50",
        };

        await WithFreshStore(async store =>
        {
            StoredRuns.AddWithMoves(store, run);

            var landing = new RecordingLanding();
            var pullRequests = new PretendPullRequests();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithLanding(landing)
                .WithCommits(repository.Commits)
                .WithPullRequests(pullRequests)
                .Build();

            (await coordinator.RetryAsync(run.Id))!.Succeeded.ShouldBeTrue();

            var ended = await WaitForEnd(store, run.Id);

            ended.State.ShouldBe(RunState.Finished);
            landing.Handed!.PullRequestNumber.ShouldBe(50);
            pullRequests.Asked.ShouldBeNull();
            pullRequests.Reopened.ShouldBe(("someone/some-repo", 50));

            await coordinator.DiscardAsync(run.Id);
        });
    }

    [NeedsGitFact]
    public async Task RetryAsync_LandCouldNotPublishAgain_RunsNoSecondBeforeLandAndASecondAfterFailure()
    {
        // Never twice, through the real judge (ADR-014 §6). The Retry walks back to Land, and the
        // step before it is the same step at the same attempt, so BeforeLand is not run again. Land
        // itself runs as a new attempt, so its second failure is judged again.
        using var repository = await TempRepository.NewAsync();
        using var folder = new TempFolder("kn-judge-");

        var start = await RevAsync(repository, "HEAD");
        var run = FailedLand(repository, start) with { Judge = new JudgePick { Agent = "claude", Model = "haiku" } };

        await WithFreshStore(async store =>
        {
            StoredRuns.AddWithMoves(store, run);

            var judge = RealJudge(store, folder, repository.Commits);

            // What the first attempt judged: the step before Land, and Land's failure.
            await judge.RunAsync(run.Id, JudgeMoment.BeforeLand, 4, null);
            await judge.RunAsync(run.Id, JudgeMoment.AfterFailure, 5, null);

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithLanding(new PretendLanding(new LandingResult
                {
                    Succeeded = false,
                    Detail = "The work could not be published.",
                }))
                .WithCommits(repository.Commits)
                .WithJudge(judge)
                .WithJudgeSessions(store)
                .Build();

            (await coordinator.RetryAsync(run.Id))!.Succeeded.ShouldBeTrue();

            (await WaitForEnd(store, run.Id)).State.ShouldBe(RunState.Failed);
            await WaitUntilNoPassUnderWay(coordinator);

            var sessions = store.Of(run.Id);

            sessions.Count(session => session.Moment == JudgeMoment.BeforeLand).ShouldBe(1);
            sessions
                .Where(session => session.Moment == JudgeMoment.AfterFailure)
                .Select(session => session.StepAttempt)
                .ShouldBe([1, 2]);

            await coordinator.DiscardAsync(run.Id);
        });
    }

    [Fact]
    public async Task RetryAsync_OutsideCardEndedByDrop_StopsTheSameWayAndAsksNothing()
    {
        await WithFreshStore(async store =>
        {
            var steps = new PretendSteps(PretendSteps.Fine);

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithWorkflows(NoBlockList())
                .WithBriefs(new PretendBriefs("Make it real.", writtenByTrustedWriter: false, cardWriter: "stranger"))
                .Build();

            var started = await coordinator.StartAsync(Request());
            await WaitForDecide(store, started.Id);

            (await coordinator.AnswerAsync(
                started.Id,
                "",
                DecideAnswer.ContinueWithFeedback,
                cardAnswer: DecideAnswer.Drop))!.Succeeded.ShouldBeTrue();

            var dropped = await WaitForEnd(store, started.Id);
            var pauses = dropped.Steps.Count(step => step.Origin == RunStepOrigin.OutsideCard);

            (await coordinator.RetryAsync(started.Id))!.Succeeded.ShouldBeTrue();

            var retried = await WaitForEnd(store, started.Id);

            retried.State.ShouldBe(RunState.Failed);
            Step(retried, "Plan").State.ShouldBe(RunStepState.Failed);
            Step(retried, "Plan").Detail.ShouldStartWith(
                "The person chose not to run a card written by someone outside the repository.");
            retried.Steps.Count(step => step.Origin == RunStepOrigin.OutsideCard).ShouldBe(pauses);
            steps.Ran.ShouldBeEmpty();

            await coordinator.DiscardAsync(started.Id);
        });
    }

    [Fact]
    public async Task RetryAsync_OutsideCardEditedSinceItWasAllowed_StopsWithTheRunTheCardAgainSentence()
    {
        await WithFreshStore(async store =>
        {
            var steps = new PretendSteps(step => step == "Plan"
                ? new AgentStepResult { Succeeded = false, Detail = "The plan step failed." }
                : PretendSteps.Fine(step));
            var briefs = new PretendBriefs("Make it real.", writtenByTrustedWriter: false, cardWriter: "stranger");

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithWorkflows(NoBlockList())
                .WithBriefs(briefs)
                .Build();

            var started = await coordinator.StartAsync(Request());
            await WaitForDecide(store, started.Id);

            (await coordinator.AnswerAsync(
                started.Id,
                "",
                DecideAnswer.ContinueWithFeedback,
                cardAnswer: DecideAnswer.Allow))!.Succeeded.ShouldBeTrue();

            var failed = await WaitForEnd(store, started.Id);
            Step(failed, "Plan").State.ShouldBe(RunStepState.Failed);

            briefs.Body = "Edited after it was allowed.";

            (await coordinator.RetryAsync(started.Id))!.Succeeded.ShouldBeTrue();

            var retried = await WaitForEnd(store, started.Id);

            retried.State.ShouldBe(RunState.Failed);
            Step(retried, "Plan").Detail.ShouldStartWith(
                "This card was written by someone outside the repository, and you have not allowed it as it reads now. Run the card again to be asked.");
            steps.Ran.Count(step => step == "Plan").ShouldBe(1);

            await coordinator.DiscardAsync(started.Id);
        });
    }
}
