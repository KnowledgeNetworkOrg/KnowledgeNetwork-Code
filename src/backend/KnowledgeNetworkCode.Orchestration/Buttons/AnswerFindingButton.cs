using System.Text.Json.Nodes;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;

namespace KnowledgeNetworkCode.Orchestration.Buttons;

/// <summary>The button a Review or a Fix presses to answer one finding (#213).</summary>
public static class AnswerFindingButton
{
    public const string Name = "answer_finding";

    public const string Description =
        "Answer one finding you were handed, by its id, before you end. A reviewer answers each open "
        + "finding it raised: STILL_OPEN, FIXED, or DROPPED with the reason from the fix that you accept. "
        + "A fixing step answers each finding it was asked to fix: FIXED and what you changed, NOT_FIXED "
        + "and why, citing the file and line, or DUPLICATE and the id of the finding it repeats. You may "
        + "press again to change an answer; the last press about an id counts.";

    public const string Schema =
        """{"type":"object","properties":{"id":{"type":"string"},"answer":{"type":"string","enum":["STILL_OPEN","FIXED","DROPPED","NOT_FIXED","DUPLICATE"]},"because":{"type":"string"},"duplicate_of":{"type":"string"}},"required":["id","answer"],"additionalProperties":false}""";

    public static OfferedButton Offered { get; } = new(Name, Description, Schema);

    /// <summary>What a press says, or the sentence saying what to press instead.</summary>
    /// <param name="answered">
    /// The answers the step has pressed so far, so a DUPLICATE never names a finding this step
    /// already answered as a duplicate: two findings marked duplicates of each other would both
    /// leave the count.
    /// </param>
    public static (FindingAnswer? Answer, string? Refusal) Read(
        JsonObject? arguments,
        bool review,
        FindingsHanded? handed,
        IReadOnlyList<FindingAnswer>? answered = null)
    {
        var id = ButtonArguments.Text(arguments, "id");
        var answer = AnswerOf(ButtonArguments.Text(arguments, "answer"));
        var because = ButtonArguments.Text(arguments, "because");
        var duplicateOf = ButtonArguments.Text(arguments, "duplicate_of");

        if (id is null)
        {
            return (null, "Not recorded: name the finding's id.");
        }

        if (answer is not { } kind)
        {
            return (null, "Not recorded: answer must be one of STILL_OPEN, FIXED, DROPPED, NOT_FIXED, DUPLICATE.");
        }

        if (review)
        {
            if (handed?.ToAnswer.Any(finding => finding.Id == id) != true)
            {
                return (null, $"Not recorded: only the reviewer that raised {id} answers it.");
            }

            if (kind is FindingAnswerKind.NotFixed or FindingAnswerKind.Duplicate)
            {
                return (null, "Not recorded: a reviewer answers STILL_OPEN, FIXED or DROPPED.");
            }

            if (kind == FindingAnswerKind.Dropped && string.IsNullOrWhiteSpace(because))
            {
                return (null, "Not recorded: say which reason from the fix you accept.");
            }

            return (new FindingAnswer { Id = id, Answer = kind, Because = because }, null);
        }

        if (handed?.ToAnswer.Any(finding => finding.Id == id) != true)
        {
            return (null, $"Not recorded: {id} is not an open finding.");
        }

        if (kind is FindingAnswerKind.StillOpen or FindingAnswerKind.Dropped)
        {
            return (null, "Not recorded: a fixing step answers FIXED, NOT_FIXED or DUPLICATE.");
        }

        if (kind is FindingAnswerKind.Fixed or FindingAnswerKind.NotFixed
            && string.IsNullOrWhiteSpace(because))
        {
            return (null, "Not recorded: say what you changed, or why not, with the file and line.");
        }

        if (kind == FindingAnswerKind.Duplicate)
        {
            if (duplicateOf is null
                || string.Equals(duplicateOf, id, StringComparison.Ordinal)
                || handed?.Known.Any(finding => finding.Id == duplicateOf) != true)
            {
                return (null, "Not recorded: name the id of the other finding this one repeats.");
            }

            if (handed.Open.All(finding => finding.Id != duplicateOf))
            {
                return (null, $"Not recorded: {duplicateOf} is not open, so it cannot be the finding this one repeats.");
            }

            if (answered?.Any(held => held.Id == duplicateOf && held.Answer == FindingAnswerKind.Duplicate) == true)
            {
                return (null, $"Not recorded: you answered {duplicateOf} as a duplicate, so it cannot be the finding this one repeats.");
            }
        }

        return (new FindingAnswer
        {
            Id = id,
            Answer = kind,
            Because = because,
            DuplicateOf = duplicateOf,
        }, null);
    }

    public static string Word(FindingAnswerKind answer) => answer switch
    {
        FindingAnswerKind.StillOpen => "STILL_OPEN",
        FindingAnswerKind.Fixed => "FIXED",
        FindingAnswerKind.Dropped => "DROPPED",
        FindingAnswerKind.NotFixed => "NOT_FIXED",
        FindingAnswerKind.Duplicate => "DUPLICATE",
        _ => answer.ToString().ToUpperInvariant(),
    };

    private static FindingAnswerKind? AnswerOf(string? said) => said switch
    {
        _ when string.Equals(said, "STILL_OPEN", StringComparison.OrdinalIgnoreCase) => FindingAnswerKind.StillOpen,
        _ when string.Equals(said, "FIXED", StringComparison.OrdinalIgnoreCase) => FindingAnswerKind.Fixed,
        _ when string.Equals(said, "DROPPED", StringComparison.OrdinalIgnoreCase) => FindingAnswerKind.Dropped,
        _ when string.Equals(said, "NOT_FIXED", StringComparison.OrdinalIgnoreCase) => FindingAnswerKind.NotFixed,
        _ when string.Equals(said, "DUPLICATE", StringComparison.OrdinalIgnoreCase) => FindingAnswerKind.Duplicate,
        _ => null,
    };
}
