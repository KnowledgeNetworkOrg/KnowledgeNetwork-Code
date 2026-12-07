using KnowledgeNetworkCode.Orchestration.Git;
using KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;
using KnowledgeNetworkCode.Orchestration.Runs.PullRequestText;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Runs.PullRequestText;

/// <summary>
/// The pull request words that need a step's file: the assumptions, the last review's quote, and the
/// locked files a person has not answered.
/// </summary>
public sealed partial class PullRequestWordsTests
{
    private const string Directory = "somewhere";
    private const string Branch = "run/35-land-0badcafe";
    private const string BaseCommit = "0123456789abcdef0123456789abcdef01234567";

    [Fact]
    public async Task BodyAsync_StepFilesHoldAssumptions_ListsThemInPullRequest()
    {
        var run = WordsRun(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Check,
                RunStepKind.Land)
            .Succeeded(1, "Planned.")
            .Succeeded(2, "Edited.");

        var plan = run.Steps[1];
        var edit = run.Steps[2];

        run = run
            .WithStep(1, step => step with { Commit = "plan-commit" })
            .WithStep(2, step => step with { Commit = "edit-commit" });

        var commits = ScriptedCommits(
            (StepFiles.PathOf(run, plan.Id, plan), "1. Plan.\n\nAssumptions: none"),
            (StepFiles.PathOf(run, edit.Id, edit),
                "Wrote it.\n\n**Assumptions:** the card meant an ordinary pull request rather than a draft"));

        var body = await new PullRequestWords(commits, NullLogger<PullRequestWords>.Instance)
            .BodyAsync(run, DiffSize.Nothing);

        body.ShouldContain("the card meant an ordinary pull request rather than a draft", Case.Sensitive);
        body.ShouldNotContain("- none", Case.Sensitive);
    }

    [Fact]
    public async Task BodyAsync_TwoReviewSteps_QuotesOnlyTheLast()
    {
        var run = WordsRun(
            RunStepKind.Prepare,
            RunStepKind.Plan,
            RunStepKind.Edit,
            RunStepKind.Review,
            RunStepKind.Edit,
            RunStepKind.Review,
            RunStepKind.Edit,
            RunStepKind.Check,
            RunStepKind.Land);

        for (var position = 0; position < run.Steps.Count - 1; position++)
        {
            run = run.Succeeded(position, $"The {run.Steps[position].Name.ToLowerInvariant()} step went fine.");
        }

        var first = run.Steps[3];
        var second = run.Steps[5];

        run = run
            .WithStep(3, step => step with { Commit = "first-review", ReviewVerdict = ReviewVerdict.Revise })
            .WithStep(5, step => step with { Commit = "second-review", ReviewVerdict = ReviewVerdict.Minor });

        var commits = ScriptedCommits(
            (StepFiles.PathOf(run, first.Id, first),
                "REVISE\n\nMust fix:\n1. The card's Done-when line is not implemented.\n\n"
                + "Optional:\n1. The first round's optional finding.\n\nAssumptions: none\n"),
            (StepFiles.PathOf(run, second.Id, second),
                "MINOR\n\nMust fix:\n1. none\n\nOptional:\n1. The second round's optional finding.\n\n"
                + "Assumptions: none\n"));

        var body = await new PullRequestWords(commits, NullLogger<PullRequestWords>.Instance)
            .BodyAsync(run, DiffSize.Nothing);

        body.ShouldContain("## What the reviewer found", Case.Sensitive);
        body.ShouldContain("**MINOR**", Case.Sensitive);
        body.ShouldContain("The second round's optional finding.", Case.Sensitive);
        body.ShouldContain("<details><summary>Optional findings</summary>", Case.Sensitive);

        body.ShouldNotContain("**REVISE**", Case.Sensitive);
        body.ShouldNotContain("The card's Done-when line is not implemented.", Case.Sensitive);
        body.ShouldNotContain("The first round's optional finding.", Case.Sensitive);
    }

    [Fact]
    public void ReviewerSection_ReviewReplyCutInsideACodeBlock_ClosesTheBlock()
    {
        var run = BareRun(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Land)
            .Succeeded(3, "Reviewed the change.")
            .WithStep(3, step => step with { Commit = "review-commit", ReviewVerdict = ReviewVerdict.Revise });

        var reply = "REVISE\n\nMust fix:\n1. See this:\n\n```csharp\n" + new string('x', 25_000) + "\n";

        var section = PullRequestWords.ReviewerSection(run, reply);

        section.ShouldNotBeNull();
        FencesClosed(section).ShouldBeTrue("the reviewer's cut left a code fence open");
    }

    [Fact]
    public void ReviewerSection_ReplyLeavesAFenceOpen_ClosesTheBlock()
    {
        var run = BareRun(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Land)
            .Succeeded(3, "Reviewed the change.")
            .WithStep(3, step => step with { Commit = "review-commit", ReviewVerdict = ReviewVerdict.Revise });

        var section = PullRequestWords.ReviewerSection(
            run, "REVISE\n\nMust fix:\n1. See:\n\n```csharp\ncode\n");

        section.ShouldNotBeNull();
        FencesClosed(section).ShouldBeTrue("the reviewer's reply left a code fence open");
    }

    [Fact]
    public async Task BodyAsync_AssumptionsCannotBeRead_StillOpensThePullRequest()
    {
        var run = WordsRun(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Check,
                RunStepKind.Land)
            .Succeeded(1, "Planned.")
            .WithStep(1, step => step with { Commit = "plan-commit" });

        var commits = Substitute.For<IStepCommits>();

        commits.FileAsync(
                Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new GitCommandException("git could not be started", GitFailure.CouldNotRunGit));

        var body = await new PullRequestWords(commits, NullLogger<PullRequestWords>.Instance)
            .BodyAsync(run, DiffSize.Nothing);

        body.ShouldContain("It recorded nothing that it had to guess at.", Case.Sensitive);
    }

    [Fact]
    public async Task BodyAsync_ADropAndAJudgeSessionInTheSameSection_AppearInThatOrder()
    {
        var run = WordsRun(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Approve,
                RunStepKind.Land)
            .Succeeded(2, "Made the change.")
            .WithStep(3, step => step with
            {
                Origin = RunStepOrigin.LockedFiles,
                Decision = DecideAnswer.ContinueWithFeedback,
                Concerns =
                [
                    new PauseConcern
                    {
                        Id = "4.1",
                        Kind = PauseConcernKind.LockedFiles,
                        Sentence = "`CLAUDE.md` differs from the version you last allowed.",
                        File = "CLAUDE.md",
                        Answer = DecideAnswer.Drop,
                    },
                ],
            });

        var sessions = new SessionList(
        [
            new JudgeSessionSummary
            {
                Number = 1,
                StepId = run.Steps[2].Id,
                FilesLeft = ["src/A.cs"],
            },
        ]);

        var body = await new PullRequestWords(
                ScriptedCommits(),
                NullLogger<PullRequestWords>.Instance,
                sessions,
                EmptyGuard())
            .BodyAsync(run, DiffSize.Nothing);

        var section = Section(body, "Changed after the last review");
        var dropped = section.IndexOf("The person dropped the change", StringComparison.Ordinal);
        var judged = section.IndexOf("The conflict judge's session 1", StringComparison.Ordinal);

        dropped.ShouldBeGreaterThanOrEqualTo(0);
        judged.ShouldBeGreaterThanOrEqualTo(0);
        dropped.ShouldBeLessThan(judged);

        var lines = section.Split('\n');

        lines.Single(line => line.Contains("The person dropped the change", StringComparison.Ordinal))
            .ShouldStartWith("- ");
        lines.Single(line => line.Contains("The conflict judge's session 1", StringComparison.Ordinal))
            .ShouldStartWith("- ");
    }

    [Fact]
    public async Task BodyAsync_ADropNoReviewSaw_NamesTheFilesAndTheStepsWhileTheAgentVersionWasInForce()
    {
        var run = WordsRun(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Check,
                RunStepKind.Approve,
                RunStepKind.Land)
            .Succeeded(2, "Made the change.")
            .WithStep(2, step => step with { Commit = "held-commit" })
            .WithStep(3, step => step with { Origin = RunStepOrigin.LandLoop, State = RunStepState.Succeeded })
            .WithStep(4, step => step with
            {
                Origin = RunStepOrigin.LockedFiles,
                Decision = DecideAnswer.ContinueWithFeedback,
                Detail = "The locked file was dropped.",
                Concerns =
                [
                    new PauseConcern
                    {
                        Id = "5.1",
                        Kind = PauseConcernKind.LockedFiles,
                        Sentence = "`CLAUDE.md` differs from the version you last allowed.",
                        File = "CLAUDE.md",
                        Answer = DecideAnswer.Drop,
                    },
                ],
            });

        var guard = EmptyGuard();
        guard.HeldByAsync(Directory, "held-commit", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<string>>(["CLAUDE.md"]));

        var body = await new PullRequestWords(
                ScriptedCommits(),
                NullLogger<PullRequestWords>.Instance,
                null,
                guard)
            .BodyAsync(run, DiffSize.Nothing);

        var section = Section(body, "Changed after the last review");

        section.ShouldContain("- The person dropped the change to the locked file `CLAUDE.md`.", Case.Sensitive);
        section.ShouldContain(
            "`CLAUDE.md` was in force, in the agent's version, while these steps ran: check.", Case.Sensitive);
    }

    [Fact]
    public async Task BodyAsync_ADropAReviewCameAfter_IsNotNamed()
    {
        var run = WordsRun(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Approve,
                RunStepKind.Review,
                RunStepKind.Land)
            .Succeeded(2, "Made the change.")
            .WithStep(3, step => step with
            {
                Origin = RunStepOrigin.LockedFiles,
                Decision = DecideAnswer.ContinueWithFeedback,
                Concerns =
                [
                    new PauseConcern
                    {
                        Id = "4.1",
                        Kind = PauseConcernKind.LockedFiles,
                        Sentence = "`CLAUDE.md` differs from the version you last allowed.",
                        File = "CLAUDE.md",
                        Answer = DecideAnswer.Drop,
                    },
                ],
            })
            .Succeeded(4, "Reviewed the change: PASS.");

        var body = await new PullRequestWords(ScriptedCommits(), NullLogger<PullRequestWords>.Instance)
            .BodyAsync(run, DiffSize.Nothing);

        body.ShouldNotContain("The person dropped the change", Case.Sensitive);
    }

    [Fact]
    public async Task BodyAsync_AStepInsertedInFront_StillFindsTheStepsAssumptions()
    {
        var run = RunBuilder.Usual()
            .ForCard(42, "The plan file")
            .InDirectory(Directory)
            .OnBranch("run/42-the-plan-file-0badcafe")
            .CutFrom("main", BaseCommit)
            .Build();

        var plan = run.Steps[1];

        run = run
            .WithStep(1, step => step with { Commit = "plan-commit" })
            .InsertingAfter(
                0,
                RunStage.Plan,
                [
                    StepBuilder.Edit().Named("In front").Build(),
                    StepBuilder.Edit().Named("Also in front").Build(),
                ]);

        var planPath = StepFiles.PathOf(run, plan.Id, plan);
        var commits = ScriptedCommits((planPath, "1. Buffer the reads.\nAssumptions: The cache is shared."));

        var body = await new PullRequestWords(commits, NullLogger<PullRequestWords>.Instance)
            .BodyAsync(run, DiffSize.Nothing);

        body.ShouldContain("- The cache is shared.", Case.Sensitive);
    }

    [Fact]
    public async Task BodyAsync_LockedFilesCannotBeListed_LeavesTheSectionOut()
    {
        var run = WordsRun(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Check,
                RunStepKind.Land)
            .Succeeded(1, "Planned.")
            .Succeeded(2, "Edited.");

        var plan = run.Steps[1];

        run = run.WithStep(1, step => step with { Commit = "plan-commit" });

        var commits = ScriptedCommits(
            (StepFiles.PathOf(run, plan.Id, plan), "1. The plan.\n\nAssumptions: the cache is shared"));

        var guard = EmptyGuard();
        guard.UnallowedAsync(
                Arg.Any<string>(), Arg.Any<Run>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new GitCommandException("git could not be started", GitFailure.CouldNotRunGit));

        var body = await new PullRequestWords(
                commits,
                NullLogger<PullRequestWords>.Instance,
                null,
                guard)
            .BodyAsync(run, DiffSize.Nothing);

        body.ShouldNotContain("## Locked files waiting for the person", Case.Sensitive);
        body.ShouldContain("- the cache is shared", Case.Sensitive);
        body.ShouldContain("## What the run did", Case.Sensitive);
    }

    private static Run WordsRun(params RunStepKind[] kinds) =>
        RunBuilder.WithSteps(kinds.Select(StepBuilder.Of).ToArray())
            .Identified("0badcafe")
            .ForCard(35, "Land a finished run as a pull request")
            .InDirectory(Directory)
            .OnBranch(Branch)
            .CutFrom("main", BaseCommit)
            .Build();

    private static IStepCommits ScriptedCommits(params (string Path, string Text)[] files)
    {
        var byPath = files.ToDictionary(file => file.Path, file => file.Text, StringComparer.Ordinal);
        var commits = Substitute.For<IStepCommits>();

        commits.FileAsync(
                Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult(byPath.GetValueOrDefault(call.ArgAt<string>(2), "")));
        commits.MeasureAsync(
                Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(DiffSize.Nothing));
        commits.HeadAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(BaseCommit));
        commits.WriteAsync(Arg.Any<StepCommitRequest>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(BaseCommit));

        return commits;
    }

    private static ILockedFilesGuard EmptyGuard()
    {
        var guard = Substitute.For<ILockedFilesGuard>();
        var none = Task.FromResult<IReadOnlyList<string>>([]);

        guard.UnallowedAsync(
                Arg.Any<string>(), Arg.Any<Run>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(none);
        guard.HeldByAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(none);

        return guard;
    }

    private static bool FencesClosed(string section) =>
        section
            .Split('\n')
            .Count(line => line.TrimStart().StartsWith("```", StringComparison.Ordinal)) % 2 == 0;
}
