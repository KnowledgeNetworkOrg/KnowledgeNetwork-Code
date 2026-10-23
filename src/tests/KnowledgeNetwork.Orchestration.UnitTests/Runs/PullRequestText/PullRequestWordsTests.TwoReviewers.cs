using KnowledgeNetwork.Orchestration.Runs.BranchRecord;
using KnowledgeNetwork.Orchestration.Runs.PullRequestText;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.UnitTests.Runs.PullRequestText;

/// <summary>
/// The pull request when a round had two reviewers: the journey reviewer's review and the second
/// reviewer's, each shown under its role and signature (ADR-013 §4).
/// </summary>
public sealed partial class PullRequestWordsTests
{
    private const string FirstReply = "Must fix:\n1. First gap.";

    private const string SecondReply = "Must fix:\n1. Second gap.";

    private const string CleanReply = "Must fix: none.";

    [Fact]
    public void ReviewerSection_BothReviewersRan_ShowsEachUnderItsRoleAndSignatureJourneyFirst()
    {
        var run = BothReviewed(ReviewVerdict.Revise, ReviewVerdict.Pass);

        // The last review is the second reviewer's, so its reply comes first and its partner's after.
        var section = PullRequestWords.ReviewerSection(run, CleanReply, FirstReply);

        section.ShouldNotBeNull().ReplaceLineEndings("\n").ShouldBe(
            "### Reviewer, opus-high\n\n**REVISE**\n\nMust fix:\n1. First gap.\n\n"
            + "### Second reviewer, opencode-go/deepseek-v4.1-flash\n\n**PASS**\n\nMust fix: none.");
    }

    [Fact]
    public void ReviewerSection_JourneyReviewListedAfterTheSecond_StillShowsTheJourneyReviewerFirst()
    {
        var run = WithACopy(RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                SecondReview(),
                JourneyReview(),
                StepBuilder.Land()))
            .Succeeded(3, "Signed off the change.")
            .Recording(3, "second-commit", null, verdict: ReviewVerdict.Revise)
            .Succeeded(4, "Reviewed the change.")
            .Recording(4, "review-commit", null, verdict: ReviewVerdict.Pass);

        var section = PullRequestWords.ReviewerSection(run, CleanReply, SecondReply);

        section.ShouldNotBeNull().ReplaceLineEndings("\n").ShouldBe(
            "### Reviewer, opus-high\n\n**PASS**\n\nMust fix: none.\n\n"
            + "### Second reviewer, opencode-go/deepseek-v4.1-flash\n\n**REVISE**\n\nMust fix:\n1. Second gap.");
    }

    [Fact]
    public void ReviewerSection_SignOffRound_ShowsTheJourneyReviewThatCountedThenTheSecondsNotAnEarlierRound()
    {
        // The first journey review asked for a fix; the round that followed had a clean journey
        // review, which the second reviewer then signed off. That clean review is the partner.
        var run = WithACopy(RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                JourneyReview().UsingModel("sonnet").UsingEffort("low"),
                StepBuilder.Edit().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Reviews),
                JourneyReview(),
                SecondReview(),
                StepBuilder.Land()))
            .Succeeded(3, "Asked for a fix.")
            .Recording(3, "earlier-commit", null, verdict: ReviewVerdict.Revise)
            .Succeeded(4, "Fixed it.")
            .Succeeded(5, "Reviewed the change.")
            .Recording(5, "review-commit", null, verdict: ReviewVerdict.Pass)
            .Succeeded(6, "Signed off the change.")
            .Recording(6, "second-commit", null, verdict: ReviewVerdict.Revise);

        var section = PullRequestWords.ReviewerSection(run, SecondReply, CleanReply);

        section.ShouldNotBeNull().ReplaceLineEndings("\n").ShouldBe(
            "### Reviewer, opus-high\n\n**PASS**\n\nMust fix: none.\n\n"
            + "### Second reviewer, opencode-go/deepseek-v4.1-flash\n\n**REVISE**\n\nMust fix:\n1. Second gap.");
    }

    [Fact]
    public void ReviewerSection_SecondReviewerStillWaiting_ReadsAsWithOneReviewer()
    {
        var run = WithACopy(RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                JourneyReview(),
                SecondReview(),
                StepBuilder.Land()))
            .Succeeded(3, "Reviewed the change.")
            .Recording(3, "review-commit", null, verdict: ReviewVerdict.Pass);

        var section = PullRequestWords.ReviewerSection(run, CleanReply);

        section.ShouldNotBeNull().ReplaceLineEndings("\n").ShouldBe("**PASS**\n\nMust fix: none.");
    }

    [Fact]
    public void ReviewerSection_JourneyReviewFailedBeforeTheSecondRan_SaysWhyAsWithOneReviewer()
    {
        const string sentence = "The review step failed: the reviewer finished without giving a verdict.";

        var run = WithACopy(RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                JourneyReview(),
                SecondReview(),
                StepBuilder.Land()))
            .Failed(3, sentence);

        PullRequestWords.ReviewerSection(run, "").ShouldBe(sentence);
    }

    [Fact]
    public void ReviewerSection_SecondReviewerFailed_SaysWhyUnderItsOwnHeading()
    {
        const string sentence = "The review step failed: the reviewer timed out.";

        var run = WithACopy(RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                JourneyReview(),
                SecondReview(),
                StepBuilder.Land()))
            .Succeeded(3, "Reviewed the change.")
            .Recording(3, "review-commit", null, verdict: ReviewVerdict.Pass)
            .Failed(4, sentence);

        var section = PullRequestWords.ReviewerSection(run, "", CleanReply);

        section.ShouldNotBeNull().ReplaceLineEndings("\n").ShouldBe(
            "### Reviewer, opus-high\n\n**PASS**\n\nMust fix: none.\n\n"
            + $"### Second reviewer, opencode-go/deepseek-v4.1-flash\n\n{sentence}");
    }

    [Fact]
    public void ContinueWithoutResolutionFindingsSection_AfterARoundWithBothReviewers_ListsBothMustFixListsJourneyFirst()
    {
        var run = DecisionAfterBothReviewed();

        var section = PullRequestWords.ContinueWithoutResolutionFindingsSection(run, SecondReply, FirstReply);

        section.ShouldNotBeNull().ReplaceLineEndings("\n").ShouldBe("1. First gap.\n1. Second gap.");
    }

    [Fact]
    public void ContinueWithoutResolutionFindingsSection_OnlyTheSecondReviewerFoundSomething_ListsItsFindings()
    {
        var run = DecisionAfterBothReviewed();

        var section = PullRequestWords.ContinueWithoutResolutionFindingsSection(run, SecondReply, CleanReply);

        section.ShouldNotBeNull().ReplaceLineEndings("\n").ShouldBe("1. Second gap.");
    }

    [Fact]
    public async Task BodyAsync_BothReviewersRan_HeadsTheSectionWithBothAndNamesEachReviewsRole()
    {
        var run = BothReviewed(ReviewVerdict.Revise, ReviewVerdict.Revise);

        var body = await BodyOfAsync(run);

        body.ShouldContain("## What the reviewers found", Case.Sensitive);
        body.ShouldNotContain("## What the reviewer found", Case.Sensitive);
        Section(body, "What the reviewers found").ShouldContain("### Reviewer, opus-high", Case.Sensitive);
        Section(body, "What the reviewers found")
            .ShouldContain("### Second reviewer, opencode-go/deepseek-v4.1-flash", Case.Sensitive);
        body.ShouldContain(
            "- **review** (reviewer; claude-code 2.1.269 · opus · effort high) — Reviewed the change.",
            Case.Sensitive);
        body.ShouldContain(
            "- **review** (second reviewer; opencode 1.4.2 · opencode-go/deepseek-v4.1-flash) — Signed off the change.",
            Case.Sensitive);
    }

    [Fact]
    public async Task BodyAsync_SecondReviewerStillWaiting_KeepsTheOneReviewerHeading()
    {
        var run = WithACopy(RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                JourneyReview(),
                SecondReview(),
                StepBuilder.Land()))
            .Succeeded(3, "Reviewed the change.")
            .Recording(3, "review-commit", null, verdict: ReviewVerdict.Pass);

        var body = await BodyOfAsync(run);

        body.ShouldContain("## What the reviewer found", Case.Sensitive);
        body.ShouldNotContain("## What the reviewers found", Case.Sensitive);
        Section(body, "What the reviewer found").ShouldNotContain("###", Case.Sensitive);
        body.ShouldContain("- **review** (claude · opus) — Reviewed the change.", Case.Sensitive);
    }

    [Fact]
    public async Task BodyAsync_SecondReviewerRunning_ShowsTheJourneyReviewersReviewAlone()
    {
        // The draft is rebuilt after every step and again when a Retry restarts one, so it can be
        // written while the second reviewer works. Its words are not in yet, so the section reads
        // as it did with the journey reviewer alone, and no line names a role in the first round.
        var run = WithACopy(RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                JourneyReview(),
                SecondReview(),
                StepBuilder.Land()))
            .Succeeded(3, "Reviewed the change.")
            .Recording(3, "review-commit", null, verdict: ReviewVerdict.Pass)
            .Starting(4);

        var body = await BodyOfAsync(run);

        body.ShouldContain("## What the reviewer found", Case.Sensitive);
        body.ShouldNotContain("## What the reviewers found", Case.Sensitive);
        Section(body, "What the reviewer found").ShouldNotContain("###", Case.Sensitive);
        body.ShouldContain("- **review** (claude · opus) — Reviewed the change.", Case.Sensitive);
        body.ShouldNotContain("(second reviewer", Case.Sensitive);
    }

    [Fact]
    public void ReviewerSection_SecondReviewerRunning_ReadsAsWithOneReviewer()
    {
        var run = WithACopy(RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                JourneyReview(),
                SecondReview(),
                StepBuilder.Land()))
            .Succeeded(3, "Reviewed the change.")
            .Recording(3, "review-commit", null, verdict: ReviewVerdict.Pass)
            .Starting(4);

        PullRequestWords.ReviewerSection(run, CleanReply, SecondReply)
            .ShouldNotBeNull().ReplaceLineEndings("\n").ShouldBe("**PASS**\n\nMust fix: none.");
    }

    [Fact]
    public async Task BodyAsync_SecondReviewerEnded_HeadsTheSectionWithBothAndNamesTheRoles()
    {
        // The same run once the second reviewer has ended: both reviews, and a role on each line.
        var run = WithACopy(RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                JourneyReview(),
                SecondReview(),
                StepBuilder.Land()))
            .Succeeded(3, "Reviewed the change.")
            .Recording(3, "review-commit", null, verdict: ReviewVerdict.Pass)
            .Succeeded(4, "Signed off the change.")
            .Recording(4, "second-commit", null, verdict: ReviewVerdict.Pass);

        var body = await BodyOfAsync(run);

        body.ShouldContain("## What the reviewers found", Case.Sensitive);
        body.ShouldContain("- **review** (reviewer; claude · opus) — Reviewed the change.", Case.Sensitive);
        body.ShouldContain(
            "(second reviewer; opencode · opencode-go/deepseek-v4.1-flash) — Signed off the change.",
            Case.Sensitive);
    }

    [Fact]
    public async Task BodyAsync_AnEarlierRoundHadBothReviewers_NamesTheRoleOfEveryReview()
    {
        // The second reviewer of the last round has not run yet, but the earlier round's two reviews
        // are in the list, so every Review line says which reviewer it was.
        var run = WithACopy(RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                JourneyReview(),
                SecondReview(),
                StepBuilder.Edit().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Reviews),
                JourneyReview(),
                SecondReview(),
                StepBuilder.Land()))
            .Succeeded(3, "First round, journey.")
            .Recording(3, "earlier-commit", null, verdict: ReviewVerdict.Revise)
            .Succeeded(4, "First round, second.")
            .Recording(4, "earlier-commit", null, verdict: ReviewVerdict.Revise)
            .Succeeded(5, "Fixed it.")
            .Succeeded(6, "Second round, journey.")
            .Recording(6, "review-commit", null, verdict: ReviewVerdict.Pass);

        var body = await BodyOfAsync(run);

        body.ShouldContain("- **review** (reviewer; claude · opus) — First round, journey.", Case.Sensitive);
        body.ShouldContain(
            "- **review** (second reviewer; opencode · opencode-go/deepseek-v4.1-flash) — First round, second.",
            Case.Sensitive);
        body.ShouldContain("- **review** (reviewer; claude · opus) — Second round, journey.", Case.Sensitive);
        body.ShouldContain("- **edit** (claude) — Fixed it.", Case.Sensitive);
    }

    [Fact]
    public async Task BodyAsync_NoSecondReviewer_NamesNoRoleOnAReviewLine()
    {
        var run = WithACopy(RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                JourneyReview(),
                StepBuilder.Land()))
            .Succeeded(3, "Reviewed the change.")
            .Recording(3, "review-commit", null, verdict: ReviewVerdict.Pass);

        var body = await BodyOfAsync(run);

        body.ShouldContain("- **review** (claude · opus) — Reviewed the change.", Case.Sensitive);
    }

    [Theory]
    [InlineData(ReviewVerdict.Pass, ReviewVerdict.Pass, "PASS")]
    [InlineData(ReviewVerdict.Pass, ReviewVerdict.Minor, "MINOR")]
    [InlineData(ReviewVerdict.Minor, ReviewVerdict.Pass, "MINOR")]
    [InlineData(ReviewVerdict.Pass, ReviewVerdict.Revise, "REVISE")]
    [InlineData(ReviewVerdict.Revise, ReviewVerdict.Minor, "REVISE")]
    public async Task BodyAsync_BothReviewersRan_CarriesTheWorseVerdictInTheRunBlock(
        ReviewVerdict journey, ReviewVerdict second, string worse)
    {
        var body = await BodyOfAsync(BothReviewed(journey, second));

        RunBlockReader.Read(body).ShouldNotBeNull().Review.ShouldNotBeNull().Verdict.ShouldBe(worse);
    }

    [Fact]
    public async Task BodyAsync_BothReviewersRan_CarriesBothMustFixListsInTheRunBlockJourneyFirst()
    {
        var run = BothReviewed(ReviewVerdict.Revise, ReviewVerdict.Revise);

        var body = await BodyOfAsync(run);

        RunBlockReader.Read(body).ShouldNotBeNull().Review.ShouldNotBeNull().MustFix
            .ShouldBe(["1. First gap.", "1. Second gap."]);
    }

    [Fact]
    public async Task BodyAsync_BothReviewersRan_MatchesApprovedText()
    {
        // The whole body for a round with two reviewers, as a difference a person reads.
        var run = BothReviewed(ReviewVerdict.Pass, ReviewVerdict.Revise);

        var body = await new PullRequestWords(
                new BodyCommits(CleanReply, secondReply: "Must fix:\n1. A gap in the second."),
                NullLogger<PullRequestWords>.Instance)
            .BodyAsync(run, DiffSize.Nothing);

        body.ShouldMatchApproved(b => b.NoDiff());
    }

    private static async Task<string> BodyOfAsync(Run run) =>
        await new PullRequestWords(
                new BodyCommits(FirstReply, secondReply: SecondReply), NullLogger<PullRequestWords>.Instance)
            .BodyAsync(run, DiffSize.Nothing);

    /// <summary>A Review of the review block, as the loop adds it.</summary>
    private static StepBuilder BlockReview(ReviewerRole role) =>
        StepBuilder.Review().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Reviews).AsReviewer(role);

    private static StepBuilder JourneyReview() =>
        BlockReview(ReviewerRole.Journey).ByAgent("claude").UsingModel("opus").UsingEffort("high");

    private static StepBuilder SecondReview() =>
        BlockReview(ReviewerRole.Second).ByAgent("opencode").UsingModel("opencode-go/deepseek-v4.1-flash");

    /// <summary>
    /// A run of these steps with the working copy, base branch and base commit the body's closing
    /// lines read.
    /// </summary>
    private static Run WithACopy(RunBuilder builder) => builder
        .Identified("0badcafe")
        .ForCard(35, "Land a finished run as a pull request")
        .Build() with
    {
        Directory = "C:\\does-not-exist",
        BaseBranch = "main",
        BaseCommit = "basecafe0",
    };

    /// <summary>
    /// A run whose one round had both reviewers, each with the words of its own commit and the
    /// program, model and effort it ran with.
    /// </summary>
    private static Run BothReviewed(ReviewVerdict journey, ReviewVerdict second) =>
        WithACopy(RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                JourneyReview(),
                SecondReview(),
                StepBuilder.Land()))
            .Succeeded(3, "Reviewed the change.")
            .Recording(
                3,
                "review-commit",
                null,
                new StepRanWith { Program = "claude-code 2.1.269", Model = "opus", Effort = "high" },
                verdict: journey)
            .Succeeded(4, "Signed off the change.")
            .Recording(
                4,
                "second-commit",
                null,
                new StepRanWith { Program = "opencode 1.4.2", Model = "opencode-go/deepseek-v4.1-flash" },
                verdict: second);

    /// <summary>A run whose person continued without resolution after a round with both reviewers.</summary>
    private static Run DecisionAfterBothReviewed() =>
        WithACopy(RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                JourneyReview(),
                SecondReview(),
                StepBuilder.Approve(),
                StepBuilder.Land()))
            .Succeeded(3, "Reviewed the change.")
            .Recording(3, "review-commit", null, verdict: ReviewVerdict.Revise)
            .Succeeded(4, "Signed off the change.")
            .Recording(4, "second-commit", null, verdict: ReviewVerdict.Revise)
            .WithStep(5, step => step with
            {
                Origin = RunStepOrigin.ReviewLoop,
                Decision = DecideAnswer.ContinueWithoutResolution,
            });
}
