using KnowledgeNetworkCode.Orchestration.Runs.RunModel;

namespace KnowledgeNetworkCode.Orchestration.Buttons;

/// <summary>The one button a Check's agent presses with its answer (ADR-013 §1).</summary>
public static class CheckButton
{
    /// <summary>The tool name the agent calls, which both agents show as <c>submit_check</c>.</summary>
    public const string Name = "submit_check";

    /// <summary>What the agent is told the button is for, word for word.</summary>
    public const string Description =
        "Give your answer for the check you ran. Press this once you have finished, before you end. "
        + "PASS: everything that ran succeeded. FAIL: something that ran failed because of the code. "
        + "BLOCKED: something outside the code stopped the build or the tests; say in because what "
        + "stopped them. On a FAIL, press report_finding once for each failure before this press. "
        + "PASS is refused once a failure is pressed. "
        + "You may press again to change your mind; the last press counts.";

    /// <summary>The button's input schema, as JSON.</summary>
    /// <remarks><c>because</c> is read only on BLOCKED, and ignored otherwise.</remarks>
    public const string Schema =
        """{"type":"object","properties":{"verdict":{"type":"string","enum":["PASS","FAIL","BLOCKED"]},"because":{"type":"string"}},"required":["verdict"],"additionalProperties":false}""";

    public static OfferedButton Offered { get; } = new(Name, Description, Schema);

    /// <summary>The verdict one of the three words names, or null for anything else.</summary>
    public static CheckVerdict? Read(string? said)
    {
        foreach (var verdict in Enum.GetValues<CheckVerdict>())
        {
            if (string.Equals(said, verdict.ToString(), StringComparison.OrdinalIgnoreCase))
            {
                return verdict;
            }
        }

        return null;
    }
}
