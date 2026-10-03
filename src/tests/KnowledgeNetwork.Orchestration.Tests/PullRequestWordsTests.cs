using KnowledgeNetwork.Orchestration.Runs;
using Microsoft.Extensions.Logging.Abstractions;

namespace KnowledgeNetwork.Orchestration.Tests;

/// <summary>
/// The words a run's pull request carries, and in particular the reviewer section: the part that
/// is built whenever the body is written — after every step while a draft is open, and once more
/// at landing (#144) — so a review that cannot be quoted has to speak for itself.
/// </summary>
public sealed class PullRequestWordsTests
{
    [Fact]
    public void ReviewerSection_ReviewStepFailed_SaysItGaveNoVerdict()
    {
        // The section is built whenever the body is written, and after #144 that is after every
        // step, so a review that failed has to speak for itself rather than quote words nobody
        // ever gave.
        var run = BareRun(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Land)
            .Failed(3, "The review step failed: the reviewer did not give a verdict.");

        Assert.Equal(
            "The review step did not give a verdict.",
            PullRequestWords.ReviewerSection(run, "REVISE\n\nMust fix:\n1. Something."));
    }

    [Fact]
    public void ReviewerSection_SucceededReviewWithNoWords_SaysTheyCouldNotBeRead()
    {
        // A review only succeeds when its first line is a verdict, so an empty reply cannot mean
        // the reviewer stayed silent. The words were given and could not be read back — the state
        // #149 leaves behind when the commit that should have sealed them could not be written —
        // and saying "did not give a verdict" would contradict the board.
        var run = BareRun(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Land)
            .Succeeded(3, "Reviewed the change in 9s: REVISE.");

        Assert.Equal(
            "The review step gave a verdict, but its words could not be read back from its commit.",
            PullRequestWords.ReviewerSection(run, ""));
    }

    [Fact]
    public void ReviewerSection_ReviewStepNeverRan_SaysItDidNotRun()
    {
        // The window #144 opens a draft in: the review step is in the run's list but has not run,
        // and saying so is truer than a heading over an empty findings list.
        var run = BareRun(
            RunStepKind.Prepare,
            RunStepKind.Plan,
            RunStepKind.Edit,
            RunStepKind.Review,
            RunStepKind.Land);

        Assert.Equal("The review step did not run.", PullRequestWords.ReviewerSection(run, ""));
    }

    [Fact]
    public void ReviewerSection_ReplyHoldsAssumptions_DropsThatLine()
    {
        // The assumptions section already collects every step's Assumptions line, so repeating the
        // review's own here would say one guess twice.
        var run = BareRun(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Land)
            .Succeeded(3, "Reviewed the change in 9s: REVISE.");

        var section = PullRequestWords.ReviewerSection(
            run,
            "REVISE\n\nMust fix:\n1. A finding.\n\nOptional:\n1. Another.\n\n"
            + "Assumptions: the reviewer had to guess at the card's intent.");

        Assert.NotNull(section);
        Assert.Contains("A finding.", section);
        Assert.DoesNotContain("Assumptions:", section);
        Assert.DoesNotContain("the reviewer had to guess", section);
    }

    [Fact]
    public void ReviewerSection_VerdictLineHoldsMarkers_ShowsOneCleanBoldLine()
    {
        // The section bolds the verdict itself, so markers the reviewer left inside the line would
        // double up and show as stray asterisks.
        var run = BareRun(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Land)
            .Succeeded(3, "Reviewed the change in 9s: REVISE.");

        var section = PullRequestWords.ReviewerSection(
            run,
            "REVISE** — two gaps\n\nMust fix:\n1. A finding.");

        Assert.NotNull(section);
        Assert.Contains("**REVISE — two gaps**", section);
        Assert.DoesNotContain("REVISE**", section);
    }

    [Fact]
    public void ReviewerSection_ReplyOver20k_Truncates()
    {
        // A reply is an agent's prose of unbounded length, and GitHub refuses a body over 65,536
        // characters; the cut keeps the body acceptable and says where it happened.
        var run = BareRun(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Land)
            .Succeeded(3, "Reviewed the change in 9s: REVISE.");

        var section = PullRequestWords.ReviewerSection(
            run,
            "REVISE\n\nMust fix:\n1. " + new string('x', 25_000));

        Assert.NotNull(section);
        Assert.Contains("(...truncated)", section);
        Assert.True(section.Length < 21_000, $"the reply was not cut down: {section.Length} characters");
    }

    [Fact]
    public void ScopeNoticesIn_ReplyWithTheHeading_CollectsTheContent()
    {
        // A step that wrote a non-blocking scope observation under its own heading has it carried
        // to the pull request, in the step's own words.
        var notices = PullRequestWords.ScopeNoticesIn(
        [
            "PASS\n\nMust fix: none.\n\nNoticed outside this card's scope:\n"
            + "1. src/Config.cs also reads the old key.\n\nAssumptions: none",
        ]);

        Assert.Contains("src/Config.cs also reads the old key.", Assert.Single(notices));
    }

    [Fact]
    public void ScopeNoticesIn_NoHeading_ReturnsNothing()
    {
        Assert.Empty(PullRequestWords.ScopeNoticesIn(["PASS\n\nMust fix: none."]));
    }

    [Fact]
    public void AcceptedFindingsSection_WhenAccepted_ListsTheOpenMustFixFindings()
    {
        // A Decide step answered with "Accept as it is" leaves the review's open findings to list,
        // so the pull request shows them rather than silently dropping them.
        var run = BareRun(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Land)
            .WithStep(3, step => step with { AcceptedOpenFindings = true });

        var section = PullRequestWords.AcceptedFindingsSection(
            run,
            "REVISE\n\nMust fix:\n1. src/Reader.cs:2 does not buffer.\n2. src/Writer.cs:1 races.");

        Assert.NotNull(section);
        Assert.Contains("src/Reader.cs:2 does not buffer.", section);
        Assert.Contains("src/Writer.cs:1 races.", section);
        Assert.DoesNotContain("REVISE", section);
    }

    [Fact]
    public void AcceptedFindingsSection_WhenNotAccepted_IsNull()
    {
        var run = BareRun(
            RunStepKind.Prepare,
            RunStepKind.Plan,
            RunStepKind.Edit,
            RunStepKind.Review,
            RunStepKind.Land);

        Assert.Null(
            PullRequestWords.AcceptedFindingsSection(run, "REVISE\n\nMust fix:\n1. src/Reader.cs:2."));
    }

    [Fact]
    public async Task Body_WithAScopeNotice_ShowsTheScopeHeading()
    {
        // The reviewer's or fixer's own words about a change outside the card are carried to the
        // pull request under their own heading, in the body the description is built from.
        var body = await BuildBodyAsync(
            "PASS\n\nMust fix: none.\n\nNoticed outside this card's scope:\n"
            + "1. src/Config.cs also reads the old key.");

        Assert.Contains("## Noticed outside this card's scope", body);
        Assert.Contains("src/Config.cs also reads the old key.", body);
    }

    [Fact]
    public async Task Body_WithNoScopeNotice_OmitsTheScopeHeading()
    {
        var body = await BuildBodyAsync("PASS\n\nMust fix: none.");

        Assert.DoesNotContain("Noticed outside this card's scope", body);
    }

    [Fact]
    public async Task Body_WithAcceptedFindings_ShowsTheAcceptedHeading()
    {
        // A pause a person ended with "Accept as it is" lists the review's open Must fix findings in
        // the body, under their own heading, so one only appears when there are findings under it.
        var body = await BuildBodyAsync(
            "REVISE\n\nMust fix:\n1. src/Reader.cs:2 does not buffer.",
            accepted: true);

        Assert.Contains("## Accepted with open findings", body);
        Assert.Contains("src/Reader.cs:2 does not buffer.", body);
    }

    [Fact]
    public async Task Body_WithNoOpenFindings_OmitsTheAcceptedHeading()
    {
        // A clean review has nothing open to accept, even when the person ended the pause by
        // accepting, so the heading over an empty list is not drawn.
        var body = await BuildBodyAsync("MINOR\n\nMust fix: none.", accepted: true);

        Assert.DoesNotContain("Accepted with open findings", body);
    }

    /// <summary>
    /// A step whose file is not in its commit has no words — a run stored before files existed, or
    /// one whose file could not be written — and the page must show nothing rather than an empty
    /// step to explain.
    /// </summary>
    private static async Task<string> BuildBodyAsync(string reviewReply, bool accepted = false)
    {
        // A run with a working copy, the base branch and commit the body's closing lines read, and a
        // review whose reply is read back out of its commit — the only step that needs a commit here.
        var run = BareRun(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Land)
            .Succeeded(3, "Reviewed the change.")
            .Recording(3, "review-commit", null) with
        {
            Directory = "C:\\does-not-exist",
            BaseBranch = "main",
            BaseCommit = "basecafe0",
        };

        if (accepted)
        {
            run = run.WithStep(3, step => step with { AcceptedOpenFindings = true });
        }

        var words = new PullRequestWords(
            new BodyCommits(reviewReply), NullLogger<PullRequestWords>.Instance);

        return await words.BodyAsync(run, DiffSize.Nothing);
    }

    /// <summary>
    /// Reads the review's reply for its commit and nothing for every other, so the body's headings
    /// are exercised without touching a working copy.
    /// </summary>
    private sealed class BodyCommits(string reviewReply) : IStepCommits
    {
        public Task<string> FileAsync(
            string directory,
            string commit,
            string path,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(commit == "review-commit" ? reviewReply : "");

        public Task<string> HeadAsync(string directory, CancellationToken cancellationToken = default) =>
            Task.FromResult("basecafe0");

        public Task<bool> AnythingChangedAsync(
            string directory, CancellationToken cancellationToken = default) =>
            Task.FromResult(false);

        public Task<DiffSize> MeasureAsync(
            string directory, string from, string to, CancellationToken cancellationToken = default) =>
            Task.FromResult(DiffSize.Nothing);

        public Task<string> DiffAsync(
            string directory, string from, CancellationToken cancellationToken = default) =>
            Task.FromResult("");

        public Task<string> WriteAsync(
            StepCommitRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult("basecafe0");

        public Task RestoreAsync(
            string directory, string commit, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task<bool> PushAsync(
            string directory, string branch, CancellationToken cancellationToken = default) =>
            Task.FromResult(true);
    }

    /// <summary>
    /// A run with no working copy behind it, carrying exactly these steps, for the reviewer
    /// section's own rules rather than for a repository.
    /// </summary>
    private static Run BareRun(params RunStepKind[] kinds) => new()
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
}
