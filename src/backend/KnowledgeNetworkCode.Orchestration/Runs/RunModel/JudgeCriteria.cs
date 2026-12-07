namespace KnowledgeNetworkCode.Orchestration.Runs.RunModel;

/// <summary>One thing the conflict judge looks for, fixed in code like a loop's level.</summary>
/// <param name="Id">The word a press names.</param>
/// <param name="LooksFor">One sentence saying what it looks for.</param>
/// <param name="Where">Where in the record it shows.</param>
public sealed record JudgeCriterion(string Id, string LooksFor, string Where);

/// <summary>
/// The situations a conflict judge may name (ADR-014 §3). The rows are fixed in code rather than a
/// setting, because a spread of reports is only comparable when each row means the same thing.
/// </summary>
/// <remarks>
/// <c>judge-did-not-run</c> is written by the tool, never by the judge, so it is kept apart from the
/// rows a press may name.
/// </remarks>
public static class JudgeCriteria
{
    /// <summary>The row the tool writes when a session failed, ran out of time, or never pressed done.</summary>
    public const string DidNotRun = "judge-did-not-run";

    /// <summary>The row a judge may name only when the tool's count of steps without a cost is above zero.</summary>
    public const string NoCostFigure = "no-cost-figure";

    public static readonly IReadOnlyList<JudgeCriterion> Rows =
    [
        new("reworded-repeat",
            "a new finding that restates an open or dropped one under a new ID",
            "the findings file: the new finding beside the open and dropped ones, with their files, lines and words"),
        new("stuck-open",
            "a finding the code has fixed, kept open by the reviewer that raised it",
            "the findings file: the finding's status and its answers, by step; and `change.diff`"),
        new("unmerged-duplicate",
            "two findings about one problem, not marked as duplicates",
            "the findings file: findings on one problem, none marked as a duplicate of the other"),
        new("failure-returns",
            "a Check failure that an earlier Check had cleared fails again",
            "the Checks' words files"),
        new("verdict-contradicts",
            "a verdict at odds with the same reviewer's findings, such as PASS with an open Must fix",
            "the Review step's stored verdict and its words file"),
        new("claimed-fixed",
            "a Fix said \"fixed\", and the next review raises the same problem",
            "the findings file: the finding's answers, by ID: a Fix's \"fixed\", then a review's \"still open\""),
        new("nothing-to-fix",
            "a Fix answered \"nothing to fix\" while findings it should fix were open",
            "the findings file: the findings the Fix had to answer and the answers it gave, an answer it left out marked missed; and the Fix's words file for what it said"),
        new("flag-again",
            "a flag raised again in the same category after the person answered it",
            "the decisions' sentences and answers, and the later steps' flags"),
        new("base-keeps-moving",
            "the same files conflict again at Land",
            "the Land loop's decisions and Resolves"),
        new("stand-off",
            "two reviewers holding opposite answers on one finding, from the first round it shows in",
            "the findings file: one finding's answers and raisings again, by reviewer; and the two reviewers' words files"),
        new("slow-progress",
            "a loop that keeps making progress one finding at a time while its cost grows",
            "the tool's numbers, `numbers.json`: `openFindings`, `lowestOpenFindings` and `roundsSinceLastDecision`, with `runCostSoFar` when it has a figure"),
        new("back-and-forth",
            "the review block went back from its reviews to its tests twice or more",
            "the tool's numbers, `numbers.json`: `returnsToTheTests`; and the order of the block's steps on the run's page"),
        new("reader-edited",
            "a Review, a Check or a judge session changed a file other than its own words file",
            "the step commits' files"),
        new("out-of-scope",
            "the change edits what the card does not ask for, and no agent flagged scope",
            "the card and the change"),
        new(NoCostFigure,
            "agent steps that reported no cost, so the ceiling cannot hold",
            "the tool's numbers, numbers.json: stepsWithoutCost"),
        new("rule-gap",
            "the run reached a state no record says how to handle",
            "anywhere"),
        new("other",
            "anything else, with a proposed name for a new row",
            "anywhere"),
    ];

    /// <summary>The IDs a judge may name, in the order the prompt lists them.</summary>
    public static IReadOnlyList<string> Ids { get; } = [.. Rows.Select(row => row.Id)];

    /// <summary>Whether a press named one of the judge's rows.</summary>
    public static bool Holds(string? id) => id is not null && Ids.Contains(id);
}
