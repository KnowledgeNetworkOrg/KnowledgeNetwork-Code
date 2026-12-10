using KnowledgeNetworkCode.Orchestration.Git;
using KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using NSubstitute;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Runs.BranchRecord;

/// <summary>
/// What a step's file is called inside a working copy.
/// </summary>
/// <remarks>
/// The name is the only handle a later step has on an earlier one's words, so both ends computing
/// it the same way is the whole contract. The folder listing is never the source.
/// </remarks>
public sealed class StepFilesTests
{
    [Fact]
    public void PathOf_PlanStepWithAModelAndEffort_NamesIdentityNameAndPerformer()
    {
        var step = Step(RunStepKind.Plan, "Plan", RunPerformer.Agent) with
        {
            RanWith = new StepRanWith
            {
                Program = "claude-code 2.1.269",
                Model = "claude-sonnet-5",
                Effort = "xhigh",
            },
        };

        StepFiles.PathOf(Run(), 2, step).ShouldBe(".kncode/runs/a3f21b9c/002-plan-claude-sonnet-5-xhigh.md");
    }

    [Fact]
    public void PathOf_FirstStep_PadsToThreeDigits()
    {
        // The name follows the identity, so an insert in front never moves it.
        StepFiles.PathOf(Run(), 1, Step(RunStepKind.Prepare, "Prepare", RunPerformer.Tool)).ShouldBe(".kncode/runs/a3f21b9c/001-prepare-tool.md");
    }

    [Fact]
    public void PathOf_NameWithSpacesAndPunctuation_FoldsToSingleDashes()
    {
        var step = Step(RunStepKind.Plan, "Think it over! (twice)", RunPerformer.Agent) with
        {
            RanWith = new StepRanWith { Program = "claude-code test", Model = "claude" },
        };

        StepFiles.PathOf(Run(), 2, step).ShouldBe(".kncode/runs/a3f21b9c/002-think-it-over-twice-claude.md");
    }

    [Fact]
    public void PathOf_ToolStep_NamesItTool()
    {
        StepFiles.PathOf(Run(), 5, Step(RunStepKind.Land, "Land", RunPerformer.Tool)).ShouldBe(".kncode/runs/a3f21b9c/005-land-tool.md");
    }

    [Fact]
    public void PathOf_PersonPerformer_NamesItPerson()
    {
        // An approval step's words are written when the person answers (#145), so its caller names
        // the performer rather than reading it off a step. This is the file shape that card asks
        // for, decided here so both cards agree on it.
        StepFiles.PathOf(Run(), 3, "Approve", "person").ShouldBe(".kncode/runs/a3f21b9c/003-approve-person.md");
    }

    [Fact]
    public void PathOf_ModelWithoutEffort_LeavesTheEffortOut()
    {
        var step = Step(RunStepKind.Edit, "Edit", RunPerformer.Agent) with
        {
            RanWith = new StepRanWith { Program = "opencode 1.18.31", Model = "opencode/deepseek-v4" },
        };

        StepFiles.PathOf(Run(), 3, step).ShouldBe(".kncode/runs/a3f21b9c/003-edit-opencode-deepseek-v4.md");
    }

    [Fact]
    public void PathOf_AgentStepWithNoRanWith_StandsInTheAgentsName()
    {
        // Nothing is invented for a model that was never recorded: the agent's own name is the
        // honest stand-in.
        StepFiles.PathOf(Run("opencode"), 2, Step(RunStepKind.Plan, "Plan", RunPerformer.Agent)).ShouldBe(".kncode/runs/a3f21b9c/002-plan-opencode.md");
    }

    [Fact]
    public void PathOf_AgentNameNotAllLowercase_SlugsItLikeEveryOtherPart()
    {
        // The performer part is folded where the path is assembled, so the same agent must not
        // name a different file depending on how its name was typed.
        StepFiles.PathOf(Run("Claude"), 2, Step(RunStepKind.Plan, "Plan", RunPerformer.Agent)).ShouldBe(".kncode/runs/a3f21b9c/002-plan-claude.md");
    }

    [Fact]
    public void PathOf_InsertingAStepInFront_KeepsTheEarlierStepsName()
    {
        // A loop inserts its steps after a decision, which can be in front of a step whose file was
        // already written. The name follows the step's identity, so the reader computes the name the
        // writer used however far the step has moved.
        var run = Run();
        var plan = run.Steps.Single(step => step.Kind == RunStepKind.Plan);
        var written = StepFiles.PathOf(run, plan.Id, plan);

        var grown = run.InsertingAfter(
            0,
            RunStage.Plan,
            [
                StepBuilder.Edit().Named("Inserted").InStage(RunStage.Plan).Build(),
            ]);

        var planAfterInsert = grown.Steps.Single(step => step.Id == plan.Id);

        grown.Steps.ToList().IndexOf(planAfterInsert).ShouldNotBe(run.Steps.ToList().IndexOf(plan));
        StepFiles.PathOf(grown, planAfterInsert.Id, planAfterInsert).ShouldBe(written);
    }

    [Fact]
    public void FolderOf_Always_SitsBesideTheRunsRecord()
    {
        StepFiles.FolderOf(Run()).ShouldBe(".kncode/runs/a3f21b9c");
    }

    [Fact]
    public void WithoutFindings_WordsMentionTheMarkerWithoutASection_KeepsThemWhole()
    {
        const string words =
            "1. Fixed the naming.\n\nAssumptions: the block sits between <!-- kncode-findings and -->.";

        StepFiles.WithoutFindings(words).ShouldBe(words);
    }

    [Fact]
    public void WithoutFindings_AfterWithFindings_GivesBackTheOriginalWords()
    {
        const string words = "1. Fixed the naming.\n\nAssumptions: nothing.";
        var findings = new StepFindings
        {
            Reports =
            [
                new FindingReport
                {
                    Id = "R1-1",
                    Bucket = FindingBucket.MustFix,
                    What = "The name is wrong.",
                    File = "src/backend/Foo.cs",
                    Line = 12,
                    Breaks = "The card's naming rule.",
                },
            ],
            Answers =
            [
                new FindingAnswer
                {
                    Id = "R1-1",
                    Answer = FindingAnswerKind.Fixed,
                    Because = "Renamed it.",
                },
            ],
        };

        var written = StepFiles.WithFindings(words, findings);

        StepFiles.WithoutFindings(written).ShouldBe(words);
    }

    [Fact]
    public async Task WriteAsync_FolderMissing_MakesItAndWritesTheText()
    {
        using var folder = new TempFolder();
        var path = ".kncode/runs/a3f21b9c/002-plan-claude.md";

        await StepFiles.WriteAsync(folder.Path, path, "1. Read the card.", CancellationToken.None);

        var written = Path.Combine(folder.Path, ".kncode", "runs", "a3f21b9c", "002-plan-claude.md");

        (await File.ReadAllTextAsync(written)).ShouldBe("1. Read the card.");
    }

    [Fact]
    public async Task WriteAsync_FolderStandsWhereTheFileGoes_ThrowsADiskError()
    {
        // A folder standing where the file goes is the portable way to make a write fail. The write
        // does not catch it — what a failed write means differs by caller — so it reaches here.
        using var folder = new TempFolder();
        var path = ".kncode/runs/a3f21b9c/002-plan-claude.md";

        Directory.CreateDirectory(Path.Combine(
            folder.Path, ".kncode", "runs", "a3f21b9c", "002-plan-claude.md"));

        var thrown = await Should.ThrowAsync<Exception>(
            () => StepFiles.WriteAsync(folder.Path, path, "1. Read the card.", CancellationToken.None));

        DiskErrors.Includes(thrown).ShouldBeTrue();
    }

    [Fact]
    public async Task ReadWordsAsync_StepWithNoCommit_GivesNothingAndAsksNoGit()
    {
        var commits = Substitute.For<IStepCommits>();
        var run = RunBuilder.Usual().Build();
        var step = run.Steps[0];

        var words = await StepFiles.ReadWordsAsync(
            commits, "a-folder", run, step, CancellationToken.None);

        words.ShouldBeEmpty();
        await commits.DidNotReceive().FileAsync(
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ReadWordsAsync_FileChangedOnDiskAfterTheCommit_GivesTheSealedWords()
    {
        using var folder = new TempFolder();
        var commits = new InMemoryStepCommits();
        commits.Start(folder.Path);
        var run = RunBuilder
            .WithSteps(StepBuilder.Prepare(), StepBuilder.Plan())
            .InDirectory(folder.Path)
            .Build();

        var commit = await commits.SealWordsAsync(run, 1, "The sealed plan.");
        run = run.Recording(1, commit, null);
        var step = run.Steps[1];
        var written = Path.Combine(
            folder.Path,
            StepFiles.PathOf(run, step.Id, step).Replace('/', Path.DirectorySeparatorChar));
        await File.WriteAllTextAsync(written, "Changed after the commit.");

        var words = await StepFiles.ReadWordsAsync(
            commits, folder.Path, run, step, CancellationToken.None);

        words.ShouldBe("The sealed plan.");
    }

    [Fact]
    public async Task ReadWordsAsync_WordsEndWithPressedFindings_LeavesTheFindingsOut()
    {
        using var folder = new TempFolder();
        var commits = new InMemoryStepCommits();
        commits.Start(folder.Path);
        var run = RunBuilder
            .WithSteps(StepBuilder.Prepare(), StepBuilder.Plan())
            .InDirectory(folder.Path)
            .Build();
        var findings = new StepFindings
        {
            Reports =
            [
                new FindingReport
                {
                    Id = "R1-1",
                    Bucket = FindingBucket.MustFix,
                    What = "The name is wrong.",
                },
            ],
        };
        const string words = "The plan, before its findings.";

        var commit = await commits.SealWordsAsync(run, 1, StepFiles.WithFindings(words, findings));
        run = run.Recording(1, commit, null);

        var read = await StepFiles.ReadWordsAsync(
            commits, folder.Path, run, run.Steps[1], CancellationToken.None);

        read.ShouldBe(words);
    }

    [Fact]
    public async Task ReadWordsAsync_GitCannotBeRun_Throws()
    {
        using var folder = new TempFolder();
        var run = RunBuilder
            .WithSteps(StepBuilder.Prepare(), StepBuilder.Plan())
            .InDirectory(folder.Path)
            .Build();
        run = run.Recording(1, "abc123", null);
        var commits = Substitute.For<IStepCommits>();
        var failure = new GitCommandException(
            "git failed", GitFailure.CouldNotRunGit, 128, "fatal: git could not run");
        commits.FileAsync(
                folder.Path,
                "abc123",
                Arg.Any<string>(),
                Arg.Any<CancellationToken>())
            .Returns<Task<string>>(_ => Task.FromException<string>(failure));

        var thrown = await Should.ThrowAsync<GitCommandException>(
            () => StepFiles.ReadWordsAsync(
                commits, folder.Path, run, run.Steps[1], CancellationToken.None));

        thrown.ShouldBe(failure);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("gone")]
    public void WorkingCopyOf_NoDirectoryOrFolderGone_GivesNull(string? directory)
    {
        using var folder = new TempFolder();
        var run = RunBuilder
            .Usual()
            .InDirectory(directory == "gone" ? Path.Combine(folder.Path, "gone") : directory)
            .Build();

        StepFiles.WorkingCopyOf(run).ShouldBeNull();
    }

    [Fact]
    public void WorkingCopyOf_FolderOnDisk_GivesIt()
    {
        using var folder = new TempFolder();
        var run = RunBuilder.Usual().InDirectory(folder.Path).Build();

        StepFiles.WorkingCopyOf(run).ShouldBe(folder.Path);
    }

    private static RunStep Step(RunStepKind kind, string name, RunPerformer performer) =>
        StepBuilder.Of(kind).Named(name).Build() with { Performer = performer };

    private static Run Run(string agent = "claude") =>
        RunBuilder.Usual().ByAgent(agent).Build();
}
