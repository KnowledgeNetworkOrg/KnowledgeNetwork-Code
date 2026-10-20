using System.Text.Json;
using KnowledgeNetwork.Orchestration.Runs.RunModel;

namespace KnowledgeNetwork.Orchestration.Buttons;

/// <summary>The buttons a conflict judge session presses (ADR-014 §3).</summary>
public static class JudgeButtons
{
    public const string ReportSituation = "report_situation";

    public const string Done = "done";

    public const string ReportDescription =
        "Report one situation you found, once per situation, quoting the record as evidence. "
        + "Use the criterion that fits, or other with a proposedName for a new row.";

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

    private static readonly string DoneSchema =
        """{"type":"object","properties":{},"additionalProperties":false}""";

    /// <summary>The two buttons' names and schemas, as MCP tools/list wants them.</summary>
    public static IReadOnlyList<(string Name, string Description, string Schema)> All { get; } =
    [
        (ReportSituation, ReportDescription, ReportSchema),
        (Done, DoneDescription, DoneSchema),
    ];

    /// <summary>The criterion a press names, or null when it is not one of the rows.</summary>
    public static string? ReadCriterion(string? said) =>
        JudgeCriteria.Ids.Contains(said) ? said : null;
}
