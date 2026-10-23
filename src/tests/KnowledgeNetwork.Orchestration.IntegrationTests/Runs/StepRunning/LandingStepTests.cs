using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.GitHub;
using KnowledgeNetwork.Orchestration.Runs.BranchRecord;
using KnowledgeNetwork.Orchestration.Runs.PullRequestText;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.Runs.StepRunning;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.IntegrationTests.Runs.StepRunning;

/// <summary>
/// The last step of a run: publishing what the other steps built.
/// </summary>
/// <remarks>
/// The tests about what landing <em>refuses</em> to do are the ones worth having. Opening a pull
/// request for a run that changed nothing, or for a run that failed, is a mistake nobody would
/// notice from the board — it looks exactly like success until someone opens it — so each refusal
/// is checked against the real remote rather than against an intention.
/// </remarks>
public sealed class LandingStepTests
{
    private const string Branch = "run/35-land-a-finished-run-0badcafe";

    [NeedsGitFact]
    public async Task RunAsync_RunChangedFiles_PushesAndOpensLinkedPullRequest()
    {
        using var repository = await TempOriginRepository.NewAsync(Branch);

        await repository.CommitAsync("Plan #35 — Land a finished run as a pull request");
        await repository.CommitAsync(
            "Change #35 — Land a finished run as a pull request",
            "Landing.cs",
            "// the change\n");

        var github = new PretendPullRequests();
        var result = await Land(repository, github);

        result.Succeeded.ShouldBeTrue();
        (await repository.OriginHasBranchAsync(Branch)).ShouldBeTrue("the branch never reached the remote");

        github.Asked.ShouldNotBeNull();
        github.Asked.Head.ShouldBe(Branch);
        github.Asked.Base.ShouldBe("main");
        github.Asked.Title.ShouldBe("Land a finished run as a pull request");

        // The one line GitHub itself reads: it is what links the pull request to the card, and
        // what closes the issue on merge without this tool ever writing to the board.
        github.Asked.Body.ShouldContain("Closes #35", Case.Sensitive);

        result.PullRequestNumber.ShouldBe(50);
        result.PullRequestUrl.ShouldBe("https://github.com/someone/some-repo/pull/50");
        result.Detail.ShouldContain("pull request #50", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_PushFails_ReportsItAndPublishesNothing()
    {
        // Origin points at a folder that is not there, so the push cannot reach GitHub while
        // measuring still works. Landing must fail on that and open nothing.
        using var repository = await TempOriginRepository.NewAsync(Branch);

        await repository.CommitAsync("Change #35", "Landing.cs", "// the change\n");

        await repository.Git.RunAsync(
            repository.Directory,
            ["remote", "set-url", "origin", Path.Combine(repository.Directory, "no-such-remote")]);

        var github = new PretendPullRequests();
        var result = await Land(repository, github);

        result.Succeeded.ShouldBeFalse();
        result.Detail.ShouldStartWith(
            "The branch could not be pushed to GitHub, so nothing was published.", Case.Sensitive);
        github.Asked.ShouldBeNull();
    }

    [NeedsGitFact]
    public async Task RunAsync_StepFilesHoldAssumptions_ListsThemInPullRequest()
    {
        // A step's words live in its own file now, sealed by its commit, so the list a reviewer
        // reads is collected from those files rather than out of commit bodies.
        using var repository = await TempOriginRepository.NewAsync(Branch);
        var run = NewRun(repository);

        var plan = await repository.CommitAsync(
            "Plan #35 — Land a finished run as a pull request",
            ".kncode/runs/0badcafe/002-plan-claude.md",
            "1. Write the landing step.\n\nAssumptions: none");

        // The edit step's file, alongside a real change of its own so landing has something to
        // publish: bookkeeping alone is never work the run did, and never opens a pull request.
        await repository.WriteAsync(
            ".kncode/runs/0badcafe/003-edit-claude.md",
            "Wrote the step.\n\n**Assumptions:** the card meant an ordinary pull request rather than a draft");

        var edit = await repository.CommitAsync(
            "Change #35 — Land a finished run as a pull request", "Landing.cs", "// the change\n");

        var github = new PretendPullRequests();

        await Land(repository, github, r => run
            .Recording(1, plan, null)
            .Recording(2, edit, null));

        var body = github.Asked!.Body;

        // The assumptions list is this project's answer to an agent that is never allowed to stop
        // and ask: it guesses, and writes the guess down where a reviewer will be.
        body.ShouldContain("the card meant an ordinary pull request rather than a draft", Case.Sensitive);

        // "Assumptions: none" is the agent answering honestly and is worth nothing to a reviewer,
        // so it must not turn into an empty bullet that looks like a finding.
        body.ShouldNotContain("- none", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_StepsHaveNoFiles_RecordsNothingAssumed()
    {
        // An old run has no files, and a step without one contributes nothing rather than an error.
        using var repository = await TempOriginRepository.NewAsync(Branch);

        await repository.CommitAsync("Change #35", "Landing.cs", "// the change\n");

        var github = new PretendPullRequests();

        await Land(repository, github);

        github.Asked!.Body.ShouldContain("It recorded nothing that it had to guess at.", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_AssumptionsCannotBeRead_StillOpensThePullRequest()
    {
        // The branch is on GitHub before the assumptions are gathered, so git failing at that
        // point must not turn a published run into a failure on the board. A real repository
        // cannot reach this path — deleting the working copy fails the measure and the push first
        // — so the failure is injected at the one read and nothing else.
        using var repository = await TempOriginRepository.NewAsync(Branch);

        var plan = await repository.CommitAsync(
            "Plan #35 — Land a finished run as a pull request",
            ".kncode/runs/0badcafe/002-plan-claude.md",
            "1. The plan.\n");

        await repository.CommitAsync("Change #35", "Landing.cs", "// the change\n");

        var github = new PretendPullRequests();

        var result = await Land(
            repository,
            github,
            run => run.Recording(1, plan, null),
            new CommitsThatCannotShow(repository.Commits));

        result.Succeeded.ShouldBeTrue();
        github.Asked.ShouldNotBeNull();
        result.PullRequestNumber.ShouldBe(50);

        // The assumptions list is empty, which is the loss this guard accepts in exchange for not
        // reporting a run that is already public as a failure.
        github.Asked!.Body.ShouldContain("It recorded nothing that it had to guess at.", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_NoReviewStep_ShowsNoReviewerSection()
    {
        // A run whose list has no review step gets exactly the body it got before this card. A
        // heading saying no review happened would be noise on every run that never had one, and
        // an empty one would read as a review that found nothing.
        using var repository = await TempOriginRepository.NewAsync(Branch);

        await repository.CommitAsync("Change #35", "Landing.cs", "// the change\n");

        var github = new PretendPullRequests();
        await Land(repository, github);

        github.Asked!.Body.ShouldNotContain("What the reviewer found", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_TwoReviewSteps_QuotesOnlyTheLast()
    {
        // Only the last review is current; earlier rounds stay in their own files and commits. A
        // body showing both would make a reader work out which findings still stand.
        using var repository = await TempOriginRepository.NewAsync(Branch);

        var first = await repository.CommitAsync(
            "Review #35 — first round",
            ".kncode/runs/0badcafe/004-review-claude.md",
            "REVISE\n\nMust fix:\n1. The card's Done-when line is not implemented.\n\n"
            + "Optional:\n1. The first round's optional finding.\n\nAssumptions: none\n");

        var second = await repository.CommitAsync(
            "Review #35 — second round",
            ".kncode/runs/0badcafe/006-review-claude.md",
            "MINOR\n\nMust fix:\n1. none\n\nOptional:\n1. The second round's optional finding.\n\n"
            + "Assumptions: none\n");

        await repository.CommitAsync("Change #35", "Landing.cs", "// the change\n");

        var github = new PretendPullRequests();

        await Land(
            repository,
            github,
            run => WithWorkflow(
                    run,
                    RunStepKind.Prepare,
                    RunStepKind.Plan,
                    RunStepKind.Edit,
                    RunStepKind.Review,
                    RunStepKind.Edit,
                    RunStepKind.Review,
                    RunStepKind.Edit,
                    RunStepKind.Check,
                    RunStepKind.Land)
                .Recording(3, first, null, verdict: ReviewVerdict.Revise)
                .Recording(5, second, null, verdict: ReviewVerdict.Minor));

        var body = github.Asked!.Body;

        body.ShouldContain("## What the reviewer found", Case.Sensitive);
        body.ShouldContain("**MINOR**", Case.Sensitive);
        body.ShouldContain("The second round's optional finding.", Case.Sensitive);
        body.ShouldContain("<details><summary>Optional findings</summary>", Case.Sensitive);

        body.ShouldNotContain("**REVISE**", Case.Sensitive);
        body.ShouldNotContain("The card's Done-when line is not implemented.", Case.Sensitive);
        body.ShouldNotContain("The first round's optional finding.", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_EditAfterReview_AddsTheEditSentence()
    {
        // A fix's commit is where a person reads which findings it fixed, so the body says one ran
        // rather than leaving the review's Must fix list looking unanswered.
        using var repository = await TempOriginRepository.NewAsync(Branch);

        var review = await repository.CommitAsync(
            "Review #35 — the review",
            ".kncode/runs/0badcafe/004-review-claude.md",
            "REVISE\n\nMust fix:\n1. The fix is missing.\n\nOptional:\n1. none\n\nAssumptions: none\n");

        await repository.CommitAsync("Change #35", "Landing.cs", "// the change\n");

        var github = new PretendPullRequests();

        await Land(
            repository,
            github,
            run => WithWorkflow(
                    run,
                    RunStepKind.Prepare,
                    RunStepKind.Plan,
                    RunStepKind.Edit,
                    RunStepKind.Review,
                    RunStepKind.Edit,
                    RunStepKind.Land)
                .Recording(3, review, null, verdict: ReviewVerdict.Revise));

        var body = github.Asked!.Body;

        body.ShouldContain("**REVISE**", Case.Sensitive);
        body.ShouldContain("An edit step ran after this review; its commit says which findings it fixed.", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_ReviewReplyCutInsideACodeBlock_ClosesTheBlock()
    {
        // A review quotes code, and the cut can land inside a fence. Left open, the block would
        // swallow the details block and the rest of the body — the assumptions section included —
        // and every word after it would render as code.
        using var repository = await TempOriginRepository.NewAsync(Branch);

        var review = await repository.CommitAsync(
            "Review #35 — the review",
            ".kncode/runs/0badcafe/004-review-claude.md",
            "REVISE\n\nMust fix:\n1. See this:\n\n```csharp\n" + new string('x', 25_000) + "\n");

        await repository.CommitAsync("Change #35", "Landing.cs", "// the change\n");

        var github = new PretendPullRequests();

        await Land(
            repository,
            github,
            run => WithWorkflow(
                    run,
                    RunStepKind.Prepare,
                    RunStepKind.Plan,
                    RunStepKind.Edit,
                    RunStepKind.Review,
                    RunStepKind.Land)
                .Recording(3, review, null, verdict: ReviewVerdict.Revise));

        var body = github.Asked!.Body;
        var reviewerSection = body[
            body.IndexOf("## What the reviewer found", StringComparison.Ordinal)
            ..body.IndexOf("## What the agent assumed", StringComparison.Ordinal)];
        var fences = reviewerSection
            .Split('\n')
            .Count(line => line.TrimStart().StartsWith("```", StringComparison.Ordinal));

        // An odd number of fences means the reviewer's block is still open where the assumptions
        // section starts, and every word below it would render as code.
        (fences % 2).ShouldBe(0);
    }

    [NeedsGitFact]
    public async Task RunAsync_EveryStepSameAgent_NamesItOnEveryLine()
    {
        // The opening line names who did the work rather than calling it "a coding agent", and every
        // agent step names the agent on its own line — the list is where a reader sees who did what.
        using var repository = await TempOriginRepository.NewAsync(Branch);

        await repository.CommitAsync("Change #35", "Landing.cs", "// the change\n");

        var github = new PretendPullRequests();

        await Land(repository, github);

        var body = github.Asked!.Body;

        body.ShouldContain("The agent claude did this card", Case.Sensitive);
        body.ShouldNotContain("a coding agent", Case.Sensitive);
        body.ShouldContain("- **plan** (claude) —", Case.Sensitive);
        body.ShouldContain("- **check** (claude) —", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_StepsNameDifferentAgents_NamesEachOnItsLine()
    {
        // A review may run as a different agent from the one that wrote the code, so the body has to
        // say which step used which rather than picking one name for the whole run.
        using var repository = await TempOriginRepository.NewAsync(Branch);

        await repository.CommitAsync("Change #35", "Landing.cs", "// the change\n");

        var github = new PretendPullRequests();

        await Land(repository, github, run => run.WithStep(2, step => step with { Agent = "opencode" }));

        var body = github.Asked!.Body;

        body.ShouldContain("The agents claude and opencode did this card", Case.Sensitive);

        // Each agent step names its own agent, so the list still reads right when a review runs as a
        // different agent from the one that wrote the code.
        body.ShouldContain("- **plan** (claude) —", Case.Sensitive);
        body.ShouldContain("- **edit** (opencode) —", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_StepNamesModel_NamesAgentAndModelOnItsLine()
    {
        // A step that named its own model says so beside the agent, so the pull request shows the
        // model wherever one was stored rather than only on the board.
        using var repository = await TempOriginRepository.NewAsync(Branch);

        await repository.CommitAsync("Change #35", "Landing.cs", "// the change\n");

        var github = new PretendPullRequests();

        await Land(repository, github, run => run.WithStep(2, step => step with { Model = "sonnet" }));

        var body = github.Asked!.Body;

        body.ShouldContain("The agent claude did this card", Case.Sensitive);
        body.ShouldContain("- **plan** (claude) —", Case.Sensitive);
        body.ShouldContain("- **edit** (claude · sonnet) —", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_StepRanWith_NamesProgramModelAndEffortOnItsLine()
    {
        // Once a step has run, its line says what it actually ran with rather than what it asked for.
        using var repository = await TempOriginRepository.NewAsync(Branch);

        await repository.CommitAsync("Change #35", "Landing.cs", "// the change\n");

        var github = new PretendPullRequests();

        await Land(repository, github, run => run.WithStep(2, step => step with
        {
            Model = "sonnet",
            RanWith = new StepRanWith { Program = "opencode 1.18.31", Model = "opencode/deepseek-v4" },
        }));

        var body = github.Asked!.Body;

        body.ShouldContain("- **edit** (opencode 1.18.31 · opencode/deepseek-v4) —", Case.Sensitive);
        body.ShouldNotContain("effort", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_NothingChanged_OpensNothingAndSaysWhy()
    {
        using var repository = await TempOriginRepository.NewAsync(Branch);

        // A commit with no diff in it — which is exactly what the understand step writes, and
        // what a run that thought about a card and changed nothing would be left holding.
        await repository.CommitAsync("Plan #35 — Land a finished run as a pull request");

        var github = new PretendPullRequests();
        var result = await Land(repository, github);

        // Not a failure. A run that correctly produced no changes is not broken, and calling it
        // broken would be a lie — but so would finishing silently with nothing to show.
        result.Succeeded.ShouldBeTrue();
        result.PullRequestNumber.ShouldBeNull();
        github.Asked.ShouldBeNull();
        (await repository.OriginHasBranchAsync(Branch)).ShouldBeFalse("a branch with nothing in it was pushed");

        result.Detail.ShouldContain("No pull request was opened", Case.Sensitive);
        result.Detail.ShouldContain("exactly as it started", Case.Sensitive);
        result.Detail.ShouldContain("is on GitHub without a pull request", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_DraftAlreadyOpen_MarksItReadyInsteadOfOpening()
    {
        // The draft the run opened while it was working (#144) is this run's pull request: landing
        // does not open a second one, it puts the last account in and asks for review.
        using var repository = await TempOriginRepository.NewAsync(Branch);

        await repository.CommitAsync("Change #35", "Landing.cs", "// the change\n");

        var github = new PretendPullRequests();
        var result = await Land(repository, github, Drafted);

        result.Succeeded.ShouldBeTrue();

        github.Asked.ShouldBeNull();
        github.Ready.ShouldBe(("someone/some-repo", 50));

        // The body is rebuilt before the draft is marked ready, so the account a person reads at
        // the end is the last one written.
        github.Calls.ShouldBe(["update", "ready"]);
        github.Updated.ShouldHaveSingleItem().Body.ShouldContain("## What the run did", Case.Sensitive);

        result.PullRequestNumber.ShouldBe(50);
        result.PullRequestUrl.ShouldBe("https://github.com/someone/some-repo/pull/50");
        result.Detail.ShouldContain("marked pull request #50 ready", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_OpenPullRequestExists_AdoptsItAndMarksItReady()
    {
        // Landing never opened a draft, but an open pull request from the branch is there: a stop
        // between creating it and writing its number down lost the number. Landing adopts it, puts
        // the last account in and asks for review, rather than opening a second one (#194).
        using var repository = await TempOriginRepository.NewAsync(Branch);

        await repository.CommitAsync("Change #35", "Landing.cs", "// the change\n");

        var github = new PretendPullRequests
        {
            Found = new PullRequest(50, "https://github.com/someone/some-repo/pull/50"),
        };

        var result = await Land(repository, github);

        result.Succeeded.ShouldBeTrue();
        github.Asked.ShouldBeNull();
        github.Ready.ShouldBe(("someone/some-repo", 50));
        github.Calls.ShouldBe(["find", "update", "ready"]);
        github.Updated.ShouldHaveSingleItem().Body.ShouldContain("## What the run did", Case.Sensitive);
        result.PullRequestNumber.ShouldBe(50);
        result.PullRequestUrl.ShouldBe("https://github.com/someone/some-repo/pull/50");
        result.Detail.ShouldContain("marked pull request #50 ready", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_DraftAlreadyOpenAndBodyUpdateRefused_StillMarksItReady()
    {
        // The pull request exists and carries an earlier account of the run. A body one step stale
        // is not a reason to leave finished work marked as a draft.
        using var repository = await TempOriginRepository.NewAsync(Branch);

        await repository.CommitAsync("Change #35", "Landing.cs", "// the change\n");

        var github = new PretendPullRequests { RefuseUpdate = "GitHub said no." };
        var result = await Land(repository, github, Drafted);

        result.Succeeded.ShouldBeTrue();
        github.Ready.ShouldBe(("someone/some-repo", 50));
        github.Updated.ShouldBeEmpty();
    }

    [NeedsGitFact]
    public async Task RunAsync_DraftAlreadyOpenAndMarkReadyRefused_SaysTheWorkIsOnGitHub()
    {
        using var repository = await TempOriginRepository.NewAsync(Branch);

        await repository.CommitAsync("Change #35", "Landing.cs", "// the change\n");

        var github = new PretendPullRequests { RefuseReady = "GitHub said no." };
        var result = await Land(repository, github, Drafted);

        result.Succeeded.ShouldBeFalse();

        // The distinction that matters: the branch and the pull request are both on GitHub, and
        // only the last act — asking for review — is missing.
        (await repository.OriginHasBranchAsync(Branch)).ShouldBeTrue();
        result.Detail.ShouldContain("is on GitHub", Case.Sensitive);
        result.Detail.ShouldContain("could not be marked ready", Case.Sensitive);
        result.Detail.ShouldContain("GitHub said no.", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_AdoptedAndMarkReadyRefused_KeepsTheNumber()
    {
        // The pull request was found rather than opened, so the run did not hold its number yet.
        // The failure carries it, or the board loses its link and Discard cannot close it (#194).
        using var repository = await TempOriginRepository.NewAsync(Branch);

        await repository.CommitAsync("Change #35", "Landing.cs", "// the change\n");

        var github = new PretendPullRequests
        {
            Found = new PullRequest(50, "https://github.com/someone/some-repo/pull/50"),
            RefuseReady = "GitHub said no.",
        };

        var result = await Land(repository, github);

        result.Succeeded.ShouldBeFalse();
        result.PullRequestNumber.ShouldBe(50);
        result.PullRequestUrl.ShouldBe("https://github.com/someone/some-repo/pull/50");
        result.Detail.ShouldContain("could not be marked ready", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_PublishingRunsOutOfTime_FailsWithTheSentenceAndKeepsTheNumber()
    {
        using var repository = await TempOriginRepository.NewAsync(Branch);

        await repository.CommitAsync("Change #35", "Landing.cs", "// the change\n");

        var clock = new FakeTimeProvider();
        var readying = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var github = new PretendPullRequests
        {
            Found = new PullRequest(50, "https://github.com/someone/some-repo/pull/50"),
            WhenReady = async token =>
            {
                readying.TrySetResult();

                await Task.Delay(Timeout.Infinite, token);
            },
        };

        var landing = Land(
            repository,
            github,
            options: new RunOptions { LandLimitMinutes = 45 },
            time: clock);

        await readying.Task.WaitAsync(TimeSpan.FromSeconds(10));

        clock.Advance(TimeSpan.FromMinutes(45));

        var result = await landing.WaitAsync(TimeSpan.FromSeconds(10));

        result.Succeeded.ShouldBeFalse();
        result.Detail.ShouldBe("Landing ran out of time after 45 minutes. Retry it to try again.");
        result.PullRequestNumber.ShouldBe(50);
        result.PullRequestUrl.ShouldBe("https://github.com/someone/some-repo/pull/50");
    }

    [NeedsGitFact]
    public async Task RunAsync_LookingForAnOpenPullRequestRefused_OpensNoneAndSaysTheWorkIsOnGitHub()
    {
        // Opening without looking could make a second pull request for the same branch, so a find
        // that failed fails landing rather than guessing (#194).
        using var repository = await TempOriginRepository.NewAsync(Branch);

        await repository.CommitAsync("Change #35", "Landing.cs", "// the change\n");

        var github = new PretendPullRequests { RefuseFind = "GitHub said no." };

        var result = await Land(repository, github);

        result.Succeeded.ShouldBeFalse();
        github.Calls.ShouldBe(["find"]);
        result.PullRequestNumber.ShouldBeNull();
        (await repository.OriginHasBranchAsync(Branch)).ShouldBeTrue();
        result.Detail.ShouldContain("is on GitHub", Case.Sensitive);
        result.Detail.ShouldContain("could not be looked for", Case.Sensitive);
        result.Detail.ShouldContain("GitHub said no.", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_DraftAlreadyOpenNothingChanged_ClosesItAndSaysSo()
    {
        using var repository = await TempOriginRepository.NewAsync(Branch);

        // A commit with no diff in it — exactly what a run that thought about a card and changed
        // nothing is left holding.
        await repository.CommitAsync("Plan #35 — Land a finished run as a pull request");

        var github = new PretendPullRequests();
        var result = await Land(repository, github, Drafted);

        // Not a failure, and not an open draft left behind asking somebody to review nothing.
        result.Succeeded.ShouldBeTrue();
        github.Asked.ShouldBeNull();
        github.Closed.ShouldBe(("someone/some-repo", 50));
        result.Detail.ShouldContain("draft pull request was closed", Case.Sensitive);
        result.Detail.ShouldContain("exactly as it started", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_DraftAlreadyOpenNothingChangedAndCloseRefused_FailsWithTheReason()
    {
        using var repository = await TempOriginRepository.NewAsync(Branch);

        await repository.CommitAsync("Plan #35 — Land a finished run as a pull request");

        var github = new PretendPullRequests { RefuseClose = "GitHub said no." };
        var result = await Land(repository, github, Drafted);

        // An open draft nobody will finish is worse than a failed run that says why.
        result.Succeeded.ShouldBeFalse();
        github.Closed.ShouldBeNull();
        result.Detail.ShouldContain("could not be closed", Case.Sensitive);
        result.Detail.ShouldContain("GitHub said no.", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckFailed_PublishesNothing()
    {
        using var repository = await TempOriginRepository.NewAsync(Branch);

        await repository.CommitAsync("Change #35", "Landing.cs", "// broken\n");

        var github = new PretendPullRequests();

        var result = await Land(
            repository,
            github,
            run => run.Failed(3, "The check step failed: two tests fail."));

        result.Succeeded.ShouldBeFalse();
        github.Asked.ShouldBeNull();
        (await repository.OriginHasBranchAsync(Branch)).ShouldBeFalse("a failed run's branch was pushed");
        result.Detail.ShouldContain("check step failed", Case.Sensitive);
        result.Detail.ShouldContain("is on GitHub without a pull request", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_StepInterrupted_PublishesNothing()
    {
        // Any ending before landing refuses it, not only a failure: an interrupted Check has not
        // judged the change.
        using var repository = await TempOriginRepository.NewAsync(Branch);

        await repository.CommitAsync("Change #35", "Landing.cs", "// unchecked\n");

        var github = new PretendPullRequests();

        var result = await Land(
            repository,
            github,
            run => run.Interrupted(3, "The application stopped before the step finished."));

        result.Succeeded.ShouldBeFalse();
        github.Asked.ShouldBeNull();
        (await repository.OriginHasBranchAsync(Branch)).ShouldBeFalse("an interrupted run's branch was pushed");
        result.Detail.ShouldContain("check step was interrupted", Case.Sensitive);
        result.Detail.ShouldContain("is on GitHub without a pull request", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_StepNotRun_PublishesNothingAndSaysItHasNotRun()
    {
        // A step still waiting never ran, which is not the same as one that has not finished yet.
        using var repository = await TempOriginRepository.NewAsync(Branch);

        await repository.CommitAsync("Change #35", "Landing.cs", "// unchecked\n");

        var github = new PretendPullRequests();

        var result = await Land(
            repository,
            github,
            run => run.WithStep(3, step => step with { State = RunStepState.Waiting, FinishedAt = null, Detail = null }));

        result.Succeeded.ShouldBeFalse();
        github.Asked.ShouldBeNull();
        (await repository.OriginHasBranchAsync(Branch)).ShouldBeFalse("a run with a step not run had its branch pushed");
        result.Detail.ShouldContain("check step has not run", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_PullRequestRefused_SaysBranchIsOnGitHub()
    {
        using var repository = await TempOriginRepository.NewAsync(Branch);

        await repository.CommitAsync("Change #35", "Landing.cs", "// the change\n");

        var github = new PretendPullRequests { Refuse = "GitHub said no." };
        var result = await Land(repository, github);

        result.Succeeded.ShouldBeFalse();

        // The distinction that matters: everything the run did is already on GitHub, and only the
        // request to review it is missing. On a board this would otherwise be indistinguishable
        // from a push that failed and lost the lot.
        (await repository.OriginHasBranchAsync(Branch)).ShouldBeTrue();
        result.Detail.ShouldContain("is on GitHub", Case.Sensitive);
        result.Detail.ShouldContain("GitHub said no.", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_RunHasRecord_OpensPullRequestBeforeClearingIt()
    {
        using var repository = await TempOriginRepository.NewAsync(Branch);

        await RecordOnBranchAsync(repository, NewRun(repository));
        await repository.CommitAsync("Change #35", "Landing.cs", "// the change\n");

        var presentWhenAsked = false;
        var commitsWhenAsked = 0;

        var github = new PretendPullRequests
        {
            WhenAsked = async () =>
            {
                presentWhenAsked = File.Exists(RecordPath(repository));
                commitsWhenAsked = await repository.CommitCountAsync();
            },
        };

        var result = await Land(repository, github);

        result.Succeeded.ShouldBeTrue();

        // The ordering is the whole point: had the pull request failed to open, the run's account
        // of itself would still have been on the branch for somebody to read.
        presentWhenAsked.ShouldBeTrue("the record was cleared away before the pull request existed");

        // Gone afterwards, in exactly one commit that says so and touches nothing else. Because it
        // is added partway along the branch and removed before the end, the pull request's overall
        // diff shows nothing for it at all.
        File.Exists(RecordPath(repository)).ShouldBeFalse();
        (await repository.CommitCountAsync()).ShouldBe(commitsWhenAsked + 1);
        (await repository.MessageOfHeadAsync()).ShouldContain("Remove the run record now that #50 carries it", Case.Sensitive);
        (await repository.FilesInHeadAsync()).ShouldBe(".kncode/runs/0badcafe.md");
    }

    [NeedsGitFact]
    public async Task RunAsync_RunHasStepFiles_ClearsThemWithTheRecord()
    {
        using var repository = await TempOriginRepository.NewAsync(Branch);
        var run = NewRun(repository);

        await RecordOnBranchAsync(repository, run);
        await repository.CommitAsync(
            "Plan #35 — Land a finished run as a pull request",
            ".kncode/runs/0badcafe/002-plan-claude.md",
            "1. The plan.\n");
        await repository.CommitAsync("Change #35", "Landing.cs", "// the change\n");

        var github = new PretendPullRequests();
        var result = await Land(repository, github);

        result.Succeeded.ShouldBeTrue();

        // The folder and the page go together, in one commit, so the pull request's overall diff
        // shows nothing of either.
        File.Exists(RecordPath(repository)).ShouldBeFalse();
        Directory.Exists(Path.Combine(repository.Directory, ".kncode", "runs", "0badcafe")).ShouldBeFalse();

        var cleared = await repository.FilesInHeadAsync();

        cleared.ShouldContain(".kncode/runs/0badcafe.md", Case.Sensitive);
        cleared.ShouldContain(".kncode/runs/0badcafe/002-plan-claude.md", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_StepFolderDeletedFromDisk_ClearsItFromTheBranchAnyway()
    {
        // The agent may have deleted the folder itself — the tampering the read-from-the-commit
        // design exists to defend against. What the cleanup commit has to clear is what the branch
        // carries, not what happens to be on disk at that moment.
        using var repository = await TempOriginRepository.NewAsync(Branch);
        var run = NewRun(repository);

        await RecordOnBranchAsync(repository, run);
        await repository.CommitAsync(
            "Plan #35 — Land a finished run as a pull request",
            ".kncode/runs/0badcafe/002-plan-claude.md",
            "1. The plan.\n");
        await repository.CommitAsync("Change #35", "Landing.cs", "// the change\n");

        Directory.Delete(Path.Combine(repository.Directory, ".kncode", "runs", "0badcafe"), recursive: true);

        var github = new PretendPullRequests();
        var result = await Land(repository, github);

        result.Succeeded.ShouldBeTrue();
        (await repository.FilesInHeadAsync()).ShouldContain(".kncode/runs/0badcafe/002-plan-claude.md", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_PullRequestRefused_KeepsRecord()
    {
        using var repository = await TempOriginRepository.NewAsync(Branch);

        await RecordOnBranchAsync(repository, NewRun(repository));
        await repository.CommitAsync("Change #35", "Landing.cs", "// the change\n");

        var github = new PretendPullRequests { Refuse = "GitHub said no." };
        var result = await Land(repository, github);

        result.Succeeded.ShouldBeFalse();

        // Nobody has been asked to review the work, so the readable account of it has to stay
        // where the only person who might look for it would find it.
        File.Exists(RecordPath(repository)).ShouldBeTrue("the record was cleared away by a failed landing");
        (await repository.OriginHasBranchAsync(Branch)).ShouldBeTrue();
    }

    [NeedsGitFact]
    public async Task RunAsync_OnlyRecordCommitted_OpensNothing()
    {
        using var repository = await TempOriginRepository.NewAsync(Branch);

        // The only thing committed on this branch is the run's own record. That is the tool's
        // bookkeeping rather than work the run did, so the run ended exactly where it started and
        // there is nothing for anyone to review.
        await RecordOnBranchAsync(repository, NewRun(repository));

        var github = new PretendPullRequests();
        var result = await Land(repository, github);

        result.Succeeded.ShouldBeTrue();
        result.PullRequestNumber.ShouldBeNull();
        github.Asked.ShouldBeNull();
        result.Detail.ShouldContain("exactly as it started", Case.Sensitive);
        (await repository.OriginHasBranchAsync(Branch)).ShouldBeFalse("a branch with nothing in it was pushed");
    }

    [NeedsGitFact]
    public async Task RunAsync_BranchCarriesAMergeOfTheBase_MeasuresOnlyThisRunsChange()
    {
        // A Resolve merges the base into the branch. Measuring from the stored base commit would
        // count the base's own changes as this run's; measuring from the merge base with the base
        // branch counts only the run's work.
        using var repository = await TempOriginRepository.NewAsync(Branch);

        await repository.CommitAsync("Change #35", "ours.txt", "one\n");
        await repository.AdvanceBaseAsync("theirs.txt", "one\ntwo\nthree\nfour\nfive\n");

        await repository.Git.RunAsync(repository.Directory, ["fetch", "origin"]);
        await repository.Git.RunAsync(
            repository.Directory,
            ["merge", "--no-ff", "origin/main", "--message", "Merge the base"]);

        var github = new PretendPullRequests();
        var result = await Land(repository, github);

        result.Succeeded.ShouldBeTrue();
        result.Detail.ShouldContain("1 file, 1 lines added and 0 removed", Case.Sensitive);
        github.Asked!.Body.ShouldContain("1 file, 1 lines added and 0 removed", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_LockedFileDiffersFromAllowed_PublishesNothingAndNamesIt()
    {
        var (repository, run) = await LockedFileRunAsync();
        using var _ = repository;

        var github = new PretendPullRequests();
        var result = await Land(
            repository,
            github,
            r => run,
            lockedFiles: new LockedFilesGuard(repository.Git));

        result.Succeeded.ShouldBeFalse();
        result.Detail.ShouldBe(
            "Nothing was published, because the locked files CLAUDE.md differ from the version the "
            + "person allowed. Retry Land to be asked about them.");
        github.Calls.ShouldBeEmpty();
        (await repository.OriginHasBranchAsync(Branch)).ShouldBeFalse("a held change was published");
    }

    [NeedsGitFact]
    public async Task RunAsync_LockedFileDiffersFromAllowed_DoesNotMarkItsDraftReady()
    {
        var (repository, run) = await LockedFileRunAsync();
        using var _ = repository;

        var github = new PretendPullRequests();
        var result = await Land(
            repository,
            github,
            r => Drafted(run),
            lockedFiles: new LockedFilesGuard(repository.Git));

        result.Succeeded.ShouldBeFalse();
        github.Ready.ShouldBeNull();
        github.Calls.ShouldBeEmpty();
    }

    [NeedsGitFact]
    public async Task RunAsync_LockedFileDiffersFromAllowed_DoesNotFinishAnAdoptedPullRequest()
    {
        var (repository, run) = await LockedFileRunAsync();
        using var _ = repository;

        var github = new PretendPullRequests
        {
            Found = new PullRequest(50, "https://github.com/someone/some-repo/pull/50"),
        };

        var result = await Land(
            repository,
            github,
            r => run,
            lockedFiles: new LockedFilesGuard(repository.Git));

        result.Succeeded.ShouldBeFalse();
        github.Ready.ShouldBeNull();
        github.Calls.ShouldBeEmpty();
    }

    private static readonly IRunRecordFile Record = new RunRecordFile(NullLogger<RunRecordFile>.Instance);

    /// <summary>The run as landing meets it when the draft already opened mid-run (#144).</summary>
    private static Run Drafted(Run run) => run with
    {
        PullRequestNumber = 50,
        PullRequestUrl = "https://github.com/someone/some-repo/pull/50",
    };

    private static Run NewRun(TempOriginRepository repository) => (BareRun(
            RunStepKind.Prepare,
            RunStepKind.Plan,
            RunStepKind.Edit,
            RunStepKind.Check,
            RunStepKind.Land) with
        {
            Branch = repository.Branch,
            Directory = repository.Directory,
            BaseBranch = "main",
            BaseCommit = repository.BaseCommit,
        })
        .Succeeded(0, "Copied the repository and cut a branch.")
        .Succeeded(1, "Read the card and wrote a plan in 12s.")
        .Succeeded(2, "Changed 1 file, 1 line added and 0 removed in 30s.")
        .Succeeded(3, "The build and tests passed.");

    /// <summary>
    /// A run with no working copy behind it, carrying exactly these steps, for the reviewer
    /// section's own rules rather than for a repository.
    /// </summary>
    private static Run BareRun(params RunStepKind[] kinds) =>
        RunBuilder.WithSteps(kinds.Select(StepBuilder.Of).ToArray())
            .Identified("0badcafe")
            .ForCard(35, "Land a finished run as a pull request")
            .Build();

    /// <summary>The steps these kinds make, named for their kinds as a new run's are.</summary>
    private static IReadOnlyList<RunStep> Steps(params RunStepKind[] kinds) =>
        Workflow.NewSteps(WorkflowStepsBuilder.OfKinds(kinds));

    /// <summary>The run's steps replaced with these kinds, every one of them finished.</summary>
    private static Run WithWorkflow(Run run, params RunStepKind[] kinds) =>
        run with
        {
            Steps = [.. Steps(kinds).Select(step => step with
            {
                State = RunStepState.Succeeded,
                Detail = $"The {step.Name.ToLowerInvariant()} step went fine.",
            })],
        };

    /// <summary>Where the run's own record sits inside the working copy.</summary>
    private static string RecordPath(TempOriginRepository repository) =>
        Path.Combine(repository.Directory, ".kncode", "runs", "0badcafe.md");

    /// <summary>Puts the run's record on the branch, the way an agent step would have.</summary>
    private static async Task RecordOnBranchAsync(TempOriginRepository repository, Run run)
    {
        await Record.WriteAsync(run, repository.Directory);
        await repository.Git.RunAsync(repository.Directory, ["add", "--", Record.PathOf(run)]);
        await repository.CommitAsync("Plan #35 — Land a finished run as a pull request");
    }

    private static async Task<LandingResult> Land(
        TempOriginRepository repository,
        IPullRequestClient github,
        Func<Run, Run>? adjust = null,
        IStepCommits? commits = null,
        RunOptions? options = null,
        TimeProvider? time = null,
        ILockedFilesGuard? lockedFiles = null)
    {
        var run = NewRun(repository);
        var stepCommits = commits ?? repository.Commits;

        var landing = new LandingStep(
            repository.Git,
            stepCommits,
            Record,
            github,
            new PullRequestWords(stepCommits, NullLogger<PullRequestWords>.Instance),
            new FixedOptions<RunOptions>(options ?? new RunOptions()),
            time ?? TimeProvider.System,
            NullLogger<LandingStep>.Instance,
            lockedFiles);

        return await landing.RunAsync(adjust is null ? run : adjust(run));
    }

    /// <summary>A run whose branch changes CLAUDE.md after the base locked it.</summary>
    private static async Task<(TempOriginRepository Repository, Run Run)> LockedFileRunAsync()
    {
        var repository = await TempOriginRepository.NewAsync(Branch);

        await repository.AdvanceBaseAsync(LockedFiles.ListPath, "[locked]\nCLAUDE.md\n");
        await repository.AdvanceBaseAsync("CLAUDE.md", "rules\n");
        await repository.Git.RunAsync(repository.Directory, ["fetch", "origin"]);
        await repository.Git.RunAsync(repository.Directory, ["merge", "--ff-only", "origin/main"]);

        await repository.WriteAsync("CLAUDE.md", "rules, changed\n");
        await repository.CommitAsync("Change #35", "CLAUDE.md", "rules, changed\n");

        return (repository, NewRun(repository));
    }

    /// <summary>Commits that work until the assumptions are read, where git cannot be started.</summary>
    /// <remarks>
    /// The only way to reach the landing step's assumptions guard: a real repository cannot get
    /// there, because the failure that would stop the read stops the measure and the push first.
    /// </remarks>
    private sealed class CommitsThatCannotShow(IStepCommits real) : DelegatingStepCommits(real)
    {
        public override Task<string> FileAsync(
            string directory, string commit, string path, CancellationToken cancellationToken = default) =>
            throw new GitCommandException("git could not be started", GitFailure.CouldNotRunGit);
    }
}
