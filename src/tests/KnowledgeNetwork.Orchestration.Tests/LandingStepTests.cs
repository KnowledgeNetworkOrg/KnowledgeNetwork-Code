using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.GitHub;
using KnowledgeNetwork.Orchestration.Runs;
using Microsoft.Extensions.Logging.Abstractions;

namespace KnowledgeNetwork.Orchestration.Tests;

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

        Assert.True(result.Succeeded);
        Assert.True(await repository.OriginHasBranchAsync(Branch), "the branch never reached the remote");

        Assert.NotNull(github.Asked);
        Assert.Equal(Branch, github.Asked.Head);
        Assert.Equal("main", github.Asked.Base);
        Assert.Equal("Land a finished run as a pull request", github.Asked.Title);

        // The one line GitHub itself reads: it is what links the pull request to the card, and
        // what closes the issue on merge without this tool ever writing to the board.
        Assert.Contains("Closes #35", github.Asked.Body);

        Assert.Equal(50, result.PullRequestNumber);
        Assert.Equal("https://github.com/someone/some-repo/pull/50", result.PullRequestUrl);
        Assert.Contains("pull request #50", result.Detail);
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

        await Land(repository, github, _ => run
            .Recording(1, plan, null)
            .Recording(2, edit, null));

        var body = github.Asked!.Body;

        // The assumptions list is this project's answer to an agent that is never allowed to stop
        // and ask: it guesses, and writes the guess down where a reviewer will be.
        Assert.Contains("the card meant an ordinary pull request rather than a draft", body);

        // "Assumptions: none" is the agent answering honestly and is worth nothing to a reviewer,
        // so it must not turn into an empty bullet that looks like a finding.
        Assert.DoesNotContain("- none", body);
    }

    [NeedsGitFact]
    public async Task RunAsync_StepsHaveNoFiles_RecordsNothingAssumed()
    {
        // An old run has no files, and a step without one contributes nothing rather than an error.
        using var repository = await TempOriginRepository.NewAsync(Branch);

        await repository.CommitAsync("Change #35", "Landing.cs", "// the change\n");

        var github = new PretendPullRequests();

        await Land(repository, github);

        Assert.Contains("It recorded nothing that it had to guess at.", github.Asked!.Body);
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

        Assert.True(result.Succeeded);
        Assert.NotNull(github.Asked);
        Assert.Equal(50, result.PullRequestNumber);

        // The assumptions list is empty, which is the loss this guard accepts in exchange for not
        // reporting a run that is already public as a failure.
        Assert.Contains("It recorded nothing that it had to guess at.", github.Asked!.Body);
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

        Assert.DoesNotContain("What the reviewer found", github.Asked!.Body);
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
                .Recording(3, first, null)
                .Recording(5, second, null));

        var body = github.Asked!.Body;

        Assert.Contains("## What the reviewer found", body);
        Assert.Contains("**MINOR**", body);
        Assert.Contains("The second round's optional finding.", body);
        Assert.Contains("<details><summary>Optional findings</summary>", body);

        Assert.DoesNotContain("**REVISE**", body);
        Assert.DoesNotContain("The card's Done-when line is not implemented.", body);
        Assert.DoesNotContain("The first round's optional finding.", body);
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
                .Recording(3, review, null));

        var body = github.Asked!.Body;

        Assert.Contains("**REVISE**", body);
        Assert.Contains("An edit step ran after this review; its commit says which findings it fixed.", body);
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
                .Recording(3, review, null));

        var body = github.Asked!.Body;
        var reviewerSection = body[
            body.IndexOf("## What the reviewer found", StringComparison.Ordinal)
            ..body.IndexOf("## What the agent assumed", StringComparison.Ordinal)];
        var fences = reviewerSection
            .Split('\n')
            .Count(line => line.TrimStart().StartsWith("```", StringComparison.Ordinal));

        // An odd number of fences means the reviewer's block is still open where the assumptions
        // section starts, and every word below it would render as code.
        Assert.Equal(0, fences % 2);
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

        Assert.Contains("The agent claude did this card", body);
        Assert.DoesNotContain("a coding agent", body);
        Assert.Contains("- **plan** (claude) —", body);
        Assert.Contains("- **check** (claude) —", body);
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

        Assert.Contains("The agents claude and opencode did this card", body);

        // Each agent step names its own agent, so the list still reads right when a review runs as a
        // different agent from the one that wrote the code.
        Assert.Contains("- **plan** (claude) —", body);
        Assert.Contains("- **edit** (opencode) —", body);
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

        Assert.Contains("The agent claude did this card", body);
        Assert.Contains("- **plan** (claude) —", body);
        Assert.Contains("- **edit** (claude · sonnet) —", body);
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

        Assert.Contains("- **edit** (opencode 1.18.31 · opencode/deepseek-v4) —", body);
        Assert.DoesNotContain("effort", body);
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
        Assert.True(result.Succeeded);
        Assert.Null(result.PullRequestNumber);
        Assert.Null(github.Asked);
        Assert.False(await repository.OriginHasBranchAsync(Branch), "a branch with nothing in it was pushed");

        Assert.Contains("No pull request was opened", result.Detail);
        Assert.Contains("exactly as it started", result.Detail);
        Assert.Contains("is on GitHub without a pull request", result.Detail);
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

        Assert.True(result.Succeeded);

        Assert.Null(github.Asked);
        Assert.Equal(("someone/some-repo", 50), github.Ready);

        // The body is rebuilt before the draft is marked ready, so the account a person reads at
        // the end is the last one written.
        Assert.Equal(["update", "ready"], github.Calls);
        Assert.Contains("## What the run did", Assert.Single(github.Updated).Body);

        Assert.Equal(50, result.PullRequestNumber);
        Assert.Equal("https://github.com/someone/some-repo/pull/50", result.PullRequestUrl);
        Assert.Contains("marked pull request #50 ready", result.Detail);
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

        Assert.True(result.Succeeded);
        Assert.Null(github.Asked);
        Assert.Equal(("someone/some-repo", 50), github.Ready);
        Assert.Equal(["find", "update", "ready"], github.Calls);
        Assert.Contains("## What the run did", Assert.Single(github.Updated).Body);
        Assert.Equal(50, result.PullRequestNumber);
        Assert.Equal("https://github.com/someone/some-repo/pull/50", result.PullRequestUrl);
        Assert.Contains("marked pull request #50 ready", result.Detail);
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

        Assert.True(result.Succeeded);
        Assert.Equal(("someone/some-repo", 50), github.Ready);
        Assert.Empty(github.Updated);
    }

    [NeedsGitFact]
    public async Task RunAsync_DraftAlreadyOpenAndMarkReadyRefused_SaysTheWorkIsOnGitHub()
    {
        using var repository = await TempOriginRepository.NewAsync(Branch);

        await repository.CommitAsync("Change #35", "Landing.cs", "// the change\n");

        var github = new PretendPullRequests { RefuseReady = "GitHub said no." };
        var result = await Land(repository, github, Drafted);

        Assert.False(result.Succeeded);

        // The distinction that matters: the branch and the pull request are both on GitHub, and
        // only the last act — asking for review — is missing.
        Assert.True(await repository.OriginHasBranchAsync(Branch));
        Assert.Contains("is on GitHub", result.Detail);
        Assert.Contains("could not be marked ready", result.Detail);
        Assert.Contains("GitHub said no.", result.Detail);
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

        Assert.False(result.Succeeded);
        Assert.Equal(50, result.PullRequestNumber);
        Assert.Equal("https://github.com/someone/some-repo/pull/50", result.PullRequestUrl);
        Assert.Contains("could not be marked ready", result.Detail);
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

        Assert.False(result.Succeeded);
        Assert.Equal(["find"], github.Calls);
        Assert.Null(result.PullRequestNumber);
        Assert.True(await repository.OriginHasBranchAsync(Branch));
        Assert.Contains("is on GitHub", result.Detail);
        Assert.Contains("could not be looked for", result.Detail);
        Assert.Contains("GitHub said no.", result.Detail);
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
        Assert.True(result.Succeeded);
        Assert.Null(github.Asked);
        Assert.Equal(("someone/some-repo", 50), github.Closed);
        Assert.Contains("draft pull request was closed", result.Detail);
        Assert.Contains("exactly as it started", result.Detail);
    }

    [NeedsGitFact]
    public async Task RunAsync_DraftAlreadyOpenNothingChangedAndCloseRefused_FailsWithTheReason()
    {
        using var repository = await TempOriginRepository.NewAsync(Branch);

        await repository.CommitAsync("Plan #35 — Land a finished run as a pull request");

        var github = new PretendPullRequests { RefuseClose = "GitHub said no." };
        var result = await Land(repository, github, Drafted);

        // An open draft nobody will finish is worse than a failed run that says why.
        Assert.False(result.Succeeded);
        Assert.Null(github.Closed);
        Assert.Contains("could not be closed", result.Detail);
        Assert.Contains("GitHub said no.", result.Detail);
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

        Assert.False(result.Succeeded);
        Assert.Null(github.Asked);
        Assert.False(await repository.OriginHasBranchAsync(Branch), "a failed run's branch was pushed");
        Assert.Contains("check step failed", result.Detail);
        Assert.Contains("is on GitHub without a pull request", result.Detail);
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

        Assert.False(result.Succeeded);
        Assert.Null(github.Asked);
        Assert.False(await repository.OriginHasBranchAsync(Branch), "an interrupted run's branch was pushed");
        Assert.Contains("check step was interrupted", result.Detail);
        Assert.Contains("is on GitHub without a pull request", result.Detail);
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

        Assert.False(result.Succeeded);
        Assert.Null(github.Asked);
        Assert.False(await repository.OriginHasBranchAsync(Branch), "a run with a step not run had its branch pushed");
        Assert.Contains("check step has not run", result.Detail);
    }

    [NeedsGitFact]
    public async Task RunAsync_PullRequestRefused_SaysBranchIsOnGitHub()
    {
        using var repository = await TempOriginRepository.NewAsync(Branch);

        await repository.CommitAsync("Change #35", "Landing.cs", "// the change\n");

        var github = new PretendPullRequests { Refuse = "GitHub said no." };
        var result = await Land(repository, github);

        Assert.False(result.Succeeded);

        // The distinction that matters: everything the run did is already on GitHub, and only the
        // request to review it is missing. On a board this would otherwise be indistinguishable
        // from a push that failed and lost the lot.
        Assert.True(await repository.OriginHasBranchAsync(Branch));
        Assert.Contains("is on GitHub", result.Detail);
        Assert.Contains("GitHub said no.", result.Detail);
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

        Assert.True(result.Succeeded);

        // The ordering is the whole point: had the pull request failed to open, the run's account
        // of itself would still have been on the branch for somebody to read.
        Assert.True(presentWhenAsked, "the record was cleared away before the pull request existed");

        // Gone afterwards, in exactly one commit that says so and touches nothing else. Because it
        // is added partway along the branch and removed before the end, the pull request's overall
        // diff shows nothing for it at all.
        Assert.False(File.Exists(RecordPath(repository)));
        Assert.Equal(commitsWhenAsked + 1, await repository.CommitCountAsync());
        Assert.Contains("Remove the run record now that #50 carries it", await repository.MessageOfHeadAsync());
        Assert.Equal(".kncode/runs/0badcafe.md", await repository.FilesInHeadAsync());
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

        Assert.True(result.Succeeded);

        // The folder and the page go together, in one commit, so the pull request's overall diff
        // shows nothing of either.
        Assert.False(File.Exists(RecordPath(repository)));
        Assert.False(Directory.Exists(Path.Combine(repository.Directory, ".kncode", "runs", "0badcafe")));

        var cleared = await repository.FilesInHeadAsync();

        Assert.Contains(".kncode/runs/0badcafe.md", cleared);
        Assert.Contains(".kncode/runs/0badcafe/002-plan-claude.md", cleared);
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

        Assert.True(result.Succeeded);
        Assert.Contains(".kncode/runs/0badcafe/002-plan-claude.md", await repository.FilesInHeadAsync());
    }

    [NeedsGitFact]
    public async Task RunAsync_PullRequestRefused_KeepsRecord()
    {
        using var repository = await TempOriginRepository.NewAsync(Branch);

        await RecordOnBranchAsync(repository, NewRun(repository));
        await repository.CommitAsync("Change #35", "Landing.cs", "// the change\n");

        var github = new PretendPullRequests { Refuse = "GitHub said no." };
        var result = await Land(repository, github);

        Assert.False(result.Succeeded);

        // Nobody has been asked to review the work, so the readable account of it has to stay
        // where the only person who might look for it would find it.
        Assert.True(File.Exists(RecordPath(repository)), "the record was cleared away by a failed landing");
        Assert.True(await repository.OriginHasBranchAsync(Branch));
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

        Assert.True(result.Succeeded);
        Assert.Null(result.PullRequestNumber);
        Assert.Null(github.Asked);
        Assert.Contains("exactly as it started", result.Detail);
        Assert.False(await repository.OriginHasBranchAsync(Branch), "a branch with nothing in it was pushed");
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

        Assert.True(result.Succeeded);
        Assert.Contains("1 file, 1 lines added and 0 removed", result.Detail);
        Assert.Contains("1 file, 1 lines added and 0 removed", github.Asked!.Body);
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
    private static Run BareRun(params RunStepKind[] kinds) => new Run
    {
        Id = "0badcafe",
        Repository = "someone/some-repo",
        CardNumber = 35,
        CardTitle = "Land a finished run as a pull request",
        StartedAt = DateTimeOffset.UtcNow,
        Steps = Steps(kinds),
    };

    /// <summary>The steps these kinds make, named for their kinds as a new run's are.</summary>
    private static IReadOnlyList<RunStep> Steps(params RunStepKind[] kinds) =>
        Workflow.NewSteps(kinds.Select(kind => new WorkflowStep
        {
            Kind = kind,
            Name = kind.ToString(),
            Performer = Workflow.PerformerOf(kind),
        }));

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
        IStepCommits? commits = null)
    {
        var run = NewRun(repository);
        var stepCommits = commits ?? repository.Commits;

        var landing = new LandingStep(
            repository.Git,
            stepCommits,
            Record,
            github,
            new PullRequestWords(stepCommits, NullLogger<PullRequestWords>.Instance),
            NullLogger<LandingStep>.Instance);

        return await landing.RunAsync(adjust is null ? run : adjust(run));
    }

    /// <summary>Commits that work until the assumptions are read, where git cannot be started.</summary>
    /// <remarks>
    /// The only way to reach the landing step's assumptions guard: a real repository cannot get
    /// there, because the failure that would stop the read stops the measure and the push first.
    /// </remarks>
    private sealed class CommitsThatCannotShow(IStepCommits real) : IStepCommits
    {
        public Task<string> HeadAsync(string directory, CancellationToken cancellationToken = default) =>
            real.HeadAsync(directory, cancellationToken);

        public Task<bool> AnythingChangedAsync(string directory, CancellationToken cancellationToken = default) =>
            real.AnythingChangedAsync(directory, cancellationToken);

        public Task<DiffSize> MeasureAsync(
            string directory, string from, string to, CancellationToken cancellationToken = default) =>
            real.MeasureAsync(directory, from, to, cancellationToken);

        public Task<string> DiffAsync(
            string directory, string from, CancellationToken cancellationToken = default) =>
            real.DiffAsync(directory, from, cancellationToken);

        public Task<string> FileAsync(
            string directory, string commit, string path, CancellationToken cancellationToken = default) =>
            throw new GitCommandException("git could not be started", GitFailure.CouldNotRunGit);

        public Task<string> WriteAsync(StepCommitRequest request, CancellationToken cancellationToken = default) =>
            real.WriteAsync(request, cancellationToken);

        public Task RestoreAsync(string directory, string commit, CancellationToken cancellationToken = default) =>
            real.RestoreAsync(directory, commit, cancellationToken);

        public Task<bool> PushAsync(
            string directory, string branch, CancellationToken cancellationToken = default) =>
            real.PushAsync(directory, branch, cancellationToken);
    }
}
