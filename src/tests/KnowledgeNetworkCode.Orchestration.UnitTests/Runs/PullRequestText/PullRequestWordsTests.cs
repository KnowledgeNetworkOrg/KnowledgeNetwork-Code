using System.Reflection;
using KnowledgeNetworkCode.Orchestration.Buttons;
using KnowledgeNetworkCode.Orchestration.Git;
using KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;
using KnowledgeNetworkCode.Orchestration.Runs.PullRequestText;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Runs.PullRequestText;

/// <summary>
/// The words a run's pull request carries, and in particular the reviewer section: the part that
/// is built whenever the body is written — after every step while a draft is open, and once more
/// at landing (#144) — so a review that cannot be quoted has to speak for itself.
/// </summary>
public sealed partial class PullRequestWordsTests
{
    [Fact]
    public void ReviewerSection_ReviewStepFailed_ShowsTheStepsOwnSentence()
    {
        // The section is built whenever the body is written, and after #144 that is after every step.
        // A failed review speaks in the step's own sentence, so the pull request and the board say
        // the same thing whatever made it fail — no verdict pressed, a timeout or a crash (#217).
        const string sentence =
            "The review step failed: the reviewer finished without giving a verdict. "
            + "Recorded as e8577c5.";

        var run = BareRun(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Land)
            .Failed(3, sentence);

        PullRequestWords.ReviewerSection(run, "MINOR\n\nMust fix: none.").ShouldBe(sentence);
    }

    [Fact]
    public void ReviewerSection_ReviewStepFailedWithNoSentence_SaysItGaveNoVerdict()
    {
        // A failed step's sentence can be missing, and the section must still say something true.
        var run = BareRun(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Land)
            .Failed(3, "");

        PullRequestWords.ReviewerSection(run, "").ShouldBe("The review step did not give a verdict.");
    }

    [Fact]
    public void ReviewerSection_FixFailedBeforeTheNextReview_QuotesTheReviewBeforeIt()
    {
        // The Review the loop queued never ran, so the findings that asked for the fix are still the
        // last word, and a closed draft must keep them.
        var run = BareRun(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Land)
            .Succeeded(3, "Reviewed the change in 9s: REVISE.")
            .Recording(3, "review-commit", null, verdict: ReviewVerdict.Revise)
            .Failed(4, "The edit step failed: the agent said nothing.");

        var section = PullRequestWords.ReviewerSection(run, "REVISE\n\nMust fix:\n1. A gap.");

        section.ShouldNotBeNull();
        section.ShouldStartWith("**REVISE**", Case.Sensitive);
        section.ShouldContain("1. A gap.", Case.Sensitive);
    }

    [Fact]
    public void ReviewerSection_EarlierReviewFailedBeforeALaterOne_ShowsTheStepsOwnSentence()
    {
        // A list may hold a Review before its Edit; when that one fails the later one never runs,
        // and the section must agree with the board about why.
        const string sentence = "The agent was stopped after 30 minutes without finishing.";

        var run = BareRun(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Review,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Land)
            .Failed(2, sentence);

        PullRequestWords.ReviewerSection(run, "").ShouldBe(sentence);
    }

    [Fact]
    public void ReviewerSection_SucceededReviewWithNoWords_SaysTheyCouldNotBeRead()
    {
        // A review only succeeds when its reviewer pressed a verdict, so an empty reply cannot mean
        // the reviewer stayed silent. The words were given and could not be read back — the state
        // #149 leaves behind when the commit that should have sealed them could not be written —
        // and saying "did not give a verdict" would contradict the board.
        var run = BareRun(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Land)
            .Succeeded(3, "Reviewed the change in 9s: REVISE.")
            .Recording(3, "review-commit", null, verdict: ReviewVerdict.Revise);

        PullRequestWords.ReviewerSection(run, "").ShouldBe("The review step gave a verdict, but its words could not be read back from its commit.");
    }

    [Fact]
    public void ReviewerSection_StoredVerdict_HeadsTheSectionWithIt()
    {
        // The verdict comes from the button the reviewer pressed, stored on the step, not from the
        // reply: the section heads itself with that word (ADR-010 §7).
        var run = BareRun(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Land)
            .Succeeded(3, "Reviewed the change in 9s: REVISE.")
            .Recording(3, "review-commit", null, verdict: ReviewVerdict.Minor);

        var section = PullRequestWords.ReviewerSection(run, "Must fix: none.\n\nOptional:\n1. A finding.");

        section.ShouldNotBeNull().ReplaceLineEndings("\n").Split('\n')[0].ShouldBe("**MINOR**");
        section.ShouldContain("1. A finding.", Case.Sensitive);
    }

    [Fact]
    public void ReviewerSection_NitsWithoutOptional_FoldsTheNits()
    {
        // A Nit is minor, so it is folded away like an Optional finding rather than heading the
        // section the reader sees first.
        var run = BareRun(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Land)
            .Succeeded(3, "Reviewed the change in 9s: PASS.")
            .Recording(3, "review-commit", null, verdict: ReviewVerdict.Pass);

        var section = PullRequestWords.ReviewerSection(
            run, "Must fix: none.\n\nNit:\n1. src/Reader.cs:2 rename the field.");

        section.ShouldNotBeNull();
        section.ShouldContain("<details><summary>Optional findings and nits</summary>", Case.Sensitive);
        section.ShouldContain("1. src/Reader.cs:2 rename the field.", Case.Sensitive);
    }

    [Fact]
    public void ReviewerSection_NitBeforeOptional_FoldsBoth()
    {
        // Either heading may come first, and the fold starts at whichever the reply writes first so
        // neither list is left in the part a reader sees first.
        var run = BareRun(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Land)
            .Succeeded(3, "Reviewed the change in 9s: MINOR.")
            .Recording(3, "review-commit", null, verdict: ReviewVerdict.Minor);

        var section = PullRequestWords.ReviewerSection(
            run, "Must fix: none.\n\nNit:\n1. A wording nit.\n\nOptional:\n1. A finding.");

        section.ShouldNotBeNull();
        section.ShouldContain("<details><summary>Optional findings and nits</summary>", Case.Sensitive);
        section.ShouldContain("1. A wording nit.", Case.Sensitive);
        section.ShouldContain("1. A finding.", Case.Sensitive);
    }

    [Fact]
    public void ReviewerSection_NitHeadingSaysNone_TitlesTheFoldOptionalFindings()
    {
        // Every review writes the Nit heading, so the title names nits only when one is listed.
        var run = BareRun(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Land)
            .Succeeded(3, "Reviewed the change in 9s: MINOR.")
            .Recording(3, "review-commit", null, verdict: ReviewVerdict.Minor);

        var section = PullRequestWords.ReviewerSection(
            run, "Must fix: none.\n\nOptional:\n1. A finding.\n\nNit:\nnone");

        section.ShouldNotBeNull();
        section.ShouldContain("<details><summary>Optional findings</summary>", Case.Sensitive);
        section.ShouldNotContain("and nits", Case.Sensitive);
    }

    [Fact]
    public void ReviewerSection_NoStoredVerdict_QuotesWithoutAHeading()
    {
        // A review stored before this card pressed nothing, so the section has no word to head with
        // and quotes the reply as it stands.
        var run = BareRun(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Land)
            .Succeeded(3, "Reviewed the change in 9s.")
            .Recording(3, "review-commit", null);

        var section = PullRequestWords.ReviewerSection(run, "Must fix:\n1. A gap.");

        section.ShouldNotBeNull();
        section.ShouldNotContain("**", Case.Sensitive);
        section.ShouldStartWith("Must fix:", Case.Sensitive);
        section.ShouldContain("1. A gap.", Case.Sensitive);
    }

    [Fact]
    public void ReviewerSection_ReplyStartsWithAWordLikeAVerdict_QuotesItAsProse()
    {
        // The reply no longer holds the verdict, so a word that looks like one is just prose and is
        // kept in the quote; the heading comes from the stored verdict alone.
        var run = BareRun(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Land)
            .Succeeded(3, "Reviewed the change in 9s: REVISE.")
            .Recording(3, "review-commit", null, verdict: ReviewVerdict.Revise);

        var section = PullRequestWords.ReviewerSection(run, "PASS\n\nMust fix:\n1. A gap.");

        section.ShouldNotBeNull().ReplaceLineEndings("\n").Split('\n')[0].ShouldBe("**REVISE**");
        section.ShouldContain("PASS", Case.Sensitive);
        section.ShouldContain("1. A gap.", Case.Sensitive);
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

        PullRequestWords.ReviewerSection(run, "").ShouldBe("The review step did not run.");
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
            .Succeeded(3, "Reviewed the change in 9s: REVISE.")
            .Recording(3, "review-commit", null, verdict: ReviewVerdict.Revise);

        var section = PullRequestWords.ReviewerSection(
            run,
            "Must fix:\n1. A finding.\n\nOptional:\n1. Another.\n\n"
            + "Assumptions: the reviewer had to guess at the card's intent.");

        section.ShouldNotBeNull();
        section.ShouldStartWith("**REVISE**", Case.Sensitive);
        section.ShouldContain("A finding.", Case.Sensitive);
        section.ShouldNotContain("Assumptions:", Case.Sensitive);
        section.ShouldNotContain("the reviewer had to guess", Case.Sensitive);
    }

    [Fact]
    public void ReviewerSection_ReplyHoldsABareAssumptionsHeadingWithLines_KeepsTheLinesUnderIt()
    {
        // AssumptionsIn carries nothing from a bare heading, so dropping it would leave its lines
        // reading as the last finding above them; keeping both leaves a labelled guess.
        var run = BareRun(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Land)
            .Succeeded(3, "Reviewed the change in 9s: REVISE.")
            .Recording(3, "review-commit", null, verdict: ReviewVerdict.Revise);

        var section = PullRequestWords.ReviewerSection(
            run,
            "Must fix:\n1. A finding.\n\n## Assumptions\n- The cache is shared.");

        var lines = section.ShouldNotBeNull().ReplaceLineEndings("\n").Split('\n');
        var heading = Array.IndexOf(lines, "## Assumptions");

        heading.ShouldBeGreaterThanOrEqualTo(0);
        lines[heading + 1].ShouldBe("- The cache is shared.");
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
            .Succeeded(3, "Reviewed the change in 9s: REVISE.")
            .Recording(3, "review-commit", null, verdict: ReviewVerdict.Revise);

        var section = PullRequestWords.ReviewerSection(
            run,
            "Must fix:\n1. " + new string('x', 25_000));

        section.ShouldNotBeNull();
        section.ShouldContain("(...truncated)", Case.Sensitive);
        (section.Length < 21_000).ShouldBeTrue($"the reply was not cut down: {section.Length} characters");
    }

    [Fact]
    public void ContinueWithoutResolutionFindingsSection_AFixRanAfterTheReview_SaysSo()
    {
        // After a fixer's pause is accepted, a Fix has run since the review, so the section must not
        // read as though every listed finding still stands.
        var run = BareRun(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Edit,
                RunStepKind.Approve,
                RunStepKind.Land)
            .Succeeded(4, "Fixed what it could.")
            .WithStep(5, step => step with
            {
                Origin = RunStepOrigin.ReviewLoop,
                Decision = DecideAnswer.ContinueWithoutResolution,
            });

        var section = PullRequestWords.ContinueWithoutResolutionFindingsSection(
            run,
            "REVISE\n\nMust fix:\n1. src/Reader.cs:2 does not buffer.");

        section.ShouldNotBeNull();
        section.ShouldContain("src/Reader.cs:2 does not buffer.", Case.Sensitive);
        section.ShouldContain("An edit step ran after this review", Case.Sensitive);
    }

    [Fact]
    public void ContinueWithoutResolutionFindingsSection_NoFixRanAfterTheReview_OmitsTheSentence()
    {
        // A review answered before any Fix ran has not been acted on, so nothing says one did.
        var run = BareRun(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Approve,
                RunStepKind.Land)
            .WithStep(4, step => step with
            {
                Origin = RunStepOrigin.ReviewLoop,
                Decision = DecideAnswer.ContinueWithoutResolution,
            });

        var section = PullRequestWords.ContinueWithoutResolutionFindingsSection(
            run,
            "REVISE\n\nMust fix:\n1. src/Reader.cs:2 does not buffer.");

        section.ShouldNotBeNull();
        section.ShouldNotContain("An edit step ran after this review", Case.Sensitive);
    }

    [Fact]
    public void ContinueWithoutResolutionFindingsSection_AResolveRanAfterTheReview_OmitsTheSentence()
    {
        // A Land loop's Resolve is an Edit too, but it answers a merge rather than the review, so it
        // must not read as a Fix that acted on the listed findings.
        var run = BareRun(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Edit,
                RunStepKind.Approve,
                RunStepKind.Land)
            .Succeeded(4, "Resolved the conflict.")
            .WithStep(4, step => step with { Origin = RunStepOrigin.LandLoop, Stage = RunStage.Delivery })
            .WithStep(5, step => step with
            {
                Origin = RunStepOrigin.ReviewLoop,
                Decision = DecideAnswer.ContinueWithoutResolution,
            });

        var section = PullRequestWords.ContinueWithoutResolutionFindingsSection(
            run,
            "REVISE\n\nMust fix:\n1. src/Reader.cs:2 does not buffer.");

        section.ShouldNotBeNull();
        section.ShouldNotContain("An edit step ran after this review", Case.Sensitive);
    }

    [Fact]
    public void ContinueWithoutResolutionFindingsSection_WhenContinuedWithoutResolution_ListsTheOpenMustFixFindings()
    {
        // A review-loop decision answered with Continue without resolution leaves the review's open
        // findings to list, so the pull request shows them rather than silently dropping them.
        var run = BareRun(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Approve,
                RunStepKind.Land)
            .WithStep(4, step => step with
            {
                Origin = RunStepOrigin.ReviewLoop,
                Decision = DecideAnswer.ContinueWithoutResolution,
            });

        var section = PullRequestWords.ContinueWithoutResolutionFindingsSection(
            run,
            "REVISE\n\nMust fix:\n1. src/Reader.cs:2 does not buffer.\n2. src/Writer.cs:1 races.");

        section.ShouldNotBeNull();
        section.ShouldContain("src/Reader.cs:2 does not buffer.", Case.Sensitive);
        section.ShouldContain("src/Writer.cs:1 races.", Case.Sensitive);
        section.ShouldNotContain("REVISE", Case.Sensitive);
    }

    [Fact]
    public void ContinueWithoutResolutionFindingsSection_AnswerOnAReviewStep_IsNull()
    {
        // Before #319 an answer on any step outside the check and Land loops was read as a decision's.
        var run = BareRun(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Land)
            .WithStep(3, step => step with { Decision = DecideAnswer.ContinueWithoutResolution });

        PullRequestWords.ContinueWithoutResolutionFindingsSection(
            run, "REVISE\n\nMust fix:\n1. src/Reader.cs:2 does not buffer.").ShouldBeNull();
    }

    [Fact]
    public void ContinueWithoutResolutionFindingsSection_WhenNotContinuedWithoutResolution_IsNull()
    {
        var run = BareRun(
            RunStepKind.Prepare,
            RunStepKind.Plan,
            RunStepKind.Edit,
            RunStepKind.Review,
            RunStepKind.Land);

        PullRequestWords.ContinueWithoutResolutionFindingsSection(run, "REVISE\n\nMust fix:\n1. src/Reader.cs:2.").ShouldBeNull();
    }

    [Fact]
    public void ContinueWithoutResolutionFindingsSection_WhenOnlyACheckDecisionWasAnswered_IsNull()
    {
        // A check decision answered the same way carries the same answer, but it has no review
        // findings: those are left to the check section instead.
        var run = CheckDecisionRun();

        PullRequestWords.ContinueWithoutResolutionFindingsSection(run, "FAIL\nReaderTests fails.").ShouldBeNull();
    }

    [Fact]
    public void ContinueWithoutResolutionFindingsSection_WhenOnlyATestsDecisionOfTheBlockWasAnswered_IsNull()
    {
        // A tests-part decision is a review-loop decision too, but it has no review findings to list:
        // the Check's failure is left to the check section.
        var run = BlockRunWithATestsDecisionAnswered();

        PullRequestWords.ContinueWithoutResolutionFindingsSection(
            run, "REVISE\n\nMust fix:\n1. src/Reader.cs:2 does not buffer.").ShouldBeNull();
    }

    [Fact]
    public void ContinueWithoutResolutionFindingsSection_WhenAReviewsDecisionOfTheBlockWasAnswered_ListsTheFindings()
    {
        var run = BlockRunWithATestsDecisionAnswered()
            .WithStep(4, step => step with { BlockPart = RunStepBlockPart.Reviews });

        var section = PullRequestWords.ContinueWithoutResolutionFindingsSection(
            run, "REVISE\n\nMust fix:\n1. src/Reader.cs:2 does not buffer.");

        section.ShouldNotBeNull();
        section.ShouldContain("src/Reader.cs:2 does not buffer.", Case.Sensitive);
    }

    [Fact]
    public void ContinueWithoutResolutionCheckSection_WhenATestsDecisionOfTheBlockWasAnswered_QuotesTheCheck()
    {
        var run = BlockRunWithATestsDecisionAnswered();

        var section = PullRequestWords.ContinueWithoutResolutionCheckSection(run, "FAIL\nReaderTests fails.");

        section.ShouldNotBeNull();
        section.ShouldContain("A person chose to land this change although its last check did not pass.", Case.Sensitive);
        section.ShouldContain("> ReaderTests fails.", Case.Sensitive);
        section.ShouldNotContain("No check ran after these fixes", Case.Sensitive);
    }

    [Fact]
    public void ContinueWithoutResolutionCheckSection_ReviewFixesRanAfterTheTestsDecision_NamesThemAsUntested()
    {
        // No Check ran after these Fixes, so the description says so. A review Fix before the
        // decision is not named: the failing Check tested it.
        var run = BareRun(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Edit,
                RunStepKind.Check,
                RunStepKind.Approve,
                RunStepKind.Review,
                RunStepKind.Edit,
                RunStepKind.Edit,
                RunStepKind.Land)
            .WithStep(3, step => step with
            {
                Name = "Fix",
                Origin = RunStepOrigin.ReviewLoop,
                Round = 1,
                BlockPart = RunStepBlockPart.Reviews,
                State = RunStepState.Succeeded,
            })
            .WithStep(4, step => step with { BlockPart = RunStepBlockPart.Tests })
            .WithStep(5, step => step with
            {
                Origin = RunStepOrigin.ReviewLoop,
                BlockPart = RunStepBlockPart.Tests,
                Decision = DecideAnswer.ContinueWithoutResolution,
            })
            .WithStep(7, step => step with
            {
                Name = "Fix",
                Origin = RunStepOrigin.ReviewLoop,
                Round = 2,
                BlockPart = RunStepBlockPart.Reviews,
                State = RunStepState.Succeeded,
            })
            .WithStep(8, step => step with
            {
                Name = "Fix",
                Origin = RunStepOrigin.ReviewLoop,
                Round = 3,
                BlockPart = RunStepBlockPart.Reviews,
                State = RunStepState.Succeeded,
            });

        var section = PullRequestWords.ContinueWithoutResolutionCheckSection(run, "FAIL\nReaderTests fails.");

        section.ShouldNotBeNull();
        section.ShouldContain("No check ran after these fixes: Fix (round 2), Fix (round 3)", Case.Sensitive);
        section.ShouldNotContain("round 1", Case.Sensitive);
    }

    [Fact]
    public void ContinueWithoutResolutionCheckSection_WhenACheckDecisionWasAnswered_QuotesTheCheck()
    {
        // A person landed the change although the Check did not pass, so the Check's own words are
        // quoted for whoever reads the pull request.
        var run = CheckDecisionRun();

        var section = PullRequestWords.ContinueWithoutResolutionCheckSection(run, "FAIL\nReaderTests fails.");

        section.ShouldNotBeNull();
        section.ShouldContain("A person chose to land this change although its last check did not pass.", Case.Sensitive);
        section.ShouldContain("> FAIL", Case.Sensitive);
        section.ShouldContain("> ReaderTests fails.", Case.Sensitive);
    }

    [Fact]
    public void ContinueWithoutResolutionCheckSection_WhenNotAnswered_IsNull()
    {
        var run = BareRun(
            RunStepKind.Prepare,
            RunStepKind.Plan,
            RunStepKind.Edit,
            RunStepKind.Check,
            RunStepKind.Approve,
            RunStepKind.Land);

        PullRequestWords.ContinueWithoutResolutionCheckSection(run, "FAIL\nReaderTests fails.").ShouldBeNull();
    }

    [Fact]
    public void ContinueWithoutResolutionCheckSection_LongCheck_IsCutDown()
    {
        // A Check's reply is not length-bounded and GitHub refuses a body over 65,536 characters, so
        // the quote is cut as a review's is.
        var section = PullRequestWords.ContinueWithoutResolutionCheckSection(CheckDecisionRun(), "FAIL\n" + new string('x', 25_000));

        section.ShouldNotBeNull();
        section.ShouldContain("(...truncated)", Case.Sensitive);
        (section.Length < 21_000).ShouldBeTrue($"the reply was not cut down: {section.Length} characters");
    }

    [Fact]
    public void ContinueWithoutResolutionCheckSection_CheckLeftNoWords_SaysSoInsteadOfQuoting()
    {
        // No commit, or a file that could not be read back, reaches here as empty words: the section
        // says the words could not be read rather than quoting nothing.
        var section = PullRequestWords.ContinueWithoutResolutionCheckSection(CheckDecisionRun(), "  \n");

        section.ShouldNotBeNull();
        section.ShouldContain("(The check's words could not be read back from its commit.)", Case.Sensitive);
        section.ShouldNotContain("> ", Case.Sensitive);
    }

    [Fact]
    public void ContinueWithoutResolutionCheckSection_LaterCheckPassed_DoesNotClaimTheLastCheckFailed()
    {
        // A workflow with a second Check after the one continued past: when that later Check passed,
        // the section still quotes the failing Check but does not say the last check failed.
        var run = BareRun(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Check,
                RunStepKind.Approve,
                RunStepKind.Edit,
                RunStepKind.Check,
                RunStepKind.Land)
            .WithStep(3, step => step with
            {
                Origin = RunStepOrigin.ReviewLoop,
                BlockPart = RunStepBlockPart.Tests,
                Decision = DecideAnswer.ContinueWithoutResolution,
            })
            .Succeeded(5, "The check passed.");

        var section = PullRequestWords.ContinueWithoutResolutionCheckSection(run, "FAIL\nReaderTests fails.");

        section.ShouldNotBeNull();
        section.ShouldContain("a later check in this run passed", Case.Sensitive);
        section.ShouldNotContain("its last check did not pass", Case.Sensitive);
        section.ShouldContain("> ReaderTests fails.", Case.Sensitive);
    }

    [Fact]
    public void ContinueWithoutResolutionCheckSection_LandCheckDecisionAnswered_QuotesTheCheckWithoutTheConflict()
    {
        // A Land check decision continued without resolution is still about the check, not the base
        // merge, so the conflict section stays out of the pull request.
        var run = BareRun(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Check,
                RunStepKind.Approve,
                RunStepKind.Land)
            .WithStep(3, step => step with { Origin = RunStepOrigin.LandLoop, Stage = RunStage.Delivery })
            .WithStep(4, step => step with
            {
                Origin = RunStepOrigin.LandLoop,
                ForACheck = true,
                Decision = DecideAnswer.ContinueWithoutResolution,
            }) with
        {
            BaseBranch = "main",
        };

        var section = PullRequestWords.ContinueWithoutResolutionCheckSection(run, "FAIL\nReaderTests fails.");

        section.ShouldNotBeNull();
        section.ShouldContain("> ReaderTests fails.", Case.Sensitive);
        PullRequestWords.ContinueWithoutResolutionConflictSection(run).ShouldBeNull();
    }

    [Fact]
    public void ContinueWithoutResolutionCheckSection_LandCheckLaterPassed_SaysALaterCheckPassed()
    {
        // A later Land-loop Check that passed gets the same opening as a workflow Check's.
        var run = BareRun(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Check,
                RunStepKind.Approve,
                RunStepKind.Check,
                RunStepKind.Land)
            .WithStep(3, step => step with { Origin = RunStepOrigin.LandLoop, Stage = RunStage.Delivery })
            .WithStep(4, step => step with
            {
                Origin = RunStepOrigin.LandLoop,
                ForACheck = true,
                Decision = DecideAnswer.ContinueWithoutResolution,
                Stage = RunStage.Delivery,
            })
            .WithStep(5, step => step with
            {
                Origin = RunStepOrigin.LandLoop,
                Stage = RunStage.Delivery,
                State = RunStepState.Succeeded,
                CheckVerdict = CheckVerdict.Pass,
            });

        var section = PullRequestWords.ContinueWithoutResolutionCheckSection(run, "FAIL\nReaderTests fails.");

        section.ShouldNotBeNull();
        section.ShouldContain("a later check in this run passed", Case.Sensitive);
    }

    [Fact]
    public async Task Body_WithAScopeNotice_ShowsTheScopeHeading()
    {
        // The reviewer's or fixer's own words about a change outside the card are carried to the
        // pull request under their own heading, in the body the description is built from.
        var body = await BuildBodyAsync(
            "PASS\n\nMust fix: none.\n\nNoticed outside this card's scope:\n"
            + "1. src/Config.cs also reads the old key.");

        body.ShouldContain("## Noticed outside this card's scope", Case.Sensitive);
        body.ShouldContain("src/Config.cs also reads the old key.", Case.Sensitive);
    }

    [Fact]
    public async Task Body_WithNoScopeNotice_OmitsTheScopeHeading()
    {
        var body = await BuildBodyAsync("PASS\n\nMust fix: none.");

        body.ShouldNotContain("Noticed outside this card's scope", Case.Sensitive);
    }

    [Fact]
    public async Task Body_WithFindingsContinuedWithoutResolution_ShowsTheContinuedHeading()
    {
        // The review's open Must fix findings are listed under their own heading, so a reader sees
        // what was left unresolved.
        var body = await BuildBodyAsync(
            "REVISE\n\nMust fix:\n1. src/Reader.cs:2 does not buffer.",
            continuedWithoutResolution: true);

        body.ShouldContain("## Continued with open findings", Case.Sensitive);
        body.ShouldContain("src/Reader.cs:2 does not buffer.", Case.Sensitive);
    }

    [Fact]
    public async Task Body_ReviewEndedAtTheNitCutoff_ListsTheNitsAfterTheLevel()
    {
        // The cutoff is where the run stopped, so the Nits it left are named in "What the run did",
        // beside the level that made them required.
        var run = ReviewedRun().Recording(
            3,
            "review-commit",
            null,
            verdict: ReviewVerdict.Pass,
            findings: new StepFindings
            {
                Reports =
                [
                    new FindingReport
                    {
                        Id = "R1-1",
                        Bucket = FindingBucket.Nit,
                        What = "The Reader's name is vague.",
                        File = "src/Reader.cs",
                        Line = 12,
                        Breaks = "The card names it a buffer.",
                    },
                    new FindingReport
                    {
                        Id = "R1-2",
                        Bucket = FindingBucket.Nit,
                        What = "The test's name is vague.",
                        Breaks = "The card names the test.",
                    },
                ],
            },
            endedAtNitCutoff: true) with { Level = ReviewLevels.ExhaustiveName };

        var words = new PullRequestWords(new BodyCommits("PASS\n\nMust fix: none."), NullLogger<PullRequestWords>.Instance);
        var body = await words.BodyAsync(run, DiffSize.Nothing);

        var level = body.IndexOf("The review level was", StringComparison.Ordinal);
        var cutoff = body.IndexOf("It left 2 Nits past the Nit cutoff: R1-1 (src/Reader.cs:12), R1-2.", StringComparison.Ordinal);

        level.ShouldBeGreaterThanOrEqualTo(0);
        cutoff.ShouldBeGreaterThan(level);
    }

    [Fact]
    public async Task BodyAsync_ReviewEndedAtTheNitCutoffWithOneNit_NamesItInTheSingular()
    {
        // One left Nit is "1 Nit": the count names the item, so the plural would read wrong.
        var run = ReviewedRun().Recording(
            3,
            "review-commit",
            null,
            verdict: ReviewVerdict.Pass,
            findings: new StepFindings
            {
                Reports =
                [
                    new FindingReport
                    {
                        Id = "R1-1",
                        Bucket = FindingBucket.Nit,
                        What = "The Reader's name is vague.",
                        File = "src/Reader.cs",
                        Line = 12,
                        Breaks = "The card names it a buffer.",
                    },
                ],
            },
            endedAtNitCutoff: true) with { Level = ReviewLevels.ExhaustiveName };

        var words = new PullRequestWords(new BodyCommits("PASS\n\nMust fix: none."), NullLogger<PullRequestWords>.Instance);
        var body = await words.BodyAsync(run, DiffSize.Nothing);

        body.ShouldContain("It left 1 Nit past the Nit cutoff: R1-1 (src/Reader.cs:12).", Case.Sensitive);
        body.ShouldNotContain("1 Nits", Case.Sensitive);
    }

    [Fact]
    public async Task BodyAsync_RunStartedBySomeone_BlockNamesTheLoginAndNoComputer()
    {
        var body = await BodyOf(WithPicks(ReviewedRun(), startedBy: "octocat", profile: null));
        var block = RunBlockReader.Read(body);

        block.ShouldNotBeNull();
        block.StartedBy.ShouldBe("octocat");
        body.ShouldNotContain("\"computer\"", Case.Sensitive);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task BodyAsync_NothingToName_BlockLeavesStartedByAndProfileOut(string? startedBy)
    {
        var body = await BodyOf(WithPicks(ReviewedRun(), startedBy, profile: null));
        var block = RunBlockReader.Read(body);

        block.ShouldNotBeNull();
        block.StartedBy.ShouldBeNull();
        block.Profile.ShouldBeNull();
    }

    [Fact]
    public async Task BodyAsync_RunWithAProfile_BlockCarriesTheProfilesName()
    {
        var body = await BodyOf(WithPicks(ReviewedRun(), startedBy: null, profile: "fast"));
        var block = RunBlockReader.Read(body);

        block.ShouldNotBeNull();
        block.Profile.ShouldBe("fast");
    }

    [Fact]
    public async Task Body_WithNoOpenFindings_OmitsTheContinuedHeading()
    {
        // A clean review has nothing open to list, even when the person continued without
        // resolution, so the heading over an empty list is not drawn.
        var body = await BuildBodyAsync("MINOR\n\nMust fix: none.", continuedWithoutResolution: true);

        body.ShouldNotContain("Continued with open findings", Case.Sensitive);
    }

    [Fact]
    public async Task Body_AnsweredReviewDecision_ListsItsReasonThenTheChoice()
    {
        // The decision keeps why it paused once answered, so "What the run did" repeats the reason
        // and the person's choice rather than only that the run carried on.
        var run = BareRun(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Approve,
                RunStepKind.Land)
            .Succeeded(3, "Reviewed the change.")
            .Recording(3, "review-commit", null)
            .WithStep(4, step => step with
            {
                Origin = RunStepOrigin.ReviewLoop,
                Decision = DecideAnswer.ContinueWithFeedback,
                Detail = LoopRules.AnsweredSentence("A flag.", DecideAnswer.ContinueWithFeedback),
            }) with
        {
            Directory = "C:\\does-not-exist",
            BaseBranch = "main",
            BaseCommit = "basecafe0",
        };

        var words = new PullRequestWords(
            new BodyCommits("PASS\n\nMust fix: none."), NullLogger<PullRequestWords>.Instance);

        var body = await words.BodyAsync(run, DiffSize.Nothing);

        body.ShouldContain("- **approve** — A flag. — Continued with feedback.", Case.Sensitive);
    }

    [Fact]
    public async Task Body_WithACheckContinuedWithoutResolution_ShowsTheCheckHeading()
    {
        // A check decision continued without resolution quotes the failing Check in the body, under
        // its own heading, so a reader sees what did not pass (#195).
        var run = CheckDecisionRun()
            .Succeeded(3, "The build and tests failed.")
            .Recording(3, "check-commit", null) with
        {
            Directory = "C:\\does-not-exist",
            BaseBranch = "main",
            BaseCommit = "basecafe0",
        };

        var words = new PullRequestWords(
            new BodyCommits("", "FAIL\nReaderTests fails."), NullLogger<PullRequestWords>.Instance);

        var body = await words.BodyAsync(run, DiffSize.Nothing);

        body.ShouldContain("## Continued without a passing check", Case.Sensitive);
        body.ShouldContain("> FAIL", Case.Sensitive);
        body.ShouldContain("> ReaderTests fails.", Case.Sensitive);
    }

    [Fact]
    public async Task Body_WithATestsDecisionOfTheBlock_NamesThePauseForTheTests()
    {
        // A tests-part pause is a review-loop decision by origin, but it is about a failing Check.
        var run = BlockRunWithATestsDecisionAnswered()
            .Succeeded(3, "The build and tests failed.")
            .Recording(3, "check-commit", null) with
        {
            Directory = "C:\\does-not-exist",
            BaseBranch = "main",
            BaseCommit = "basecafe0",
        };

        var words = new PullRequestWords(
            new BodyCommits("", "FAIL\nReaderTests fails."), NullLogger<PullRequestWords>.Instance);

        var body = await words.BodyAsync(run, DiffSize.Nothing);

        body.ShouldContain("- Pause 5 (review block's tests): continued anyway", Case.Sensitive);
        body.ShouldNotContain("(review loop)", Case.Sensitive);
    }

    [Fact]
    public void ContinueWithoutResolutionCheckSection_JudgeHeldBackTheCheckAfterASignOff_NamesTheReviewFixWithoutClaimingAFailure()
    {
        // The Check passed, a review Fix followed, the reviews signed off, and the judge paused before
        // the Check added to test that Fix. No Check failed, and the review Fix was never tested.
        var run = BareRun(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Check,
                RunStepKind.Review,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Approve,
                RunStepKind.Land)
            .WithStep(3, step => step with { BlockPart = RunStepBlockPart.Tests, State = RunStepState.Succeeded })
            .WithStep(4, step => step with { BlockPart = RunStepBlockPart.Reviews, State = RunStepState.Succeeded })
            .WithStep(5, step => step with
            {
                Name = "Fix",
                Origin = RunStepOrigin.ReviewLoop,
                Round = 1,
                BlockPart = RunStepBlockPart.Reviews,
                State = RunStepState.Succeeded,
            })
            .WithStep(6, step => step with
            {
                Origin = RunStepOrigin.ReviewLoop,
                Round = 1,
                BlockPart = RunStepBlockPart.Reviews,
                State = RunStepState.Succeeded,
            })
            .WithStep(7, step => step with
            {
                Origin = RunStepOrigin.ConflictJudge,
                EndedLoop = RunStepOrigin.ReviewLoop,
                BlockPart = RunStepBlockPart.Tests,
                Decision = DecideAnswer.ContinueWithoutResolution,
            });

        var section = PullRequestWords.ContinueWithoutResolutionCheckSection(run, "");

        section.ShouldNotBeNull();
        section.ShouldStartWith(
            "A person chose to land this change without running its check again after the reviews' fixes.",
            Case.Sensitive);
        section.ShouldNotContain("did not pass", Case.Sensitive);
        section.ShouldNotContain("could not be read back", Case.Sensitive);
        section.ShouldContain("No check ran after these fixes: Fix (round 1)", Case.Sensitive);
    }

    [Fact]
    public async Task Body_ConflictJudgeQuestion_ListsItUnderBothNewHeadings()
    {
        // A question the judge asked is one of the run's concerns, so the body lists it with its
        // answer, and lists the pause it stopped at with every concern's own id.
        var decision = new PauseConcern
        {
            Id = "5.1",
            Kind = PauseConcernKind.JudgeQuestion,
            Sentence = "Is this allowed?",
            Seen = "The change ignores the card.",
            Reason = "rule-gap",
            Session = 1,
            Place = 0,
        };

        var run = BareRun(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Approve,
                RunStepKind.Land)
            .Succeeded(3, "Reviewed the change.")
            .Recording(3, "review-commit", null, verdict: ReviewVerdict.Pass)
            .WithStep(4, step => step with
            {
                Origin = RunStepOrigin.ConflictJudge,
                Decision = DecideAnswer.ContinueWithFeedback,
                Detail = LoopRules.AnsweredSentence("The judge asked.", DecideAnswer.ContinueWithFeedback),
                Concerns = [decision],
            }) with
        {
            Directory = "C:\\does-not-exist",
            BaseBranch = "main",
            BaseCommit = "basecafe0",
        };

        var body = await new PullRequestWords(new BodyCommits("Must fix: none."), NullLogger<PullRequestWords>.Instance)
            .BodyAsync(run, DiffSize.Nothing);

        body.ShouldContain("## Raised by the conflict judge", Case.Sensitive);
        body.ShouldContain("Is this allowed?", Case.Sensitive);
        body.ShouldContain("The change ignores the card.", Case.Sensitive);
        body.ShouldContain("continued with feedback", Case.Sensitive);
        body.ShouldContain("## Where the run asked the person", Case.Sensitive);
        body.ShouldContain("5.1 (the judge's question)", Case.Sensitive);
    }

    [Fact]
    public async Task Body_HeldFilesInAPause_ListEachFilesAllowOrDropAndAnAskedAgainPause()
    {
        var run = BareRun(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Approve,
                RunStepKind.Land)
            .Succeeded(3, "Reviewed the change.")
            .Recording(3, "review-commit", null, verdict: ReviewVerdict.Pass)
            .WithStep(4, step => step with
            {
                Origin = RunStepOrigin.LockedFiles,
                Decision = DecideAnswer.ContinueWithFeedback,
                Detail = LoopRules.AnsweredSentence("Locked files changed.", DecideAnswer.ContinueWithFeedback),
                Concerns =
                [
                    new PauseConcern
                    {
                        Id = "5.1",
                        Kind = PauseConcernKind.LockedFiles,
                        Sentence = "`CLAUDE.md` differs.",
                        File = "CLAUDE.md",
                        Answer = DecideAnswer.Allow,
                    },
                    new PauseConcern
                    {
                        Id = "3.2",
                        Kind = PauseConcernKind.LockedFiles,
                        Sentence = "`.claude/settings.json` differs.",
                        File = ".claude/settings.json",
                        Answer = DecideAnswer.Drop,
                        EarlierAllowNoLongerApplies = true,
                    },
                ],
            }) with
        {
            Directory = "C:\\does-not-exist",
            BaseBranch = "main",
            BaseCommit = "basecafe0",
        };

        var body = await new PullRequestWords(new BodyCommits("Must fix: none."), NullLogger<PullRequestWords>.Instance)
            .BodyAsync(run, DiffSize.Nothing);

        body.ShouldContain("5.1 (locked file): `CLAUDE.md` — allowed.", Case.Sensitive);
        body.ShouldContain("3.2 (locked file): `.claude/settings.json` — dropped.", Case.Sensitive);
        body.ShouldContain("The change you allowed no longer applies", Case.Sensitive);
        body.ShouldContain("Asked again from pause 3.", Case.Sensitive);
    }

    [Fact]
    public async Task BodyAsync_OutsideCardAskedAgainAndAllowed_NamesTheKindTheAnswerAndTheEarlierPause()
    {
        var run = BareRun(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Approve,
                RunStepKind.Approve,
                RunStepKind.Land)
            .WithStep(2, step => step with
            {
                Origin = RunStepOrigin.OutsideCard,
                Decision = DecideAnswer.Allow,
                Detail = "This card was opened by stranger.",
                Concerns =
                [
                    new PauseConcern
                    {
                        Id = "3.1",
                        Kind = PauseConcernKind.OutsideCard,
                        Sentence = "This card was opened by stranger.",
                        CardVersion = "first-version",
                        Answer = DecideAnswer.Allow,
                    },
                ],
            })
            .WithStep(3, step => step with
            {
                Origin = RunStepOrigin.OutsideCard,
                Decision = DecideAnswer.Allow,
                Detail = "This card was opened by stranger.",
                Concerns =
                [
                    new PauseConcern
                    {
                        Id = "3.1",
                        Kind = PauseConcernKind.OutsideCard,
                        Sentence = "This card was opened by stranger.",
                        CardVersion = "second-version",
                        Answer = DecideAnswer.Allow,
                    },
                ],
            }) with
        {
            Directory = "C:\\does-not-exist",
            BaseBranch = "main",
            BaseCommit = "basecafe0",
        };

        var body = await new PullRequestWords(new BodyCommits("Must fix: none."), NullLogger<PullRequestWords>.Instance)
            .BodyAsync(run, DiffSize.Nothing);

        body.ShouldContain("a card from outside", Case.Sensitive);
        body.ShouldContain("allowed", Case.Sensitive);
        body.ShouldContain("Asked again from pause 3.", Case.Sensitive);
    }

    /// <summary>
    /// A run whose pause 5 asked the judge's question and was answered with feedback, and whose pause
    /// 6 asks it again under the id pause 5 gave it.
    /// </summary>
    private static Run RunAskingAgain(DecideAnswer? secondAnswer) =>
        BareRun(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Approve,
                RunStepKind.Approve,
                RunStepKind.Land)
            .Succeeded(3, "Reviewed the change.")
            .Recording(3, "review-commit", null, verdict: ReviewVerdict.Pass)
            .WithStep(4, step => step with
            {
                Origin = RunStepOrigin.ConflictJudge,
                Decision = DecideAnswer.ContinueWithFeedback,
                Detail = LoopRules.AnsweredSentence("The judge asked.", DecideAnswer.ContinueWithFeedback),
                Concerns = [AskedQuestion()],
            })
            .WithStep(5, step => step with
            {
                Origin = RunStepOrigin.ConflictJudge,
                Decision = secondAnswer,
                Detail = "The conflict judge read your answer and found it left some questions open.",
                Concerns = [AskedQuestion() with { Missing = "Say why." }],
            }) with
        {
            Directory = "C:\\does-not-exist",
            BaseBranch = "main",
            BaseCommit = "basecafe0",
            Judge = new JudgePick { Agent = "claude" },
        };

    private static PauseConcern AskedQuestion() => new()
    {
        Id = "5.1",
        Kind = PauseConcernKind.JudgeQuestion,
        Sentence = "Is this allowed?",
        Seen = "The change ignores the card.",
        Reason = "rule-gap",
        Session = 1,
        Place = 0,
    };

    private static JudgeSessionSummary ReadingOf(
        Run run, JudgeSessionOutcome? outcome, params JudgeSituation[] situations) =>
        new()
        {
            Number = 1,
            StepId = run.Steps[4].Id,
            StepAttempt = run.Steps[4].Attempt,
            Moment = JudgeMoment.AfterAnswer,
            Outcome = outcome,
            Situations = situations,
        };

    private static JudgeSituation Press(string concern, string missing) => new()
    {
        Criterion = JudgeButtons.StillOpen,
        StillOpen = concern,
        Seen = missing,
        Evidence = "",
        WrittenBy = "judge",
    };

    private static Task<string> BodyWithSessions(Run run, params JudgeSessionSummary[] sessions) =>
        new PullRequestWords(
                new BodyCommits("Must fix: none."), NullLogger<PullRequestWords>.Instance, new SessionList(sessions))
            .BodyAsync(run, DiffSize.Nothing);

    [Fact]
    public async Task Body_AQuestionAskedAgain_ListsWhatWasMissingBeneathIt()
    {
        var body = await BodyWithSessions(RunAskingAgain(DecideAnswer.ContinueWithFeedback));

        body.ShouldContain("Asked again from pause 5.", Case.Sensitive);
        body.ShouldContain("What was missing: Say why.", Case.Sensitive);
    }

    [Fact]
    public async Task Body_AJudgeQuestionAskedAgain_IsListedOnceWithItsLastAnswerAndLeftOpen()
    {
        var body = await BodyWithSessions(RunAskingAgain(DecideAnswer.ContinueWithoutResolution));

        body.Split("**5.1**").Length.ShouldBe(2);
        body.ShouldContain("Answer: continued anyway — left open", Case.Sensitive);
    }

    [Fact]
    public async Task Body_AJudgeQuestionAnsweredByTheLastAsking_IsNotMarkedLeftOpen()
    {
        var body = await BodyWithSessions(RunAskingAgain(DecideAnswer.ContinueWithFeedback));

        body.Split("**5.1**").Length.ShouldBe(2);
        body.ShouldNotContain("left open", Case.Sensitive);
    }

    [Fact]
    public async Task Body_AReviewersQuestionLeftOpen_IsListedWithOpenFindingsById()
    {
        var run = BareRun(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Approve,
                RunStepKind.Land)
            .Succeeded(3, "Reviewed the change.")
            .Recording(3, "review-commit", null, verdict: ReviewVerdict.Pass)
            .WithStep(4, step => step with
            {
                Origin = RunStepOrigin.ReviewLoop,
                Decision = DecideAnswer.ContinueWithoutResolution,
                Concerns =
                [
                    new PauseConcern
                    {
                        Id = "5.1",
                        Kind = PauseConcernKind.ReviewerQuestion,
                        Sentence = "Reviewer: scope: Is this too broad?",
                    },
                ],
            }) with
        {
            Directory = "C:\\does-not-exist",
            BaseBranch = "main",
            BaseCommit = "basecafe0",
        };

        var body = await BodyWithSessions(run);

        body.ShouldContain("## Continued with open findings", Case.Sensitive);
        body.ShouldContain("- **5.1** Reviewer: scope: Is this too broad? — left open", Case.Sensitive);
    }

    [Fact]
    public async Task Body_AnAnswerWhoseReadingDidNotFinishDone_SaysEveryQuestionWasCountedAnswered()
    {
        var run = RunAskingAgain(null);
        var body = await BodyWithSessions(run, ReadingOf(run, JudgeSessionOutcome.DidNotRun));

        body.ShouldContain(
            "The conflict judge could not read this answer, so every question in it was counted as answered.",
            Case.Sensitive);
    }

    [Fact]
    public async Task Body_AnAnswerWhoseReadingWasDroppedByAToolStop_SaysEveryQuestionWasCountedAnswered()
    {
        var run = RunAskingAgain(null);
        var body = await BodyWithSessions(run, ReadingOf(run, JudgeSessionOutcome.Dropped));

        body.ShouldContain(
            "The conflict judge could not read this answer, so every question in it was counted as answered.",
            Case.Sensitive);
    }

    [Fact]
    public async Task Body_AReadingThatPressedNothing_SaysNothingOfIt()
    {
        var run = RunAskingAgain(null);
        var body = await BodyWithSessions(run, ReadingOf(run, JudgeSessionOutcome.Done));

        body.ShouldNotContain("could not read this answer", Case.Sensitive);
    }

    [Fact]
    public async Task Body_AReadingStillRunning_SaysNothingOfIt()
    {
        var run = RunAskingAgain(null);
        var body = await BodyWithSessions(run, ReadingOf(run, null));

        body.ShouldNotContain("could not read this answer", Case.Sensitive);
    }

    [Fact]
    public async Task Body_AnAnswerWithNoReadingAtAll_SaysNothingOfIt()
    {
        var body = await BodyWithSessions(RunAskingAgain(null));

        body.ShouldNotContain("could not read this answer", Case.Sensitive);
    }

    [Fact]
    public async Task Body_AReadingWhosePressesALaterPauseCarries_SaysNothingOfIt()
    {
        var run = RunAskingAgain(null);
        var body = await BodyWithSessions(run, ReadingOf(run, JudgeSessionOutcome.Done, Press("5.1", "Say why.")));

        body.ShouldNotContain("could not read this answer", Case.Sensitive);
    }

    [Fact]
    public async Task Body_AReadingWhosePressesNoLaterPauseCarries_SaysTheAnswerWasNotRead()
    {
        // The tool stopped between the reading and the write that asks again, so nothing was asked.
        var run = RunAskingAgain(null)
            .WithStep(5, step => step with { Concerns = [AskedQuestion() with { Id = "5.2" }] });
        var body = await BodyWithSessions(run, ReadingOf(run, JudgeSessionOutcome.Done, Press("5.1", "Say why.")));

        body.ShouldContain("could not read this answer", Case.Sensitive);
    }

    [Fact]
    public async Task Body_APressOfAReading_IsNotCountedAsASituation()
    {
        var run = BareRun(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Approve,
                RunStepKind.Land)
            .Succeeded(3, "Reviewed the change.")
            .Recording(3, "review-commit", null, verdict: ReviewVerdict.Pass) with
        {
            Directory = "C:\\does-not-exist",
            BaseBranch = "main",
            BaseCommit = "basecafe0",
            Judge = new JudgePick { Agent = "claude" },
        };

        var body = await BodyWithSessions(run, ReadingOf(run, JudgeSessionOutcome.Done, Press("5.1", "Say why.")));

        body.ShouldNotContain("## Raised by the conflict judge", Case.Sensitive);
        body.ShouldNotContain("recorded 1 situation", Case.Sensitive);
    }

    [Fact]
    public async Task Body_JudgeRecordedSituationsOnly_CountsThemInOneLine()
    {
        // A session that recorded without asking puts nothing in the body's list, only the count
        // that says where the situations can be read.
        var run = BareRun(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Land)
            .Succeeded(3, "Reviewed the change.")
            .Recording(3, "review-commit", null, verdict: ReviewVerdict.Pass) with
        {
            Directory = "C:\\does-not-exist",
            BaseBranch = "main",
            BaseCommit = "basecafe0",
        };

        var sessions = new SessionList(
        [
            new JudgeSessionSummary
            {
                Number = 1,
                StepId = 3,
                Moment = JudgeMoment.AfterRound,
                Situations =
                [
                    new JudgeSituation
                    {
                        Criterion = "rule-gap",
                        Seen = "The change ignores the card.",
                        Evidence = "card.md:1",
                        WrittenBy = "judge",
                    },
                ],
            },
        ]);

        var body = await new PullRequestWords(
                new BodyCommits("Must fix: none."), NullLogger<PullRequestWords>.Instance, sessions)
            .BodyAsync(run, DiffSize.Nothing);

        body.ShouldContain("## Raised by the conflict judge", Case.Sensitive);
        body.ShouldContain("recorded 1 situation", Case.Sensitive);
        body.ShouldNotContain("## Where the run asked the person", Case.Sensitive);
    }

    [Fact]
    public async Task Body_JudgeSessionThatDidNotRun_HasNoJudgeSection()
    {
        // The tool notes a session that did not run as a situation of its own; the judge named
        // nothing, so the body says nothing of it.
        var run = BareRun(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Land)
            .Succeeded(3, "Reviewed the change.")
            .Recording(3, "review-commit", null, verdict: ReviewVerdict.Pass) with
        {
            Directory = "C:\\does-not-exist",
            BaseBranch = "main",
            BaseCommit = "basecafe0",
        };

        var sessions = new SessionList(
        [
            new JudgeSessionSummary
            {
                Number = 1,
                StepId = 3,
                Moment = JudgeMoment.AfterRound,
                Situations =
                [
                    new JudgeSituation
                    {
                        Criterion = JudgeCriteria.DidNotRun,
                        Seen = "The judge's agent is not set up.",
                        Evidence = "The tool wrote this; the judge did not run to completion.",
                        WrittenBy = "tool",
                    },
                ],
            },
        ]);

        var body = await new PullRequestWords(
                new BodyCommits("Must fix: none."), NullLogger<PullRequestWords>.Instance, sessions)
            .BodyAsync(run, DiffSize.Nothing);

        body.ShouldNotContain("## Raised by the conflict judge", Case.Sensitive);
    }

    [Fact]
    public async Task Body_AChangeNoReviewSaw_ListsTheSucceededFixAndResolve()
    {
        // A Land-loop Fix and a Land-loop Resolve both ran after the last review, so no review saw
        // them. A Fix that failed is not listed even though its commit changed files, because no
        // reader is asked to review a step that did not succeed.
        var run = BareRun(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Edit,
                RunStepKind.Edit,
                RunStepKind.Edit,
                RunStepKind.Land)
            .Succeeded(3, "Reviewed the change in 9s: PASS.")
            .WithStep(3, step => step with { Commit = "review-commit" })
            .WithStep(4, step => step with
            {
                Name = "Fix",
                Origin = RunStepOrigin.LandLoop,
                State = RunStepState.Succeeded,
                StartCommit = "fix-base",
                Commit = "fix-changed",
                Detail = "Fixed what the check found.",
            })
            .WithStep(5, step => step with
            {
                Name = "Resolve",
                Origin = RunStepOrigin.LandLoop,
                State = RunStepState.Succeeded,
                StartCommit = "resolve-base",
                Commit = "resolve-changed",
                Detail = "Resolved the conflict.",
            })
            .WithStep(6, step => step with
            {
                Name = "Failed fix",
                Origin = RunStepOrigin.ReviewLoop,
                State = RunStepState.Failed,
                StartCommit = "failed-base",
                Commit = "failed-commit",
                Detail = "The failed fix changed files but is not listed.",
            }) with
        {
            Directory = "C:\\does-not-exist",
            BaseBranch = "main",
            BaseCommit = "basecafe0",
        };

        var commits = new BodyCommits("")
        {
            SizeOfCommit = _ => new DiffSize(1, 1, 1),
        };

        var body = await new PullRequestWords(commits, NullLogger<PullRequestWords>.Instance)
            .BodyAsync(run, DiffSize.Nothing);

        var section = Section(body, "Changed after the last review");

        section.ShouldContain("Fixed what the check found.", Case.Sensitive);
        section.ShouldContain("Resolved the conflict.", Case.Sensitive);
        section.ShouldNotContain("The failed fix changed files but is not listed.", Case.Sensitive);
    }

    [Fact]
    public async Task BodyAsync_ALandReviewAfterAResolveThenItsFix_NamesTheFixAndNotTheResolve()
    {
        // The Land loop's review read the Resolve, so it is not named; the review's own Fix and a
        // Resolve after the review reach the pull request with no review after them.
        var run = BareRun(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Review,
                RunStepKind.Edit,
                RunStepKind.Edit,
                RunStepKind.Land)
            .Succeeded(3, "Reviewed the change in 9s: PASS.")
            .WithStep(3, step => step with { Commit = "review-commit" })
            .WithStep(4, step => step with
            {
                Name = "Resolve",
                Origin = RunStepOrigin.LandLoop,
                State = RunStepState.Succeeded,
                StartCommit = "resolve-base",
                Commit = "resolve-changed",
                Detail = "Resolved the conflict.",
            })
            .WithStep(5, step => step with
            {
                Origin = RunStepOrigin.LandLoop,
                Stage = RunStage.Delivery,
                State = RunStepState.Succeeded,
            })
            .WithStep(6, step => step with
            {
                Origin = RunStepOrigin.LandLoop,
                Stage = RunStage.Delivery,
                State = RunStepState.Succeeded,
                ReviewerRole = ReviewerRole.Second,
            })
            .WithStep(7, step => step with
            {
                Name = "Fix",
                Origin = RunStepOrigin.LandLoop,
                State = RunStepState.Succeeded,
                StartCommit = "land-fix-base",
                Commit = "land-fix-changed",
                ForTheLandReview = true,
                Detail = "Fixed what the Land review found.",
            })
            .WithStep(8, step => step with
            {
                Name = "Resolve",
                Origin = RunStepOrigin.LandLoop,
                State = RunStepState.Succeeded,
                StartCommit = "late-resolve-base",
                Commit = "late-resolve-changed",
                Detail = "Resolved a later conflict.",
            }) with
        {
            Directory = "C:\\does-not-exist",
            BaseBranch = "main",
            BaseCommit = "basecafe0",
        };

        var commits = new BodyCommits("")
        {
            SizeOfCommit = _ => new DiffSize(1, 1, 1),
        };

        var body = await new PullRequestWords(commits, NullLogger<PullRequestWords>.Instance)
            .BodyAsync(run, DiffSize.Nothing);

        var section = Section(body, "Changed after the last review");

        section.ShouldNotContain("Resolved the conflict.", Case.Sensitive);
        section.ShouldContain("Fixed what the Land review found.", Case.Sensitive);
        section.ShouldContain("Resolved a later conflict.", Case.Sensitive);
    }

    [Fact]
    public async Task Body_ABlockContinuedAnywayThenALandReview_KeepsTheBlocksOpenFindings()
    {
        // The block's pause is what its findings belong to. A Land review that follows the block
        // must not stand in for the block's own last round, or the block's open findings vanish
        // from the description while the posted comment still points at them.
        var run = BareRun(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Approve,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Review,
                RunStepKind.Land)
            .Succeeded(3, "Reviewed the change in 9s: REVISE.")
            .WithStep(3, step => step with
            {
                Commit = "review-commit",
                BlockPart = RunStepBlockPart.Reviews,
            })
            .WithStep(4, step => step with
            {
                Origin = RunStepOrigin.ReviewLoop,
                BlockPart = RunStepBlockPart.Reviews,
                Decision = DecideAnswer.ContinueWithoutResolution,
            })
            .WithStep(5, step => step with
            {
                Name = "Resolve",
                Origin = RunStepOrigin.LandLoop,
                State = RunStepState.Succeeded,
                StartCommit = "resolve-base",
                Commit = "resolve-changed",
            })
            .WithStep(6, step => step with
            {
                Origin = RunStepOrigin.LandLoop,
                Stage = RunStage.Delivery,
                State = RunStepState.Succeeded,
            })
            .WithStep(7, step => step with
            {
                Origin = RunStepOrigin.LandLoop,
                Stage = RunStage.Delivery,
                State = RunStepState.Succeeded,
                ReviewerRole = ReviewerRole.Second,
            }) with
        {
            Directory = "C:\\does-not-exist",
            BaseBranch = "main",
            BaseCommit = "basecafe0",
        };

        var body = await new PullRequestWords(
                new BodyCommits("REVISE\n\nMust fix:\n1. src/Reader.cs:2 does not buffer."),
                NullLogger<PullRequestWords>.Instance)
            .BodyAsync(run, DiffSize.Nothing);

        Section(body, "Continued with open findings")
            .ShouldContain("src/Reader.cs:2 does not buffer.", Case.Sensitive);
    }

    [Fact]
    public void ContinueWithoutResolutionFindingsSection_LandReviewContinuedAnyway_ListsItsOpenMustFix()
    {
        var run = BareRun(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Approve,
                RunStepKind.Land)
            .WithStep(3, step => step with
            {
                Origin = RunStepOrigin.LandLoop,
                Stage = RunStage.Delivery,
                State = RunStepState.Succeeded,
            })
            .WithStep(4, step => step with
            {
                Origin = RunStepOrigin.LandLoop,
                Stage = RunStage.Delivery,
                ForTheLandReview = true,
                Decision = DecideAnswer.ContinueWithoutResolution,
            });

        var section = PullRequestWords.ContinueWithoutResolutionFindingsSection(
            run,
            "REVISE\n\nMust fix:\n1. src/Reader.cs:2 does not buffer.");

        section.ShouldNotBeNull();
        section.ShouldContain("src/Reader.cs:2 does not buffer.", Case.Sensitive);
    }

    [Theory]
    [InlineData("Block")]
    [InlineData("Land")]
    [InlineData("BlockThenLand")]
    public async Task BodyAsync_CommentPosted_OpenFindingsStayListed(string kind)
    {
        // The comment has a row for each finding, but a person still has to decide these, so the
        // description keeps them whichever review they came from.
        var run = OpenFindingsRun(kind) with
        {
            Directory = "C:\\does-not-exist",
            BaseBranch = "main",
            BaseCommit = "basecafe0",
            ReviewComment = ReviewComment.Posted(CommentAddress),
        };

        var body = await new PullRequestWords(
                new BodyCommits("REVISE\n\nMust fix:\n1. src/Reader.cs:2 does not buffer."),
                NullLogger<PullRequestWords>.Instance)
            .BodyAsync(run, DiffSize.Nothing);

        body.ShouldContain("[the review comment]", Case.Sensitive);
        Section(body, "Continued with open findings")
            .ShouldContain("src/Reader.cs:2 does not buffer.", Case.Sensitive);
    }

    /// <summary>A run whose person continued a review loop without resolution, by one of three routes.</summary>
    private static Run OpenFindingsRun(string kind) => kind switch
    {
        "Block" => BareRun(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Approve,
                RunStepKind.Land)
            .Succeeded(3, "Reviewed the change.")
            .Recording(3, "review-commit", null, verdict: ReviewVerdict.Revise)
            .WithStep(4, step => step with
            {
                Origin = RunStepOrigin.ReviewLoop,
                Decision = DecideAnswer.ContinueWithoutResolution,
            }),

        "Land" => BareRun(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Approve,
                RunStepKind.Land)
            .WithStep(3, step => step with
            {
                Origin = RunStepOrigin.LandLoop,
                Stage = RunStage.Delivery,
                State = RunStepState.Succeeded,
                Commit = "review-commit",
                ReviewVerdict = ReviewVerdict.Revise,
            })
            .WithStep(4, step => step with
            {
                Origin = RunStepOrigin.LandLoop,
                Stage = RunStage.Delivery,
                ForTheLandReview = true,
                Decision = DecideAnswer.ContinueWithoutResolution,
            }),

        _ => BareRun(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Approve,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Review,
                RunStepKind.Land)
            .Succeeded(3, "Reviewed the change in 9s: REVISE.")
            .WithStep(3, step => step with
            {
                Commit = "review-commit",
                BlockPart = RunStepBlockPart.Reviews,
            })
            .WithStep(4, step => step with
            {
                Origin = RunStepOrigin.ReviewLoop,
                BlockPart = RunStepBlockPart.Reviews,
                Decision = DecideAnswer.ContinueWithoutResolution,
            })
            .WithStep(5, step => step with
            {
                Name = "Resolve",
                Origin = RunStepOrigin.LandLoop,
                State = RunStepState.Succeeded,
                StartCommit = "resolve-base",
                Commit = "resolve-changed",
            })
            .WithStep(6, step => step with
            {
                Origin = RunStepOrigin.LandLoop,
                Stage = RunStage.Delivery,
                State = RunStepState.Succeeded,
            })
            .WithStep(7, step => step with
            {
                Origin = RunStepOrigin.LandLoop,
                Stage = RunStage.Delivery,
                State = RunStepState.Succeeded,
                ReviewerRole = ReviewerRole.Second,
            }),
    };

    [Fact]
    public async Task Body_ATestFixAfterTheReviewsEnded_IsNamedAsAChangeNoReviewSaw()
    {
        // The reviews ended without resolution, and the Check after them still asked for a Fix, which
        // reaches the pull request with no review after it.
        var run = BareRun(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Approve,
                RunStepKind.Check,
                RunStepKind.Edit,
                RunStepKind.Land)
            .Succeeded(3, "Reviewed the change in 9s: REVISE.")
            .WithStep(3, step => step with { Commit = "review-commit", BlockPart = RunStepBlockPart.Reviews })
            .WithStep(4, step => step with
            {
                Origin = RunStepOrigin.ReviewLoop,
                BlockPart = RunStepBlockPart.Reviews,
                Decision = DecideAnswer.ContinueWithoutResolution,
            })
            .WithStep(5, step => step with
            {
                Origin = RunStepOrigin.ReviewLoop,
                BlockPart = RunStepBlockPart.Tests,
            })
            .WithStep(6, step => step with
            {
                Name = "Fix",
                Origin = RunStepOrigin.ReviewLoop,
                BlockPart = RunStepBlockPart.Tests,
                State = RunStepState.Succeeded,
                StartCommit = "fix-base",
                Commit = "fix-changed",
                Detail = "Fixed what the check found.",
            }) with
        {
            Directory = "C:\\does-not-exist",
            BaseBranch = "main",
            BaseCommit = "basecafe0",
        };

        var commits = new BodyCommits("") { SizeOfCommit = _ => new DiffSize(1, 1, 1) };

        var body = await new PullRequestWords(commits, NullLogger<PullRequestWords>.Instance)
            .BodyAsync(run, DiffSize.Nothing);

        Section(body, "Changed after the last review").ShouldContain("Fixed what the check found.", Case.Sensitive);
    }

    [Fact]
    public async Task Body_AFixASecondReviewSaw_IsNotListed()
    {
        // A Fix a later Review successfully read is exactly the change a review saw, so it is not
        // named as one no review saw.
        var run = BareRun(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Land)
            .Succeeded(3, "Reviewed the change in 9s: REVISE.")
            .WithStep(3, step => step with { Commit = "review-1" })
            .WithStep(4, step => step with
            {
                Name = "Fix",
                Origin = RunStepOrigin.ReviewLoop,
                State = RunStepState.Succeeded,
                StartCommit = "fix-base",
                Commit = "fix-changed",
                Detail = "Fixed the finding.",
            })
            .Succeeded(5, "Reviewed the change in 9s: PASS.")
            .WithStep(5, step => step with { Commit = "review-2" }) with
        {
            Directory = "C:\\does-not-exist",
            BaseBranch = "main",
            BaseCommit = "basecafe0",
        };

        var commits = new BodyCommits("") { SizeOfCommit = _ => new DiffSize(1, 1, 1) };

        var body = await new PullRequestWords(commits, NullLogger<PullRequestWords>.Instance)
            .BodyAsync(run, DiffSize.Nothing);

        body.ShouldNotContain("## Changed after the last review", Case.Sensitive);
    }

    [Fact]
    public async Task Body_AFixThatChangedOnlyTheRunsOwnFiles_IsNotListed()
    {
        // MeasureAsync leaves the bookkeeping folder out, so a Fix whose commit changed nothing else
        // changed nothing of the work and is not a change after the last review.
        var run = BareRun(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Edit,
                RunStepKind.Land)
            .Succeeded(3, "Reviewed the change in 9s: PASS.")
            .WithStep(3, step => step with { Commit = "review-commit" })
            .WithStep(4, step => step with
            {
                Name = "Fix",
                Origin = RunStepOrigin.LandLoop,
                State = RunStepState.Succeeded,
                StartCommit = "fix-base",
                Commit = "fix-own",
                Detail = "Fixed what the check found.",
            }) with
        {
            Directory = "C:\\does-not-exist",
            BaseBranch = "main",
            BaseCommit = "basecafe0",
        };

        var commits = new BodyCommits("") { SizeOfCommit = _ => DiffSize.Nothing };

        var body = await new PullRequestWords(commits, NullLogger<PullRequestWords>.Instance)
            .BodyAsync(run, DiffSize.Nothing);

        body.ShouldNotContain("## Changed after the last review", Case.Sensitive);
    }

    [Fact]
    public async Task Body_ACheckThatLeftStrayFiles_IsListedWithThem()
    {
        // A Review or a Check that was told only to read but left a file behind has it named where a
        // reader sees which part of the branch no review covers.
        var run = BareRun(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Check,
                RunStepKind.Land)
            .Succeeded(3, "The build and tests passed.")
            .WithStep(3, step => step with
            {
                Commit = "check-commit",
                FilesCommittedApart = ["notes.md", "generated.txt"],
            }) with
        {
            Directory = "C:\\does-not-exist",
            BaseBranch = "main",
            BaseCommit = "basecafe0",
        };

        var body = await new PullRequestWords(new BodyCommits(""), NullLogger<PullRequestWords>.Instance)
            .BodyAsync(run, DiffSize.Nothing);

        body.ShouldContain("## Changed after the last review", Case.Sensitive);
        body.ShouldContain("notes.md", Case.Sensitive);
        body.ShouldContain("generated.txt", Case.Sensitive);
    }

    [Fact]
    public async Task Body_AReviewWithNoStrayFiles_IsNotListed()
    {
        // A Review that left nothing behind is not a change after the last review, so the heading is
        // not drawn over it.
        var run = BareRun(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Land)
            .Succeeded(3, "Reviewed the change in 9s: PASS.")
            .WithStep(3, step => step with { Commit = "review-commit" }) with
        {
            Directory = "C:\\does-not-exist",
            BaseBranch = "main",
            BaseCommit = "basecafe0",
        };

        var body = await new PullRequestWords(new BodyCommits(""), NullLogger<PullRequestWords>.Instance)
            .BodyAsync(run, DiffSize.Nothing);

        body.ShouldNotContain("## Changed after the last review", Case.Sensitive);
    }

    [Fact]
    public async Task Body_WithoutAnyChangeAfterTheLastReview_OmitsTheHeading()
    {
        // A run with no such change gets the description it got before the section existed.
        var run = BareRun(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Land)
            .Succeeded(0, "Copied the repository.")
            .Succeeded(1, "Wrote a plan.")
            .Succeeded(3, "Reviewed the change in 9s: PASS.") with
        {
            Directory = "C:\\does-not-exist",
            BaseBranch = "main",
            BaseCommit = "basecafe0",
        };

        var body = await new PullRequestWords(new BodyCommits(""), NullLogger<PullRequestWords>.Instance)
            .BodyAsync(run, DiffSize.Nothing);

        body.ShouldNotContain("## Changed after the last review", Case.Sensitive);
    }

    [Fact]
    public async Task Body_AReviewThatLeftStrayFiles_IsListedWithThem()
    {
        // The same rule for a Review: what it left is named on its own line, after the lead.
        var run = BareRun(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Land)
            .Succeeded(3, "Reviewed the change in 9s: PASS.")
            .WithStep(3, step => step with
            {
                Commit = "review-commit",
                FilesCommittedApart = ["notes.md"],
            }) with
        {
            Directory = "C:\\does-not-exist",
            BaseBranch = "main",
            BaseCommit = "basecafe0",
        };

        var body = await new PullRequestWords(new BodyCommits(""), NullLogger<PullRequestWords>.Instance)
            .BodyAsync(run, DiffSize.Nothing);

        var section = Section(body, "Changed after the last review");

        section.ShouldContain("Reviewed the change in 9s: PASS.", Case.Sensitive);
        section.ShouldContain("It left notes.md.", Case.Sensitive);
    }

    [Fact]
    public async Task Body_ACheckWithNoStrayFiles_IsNotListed()
    {
        // A Check that only read is not a change after the last review.
        var run = BareRun(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Check,
                RunStepKind.Land)
            .Succeeded(3, "The build and tests passed.")
            .WithStep(3, step => step with { Commit = "check-commit" }) with
        {
            Directory = "C:\\does-not-exist",
            BaseBranch = "main",
            BaseCommit = "basecafe0",
        };

        var body = await new PullRequestWords(new BodyCommits(""), NullLogger<PullRequestWords>.Instance)
            .BodyAsync(run, DiffSize.Nothing);

        body.ShouldNotContain("## Changed after the last review", Case.Sensitive);
    }

    [Fact]
    public async Task Body_TheWorkflowsOwnEditWithNoReview_IsNotListed()
    {
        // The card's own Edit is the change itself, not a fix made after a review, even in a run
        // with no Review to see it: only a Fix or a Resolve is named.
        var run = BareRun(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Check,
                RunStepKind.Land)
            .WithStep(2, step => step with
            {
                State = RunStepState.Succeeded,
                StartCommit = "edit-base",
                Commit = "edit-changed",
                Detail = "Changed the reader.",
            })
            .Succeeded(3, "The build and tests passed.") with
        {
            Directory = "C:\\does-not-exist",
            BaseBranch = "main",
            BaseCommit = "basecafe0",
        };

        var commits = new BodyCommits("") { SizeOfCommit = _ => new DiffSize(3, 40, 2) };

        var body = await new PullRequestWords(commits, NullLogger<PullRequestWords>.Instance)
            .BodyAsync(run, DiffSize.Nothing);

        body.ShouldNotContain("## Changed after the last review", Case.Sensitive);
    }

    [Fact]
    public async Task Body_AFixWithNoRecordedCommit_IsListed()
    {
        // Its commit was never written, so what it changed cannot be measured and still reaches the
        // branch in the next step's commit: it is named rather than left out.
        var run = BareRun(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Edit,
                RunStepKind.Land)
            .Succeeded(3, "Reviewed the change in 9s: PASS.")
            .WithStep(3, step => step with { Commit = "review-commit" })
            .WithStep(4, step => step with
            {
                Name = "Fix",
                Origin = RunStepOrigin.LandLoop,
                State = RunStepState.Succeeded,
                StartCommit = "fix-base",
                Commit = null,
                Detail = "Fixed what the check found.",
            }) with
        {
            Directory = "C:\\does-not-exist",
            BaseBranch = "main",
            BaseCommit = "basecafe0",
        };

        var body = await new PullRequestWords(new BodyCommits(""), NullLogger<PullRequestWords>.Instance)
            .BodyAsync(run, DiffSize.Nothing);

        Section(body, "Changed after the last review").ShouldContain("Fixed what the check found.", Case.Sensitive);
    }

    [Fact]
    public async Task Body_AJudgeSessionThatLeftFiles_IsListedWithItsPutBackLockedFile()
    {
        var run = BareRun(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Check,
                RunStepKind.Land)
            .Succeeded(3, "Reviewed the change in 9s: PASS.")
            .WithStep(3, step => step with { Commit = "review-commit" }) with
        {
            Directory = "C:\\does-not-exist",
            BaseBranch = "main",
            BaseCommit = "basecafe0",
        };

        var sessions = new SessionList(
        [
            new JudgeSessionSummary
            {
                Number = 3,
                StepId = run.Steps[3].Id,
                FilesLeft = ["src/A.cs"],
                FilesPutBack = ["CLAUDE.md"],
            },
        ]);

        var body = await new PullRequestWords(
                new BodyCommits(""), NullLogger<PullRequestWords>.Instance, sessions)
            .BodyAsync(run, DiffSize.Nothing);

        var section = Section(body, "Changed after the last review");

        section.ShouldContain("The conflict judge's session 3, after Review", Case.Sensitive);
        section.ShouldContain("changed src/A.cs; it was committed apart.", Case.Sensitive);
        section.ShouldContain("locked file CLAUDE.md, which was put back", Case.Sensitive);
    }

    [Fact]
    public async Task Body_AJudgeSessionThatLeftNothing_GetsNoLine()
    {
        var run = BareRun(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Check,
                RunStepKind.Land)
            .Succeeded(3, "Reviewed the change in 9s: PASS.")
            .WithStep(3, step => step with { Commit = "review-commit" }) with
        {
            Directory = "C:\\does-not-exist",
            BaseBranch = "main",
            BaseCommit = "basecafe0",
        };

        var sessions = new SessionList(
        [
            new JudgeSessionSummary { Number = 1, StepId = run.Steps[3].Id },
        ]);

        var body = await new PullRequestWords(
                new BodyCommits(""), NullLogger<PullRequestWords>.Instance, sessions)
            .BodyAsync(run, DiffSize.Nothing);

        body.ShouldNotContain("The conflict judge's session", Case.Sensitive);
    }

    [Fact]
    public async Task Body_AFixGitCannotMeasure_IsListedAndTheRestOfTheBodyStays()
    {
        // What the Fix changed cannot be told, so it is named rather than left out: the section
        // warns the owner. The failed measurement must not empty the other sections either.
        var run = BareRun(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Edit,
                RunStepKind.Land)
            .Succeeded(3, "Reviewed the change in 9s: PASS.")
            .WithStep(3, step => step with { Commit = "review-commit" })
            .WithStep(4, step => step with
            {
                Name = "Fix",
                Origin = RunStepOrigin.LandLoop,
                State = RunStepState.Succeeded,
                StartCommit = "fix-base",
                Commit = "fix-gone",
                Detail = "Fixed what the check found.",
            }) with
        {
            Directory = "C:\\does-not-exist",
            BaseBranch = "main",
            BaseCommit = "basecafe0",
        };

        var commits = new BodyCommits("PASS\n\nMust fix: none.")
        {
            SizeOfCommit = _ => throw new GitCommandException("bad object fix-gone", GitFailure.Unknown),
        };

        var body = await new PullRequestWords(commits, NullLogger<PullRequestWords>.Instance)
            .BodyAsync(run, DiffSize.Nothing);

        Section(body, "Changed after the last review").ShouldContain("Fixed what the check found.", Case.Sensitive);
        body.ShouldContain("## What the reviewer found", Case.Sensitive);
    }

    [Fact]
    public async Task BodyAsync_StepSentenceCarriesCommentClose_ReadsBackTheSameSteps()
    {
        // A sentence holding '-->' would close the block's HTML comment early if it were not
        // escaped, and the reader would read only part of the run.
        const string sentence = "Renamed the reader --> writer, then ran the tests.";

        var run = BareRun(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Land)
            .Succeeded(1, sentence)
            .Succeeded(3, "Reviewed the change in 9s: PASS.")
            .Recording(3, "review-commit", null, verdict: ReviewVerdict.Pass) with
        {
            Directory = "C:\\does-not-exist",
            BaseBranch = "main",
            BaseCommit = "basecafe0",
        };

        var words = new PullRequestWords(
            new BodyCommits("Must fix: none."), NullLogger<PullRequestWords>.Instance);

        var body = await words.BodyAsync(run, DiffSize.Nothing);
        var block = RunBlockReader.Read(body);

        block.ShouldNotBeNull();
        block!.Steps.Select(step => step.Key).ShouldBe(["step-prepare-1", "step-plan-1", "step-edit-1", "step-review-1", "step-land-1"]);
        block.Steps.Select(step => step.State).ShouldBe(["next", "done", "next", "done", "next"]);
        block.Steps[1].Sentence.ShouldBe(sentence);
        block.Review.ShouldNotBeNull().Verdict.ShouldBe("PASS");
    }

    [Fact]
    public async Task BodyAsync_ReviewWithStoredVerdict_CarriesItInTheRunBlock()
    {
        // The run block carries the verdict the reviewer pressed, not a word off the reply: a reply
        // that opens with another word must not reach it.
        var run = BareRun(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Land)
            .Succeeded(3, "Reviewed the change in 9s: REVISE.")
            .Recording(3, "review-commit", null, verdict: ReviewVerdict.Revise) with
        {
            Directory = "C:\\does-not-exist",
            BaseBranch = "main",
            BaseCommit = "basecafe0",
        };

        var words = new PullRequestWords(
            new BodyCommits("PASS\n\nMust fix:\n1. A gap."), NullLogger<PullRequestWords>.Instance);

        var body = await words.BodyAsync(run, DiffSize.Nothing);

        RunBlockReader.Read(body).ShouldNotBeNull().Review.ShouldNotBeNull().Verdict.ShouldBe("REVISE");
    }

    [Fact]
    public async Task BodyAsync_ReviewWordsEndingWithPressedFindings_QuotesThemWithoutTheSection()
    {
        // A loop Review's words file ends with the findings it pressed (#213); the pull request
        // quotes the words a person reads, never that machine-readable section.
        var run = BareRun(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Land)
            .Succeeded(3, "Reviewed the change in 9s: REVISE.")
            .Recording(3, "review-commit", null, verdict: ReviewVerdict.Revise) with
        {
            Directory = "C:\\does-not-exist",
            BaseBranch = "main",
            BaseCommit = "basecafe0",
        };
        var file = StepFiles.WithFindings(
            "Must fix:\n1. src/Reader.cs:2 does not buffer.\nAssumptions: none",
            new StepFindings
            {
                Reports =
                [
                    new FindingReport { Id = "R1-1", Bucket = FindingBucket.MustFix, What = "the reader does not buffer" },
                ],
            });

        var body = await new PullRequestWords(new BodyCommits(file), NullLogger<PullRequestWords>.Instance)
            .BodyAsync(run, DiffSize.Nothing);

        body.ShouldContain("src/Reader.cs:2 does not buffer.", Case.Sensitive);
        body.ShouldNotContain(StepFiles.FindingsStart, Case.Sensitive);
        body.ShouldNotContain("\"what\"", Case.Sensitive);
    }

    [Fact]
    public async Task BodyAsync_RunWithAPullRequest_ReadsBackFromItsPullHead()
    {
        // GitHub deletes the run's branch at merge, so a description naming it points at nothing.
        var run = BareRun(RunStepKind.Prepare, RunStepKind.Land) with
        {
            Directory = "C:\\does-not-exist",
            Branch = "run/35-land-0badcafe",
            BaseBranch = "main",
            BaseCommit = "basecafe0",
            PullRequestNumber = 347,
        };

        var body = await new PullRequestWords(new BodyCommits(""), NullLogger<PullRequestWords>.Instance)
            .BodyAsync(run, DiffSize.Nothing);

        body.ShouldContain("git fetch origin pull/347/head", Case.Sensitive);
        body.ShouldContain("basecaf..FETCH_HEAD", Case.Sensitive);
        body.ShouldNotContain("run/35-land-0badcafe", Case.Sensitive);
    }

    [Theory]
    [InlineData("Reviewed")]
    [InlineData("PostedComment")]
    [InlineData("ContinuedWithOpenFindings")]
    [InlineData("AnsweredReviewDecision")]
    [InlineData("CheckContinuedWithoutResolution")]
    [InlineData("ChangeNoReviewSaw")]
    [InlineData("WithAPullRequest")]
    [InlineData("EverySection")]
    [InlineData("TeamProfileWithOverrideAndChoice")]
    [InlineData("OwnProfile")]
    [InlineData("ShippedDefaultProfile")]
    [InlineData("ProfileFallback")]
    public async Task BodyAsync_EachKindOfRun_MatchesApprovedText(string name)
    {
        // The fragment checks elsewhere pin what must stay true under any wording. This one shows
        // every change to the whole body, so a pull request carries it as a difference a person reads.
        var (run, commits) = BodyOf(name);

        var body = await new PullRequestWords(
                commits,
                NullLogger<PullRequestWords>.Instance,
                lockedFiles: name == "EverySection" ? LockedFilesGuardWaiting("CLAUDE.md") : null)
            .BodyAsync(run, DiffSize.Nothing);

        body.ShouldMatchApproved(b => b.NoDiff().WithDiscriminator(name));
    }

    [Fact]
    public async Task BodyAsync_EverySectionPresent_WritesEveryHeadingConstant()
    {
        // A heading constant the every-section case does not produce is a section nobody would see.
        var (run, commits) = BodyOf("EverySection");

        var body = await new PullRequestWords(
                commits,
                NullLogger<PullRequestWords>.Instance,
                lockedFiles: LockedFilesGuardWaiting("CLAUDE.md"))
            .BodyAsync(run, DiffSize.Nothing);

        var headings = typeof(PullRequestWords)
            .GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
            .Where(field => field is { IsLiteral: true } && field.FieldType == typeof(string))
            .Select(field => (Name: field.Name, Value: (string?)field.GetRawConstantValue()))
            .Where(field => field.Name.EndsWith("Heading", StringComparison.Ordinal))
            .Select(field => field.Value!)
            .ToList();

        headings.ShouldNotBeEmpty();

        foreach (var heading in headings)
        {
            body.ShouldContain($"## {heading}", Case.Sensitive);
        }
    }

    /// <summary>
    /// A run and its commits for one kind of body the tests already build, so the snapshot shows the
    /// same runs the reads-back tests do.
    /// </summary>
    private static (Run Run, BodyCommits Commits) BodyOf(string name) => name switch
    {
        "Reviewed" => (
            BareRun(
                    RunStepKind.Prepare,
                    RunStepKind.Plan,
                    RunStepKind.Edit,
                    RunStepKind.Review,
                    RunStepKind.Approve,
                    RunStepKind.Land)
                .Succeeded(3, "Reviewed the change.")
                .Recording(3, "review-commit", null, verdict: ReviewVerdict.Pass) with
            {
                Directory = "C:\\does-not-exist",
                BaseBranch = "main",
                BaseCommit = "basecafe0",
            },
            new BodyCommits("Must fix: none.")),

        "PostedComment" => (
            BodyOf("Reviewed").Run with
            {
                ReviewComment = ReviewComment.Posted("https://github.com/someone/some-repo/pull/50#issuecomment-1"),
            },
            new BodyCommits("Must fix: none.")),

        "ContinuedWithOpenFindings" => (
            BareRun(
                    RunStepKind.Prepare,
                    RunStepKind.Plan,
                    RunStepKind.Edit,
                    RunStepKind.Review,
                    RunStepKind.Approve,
                    RunStepKind.Land)
                .Succeeded(3, "Reviewed the change.")
                .Recording(3, "review-commit", null, verdict: ReviewVerdict.Revise)
                .WithStep(4, step => step with
                {
                    Origin = RunStepOrigin.ReviewLoop,
                    Decision = DecideAnswer.ContinueWithoutResolution,
                }) with
            {
                Directory = "C:\\does-not-exist",
                BaseBranch = "main",
                BaseCommit = "basecafe0",
            },
            new BodyCommits("Must fix:\n1. src/Reader.cs:2 does not buffer.")),

        "AnsweredReviewDecision" => (
            BareRun(
                    RunStepKind.Prepare,
                    RunStepKind.Plan,
                    RunStepKind.Edit,
                    RunStepKind.Review,
                    RunStepKind.Approve,
                    RunStepKind.Land)
                .Succeeded(3, "Reviewed the change.")
                .Recording(3, "review-commit", null, verdict: ReviewVerdict.Pass)
                .WithStep(4, step => step with
                {
                    Origin = RunStepOrigin.ReviewLoop,
                    Decision = DecideAnswer.ContinueWithFeedback,
                    Detail = LoopRules.AnsweredSentence("A flag.", DecideAnswer.ContinueWithFeedback),
                }) with
            {
                Directory = "C:\\does-not-exist",
                BaseBranch = "main",
                BaseCommit = "basecafe0",
            },
            new BodyCommits("Must fix: none.")),

        "CheckContinuedWithoutResolution" => (
            CheckDecisionRun()
                .Succeeded(3, "The build and tests failed.")
                .Recording(3, "check-commit", null) with
            {
                Directory = "C:\\does-not-exist",
                BaseBranch = "main",
                BaseCommit = "basecafe0",
            },
            new BodyCommits("", "FAIL\nReaderTests fails.")),

        "ChangeNoReviewSaw" => (
            BareRun(
                    RunStepKind.Prepare,
                    RunStepKind.Plan,
                    RunStepKind.Edit,
                    RunStepKind.Review,
                    RunStepKind.Edit,
                    RunStepKind.Edit,
                    RunStepKind.Edit,
                    RunStepKind.Land)
                .Succeeded(3, "Reviewed the change in 9s: PASS.")
                .WithStep(3, step => step with { Commit = "review-commit", ReviewVerdict = ReviewVerdict.Pass })
                .WithStep(4, step => step with
                {
                    Name = "Fix",
                    Origin = RunStepOrigin.LandLoop,
                    State = RunStepState.Succeeded,
                    StartCommit = "fix-base",
                    Commit = "fix-changed",
                    Detail = "Fixed what the check found.",
                })
                .WithStep(5, step => step with
                {
                    Name = "Resolve",
                    Origin = RunStepOrigin.LandLoop,
                    State = RunStepState.Succeeded,
                    StartCommit = "resolve-base",
                    Commit = "resolve-changed",
                    Detail = "Resolved the conflict.",
                })
                .WithStep(6, step => step with
                {
                    Name = "Failed fix",
                    Origin = RunStepOrigin.ReviewLoop,
                    State = RunStepState.Failed,
                    StartCommit = "failed-base",
                    Commit = "failed-commit",
                    Detail = "The failed fix changed files but is not listed.",
                }) with
            {
                Directory = "C:\\does-not-exist",
                BaseBranch = "main",
                BaseCommit = "basecafe0",
            },
            new BodyCommits("") { SizeOfCommit = _ => new DiffSize(1, 1, 1) }),

        "EverySection" => (
            EverySectionRun(),
            new BodyCommits(
                "REVISE\n\nMust fix:\n1. src/Reader.cs:2 does not buffer.",
                "FAIL\nReaderTests fails.",
                "REVISE\n\nMust fix:\n1. src/Writer.cs:9 drops the last line.\n\n"
                + "Noticed outside this card's scope:\n1. src/Config.cs also reads the old key.")
            {
                SizeOfCommit = _ => new DiffSize(1, 1, 1),
            }),

        "TeamProfileWithOverrideAndChoice" => (
            Profiled(
                ReviewedRun(),
                new ProfileUsed
                {
                    Name = "team",
                    Repository = "owner/home",
                    Commit = "abc1234",
                    AskedFor = "team",
                },
                ValueSource.RunChoices,
                ValueSource.Profile,
                ValueSource.Automatic,
                ValueSource.Override,
                ValueSource.Override,
                ValueSource.ShippedProfile),
            new BodyCommits("Must fix: none.")),

        "OwnProfile" => (
            Profiled(
                ReviewedRun(),
                new ProfileUsed { Name = "Mine", AskedFor = "Mine", IsOwn = true },
                ValueSource.RunChoices,
                ValueSource.OwnProfile,
                ValueSource.Automatic,
                ValueSource.OwnProfile,
                ValueSource.OwnProfile,
                ValueSource.ShippedProfile),
            new BodyCommits("Must fix: none.")),

        "ShippedDefaultProfile" => (
            Profiled(
                ReviewedRun(),
                new ProfileUsed { Name = "default", AskedFor = "default" },
                ValueSource.ShippedProfile,
                ValueSource.Automatic,
                ValueSource.Automatic,
                ValueSource.ShippedProfile,
                ValueSource.ShippedProfile,
                ValueSource.ShippedProfile),
            new BodyCommits("Must fix: none.")),

        "ProfileFallback" => (
            Profiled(
                ReviewedRun(),
                new ProfileUsed { Name = "default", AskedFor = "team" },
                ValueSource.ShippedProfile,
                ValueSource.Automatic,
                ValueSource.Automatic,
                ValueSource.ShippedProfile,
                ValueSource.ShippedProfile,
                ValueSource.ShippedProfile),
            new BodyCommits("Must fix: none.")),

        _ => (
            BareRun(RunStepKind.Prepare, RunStepKind.Land) with
            {
                Directory = "C:\\does-not-exist",
                Branch = "run/35-land-0badcafe",
                BaseBranch = "main",
                BaseCommit = "basecafe0",
                PullRequestNumber = 347,
            },
            new BodyCommits("")),
    };

    /// <summary>
    /// A run whose body has every optional section at once, so a new section cannot be added without
    /// showing where it lands.
    /// </summary>
    private static Run EverySectionRun() =>
        WithACopy(RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                StepBuilder.Check(),
                StepBuilder.Approve(),
                JourneyReview(),
                SecondReview(),
                StepBuilder.Edit(),
                StepBuilder.Approve(),
                StepBuilder.Approve(),
                StepBuilder.Approve(),
                StepBuilder.Land()))
            .Succeeded(3, "The build and tests failed.")
            .Recording(3, "check-commit", null)
            .WithStep(4, step => step with
            {
                Origin = RunStepOrigin.ReviewLoop,
                BlockPart = RunStepBlockPart.Tests,
                Decision = DecideAnswer.ContinueWithoutResolution,
            })
            .Succeeded(5, "Reviewed the change.")
            .Recording(5, "review-commit", null, verdict: ReviewVerdict.Revise)
            .Succeeded(6, "Signed off the change.")
            .Recording(6, "second-commit", null, verdict: ReviewVerdict.Revise)
            .WithStep(7, step => step with
            {
                Name = "Fix",
                Origin = RunStepOrigin.ReviewLoop,
                State = RunStepState.Succeeded,
                StartCommit = "fix-base",
                Commit = "after-commit",
                Detail = "Fixed what the reviews found.",
            })
            .WithStep(8, step => step with
            {
                Origin = RunStepOrigin.ReviewLoop,
                Decision = DecideAnswer.ContinueWithoutResolution,
            })
            .WithStep(9, step => step with
            {
                Origin = RunStepOrigin.ConflictJudge,
                Decision = DecideAnswer.ContinueWithFeedback,
                Detail = LoopRules.AnsweredSentence("The judge asked.", DecideAnswer.ContinueWithFeedback),
                Concerns =
                [
                    new PauseConcern
                    {
                        Id = "10.1",
                        Kind = PauseConcernKind.JudgeQuestion,
                        Sentence = "Is this allowed?",
                        Seen = "The change ignores the card.",
                        Reason = "rule-gap",
                        Session = 1,
                        Place = 0,
                    },
                ],
            })
            .WithStep(10, step => step with
            {
                Origin = RunStepOrigin.LandLoop,
                Decision = DecideAnswer.ContinueWithoutResolution,
            }) with
        {
            Judge = new JudgePick { Agent = "claude" },
        };

    private static ILockedFilesGuard LockedFilesGuardWaiting(string file)
    {
        var guard = Substitute.For<ILockedFilesGuard>();

        guard.UnallowedAsync(
                Arg.Any<string>(),
                Arg.Any<Run>(),
                Arg.Any<string>(),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<string>>([file]));

        return guard;
    }

    [Fact]
    public async Task BodyAsync_BlockWouldPassGitHubsLimit_LeavesTheBlockOut()
    {
        // GitHub refuses a description over 65,536 characters, which would fail the run at landing.
        // The sentence is written twice, once in the account and once in the block, and fits once.
        var run = BareRun(RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Land)
            .Succeeded(1, new string('x', 40_000)) with
        {
            Directory = "C:\\does-not-exist",
            BaseBranch = "main",
            BaseCommit = "basecafe0",
        };

        var body = await new PullRequestWords(new BodyCommits(""), NullLogger<PullRequestWords>.Instance)
            .BodyAsync(run, DiffSize.Nothing);

        RunBlockReader.Read(body).ShouldBeNull();
        body.Length.ShouldBeInRange(40_000, 65_536);
    }

    [Fact]
    public async Task BodyAsync_AStepSentenceOverTheCap_DropsTheStepBullets()
    {
        // A step's sentence is not bounded, and a description GitHub refuses fails the landing. This
        // one is too big for the run block as well, so the block goes whole too.
        var run = BareRun(RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Land)
            .Succeeded(1, new string('x', 70_000)) with
        {
            Directory = "C:\\does-not-exist",
            BaseBranch = "main",
            BaseCommit = "basecafe0",
        };

        var body = await new PullRequestWords(new BodyCommits(""), NullLogger<PullRequestWords>.Instance)
            .BodyAsync(run, DiffSize.Nothing);

        body.Length.ShouldBeLessThanOrEqualTo(65_536);
        body.ShouldContain("*The step-by-step account is cut: GitHub takes 65,536 characters.*", Case.Sensitive);
        body.ShouldNotContain("*The rest is cut", Case.Sensitive);
        RunBlockReader.Read(body).ShouldBeNull();
    }

    [Fact]
    public async Task BodyAsync_OverTheCap_DropsTheStepBulletsAndSaysSo()
    {
        // The step sentences are about 12,000 characters, which the run block repeats and still
        // keeps. The reviewers' Optional text, which the block does not carry, takes the body over
        // the cap, and the bullets alone are what bring it back under.
        var optional = "Must fix: none.\n\nOptional:\n"
            + string.Join("\n", Enumerable.Repeat("1. " + new string('o', 997), 30));

        var run = WithACopy(RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                JourneyReview(),
                SecondReview(),
                StepBuilder.Land()))
            .Succeeded(0, new string('a', 4_000))
            .Succeeded(1, new string('b', 4_000))
            .Succeeded(2, new string('c', 4_000))
            .Succeeded(3, "Reviewed the change.")
            .Recording(3, "review-commit", null, verdict: ReviewVerdict.Pass)
            .Succeeded(4, "Signed off the change.")
            .Recording(4, "second-commit", null, verdict: ReviewVerdict.Pass);

        var body = await new PullRequestWords(
                new BodyCommits(optional, secondReply: optional), NullLogger<PullRequestWords>.Instance)
            .BodyAsync(run, DiffSize.Nothing);

        body.Length.ShouldBeLessThanOrEqualTo(65_536);
        body.ShouldContain("*The step-by-step account is cut: GitHub takes 65,536 characters.*", Case.Sensitive);
        body.ShouldNotContain("*The rest is cut", Case.Sensitive);
        body.ShouldNotContain("\n- **", Case.Sensitive);
        body.ShouldContain("## What the reviewers found", Case.Sensitive);
        body.ShouldContain("## What the agent assumed", Case.Sensitive);
        body.ShouldContain("## Reading it back", Case.Sensitive);
        RunBlockReader.Read(body).ShouldNotBeNull();
    }

    [Fact]
    public void Fitted_StepBulletsOverWithASmallBlock_DropsTheBulletsAndKeepsTheBlock()
    {
        // The block is what another computer reads the run from, so the bullets give way first.
        var block = "\n<!-- kn-code-run v1\n{\"v\":1,\"card\":199,\"steps\":[]}\n-->\n";

        var body = PullRequestWords.Fitted("Head.\n\n", new string('x', 70_000), "\n## Tail\n", block);

        body.Length.ShouldBeLessThanOrEqualTo(65_536);
        body.ShouldStartWith("Head.\n\n*The step-by-step account is cut: GitHub takes 65,536 characters.*", Case.Sensitive);
        body.ShouldContain("\n## Tail\n", Case.Sensitive);
        body.ShouldNotContain("xxx", Case.Sensitive);
        body.ShouldNotContain("*The rest is cut", Case.Sensitive);
        RunBlockReader.Read(body).ShouldNotBeNull().Card.ShouldBe(199);
    }

    [Fact]
    public void Fitted_StepsGoneAndStillOver_CutsTheTailAndKeepsTheHeadTheNoticeAndTheBlock()
    {
        var block = "\n<!-- kn-code-run v1\n{\"v\":1,\"card\":199,\"steps\":[]}\n-->\n";

        var body = PullRequestWords.Fitted("Head.\n\n", "- **plan** — Planned.\n", new string('y', 70_000), block);

        body.Length.ShouldBeInRange(65_535, 65_536);
        body.ShouldStartWith("Head.\n\n*The step-by-step account is cut: GitHub takes 65,536 characters.*", Case.Sensitive);
        body.ShouldContain("*The rest is cut: GitHub takes 65,536 characters.*", Case.Sensitive);
        RunBlockReader.Read(body).ShouldNotBeNull().Card.ShouldBe(199);
    }

    [Theory]
    [InlineData("")]
    [InlineData("y")]
    public void Fitted_TailCutInsideAnEmoji_KeepsThePairWhole(string lead)
    {
        // One of the two leads puts the cut between the halves of an emoji; half of one shows as a
        // replacement character on GitHub, so the cut steps back over it.
        var tail = lead + string.Concat(Enumerable.Repeat("\U0001F600", 35_000));

        var body = PullRequestWords.Fitted("Head.\n\n", "", tail, "");

        body.Length.ShouldBeLessThanOrEqualTo(65_536);
        body.ShouldContain("*The rest is cut: GitHub takes 65,536 characters.*", Case.Sensitive);
        body.EnumerateRunes().ShouldNotContain(System.Text.Rune.ReplacementChar);
    }

    [Fact]
    public void Fitted_BlockOverItsShare_DropsTheBlockBeforeTouchingTheBullets()
    {
        // Without the block the whole account fits, so the bullets stay.
        var steps = new string('x', 30_000);
        var tail = new string('y', 30_000);

        var body = PullRequestWords.Fitted("Head.\n\n", steps, tail, new string('b', 20_000));

        body.ShouldBe("Head.\n\n" + steps + tail);
    }

    [Fact]
    public void ContinueWithoutResolutionFindingsSection_LandDecisionAnswered_ReturnsNull()
    {
        // A Land decision answered the same way carries the same answer but is not a review's open
        // findings: the conflict section speaks for it instead.
        PullRequestWords.ContinueWithoutResolutionFindingsSection(
            LandDecisionRun(), "REVISE\n\nMust fix:\n1. src/Reader.cs:2.").ShouldBeNull();
    }

    [Fact]
    public void ContinueWithoutResolutionConflictSection_LandDecisionAnswered_SaysTheBranchConflicts()
    {
        // The branch was landed without the base merged in, so the pull request names the conflict
        // rather than leaving the person to discover it when GitHub refuses the merge.
        var section = PullRequestWords.ContinueWithoutResolutionConflictSection(LandDecisionRun());

        section.ShouldNotBeNull();
        section.ShouldContain("conflicts with main", Case.Sensitive);
        section.ShouldContain("resolved on GitHub", Case.Sensitive);
    }

    /// <summary>
    /// One section of the body: from its heading to the next, or the rest of the body when it is the
    /// last one. Used to tell what the section says from what a step's line elsewhere says.
    /// </summary>
    private static string Section(string body, string heading)
    {
        var start = body.IndexOf($"## {heading}", StringComparison.Ordinal);

        if (start < 0)
        {
            return "";
        }

        var next = body.IndexOf("\n## ", start + 1, StringComparison.Ordinal);

        return next < 0 ? body[start..] : body[start..next];
    }

    /// <summary>
    /// A run with a Land-loop Decide a person continued without resolution, for the conflict
    /// section's own rules.
    /// </summary>
    private static Run LandDecisionRun() =>
        BareRun(
            RunStepKind.Prepare,
            RunStepKind.Plan,
            RunStepKind.Edit,
            RunStepKind.Check,
            RunStepKind.Approve,
            RunStepKind.Land)
        .WithStep(4, step => step with
        {
            Origin = RunStepOrigin.LandLoop,
            Decision = DecideAnswer.ContinueWithoutResolution,
        }) with
        {
            BaseBranch = "main",
        };

    /// <summary>
    /// A run with a Check and a review-block Decide a person continued without resolution, for the
    /// check section's own rules.
    /// </summary>
    private static Run CheckDecisionRun() =>
        BareRun(
            RunStepKind.Prepare,
            RunStepKind.Plan,
            RunStepKind.Edit,
            RunStepKind.Check,
            RunStepKind.Approve,
            RunStepKind.Land)
        .WithStep(4, step => step with
        {
            Origin = RunStepOrigin.ReviewLoop,
            BlockPart = RunStepBlockPart.Tests,
            Decision = DecideAnswer.ContinueWithoutResolution,
        });

    /// <summary>The review block's Check failed and its tests part ended without resolution, with its Review still waiting.</summary>
    private static Run BlockRunWithATestsDecisionAnswered() =>
        BareRun(
            RunStepKind.Prepare,
            RunStepKind.Plan,
            RunStepKind.Edit,
            RunStepKind.Check,
            RunStepKind.Approve,
            RunStepKind.Review,
            RunStepKind.Land)
        .WithStep(3, step => step with { BlockPart = RunStepBlockPart.Tests })
        .WithStep(4, step => step with
        {
            Origin = RunStepOrigin.ReviewLoop,
            BlockPart = RunStepBlockPart.Tests,
            Decision = DecideAnswer.ContinueWithoutResolution,
        })
        .WithStep(5, step => step with { BlockPart = RunStepBlockPart.Reviews });

    /// <summary>
    /// A body built from a run whose review reply is read back out of its commit, so the sections
    /// that gather what the steps said are exercised without a working copy.
    /// </summary>
    private static async Task<string> BuildBodyAsync(
        string reviewReply,
        bool continuedWithoutResolution = false)
    {
        // A run with a working copy, the base branch and commit the body's closing lines read, and a
        // review whose reply is read back out of its commit — the only step that needs a commit here.
        var run = BareRun(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Approve,
                RunStepKind.Land)
            .Succeeded(3, "Reviewed the change.")
            .Recording(3, "review-commit", null, verdict: ReviewVerdict.Pass) with
        {
            Directory = "C:\\does-not-exist",
            BaseBranch = "main",
            BaseCommit = "basecafe0",
        };

        if (continuedWithoutResolution)
        {
            run = run.WithStep(4, step => step with
            {
                Origin = RunStepOrigin.ReviewLoop,
                Decision = DecideAnswer.ContinueWithoutResolution,
            });
        }

        var words = new PullRequestWords(
            new BodyCommits(reviewReply), NullLogger<PullRequestWords>.Instance);

        return await words.BodyAsync(run, DiffSize.Nothing);
    }

    private static Task<string> BodyOf(Run run) =>
        new PullRequestWords(
                new BodyCommits("PASS\n\nMust fix: none."), NullLogger<PullRequestWords>.Instance)
            .BodyAsync(run, DiffSize.Nothing);

    private static Run WithPicks(Run run, string? startedBy, string? profile) =>
        run with
        {
            Picks = new RunPicks
            {
                Writer = new AgentPick { Agent = "claude" },
                Reviewer = new AgentPick { Agent = "opencode" },
                SecondReviewer = new AgentPick { Agent = "claude" },
                StartedBy = startedBy,
                Profile = profile is null ? null : new ProfileUsed { Name = profile },
            },
        };

    /// <summary>The judge sessions the pull request's words read, fixed by the test.</summary>
    private sealed class SessionList(IReadOnlyList<JudgeSessionSummary> sessions) : IJudgeSessionList
    {
        public IReadOnlyList<JudgeSessionSummary> Of(string runId) => sessions;
    }

    /// <summary>
    /// Reads the review's reply for its commit, the second reviewer's for its own, a Check's for its
    /// own, and nothing for every other, so the body's headings are exercised without touching a
    /// working copy.
    /// </summary>
    private sealed class BodyCommits(string reviewReply, string checkReply = "", string secondReply = "")
        : DelegatingStepCommits(new PretendCommits())
    {
        /// <summary>The size MeasureAsync reports for a commit, when a test needs one bigger than none.</summary>
        public Func<string, DiffSize>? SizeOfCommit { get; set; }

        public override Task<string> FileAsync(
            string directory,
            string commit,
            string path,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(commit switch
            {
                "review-commit" => reviewReply,
                "second-commit" => secondReply,
                "check-commit" => checkReply,
                _ => "",
            });

        public override Task<DiffSize> MeasureAsync(
            string directory, string from, string to, CancellationToken cancellationToken = default) =>
            Task.FromResult(SizeOfCommit is null ? DiffSize.Nothing : SizeOfCommit(to));

        public override Task<string> HeadAsync(string directory, CancellationToken cancellationToken = default) =>
            Task.FromResult("basecafe0");

        public override Task<string> WriteAsync(
            StepCommitRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult("basecafe0");
    }

    /// <summary>
    /// A run with no working copy behind it, carrying exactly these steps, for the reviewer
    /// section's own rules rather than for a repository.
    /// </summary>
    private static Run BareRun(params RunStepKind[] kinds) =>
        RunBuilder.WithSteps(kinds.Select(StepBuilder.Of).ToArray())
            .Identified("0badcafe")
            .ForCard(35, "Land a finished run as a pull request")
            .Build();

    /// <summary>The run the approved bodies share, with a review that gave a verdict.</summary>
    private static Run ReviewedRun() =>
        BareRun(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Approve,
                RunStepKind.Land)
            .Succeeded(3, "Reviewed the change.")
            .Recording(3, "review-commit", null, verdict: ReviewVerdict.Pass) with
        {
            Directory = "C:\\does-not-exist",
            BaseBranch = "main",
            BaseCommit = "basecafe0",
        };

    /// <summary>The picks a profile run stores, with each value's source set by the test.</summary>
    private static Run Profiled(
        Run run,
        ProfileUsed profile,
        ValueSource writer,
        ValueSource reviewer,
        ValueSource second,
        ValueSource judge,
        ValueSource level,
        ValueSource limits) =>
        run with
        {
            Picks = new RunPicks
            {
                Writer = new AgentPick { Agent = "claude", Model = "sonnet", Effort = "high", From = writer },
                Reviewer = new AgentPick
                {
                    Agent = "opencode",
                    Model = "opencode/big-pickle",
                    Effort = "",
                    From = reviewer,
                },
                SecondReviewer = new AgentPick
                {
                    Agent = "claude",
                    Model = "opus",
                    Effort = "high",
                    From = second,
                },
                Profile = profile,
                JudgeFrom = judge,
                LevelFrom = level,
                ReviewRoundsFrom = limits,
                CheckFixesFrom = limits,
                ConflictRoundsFrom = limits,
            },
        };
}
