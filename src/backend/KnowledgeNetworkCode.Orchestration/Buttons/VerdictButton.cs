using KnowledgeNetworkCode.Orchestration.Runs.RunModel;

namespace KnowledgeNetworkCode.Orchestration.Buttons;

/// <summary>The one button a Review's reviewer presses: its verdict (ADR-010).</summary>
public static class VerdictButton
{
    /// <summary>The tool name the agent calls, which both agents show as <c>submit_verdict</c>.</summary>
    public const string Name = "submit_verdict";

    /// <summary>What the agent is told the button is for, word for word.</summary>
    public const string Description =
        "Give your verdict on the change you reviewed. Press this once you have finished reviewing, "
        + "before you end. REVISE: at least one Must fix finding. MINOR: no Must fix finding, and at "
        + "least one Optional finding. PASS: no Must fix and no Optional finding; Nits may remain. "
        + "You may press again to change your mind; the last press counts.";

    /// <summary>The button's input schema, as JSON.</summary>
    public const string Schema =
        """{"type":"object","properties":{"verdict":{"type":"string","enum":["PASS","MINOR","REVISE"]}},"required":["verdict"],"additionalProperties":false}""";

    public static OfferedButton Offered { get; } = new(Name, Description, Schema);

    /// <summary>The verdict one of the three words names, or null for anything else.</summary>
    public static ReviewVerdict? Read(string? said)
    {
        foreach (var verdict in Enum.GetValues<ReviewVerdict>())
        {
            if (string.Equals(said, verdict.ToString(), StringComparison.OrdinalIgnoreCase))
            {
                return verdict;
            }
        }

        return null;
    }
}
