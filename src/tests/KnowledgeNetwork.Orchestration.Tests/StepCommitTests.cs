using KnowledgeNetwork.Orchestration.Runs;
using Microsoft.Extensions.Logging;

namespace KnowledgeNetwork.Orchestration.Tests;

/// <summary>
/// The commit that ends a step, checked by asking git to read back what was written.
/// </summary>
/// <remarks>
/// A step ends in a git commit and that commit is the handoff, so the only assertion worth making
/// is that <em>git</em> agrees the commit says what we think it says. Trailers are not a
/// convention this project invented; git parses them, and a stray blank line breaks the block
/// silently, which is exactly the failure this suite exists to catch.
/// </remarks>
public sealed class StepCommitTests
{
    [NeedsGitFact]
    public async Task Writes_trailers_that_git_itself_can_read_back()
    {
        using var repository = await TempRepository.NewAsync();

        await repository.Commits.WriteAsync(new StepCommitRequest
        {
            Directory = repository.Path,
            Subject = "Plan #31 — the agent steps",
            Body = "1. Read the card.\n2. Work out what to change.",
            Trailers =
            [
                new("Run-Id", "a3f21b9c"),
                new("Step", "understand"),
                new("Step-Base", "f6eba0c"),
                new("Card", "alwaysmiddle/KnowledgeNetwork-Code#31"),
                new("Agent", "claude-code 2.1.265"),
                new("Outcome", "succeeded"),
            ],
        });

        var trailers = await repository.TrailersOfHeadAsync();

        Assert.Equal("a3f21b9c", trailers["Run-Id"]);
        Assert.Equal("understand", trailers["Step"]);
        Assert.Equal("alwaysmiddle/KnowledgeNetwork-Code#31", trailers["Card"]);
        Assert.Equal("succeeded", trailers["Outcome"]);
    }

    [NeedsGitFact]
    public async Task Keeps_a_body_written_in_markdown_intact()
    {
        // Git's default message cleanup deletes every line beginning with "#". An agent writing
        // its summary in markdown produces those constantly, and losing them silently would mean
        // the record of a step quietly missing its headings.
        using var repository = await TempRepository.NewAsync();

        await repository.Commits.WriteAsync(new StepCommitRequest
        {
            Directory = repository.Path,
            Subject = "Change #31",
            Body = "## What changed\n\nThe reader now buffers.\n\n# Assumptions: none",
            Trailers = [new("Outcome", "succeeded")],
        });

        var message = await repository.MessageOfHeadAsync();

        Assert.Contains("## What changed", message);
        Assert.Contains("# Assumptions: none", message);
    }

    [NeedsGitFact]
    public async Task Commits_a_step_that_changed_nothing()
    {
        // The step that only thinks still has to leave something behind: its plan lives in the
        // commit message, and without a commit it would survive only in output nobody keeps.
        using var repository = await TempRepository.NewAsync();

        await repository.Commits.WriteAsync(new StepCommitRequest
        {
            Directory = repository.Path,
            Subject = "Plan #31",
            Body = "A plan and nothing else.",
            StageEverything = false,
        });

        Assert.Equal(2, await repository.CommitCountAsync());
    }

    [NeedsGitFact]
    public async Task Leaves_the_working_copy_alone_when_it_is_told_not_to_stage()
    {
        // Understand is told not to edit. If it swept up files anyway, the fact that it disobeyed
        // would vanish into the next step's commit.
        using var repository = await TempRepository.NewAsync();

        await repository.WriteAsync("stray.txt", "the agent should not have written this");

        await repository.Commits.WriteAsync(new StepCommitRequest
        {
            Directory = repository.Path,
            Subject = "Plan #31",
            Body = "A plan.",
            StageEverything = false,
        });

        Assert.True(await repository.Commits.AnythingChangedAsync(repository.Path));
    }

    [NeedsGitFact]
    public async Task Includes_the_working_copy_when_it_is_told_to_stage()
    {
        using var repository = await TempRepository.NewAsync();

        var before = await repository.Commits.HeadAsync(repository.Path);

        await repository.WriteAsync("src/added.cs", "one\ntwo\nthree\n");

        var after = await repository.Commits.WriteAsync(new StepCommitRequest
        {
            Directory = repository.Path,
            Subject = "Change #31",
            Body = "Added a file.",
            StageEverything = true,
        });

        Assert.False(await repository.Commits.AnythingChangedAsync(repository.Path));

        var size = await repository.Commits.MeasureAsync(repository.Path, before, after);

        Assert.Equal(1, size.Files);
        Assert.Equal(3, size.Added);
        Assert.Equal(0, size.Removed);
    }

    [NeedsGitFact]
    public async Task Measures_a_change_the_way_a_person_would_describe_it()
    {
        using var repository = await TempRepository.NewAsync();

        var before = await repository.Commits.HeadAsync(repository.Path);

        await repository.WriteAsync("README.md", "start\nand more\n");
        await repository.WriteAsync("second.txt", "one\n");

        var after = await repository.Commits.WriteAsync(new StepCommitRequest
        {
            Directory = repository.Path,
            Subject = "Change #31",
            StageEverything = true,
        });

        var size = await repository.Commits.MeasureAsync(repository.Path, before, after);

        Assert.Equal(2, size.Files);
        Assert.Contains("2 files", size.Describe());
    }

    [NeedsGitFact]
    public async Task Pushing_with_no_remote_reports_failure_rather_than_throwing()
    {
        // A run's working copy always has a remote in production, but the push method must never
        // assume that: a step that otherwise succeeded must not crash because the network is the
        // one thing that did not cooperate.
        using var repository = await TempRepository.NewAsync();

        var pushed = await repository.Commits.PushAsync(repository.Path, "main");

        Assert.False(pushed);
    }

    [NeedsGitFact]
    public async Task A_change_only_under_the_bookkeeping_folder_is_not_a_change_the_run_made()
    {
        // The run writes its own record into the working copy and commits it on purpose. Without
        // the path filter, a run whose agent changed nothing would look as though it had changed
        // one file, and would open a pointless pull request rather than saying it changed nothing.
        using var repository = await TempRepository.NewAsync();

        await repository.WriteAsync(".kncode/runs/a3f21b9c.md", "# Run a3f21b9c\n");

        Assert.False(await repository.Commits.AnythingChangedAsync(repository.Path));
    }

    [NeedsGitFact]
    public async Task A_commit_that_only_touched_the_bookkeeping_folder_measures_as_nothing()
    {
        // The same rule asked the other way round, because the landing step decides whether to
        // open a pull request from this answer rather than from the one above.
        using var repository = await TempRepository.NewAsync();

        var before = await repository.Commits.HeadAsync(repository.Path);

        await repository.WriteAsync(".kncode/runs/a3f21b9c.md", "# Run a3f21b9c\n");

        var after = await repository.Commits.WriteAsync(new StepCommitRequest
        {
            Directory = repository.Path,
            Subject = "Plan #31",
            StageEverything = true,
        });

        var size = await repository.Commits.MeasureAsync(repository.Path, before, after);

        Assert.True(size.IsNothing);
        Assert.Equal("no files", size.Describe());
    }

    [NeedsGitFact]
    public async Task Commits_a_named_path_even_when_it_was_told_not_to_stage_anything()
    {
        // The step that is only supposed to have thought still has to carry the run's record
        // forward, and that record cannot ride on the flag which exists to stop such a step
        // committing files. Everything else it finds must still be left where it is.
        using var repository = await TempRepository.NewAsync();

        await repository.WriteAsync(".kncode/runs/a3f21b9c.md", "# Run a3f21b9c\n");
        await repository.WriteAsync("stray.txt", "the agent should not have written this");

        await repository.Commits.WriteAsync(new StepCommitRequest
        {
            Directory = repository.Path,
            Subject = "Plan #31",
            Body = "A plan.",
            StageEverything = false,
            AlsoStage = [".kncode/runs/a3f21b9c.md"],
        });

        var committed = await repository.Git.RunAsync(
            repository.Path, ["show", "--name-only", "--format=", "HEAD"]);

        Assert.Contains(".kncode/runs/a3f21b9c.md", committed.StandardOutput);
        Assert.DoesNotContain("stray.txt", committed.StandardOutput);
    }

    [NeedsGitFact]
    public async Task A_named_path_that_is_not_there_is_a_warning_rather_than_a_lost_commit()
    {
        // A path named here is something carried alongside the step rather than the step's own
        // work. Whatever was going to write it may have failed quietly, and git refuses a pathspec
        // matching nothing — which without this would take the record of the step down with it.
        using var repository = await TempRepository.NewAsync();
        var log = new RecordingLogger<StepCommits>();
        var commits = new StepCommits(repository.Git, log);

        await commits.WriteAsync(new StepCommitRequest
        {
            Directory = repository.Path,
            Subject = "Plan #31",
            Body = "A plan.",
            AlsoStage = [".kncode/runs/never-written.md"],
        });

        Assert.Equal(2, await repository.CommitCountAsync());
        Assert.Contains(log.Entries, entry => entry.Level == LogLevel.Warning);
    }

    [NeedsGitFact]
    public async Task Knows_when_nothing_in_the_working_copy_has_moved()
    {
        // Only the working copy can answer "did this run change anything": whether a model edits
        // through the shell or through the file tools is the model's own habit, so the agent's
        // own account of itself cannot be trusted for this.
        using var repository = await TempRepository.NewAsync();

        Assert.False(await repository.Commits.AnythingChangedAsync(repository.Path));

        await repository.WriteAsync("untracked.txt", "git has never heard of this file");

        Assert.True(await repository.Commits.AnythingChangedAsync(repository.Path));
    }
}
