using KnowledgeNetworkCode.Orchestration.GitHub;
using KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;
using KnowledgeNetworkCode.Orchestration.Runs.PullRequestText;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Runs.StepRunning;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Runs.StepRunning;

/// <summary>
/// The last step of a run: publishing what the other steps built, against a real remote and a real
/// working copy.
/// </summary>
/// <remarks>
/// Each test here proves a fit of real parts that only an integration test can show: the branch
/// reaching an origin, a push refusal, the clearing commit, the merge base, and landing meeting the
/// locked-file guard. Landing's own decisions are unit tests in the unit project.
/// </remarks>
public sealed class LandingStepTests
{
    [NeedsGitFact]
    public async Task RunAsync_RunChangedFiles_PushesAndOpensLinkedPullRequest()
    {
        // A real push reaches the origin, and the title, head, base and closing line reach the request.
        using var repository = await PreparedOriginRepository.NewAsync(
            PreparedOriginRepository.Shape.TheRunChangedAFile);

        var github = new PretendPullRequests();
        var result = await Land(repository, github);

        result.Succeeded.ShouldBeTrue();
        (await repository.OriginHasBranchAsync(repository.Branch))
            .ShouldBeTrue("the branch never reached the remote");

        github.Asked.ShouldNotBeNull();
        github.Asked.Head.ShouldBe(repository.Branch);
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
        using var repository = await PreparedOriginRepository.NewAsync(
            PreparedOriginRepository.Shape.TheRunChangedAFile);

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
    public async Task RunAsync_RunHasStepFiles_ClearsThemWithTheRecord()
    {
        // The clearing commit really takes the record and the steps' folder off the pushed branch.
        using var repository = await PreparedOriginRepository.NewAsync(
            PreparedOriginRepository.Shape.TheRunKeptItsRecordAndPlanWords);

        var github = new PretendPullRequests();
        var result = await Land(repository, github);

        result.Succeeded.ShouldBeTrue();

        // The folder and the page go together, in one commit, so the pull request's overall diff
        // shows nothing of either.
        File.Exists(Path.Combine(repository.Directory, ".kncode", "runs", "0badcafe.md")).ShouldBeFalse();
        Directory.Exists(Path.Combine(repository.Directory, ".kncode", "runs", "0badcafe")).ShouldBeFalse();

        var cleared = await repository.FilesInHeadAsync();

        cleared.ShouldContain(".kncode/runs/0badcafe.md", Case.Sensitive);
        cleared.ShouldContain(".kncode/runs/0badcafe/002-plan-claude.md", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_BranchCarriesAMergeOfTheBase_MeasuresOnlyThisRunsChange()
    {
        // A Resolve merges the base into the branch. Measuring from the stored base commit would
        // count the base's own changes as this run's; measuring from the merge base with the base
        // branch counts only the run's work.
        using var repository = await PreparedOriginRepository.NewAsync(
            PreparedOriginRepository.Shape.TheRunMergedTheBase);

        var github = new PretendPullRequests();
        var result = await Land(repository, github);

        result.Succeeded.ShouldBeTrue();
        result.Detail.ShouldContain("1 file, 1 lines added and 0 removed", Case.Sensitive);
        github.Asked!.Body.ShouldContain("1 file, 1 lines added and 0 removed", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_LockedFileDiffersFromAllowed_PublishesNothingAndNamesIt()
    {
        // Landing and the real locked-file guard meet: the guard reads the run and the list off a
        // real working copy, and landing publishes nothing when they disagree.
        using var repository = await PreparedOriginRepository.NewAsync(
            PreparedOriginRepository.Shape.TheRunChangedTheLockedFile);

        var github = new PretendPullRequests();
        var result = await Land(
            repository,
            github,
            lockedFiles: new LockedFilesGuard(repository.Git));

        result.Succeeded.ShouldBeFalse();
        result.Detail.ShouldBe(
            "Nothing was published, because the locked files CLAUDE.md differ from the version the "
            + "person allowed. Retry Land to be asked about them.");
        github.Calls.ShouldBeEmpty();
        (await repository.OriginHasBranchAsync(repository.Branch))
            .ShouldBeFalse("a held change was published");
    }

    private static readonly IRunRecordFile Record = new RunRecordFile(NullLogger<RunRecordFile>.Instance);

    private static Run NewRun(PreparedOriginRepository repository) => (BareRun(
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

    /// <summary>A run with no working copy behind it, carrying exactly these steps.</summary>
    private static Run BareRun(params RunStepKind[] kinds) =>
        RunBuilder.WithSteps(kinds.Select(StepBuilder.Of).ToArray())
            .Identified("0badcafe")
            .ForCard(35, "Land a finished run as a pull request")
            .Build();

    private static async Task<LandingResult> Land(
        PreparedOriginRepository repository,
        IPullRequestClient github,
        ILockedFilesGuard? lockedFiles = null)
    {
        var landing = new LandingStep(
            repository.Git,
            repository.Commits,
            Record,
            github,
            new PullRequestWords(repository.Commits, NullLogger<PullRequestWords>.Instance),
            new FixedOptions<RunOptions>(new RunOptions()),
            TimeProvider.System,
            NullLogger<LandingStep>.Instance,
            lockedFiles);

        return await landing.RunAsync(NewRun(repository));
    }
}
