using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.Runs;
using Microsoft.Extensions.Logging.Abstractions;

namespace KnowledgeNetwork.Orchestration.Tests.Runs;

/// <summary>
/// The words a run's pull request carries, and in particular the reviewer section: the part that
/// is built whenever the body is written — after every step while a draft is open, and once more
/// at landing (#144) — so a review that cannot be quoted has to speak for itself.
/// </summary>
public sealed class PullRequestWordsTests
{
    [Fact]
    public void ReviewerSection_ReviewStepFailed_ShowsTheStepsOwnSentence()
    {
        // The section is built whenever the body is written, and after #144 that is after every step.
        // A failed review speaks in the step's own sentence, so the pull request and the board say
        // the same thing whatever made it fail — no readable verdict, a timeout or a crash (#217).
        const string sentence =
            "The review step failed: the reviewer answered, but the tool could not read a verdict "
            + "from its answer. Recorded as e8577c5.";

        var run = BareRun(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Land)
            .Failed(3, sentence);

        Assert.Equal(sentence, PullRequestWords.ReviewerSection(run, "MINOR\n\nMust fix: none."));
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

        Assert.Equal("The review step did not give a verdict.", PullRequestWords.ReviewerSection(run, ""));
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
            .Failed(4, "The edit step failed: the agent said nothing.");

        var section = PullRequestWords.ReviewerSection(run, "REVISE\n\nMust fix:\n1. A gap.");

        Assert.NotNull(section);
        Assert.StartsWith("**REVISE**", section);
        Assert.Contains("1. A gap.", section);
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

        Assert.Equal(sentence, PullRequestWords.ReviewerSection(run, ""));
    }

    [Fact]
    public void ReviewerSection_VerdictInItalicsOrCode_BoldsItWithoutThem()
    {
        // Bold around italic or code marks shows the marks themselves on GitHub.
        var run = BareRun(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Land)
            .Succeeded(3, "Reviewed the change in 9s: PASS.");

        var code = PullRequestWords.ReviewerSection(run, "`PASS`\n\nMust fix: none.");
        var italics = PullRequestWords.ReviewerSection(run, "_MINOR_\n\nMust fix: none.");

        Assert.Equal("**PASS**", code?.ReplaceLineEndings("\n").Split('\n')[0]);
        Assert.Equal("**MINOR**", italics?.ReplaceLineEndings("\n").Split('\n')[0]);
    }

    [Fact]
    public void ReviewerSection_SucceededReviewWithNoWords_SaysTheyCouldNotBeRead()
    {
        // A review only succeeds when its reply holds a verdict line, so an empty reply cannot mean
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
    public void ReviewerSection_ReplyOpensWithAPreamble_BoldsTheVerdictLine()
    {
        // A reviewer that opens with a sentence of chat still gave its verdict on a line of its own,
        // and the section must bold that line and keep the preamble rather than quote the chat as the
        // verdict or drop the reviewer's words (#217).
        var run = BareRun(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Land)
            .Succeeded(3, "Reviewed the change in 9s: MINOR.");

        var section = PullRequestWords.ReviewerSection(
            run,
            "I've finished the checks. Nothing edits the shared empty notebook in place, so that's safe "
            + "and doesn't need a finding. Here is the review.\n\nMINOR\n\nMust fix: none.\n\n"
            + "Optional:\n1. A finding.");

        Assert.NotNull(section);
        Assert.StartsWith("**MINOR**", section);
        Assert.Contains("I've finished the checks.", section);
        Assert.DoesNotContain("**I've finished", section);
        Assert.True(section.IndexOf("I've finished the checks.") < section.IndexOf("Must fix: none."));
        Assert.Contains("<details><summary>Optional findings</summary>", section);
        Assert.Contains("1. A finding.", section);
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

        Assert.NotNull(section);
        Assert.Contains("src/Reader.cs:2 does not buffer.", section);
        Assert.Contains("An edit step ran after this review", section);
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

        Assert.NotNull(section);
        Assert.DoesNotContain("An edit step ran after this review", section);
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

        Assert.NotNull(section);
        Assert.DoesNotContain("An edit step ran after this review", section);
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

        Assert.NotNull(section);
        Assert.Contains("src/Reader.cs:2 does not buffer.", section);
        Assert.Contains("src/Writer.cs:1 races.", section);
        Assert.DoesNotContain("REVISE", section);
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

        Assert.Null(PullRequestWords.ContinueWithoutResolutionFindingsSection(
            run, "REVISE\n\nMust fix:\n1. src/Reader.cs:2 does not buffer."));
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

        Assert.Null(
            PullRequestWords.ContinueWithoutResolutionFindingsSection(run, "REVISE\n\nMust fix:\n1. src/Reader.cs:2."));
    }

    [Fact]
    public void ContinueWithoutResolutionFindingsSection_WhenOnlyACheckDecisionWasAnswered_IsNull()
    {
        // A check decision answered the same way carries the same answer, but it has no review
        // findings: those are left to the check section instead.
        var run = CheckDecisionRun();

        Assert.Null(PullRequestWords.ContinueWithoutResolutionFindingsSection(run, "FAIL\nReaderTests fails."));
    }

    [Fact]
    public void ContinueWithoutResolutionCheckSection_WhenACheckDecisionWasAnswered_QuotesTheCheck()
    {
        // A person landed the change although the Check did not pass, so the Check's own words are
        // quoted for whoever reads the pull request.
        var run = CheckDecisionRun();

        var section = PullRequestWords.ContinueWithoutResolutionCheckSection(run, "FAIL\nReaderTests fails.");

        Assert.NotNull(section);
        Assert.Contains("A person chose to land this change although its last check did not pass.", section);
        Assert.Contains("> FAIL", section);
        Assert.Contains("> ReaderTests fails.", section);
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

        Assert.Null(PullRequestWords.ContinueWithoutResolutionCheckSection(run, "FAIL\nReaderTests fails."));
    }

    [Fact]
    public void ContinueWithoutResolutionCheckSection_LongCheck_IsCutDown()
    {
        // A Check's reply is not length-bounded and GitHub refuses a body over 65,536 characters, so
        // the quote is cut as a review's is.
        var section = PullRequestWords.ContinueWithoutResolutionCheckSection(CheckDecisionRun(), "FAIL\n" + new string('x', 25_000));

        Assert.NotNull(section);
        Assert.Contains("(...truncated)", section);
        Assert.True(section.Length < 21_000, $"the reply was not cut down: {section.Length} characters");
    }

    [Fact]
    public void ContinueWithoutResolutionCheckSection_CheckLeftNoWords_SaysSoInsteadOfQuoting()
    {
        // No commit, or a file that could not be read back, reaches here as empty words: the section
        // says the words could not be read rather than quoting nothing.
        var section = PullRequestWords.ContinueWithoutResolutionCheckSection(CheckDecisionRun(), "  \n");

        Assert.NotNull(section);
        Assert.Contains("(The check's words could not be read back from its commit.)", section);
        Assert.DoesNotContain("> ", section);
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
                Origin = RunStepOrigin.CheckLoop,
                Decision = DecideAnswer.ContinueWithoutResolution,
            })
            .Succeeded(5, "The check passed.");

        var section = PullRequestWords.ContinueWithoutResolutionCheckSection(run, "FAIL\nReaderTests fails.");

        Assert.NotNull(section);
        Assert.Contains("a later check in this run passed", section);
        Assert.DoesNotContain("its last check did not pass", section);
        Assert.Contains("> ReaderTests fails.", section);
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
    public async Task Body_WithFindingsContinuedWithoutResolution_ShowsTheContinuedHeading()
    {
        // The review's open Must fix findings are listed under their own heading, so a reader sees
        // what was left unresolved.
        var body = await BuildBodyAsync(
            "REVISE\n\nMust fix:\n1. src/Reader.cs:2 does not buffer.",
            continuedWithoutResolution: true);

        Assert.Contains("## Continued with open findings", body);
        Assert.Contains("src/Reader.cs:2 does not buffer.", body);
    }

    [Fact]
    public async Task Body_WithNoOpenFindings_OmitsTheContinuedHeading()
    {
        // A clean review has nothing open to list, even when the person continued without
        // resolution, so the heading over an empty list is not drawn.
        var body = await BuildBodyAsync("MINOR\n\nMust fix: none.", continuedWithoutResolution: true);

        Assert.DoesNotContain("Continued with open findings", body);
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

        Assert.Contains("- **approve** — A flag. — Continued with feedback.", body);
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

        Assert.Contains("## Continued without a passing check", body);
        Assert.Contains("> FAIL", body);
        Assert.Contains("> ReaderTests fails.", body);
    }

    [Fact]
    public async Task Body_AChangeNoReviewSaw_ListsTheSucceededFixAndResolve()
    {
        // A check-loop Fix and a Land-loop Resolve both ran after the last review, so no review saw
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
                Origin = RunStepOrigin.CheckLoop,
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

        Assert.Contains("Fixed what the check found.", section);
        Assert.Contains("Resolved the conflict.", section);
        Assert.DoesNotContain("The failed fix changed files but is not listed.", section);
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

        Assert.DoesNotContain("## Changed after the last review", body);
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
                Origin = RunStepOrigin.CheckLoop,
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

        Assert.DoesNotContain("## Changed after the last review", body);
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

        Assert.Contains("## Changed after the last review", body);
        Assert.Contains("notes.md", body);
        Assert.Contains("generated.txt", body);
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

        Assert.DoesNotContain("## Changed after the last review", body);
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

        Assert.DoesNotContain("## Changed after the last review", body);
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

        Assert.Contains("Reviewed the change in 9s: PASS.", section);
        Assert.Contains("It left notes.md.", section);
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

        Assert.DoesNotContain("## Changed after the last review", body);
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

        Assert.DoesNotContain("## Changed after the last review", body);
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
                Origin = RunStepOrigin.CheckLoop,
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

        Assert.Contains("Fixed what the check found.", Section(body, "Changed after the last review"));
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
                Origin = RunStepOrigin.CheckLoop,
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

        Assert.Contains("Fixed what the check found.", Section(body, "Changed after the last review"));
        Assert.Contains("## What the reviewer found", body);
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
            .Recording(3, "review-commit", null) with
        {
            Directory = "C:\\does-not-exist",
            BaseBranch = "main",
            BaseCommit = "basecafe0",
        };

        var words = new PullRequestWords(
            new BodyCommits("PASS\n\nMust fix: none."), NullLogger<PullRequestWords>.Instance);

        var body = await words.BodyAsync(run, DiffSize.Nothing);
        var block = RunBlockReader.Read(body);

        Assert.NotNull(block);
        Assert.Equal(
            ["step-prepare-1", "step-plan-1", "step-edit-1", "step-review-1", "step-land-1"],
            block!.Steps.Select(step => step.Key));
        Assert.Equal(["next", "done", "next", "done", "next"], block.Steps.Select(step => step.State));
        Assert.Equal(sentence, block.Steps[1].Sentence);
        Assert.Equal("PASS", block.Review?.Verdict);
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

        Assert.Contains("git fetch origin pull/347/head", body);
        Assert.Contains("basecaf..FETCH_HEAD", body);
        Assert.DoesNotContain("run/35-land-0badcafe", body);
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

        Assert.Null(RunBlockReader.Read(body));
        Assert.InRange(body.Length, 40_000, 65_536);
    }

    [Fact]
    public async Task BodyAsync_AccountItselfPassesGitHubsLimit_CutsItToFit()
    {
        // A step's sentence is not bounded, and a description GitHub refuses fails the landing.
        var run = BareRun(RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Land)
            .Succeeded(1, new string('x', 70_000)) with
        {
            Directory = "C:\\does-not-exist",
            BaseBranch = "main",
            BaseCommit = "basecafe0",
        };

        var body = await new PullRequestWords(new BodyCommits(""), NullLogger<PullRequestWords>.Instance)
            .BodyAsync(run, DiffSize.Nothing);

        Assert.Equal(65_536, body.Length);
        Assert.Contains("*The rest is cut: GitHub takes 65,536 characters.*", body);
        Assert.Null(RunBlockReader.Read(body));
    }

    [Fact]
    public void Fitted_AccountOverWithASmallBlock_CutsTheAccountAndKeepsTheBlock()
    {
        // The block is what another computer reads the run from, so the account gives way.
        var block = "\n<!-- kn-code-run v1\n{\"v\":1,\"card\":199,\"steps\":[]}\n-->\n";

        var body = PullRequestWords.Fitted(new string('x', 70_000), block);

        Assert.InRange(body.Length, 65_535, 65_536);
        Assert.Contains("*The rest is cut: GitHub takes 65,536 characters.*", body);
        Assert.Equal(199, RunBlockReader.Read(body)?.Card);
    }

    [Fact]
    public void ContinueWithoutResolutionFindingsSection_LandDecisionAnswered_ReturnsNull()
    {
        // A Land decision answered the same way carries the same answer but is not a review's open
        // findings: the conflict section speaks for it instead.
        Assert.Null(PullRequestWords.ContinueWithoutResolutionFindingsSection(
            LandDecisionRun(), "REVISE\n\nMust fix:\n1. src/Reader.cs:2."));
    }

    [Fact]
    public void ContinueWithoutResolutionConflictSection_LandDecisionAnswered_SaysTheBranchConflicts()
    {
        // The branch was landed without the base merged in, so the pull request names the conflict
        // rather than leaving the person to discover it when GitHub refuses the merge.
        var section = PullRequestWords.ContinueWithoutResolutionConflictSection(LandDecisionRun());

        Assert.NotNull(section);
        Assert.Contains("conflicts with main", section);
        Assert.Contains("resolved on GitHub", section);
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
    /// A run with a Check and a check-loop Decide a person continued without resolution, for the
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
            Origin = RunStepOrigin.CheckLoop,
            Decision = DecideAnswer.ContinueWithoutResolution,
        });

    /// <summary>
    /// A body built from a run whose review reply is read back out of its commit, so the sections
    /// that gather what the steps said are exercised without a working copy.
    /// </summary>
    private static async Task<string> BuildBodyAsync(string reviewReply, bool continuedWithoutResolution = false)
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
            .Recording(3, "review-commit", null) with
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

    /// <summary>
    /// Reads the review's reply for its commit, a Check's for its own, and nothing for every other,
    /// so the body's headings are exercised without touching a working copy.
    /// </summary>
    private sealed class BodyCommits(string reviewReply, string checkReply = "")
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
    /// A step's file is sealed while it stands at one position, then two steps are inserted in front
    /// of it, so its position (3) differs from its identity (2) and from where it stood plus one. The
    /// assumptions section reads every step's own file, so finding the guess is what proves the reader
    /// named the file by the step's identity, not where it now stands (#374).
    /// </summary>
    [NeedsGitFact]
    public async Task BodyAsync_AStepInsertedInFront_StillFindsTheStepsAssumptions()
    {
        using var repository = await TempRepository.NewAsync();

        var run = new Run
        {
            Id = "a3f21b9c",
            Repository = "someone/some-repo",
            CardNumber = 42,
            CardTitle = "The plan file",
            StartedAt = DateTimeOffset.UtcNow,
            Agent = "claude",
            Steps = Workflow.Default.NewSteps(),
            NextStepId = Workflow.Default.Steps.Count + 1,
            Directory = repository.Path,
            Branch = "run/42-the-plan-file-0badcafe",
            BaseBranch = "main",
            BaseCommit = "0123456789012345678901234567890123456789",
        };

        var plan = run.Steps[1];

        await repository.WriteAsync(
            StepFiles.PathOf(run, plan.Id, plan),
            "1. Buffer the reads.\nAssumptions: The cache is shared.");

        var sealedIn = await repository.Commits.WriteAsync(new StepCommitRequest
        {
            Directory = repository.Path,
            Subject = "Plan",
            StageEverything = true,
        });

        run = run
            .WithStep(1, step => step with { Commit = sealedIn })
            .InsertingAfter(
                0,
                RunStage.Plan,
                [
                    new RunStep
                    {
                        Name = "In front",
                        Kind = RunStepKind.Edit,
                        Performer = RunPerformer.Agent,
                    },
                    new RunStep
                    {
                        Name = "Also in front",
                        Kind = RunStepKind.Edit,
                        Performer = RunPerformer.Agent,
                    },
                ]);

        var body = await new PullRequestWords(repository.Commits, NullLogger<PullRequestWords>.Instance)
            .BodyAsync(run, DiffSize.Nothing);

        Assert.Contains("- The cache is shared.", body);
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
