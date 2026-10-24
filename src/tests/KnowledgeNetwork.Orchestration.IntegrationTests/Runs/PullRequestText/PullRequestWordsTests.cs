using System.Reflection;
using KnowledgeNetwork.Orchestration.Buttons;
using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.Runs.BranchRecord;
using KnowledgeNetwork.Orchestration.Runs.PullRequestText;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.IntegrationTests.Runs.PullRequestText;

/// <summary>
/// The words a run's pull request carries, and in particular the reviewer section: the part that
/// is built whenever the body is written — after every step while a draft is open, and once more
/// at landing (#144) — so a review that cannot be quoted has to speak for itself.
/// </summary>
public sealed partial class PullRequestWordsTests
{
    [NeedsGitFact]
    public async Task Body_AHeldLockedFile_IsNamedWhileUnansweredAndTheSectionGoesAfterAnAllow()
    {
        using var repository = await TempRepository.NewAsync();

        await repository.WriteAsync(LockedFiles.ListPath, "[locked]\nCLAUDE.md\n");
        await repository.WriteAsync("CLAUDE.md", "rules\n");
        await repository.Git.RunAsync(repository.Path, ["add", "--all"]);
        await repository.Git.RunAsync(repository.Path, ["commit", "--message", "The list"]);

        var basis = (await repository.Git.RunAsync(repository.Path, ["rev-parse", "HEAD"])).StandardOutput.Trim();

        await repository.WriteAsync("CLAUDE.md", "rules, changed\n");
        await repository.Git.RunAsync(repository.Path, ["add", "--all"]);
        await repository.Git.RunAsync(repository.Path, ["commit", "--message", "A step's change"]);

        var answer = (await repository.Git.RunAsync(repository.Path, ["rev-parse", "HEAD"])).StandardOutput.Trim();

        var run = BareRun(RunStepKind.Prepare, RunStepKind.Approve, RunStepKind.Land) with
        {
            Directory = repository.Path,
            BaseCommit = basis,
            Branch = "run/35-land-0badcafe",
        };

        var words = new PullRequestWords(
            repository.Commits,
            NullLogger<PullRequestWords>.Instance,
            null,
            new LockedFilesGuard(repository.Git));

        var held = await words.BodyAsync(run, DiffSize.Nothing);

        held.ShouldContain("## Locked files waiting for the person", Case.Sensitive);
        held.ShouldContain("`CLAUDE.md`", Case.Sensitive);

        var allowed = run
            .Succeeded(1, "Allowed the change.")
            .WithStep(1, step => step with
            {
                Origin = RunStepOrigin.LockedFiles,
                Decision = DecideAnswer.ContinueWithFeedback,
                Commit = answer,
                Concerns =
                [
                    new PauseConcern
                    {
                        Id = "2.1",
                        Kind = PauseConcernKind.LockedFiles,
                        Sentence = "`CLAUDE.md` differs from the version you last allowed.",
                        File = "CLAUDE.md",
                        Answer = DecideAnswer.Allow,
                    },
                ],
            });

        var afterAllow = await words.BodyAsync(allowed, DiffSize.Nothing);

        afterAllow.ShouldNotContain("## Locked files waiting for the person", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task Body_ADropAndAJudgeSessionInTheSameSection_AppearInThatOrder()
    {
        using var repository = await TempRepository.NewAsync();

        await repository.WriteAsync(LockedFiles.ListPath, "[locked]\nCLAUDE.md\n");
        await repository.WriteAsync("CLAUDE.md", "rules\n");
        await repository.Git.RunAsync(repository.Path, ["add", "--all"]);
        await repository.Git.RunAsync(repository.Path, ["commit", "--message", "The list"]);

        var basis = (await repository.Git.RunAsync(repository.Path, ["rev-parse", "HEAD"])).StandardOutput.Trim();

        var run = BareRun(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Approve,
                RunStepKind.Land)
            .WithStep(2, step => step with { State = RunStepState.Succeeded, Detail = "Made the change." })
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
            }) with
        {
            Directory = repository.Path,
            BaseCommit = basis,
            Branch = "run/35-land-0badcafe",
        };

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
                repository.Commits,
                NullLogger<PullRequestWords>.Instance,
                sessions,
                new LockedFilesGuard(repository.Git))
            .BodyAsync(run, DiffSize.Nothing);

        var section = Section(body, "Changed after the last review");
        var dropped = section.IndexOf("The person dropped the change", StringComparison.Ordinal);
        var judged = section.IndexOf("The conflict judge's session 1", StringComparison.Ordinal);

        dropped.ShouldBeGreaterThanOrEqualTo(0);
        judged.ShouldBeGreaterThanOrEqualTo(0);
        dropped.ShouldBeLessThan(judged);

        // Each is a bullet of its own: a plain line straight after a bullet reads, on GitHub, as the
        // end of that bullet.
        var lines = section.Split('\n');

        lines.Single(line => line.Contains("The person dropped the change", StringComparison.Ordinal))
            .ShouldStartWith("- ");
        lines.Single(line => line.Contains("The conflict judge's session 1", StringComparison.Ordinal))
            .ShouldStartWith("- ");
    }

    [NeedsGitFact]
    public async Task Body_ADropNoReviewSaw_NamesTheFilesAndTheStepsWhileTheAgentVersionWasInForce()
    {
        using var repository = await TempRepository.NewAsync();

        await repository.WriteAsync(LockedFiles.ListPath, "[locked]\nCLAUDE.md\n");
        await repository.WriteAsync("CLAUDE.md", "rules\n");
        await repository.Git.RunAsync(repository.Path, ["add", "--all"]);
        await repository.Git.RunAsync(repository.Path, ["commit", "--message", "The list"]);

        var basis = (await repository.Git.RunAsync(repository.Path, ["rev-parse", "HEAD"])).StandardOutput.Trim();

        await repository.WriteAsync("CLAUDE.md", "rules, the agent's\n");
        var held = await repository.Commits.WriteAsync(new StepCommitRequest
        {
            Directory = repository.Path,
            Subject = "Change #35",
            StageEverything = true,
            Trailers = [new("Held", "CLAUDE.md"), new("Outcome", "succeeded")],
        });

        var run = BareRun(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Check,
                RunStepKind.Approve,
                RunStepKind.Land)
            .WithStep(2, step => step with { State = RunStepState.Succeeded, Commit = held, Detail = "Made the change." })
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
            }) with
        {
            Directory = repository.Path,
            BaseCommit = basis,
            Branch = "run/35-land-0badcafe",
        };

        var body = await new PullRequestWords(
                repository.Commits,
                NullLogger<PullRequestWords>.Instance,
                null,
                new LockedFilesGuard(repository.Git))
            .BodyAsync(run, DiffSize.Nothing);

        var section = Section(body, "Changed after the last review");

        section.ShouldContain("- The person dropped the change to the locked file `CLAUDE.md`.", Case.Sensitive);
        section.ShouldContain("`CLAUDE.md` was in force, in the agent's version, while these steps ran: check.", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task Body_ADropAReviewCameAfter_IsNotNamed()
    {
        using var repository = await TempRepository.NewAsync();

        await repository.WriteAsync(LockedFiles.ListPath, "[locked]\nCLAUDE.md\n");
        await repository.WriteAsync("CLAUDE.md", "rules\n");
        await repository.Git.RunAsync(repository.Path, ["add", "--all"]);
        await repository.Git.RunAsync(repository.Path, ["commit", "--message", "The list"]);

        var basis = (await repository.Git.RunAsync(repository.Path, ["rev-parse", "HEAD"])).StandardOutput.Trim();

        var run = BareRun(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Approve,
                RunStepKind.Review,
                RunStepKind.Land)
            .WithStep(2, step => step with { State = RunStepState.Succeeded, Detail = "Made the change." })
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
            .WithStep(4, step => step with { State = RunStepState.Succeeded, Detail = "Reviewed the change: PASS." }) with
        {
            Directory = repository.Path,
            BaseCommit = basis,
            Branch = "run/35-land-0badcafe",
        };

        var body = await new PullRequestWords(repository.Commits, NullLogger<PullRequestWords>.Instance)
            .BodyAsync(run, DiffSize.Nothing);

        body.ShouldNotContain("The person dropped the change", Case.Sensitive);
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

    /// <summary>The judge sessions the pull request's words read, fixed by the test.</summary>
    private sealed class SessionList(IReadOnlyList<JudgeSessionSummary> sessions) : IJudgeSessionList
    {
        public IReadOnlyList<JudgeSessionSummary> Of(string runId) => sessions;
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

        var run = RunBuilder.Usual()
            .ForCard(42, "The plan file")
            .InDirectory(repository.Path)
            .OnBranch("run/42-the-plan-file-0badcafe")
            .CutFrom("main", "0123456789012345678901234567890123456789")
            .Build();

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
                    StepBuilder.Edit().Named("In front").Build(),
                    StepBuilder.Edit().Named("Also in front").Build(),
                ]);

        var body = await new PullRequestWords(repository.Commits, NullLogger<PullRequestWords>.Instance)
            .BodyAsync(run, DiffSize.Nothing);

        body.ShouldContain("- The cache is shared.", Case.Sensitive);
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
}
