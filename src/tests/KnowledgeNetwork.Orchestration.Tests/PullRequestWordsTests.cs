using KnowledgeNetwork.Orchestration.Runs;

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
