using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.GitHub;
using KnowledgeNetwork.Orchestration.Processes;
using KnowledgeNetwork.Orchestration.Runs;
using Microsoft.Extensions.Logging.Abstractions;

namespace KnowledgeNetwork.Orchestration.Tests;

/// <summary>
/// A bare repository standing in for GitHub, with a working copy arranged exactly as a run's is.
/// </summary>
/// <remarks>
/// Real git on both ends, deliberately. Pushing is the one part of landing that cannot be checked
/// by reading the code: what matters is that the branch actually arrives somewhere else, and only
/// a real remote can answer that. A bare repository on disk is a remote in every sense git cares
/// about, and needs no network and no sign-in.
/// <para>
/// The working copy is a <b>worktree</b> hanging off a shared clone rather than a clone of its
/// own, because that is what a run is really given. A worktree keeps its remotes in the clone
/// rather than in itself, so "can this directory push?" is a genuinely different question there,
/// and it is the question that matters.
/// </para>
/// </remarks>
internal sealed class TempOriginRepository : IDisposable
{
    private TempOriginRepository(string root, string origin, string directory, IGitRunner git)
    {
        Root = root;
        Origin = origin;
        Directory = directory;
        Git = git;
    }

    private string Root { get; }

    /// <summary>The bare repository the working copy pushes to.</summary>
    public string Origin { get; }

    /// <summary>The working copy a run would have been given.</summary>
    public string Directory { get; }

    public IGitRunner Git { get; }

    public IStepCommits Commits => new StepCommits(Git, NullLogger<StepCommits>.Instance);

    /// <summary>The commit the run's branch was cut from.</summary>
    public string BaseCommit { get; private set; } = "";

    public string Branch { get; private set; } = "";

    public static async Task<TempOriginRepository> NewAsync(string branch)
    {
        var root = System.IO.Directory.CreateTempSubdirectory("kn-landing-").FullName;
        var origin = Path.Combine(root, "origin.git");
        var seed = Path.Combine(root, "seed");
        var cache = Path.Combine(root, "cache");
        var directory = Path.Combine(root, "work");
        var git = new GitRunner(new ProcessRunner(), NullLogger<GitRunner>.Instance);

        System.IO.Directory.CreateDirectory(origin);

        await git.RunAsync(origin, ["init", "--bare", "--initial-branch=main"]);

        // Something has to put a first commit at the far end before anything can be cut from it.
        await git.RunAsync(root, ["clone", origin, seed]);
        await Configure(git, seed);

        await File.WriteAllTextAsync(Path.Combine(seed, "README.md"), "start" + Environment.NewLine);

        await git.RunAsync(seed, ["add", "--all"]);
        await git.RunAsync(seed, ["commit", "--message", "First commit"]);
        await git.RunAsync(seed, ["push", "origin", "main"]);

        // From here this is the shape a run is really handed: one shared clone per repository with
        // nothing checked out in it, and one extra checked-out directory cut off it per run.
        await git.RunAsync(root, ["clone", "--no-checkout", origin, cache]);
        await Configure(git, cache);

        var head = await git.RunAsync(cache, ["rev-parse", "--verify", "refs/remotes/origin/main"]);
        var baseCommit = head.StandardOutput.Trim();

        await git.RunAsync(cache, ["worktree", "add", "-b", branch, directory, baseCommit]);

        return new TempOriginRepository(root, origin, directory, git)
        {
            BaseCommit = baseCommit,
            Branch = branch,
        };
    }

    /// <summary>
    /// Names the author locally, so the test does not depend on how this machine is configured and
    /// does not write that machine's identity into anything.
    /// </summary>
    private static async Task Configure(IGitRunner git, string directory)
    {
        await git.RunAsync(directory, ["config", "user.name", "Landing Test"]);
        await git.RunAsync(directory, ["config", "user.email", "tests@example.invalid"]);
    }

    /// <summary>Commits a change the way a step would, message and all.</summary>
    public async Task CommitAsync(string message, string? file = null, string contents = "")
    {
        if (file is not null)
        {
            await File.WriteAllTextAsync(Path.Combine(Directory, file), contents);
            await Git.RunAsync(Directory, ["add", "--all"]);
        }

        await Git.RunAsync(
            Directory, ["commit", "--allow-empty", "--cleanup=whitespace", "--message", message]);
    }

    public async Task<int> CommitCountAsync()
    {
        var result = await Git.RunAsync(Directory, ["rev-list", "--count", "HEAD"]);

        return int.Parse(result.StandardOutput.Trim());
    }

    public async Task<string> MessageOfHeadAsync()
    {
        var result = await Git.RunAsync(Directory, ["log", "-1", "--format=%B"]);

        return result.StandardOutput;
    }

    /// <summary>The paths one commit touched, which is how "and nothing else" is checked.</summary>
    public async Task<string> FilesInHeadAsync()
    {
        var result = await Git.RunAsync(Directory, ["show", "--name-only", "--format=", "HEAD"]);

        return result.StandardOutput.Trim();
    }

    /// <summary>Whether the branch has arrived at the far end.</summary>
    public async Task<bool> OriginHasBranchAsync(string branch)
    {
        var found = await Git.TryRunAsync(Origin, ["rev-parse", "--verify", $"refs/heads/{branch}"]);

        return found.Succeeded;
    }

    public void Dispose()
    {
        try
        {
            // Git marks objects read-only and Windows refuses to delete those until the flag is
            // cleared. A leftover temporary folder is not worth failing a passing test over.
            foreach (var file in System.IO.Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories))
            {
                File.SetAttributes(file, FileAttributes.Normal);
            }

            System.IO.Directory.Delete(Root, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DirectoryNotFoundException)
        {
        }
    }
}

/// <summary>A GitHub that records what it was asked for, and never leaves the machine.</summary>
internal sealed class PretendPullRequests : IPullRequestClient
{
    public NewPullRequest? Asked { get; private set; }

    /// <summary>Set to make opening fail, for the case where the push worked and this did not.</summary>
    public string? Refuse { get; init; }

    /// <summary>
    /// Run at the moment the pull request is asked for, so a test can see what had and had not yet
    /// happened by then.
    /// </summary>
    /// <remarks>
    /// The only way to check an ordering from the outside. Landing must open the pull request
    /// before it clears the run's record away, and afterwards both are simply done — nothing left
    /// on disk says which came first.
    /// </remarks>
    public Func<Task>? WhenAsked { get; init; }

    public async Task<PullRequest> OpenAsync(
        NewPullRequest request,
        CancellationToken cancellationToken = default)
    {
        Asked = request;

        if (WhenAsked is { } look)
        {
            await look();
        }

        if (Refuse is { } why)
        {
            throw new GitHubCliException(why);
        }

        return new PullRequest(50, $"https://github.com/{request.Repository}/pull/50");
    }
}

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
    public async Task Pushes_the_branch_and_opens_a_pull_request_linked_to_the_card()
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
    public async Task Carries_the_guesses_the_agent_wrote_down_into_the_pull_request()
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
    public async Task Opens_nothing_when_the_run_ended_where_it_started_and_says_why()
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
    public async Task Refuses_to_publish_a_run_whose_check_failed()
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
    public async Task Says_the_work_is_safe_when_the_branch_pushed_but_the_pull_request_did_not_open()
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
    public async Task Opens_the_pull_request_before_it_clears_the_runs_record_away()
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
    public async Task A_pull_request_that_could_not_be_opened_leaves_the_record_where_it_is()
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
    public async Task A_run_that_changed_nothing_still_says_so_although_its_record_is_on_the_branch()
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
