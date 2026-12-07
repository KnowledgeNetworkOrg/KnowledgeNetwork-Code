using System.Text.Json.Nodes;

namespace KnowledgeNetworkCode.Orchestration.Buttons;

/// <summary>The buttons one step is offered, chosen by what kind of step it is (#213).</summary>
public enum ButtonSet
{
    /// <summary>The verdict alone: a Review no loop owns, such as a plan review.</summary>
    Verdict,

    /// <summary>The verdict and both finding buttons: a Review the review loop owns.</summary>
    Review,

    /// <summary>Answering findings: a Fix answering such a Review, or a Check's failures (#420).</summary>
    Fix,

    /// <summary>Reporting failures and giving the check's answer: a Check.</summary>
    Check,
}

internal static class ButtonSets
{
    public static IReadOnlyList<OfferedButton> Offered(ButtonSet set) => set switch
    {
        ButtonSet.Verdict => [VerdictButton.Offered],
        ButtonSet.Review => [VerdictButton.Offered, ReportFindingButton.Offered, AnswerFindingButton.Offered],
        ButtonSet.Fix => [AnswerFindingButton.Offered],
        ButtonSet.Check => [CheckButton.Offered, ReportFindingButton.Offered],
        _ => [],
    };
}

internal static class ButtonArguments
{
    public static string? Text(JsonObject? arguments, string name) =>
        arguments?[name] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    public static int? Integer(JsonObject? arguments, string name) =>
        arguments?[name] is JsonValue value && value.TryGetValue<int>(out var number) ? number : null;

    public static bool Has(JsonObject? arguments, string name) =>
        arguments is not null && arguments.TryGetPropertyValue(name, out var found) && found is not null;
}
