using KnowledgeNetwork.Orchestration.Runs;

namespace KnowledgeNetwork.Orchestration.Tests;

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
    public void PathOf_PlanStepWithAModelAndEffort_NamesNumberNameAndPerformer()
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
            ".kncode/runs/a3f21b9c/02-plan-claude-sonnet-5-xhigh.md",
            StepFiles.PathOf(Run(), 1, step));
    }

    [Fact]
    public void PathOf_StepAtTheFirstPosition_PadsToTwoDigits()
    {
        // So a folder listing sorts in the order the run ran. The number matches the one the run
        // record prints.
        Assert.Equal(
            ".kncode/runs/a3f21b9c/01-prepare-tool.md",
            StepFiles.PathOf(Run(), 0, Step(RunStepKind.Prepare, "Prepare", RunPerformer.Tool)));
    }

    [Fact]
    public void PathOf_NameWithSpacesAndPunctuation_FoldsToSingleDashes()
    {
        var step = Step(RunStepKind.Plan, "Think it over! (twice)", RunPerformer.Agent) with
        {
            RanWith = new StepRanWith { Program = "claude-code test", Model = "claude" },
        };

        Assert.Equal(
            ".kncode/runs/a3f21b9c/02-think-it-over-twice-claude.md",
            StepFiles.PathOf(Run(), 1, step));
    }

    [Fact]
    public void PathOf_ToolStep_NamesItTool()
    {
        Assert.Equal(
            ".kncode/runs/a3f21b9c/05-land-tool.md",
            StepFiles.PathOf(Run(), 4, Step(RunStepKind.Land, "Land", RunPerformer.Tool)));
    }

    [Fact]
    public void PathOf_PersonPerformer_NamesItPerson()
    {
        // An approval step's words are written when the person answers (#145), so its caller names
        // the performer rather than reading it off a step. This is the file shape that card asks
        // for, decided here so both cards agree on it.
        Assert.Equal(
            ".kncode/runs/a3f21b9c/03-approve-person.md",
            StepFiles.PathOf(Run(), 2, "Approve", "person"));
    }

    [Fact]
    public void PathOf_ModelWithoutEffort_LeavesTheEffortOut()
    {
        var step = Step(RunStepKind.Edit, "Edit", RunPerformer.Agent) with
        {
            RanWith = new StepRanWith { Program = "opencode 1.18.31", Model = "opencode/deepseek-v4" },
        };

        Assert.Equal(
            ".kncode/runs/a3f21b9c/03-edit-opencode-deepseek-v4.md",
            StepFiles.PathOf(Run(), 2, step));
    }

    [Fact]
    public void PathOf_AgentStepWithNoRanWith_StandsInTheAgentsName()
    {
        // Nothing is invented for a model that was never recorded: the agent's own name is the
        // honest stand-in.
        Assert.Equal(
            ".kncode/runs/a3f21b9c/02-plan-opencode.md",
            StepFiles.PathOf(Run("opencode"), 1, Step(RunStepKind.Plan, "Plan", RunPerformer.Agent)));
    }

    [Fact]
    public void PathOf_AgentNameNotAllLowercase_SlugsItLikeEveryOtherPart()
    {
        // The performer part is folded where the path is assembled, so the same agent must not
        // name a different file depending on how its name was typed.
        Assert.Equal(
            ".kncode/runs/a3f21b9c/02-plan-claude.md",
            StepFiles.PathOf(Run("Claude"), 1, Step(RunStepKind.Plan, "Plan", RunPerformer.Agent)));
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
    };
}
