using System.Text.Json;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;

namespace KnowledgeNetworkCode.Orchestration.Buttons;

/// <summary>The buttons a conflict judge session presses (ADR-014 §3).</summary>
public static class JudgeButtons
{
    public const string ReportSituation = "report_situation";

    public const string AskPerson = "ask_person";

    public const string StillOpen = "still_open";

    public const string SummarizeReviews = "summarize_reviews";

    public const string Done = "done";

    public const string ReportDescription =
        "Report one situation you found, once per situation, quoting the record as evidence. "
        + "Use the criterion that fits, or other with a proposedName for a new row.";

    public const string AskDescription =
        "Ask the person about one thing, once per question, quoting the record as evidence. "
        + "Use the criterion that fits. Ask only when the run would otherwise spend effort that "
        + "cannot lead anywhere, or has done something the rules forbid.";

    public const string StillOpenDescription =
        "Say that the person's answer left one question unanswered, once per question. Give the "
        + "question's id in concern and say in missing what the answer did not answer. Leave a "
        + "question alone when the answer settles it.";

    public const string SummarizeReviewsDescription =
        "Press this once, with one short paragraph in paragraph, when the run is about to land. "
        + "Say how the reviews went: what the reviewers disagreed on and for how many rounds, what "
        + "each side gave up, and what is still open and why. It is an agent's account and goes above "
        + "the findings table; the table stays the tool's record of every finding, so give no finding "
        + "a status other than the table's and do not review the code.";

    public const string DoneDescription =
        "Press this once at the end, whether or not you named anything. It closes this session.";

    private static readonly string ReportSchema =
        JsonSerializer.Serialize(new
        {
            type = "object",
            properties = new
            {
                criterion = new { type = "string", @enum = JudgeCriteria.Ids },
                seen = new { type = "string" },
                evidence = new { type = "string" },
                proposedName = new { type = "string" },
            },
            required = new[] { "criterion", "seen", "evidence" },
            additionalProperties = false,
        })!;

    private static readonly string AskSchema =
        JsonSerializer.Serialize(new
        {
            type = "object",
            properties = new
            {
                criterion = new { type = "string", @enum = JudgeCriteria.Ids },
                seen = new { type = "string" },
                evidence = new { type = "string" },
                question = new { type = "string" },
            },
            required = new[] { "criterion", "seen", "evidence", "question" },
            additionalProperties = false,
        })!;

    private static readonly string StillOpenSchema =
        JsonSerializer.Serialize(new
        {
            type = "object",
            properties = new
            {
                concern = new { type = "string" },
                missing = new { type = "string" },
            },
            required = new[] { "concern", "missing" },
            additionalProperties = false,
        })!;

    private static readonly string SummarizeReviewsSchema =
        JsonSerializer.Serialize(new
        {
            type = "object",
            properties = new { paragraph = new { type = "string" } },
            required = new[] { "paragraph" },
            additionalProperties = false,
        })!;

    private static readonly string DoneSchema =
        """{"type":"object","properties":{},"additionalProperties":false}""";

    private static readonly OfferedButton ReportButton =
        new(ReportSituation, ReportDescription, ReportSchema);

    private static readonly OfferedButton AskButton =
        new(AskPerson, AskDescription, AskSchema);

    private static readonly OfferedButton StillOpenButton =
        new(StillOpen, StillOpenDescription, StillOpenSchema);

    private static readonly OfferedButton SummarizeReviewsButton =
        new(SummarizeReviews, SummarizeReviewsDescription, SummarizeReviewsSchema);

    private static readonly OfferedButton DoneButton =
        new(Done, DoneDescription, DoneSchema);

    /// <summary>The two buttons every session offers except a reading of an answer, as MCP tools/list wants them.</summary>
    public static IReadOnlyList<OfferedButton> All { get; } = [ReportButton, DoneButton];

    /// <summary>
    /// The buttons one session offers: asking only where something can still be paused, which is
    /// after a round and before Land, and a reading of an answer only the two that read it. The
    /// summary is offered where the run is about to land and has reviews to carry.
    /// </summary>
    public static IReadOnlyList<OfferedButton> Offered(JudgeMoment moment, bool summarize = false) =>
        moment switch
        {
            JudgeMoment.AfterAnswer => summarize
                ? [StillOpenButton, SummarizeReviewsButton, DoneButton]
                : [StillOpenButton, DoneButton],
            JudgeMoment.BeforeLand => summarize
                ? [.. All, AskButton, SummarizeReviewsButton]
                : [.. All, AskButton],
            JudgeMoment.AfterRound => [.. All, AskButton],
            _ => All,
        };

    /// <summary>The criterion a press names, or null when it is not one of the rows.</summary>
    public static string? ReadCriterion(string? said) =>
        JudgeCriteria.Ids.Contains(said) ? said : null;
}
