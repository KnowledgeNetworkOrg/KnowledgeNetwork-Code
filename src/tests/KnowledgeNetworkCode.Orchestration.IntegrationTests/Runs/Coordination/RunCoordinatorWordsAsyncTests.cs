using System.Collections.Concurrent;
using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Git;
using KnowledgeNetworkCode.Orchestration.GitHub;
using KnowledgeNetworkCode.Orchestration.Power;
using KnowledgeNetworkCode.Orchestration.Processes;
using KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Workspaces;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Runs.Coordination;

public sealed class RunCoordinatorWordsAsyncTests : RunCoordinatorTestsBase
{
    /// <summary>
    /// The page's material for a gate: every step that has words, in order, each read out of the
    /// commit that sealed its file rather than out of the working copy.
    /// </summary>
    [Fact]
    public async Task WordsAsync_StepsWithFiles_ReturnsEachStepsWordsInOrder()
    {
        using var folder = new TempFolder();

        await WithFreshStore(async store =>
        {
            var run = (RunBuilder.Usual().Build() with { Directory = folder.Path })
                .Succeeded(0, "Copied the repository and cut a branch.")
                .Succeeded(1, "Wrote a plan.")
                .Recording(1, "c1", null)
                .Succeeded(2, "Made the change.")
                .Recording(2, "c2", null);

            StoredRuns.AddWithMoves(store, run);

            var commits = new WordsCommits((commit, _) => commit switch
            {
                "c1" => "The plan's words.",
                "c2" => "The change's words.",
                _ => "",
            });

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithCommits(commits)
                .Build();

            var words = await coordinator.WordsAsync(run.Id);

            words.ShouldNotBeNull();
            words.Count.ShouldBe(2);

            // Position and name travel with the text, because the name alone identifies nothing.
            (words[0].Position, words[0].Name, words[0].Words).ShouldBe((1, "Plan", "The plan's words."));
            (words[1].Position, words[1].Name, words[1].Words).ShouldBe((2, "Edit", "The change's words."));

            // Each step's own commit was asked for its own file, and the steps with no commit —
            // the ones not reached yet — were never asked at all.
            commits.Asked.ShouldBe([
                    ("c1", StepFiles.PathOf(run, run.Steps[1].Id, run.Steps[1])),
                    ("c2", StepFiles.PathOf(run, run.Steps[2].Id, run.Steps[2])),
                ]);
        });
    }

    /// <summary>
    /// A step whose file is not in its commit has no words — a run stored before files existed, or
    /// one whose file could not be written — and the page must show nothing rather than an empty
    /// step to explain.
    /// </summary>
    [Fact]
    public async Task WordsAsync_CommitWithoutFile_SkipsTheStep()
    {
        using var folder = new TempFolder();

        await WithFreshStore(async store =>
        {
            var run = (RunBuilder.Usual().Build() with { Directory = folder.Path })
                .Succeeded(0, "Copied the repository and cut a branch.")
                .Succeeded(1, "Wrote a plan.")
                .Recording(1, "c1", null);

            StoredRuns.AddWithMoves(store, run);

            var commits = new WordsCommits((_, _) => "");

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithCommits(commits)
                .Build();

            var words = await coordinator.WordsAsync(run.Id);

            words.ShouldNotBeNull();
            words.ShouldBeEmpty();

            // It was asked — the step has a commit — and answered with nothing.
            commits.Asked.ShouldHaveSingleItem();
        });
    }

    /// <summary>A run whose working copy never got made has no words, but is still a run to draw.</summary>
    [Fact]
    public async Task WordsAsync_RunWithoutWorkingCopy_ReturnsEmpty()
    {
        await WithFreshStore(async store =>
        {
            var run = RunBuilder.Usual().Build();
            store.Add(run);

            var commits = new WordsCommits((_, _) => "Words that must not be read.");

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithCommits(commits)
                .Build();

            (await coordinator.WordsAsync(run.Id) ?? []).ShouldBeEmpty();
            commits.Asked.ShouldBeEmpty();
        });
    }

    /// <summary>
    /// A run whose working copy is gone — deleted by hand, lost on a restart, or released by a
    /// Discard racing this read — has no words rather than a failure. Git cannot be asked anything
    /// in a folder that is not there, and a page watching a run being cleared away must not be
    /// shown a 500 instead.
    /// </summary>
    [NeedsGitFact]
    public async Task WordsAsync_WorkingCopyGone_ReturnsEmpty()
    {
        using var repository = await TempRepository.NewAsync();

        await WithFreshStore(async store =>
        {
            var run = (RunBuilder.Usual().Build() with { Directory = Path.Combine(repository.Path, "gone") })
                .Succeeded(0, "Copied the repository and cut a branch.")
                .Succeeded(1, "Wrote a plan.")
                .Recording(1, "c1", null);

            StoredRuns.AddWithMoves(store, run);

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithCommits(repository.Commits)
                .Build();

            (await coordinator.WordsAsync(run.Id) ?? []).ShouldBeEmpty();
        });
    }

    /// <summary>
    /// A read that fails on its own costs only the steps it can no longer reach: one git that took
    /// too long loses its own step while the steps around it still read, and a working copy
    /// released partway through by a Discard empties the steps after it. Either way the page
    /// watching a run being cleared away must not be shown a 500.
    /// </summary>
    [Fact]
    public async Task WordsAsync_OneReadFails_LosesOnlyItsStep()
    {
        using var folder = new TempFolder();

        await WithFreshStore(async store =>
        {
            var run = (RunBuilder.Usual().Build() with { Directory = folder.Path })
                .Succeeded(0, "Copied the repository and cut a branch.")
                .Succeeded(1, "Wrote a plan.")
                .Recording(1, "c1", null)
                .Succeeded(2, "Made the change.")
                .Recording(2, "c2", null)
                .Succeeded(3, "Reviewed the change.")
                .Recording(3, "c3", null);

            StoredRuns.AddWithMoves(store, run);

            // The real FileAsync turns a git that cannot start — the copy gone, or a read that
            // timed out — into a GitCommandException, so that is what the middle read throws.
            var commits = new WordsCommits((commit, _) => commit switch
            {
                "c1" => "The plan's words.",
                "c3" => "The review's words.",
                _ => throw new GitCommandException("The working copy is gone.", GitFailure.CouldNotRunGit),
            });

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithCommits(commits)
                .Build();

            var words = await coordinator.WordsAsync(run.Id);

            words.ShouldNotBeNull();
            words.Count.ShouldBe(2);
            (words[0].Position, words[0].Name, words[0].Words).ShouldBe((1, "Plan", "The plan's words."));
            (words[1].Position, words[1].Name, words[1].Words).ShouldBe((3, "Review", "The review's words."));
        });
    }

    [Fact]
    public async Task WordsAsync_NoSuchRun_ReturnsNull()
    {
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .Build();

            (await coordinator.WordsAsync("nope")).ShouldBeNull();
        });
    }

    /// <summary>
    /// A step's file is sealed while it stands at one position, then another step is inserted in
    /// front of it. The reader finds the words anyway, because the name follows the step's identity,
    /// not where it now stands (#374).
    /// </summary>
    [NeedsGitFact]
    public async Task WordsAsync_AStepInsertedInFront_StillFindsTheFirstStepsWords()
    {
        using var repository = await TempRepository.NewAsync();

        var run = (RunBuilder.Usual().Build() with { Directory = repository.Path })
            .Succeeded(0, "Copied the repository and cut a branch.");

        var plan = run.Steps[1];

        await repository.WriteAsync(StepFiles.PathOf(run, plan.Id, plan), "The plan's words.");

        var sealedIn = await repository.Commits.WriteAsync(new StepCommitRequest
        {
            Directory = repository.Path,
            Subject = "Plan",
            StageEverything = true,
        });

        run = run
            .WithStep(1, step => step with { Commit = sealedIn })
            .Succeeded(1, "Wrote a plan.");

        // Two steps go in front, so the plan moves from position 1 to position 3 while its identity
        // stays 2: a reader naming the file by position, or by position plus one, misses it.
        run = run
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
                ])
            .Succeeded(1, "Put in front.")
            .Succeeded(2, "Also put in front.");

        await WithFreshStore(async store =>
        {
            StoredRuns.AddWithMoves(store, run);

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithCommits(repository.Commits)
                .Build();

            var words = await coordinator.WordsAsync(run.Id);

            words.ShouldNotBeNull();
            words.Where(found => found.Name == "Plan").ShouldHaveSingleItem().Words.ShouldBe("The plan's words.");
        });
    }
}
