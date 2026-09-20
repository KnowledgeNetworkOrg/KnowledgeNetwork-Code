using KnowledgeNetwork.Orchestration.GitHub;
using KnowledgeNetwork.Orchestration.Runs;
using Microsoft.Extensions.Logging.Abstractions;

namespace KnowledgeNetwork.Orchestration.Tests;

/// <summary>
/// The last step of a run: publishing what the other steps built.
/// </summary>
/// <remarks>
/// Two of these tests are about what landing <em>refuses</em> to do, and those are the ones worth
/// having. Opening a pull request for a run that changed nothing, or for a run that failed, is a
/// mistake nobody would notice from the board — it looks exactly like success until someone opens
/// it — so each refusal is checked against the real remote rather than against an intention.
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
    public async Task RunAsync_AgentWroteAssumptions_ListsThemInPullRequest()
    {
        using var repository = await TempOriginRepository.NewAsync(Branch);

        await repository.CommitAsync(
            "Plan #35 — Land a finished run as a pull request\n\n"
            + "1. Write the landing step.\n\n"
            + "Assumptions: none");

        await repository.CommitAsync(
            "Change #35 — Land a finished run as a pull request\n\n"
            + "Wrote the step.\n\n"
            + "**Assumptions:** the card meant an ordinary pull request rather than a draft",
            "Landing.cs",
            "// the change\n");

        var github = new PretendPullRequests();

        await Land(repository, github);

        var body = github.Asked!.Body;

        // The assumptions list is this project's answer to an agent that is never allowed to stop
        // and ask: it guesses, and writes the guess down where a reviewer will be.
        Assert.Contains("the card meant an ordinary pull request rather than a draft", body);

        // "Assumptions: none" is the agent answering honestly and is worth nothing to a reviewer,
        // so it must not turn into an empty bullet that looks like a finding.
        Assert.DoesNotContain("- none", body);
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

    private static readonly IRunRecordFile Record = new RunRecordFile(NullLogger<RunRecordFile>.Instance);

    private static Run NewRun(TempOriginRepository repository) => new Run
    {
        Id = "0badcafe",
        Repository = "someone/some-repo",
        CardNumber = 35,
        CardTitle = "Land a finished run as a pull request",
        StartedAt = DateTimeOffset.UtcNow,
        Steps = Workflow.Default.NewSteps(),
        Branch = repository.Branch,
        Directory = repository.Directory,
        BaseBranch = "main",
        BaseCommit = repository.BaseCommit,
    }
        .Succeeded(0, "Copied the repository and cut a branch.")
        .Succeeded(1, "Read the card and wrote a plan in 12s.")
        .Succeeded(2, "Changed 1 file, 1 line added and 0 removed in 30s.")
        .Succeeded(3, "The build and tests passed.");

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
        Func<Run, Run>? adjust = null)
    {
        var run = NewRun(repository);

        var landing = new LandingStep(
            repository.Git,
            repository.Commits,
            Record,
            github,
            NullLogger<LandingStep>.Instance);

        return await landing.RunAsync(adjust is null ? run : adjust(run));
    }
}
