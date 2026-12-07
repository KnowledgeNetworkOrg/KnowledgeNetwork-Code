using KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;
using KnowledgeNetworkCode.Orchestration.Runs.PullRequestText;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.TestSupport.Builders;
using NSubstitute;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Runs.PullRequestText;

public sealed class ReviewCommentWordsTests
{
    private static readonly StepRanWith RanWith = new() { Program = "opencode 1", Model = "deepseek", Effort = "high" };

    [Fact]
    public async Task PartsAsync_ABlockRun_PostsACommentWithARowPerFinding()
    {
        var run = WithFindings(BlockRun(), check: true, review: true);

        var parts = await Words().PartsAsync(run);

        parts.ShouldHaveSingleItem();
        var comment = parts[0];

        comment.ShouldContain("## Reviews", Case.Sensitive);
        comment.ShouldContain(
            "This is the tool's record of the reviews of this card's run:", Case.Sensitive);
        comment.ShouldContain("The review level was **Lenient**", Case.Sensitive);
        comment.ShouldContain("### Who reviewed", Case.Sensitive);
        comment.ShouldContain("**deepseek-high**, the journey reviewer", Case.Sensitive);
        comment.ShouldContain("| C1-1 · must fix |", Case.Sensitive);
        comment.ShouldContain("| R1-2 · must fix |", Case.Sensitive);
        comment.ShouldContain(
            "| Finding | Raised by | Where | What it says | How it ended |", Case.Sensitive);
        comment.ShouldContain("## The words", Case.Sensitive);
    }

    [Fact]
    public async Task PartsAsync_ALongFinding_CutsWithinTheCardsLimit()
    {
        var run = WithFindings(BlockRun(), review: true, what: new string('x', 300));

        var comment = (await Words().PartsAsync(run))[0];

        comment.ShouldContain(new string('x', 198) + "…", Case.Sensitive);
        comment.ShouldNotContain(new string('x', 199), Case.Sensitive);
    }

    [Fact]
    public async Task PartsAsync_ACheckWithNoModel_NamesTheCheckThatRan()
    {
        var run = WithFindings(BlockRun(), check: true);

        run = run with
        {
            Steps = run.Steps
                .Select(step => step.Kind == RunStepKind.Check
                    ? step with { RanWith = null, Model = null, Effort = null }
                    : step)
                .ToList(),
        };

        var comment = (await Words().PartsAsync(run))[0];

        comment.ShouldContain("the Check **Check**", Case.Sensitive);
        comment.ShouldNotContain("the Check **unknown**", Case.Sensitive);
    }

    [Fact]
    public async Task PartsAsync_ACheckFailure_NamesTheFailingTestInsteadOfALink()
    {
        var run = WithFindings(BlockRun(), check: true);

        var comment = (await Words().PartsAsync(run))[0];

        comment.ShouldContain("its failure `A test failed`", Case.Sensitive);
        comment.ShouldNotContain("blob/checkstart/", Case.Sensitive);
    }

    [Fact]
    public async Task PartsAsync_AFixAndACheck_LinkTheirWordsAtTheirCommits()
    {
        var run = WithFix(
            WithFindings(BlockRun(), check: true, review: true),
            FindingAnswerKind.Fixed,
            "fixcommit");

        var comment = (await Words().PartsAsync(run))[0];

        comment.ShouldContain(
            "- [Fix, round 1](https://github.com/someone/some-repo/blob/fixcommit/", Case.Sensitive);
        comment.ShouldContain(
            "- [Check, round 1](https://github.com/someone/some-repo/blob/checkcommit/", Case.Sensitive);
    }

    [Fact]
    public async Task PartsAsync_ABlockWithNoReview_DoesNotClaimASignedOffReview()
    {
        var run = BlockRun();
        run = run with { Steps = run.Steps.Where(step => step.Kind != RunStepKind.Review).ToList() };

        var comment = (await Words().PartsAsync(run))[0];

        comment.ShouldContain(
            "The run had no review step, so no review signed it off.", Case.Sensitive);
        comment.ShouldNotContain("signed off by the one reviewer", Case.Sensitive);
    }

    [Fact]
    public async Task PartsAsync_AFindingQuotingCode_LeavesItsMentionCharactersAlone()
    {
        var run = WithFindings(
            BlockRun(),
            review: true,
            what: "The `@Inject` and `#region` words stay as they are.");

        var comment = (await Words().PartsAsync(run))[0];

        comment.ShouldContain("`@Inject`", Case.Sensitive);
        comment.ShouldContain("`#region`", Case.Sensitive);
        comment.ShouldNotContain("&#64;Inject", Case.Sensitive);
        comment.ShouldNotContain("&#35;region", Case.Sensitive);
    }

    [Fact]
    public async Task PartsAsync_ARunWithNoFindings_SaysSoInPlaceOfTheTable()
    {
        var run = BlockRun();

        var parts = await Words().PartsAsync(run);

        parts.ShouldHaveSingleItem().ShouldContain("The reviews found no findings.", Case.Sensitive);
        parts[0].ShouldNotContain("| Finding |", Case.Sensitive);
    }

    [Fact]
    public async Task PartsAsync_AFixedFinding_LinksTheFixingCommit()
    {
        var run = WithFix(WithFindings(BlockRun(), review: true), FindingAnswerKind.Fixed, "fixcommit");

        var comment = (await Words().PartsAsync(run))[0];

        comment.ShouldContain(
            "Fixed, in [Fix's commit](https://github.com/someone/some-repo/commit/fixcommit).", Case.Sensitive);
    }

    [Fact]
    public async Task PartsAsync_AFindingLeftOpen_CarriesTheFixReason()
    {
        var run = WithFix(WithFindings(BlockRun(), review: true), FindingAnswerKind.NotFixed, "fixcommit", "Not worth it.");

        var comment = (await Words().PartsAsync(run))[0];

        comment.ShouldContain("Still open: Not worth it.", Case.Sensitive);
    }

    [Fact]
    public async Task PartsAsync_AFixReasonAfterAReview_KeepsTheFixReason()
    {
        // The Fix said why it left the finding alone; a later Review's StillOpen must not bury it.
        var run = WithFix(
            WithFindings(BlockRun(), review: true),
            FindingAnswerKind.NotFixed,
            "fixcommit",
            "Not worth it.");

        var steps = run.Steps.ToList();
        var again = new RunStep
        {
            Id = 32,
            Name = "Review",
            Kind = RunStepKind.Review,
            Performer = RunPerformer.Agent,
            Stage = RunStage.Review,
            Origin = RunStepOrigin.ReviewLoop,
            Round = 2,
            BlockPart = RunStepBlockPart.Reviews,
            State = RunStepState.Succeeded,
            Commit = "reviewagain",
            RanWith = RanWith,
            ReviewVerdict = ReviewVerdict.Revise,
            Findings = new StepFindings
            {
                Answers =
                [
                    new FindingAnswer { Id = "R1-1", Answer = FindingAnswerKind.StillOpen },
                ],
            },
        };

        run = run with { Steps = [.. steps.Take(steps.Count - 1), again, steps[^1]] };

        var comment = (await Words().PartsAsync(run))[0];

        comment.ShouldContain("Still open: Not worth it.", Case.Sensitive);
    }

    [Fact]
    public async Task PartsAsync_ANitLeftAtTheCutoff_SaysTheCutoffLeftIt()
    {
        var run = WithFindings(BlockRun(), review: true, bucket: FindingBucket.Nit);

        run = run with
        {
            Steps = run.Steps
                .Select(step => step.Kind == RunStepKind.Review
                    ? step with { EndedAtNitCutoff = true }
                    : step)
                .ToList(),
        };

        var comment = (await Words().PartsAsync(run))[0];

        comment.ShouldContain("Left past the Nit cutoff.", Case.Sensitive);
        comment.ShouldNotContain("Left by the person.", Case.Sensitive);
    }

    [Fact]
    public async Task PartsAsync_APlanReview_IsOneVerdictLineAndALink()
    {
        var steps = BlockRun().Steps.ToList();
        var planReview = new RunStep
        {
            Id = 20,
            Name = "Plan review",
            Kind = RunStepKind.Review,
            Performer = RunPerformer.Agent,
            Stage = RunStage.PlanReview,
            State = RunStepState.Succeeded,
            ReviewVerdict = ReviewVerdict.Minor,
            Commit = "planreviewcommit",
            RanWith = RanWith,
            Findings = new StepFindings
            {
                Reports =
                [
                    new FindingReport
                    {
                        Bucket = FindingBucket.Optional,
                        What = "The plan does not say how it will be tested.",
                        File = "src/Code.cs",
                        Line = 2,
                    },
                ],
            },
        };

        var run = BlockRun() with { Steps = [steps[0], steps[1], planReview, .. steps.Skip(2)] };

        var comment = (await Words().PartsAsync(run))[0];

        comment.ShouldContain("- Plan review: **deepseek-high** — MINOR.", Case.Sensitive);
        comment.ShouldContain("(https://github.com/someone/some-repo/blob/planreviewcommit/", Case.Sensitive);
        comment.ShouldContain("| R0-1 · optional | **deepseek-high** |", Case.Sensitive);
        comment.ShouldNotContain("(round 0)", Case.Sensitive);
    }

    [Fact]
    public async Task PartsAsync_ACheckAndAReviewBothContinued_SaysTheReviewsEndedWithOpenFindings()
    {
        var run = WithFindings(BlockRun(), review: true);
        var steps = run.Steps.ToList();

        run = run with
        {
            Steps =
            [
                .. steps.Take(steps.Count - 1),
                new RunStep
                {
                    Id = 40,
                    Name = "Decide",
                    Kind = RunStepKind.Approve,
                    Performer = RunPerformer.Person,
                    Origin = RunStepOrigin.ReviewLoop,
                    BlockPart = RunStepBlockPart.Tests,
                    Decision = DecideAnswer.ContinueWithoutResolution,
                },
                new RunStep
                {
                    Id = 41,
                    Name = "Decide",
                    Kind = RunStepKind.Approve,
                    Performer = RunPerformer.Person,
                    Origin = RunStepOrigin.ReviewLoop,
                    BlockPart = RunStepBlockPart.Reviews,
                    Decision = DecideAnswer.ContinueWithoutResolution,
                },
                steps[^1],
            ],
        };

        var comment = (await Words().PartsAsync(run))[0];

        comment.ShouldContain(
            "The reviews ended under **Continued with open findings**.", Case.Sensitive);
        comment.ShouldNotContain("Continued without a passing check", Case.Sensitive);
    }

    [Fact]
    public async Task PartsAsync_ALandReviewContinuedAnyway_SaysTheReviewsEndedWithOpenFindings()
    {
        var run = BlockRun();
        var steps = run.Steps.ToList();

        run = run with
        {
            Steps =
            [
                .. steps.Take(steps.Count - 1),
                new RunStep
                {
                    Id = 39,
                    Name = "Review",
                    Kind = RunStepKind.Review,
                    Performer = RunPerformer.Agent,
                    Stage = RunStage.Delivery,
                    Origin = RunStepOrigin.LandLoop,
                    State = RunStepState.Succeeded,
                    ReviewerRole = ReviewerRole.Journey,
                },
                new RunStep
                {
                    Id = 40,
                    Name = "Decide",
                    Kind = RunStepKind.Approve,
                    Performer = RunPerformer.Person,
                    Stage = RunStage.Delivery,
                    Origin = RunStepOrigin.LandLoop,
                    ForTheLandReview = true,
                    Decision = DecideAnswer.ContinueWithoutResolution,
                },
                steps[^1],
            ],
        };

        var comment = (await Words().PartsAsync(run))[0];

        comment.ShouldContain(
            "The reviews ended under **Continued with open findings**.", Case.Sensitive);
        comment.ShouldNotContain("signed off by both reviewers", Case.Sensitive);
    }

    [Fact]
    public async Task PartsAsync_AJudgesSkipBeforeTheLandReviews_DoesNotSayTheReviewsEndedWithOpenFindings()
    {
        var run = BlockRun();
        var steps = run.Steps.ToList();

        run = run with
        {
            Steps =
            [
                .. steps.Take(steps.Count - 1),
                new RunStep
                {
                    Id = 40,
                    Name = "Decide",
                    Kind = RunStepKind.Approve,
                    Performer = RunPerformer.Person,
                    Stage = RunStage.Delivery,
                    Origin = RunStepOrigin.ConflictJudge,
                    EndedLoop = RunStepOrigin.LandLoop,
                    ForTheLandReview = true,
                    Decision = DecideAnswer.ContinueWithoutResolution,
                },
                steps[^1],
            ],
        };

        var comment = (await Words().PartsAsync(run))[0];

        comment.ShouldNotContain(
            "The reviews ended under **Continued with open findings**.", Case.Sensitive);
    }

    [Fact]
    public async Task PartsAsync_NoJudgeSummary_SaysInOneLineThatNoneWasWritten()
    {
        var run = BlockRun();

        var comment = (await Words().PartsAsync(run))[0];

        comment.ShouldContain("No conflict judge wrote a paragraph for this run.", Case.Sensitive);
    }

    [Fact]
    public async Task PartsAsync_ADoneSessionWithAParagraph_QuotesItSignedWithModelAndEffort()
    {
        var sessions = Substitute.For<IJudgeSessionList>();
        var run = BlockRun();

        sessions.Of(run.Id).Returns([
            new JudgeSessionSummary
            {
                Number = 1,
                StepId = 1,
                Moment = JudgeMoment.BeforeLand,
                Outcome = JudgeSessionOutcome.Done,
                Model = "opus",
                Effort = "high",
                Summary = "The reviews ended clean.",
            },
        ]);

        var comment = (await Words(sessions).PartsAsync(run))[0];

        comment.ShouldContain(
            "> **The conflict judge (opus-high), an agent, wrote this paragraph; the table below is the tool's record.**",
            Case.Sensitive);
        comment.ShouldContain("> The reviews ended clean.", Case.Sensitive);
    }

    [Fact]
    public async Task PartsAsync_JudgeTextWithAMentionAndALink_PostsItCleanedAndCut()
    {
        var sessions = Substitute.For<IJudgeSessionList>();
        var run = BlockRun();

        // An agent wrote this: a mention, an issue link, a cell boundary, a line break, a code span
        // it never closed, a bare address, and far more than the paragraph may carry.
        var written = "Ask @someone about #12 | the split.\nSee https://example.com/page and `open "
            + string.Join(' ', Enumerable.Repeat("word", 400));

        sessions.Of(run.Id).Returns([
            new JudgeSessionSummary
            {
                Number = 1,
                StepId = 1,
                Moment = JudgeMoment.BeforeLand,
                Outcome = JudgeSessionOutcome.Done,
                Model = "opus",
                Effort = "high",
                Summary = written,
            },
        ]);

        var comment = (await Words(sessions).PartsAsync(run))[0];

        comment.ShouldNotContain("@someone", Case.Sensitive);
        comment.ShouldNotContain("#12", Case.Sensitive);

        // The signature line, the empty quoted line, then the paragraph, which is one line.
        var quoted = comment.Split(Environment.NewLine).Where(line => line.StartsWith('>')).ToList();

        quoted.Count.ShouldBe(3);

        var paragraph = quoted[2][2..];

        paragraph.ShouldStartWith(
            "Ask &#64;someone about &#35;12 \\| the split. See https://example.com/page and `open word word",
            Case.Sensitive);
        paragraph.Count(character => character == '`').ShouldBe(2);
        paragraph.ShouldEndWith("word`…", Case.Sensitive);
        // The cut keeps room for the ellipsis and a closing backtick, then backs up to a space; a
        // range here would let the limit move a few characters unseen.
        paragraph.Length.ShouldBe(1_495);
    }

    [Fact]
    public async Task PartsAsync_AFindingWithPipesLineBreaksOrMentions_KeepsItsRowWholeAndMentionsNoOne()
    {
        var run = WithFindings(
            BlockRun(),
            review: true,
            what: "It failed | badly\nand @someone should look at #12.");

        var comment = (await Words().PartsAsync(run))[0];

        comment.ShouldContain("It failed \\| badly and &#64;someone", Case.Sensitive);
        comment.ShouldNotContain("@someone", Case.Sensitive);
        comment.ShouldNotContain("and @someone", Case.Sensitive);
    }

    [Theory]
    [InlineData("see #12", "see &#35;12")]
    [InlineData("the `#region` word and #12", "the `#region` word and &#35;12")]
    public async Task PartsAsync_AFindingNamingAnIssueOutsideCode_EscapesTheHashSoItLinksNoIssue(
        string what,
        string expected)
    {
        var run = WithFindings(BlockRun(), review: true, what: what);

        var comment = (await Words().PartsAsync(run))[0];

        comment.ShouldContain($"| {expected} |", Case.Sensitive);
        comment.ShouldNotContain("#12", Case.Sensitive);
    }

    [Theory]
    [InlineData("Dropped")]
    [InlineData("Still open")]
    public async Task PartsAsync_ADroppedOrStillOpenReasonWithAMentionAndALink_PostsItCleanedAndCut(string ending)
    {
        // An agent wrote the reason: a mention, an issue link, a cell boundary, and far more than a
        // table cell may carry. It has no full stop, so the first sentence is all of it.
        var reason = "ask @someone about #12 | " + string.Join(' ', Enumerable.Repeat("because", 60));
        var run = ending == "Dropped"
            ? WithDrop(WithFindings(BlockRun(), review: true), reason)
            : WithFix(WithFindings(BlockRun(), review: true), FindingAnswerKind.NotFixed, "fixcommit", reason);

        var comment = (await Words().PartsAsync(run))[0];

        comment.ShouldNotContain("@someone", Case.Sensitive);
        comment.ShouldNotContain("#12", Case.Sensitive);

        var row = comment
            .Split(Environment.NewLine)
            .Single(line => line.StartsWith("| R1-1 ·", StringComparison.Ordinal));

        // The row keeps its five cells: the reason's own pipe is escaped, so it is not a boundary.
        row.Replace("\\|", "", StringComparison.Ordinal).Count(character => character == '|').ShouldBe(6);

        var start = row.IndexOf($"| {ending}: ", StringComparison.Ordinal);

        start.ShouldBeGreaterThan(-1);

        // The cell is cut to the finding limit and ends in an ellipsis before the row's own " |".
        var cell = row[(start + 2)..^2];

        cell.ShouldStartWith($"{ending}: ask &#64;someone about &#35;12 \\| because because", Case.Sensitive);
        cell.ShouldEndWith("because…", Case.Sensitive);
        (cell.Length - ending.Length - 2).ShouldBe(194);
    }

    [Fact]
    public async Task PartsAsync_APathTheStartingCommitHolds_LinksTheLineAtThatCommit()
    {
        var run = WithFindings(BlockRun(), review: true) with { Directory = "the-change" };

        var comment = (await Words().PartsAsync(run))[0];

        comment.ShouldContain(
            "[`src/Gone.cs:4`](https://github.com/someone/some-repo/blob/reviewstart/src/Gone.cs#L4)",
            Case.Sensitive);
    }

    [Fact]
    public async Task PartsAsync_APathTheStartingCommitDoesNotHold_ShowsItAsText()
    {
        var commits = Substitute.For<IStepCommits>();
        commits.FileAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns("");

        var run = WithFindings(BlockRun(), review: true) with { Directory = "the-change" };

        var comment = (await new ReviewCommentWords(commits).PartsAsync(run))[0];

        comment.ShouldContain("`src/Gone.cs:4`", Case.Sensitive);
        comment.ShouldNotContain("blob/reviewstart/src/Gone.cs", Case.Sensitive);
    }

    [Fact]
    public async Task PartsAsync_PastTheCommentLimit_SplitsAtWholeRowsAndLabelsEachPart()
    {
        var run = BlockRun();
        var reports = Enumerable.Range(1, 400)
            .Select(index => new FindingReport
            {
                Bucket = FindingBucket.MustFix,
                What = string.Join(' ', Enumerable.Repeat("This finding is long enough to fill a row", 6))
                    + $" It is finding {index}.",
                File = "src/Code.cs",
                Line = index,
            })
            .ToList();

        run = run with
        {
            Steps = run.Steps
                .Select(step => step.Kind == RunStepKind.Review
                    ? step with
                    {
                        State = RunStepState.Succeeded,
                        Round = 1,
                        StartCommit = "reviewstart",
                        Commit = "reviewcommit",
                        RanWith = RanWith,
                        ReviewVerdict = ReviewVerdict.Revise,
                        Findings = new StepFindings { Reports = reports },
                    }
                    : step)
                .ToList(),
        };

        var parts = await Words(JudgeWithAParagraph()).PartsAsync(run);

        parts.Count.ShouldBeGreaterThan(1);

        // Each part says which one it is, so a reader of the conversation can put them back in order.
        for (var index = 0; index < parts.Count; index++)
        {
            parts[index].ShouldStartWith($"part {index + 1} of {parts.Count}", Case.Sensitive);
        }

        // The first part is items 1 to 3: what the comment is, who reviewed, and the judge's
        // paragraph. No row begins before the part that carries the table.
        parts[0].ShouldContain("## Reviews", Case.Sensitive);
        parts[0].ShouldContain("The review level was **Lenient**", Case.Sensitive);
        parts[0].ShouldContain("### Who reviewed", Case.Sensitive);
        parts[0].ShouldContain(
            "> **The conflict judge (opus-high), an agent, wrote this paragraph; the table below is the tool's record.**",
            Case.Sensitive);
        parts[0].ShouldContain("> The reviewers disagreed on the split's heading", Case.Sensitive);
        parts[0].ShouldNotContain("## Findings", Case.Sensitive);
        parts[0].ShouldNotContain("| R1-", Case.Sensitive);

        // Every row reaches exactly one part, and reaches it whole. A row cut in two leaves a
        // fragment that begins like a row but ends without a cell boundary, or one whose cells
        // no longer add up to five, so both the closing pipe and the count must hold.
        var rows = parts
            .SelectMany(part => part.Split(Environment.NewLine))
            .Where(line => line.StartsWith("| R1-", StringComparison.Ordinal))
            .ToList();

        rows.Count.ShouldBe(reports.Count);
        rows.ShouldAllBe(row => row.EndsWith("|", StringComparison.Ordinal));
        rows.ShouldAllBe(row => row.Count(character => character == '|') == 6);

        // A part that carries rows carries no links, so the table and the links never mix.
        foreach (var part in parts.Where(part => part.Contains("| R1-", StringComparison.Ordinal)))
        {
            part.ShouldNotContain("## The words", Case.Sensitive);
        }

        // The last part is item 5 alone: the links, and no row.
        parts[^1].ShouldContain("## The words", Case.Sensitive);
        parts[^1].ShouldNotContain("| R1-", Case.Sensitive);

        var underTheHeading = parts[^1]
            .Split(Environment.NewLine)
            .SkipWhile(line => !line.StartsWith("## The words", StringComparison.Ordinal))
            .Skip(1);

        foreach (var line in underTheHeading.Where(line => line.Length > 0))
        {
            line.ShouldStartWith("- [", Case.Sensitive);
        }

        parts.ShouldAllBe(part => part.Length <= ReviewCommentWords.MaxCommentLength);
    }

    private static ReviewCommentWords Words(IJudgeSessionList? sessions = null) =>
        new(Commits(), sessions);

    /// <summary>A judge session that wrote the paragraph item 3 quotes above the table.</summary>
    private static IJudgeSessionList JudgeWithAParagraph()
    {
        var sessions = Substitute.For<IJudgeSessionList>();

        sessions.Of(Arg.Any<string>()).Returns([
            new JudgeSessionSummary
            {
                Number = 7,
                StepId = 24,
                Moment = JudgeMoment.BeforeLand,
                Outcome = JudgeSessionOutcome.Done,
                Model = "opus",
                Effort = "high",
                Summary = "The reviewers disagreed on the split's heading for one round, and each gave way on the cut.",
            },
        ]);

        return sessions;
    }

    private static IStepCommits Commits()
    {
        var commits = Substitute.For<IStepCommits>();
        commits.FileAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns("the file's text");

        return commits;
    }

    private static Run BlockRun() =>
        RunBuilder.InTheReviewBlock().AtLevel(ReviewLevels.LenientName).Build();

    private static Run WithFindings(
        Run run,
        bool check = false,
        bool review = false,
        string what = "The code is wrong.",
        FindingBucket bucket = FindingBucket.MustFix)
    {
        return run with
        {
            Steps = run.Steps
                .Select(step => step.Kind switch
                {
                    RunStepKind.Check when check => step with
                    {
                        State = RunStepState.Succeeded,
                        Round = 1,
                        StartCommit = "checkstart",
                        Commit = "checkcommit",
                        RanWith = RanWith,
                        CheckVerdict = CheckVerdict.Fail,
                        Findings = new StepFindings
                        {
                            Reports =
                            [
                                new FindingReport
                                {
                                    Bucket = FindingBucket.MustFix,
                                    What = "The tests failed.",
                                    Failure = "A test failed",
                                    File = "src/Code.cs",
                                    Line = 4,
                                },
                            ],
                        },
                    },
                    RunStepKind.Review when review => step with
                    {
                        State = RunStepState.Succeeded,
                        Round = 1,
                        StartCommit = "reviewstart",
                        Commit = "reviewcommit",
                        RanWith = RanWith,
                        ReviewVerdict = ReviewVerdict.Revise,
                        Findings = new StepFindings
                        {
                            Reports =
                            [
                                new FindingReport
                                {
                                    Bucket = bucket,
                                    What = what,
                                    File = "src/Gone.cs",
                                    Line = 4,
                                },
                            ],
                        },
                    },
                    _ => step,
                })
                .ToList(),
        };
    }

    /// <summary>A later Review by the same reviewer that drops the first finding, saying why.</summary>
    private static Run WithDrop(Run run, string because)
    {
        var drop = new RunStep
        {
            Id = 32,
            Name = "Review",
            Kind = RunStepKind.Review,
            Performer = RunPerformer.Agent,
            Stage = RunStage.Review,
            Origin = RunStepOrigin.ReviewLoop,
            Round = 2,
            BlockPart = RunStepBlockPart.Reviews,
            State = RunStepState.Succeeded,
            Commit = "reviewdrop",
            RanWith = RanWith,
            ReviewVerdict = ReviewVerdict.Pass,
            Findings = new StepFindings
            {
                Answers =
                [
                    new FindingAnswer { Id = "R1-1", Answer = FindingAnswerKind.Dropped, Because = because },
                ],
            },
        };

        return run with { Steps = [.. run.Steps.Take(run.Steps.Count - 1), drop, run.Steps[^1]] };
    }

    private static Run WithFix(
        Run run,
        FindingAnswerKind answer,
        string commit,
        string? because = null)
    {
        var fix = new RunStep
        {
            Id = 30,
            Name = "Fix",
            Kind = RunStepKind.Edit,
            Performer = RunPerformer.Agent,
            Stage = RunStage.Review,
            Origin = RunStepOrigin.ReviewLoop,
            Round = 1,
            BlockPart = RunStepBlockPart.Reviews,
            State = RunStepState.Succeeded,
            Commit = commit,
            RanWith = RanWith,
            Findings = new StepFindings
            {
                Answers =
                [
                    new FindingAnswer
                    {
                        Id = "R1-1",
                        Answer = answer,
                        Because = because,
                    },
                ],
            },
        };

        if (answer == FindingAnswerKind.Fixed)
        {
            var confirm = new RunStep
            {
                Id = 31,
                Name = "Review",
                Kind = RunStepKind.Review,
                Performer = RunPerformer.Agent,
                Stage = RunStage.Review,
                Origin = RunStepOrigin.ReviewLoop,
                Round = 1,
                BlockPart = RunStepBlockPart.Reviews,
                State = RunStepState.Succeeded,
                Commit = "reviewafterfix",
                RanWith = RanWith,
                ReviewVerdict = ReviewVerdict.Pass,
                Findings = new StepFindings
                {
                    Answers =
                    [
                        new FindingAnswer { Id = "R1-1", Answer = FindingAnswerKind.Fixed },
                    ],
                },
            };

            return run with
            {
                Steps = [.. run.Steps.Take(run.Steps.Count - 1), fix, confirm, run.Steps[^1]],
            };
        }

        return run with { Steps = [.. run.Steps.Take(run.Steps.Count - 1), fix, run.Steps[^1]] };
    }
}
