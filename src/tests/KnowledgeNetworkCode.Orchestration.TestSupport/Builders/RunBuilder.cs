using KnowledgeNetworkCode.Orchestration.Runs.RunModel;

namespace KnowledgeNetworkCode.Orchestration.TestSupport.Builders;

/// <summary>
/// A run that has not started: the usual one, with only what a test names changed.
/// </summary>
/// <remarks>
/// Its steps are all waiting and it sets no state. A run part-way through is this run marked by
/// <see cref="DescribedRuns"/>, and stored by <see cref="StoredRuns.AddWithMoves"/>.
/// </remarks>
internal sealed class RunBuilder
{
    private string id = "a3f21b9c";

    private string repository = "someone/some-repo";

    private string agent = "claude";

    private string level = ReviewLevels.MinimalName;

    private int? cardNumber = 31;

    private string cardTitle = "The agent steps";

    private string? cardUrl;

    private string? itemId;

    private string? startedFromStatus;

    private DateTimeOffset? startedAt;

    private string? branch;

    private string? directory;

    private string? baseBranch;

    private string? baseCommit;

    private int? pullRequestNumber;

    private string? pullRequestUrl;

    private IReadOnlyList<StepBuilder>? steps;

    private JudgePick? judge;

    private RunPicks? picks;

    private bool inTheReviewBlock;

    private RunBuilder()
    {
    }

    /// <summary>
    /// The usual run, on the steps a run stored before the review block holds: a Review, then a Check,
    /// and no step in a block, so it is under the rules it started with. <see cref="InTheReviewBlock"/>
    /// is the run a start makes now.
    /// </summary>
    public static RunBuilder Usual() => new();

    /// <summary>The usual run, on the default workflow's steps: the Check and the Review as one block.</summary>
    public static RunBuilder InTheReviewBlock() => new() { inTheReviewBlock = true };

    /// <summary>The usual run, on these steps in this order.</summary>
    public static RunBuilder WithSteps(params StepBuilder[] steps) => new() { steps = steps };

    public RunBuilder Identified(string id)
    {
        this.id = id;

        return this;
    }

    public RunBuilder InRepository(string repository)
    {
        this.repository = repository;

        return this;
    }

    public RunBuilder ByAgent(string agent)
    {
        this.agent = agent;

        return this;
    }

    public RunBuilder AtLevel(string level)
    {
        this.level = level;

        return this;
    }

    public RunBuilder JudgedBy(string agent, string? model = null, string? effort = null)
    {
        judge = new JudgePick { Agent = agent, Model = model, Effort = effort };

        return this;
    }

    public RunBuilder WithPicks(RunPicks picks)
    {
        this.picks = picks;

        return this;
    }

    public RunBuilder ForCard(int number, string title, string? url = null)
    {
        cardNumber = number;
        cardTitle = title;
        cardUrl = url;

        return this;
    }

    /// <summary>The project item the card sits on and the column it started from, which Discard puts it back in.</summary>
    public RunBuilder OnBoardItem(string itemId, string? startedFromStatus = null)
    {
        this.itemId = itemId;
        this.startedFromStatus = startedFromStatus;

        return this;
    }

    public RunBuilder StartedAt(DateTimeOffset startedAt)
    {
        this.startedAt = startedAt;

        return this;
    }

    public RunBuilder OnBranch(string branch)
    {
        this.branch = branch;

        return this;
    }

    public RunBuilder InDirectory(string? directory)
    {
        this.directory = directory;

        return this;
    }

    /// <summary>The branch the run was cut from and the commit it was cut at.</summary>
    public RunBuilder CutFrom(string baseBranch, string? baseCommit = null)
    {
        this.baseBranch = baseBranch;
        this.baseCommit = baseCommit;

        return this;
    }

    public RunBuilder OpeningPullRequest(int number, string? url = null)
    {
        pullRequestNumber = number;
        pullRequestUrl = url;

        return this;
    }

    public Run Build()
    {
        var listed = steps is not null
            ? Numbered(steps)
            : inTheReviewBlock
                ? Workflow.Default.NewSteps()
                : Workflow.NewSteps(
                [
                    .. WorkflowStepsBuilder.OfKinds(
                        RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Edit, RunStepKind.Review).Select(
                        step => step.Kind == RunStepKind.Review ? step with { MaxFixes = Workflow.DefaultMaxFixes } : step),
                    .. WorkflowStepsBuilder.OfKinds(RunStepKind.Check, RunStepKind.Land),
                ]);

        return new()
        {
            Id = id,
            Repository = repository,
            Agent = agent,
            Level = level,
            Judge = judge,
            Picks = picks,
            CardNumber = cardNumber,
            CardTitle = cardTitle,
            CardUrl = cardUrl,
            ItemId = itemId,
            StartedFromStatus = startedFromStatus,
            StartedAt = startedAt ?? DateTimeOffset.UtcNow,
            Steps = listed,
            NextStepId = listed.Count + 1,
            Branch = branch,
            Directory = directory,
            BaseBranch = baseBranch,
            BaseCommit = baseCommit,
            PullRequestNumber = pullRequestNumber,
            PullRequestUrl = pullRequestUrl,
        };
    }

    /// <summary>
    /// The steps placed along the list as <see cref="Workflow.NewSteps(IEnumerable{WorkflowStep})"/>
    /// places a workflow's, so a step with no stage of its own sits where the tool would put it.
    /// </summary>
    private static List<RunStep> Numbered(IReadOnlyList<StepBuilder> steps)
    {
        var stages = Workflow.DefaultStages(steps.Select(step => step.Placement));

        return [.. steps.Select((step, index) => step.BuildIn(stages[index], id: index + 1))];
    }
}
