using KnowledgeNetwork.Orchestration.Runs;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace KnowledgeNetwork.Orchestration.Tests;

/// <summary>A throwaway folder standing in for a run's working copy.</summary>
internal sealed class TempFolder : IDisposable
{
    public TempFolder() => Path = System.IO.Directory.CreateTempSubdirectory("kn-record-").FullName;

    public string Path { get; }

    public void Dispose()
    {
        try
        {
            System.IO.Directory.Delete(Path, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DirectoryNotFoundException)
        {
        }
    }
}

/// <summary>
/// The page a run writes about itself into its own working copy.
/// </summary>
/// <remarks>
/// It is a rendering and nothing reads it back, so the only thing worth asserting is what it
/// actually says. The first test therefore checks the whole page against the text the card
/// specifying this decided, character for character, rather than sampling a few phrases out of it.
/// </remarks>
public sealed class RunRecordFileTests
{
    /// <summary>
    /// The page a run in the middle of its third step produces, exactly as decided.
    /// </summary>
    /// <remarks>
    /// Line endings are normalised on both sides before comparing. The renderer always writes
    /// newlines, while this literal carries whatever endings the checkout of this source file
    /// happens to have, which differs between machines and is nothing to do with what is being
    /// tested.
    /// </remarks>
    private const string Expected = """
        # Run 7a3f2b91

        A coding agent is working this card inside an isolated copy of the repository. This file is
        written by the tool, never by the agent, and is rebuilt in full before every step's commit.
        It is removed when the pull request is opened, so it never reaches `main`.

        | | |
        | --- | --- |
        | Card | KnowledgeNetworkOrg/KnowledgeNetwork-Code#42 — Add board write-back |
        | Branch | run/7a3f2b91 |
        | Cut from | main at f6eba0c |
        | Started | 2026-09-17 14:02 UTC |

        ## Steps

        ### 1. prepare — tool — succeeded

        14:02–14:02 UTC (0.8s). Commit `f6eba0c`.
        Made the working copy and cut the branch.

        ### 2. understand — agent — succeeded

        14:02–14:06 UTC (243.1s). Commit `a1b2c3d`.
        Read the card and the three files it names, and wrote down what it intends to change.

        ### 3. change — agent — running

        Started 14:06 UTC.

        ### 4. check — agent — waiting

        ### 5. land — tool — waiting

        """;

    [Fact]
    public async Task Renders_every_step_in_order_with_times_only_where_there_are_times()
    {
        using var folder = new TempFolder();

        await New().WriteAsync(FiveSteps(), folder.Path);

        Assert.Equal(
            Expected.ReplaceLineEndings("\n"),
            (await ReadAsync(folder, "7a3f2b91")).ReplaceLineEndings("\n"));
    }

    [Fact]
    public void Names_the_file_after_the_run_so_two_runs_can_never_collide()
    {
        // The path is handed straight to git as a pathspec by the step runner, so it is spelled
        // the way git spells one: relative to the working copy, and forward-slashed.
        Assert.Equal(".kncode/runs/7a3f2b91.md", New().PathOf(FiveSteps()));
    }

    [Fact]
    public async Task Renders_both_steps_of_a_repeated_name_because_names_are_not_unique()
    {
        // A run carries any number of steps in any order, including two with the same name. The
        // position is what tells them apart, which is why the heading is numbered.
        using var folder = new TempFolder();

        var run = FiveSteps() with
        {
            Steps =
            [
                Step(RunStepKind.Prepare, "prepare", RunPerformer.Tool, RunStepState.Succeeded),
                Step(RunStepKind.Check, "check", RunPerformer.Agent, RunStepState.Succeeded),
                Step(RunStepKind.Check, "check", RunPerformer.Agent, RunStepState.Running),
                Step(RunStepKind.Land, "land", RunPerformer.Tool, RunStepState.Waiting),
            ],
        };

        await New().WriteAsync(run, folder.Path);

        var page = await ReadAsync(folder, "7a3f2b91");

        Assert.Contains("### 2. check — agent — succeeded", page);
        Assert.Contains("### 3. check — agent — running", page);
    }

    [Fact]
    public async Task Leaves_out_where_the_run_was_cut_from_until_prepare_has_actually_succeeded()
    {
        // Keyed on the step having succeeded, not on the two fields being filled in. Until the
        // working copy exists there is no branch it was cut from, and a row saying so invents one.
        using var folder = new TempFolder();

        var unprepared = FiveSteps() with
        {
            Steps = [.. FiveSteps().Steps.Select((step, index) =>
                index == 0 ? step with { State = RunStepState.Running } : step)],
        };

        await New().WriteAsync(unprepared, folder.Path);

        Assert.DoesNotContain("Cut from", await ReadAsync(folder, "7a3f2b91"));

        // The same run with prepare finished does name it, so the absence above is the rule and
        // not simply a missing value.
        await New().WriteAsync(FiveSteps(), folder.Path);

        Assert.Contains("| Cut from | main at f6eba0c |", await ReadAsync(folder, "7a3f2b91"));
    }

    [Fact]
    public async Task Replaces_what_was_there_rather_than_adding_to_it()
    {
        // The agent works in this same folder and may edit or delete the file. Rebuilding it whole
        // every time is what makes that harmless: it repairs itself at the very next step.
        using var folder = new TempFolder();

        System.IO.Directory.CreateDirectory(Path.Combine(folder.Path, ".kncode", "runs"));

        await File.WriteAllTextAsync(
            Path.Combine(folder.Path, ".kncode", "runs", "7a3f2b91.md"),
            "the agent scribbled over this\n");

        await New().WriteAsync(FiveSteps(), folder.Path);
        await New().WriteAsync(FiveSteps(), folder.Path);

        var page = await ReadAsync(folder, "7a3f2b91");

        Assert.DoesNotContain("scribbled", page);
        Assert.Equal(1, Occurrences(page, "# Run 7a3f2b91"));
    }

    [Fact]
    public async Task A_folder_that_cannot_be_written_to_is_a_warning_and_not_a_failed_run()
    {
        // A file sitting where the folder needs to go, which is the portable way to make a write
        // impossible. A run must never fail because a bookkeeping file could not be written.
        using var folder = new TempFolder();
        var log = new RecordingLogger<RunRecordFile>();

        await File.WriteAllTextAsync(Path.Combine(folder.Path, ".kncode"), "in the way");

        await new RunRecordFile(log).WriteAsync(FiveSteps(), folder.Path);

        Assert.Contains(log.Entries, entry => entry.Level == LogLevel.Warning);
    }

    [Fact]
    public async Task Removing_a_record_that_was_never_written_says_nothing_and_throws_nothing()
    {
        using var folder = new TempFolder();

        await New().RemoveAsync(FiveSteps(), folder.Path);
    }

    [Fact]
    public async Task Removing_a_record_takes_the_file_away()
    {
        using var folder = new TempFolder();

        await New().WriteAsync(FiveSteps(), folder.Path);

        var file = Path.Combine(folder.Path, ".kncode", "runs", "7a3f2b91.md");

        Assert.True(File.Exists(file));

        await New().RemoveAsync(FiveSteps(), folder.Path);

        Assert.False(File.Exists(file));
    }

    private static RunRecordFile New() => new(NullLogger<RunRecordFile>.Instance);

    private static Task<string> ReadAsync(TempFolder folder, string runId) =>
        File.ReadAllTextAsync(Path.Combine(folder.Path, ".kncode", "runs", $"{runId}.md"));

    private static int Occurrences(string text, string looking) =>
        text.Split(looking).Length - 1;

    /// <summary>
    /// The run behind the example the card decided: prepared, planned, and part way through its
    /// third step, with two steps not yet reached.
    /// </summary>
    private static Run FiveSteps()
    {
        var started = new DateTimeOffset(2026, 9, 17, 14, 2, 0, TimeSpan.Zero);
        var prepared = started.AddMilliseconds(800);
        var planned = new DateTimeOffset(2026, 9, 17, 14, 6, 3, 900, TimeSpan.Zero);

        return new Run
        {
            Id = "7a3f2b91",
            Repository = "KnowledgeNetworkOrg/KnowledgeNetwork-Code",
            CardNumber = 42,
            CardTitle = "Add board write-back",
            StartedAt = started,
            Branch = "run/7a3f2b91",
            BaseBranch = "main",
            BaseCommit = "f6eba0c9d1e2f3a4b5c6d7e8f9a0b1c2d3e4f5a6",
            Steps =
            [
                Step(
                    RunStepKind.Prepare, "prepare", RunPerformer.Tool, RunStepState.Succeeded,
                    started, prepared, "f6eba0c9d1e2f3a4", "Made the working copy and cut the branch."),
                Step(
                    RunStepKind.Plan, "understand", RunPerformer.Agent, RunStepState.Succeeded,
                    prepared, planned, "a1b2c3d4e5f6a7b8",
                    "Read the card and the three files it names, and wrote down what it intends to change."),
                Step(RunStepKind.Edit, "change", RunPerformer.Agent, RunStepState.Running, planned),
                Step(RunStepKind.Check, "check", RunPerformer.Agent, RunStepState.Waiting),
                Step(RunStepKind.Land, "land", RunPerformer.Tool, RunStepState.Waiting),
            ],
        };
    }

    private static RunStep Step(
        RunStepKind kind,
        string name,
        RunPerformer performer,
        RunStepState state,
        DateTimeOffset? started = null,
        DateTimeOffset? finished = null,
        string? commit = null,
        string? detail = null) => new()
    {
        Name = name,
        Kind = kind,
        Performer = performer,
        State = state,
        StartedAt = started,
        FinishedAt = finished,
        Commit = commit,
        Detail = detail,
    };
}
