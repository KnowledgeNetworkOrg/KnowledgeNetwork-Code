using KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Runs.BranchRecord;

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

        The agent claude is working this card inside an isolated copy of the repository.
        This file is written by the tool, never by the agent, and is rebuilt in full before every
        step's commit. It is removed when the pull request is opened, so it never reaches `main`.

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
    public async Task WriteAsync_FiveSteps_RendersExpectedPage()
    {
        using var folder = new TempFolder();

        await New().WriteAsync(FiveSteps(), folder.Path);

        (await ReadAsync(folder, "7a3f2b91")).ReplaceLineEndings("\n").ShouldBe(Expected.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void PathOf_Always_NamedAfterRunId()
    {
        // Named after the run, so two runs can never collide.
        // The path is handed straight to git as a pathspec by the step runner, so it is spelled
        // the way git spells one: relative to the working copy, and forward-slashed.
        New().PathOf(FiveSteps()).ShouldBe(".kncode/runs/7a3f2b91.md");
    }

    [Fact]
    public void RunsFolder_RecordPath_SitsUnderIt()
    {
        New().PathOf(FiveSteps()).ShouldStartWith($"{RunRecordFile.RunsFolder}/");
    }

    [Fact]
    public void RunsFolder_StepFolder_SitsUnderIt()
    {
        StepFiles.FolderOf(FiveSteps()).ShouldStartWith($"{RunRecordFile.RunsFolder}/");
    }

    [Fact]
    public async Task WriteAsync_RepeatedStepName_RendersBoth()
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

        page.ShouldContain("### 2. check — agent — succeeded", Case.Sensitive);
        page.ShouldContain("### 3. check — agent — running", Case.Sensitive);
    }

    [Fact]
    public async Task WriteAsync_CheckAskedForAFix_SaysFixRequested()
    {
        // The state's name is two words, and the page spells it as two.
        using var folder = new TempFolder();

        var run = FiveSteps() with
        {
            Steps =
            [
                Step(RunStepKind.Prepare, "prepare", RunPerformer.Tool, RunStepState.Succeeded),
                Step(RunStepKind.Check, "check", RunPerformer.Agent, RunStepState.FixRequested),
                Step(RunStepKind.Edit, "fix", RunPerformer.Agent, RunStepState.Running),
                Step(RunStepKind.Land, "land", RunPerformer.Tool, RunStepState.Waiting),
            ],
        };

        await New().WriteAsync(run, folder.Path);

        var page = await ReadAsync(folder, "7a3f2b91");

        page.ShouldContain("### 2. check — agent — fix requested", Case.Sensitive);
        page.ShouldContain("### 4. land — tool — waiting", Case.Sensitive);
    }

    [Theory]
    [InlineData(RunStepState.Failed, "failed")]
    [InlineData(RunStepState.Interrupted, "interrupted")]
    [InlineData(RunStepState.Cancelled, "cancelled")]
    public async Task WriteAsync_RunEnded_SaysTheWaitingStepsWereSkipped(RunStepState ending, string word)
    {
        // Nothing stores a skipped step: a waiting step of a run that has ended is drawn as one.
        using var folder = new TempFolder();

        var run = FiveSteps() with
        {
            Steps =
            [
                Step(RunStepKind.Prepare, "prepare", RunPerformer.Tool, RunStepState.Succeeded),
                Step(RunStepKind.Edit, "change", RunPerformer.Agent, ending),
                Step(RunStepKind.Check, "check", RunPerformer.Agent, RunStepState.Waiting),
                Step(RunStepKind.Land, "land", RunPerformer.Tool, RunStepState.Waiting),
            ],
        };

        await New().WriteAsync(run, folder.Path);

        var page = await ReadAsync(folder, "7a3f2b91");

        page.ShouldContain($"### 2. change — agent — {word}", Case.Sensitive);
        page.ShouldContain("### 3. check — agent — skipped", Case.Sensitive);
        page.ShouldContain("### 4. land — tool — skipped", Case.Sensitive);
    }

    [Fact]
    public async Task WriteAsync_OneStepNamesAnotherAgent_NamesEachStep()
    {
        // The run's steps disagree about which agent performed them, so the opening line names every
        // agent, and each agent step carries its own. This is the detail behind the board's "mixed".
        using var folder = new TempFolder();

        var run = FiveSteps() with
        {
            Steps = [.. FiveSteps().Steps.Select((step, index) =>
                index == 2 ? step with { Agent = "opencode" } : step)],
        };

        await New().WriteAsync(run, folder.Path);

        var page = await ReadAsync(folder, "7a3f2b91");

        page.ShouldContain("The agents claude and opencode are working this card", Case.Sensitive);
        page.ShouldContain("### 2. understand — agent (claude) — succeeded", Case.Sensitive);
        page.ShouldContain("### 3. change — agent (opencode) — running", Case.Sensitive);
        page.ShouldContain("### 4. check — agent (claude) — waiting", Case.Sensitive);
    }

    [Fact]
    public async Task WriteAsync_PerStepAgentAbsent_UsesRunDefaultAgent()
    {
        // Every step stored before #113 has no agent of its own, which means the run's default
        // rather than "unknown". Naming the default is what keeps an old run as readable as a new.
        using var folder = new TempFolder();

        var run = FiveSteps() with { Agent = "opencode" };

        await New().WriteAsync(run, folder.Path);

        (await ReadAsync(folder, "7a3f2b91")).ShouldContain("The agent opencode is working this card", Case.Sensitive);
    }

    [Fact]
    public async Task WriteAsync_StepRanWith_WritesProgramModelAndEffort()
    {
        // What the step actually ran with gets a line of its own, so the heading stays short and a
        // step not yet run says nothing it does not know.
        using var folder = new TempFolder();

        var ran = new StepRanWith { Program = "claude-code 2.1.269", Model = "claude-sonnet-5", Effort = "xhigh" };

        var run = FiveSteps() with
        {
            Steps = [.. FiveSteps().Steps.Select((step, index) => index == 1 ? step with { RanWith = ran } : step)],
        };

        await New().WriteAsync(run, folder.Path);

        var page = await ReadAsync(folder, "7a3f2b91");

        page.ShouldContain("### 2. understand — agent — succeeded", Case.Sensitive);
        page.ShouldContain("Ran with claude-code 2.1.269 · claude-sonnet-5 · effort xhigh.", Case.Sensitive);
        page.Split("Ran with").Skip(1).ShouldHaveSingleItem();
    }

    [Fact]
    public async Task WriteAsync_PrepareNotSucceeded_OmitsWhereCutFrom()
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

        (await ReadAsync(folder, "7a3f2b91")).ShouldNotContain("Cut from", Case.Sensitive);

        // The same run with prepare finished does name it, so the absence above is the rule and
        // not simply a missing value.
        await New().WriteAsync(FiveSteps(), folder.Path);

        (await ReadAsync(folder, "7a3f2b91")).ShouldContain("| Cut from | main at f6eba0c |", Case.Sensitive);
    }

    [Fact]
    public async Task WriteAsync_FileExists_ReplacesIt()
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

        page.ShouldNotContain("scribbled", Case.Sensitive);
        Occurrences(page, "# Run 7a3f2b91").ShouldBe(1);
    }

    [Fact]
    public async Task WriteAsync_FolderUnwritable_LogsWarning()
    {
        // A file sitting where the folder needs to go, which is the portable way to make a write
        // impossible. A run must never fail because a bookkeeping file could not be written.
        using var folder = new TempFolder();
        var log = new RecordingLogger<RunRecordFile>();

        await File.WriteAllTextAsync(Path.Combine(folder.Path, ".kncode"), "in the way");

        await new RunRecordFile(log).WriteAsync(FiveSteps(), folder.Path);

        log.Entries.ShouldContain(entry => entry.Level == LogLevel.Warning);
    }

    [Fact]
    public async Task RemoveAsync_NoRecord_DoesNothing()
    {
        using var folder = new TempFolder();

        await New().RemoveAsync(FiveSteps(), folder.Path);
    }

    [Fact]
    public async Task RemoveAsync_RecordExists_DeletesFile()
    {
        using var folder = new TempFolder();

        await New().WriteAsync(FiveSteps(), folder.Path);

        var file = Path.Combine(folder.Path, ".kncode", "runs", "7a3f2b91.md");

        File.Exists(file).ShouldBeTrue();

        await New().RemoveAsync(FiveSteps(), folder.Path);

        File.Exists(file).ShouldBeFalse();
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

    // The builder sets no state, time, commit or sentence, and the record's own layout is read back
    // by each of those, so this run part-way through is described here rather than built.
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
