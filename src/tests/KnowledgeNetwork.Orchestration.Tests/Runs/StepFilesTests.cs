using KnowledgeNetwork.Orchestration.Runs;

namespace KnowledgeNetwork.Orchestration.Tests.Runs;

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

        Assert.Equal(
            ".kncode/runs/a3f21b9c/002-plan-claude-sonnet-5-xhigh.md",
            StepFiles.PathOf(Run(), 2, step));
    }

    [Fact]
    public void PathOf_FirstStep_PadsToThreeDigits()
    {
        // The name follows the identity, so an insert in front never moves it.
        Assert.Equal(
            ".kncode/runs/a3f21b9c/001-prepare-tool.md",
            StepFiles.PathOf(Run(), 1, Step(RunStepKind.Prepare, "Prepare", RunPerformer.Tool)));
    }

    [Fact]
    public void PathOf_NameWithSpacesAndPunctuation_FoldsToSingleDashes()
    {
        var step = Step(RunStepKind.Plan, "Think it over! (twice)", RunPerformer.Agent) with
        {
            RanWith = new StepRanWith { Program = "claude-code test", Model = "claude" },
        };

        Assert.Equal(
            ".kncode/runs/a3f21b9c/002-think-it-over-twice-claude.md",
            StepFiles.PathOf(Run(), 2, step));
    }

    [Fact]
    public void PathOf_ToolStep_NamesItTool()
    {
        Assert.Equal(
            ".kncode/runs/a3f21b9c/005-land-tool.md",
            StepFiles.PathOf(Run(), 5, Step(RunStepKind.Land, "Land", RunPerformer.Tool)));
    }

    [Fact]
    public void PathOf_PersonPerformer_NamesItPerson()
    {
        // An approval step's words are written when the person answers (#145), so its caller names
        // the performer rather than reading it off a step. This is the file shape that card asks
        // for, decided here so both cards agree on it.
        Assert.Equal(
            ".kncode/runs/a3f21b9c/003-approve-person.md",
            StepFiles.PathOf(Run(), 3, "Approve", "person"));
    }

    [Fact]
    public void PathOf_ModelWithoutEffort_LeavesTheEffortOut()
    {
        var step = Step(RunStepKind.Edit, "Edit", RunPerformer.Agent) with
        {
            RanWith = new StepRanWith { Program = "opencode 1.18.31", Model = "opencode/deepseek-v4" },
        };

        Assert.Equal(
            ".kncode/runs/a3f21b9c/003-edit-opencode-deepseek-v4.md",
            StepFiles.PathOf(Run(), 3, step));
    }

    [Fact]
    public void PathOf_AgentStepWithNoRanWith_StandsInTheAgentsName()
    {
        // Nothing is invented for a model that was never recorded: the agent's own name is the
        // honest stand-in.
        Assert.Equal(
            ".kncode/runs/a3f21b9c/002-plan-opencode.md",
            StepFiles.PathOf(Run("opencode"), 2, Step(RunStepKind.Plan, "Plan", RunPerformer.Agent)));
    }

    [Fact]
    public void PathOf_AgentNameNotAllLowercase_SlugsItLikeEveryOtherPart()
    {
        // The performer part is folded where the path is assembled, so the same agent must not
        // name a different file depending on how its name was typed.
        Assert.Equal(
            ".kncode/runs/a3f21b9c/002-plan-claude.md",
            StepFiles.PathOf(Run("Claude"), 2, Step(RunStepKind.Plan, "Plan", RunPerformer.Agent)));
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
                new RunStep
                {
                    Name = "Inserted",
                    Kind = RunStepKind.Edit,
                    Performer = RunPerformer.Agent,
                    Stage = RunStage.Plan,
                },
            ]);

        var planAfterInsert = grown.Steps.Single(step => step.Id == plan.Id);

        Assert.NotEqual(run.Steps.ToList().IndexOf(plan), grown.Steps.ToList().IndexOf(planAfterInsert));
        Assert.Equal(written, StepFiles.PathOf(grown, planAfterInsert.Id, planAfterInsert));
    }

    [Fact]
    public void FolderOf_Always_SitsBesideTheRunsRecord()
    {
        Assert.Equal(".kncode/runs/a3f21b9c", StepFiles.FolderOf(Run()));
    }

    private static RunStep Step(RunStepKind kind, string name, RunPerformer performer) => new()
    {
        Kind = kind,
        Name = name,
        Performer = performer,
    };

    private static Run Run(string agent = "claude") => new()
    {
        Id = "a3f21b9c",
        Repository = "someone/some-repo",
        CardTitle = "The agent steps",
        StartedAt = DateTimeOffset.UtcNow,
        Agent = agent,
        Steps = Workflow.Default.NewSteps(),
        NextStepId = Workflow.Default.Steps.Count + 1,
    };
}
