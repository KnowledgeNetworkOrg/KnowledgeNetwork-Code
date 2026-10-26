using KnowledgeNetwork.Orchestration.GitHub;
using KnowledgeNetwork.Orchestration.Runs.BranchRecord;
using KnowledgeNetwork.Orchestration.Runs.PullRequestText;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.Runs.StepRunning;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.IntegrationTests.Runs.StepRunning;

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
    private const string Branch = "run/35-land-a-finished-run-0badcafe";

    [NeedsGitFact]
    public async Task RunAsync_RunChangedFiles_PushesAndOpensLinkedPullRequest()
    {
        // A real push reaches the origin, and the title, head, base and closing line reach the request.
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
    public async Task RunAsync_RunHasStepFiles_ClearsThemWithTheRecord()
    {
        // The clearing commit really takes the record and the steps' folder off the pushed branch.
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
        // Landing and the real locked-file guard meet: the guard reads the run and the list off a
        // real working copy, and landing publishes nothing when they disagree.
        var repository = await LockedFileRunAsync();
        using var _ = repository;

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
        (await repository.OriginHasBranchAsync(Branch)).ShouldBeFalse("a held change was published");
    }

    private static readonly IRunRecordFile Record = new RunRecordFile(NullLogger<RunRecordFile>.Instance);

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

    /// <summary>A run with no working copy behind it, carrying exactly these steps.</summary>
    private static Run BareRun(params RunStepKind[] kinds) =>
        RunBuilder.WithSteps(kinds.Select(StepBuilder.Of).ToArray())
            .Identified("0badcafe")
            .ForCard(35, "Land a finished run as a pull request")
            .Build();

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

    /// <summary>A run whose branch changes CLAUDE.md after the base locked it.</summary>
    private static async Task<TempOriginRepository> LockedFileRunAsync()
    {
        var repository = await TempOriginRepository.NewAsync(Branch);

        await repository.AdvanceBaseAsync(LockedFiles.ListPath, "[locked]\nCLAUDE.md\n");
        await repository.AdvanceBaseAsync("CLAUDE.md", "rules\n");
        await repository.Git.RunAsync(repository.Directory, ["fetch", "origin"]);
        await repository.Git.RunAsync(repository.Directory, ["merge", "--ff-only", "origin/main"]);

        await repository.WriteAsync("CLAUDE.md", "rules, changed\n");
        await repository.CommitAsync("Change #35", "CLAUDE.md", "rules, changed\n");

        return repository;
    }
}
